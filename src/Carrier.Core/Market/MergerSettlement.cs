using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    /// <summary>M&amp;A 決済の受理拒否理由。</summary>
    public enum MergerSettleRejection
    {
        None = 0,
        /// <summary>対象スロットが不正・非上場・非稼働。</summary>
        TargetNotEligible = 1,
        /// <summary>AT-17b: 同一 20 ティック期間内に 2 件目。</summary>
        OnePerEpoch = 2,
        /// <summary>対価を支払う現金が無い（`docs/core/stock-market.md` §5.2 のカウンターパーティ実在要求の裏返し）。</summary>
        InsufficientCash = 3,
        TargetHasRestrictedCash = 4,
        /// <summary>買収先が持つ自社株を取り込むと流通株式比率が φ_min（25%）を割る（§14.2 E4・DelistingGuard.MergerKeepsGuard）。</summary>
        FloatGuard = 5,
        AcquirerOrTargetSlotNotResolvable = 6,
        AcquirerOrTargetHasNoSharesOutstanding = 7,
    }

    /// <summary>
    /// **同一ティックの単一スナップショット**（`docs/core/detailed-design/40-02-market.md` §5.2・`docs/core/balance-sheet.md` §8.6.1［確定］）。
    ///
    /// > **`C_t` と `NA_t` は<u>同一ティック `t` の同一スナップショット</u>から算出する。**
    /// > **評価時点がずれると差分が採取可能になる**（価格を固定してから被取得社の簿価を動かす／
    /// > 簿価を確認してから価格の確定を待つ、の**双方向**）。
    ///
    /// ### 型で保証していること
    /// <see cref="MergerSettlement.Consideration"/> も <see cref="MergerSettlement.NetAssets"/> も
    /// **`WorldState` を引数に取らず、本スナップショットしか読まない。**
    /// ∴ 「途中で状態を変更してから `NA` を読む」変異は**構成上起こりえない。**
    /// 検査点 V-A2 の変異テストは、`WorldState` を読み直す誤実装（陽性対照）が
    /// 実際に差分を生むことを同一テスト内で示す。
    /// </summary>
    public sealed class MergerSnapshot
    {
        public readonly TickIndex Tick;
        public readonly int AcquirerSlot;
        public readonly int TargetSlot;
        public readonly EntityId Acquirer;
        public readonly EntityId Target;

        /// <summary>`S_target`（被取得社の発行済株式数）。</summary>
        public readonly long TargetShares;
        /// <summary>買収側が既に市場で取得済みの株数 `hold[target]`。</summary>
        public readonly long AlreadyHeld;
        /// <summary>**不利側基準 `B_t = max(R_t, P_t)`**（`docs/core/stock-market.md` §8.2・§10.2）。</summary>
        public readonly Money BasisB;
        /// <summary>買収先が保有していた**買収側の自社株** `n_a`（FR-863。§14.2 E13 により通常 0）。</summary>
        public readonly long SelfSharesHeldByTarget;
        /// <summary>`P^self_t`（買収側の市場価格）。</summary>
        public readonly Money SelfPrice;
        /// <summary>被取得社の勘定残高の複製（借方正・43 科目）。`NA_t` と吸収仕訳の唯一の入力。</summary>
        public readonly Money[] TargetAccounts;

        public MergerSnapshot(TickIndex tick, int acquirerSlot, int targetSlot,
                              EntityId acquirer, EntityId target,
                              long targetShares, long alreadyHeld, Money basisB,
                              long selfSharesHeldByTarget, Money selfPrice, Money[] targetAccounts)
        {
            Tick = tick; AcquirerSlot = acquirerSlot; TargetSlot = targetSlot;
            Acquirer = acquirer; Target = target;
            TargetShares = targetShares; AlreadyHeld = alreadyHeld; BasisB = basisB;
            SelfSharesHeldByTarget = selfSharesHeldByTarget; SelfPrice = selfPrice;
            TargetAccounts = targetAccounts;
        }

        /// <summary>未取得株数 `S_target − hold_target`（非負）。</summary>
        public long UntakenShares
        {
            get { long n = TargetShares - AlreadyHeld; return n > 0 ? n : 0; }
        }
    }

    /// <summary>決済の結果（判定記録・事象・検査の入力）。</summary>
    public readonly struct MergerSettleResult : System.IEquatable<MergerSettleResult>
    {
        public MergerSettleRejection Rejection { get; }
        public Money Consideration { get; }
        public Money NetAssets { get; }
        public Money Goodwill { get; }
        public Money NegativeGoodwill { get; }
        public long SelfSharesCancelled { get; }
        public long SelfSharesToDisposal { get; }
        public MergerSettleResult(MergerSettleRejection Rejection, Money Consideration, Money NetAssets, Money Goodwill, Money NegativeGoodwill, long SelfSharesCancelled, long SelfSharesToDisposal)
        {
            this.Rejection = Rejection;
            this.Consideration = Consideration;
            this.NetAssets = NetAssets;
            this.Goodwill = Goodwill;
            this.NegativeGoodwill = NegativeGoodwill;
            this.SelfSharesCancelled = SelfSharesCancelled;
            this.SelfSharesToDisposal = SelfSharesToDisposal;
        }
        public void Deconstruct(out MergerSettleRejection Rejection, out Money Consideration, out Money NetAssets, out Money Goodwill, out Money NegativeGoodwill, out long SelfSharesCancelled, out long SelfSharesToDisposal)
        {
            Rejection = this.Rejection;
            Consideration = this.Consideration;
            NetAssets = this.NetAssets;
            Goodwill = this.Goodwill;
            NegativeGoodwill = this.NegativeGoodwill;
            SelfSharesCancelled = this.SelfSharesCancelled;
            SelfSharesToDisposal = this.SelfSharesToDisposal;
        }
        public bool Equals(MergerSettleResult other) => System.Collections.Generic.EqualityComparer<MergerSettleRejection>.Default.Equals(Rejection, other.Rejection) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Consideration, other.Consideration) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(NetAssets, other.NetAssets) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(Goodwill, other.Goodwill) && System.Collections.Generic.EqualityComparer<Money>.Default.Equals(NegativeGoodwill, other.NegativeGoodwill) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(SelfSharesCancelled, other.SelfSharesCancelled) && System.Collections.Generic.EqualityComparer<long>.Default.Equals(SelfSharesToDisposal, other.SelfSharesToDisposal);
        public override bool Equals(object? obj) => obj is MergerSettleResult other && Equals(other);
        public override int GetHashCode() { unchecked { return ((((((System.Collections.Generic.EqualityComparer<MergerSettleRejection>.Default.GetHashCode(Rejection!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Consideration!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(NetAssets!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(Goodwill!)) * -1521134295 + System.Collections.Generic.EqualityComparer<Money>.Default.GetHashCode(NegativeGoodwill!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(SelfSharesCancelled!)) * -1521134295 + System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(SelfSharesToDisposal!); } }
        public static bool operator ==(MergerSettleResult left, MergerSettleResult right) => left.Equals(right);
        public static bool operator !=(MergerSettleResult left, MergerSettleResult right) => !left.Equals(right);
        public override string ToString() => $"MergerSettleResult {{ Rejection = {Rejection}, Consideration = {Consideration}, NetAssets = {NetAssets}, Goodwill = {Goodwill}, NegativeGoodwill = {NegativeGoodwill}, SelfSharesCancelled = {SelfSharesCancelled}, SelfSharesToDisposal = {SelfSharesToDisposal} }}";
        public bool Accepted => Rejection == MergerSettleRejection.None;
    
    }

    public static class MergerSettlement
    {
        // ══ §10.2 対価 ═══════════════════════════════════════════════════════

        /// <summary>
        /// **対価 `C_t`**（`docs/core/stock-market.md` §10.2・`docs/core/balance-sheet.md` §8.6.1）。
        /// **丸めは切り上げ**（支払は多く。`docs/core/stock-market.md` §4.7 #9）。中間は `Int128`。
        /// **スナップショットしか読まない**（V-A2）。**乱数を引かない**（V-A1・FR-822）。
        /// </summary>
        public static Money Consideration(MergerSnapshot snap)
        {
            if (snap is null) throw new ArgumentNullException(nameof(snap));
            // Σ_{未取得株} B_t · (1 + π)
            Int128 num = (Int128)snap.UntakenShares * snap.BasisB.Raw * (PoolParams.Bp + PoolParams.PiPremiumBp);
            long control = DivRound.NarrowToInt64(
                DivRound.Div(num, (Int128)PoolParams.Bp, Rounding.Ceiling), "MergerSettlement.Consideration");
            // ＋ n_a · P^self_t（**プレミアムを掛けない**。§10.2 の式のとおり）
            Int128 selfLeg = (Int128)snap.SelfSharesHeldByTarget * snap.SelfPrice.Raw;
            return new Money(checked(control + DivRound.NarrowToInt64(selfLeg, "MergerSettlement.SelfLeg")));
        }

        /// <summary>
        /// **`π` が取得済み持分に依存しないこと**（FR-882）の測点。
        /// `θ` を渡しても値が変わらない**定数関数**であることを検査が確かめる。
        /// </summary>
        public static long PremiumBp(long acquiredThetaBp) => PoolParams.PiPremiumBp;

        /// <summary>
        /// **受入純資産簿価 `NA_t`** ＝ 被取得社の資産合計 − 負債合計（`docs/core/balance-sheet.md` §8.6.1）。
        /// 借方正では資産が正・負債が負であるため、**両ブロックの単純合計**が `NA` になる。
        /// 免許は LIC-BS 適用後の簿価（`docs/core/balance-sheet.md` §8.1.1）—— 被取得社の帳簿価額そのもの。
        /// </summary>
        public static Money NetAssets(MergerSnapshot snap)
        {
            if (snap is null) throw new ArgumentNullException(nameof(snap));
            Money na = Money.Zero;
            for (int a = 0; a < Dim.Accounts; a++)
            {
                Account acct = AccountInfo.All[a];
                if (IsAssetOrLiability(acct)) na += snap.TargetAccounts[a];
            }
            return na;
        }

        /// <summary>資産（1〜13）・負債（21〜24）。純資産（31〜33）と損益（41〜63）は含めない。</summary>
        public static bool IsAssetOrLiability(Account a)
            => ((int)a >= 1 && (int)a <= 13) || ((int)a >= 21 && (int)a <= 24);

        /// <summary>純資産（`E-01`〜`E-03`）。</summary>
        public static bool IsEquity(Account a) => (int)a >= 31 && (int)a <= 33;

        /// <summary>
        /// `G = C − NA`（正 ＝ のれん `A-12`／負 ＝ 負ののれん `L-04`）。
        /// **`C`・`NA` とも整数のため差も整数であり、丸めは発生しない**（`docs/core/balance-sheet.md` §8.6.1）。
        /// </summary>
        public static Money GoodwillDiff(MergerSnapshot snap) => Consideration(snap) - NetAssets(snap);

        // ══ §10.3 経路単調性（FR-883）════════════════════════════════════════

        /// <summary>
        /// **`dT/dθ ≥ 0 ⟺ λ ≥ π / ((1+π)(1−θ))`**（`docs/core/stock-market.md` §10.3）。
        ///
        /// ### なぜ `exp` を経由しないか［重要］
        /// §10.3 の導出は
        /// `dT/dθ = P̂ S e^{λθ} · [ (1+π) λ (1−θ) − π ]` であり、`P̂ S e^{λθ} > 0` は無条件に成り立つ。
        /// ∴ **単調性は角括弧の中身の符号だけで決まり、`exp` を評価する必要がない。**
        /// 整数の厳密比較で判定できるため、**丸め誤差が結論に混入しない。**
        /// （`exp` 経由の数値掃引は `PriceMath.Exp` の誤差が単調性の判定に紛れ込む。）
        /// </summary>
        public static bool PathMonotonicityHoldsAt(long thetaBp)
        {
            Int128 lhs = (Int128)(PoolParams.Bp + PoolParams.PiPremiumBp)
                       * PoolParams.LambdaBp * (PoolParams.Bp - thetaBp);
            Int128 rhs = (Int128)PoolParams.PiPremiumBp * PoolParams.Bp * PoolParams.Bp;
            return lhs >= rhs;
        }

        /// <summary>
        /// 束縛的なのは `θ = θ_max`（右辺は `θ` について増加）。
        /// **採用値での余裕**を bp で返す（`lhs/rhs − 1`）。`docs/core/stock-market.md` §10.3 は 31.2% と記す。
        /// </summary>
        public static long PathMonotonicityMarginBp()
        {
            Int128 lhs = (Int128)(PoolParams.Bp + PoolParams.PiPremiumBp)
                       * PoolParams.LambdaBp * (PoolParams.Bp - PoolParams.ThetaMaxBp);
            Int128 rhs = (Int128)PoolParams.PiPremiumBp * PoolParams.Bp * PoolParams.Bp;
            if (rhs == Int128.Zero) return 0;
            return DivRound.NarrowToInt64(
                DivRound.Div((lhs - rhs) * PoolParams.Bp, rhs, Rounding.Floor),
                "MergerSettlement.PathMonotonicityMarginBp");
        }

        /// <summary>
        /// §10.3 が要求する `λ` の下限 `π / ((1+π)(1−θ_max))` を bp で（切り上げ ＝ 保守側）。
        /// `θ_max = 25%`・`π = 25%` で **2,667 bp（0.26667）**。採用値 `λ = 3,500 bp`。
        /// </summary>
        public static long RequiredLambdaBp(long thetaMaxBp)
            => DivRound.NarrowToInt64(
                   DivRound.Div((Int128)PoolParams.PiPremiumBp * PoolParams.Bp * PoolParams.Bp,
                                (Int128)(PoolParams.Bp + PoolParams.PiPremiumBp) * (PoolParams.Bp - thetaMaxBp),
                                Rounding.Ceiling),
                   "MergerSettlement.RequiredLambdaBp");

        // ══ スナップショットの採取 ════════════════════════════════════════════

        public static MergerSnapshot Capture(WorldState s, int acquirerSlot, int targetSlot,
                                             long selfSharesHeldByTarget, in TradingParams tp)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (acquirerSlot < 0 || acquirerSlot >= Dim.Companies)
                throw new ArgumentOutOfRangeException(nameof(acquirerSlot));
            if (targetSlot < 0 || targetSlot >= Dim.Companies)
                throw new ArgumentOutOfRangeException(nameof(targetSlot));

            Money pTarget = IssuerAbsorption.MarketPriceOfOrPHat(s, targetSlot);
            Money basis = TradingReferencePrice.AdverseBase(
                s, targetSlot, pTarget, CapitalSide.Acquire, in tp);

            Money pSelf = IssuerAbsorption.MarketPriceOfOrPHat(s, acquirerSlot);

            var accounts = new Money[Dim.Accounts];
            for (int a = 0; a < Dim.Accounts; a++)
                accounts[a] = s.Accounts[WorldState.IdxCA(targetSlot, a)];

            return new MergerSnapshot(
                s.Tick, acquirerSlot, targetSlot,
                s.CompaniesArr[acquirerSlot].Id, s.CompaniesArr[targetSlot].Id,
                s.S[targetSlot], s.Hold[targetSlot], basis,
                selfSharesHeldByTarget, pSelf, accounts);
        }

        // ══ 記帳 ═════════════════════════════════════════════════════════════

        /// <summary>
        /// **対価の 2 つの現金脚**（`docs/core/detailed-design/40-02-market.md` §5.1［拘束的］）。
        /// `#48 pool` へ直接代入しない —— 残高反映は `T15` の集計に一本化する。
        /// </summary>
        public static void PostConsideration(LedgerBuffer buf, EntityId acquirer, Money c)
        {
            if (c.Raw <= 0) return;
            EconomyLedger.ValidateLeg(FsCode.S10, Account.A01_Cash);
            EconomyLedger.ValidateLeg(FsCode.S10, Account.A11_AiInvestorPoolCash);
            const int sec = CfSectionId.Investing;
            Ledger.Ledger.Post(buf, new JournalEntry(acquirer, Account.A01_Cash, -c, FsCode.S10), sec);
            Ledger.Ledger.Post(buf, new JournalEntry(EntityId.None, Account.A11_AiInvestorPoolCash, c, FsCode.S10), sec);
        }

        /// <summary>のれん `A-12` の計上（非現金。`fs = null`）。相手勘定は吸収仕訳側で釣り合う。</summary>
        public static void PostGoodwill(LedgerBuffer buf, EntityId acquirer, Money g)
        {
            if (g.Raw <= 0) return;
            Ledger.Ledger.Post(buf, new JournalEntry(acquirer, Account.A12_Goodwill, g, null), -1);
        }

        /// <summary>負ののれん `L-04`（繰延収益）の計上。**即時利益計上しない**（`docs/core/balance-sheet.md` §8.8）。40 ティックの取り崩しは先送り DEFER(D-38)。</summary>
        public static void PostNegativeGoodwill(LedgerBuffer buf, EntityId acquirer, Money ng)
        {
            if (ng.Raw <= 0) return;
            Ledger.Ledger.Post(buf, new JournalEntry(acquirer, Account.L04_NegativeGoodwill, -ng, null), -1);
        }

        public static void PostAbsorption(LedgerBuffer buf, MergerSnapshot snap)
        {
            const int sec = CfSectionId.Investing;
            for (int a = 0; a < Dim.Accounts; a++)
            {
                Account acct = AccountInfo.All[a];
                Money b = snap.TargetAccounts[a];
                if (b.Raw == 0) continue;

                if (IsAssetOrLiability(acct))
                {
                    bool cash = AccountInfo.IsCashAccount(acct);
                    FsCode? fs = cash ? FsCode.S10 : (FsCode?)null;
                    int cf = cash ? sec : -1;
                    Ledger.Ledger.Post(buf, new JournalEntry(snap.Target, acct, -b, fs), cf);
                    Ledger.Ledger.Post(buf, new JournalEntry(snap.Acquirer, acct, b, fs), cf);
                }
                else if (IsEquity(acct))
                {
                    // 被取得社の純資産を消滅させる（買収側へは移さない）。非現金。
                    Ledger.Ledger.Post(buf, new JournalEntry(snap.Target, acct, -b, null), -1);
                }
            }
        }

        // ══ 決済の入口 ═══════════════════════════════════════════════════════

        /// <summary>
        /// 受理判定（副作用なし）。**AT-17b は `Law.Antitrust.HasFilingInEpoch` を再実装しない**
        /// （`docs/core/detailed-design/40-02-market.md` §5.5 の二重実装はシェル経路とコア経路の二重化を指すのであって、
        /// コア内で述語を 2 本持つことではない）。
        /// </summary>
        public static MergerSettleRejection CanSettle(WorldState s, MergerSnapshot snap)
        {
            Company target = s.CompaniesArr[snap.TargetSlot];
            if (!target.Active || !target.Listed || target.Kind != CompanyKind.Ai)
                return MergerSettleRejection.TargetNotEligible;

            int a02 = AccountInfo.Index(Account.A02_RestrictedCashBidBond);
            if (snap.TargetAccounts[a02].Raw != 0) return MergerSettleRejection.TargetHasRestrictedCash;

            Money c = Consideration(snap);
            if (s.Cash[snap.AcquirerSlot] < c) return MergerSettleRejection.InsufficientCash;
            if (!DelistingGuard.MergerKeepsGuard(s.S[snap.AcquirerSlot], s.FriendlyShares[snap.AcquirerSlot],
                    DelistingGuard.PendingOf(s, snap.AcquirerSlot), snap.SelfSharesHeldByTarget))
                return MergerSettleRejection.FloatGuard;
            return MergerSettleRejection.None;
        }

        public static MergerSettleResult Settle(WorldState s, MergerSnapshot snap, LedgerBuffer buf,
                                                 EventBuffer? ev = null)
        {
            MergerSettleRejection rej = CanSettle(s, snap);
            if (rej != MergerSettleRejection.None)
                return new MergerSettleResult(rej, Money.Zero, Money.Zero, Money.Zero, Money.Zero, 0, 0);

            Money c = Consideration(snap);
            Money na = NetAssets(snap);
            Money diff = c - na;

            PostAbsorption(buf, snap);
            AbsorbDebtAndBonds(s, snap);
            PostConsideration(buf, snap.Acquirer, c);
            FlowHistory.AccumulateFlow(s, snap.AcquirerSlot, c);

            // (A) の買いの脚（stock-market.md §7.2 A8・A9）。A8 の単価は支配の脚だけ、A9 は P^self（対価の自社株の脚）
            Money selfLeg = new Money(checked(snap.SelfSharesHeldByTarget * snap.SelfPrice.Raw));
            if (snap.UntakenShares > 0)
                TradingShortSwing.Record(s, snap.Tick, TradeKind.A8, snap.Target, snap.UntakenShares,
                    TradingShortSwing.NetUnitPrice(c - selfLeg, snap.UntakenShares, isSell: false));
            TradingShortSwing.Record(s, snap.Tick, TradeKind.A9, snap.Acquirer, snap.SelfSharesHeldByTarget, snap.SelfPrice);
            Money g = Money.Zero, ng = Money.Zero;
            if (diff.Raw > 0) { g = diff; PostGoodwill(buf, snap.Acquirer, g); }
            else if (diff.Raw < 0) { ng = -diff; PostNegativeGoodwill(buf, snap.Acquirer, ng); }

            // §9.6 ③〜⑤: 買収先が保有していた自社株の消却と段階的売出しへの切替（E4）
            long cancel = 0, sell = 0;
            if (snap.SelfSharesHeldByTarget > 0)
            {
                (cancel, sell) = DelistingGuard.SplitAcquiredSelfShares(
                    s.S[snap.AcquirerSlot], s.FriendlyShares[snap.AcquirerSlot], snap.SelfSharesHeldByTarget);
                s.S[snap.AcquirerSlot] -= cancel;
                s.PendingDisposal += sell;
                if (sell > 0 && !s.DisposalDeadline.HasValue)
                    s.DisposalDeadline = s.Tick + DelistingGuard.StagedDisposalDeadlineTicks;
            }

            // 被取得社は退出する（`docs/core/stock-market.md` §10.3 の「上場している全社」から外れる）。
            Company t = s.CompaniesArr[snap.TargetSlot];
            t.Listed = false;
            t.Active = false;
            s.CompaniesArr[snap.TargetSlot] = t;   // 生涯フラグは戻さない（I-7f）
            s.Hold[snap.TargetSlot] = 0;           // 取得済み持分は会社ごと取り込まれ、建玉から消える
            s.S[snap.TargetSlot] = 0;

            AbsorbLicenses(s, snap, ev ?? new EventBuffer());
            AbsorbSubscribersAndEquipment(s, snap.AcquirerSlot, snap.TargetSlot);

            return new MergerSettleResult(MergerSettleRejection.None, c, na, g, ng, cancel, sell);
        }

        /// <summary>
        /// KI-1381: L-01/A-07 は <see cref="PostAbsorption"/> が勘定を移すが、s.Debt・
        /// s.DebtSchedule・s.Bonds は勘定の外の鏡像で、対応する事象がない限り同期しない
        /// （Tick.cs T12 が KI-1310/1328 で倒産退出時に行うのと同じ性質）。
        /// Undrawn・InitialCreditRemaining は勘定の鏡像ではない（借入枠・当初与信の残余）
        /// ため移送せず、被取得社ぶんは T12 と同じくゼロ化する。
        /// </summary>
        private static void AbsorbDebtAndBonds(WorldState s, MergerSnapshot snap)
        {
            int a = snap.AcquirerSlot, t = snap.TargetSlot;

            s.Debt[a] += s.Debt[t];
            s.Debt[t] = Money.Zero;

            for (int k = 0; k < Dim.DebtScheduleLen; k++)
            {
                int ti = t * Dim.DebtScheduleLen + k;
                int ai = a * Dim.DebtScheduleLen + k;
                s.DebtSchedule[ai] += s.DebtSchedule[ti];
                s.DebtSchedule[ti] = Money.Zero;
            }

            if (s.Bonds[t].Count > 0)
            {
                s.Bonds[a].AddRange(s.Bonds[t]);
                s.Bonds[t].Clear();
            }

            s.Undrawn[t] = Money.Zero;
            s.InitialCreditRemaining[t] = Money.Zero;
            s.LeaseRent[a] += s.LeaseRent[t];   // 借り戻した局は取得側が使い続け、賃料も引き継ぐ
            s.LeaseRent[t] = Money.Zero;
            // 吸収された側の年の課税所得と繰越欠損金は引き継がない（取得側の税に混ぜない）
            s.TaxYtd[t] = Money.Zero;
            s.TaxLossCarry[t] = Money.Zero;
        }

        private static void AbsorbLicenses(WorldState s, MergerSnapshot snap, EventBuffer ev)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Holder != snap.Target || l.Status != LicenseStatus.Active) continue;
                LicenseTransfer.Transfer(s, l.Id, snap.Acquirer, ev);
            }
        }

        private static void AbsorbSubscribersAndEquipment(WorldState s, int acquirerSlot, int targetSlot)
        {
            for (int m = 0; m < Dim.Markets; m++)
            {
                for (int g = 0; g < Dim.Segments; g++)
                {
                    int kt = WorldState.IdxCMS(targetSlot, m, g);
                    int ka = WorldState.IdxCMS(acquirerSlot, m, g);
                    long n = s.SubN[kt];
                    if (n == 0) continue;
                    s.SubN[ka] += n;
                    s.SubN[kt] = 0;
                }

                Economy.DepreciationSchedule.MergeInto(s, targetSlot, acquirerSlot);   // 2 回目以降は空を足すだけ
                for (int gen = 0; gen < Dim.Gens; gen++)
                {
                    int kt = WorldState.IdxCMG(targetSlot, m, gen);
                    int ka = WorldState.IdxCMG(acquirerSlot, m, gen);
                    Money bookT = s.Equip[kt];
                    if (bookT.Raw == 0) continue;

                    Money bookA = s.Equip[ka];
                    Money bookSum = bookA + bookT;
                    if (bookSum.Raw > 0)
                    {
                        Int128 weighted = (Int128)s.EquipAge[ka].Raw * bookA.Raw
                                         + (Int128)s.EquipAge[kt].Raw * bookT.Raw;
                        s.EquipAge[ka] = new Fx(DivRound.NarrowToInt64(
                            DivRound.Div(weighted, (Int128)bookSum.Raw, Rounding.Floor),
                            "MergerSettlement.EquipAgeMerge"));
                    }

                    s.Equip[ka] += bookT;
                    s.EquipCost[ka] += s.EquipCost[kt];
                    s.Equip[kt] = Money.Zero;
                    s.EquipCost[kt] = Money.Zero;
                    s.Stations[ka] += s.Stations[kt];
                    s.Stations[kt] = Money.Zero;
                    s.EquipAge[kt] = Fx.Zero;
                }
            }
        }

        /// <summary>
        /// **被取得社の利益剰余金（`E-02`）が本決済で消滅する額**（正 ＝ 減少）。
        /// `PostAbsorption` は被取得社の純資産を非現金・非 P&amp;L で直接ゼロ化する（§8.6.1）ため、
        /// この額は配当と同型の「損益を経由しない利益剰余金の減少」であり、`Verify` の
        /// I-4／I-4c 式へ配当と並ぶ加算項として計上する必要がある（判定記録 93 §4）。
        /// **スナップショットのみ読む**（`Settle` 実行前後で `snap` の値自体は変わらない —— V-A2 と同型）。
        /// </summary>
        public static Money RetainedEarningsWrittenOff(MergerSnapshot snap)
        {
            if (snap is null) throw new ArgumentNullException(nameof(snap));
            int iE02 = AccountInfo.Index(Account.E02_RetainedEarnings);
            // 借方正では E-02 は貸方残＝負のため、消滅（0 へ）による減少額は符号を反転して得る
            // （`Tick.T15` の `s.Retained[c] = -Accounts[E02]` と同じ規約）。
            return new Money(-snap.TargetAccounts[iE02].Raw);
        }

        /// <summary>
        /// **のれんの按分除却**（`docs/core/balance-sheet.md` §8.6.3・`docs/core/detailed-design/40-02-market.md` §5.4）。
        /// ```
        /// 除却額 = (A-12 − A-13) × ( 譲渡事業の受入時 NA 持分 / 当該 M&A の NA_t 合計 )
        /// ```
        /// **按分基準は「受入時 `NA` 持分」に固定**（譲渡時の時価・簿価で按分してはならない）——
        /// **どの資産を先に譲渡するかでのれん残高を操作できる経路**（残す側にのれんを寄せて
        /// ROIC を見かけ上維持する）を塞ぐため。**受入時点で確定した比率は M&amp;A 後の行動で動かせない。**
        /// **分母・分子とも `max(0, ·)`。合計 0 のときは按分せず全額を残す**（保守側）。
        /// **`L-04` は按分しない**（意図的な非対称。早期利益実現の遮断。`docs/core/balance-sheet.md` §8.8.3）。
        /// </summary>
        public static Money GoodwillWriteOff(Money goodwillCarrying, Money divestedNaAtAcquisition,
                                             Money totalNaAtAcquisition)
        {
            if (goodwillCarrying.Raw <= 0) return Money.Zero;
            long numer = divestedNaAtAcquisition.Raw > 0 ? divestedNaAtAcquisition.Raw : 0;
            long denom = totalNaAtAcquisition.Raw > 0 ? totalNaAtAcquisition.Raw : 0;
            if (denom <= 0 || numer <= 0) return Money.Zero;      // 按分不能 → 全額を残す
            if (numer > denom) numer = denom;
            return new Money(DivRound.NarrowToInt64(
                DivRound.Div((Int128)goodwillCarrying.Raw * numer, (Int128)denom, Rounding.Floor),
                "MergerSettlement.GoodwillWriteOff"));
        }

        public static Money RemedyDivestitureValue(WorldState s, Money bookValue, int gen)
            => BusinessEconomy.UsedEquipmentValue(s, bookValue, gen);
    }
}
