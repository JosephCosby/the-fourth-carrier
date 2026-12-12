using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Market
{
    /// <summary>
    /// **IPO 申請の失効の観測可能性フック**（`docs/core/stock-market.md` §11.4.1・FR-893）。
    /// `AiDividendDeclared`（`AiDividendReaction.cs`）と同型——コア層はイベント発行までが責務であり、
    /// UI 側の消費は Core の外である。
    /// </summary>
    public sealed record IpoApplicationExpired(EntityId Company, TickIndex ExpiredAtTick) : GameEvent;

    public sealed record IpoListed(EntityId Company, TickIndex Tick, long Shares, Money Price) : GameEvent;

    public static class IpoWiring
    {
        /// <summary>IPO 申請の受理／拒否の理由（`docs/core/detailed-design/40-02-market.md` §4.4「拒否は状態を一切変更しない」）。</summary>
        public enum ProposeResult
        {
            Accepted = 0,
            /// <summary>プレイヤー会社ではない（`docs/core/stock-market.md` §5.7・FR-606）。</summary>
            NotPlayerCompany = 1,
            /// <summary>既に上場している（IPO はキャンペーンに 1 回。FR-718）。</summary>
            AlreadyListed = 2,
            /// <summary>申請が既に進行中（二重申請で `n_IPO` を選び直せないようにする）。</summary>
            AlreadyPending = 3,
            /// <summary>公開株数が非正。</summary>
            NonPositiveShares = 4,
            /// <summary>(D-2) ブラックアウト中（FR-890 ④・`docs/core/stock-market.md` §8.4）。</summary>
            Blackout = 5,
            PoolTooThinAtApplication = 6,
        }

        public static bool SatisfiesIpo2(WorldState s, int company, long nIpo, Money poolK, in IpoParams p)
        {
            if (nIpo <= 0 || s.S[company] <= 0) return false;
            IpoPublicInputs x = BuildInputs(s, company, nIpo, poolK);
            IpoPriceQuote q = IpoPricing.Quote(in x, in p);
            return (Int128)nIpo * q.PIpo.Raw <= (Int128)q.OmegaPoolK.Raw;
        }

        public static ProposeResult Propose(WorldState s, int company, long shares, TickIndex t)
            => Propose(s, company, shares, t, IpoParams.Default);

        public static ProposeResult Propose(WorldState s, int company, long shares, TickIndex t,
                                            in IpoParams p)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (company < 0 || company >= Dim.Companies) return ProposeResult.NotPlayerCompany;
            if (!CapitalActions.IsPlayer(s, company)) return ProposeResult.NotPlayerCompany;
            if (s.ListedSince.HasValue) return ProposeResult.AlreadyListed;
            if (s.IpoApplyTick.HasValue) return ProposeResult.AlreadyPending;
            if (shares <= 0) return ProposeResult.NonPositiveShares;
            // 申請そのものが (D-2) の禁止対象である（FR-890 ④）。
            if (TradingBlackout.IsBlackout(s, t)
                && TradingBlackout.IsProhibitedDuringBlackout(CapitalOperation.Ipo))
                return ProposeResult.Blackout;
            Money readingAtApplication = FlowHistory.Reading(s, company, PoolHistory.PoolK(s));
            if (!SatisfiesIpo2(s, company, shares, readingAtApplication, in p))
                return ProposeResult.PoolTooThinAtApplication;

            s.IpoApplyTick = t;
            s.IpoShares = shares;
            return ProposeResult.Accepted;
        }

        /// <summary>
        /// **上場ティックか**（申請 → 審査 → 上場 ＝ `LeadTicks = 3` ⇒ 上場は `apply + 2`）。
        /// **`≥` で判定する** —— ブラックアウトで繰り延べた場合、上場は `apply + 2` より後になる。
        /// </summary>
        public static bool IsListingDue(WorldState s, TickIndex t, in IpoParams p)
            => s.IpoApplyTick.HasValue
            && !s.ListedSince.HasValue
            && t.Value >= s.IpoApplyTick.Value.Value + (p.LeadTicks - 1);

        /// <summary>
        /// **IPO 申請の失効判定**（`docs/core/stock-market.md` §11.4.1・FR-893）。
        /// `apply + N ≤ t` かつ上場未成立なら失効する（`N = p.ExpiryTicks`。既定 12）。
        ///
        /// ### ハード期限——ブラックアウトによる上場ティック繰延に優先する［拘束的］
        /// `expire_at` はブラックアウト（(D-2)）による上場ティックの繰延では**延長されない**。
        /// `apply` から `N` ティック以内に上場ティックが到来したがブラックアウトで繰延された
        /// 場合、失効が先に成立する（`docs/core/stock-market.md` §11.4.1・§16 S-39）。**本判定は `IsListingDue`
        /// やブラックアウト判定に関わらず無条件で評価する**（`StepT13` の呼び出し順を見よ）。
        /// </summary>
        public static bool IsExpired(WorldState s, TickIndex t, in IpoParams p)
            => s.IpoApplyTick.HasValue
            && !s.ListedSince.HasValue
            && s.IpoApplyTick.Value.Value + p.ExpiryTicks <= t.Value;

        /// <summary>
        /// **`T13` の進行。** 上場ティックに達していれば判定 → 価格算定 → 記帳 → 状態遷移を行う。
        ///
        /// **`Pool^K_t` は引数で受ける** —— `IpoPricing` が
        /// 「`WorldState` から導出しない」規律を型で立てているのと同じ理由で、
        /// **どの読み口（追記前／追記後）を使ったかを呼び出し地点に見えるようにする。**
        ///
        /// 戻り値 `true` は**上場した**ことを意味する。`false` は
        /// 「まだ上場ティックでない」「条件を満たさない」「枠が足りない」のいずれかであり、
        /// **いずれの場合も申請は生き続ける**（`docs/core/stock-market.md` §11.4 の繰延）。
        /// </summary>
        public static bool StepT13(TickCtx x, Money poolK, in CapitalParams cp, in IpoParams p)
        {
            if (x is null) throw new ArgumentNullException(nameof(x));
            WorldState s = x.S;
            if (!s.IpoApplyTick.HasValue) return false;

            // **失効はブラックアウト・審査より先に評価する**（`IsExpired` の doc を見よ）。
            // ハード期限であり、この tick に上場条件が満たされていたとしても失効が優先する。
            if (IsExpired(s, s.Tick, in p))
            {
                int expiredCompanySlot = PlayerSlotOf(s);
                s.IpoApplyTick = null;                            // `Propose` 以前の状態へ戻す
                s.IpoShares = 0;
                // 実費（§11.4）は執行成立時にのみ発生するため、失効した申請への二重課金は生じない
                // （`Propose` は記帳しない）。
                if (expiredCompanySlot >= 0)
                    x.Ev.Add(new IpoApplicationExpired(new EntityId(expiredCompanySlot + 1), s.Tick));
                return false;
            }

            if (!IsListingDue(s, s.Tick, in p)) return false;

            // **スロット番号ではなく `Kind` で解決する**（`CapitalActions.IsPlayer` の規律:
            // 「`PlayerSlot` は既定の配置であって規則ではない」）。単一性は `I-7b` が毎ティック保証する。
            int company = PlayerSlotOf(s);
            if (company < 0) return false;
            if (s.S[company] <= 0) return false;                 // `V̂^pub` の定義域外（S > 0）

            // 公開価格と実行条件は期首（T0）の公表情報で決めた写しを使う（FR-890 ③・FR-823）。
            // 同じ期の T3・T4 が純利益・加入者・金利を動かすので、ここで組み直すと発注前の見積りとずれる。
            // 写しが無いのは段を部分的にしか走らせない合成 ctx だけ。
            IpoQuote q = x.IpoAtOpen ?? Quote(s, company, s.IpoShares, poolK, in cp, in p);
            IpoPublicInputs inputs = q.Inputs;
            IpoDecision d = q.Decision;
            // P̂_0 も IPO-3 の錨と同じ V̂^pub_0（§11.3.1 の移転の上限 0.275·V̂^pub_0 は同じ値で錨と P̂_0 を見る前提）
            Money vPub0 = q.VPub0;
            x.LastIpoDecision = d;
            if (!d.Ok) return false;                              // 繰延（申請は生かす）

            // **払込はプールから出る** ∴ `ω_liq` の共有枠を通る（FR-816・`docs/core/stock-market.md` §5.5）。
            // **枠の判定と消費は `IpoExecution.Apply` が行う**（記帳地点で食い減らす。R-2 の規律）。
            // 枠が足りなければ `Apply` が `false` を返し、**申請は生きたまま繰り延べられる。**
            if (!IpoExecution.Apply(s, x.Buf, company, in inputs, in d, s.Tick, vPub0, x.Ev,
                                    x.PoolBudget(PoolParams.Default))) return false;
            s.IpoApplyTick = null;                                // 申請は消費された
            s.IpoShares = 0;
            return true;
        }

        /// <summary>上場の値の見積もり（公開価格・調達総額・手数料・手取り・実行条件）と、それを出した入力。</summary>
        public readonly struct IpoQuote
        {
            public readonly IpoPublicInputs Inputs;
            public readonly IpoDecision Decision;
            /// <summary>IPO-3 の錨と上場後の P̂_0 に使う V̂^pub_0。</summary>
            public readonly Money VPub0;
            public IpoQuote(IpoPublicInputs inputs, IpoDecision decision, Money vPub0) { Inputs = inputs; Decision = decision; VPub0 = vPub0; }
        }

        /// <summary>
        /// **その時点の公表情報で当てた上場の値。** 申請（17 型）の時点で呼べば見込み（実在の仮条件にあたる）、
        /// 上場の期の期首に呼べば約定と一致する値（<see cref="QuoteAtOpen"/>）。
        /// </summary>
        public static IpoQuote Quote(WorldState s, int company, long nIpo, Money poolK, in CapitalParams cp, in IpoParams p)
        {
            IpoPublicInputs inputs = BuildInputs(s, company, nIpo, FlowHistory.Reading(s, company, poolK));
            Money vPub0 = VHatPub0(s, company);
            IpoDecision d = IpoExecution.Decide(
                s, company, in inputs, s.Tick, vPub0, PoolPositionLimits.TotalAssets(s, company),
                BusinessEconomy.Ocf4TickSum(s, company).Raw > 0, EMin(s), in cp, in p);
            return new IpoQuote(inputs, d, vPub0);
        }

        /// <summary>
        /// **上場の期の期首の状態から、その期の T13 が使う公開価格と実行条件**（FR-890 ③・FR-823・`docs/core/stock-market.md` §11.4）。
        /// T0 と画面の両方がこれを呼ぶ（二重定義を作らない）。上場の期でない・失効する・会社が無いときは null。
        /// 払込の枠（ω_liq の共有枠）は T13 の残りで判定するので、同じ期のプールの取引が先に枠を使うと繰り延べになる。
        /// </summary>
        public static IpoQuote? QuoteAtOpen(WorldState s, in CapitalParams cp, in IpoParams p)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (!IsListingDue(s, s.Tick, in p) || IsExpired(s, s.Tick, in p)) return null;
            int company = PlayerSlotOf(s);
            if (company < 0 || s.S[company] <= 0) return null;
            return Quote(s, company, s.IpoShares, PoolHistory.PoolK(s), in cp, in p);
        }

        public static IpoQuote? QuoteAtOpen(WorldState s) => QuoteAtOpen(s, CapitalParams.Default, IpoParams.Default);

        /// <summary>
        /// **プレイヤー会社のスロットを `Kind` から解決する**（`CapitalActions.IsPlayer` と同じ規律）。
        /// `PlayerSlot = 0` は既定の配置であって規則ではない。単一性は `I-7b` が毎ティック保証する。
        /// 見つからなければ `−1`。
        /// </summary>
        public static int PlayerSlotOf(WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++)
                if (CapitalActions.IsPlayer(s, c)) return c;
            return -1;
        }

        // DEFER(D-35): 引受の自己資本の下限 E_min の数がどの文書にも無いので 0（answer-ipo の I1）
        public static Money EMin(WorldState s) => Money.Zero;

        public static Money NetIncome4Of(WorldState s, int company)
        {
            Money pretax = BusinessEconomy.EbitMa4Sum(s, company) - BusinessEconomy.InterestMa4Sum(s, company);
            if (pretax.Raw <= 0) return pretax;
            return Round.Floor(pretax, EconParams.TCorpDen - EconParams.CorporateTaxNum(s.Regime), EconParams.TCorpDen);
        }

        /// <summary>
        /// **`V̂^pub_0`**（上場直後の公開ファンダメンタル指標。`docs/core/stock-market.md` §3.2・§11.3）。
        /// **`PriceFormation` の実装に委譲する**（本担当は評価式を再定義しない。二重定義を作らない）。
        /// </summary>
        public static Money VHatPub0(WorldState s, int company)
            => PriceFormation.VHatPub(
                   PriceFormation.ReadPublicInputs(s, company, MacroRates.Compute(s)));

        public static IpoPublicInputs BuildInputs(WorldState s, int company, long nIpo, Money poolK)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            MacroRates m = MacroRates.Compute(s);

            Money revenue4 = Money.Zero;
            for (int back = 1; back <= 4; back++)
                revenue4 += new Money(Sr.Read(s, Sr.C7_Revenue, back));

            long subs = 0;
            for (int mk = 0; mk < Dim.Markets; mk++)
                for (int sg = 0; sg < Dim.Segments; sg++)
                    subs += s.SubN[WorldState.IdxCMS(company, mk, sg)];

            return new IpoPublicInputs
            {
                Revenue4 = revenue4,
                // **`#38 ebit_ma4` は EBIT であって EBITDA ではない**（減価償却分だけ小さい）。
                // §11.3 の式は本項を用いないため価格には影響しない。**代用であることを明記して載せる。**
                Ebitda4 = BusinessEconomy.EbitMa4Sum(s, company),
                // 直近 4 ティックの当期純利益（stock-market.md:1705）。純利益の履歴は状態に無いので、EBIT の 4 期（#38）− 利息の 4 期 を税引後にして組む
                // （特別損益は入らない）。0 にしていたので黒字でも収益の項 w_E が毎回落ちていた（突き合わせ econ の 1・タスク 20261116-18fae4d2）。
                // DEFER(D-35): 純利益の 4 期の輪を足して厳密にする（課徴金などの期は過大になる。unityroom 版では上場に届かない・answer-ipo の I2）
                NetIncome4 = NetIncome4Of(s, company),
                Equity = BusinessEconomy.Equity(s, company),
                Debt = s.Debt[company],
                CashAndEquivalents = Roic.CashAndEquivalents(s, company),
                Subscribers = subs,
                // ARPU ＝ 直近 4 ティックの売上高 / (4 × 加入者数)（公表 KPI。FR-302）。§11.3 の式は用いない。
                Arpu = subs > 0
                    ? new Money(DivRound.NarrowToInt64(
                          DivRound.Div((Int128)revenue4.Raw, (Int128)(4 * subs), Rounding.Floor),
                          "IpoWiring.Arpu"))
                    : Money.Zero,
                // 解約率・品質指数の公表系列は `#85 hist` の群 A／B に枠だけがあり未実装
                // （P-3 と同根）。**§11.3 の式は用いない。**
                ChurnBps = 0,
                QualityIndexBps = 0,
                RfBps = m.RfBps,
                ErpBps = m.ErpBps,
                ReBps = m.ReBps,
                PiBps = EconParams.FxToBps(s.Pi),
                // **`#102 gdpi` の 2 つ目の消費者**（1 つ目はプール補充）。ppm → bps は 1/100。
                GdpIndexBps = s.GdpiPpm / 100,
                PoolK = poolK,
                S = s.S[company],
                NIpo = nIpo,
                GValBps = PriceFormation.GValBps(PriceFormation.GRawBps(
                    PriceFormation.SubscriberGrowthBps(s, company), EconParams.FxToBps(s.Pi))),
            };
        }
    }
}
