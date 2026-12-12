using System;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    /// <summary>
    /// 約定代金（32 §4.2 の `Ψ`／整数ポテンシャル）。**正本は 40-02 §2.2 であり本担当は所有しない。**
    /// 基準価格 `basePrice` の下で累積純吸収を `fromA → toA` へ動かすときの**総額（正）**を返す。
    ///
    /// **本担当の機構（ゲート・数量上限・没収・記帳・IPO 条件）は
    /// 「`|toA − fromA|` について単調非減少」であることしか使わない。**
    /// ∴ 価格インパクトの実装が入れ替わっても検査は成立する。
    /// </summary>
    public delegate Money ImpactAmount(Money basePrice, long sharesOutstanding, long fromA, long toA);

    /// <summary>
    /// 資本政策取引（32 §9）。自社株買い・増資・最低流通比率・段階的売出し。
    /// </summary>
    public static class CapitalActions
    {
        /// <summary>
        /// 資本政策取引を行える唯一の会社（＝ プレイヤー会社のスロット）。
        ///
        /// ### なぜ会社を限定するのか［拘束的］
        /// **`32` §5.7 と FR-606 により、上場 AI 競合は増資・公募・第三者割当・自社株買いのいずれも行わない。**
        /// ∴ **上場 AI 競合の発行済株式数 `S_j` はキャンペーンを通じて不変**であり、
        /// **これは §4.5 の補題 1（＝ FR-833 の唯一の支柱）が要求する前提である。**
        ///
        /// ### 実装上、これは<u>安全性の問題でもある</u>
        /// **`#50 auth_remaining`・`#51 auth_expiry`・`#52 auth_pending_tick`・`#56 listed_since` は
        /// いずれも会社次元を持たないスカラである**（`data/gamestate-catalog` §3.8）。
        /// ∴ **会社を検査しないと「プレイヤーが上場済み・枠が発効中」という<u>全体の</u>状態のまま
        /// AI 競合を対象とした資本政策が受理されてしまい**、`S_j = 0` の会社に対して
        /// `ImpactFunction`（`S ≤ 0` で例外）まで到達してティックが落ちる。
        /// </summary>
        public const int PlayerSlot = 0;

        /// <summary>
        /// 当該スロットが**プレイヤー会社**か。**判定は `Kind` で行う**（スロット番号ではない）——
        /// 「資本政策を行えるのはプレイヤーだけ」という規則そのものを書き、
        /// **I-7b（プレイヤー支配法人が常に 1）が毎ティック検査している性質に係留する。**
        /// `PlayerSlot` は既定の配置であって規則ではない。
        /// </summary>
        public static bool IsPlayer(WorldState s, int company)
            => company >= 0 && company < Dim.Companies
            && s.CompaniesArr[company].Kind == CompanyKind.Player;

        /// <summary>
        /// インパクトを持たない基準実装（`|Δ| × basePrice`）。**単調・凸性なし。**
        /// 40-02 §2.2 の `Ψ` が入るまでの座であり、**本担当の検査はこの実装に依存しない**
        /// （どの単調関数でも通る検査だけを書く）。
        /// </summary>
        public static readonly ImpactAmount NoImpact = (basePrice, s, fromA, toA) =>
        {
            long d = toA - fromA;
            if (d < 0) d = -d;
            return new Money(checked(basePrice.Raw * d));
        };

        public static readonly ImpactAmount ConvexWalk = (basePrice, s, fromA, toA) =>
            Money.Abs(ImpactFunction.CashDelta(basePrice, s, 0, toA - fromA, PriceParams.Lambda));

        // ── 最低流通株式比率（32 §14.1・40-02 §3.3）───────────────────────────
        /// <summary>
        /// `φ = (S − F^s − P) / S`。**`#54 pending_disposal`（P）は自己株式なので流通株に数えない**
        /// （東証の流通株式は自己株式を除く・判断 20261121-5b02d066 L5）。`S = 0` は未上場であり φ は定義されない（`false` を返す）。
        /// </summary>
        public static bool TryFloatRatioBps(long sharesOutstanding, long friendlyShares, out long bps)
            => TryFloatRatioBps(sharesOutstanding, friendlyShares, 0, out bps);

        public static bool TryFloatRatioBps(long sharesOutstanding, long friendlyShares, long pendingDisposal, out long bps)
        {
            if (sharesOutstanding <= 0) { bps = 0; return false; }
            long f = sharesOutstanding - friendlyShares - pendingDisposal;
            if (f < 0) f = 0;
            // 比率は切り捨て（32 §4.7 #12）
            bps = (long)DivRound.Div((Int128)f * 10_000, (Int128)sharesOutstanding, Rounding.Floor);
            return true;
        }

        /// <summary>
        /// `φ ≥ φ_min` の**厳密**判定（`Rational` 比較。固定小数点の丸め誤差を持ち込まない）。
        /// `(S − F^s − P)·10000 ≥ φ_min·S`。
        /// </summary>
        public static bool FloatRatioOk(long sharesOutstanding, long friendlyShares, in CapitalParams p)
            => FloatRatioOk(sharesOutstanding, friendlyShares, 0, in p);

        public static bool FloatRatioOk(long sharesOutstanding, long friendlyShares, long pendingDisposal, in CapitalParams p)
        {
            if (sharesOutstanding <= 0) return false;
            Int128 lhs = (Int128)(sharesOutstanding - friendlyShares - pendingDisposal) * 10_000;
            Int128 rhs = (Int128)p.PhiMinBps * sharesOutstanding;
            return lhs >= rhs;
        }

        // ── 期間あたりの自己株式取得量上限（32 §9.4）───────────────────────────
        /// <summary>`#53 buyback_recent` の書込スロット。長さ 4・head フィールドを持たないため `t mod 4`。</summary>
        public static int BuybackSlot(TickIndex t, in CapitalParams p)
            => ((t.Value % p.BuybackWindow) + p.BuybackWindow) % p.BuybackWindow;

        /// <summary>
        /// **次ティックのスロットを空ける**（`#53` は tick 印を持たないリングであるため）。
        /// **T13（三表確定より前・T1 より後）から毎ティック呼ぶ。**
        ///
        /// > **なぜ「当ティックのスロットを段の先頭で空ける」形にしないか**:
        /// > 空ける段が `T1`（発注の適用）より後だと、当ティックの取得数量を消してしまう。
        /// > `T0` は受理判定であり**副作用を持てない**（40-01 §5.2 規約 1）。
        /// > ∴ **末尾で次スロットを空ける。**
        /// > **これを呼ばないと `t+4` の時点で 4 ティック前の数量が窓に残り、上限が緩む** ——
        /// > **壊れ方が `t` に依存するため単一ティック検査では落ちない。**
        /// </summary>
        public static void RollBuybackWindow(WorldState s, TickIndex t, in CapitalParams p)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            int next = ((t.Value + 1) % p.BuybackWindow + p.BuybackWindow) % p.BuybackWindow;
            s.BuybackRecent[next] = 0;
        }

        /// <summary>直近 `BuybackWindow` ティックの自己株式取得数量の合計。</summary>
        public static long BuybackRecentSum(WorldState s, in CapitalParams p)
        {
            long sum = 0;
            for (int i = 0; i < p.BuybackWindow && i < s.BuybackRecent.Length; i++) sum += s.BuybackRecent[i];
            return sum;
        }

        /// <summary>窓あたりの取得量上限 `0.02 · S`（**切り捨て**。32 §4.7 #5）。</summary>
        public static long BuybackCapShares(long sharesOutstanding, in CapitalParams p)
            => sharesOutstanding <= 0 ? 0
             : (long)DivRound.Div((Int128)sharesOutstanding * p.BuybackCapBps, (Int128)10_000, Rounding.Floor);

        /// <summary>取得量上限の残（窓の残枠）。</summary>
        public static long BuybackHeadroom(WorldState s, int company, in CapitalParams p)
        {
            long cap = BuybackCapShares(s.S[company], in p);
            long used = BuybackRecentSum(s, in p);
            long left = cap - used;
            return left > 0 ? left : 0;
        }

        public static BuybackQuote QuoteBuyback(WorldState s, int company, long requested, TickIndex t,
                                                Money pHatPrev, in TradingParams tp, in CapitalParams cp,
                                                ImpactAmount impact, Money cashUsedThisTick = default)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (impact is null) throw new ArgumentNullException(nameof(impact));
            var q = new BuybackQuote();
            if (company < 0 || company >= Dim.Companies) { q.Reason = CapitalRejectReason.UnknownCompany; return q; }
            if (!IsPlayer(s, company)) { q.Reason = CapitalRejectReason.NotPlayerCompany; return q; }
            if (!s.ListedSince.HasValue) { q.Reason = CapitalRejectReason.NotListed; return q; }
            if (s.S[company] <= 0) { q.Reason = CapitalRejectReason.NotListed; return q; }
            if (requested <= 0) { q.Reason = CapitalRejectReason.NonPositive; return q; }
            if (TradingBlackout.IsBlackout(s, t)
                && TradingBlackout.IsProhibitedDuringBlackout(CapitalOperation.Buyback))
            { q.Reason = CapitalRejectReason.Blackout; return q; }

            Money pPrev = ImpactFunction.MarketPrice(pHatPrev, s.S[company], s.CumAbsorb[company], PriceParams.Lambda);
            Money adverse = TradingReferencePrice.AdverseBase(s, company, pPrev, CapitalSide.Acquire, in tp);
            q.BasePrice = ApplySpread(adverse, tp.HSpreadBps, up: true);

            long cash = s.Cash[company].Raw - cashUsedThisTick.Raw;
            if (cash < 0) cash = 0;
            long headroom = BuybackHeadroom(s, company, in cp);
            long cap = requested < headroom ? requested : headroom;
            long qTick = ImpactFunction.QTick(s.S[company]);
            if (qTick < cap) cap = qTick;
            if (cap <= 0) { q.Reason = CapitalRejectReason.BuybackRateCap; return q; }

            // ラムダは `in` 引数を捕捉できない（CS1628）ため、ローカルへ写してから閉包へ渡す。
            CapitalParams cpv = cp;
            TradingParams tpv = tp;
            Money basePrice = q.BasePrice;
            Fx lambda = PriceParams.Lambda;
            long fromA = s.CumAbsorb[company];
            long sharesOutstanding = s.S[company];
            long n = Truncate(cap, k =>
            {
                if (!ImpactFunction.InDomain(lambda, fromA + k, sharesOutstanding - k)) return false;
                if (!FloatRatioOk(s.S[company] - k, s.FriendlyShares[company], s.PendingDisposal, in cpv)) return false;
                Money pay = PayFor(s, company, k, basePrice, in tpv, impact);
                return pay.Raw <= cash;
            });
            if (n <= 0)
            {
                q.Reason = FloatRatioOk(s.S[company] - 1, s.FriendlyShares[company], s.PendingDisposal, in cp)
                    ? CapitalRejectReason.InsufficientCash : CapitalRejectReason.FloatRatioGuard;
                return q;
            }

            q.Shares = n;
            q.Pay = PayFor(s, company, n, q.BasePrice, in tp, impact);
            q.Truncated = n < requested;
            q.Reason = CapitalRejectReason.None;
            return q;
        }

        public static Money PayFor(WorldState s, int company, long n, Money basePrice,
                                   in TradingParams tp, ImpactAmount impact)
        {
            Money gross = impact(basePrice, s.S[company], s.CumAbsorb[company], s.CumAbsorb[company] + n);
            return gross + ImpactFunction.Fee(gross, PoolPositionLimits.TotalAssets(s, company));
        }

        /// <summary>
        /// 自社株買いの適用（40-02 §3.2）［拘束的］。
        /// ```
        /// E-01 −Pay(n) / A-01 −Pay(n)   fs = S5、cf = Financing
        /// ＋ A-11 +Pay(n)               fs = S5   ★プール側の脚（買い手はプール）
        /// #42 S −= n                    ★即時消却。金庫株を持たない（FR-869）
        /// #53 buyback_recent に n を追記
        /// ```
        /// **`A-11` の脚を落とすと I-5（全主体の現金保存）が破れる**（42 §7.6 は `S5 → E-01・A-01・A-11`）。
        /// </summary>
        public static void ApplyBuyback(WorldState s, LedgerBuffer buf, int company, in BuybackQuote q,
                                        TickIndex t, in CapitalParams cp)
        {
            if (q.Reason != CapitalRejectReason.None || q.Shares <= 0) return;
            var co = new EntityId(company + 1);
            int sec = CashPaths.Section(FsCode.S5, Account.E01_PaidInCapital);   // Financing
            Ledger.Ledger.PostPair(buf, co, Account.E01_PaidInCapital, Account.A01_Cash, q.Pay, FsCode.S5, sec);
            Ledger.Ledger.Post(buf, new JournalEntry(
                EntityId.None, Account.A11_AiInvestorPoolCash, q.Pay, FsCode.S5), sec);

            s.S[company] -= q.Shares;                                  // 即時消却（金庫株を持たない）
            s.CumAbsorb[company] += q.Shares;
            s.BuybackRecent[BuybackSlot(t, in cp)] += q.Shares;

            // (A) の対象取引 A7（買い・自社株）
            TradingShortSwing.Record(s, t, TradeKind.A7, co, q.Shares,
                TradingShortSwing.NetUnitPrice(q.Pay, q.Shares, isSell: false));
        }

        public static Money BuybackCashUsedThisTick(LedgerBuffer buf, EntityId company)
        {
            if (buf is null) throw new ArgumentNullException(nameof(buf));
            Money used = Money.Zero;
            for (int i = 0; i < buf.Count; i++)
            {
                JournalEntry e = buf.At(i);
                if (e.Fs == FsCode.S5 && e.Company == company && e.Account == Account.A01_Cash)
                    used -= e.Amount;   // `A-01` の脚は負（流出）。消費額は正で積算する。
            }
            return used;
        }

        public static IssueQuote QuoteIssue(WorldState s, int company, long requested, TickIndex t,
                                            Money pHatPrev, in TradingParams tp, in CapitalParams cp,
                                            ImpactAmount impact, bool thirdParty = false,
                                            PoolEngine.PoolBudget? budget = null)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (impact is null) throw new ArgumentNullException(nameof(impact));
            var q = new IssueQuote { ThirdParty = thirdParty };
            if (company < 0 || company >= Dim.Companies) { q.Reason = CapitalRejectReason.UnknownCompany; return q; }
            if (!IsPlayer(s, company)) { q.Reason = CapitalRejectReason.NotPlayerCompany; return q; }
            if (!s.ListedSince.HasValue) { q.Reason = CapitalRejectReason.NotListed; return q; }
            if (s.S[company] <= 0) { q.Reason = CapitalRejectReason.NotListed; return q; }
            if (requested <= 0) { q.Reason = CapitalRejectReason.NonPositive; return q; }
            if (TradingBlackout.IsBlackout(s, t)
                && TradingBlackout.IsProhibitedDuringBlackout(CapitalOperation.IssueEquity))
            { q.Reason = CapitalRejectReason.Blackout; return q; }

            long available = CapitalAuthorization.AvailableAt(s, t, in cp);
            if (available <= 0) { q.Reason = CapitalRejectReason.NoAuthorizedCapital; return q; }
            if (requested > available) { q.Reason = CapitalRejectReason.AuthorizedCapitalExceeded; return q; }

            Money pPrev = ImpactFunction.MarketPrice(pHatPrev, s.S[company], s.CumAbsorb[company], PriceParams.Lambda);
            Money adverse = TradingReferencePrice.AdverseBase(s, company, pPrev, CapitalSide.Issue, in tp);
            Money afterSpread = ApplySpread(adverse, tp.HSpreadBps, up: false);
            q.BasePrice = ApplySpread(afterSpread, cp.DIssBps, up: false);

            Money poolCap = budget is null ? PoolAcceptanceCap(s.Pool, in cp) : budget.Remaining;
            // ラムダは `in` 引数を捕捉できない（CS1628）ため、ローカルへ写す。
            TradingParams tpv = tp;
            Money basePrice = q.BasePrice;
            long qTick = ImpactFunction.QTick(s.S[company]);
            long searchCap = requested < qTick ? requested : qTick;
            Fx lambda = PriceParams.Lambda;
            long fromA = s.CumAbsorb[company];
            long sharesOutstanding = s.S[company];
            long m = Truncate(searchCap, k =>
            {
                if (!ImpactFunction.InDomain(lambda, fromA - k, sharesOutstanding + k)) return false;
                return RcvFor(s, company, k, basePrice, in tpv, impact).Raw <= poolCap.Raw;
            });
            if (m <= 0) { q.Reason = CapitalRejectReason.PoolCapacity; return q; }

            q.Shares = m;
            q.Rcv = RcvFor(s, company, m, q.BasePrice, in tp, impact);
            q.Truncated = m < requested;
            q.Reason = CapitalRejectReason.None;
            return q;
        }

        public static Money RcvFor(WorldState s, int company, long m, Money basePrice,
                                   in TradingParams tp, ImpactAmount impact)
        {
            Money gross = impact(basePrice, s.S[company], s.CumAbsorb[company], s.CumAbsorb[company] - m);
            Money rcv = gross - ImpactFunction.Fee(gross, PoolPositionLimits.TotalAssets(s, company));
            return rcv.Raw < 0 ? Money.Zero : rcv;
        }

        public static Money PoolAcceptanceCap(Money pool, in CapitalParams p)
            => PoolEngine.OmegaCap(pool, p.OmegaLiqBps);

        public static void ApplyIssue(WorldState s, LedgerBuffer buf, int company, in IssueQuote q, TickIndex t,
                                      PoolEngine.PoolBudget? budget = null)
        {
            if (q.Reason != CapitalRejectReason.None || q.Shares <= 0) return;
            budget?.Take(q.Rcv);                 // ω_liq の共有枠を食い減らす（32 §5.3）
            var co = new EntityId(company + 1);
            int sec = CashPaths.Section(FsCode.F3, Account.E01_PaidInCapital);   // Financing
            Ledger.Ledger.PostPair(buf, co, Account.A01_Cash, Account.E01_PaidInCapital, q.Rcv, FsCode.F3, sec);
            Ledger.Ledger.Post(buf, new JournalEntry(
                EntityId.None, Account.A11_AiInvestorPoolCash, -q.Rcv, FsCode.F3), sec);

            s.S[company] += q.Shares;              // F^s は不変 → φ は上昇（希薄化）
            s.CumAbsorb[company] -= q.Shares;
            CapitalAuthorization.Consume(s, q.Shares);

            // (A) の対象取引 A3（公募）／A4（第三者割当）—— いずれも「売り」
            TradingShortSwing.Record(s, t, q.ThirdParty ? TradeKind.A4 : TradeKind.A3, co, q.Shares,
                TradingShortSwing.NetUnitPrice(q.Rcv, q.Shares, isSell: true));

            s.EquityIssueCount++;
        }

        // ── §9.6 段階的売出し（処分待ち株式）──────────────────────────────
        /// <summary>1 ティックあたりの売出し上限 `0.02 · S`（32 §9.6。**切り捨て**）。</summary>
        public static long DisposalPerTickCap(long sharesOutstanding, in CapitalParams p)
            => sharesOutstanding <= 0 ? 0
             : (long)DivRound.Div((Int128)sharesOutstanding * p.DisposalPerTickBps, (Int128)10_000, Rounding.Floor);

        /// <summary>
        /// M&amp;A 加入時の消却可能数量 `n_cancel`（32 §9.6 ③）
        /// ＝ `(S − F^s − n)/(S − n) ≥ φ_min` を満たす最大の `n`（`n ≤ n_a`）。
        /// **残り `n_a − n_cancel` は処分待ち株式（`#54`）として段階的売出しへ回る**（FR-865）。
        /// </summary>
        public static long CancellableShares(long sharesOutstanding, long friendlyShares, long na, in CapitalParams p)
        {
            if (na <= 0) return 0;
            CapitalParams pv = p;   // ラムダは `in` 引数を捕捉できない（CS1628）
            return Truncate(na, n => FloatRatioOk(sharesOutstanding - n, friendlyShares, in pv));
        }

        /// <summary>
        /// **プール枯渇時の帰結（FR-866・32 §9.6）**: 売出しが約定しない場合、
        /// **消却も上場廃止も発生させず、処分待ち状態を維持する。**
        /// 完了期限（20 ティック）を過ぎても未処分が残る場合は**期限を延長**する
        /// （期限超過を上場廃止のトリガにしない —— それは §14 の到達不能性を壊す）。
        /// </summary>
        public static void ExtendDisposalDeadlineIfNeeded(WorldState s, TickIndex t, in CapitalParams p)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (s.PendingDisposal <= 0) { s.DisposalDeadline = null; return; }
            if (!s.DisposalDeadline.HasValue)
            { s.DisposalDeadline = new TickIndex(t.Value + p.DisposalDeadline); return; }
            if (t.Value >= s.DisposalDeadline.Value.Value)
                s.DisposalDeadline = new TickIndex(t.Value + p.DisposalDeadline);   // 延長する（上場廃止にしない）
        }

        /// <summary>
        /// **段階的売出しの執行**（`32` §9.6・FR-865・FR-866。`T13` から毎ティック呼ぶ）。
        ///
        /// ```
        /// n = DelistingGuard.DisposalThisTick(pending, S, poolAcceptedValue, basePrice)
        /// n > 0 なら: 現金は F3 と同型（A-01 +Rcv／E-01 +Rcv、A-11 −Rcv）で記帳し、
        ///            #54 pending_disposal −= n、完了なら #55 disposal_deadline を null に戻す
        /// ```
        ///
        /// ### 基準価格 —— `d_iss` を適用しない［拘束的］
        /// `32` §8.2 の表は「株式を市場へ出す側（増資・公募・第三者割当・**§9.6 の段階的売出し**）」を
        /// 一括りに `min(R_t, P_t)` としているが、`d_iss`（発行ディスカウント）は §9.2 の増資だけに
        /// 課される追加費用であり、§9.6 の適用機構表（FR-813 のインパクト・FR-828(A)・FR-840/841(D)）にも
        /// 現れない。∴ 基準価格は `min(R_t,P_t)` に `h_spread` のみを適用する（`CapitalSide.Issue` の
        /// 不利側丸めで十分不利側）。
        ///
        /// ### `ω_liq` の共有枠 —— F3・F4-a・F5 と食い合う［拘束的］
        /// `IpoExecution.Apply` の doc が明記するとおり `32` §5.5（FR-816）は
        /// 「増資・公募・第三者割当・IPO・**段階的売出し**は、いずれも §5.3 の受容規則を通る」と定める。
        /// ∴ 本メソッドは `budget`（`TickCtx.PoolBudget`）を消費する。**枠が尽きていれば
        /// `DisposalThisTick` 自体が `n` を切り下げる**（`IpoExecution.Apply` と異なり部分約定してよい
        /// —— §9.6 は「段階的」であり全量一括執行を要求しない）。
        ///
        /// ### `rcv ≤ budget.Remaining` の保証
        /// `DisposalThisTick` の `byPool` は `poolAcceptedValue / basePrice`（線形・切り捨て）で `n` を
        /// 抑える。`impact` は凸（§4.2）であり売り方向の実収は基準価格より必ず低い
        /// （`n·basePrice ≥ RcvFor(n)`）。∴ `poolAcceptedValue` に `budget.Remaining` を渡せば
        /// `RcvFor(n) ≤ n·basePrice ≤ poolAcceptedValue = budget.Remaining` が同じ `basePrice` を
        /// 双方に渡す限り常に成り立ち、`budget.Take` が枠を超えて食い減らすことはない。
        ///
        /// ### (D-2) ブラックアウトの対象外
        /// `TradingBlackout.CapitalOperation.SecondaryDisposal` は `IsProhibitedDuringBlackout` で
        /// `false`（`32` §8.4 の禁止列挙に無い）。強制売出しであり待たせる理由がないため、
        /// 本メソッドはブラックアウト判定を行わない。
        ///
        /// ### 対象会社 —— 常にプレイヤー（`#54`／`#55` は会社次元を持たないスカラ）
        /// 「自社株」の処分待ちはプレイヤー会社にしか生じない（`32` §5.7・E13 決着により
        /// AI 競合は自社株を保有しない）。`IsPlayer` で確認し、上場前は何もしない。
        /// </summary>
        public static long ApplyStagedDisposal(WorldState s, LedgerBuffer buf, TickIndex t,
                                               in TradingParams tp, in CapitalParams cp,
                                               ImpactAmount impact, PoolEngine.PoolBudget? budget = null)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (impact is null) throw new ArgumentNullException(nameof(impact));
            if (s.PendingDisposal <= 0) return 0;
            int company = PlayerSlot;
            if (!IsPlayer(s, company) || !s.ListedSince.HasValue || s.S[company] <= 0) return 0;

            Money pPrev = ImpactFunction.MarketPrice(s.PHat[company], s.S[company], s.CumAbsorb[company], PriceParams.Lambda);
            Money adverse = TradingReferencePrice.AdverseBase(s, company, pPrev, CapitalSide.Issue, in tp);
            Money basePrice = ApplySpread(adverse, tp.HSpreadBps, up: false);

            Money poolAcceptedValue = budget?.Remaining ?? PoolAcceptanceCap(s.Pool, in cp);
            long n = DelistingGuard.DisposalThisTick(s.PendingDisposal, s.S[company], poolAcceptedValue, basePrice);
            long qTick = ImpactFunction.QTick(s.S[company]);
            if (qTick < n) n = qTick;
            if (n > 0)
            {
                Fx lambda = PriceParams.Lambda;
                long fromA = s.CumAbsorb[company];
                long sharesOutstanding = s.S[company];
                long domainCap = Truncate(n, k => ImpactFunction.InDomain(lambda, fromA - k, sharesOutstanding));
                if (domainCap < n) n = domainCap;
            }
            if (n <= 0) return 0;

            Money rcv = RcvFor(s, company, n, basePrice, in tp, impact);
            budget?.Take(rcv);

            var co = new EntityId(company + 1);
            int sec = CashPaths.Section(FsCode.F3, Account.E01_PaidInCapital);   // Financing
            Ledger.Ledger.PostPair(buf, co, Account.A01_Cash, Account.E01_PaidInCapital, rcv, FsCode.F3, sec);
            Ledger.Ledger.Post(buf, new JournalEntry(
                EntityId.None, Account.A11_AiInvestorPoolCash, -rcv, FsCode.F3), sec);

            s.PendingDisposal -= n;
            s.CumAbsorb[company] -= n;             // #45 A（大域累積純吸収）。売り方向 ＝ 負（32 §4.2）
            if (s.PendingDisposal <= 0) s.DisposalDeadline = null;   // 完了。ExtendDisposalDeadlineIfNeeded と整合

            // (A) の対象取引 A6（§9.6 の段階的売出し・強制売出し。§7.4 により没収対象に含める）
            TradingShortSwing.Record(s, t, TradeKind.A6, co, n,
                TradingShortSwing.NetUnitPrice(rcv, n, isSell: true));

            return n;
        }

        // ── 補助 ────────────────────────────────────────────────────────
        /// <summary>
        /// **全判定を満たす最大の整数数量**を返す二分探索（40-02 §2.3.1 の規律）。
        /// `feasible` は `q` について**単調非増加**でなければならない。
        /// `O(log q)` で終端し、結果は入力のみの関数である。
        /// </summary>
        public static long Truncate(long requested, Func<long, bool> feasible)
        {
            if (requested <= 0) return 0;
            long lo = 0, hi = requested;                 // q = 0 は常に feasible
            while (lo < hi)
            {
                long mid = lo + (hi - lo + 1) / 2;       // 上側中点
                if (feasible(mid)) lo = mid; else hi = mid - 1;
            }
            return lo;
        }

        /// <summary>`B · (1 ± bps)`。**取得側は切り上げ・出す側は切り捨て**（いずれもプレイヤー不利側）。</summary>
        public static Money ApplySpread(Money b, long bps, bool up)
        {
            Int128 num = (Int128)b.Raw * (up ? 10_000 + bps : 10_000 - bps);
            return new Money(DivRound.NarrowToInt64(
                DivRound.Div(num, (Int128)10_000, up ? Rounding.Ceiling : Rounding.Floor),
                "CapitalActions.ApplySpread"));
        }
    }

    /// <summary>自社株買いの見積り（FR-823: 発注前に正確な数値を表示できること）。</summary>
    public struct BuybackQuote
    {
        public long Shares;
        public Money Pay;
        public Money BasePrice;
        public bool Truncated;
        public CapitalRejectReason Reason;
    }

    /// <summary>増資の見積り。</summary>
    public struct IssueQuote
    {
        public long Shares;
        public Money Rcv;
        public Money BasePrice;
        public bool Truncated;
        public bool ThirdParty;
        public CapitalRejectReason Reason;
    }

    /// <summary>資本政策取引の拒否理由。</summary>
    public enum CapitalRejectReason
    {
        None = 0,
        UnknownCompany = 1,
        NonPositive = 2,
        /// <summary>(D-2) ブラックアウト（32 §8.4）。</summary>
        Blackout = 3,
        /// <summary>上場前（FR-704。上場前は `R_t`・`P_t` が未定義）。</summary>
        NotListed = 4,
        /// <summary>発行承認枠が無い（32 §9.3）。</summary>
        NoAuthorizedCapital = 5,
        /// <summary>発行承認枠を超える発行（**拒否**。枠は離散的な決議事項であり部分執行しない）。</summary>
        AuthorizedCapitalExceeded = 6,
        /// <summary>`ω_liq · Pool_t` を超える払込（32 §5.5）。</summary>
        PoolCapacity = 7,
        /// <summary>期間あたり取得量上限（32 §9.4）。</summary>
        BuybackRateCap = 8,
        /// <summary>最低流通株式比率ガード（32 §14.1）。</summary>
        FloatRatioGuard = 9,
        InsufficientCash = 10,
        /// <summary>
        /// **プレイヤー会社以外は資本政策を行わない**（32 §5.7・FR-606）。
        /// **`S_j` の不変性は §4.5 の補題 1 の前提であり、FR-833 の上限の支柱である。**
        /// </summary>
        NotPlayerCompany = 11,
    }
}
