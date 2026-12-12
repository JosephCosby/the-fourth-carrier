using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Market
{
    public static class AiShareTrading
    {
        /// <summary>執行結果。**拒否は状態を一切変更しない**（`docs/core/detailed-design/40-02-market.md` §4.4）。</summary>
        public enum Verdict
        {
            Executed = 0,
            /// <summary>プレイヤー会社以外は株式を保有しない（`FR-606`・§14.2 E13）。</summary>
            NotPlayerCompany = 1,
            /// <summary>自社株は建玉に入らない（`docs/core/stock-market.md` §4.5・`FR-869`）。</summary>
            SelfIssuer = 2,
            /// <summary>発行体が範囲外／退出済み（`S_j ≤ 0`）／未上場。</summary>
            IssuerNotTradable = 3,
            /// <summary>数量が非正。</summary>
            NonPositiveQuantity = 4,
            /// <summary>建玉上限に抵触（**全量拒否**。`docs/core/stock-market.md` §5.1）。</summary>
            ExceedsPositionLimit = 5,
            /// <summary>保有株数を超える売り（空売りは不採用。`FR-806`）。</summary>
            ShortSaleNotAllowed = 6,
            /// <summary>売りの代金が `ω_liq` の残枠を超える（**全量拒否**）。</summary>
            PoolBudgetInsufficient = 7,
            /// <summary>価格インパクトの定義域外（`|λ·A/S| ≤ 8.0`。`docs/core/stock-market.md` §4.2.1 (2)）。</summary>
            OutOfImpactDomain = 8,
            /// <summary>コベナンツ上限 θ_cov·E − 国債簿価を超える買い（31 §6.1・FR-706）。</summary>
            ExceedsCovenantCap = 9,
            /// <summary>独禁の審査中の対象への追加の買い集め（AT-7）。</summary>
            MergerReviewPending = 10,
        }

        /// <summary>
        /// 他社株の売買の見積もり（FR-823・FR-958）。<see cref="Quote(WorldState, TradeAiShares, Money?)"/> が返し、
        /// <see cref="ApplyT1"/> が同じ値で記帳する。
        /// </summary>
        public readonly struct AiTradeQuote
        {
            public readonly Verdict Verdict;
            /// <summary>約定する株数（`q_tick` で切り下げた後）。</summary>
            public readonly long Qty;
            /// <summary>約定後の保有株数。</summary>
            public readonly long HeldAfter;
            /// <summary>会社の現金の動き（手数料控除後。買いは負・売りは正）。</summary>
            public readonly Money NetCash;
            public readonly Money Fee;
            /// <summary>売りの代金（手数料の前）。ω_liq の残枠と比べる額。</summary>
            public readonly Money Gross;
            public AiTradeQuote(Verdict v, long qty = 0, long heldAfter = 0, Money netCash = default, Money fee = default, Money gross = default)
            { Verdict = v; Qty = qty; HeldAfter = heldAfter; NetCash = netCash; Fee = fee; Gross = gross; }
        }

        /// <summary>
        /// **発注前の見積もり（純関数。状態を変えない）。** <paramref name="poolBudgetRemaining"/> は売りの代金と比べる
        /// ω_liq の残枠（null は枠を見ない）。画面は <see cref="QuoteAtOpen"/>（この命令が期の最初のプールの取引なら）を使う。
        /// </summary>
        public static AiTradeQuote Quote(WorldState s, TradeAiShares cmd, Money? poolBudgetRemaining)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            // T1 の受付と同じ順: 審査中の対象への買い集め（AT-7）→ コベナンツ上限 → 本体
            if (cmd.IsBuy && Law.Antitrust.IsAdditionalAcquisitionBlocked(s, cmd.Issuer))
                return new AiTradeQuote(Verdict.MergerReviewPending);
            if (ExceedsCovenantCap(s, cmd)) return new AiTradeQuote(Verdict.ExceedsCovenantCap);

            int self = IpoWiring.PlayerSlotOf(s);
            if (self < 0 || cmd.Company.Value - 1 != self) return new AiTradeQuote(Verdict.NotPlayerCompany);

            int issuer = cmd.Issuer.Value - 1;
            if (issuer < 0 || issuer >= Dim.Companies) return new AiTradeQuote(Verdict.IssuerNotTradable);
            if (issuer == self) return new AiTradeQuote(Verdict.SelfIssuer);
            if (s.S[issuer] <= 0 || !s.CompaniesArr[issuer].Listed) return new AiTradeQuote(Verdict.IssuerNotTradable);
            if (cmd.Shares <= 0) return new AiTradeQuote(Verdict.NonPositiveQuantity);

            long held = s.Hold[issuer];
            long requestedQty = cmd.Shares;
            long qty = requestedQty;

            // ── 建玉上限（`docs/core/stock-market.md` §5.1）＋ コベナンツ上限は、q_tick による切り下げの<u>前</u>の
            //    要求量全体（`requestedQty`）に対して判定する。**全量拒否の規律**（§5.1・§5.3）は
            //    q_tick（下記。切り下げの規律）とは独立であり、判定を切り下げ後の数量に対して行うと
            //    大口要求が q_tick の陰に隠れて上限を回避できてしまう（`ExceedsCovenantCap` が
            //    同じ理由で要求量ベースの事前チェックを別に持つのと同じパターン。§4.2 適用範囲表は
            //    q_tick を「数量そのものの上限」とのみ定めており、全量拒否層の判定基準には触れない）。
            if (cmd.IsBuy)
            {
                long afterFull = held + requestedQty;
                Money[] priceFull = BuildPriceArray(s);
                Money postValueFull = PoolPositionLimits.HoldingsMarketValue(s, priceFull, self)
                                + priceFull[issuer] * requestedQty;
                Money covenantCapFull = CovenantCapFor(s, self);
                if (PoolPositionLimits.Check(s.S[issuer], afterFull,
                                             PoolPositionLimits.TotalAssets(s, self), postValueFull, covenantCapFull)
                    != PositionLimitVerdict.Ok)
                    return new AiTradeQuote(Verdict.ExceedsPositionLimit);
            }

            long qTick = ImpactFunction.QTick(s.S[issuer]);
            if (qty > qTick) qty = qTick;
            if (qty <= 0) return new AiTradeQuote(Verdict.NonPositiveQuantity);
            long after = cmd.IsBuy ? held + qty : held - qty;
            if (!cmd.IsBuy && after < 0) return new AiTradeQuote(Verdict.ShortSaleNotAllowed);

            // 価格インパクトの定義域（`docs/core/stock-market.md` §4.2.1 (2)）。**外れたら執行しない**（クランプしない）。
            Fx lambda = PriceParams.Lambda;
            if (!ImpactFunction.InDomain(lambda, held, s.S[issuer])
                || !ImpactFunction.InDomain(lambda, after, s.S[issuer]))
                return new AiTradeQuote(Verdict.OutOfImpactDomain);

            // 約定代金（`Φ` の walk ＋ 半スプレッド）。買いは負（流出）・売りは正（流入）。
            Money cash = ImpactFunction.CashDelta(s.PHat[issuer], s.S[issuer], held, after,
                                                  lambda, ImpactFunction.MarketBeta(cmd.IsBuy));
            Money gross = new Money(cash.Raw < 0 ? -cash.Raw : cash.Raw);
            if (gross.Raw <= 0) return new AiTradeQuote(Verdict.NonPositiveQuantity);

            Money fee = ImpactFunction.Fee(gross, PoolPositionLimits.TotalAssets(s, self));
            Money netCash = new Money(cash.Raw - fee.Raw);
            // 売りで `f_min` が代金を上回っても代金がマイナス（プレイヤーが逆に払う）へは転じない
            // （`CapitalActions.RcvFor` の下限規約と同じ。§4.7 R-1 の「プレイヤーに不利な側」は
            // 「受取が減る」までであって「負債が生じる」ことまでは要求しない）。
            if (!cmd.IsBuy && netCash.Raw < 0) netCash = Money.Zero;

            if (!cmd.IsBuy && poolBudgetRemaining is Money rem && rem.Raw < gross.Raw)
                return new AiTradeQuote(Verdict.PoolBudgetInsufficient);

            return new AiTradeQuote(Verdict.Executed, qty, after, netCash, fee, gross);
        }

        /// <summary>期首の状態で、この命令が期の最初のプールの取引なら決まる値（画面の見積もり）。</summary>
        public static AiTradeQuote QuoteAtOpen(WorldState s, TradeAiShares cmd)
            => Quote(s, cmd, cmd.IsBuy ? (Money?)null
                                       : PoolEngine.PoolBudget.ForTick(s.Pool, PoolParams.Default).Remaining);

        /// <summary>
        /// **`T1` の適用点。**`Tick.T1_ApplyCommands` の `switch` から呼ばれる唯一の入口である。
        /// 値は <see cref="Quote(WorldState, TradeAiShares, Money?)"/> が決め、ここは記帳だけをする。
        /// **拒否のときは `x.S` にも `x.Buf` にも一切書かない。**
        /// </summary>
        public static Verdict ApplyT1(TickCtx x, TradeAiShares cmd)
        {
            if (x is null) throw new ArgumentNullException(nameof(x));
            WorldState s = x.S;
            // 売りだけが ω_liq の枠を使う（買いで枠を作らない: 枠の検査は作られた期だけ見る）
            PoolEngine.PoolBudget? budget = cmd.IsBuy ? null : x.PoolBudget(PoolParams.Default);
            AiTradeQuote q = Quote(s, cmd, budget?.Remaining);
            if (q.Verdict != Verdict.Executed) return q.Verdict;

            int self = IpoWiring.PlayerSlotOf(s);
            int issuer = cmd.Issuer.Value - 1;
            Money netGross = Money.Abs(q.NetCash);
            budget?.Take(netGross);

            FsCode fs = cmd.IsBuy ? FsCode.S11 : FsCode.F5;
            EntityId co = cmd.Company;
            // 会社側 2 脚: `A-01` に `netCash`（手数料控除後）、対脚 `A-09` に `−netCash`。
            EconomyLedger.PostCash(x.Buf, co, Account.A09_AiPeerShares, q.NetCash, fs);
            // プール側 1 脚（`EntityId.None`。プールは会社ではない。`docs/core/balance-sheet.md` §7.4 A-11 行）。
            // 買い ＝ プールへ現金が入る（＋）／売り ＝ プールから出る（−）。手数料（`f_rate`・
            // `h_spread` とも）はカウンターパーティ＝プールへ帰属し系外へ出ない（`32` §4.6）ため、
            // `-netCash` の 1 本で会社側と符号反転の同額になる（`40-02` §2.3）。
            EconomyLedger.ValidateLeg(fs, Account.A11_AiInvestorPoolCash);
            Ledger.Ledger.Post(x.Buf,
                new JournalEntry(EntityId.None, Account.A11_AiInvestorPoolCash, -q.NetCash, fs),
                CashPaths.Section(fs, Account.A11_AiInvestorPoolCash));

            FlowHistory.AccumulateFlow(s, self, -q.NetCash);

            s.Hold[issuer] = q.HeldAfter;
            x.TradeVolumeThisTick[issuer] += q.Qty;

            TradingShortSwing.Record(s, s.Tick, cmd.IsBuy ? TradeKind.A2 : TradeKind.A1, cmd.Issuer, q.Qty,
                TradingShortSwing.NetUnitPrice(netGross, q.Qty, isSell: !cmd.IsBuy));

            return Verdict.Executed;
        }

        /// <summary>
        /// **建玉上限が許す最大の買付代金**（＝ 攻撃 A-3 の流し込み額 `σ` の実効上限）。
        ///
        /// `docs/core/stock-market.md` §5.1 の 2 層のうち **(i) `X · 総資産`** が総額の上限であり、
        /// **(ii) `θ_max · S_j`** が発行体ごとの上限である。∴ 実効上限は
        /// <code>
        ///   σ_max = min( X·総資産 − 現在の保有時価 ,  Σ_j (θ_max·S_j − hold_j)·P_j )
        /// </code>
        /// **本関数は「上限がいくつか」を測るためのものであり、執行の判定には使わない**
        /// （執行は <see cref="ApplyT1"/> が実際の注文に対して行う。二重定義を作らない）。
        /// </summary>
        public static Money MaxPurchaseValue(WorldState s, int self)
        {
            Money[] price = BuildPriceArray(s);

            // (i) ポートフォリオ枠の残り
            Money cap = PoolPositionLimits.PortfolioCap(PoolPositionLimits.TotalAssets(s, self));
            Money held = PoolPositionLimits.HoldingsMarketValue(s, price, self);
            Money roomByPortfolio = cap.Raw > held.Raw ? cap - held : Money.Zero;

            // (ii) 発行体別枠の残りを時価で積み上げる
            Money roomByIssuer = Money.Zero;
            for (int j = 0; j < Dim.Companies; j++)
            {
                if (j == self || s.S[j] <= 0 || !s.CompaniesArr[j].Listed) continue;
                long room = PoolPositionLimits.MaxSharesByIssuerCap(s.S[j], s.Hold[j]);
                if (room > 0) roomByIssuer += price[j] * room;
            }

            return roomByPortfolio.Raw < roomByIssuer.Raw ? roomByPortfolio : roomByIssuer;
        }

        private static Money[] BuildPriceArray(WorldState s)
        {
            var price = new Money[Dim.Companies];
            for (int j = 0; j < Dim.Companies; j++)
                price[j] = s.S[j] > 0 ? IssuerAbsorption.MarketPriceOfOrPHat(s, j) : Money.Zero;
            return price;
        }

        private static Money CovenantCapFor(WorldState s, int self)
        {
            if (s.Debt[self].Raw <= 0) return new Money(-1);
            Money cov = Economy.BusinessEconomy.CovenantCap(s, self)
                      - Economy.BusinessEconomy.GovBondBookValue(s, self);
            return cov.Raw < 0 ? Money.Zero : cov;
        }

        public static bool ExceedsCovenantCap(WorldState s, TradeAiShares cmd)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (!cmd.IsBuy || cmd.Shares <= 0) return false;

            int self = IpoWiring.PlayerSlotOf(s);
            if (self < 0 || cmd.Company.Value - 1 != self) return false;

            int issuer = cmd.Issuer.Value - 1;
            if (issuer < 0 || issuer >= Dim.Companies || issuer == self) return false;
            if (s.S[issuer] <= 0 || !s.CompaniesArr[issuer].Listed) return false;

            Money covenantCap = CovenantCapFor(s, self);
            if (covenantCap.Raw < 0) return false;   // 無借金局面はコベナンツ層を評価しない

            Money[] price = BuildPriceArray(s);
            Money postValue = PoolPositionLimits.HoldingsMarketValue(s, price, self)
                            + price[issuer] * cmd.Shares;
            return postValue.Raw > covenantCap.Raw;
        }
    }
}
