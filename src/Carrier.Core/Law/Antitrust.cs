using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.Law
{
    /// <summary>
    /// **UI 表示専用**（Phase C①-2 Order B・判定記録 94）: 審査中・保留中の案件 1 件のビュー。
    /// `MergerCase.A`／`.C`（AT-18 非開示）を一切運ばない —— フィールドは全て公開の実状態のみ。
    /// 画面側はこの型を経由してのみ案件を読む（`s.MergerPending` 自体には
    /// 一度も触れない。判定記録 94 §6 に理由）。
    /// </summary>
    public readonly struct OpenMergerCaseView : System.IEquatable<OpenMergerCaseView>
    {
        public EntityId Id { get; }
        public EntityId Target { get; }
        public MergerState State { get; }
        public TickIndex ApplyTick { get; }
        public TickIndex ResolveAt { get; }
        public int DivestMarketCount { get; }
        public bool RequiresLicenseSurrender { get; }
        public OpenMergerCaseView(EntityId Id, EntityId Target, MergerState State, TickIndex ApplyTick, TickIndex ResolveAt, int DivestMarketCount, bool RequiresLicenseSurrender)
        {
            this.Id = Id;
            this.Target = Target;
            this.State = State;
            this.ApplyTick = ApplyTick;
            this.ResolveAt = ResolveAt;
            this.DivestMarketCount = DivestMarketCount;
            this.RequiresLicenseSurrender = RequiresLicenseSurrender;
        }
        public void Deconstruct(out EntityId Id, out EntityId Target, out MergerState State, out TickIndex ApplyTick, out TickIndex ResolveAt, out int DivestMarketCount, out bool RequiresLicenseSurrender)
        {
            Id = this.Id;
            Target = this.Target;
            State = this.State;
            ApplyTick = this.ApplyTick;
            ResolveAt = this.ResolveAt;
            DivestMarketCount = this.DivestMarketCount;
            RequiresLicenseSurrender = this.RequiresLicenseSurrender;
        }
        public bool Equals(OpenMergerCaseView other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Id, other.Id) && System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Target, other.Target) && System.Collections.Generic.EqualityComparer<MergerState>.Default.Equals(State, other.State) && System.Collections.Generic.EqualityComparer<TickIndex>.Default.Equals(ApplyTick, other.ApplyTick) && System.Collections.Generic.EqualityComparer<TickIndex>.Default.Equals(ResolveAt, other.ResolveAt) && System.Collections.Generic.EqualityComparer<int>.Default.Equals(DivestMarketCount, other.DivestMarketCount) && System.Collections.Generic.EqualityComparer<bool>.Default.Equals(RequiresLicenseSurrender, other.RequiresLicenseSurrender);
        public override bool Equals(object? obj) => obj is OpenMergerCaseView other && Equals(other);
        public override int GetHashCode() { unchecked { return ((((((System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Id!)) * -1521134295 + System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Target!)) * -1521134295 + System.Collections.Generic.EqualityComparer<MergerState>.Default.GetHashCode(State!)) * -1521134295 + System.Collections.Generic.EqualityComparer<TickIndex>.Default.GetHashCode(ApplyTick!)) * -1521134295 + System.Collections.Generic.EqualityComparer<TickIndex>.Default.GetHashCode(ResolveAt!)) * -1521134295 + System.Collections.Generic.EqualityComparer<int>.Default.GetHashCode(DivestMarketCount!)) * -1521134295 + System.Collections.Generic.EqualityComparer<bool>.Default.GetHashCode(RequiresLicenseSurrender!); } }
        public static bool operator ==(OpenMergerCaseView left, OpenMergerCaseView right) => left.Equals(right);
        public static bool operator !=(OpenMergerCaseView left, OpenMergerCaseView right) => !left.Equals(right);
        public override string ToString() => $"OpenMergerCaseView {{ Id = {Id}, Target = {Target}, State = {State}, ApplyTick = {ApplyTick}, ResolveAt = {ResolveAt}, DivestMarketCount = {DivestMarketCount}, RequiresLicenseSurrender = {RequiresLicenseSurrender} }}";
    }

    /// <summary>申請の受理拒否理由。`Commands.ReasonCode` に対応する値が無いため本担当が持つ（§12 F-05）。</summary>
    public enum MergerFilingRejection
    {
        None = 0,
        /// <summary>AT-17b: 同一エポック内に申請できる対象会社は 1 社。</summary>
        OnePerEpoch = 1,
        /// <summary>AT-5: 対象は上場 AI 競合のみ。</summary>
        TargetNotListedAi = 2,
        /// <summary>AT-6b: 申請手数料を支払えない。</summary>
        CannotPayFilingFee = 3,
        /// <summary>買収社が不正（非プレイヤー・非稼働）。§6.5 により AI どうしの M&amp;A は実装しない。</summary>
        AcquirerNotEligible = 4,
        Blackout = 5,
        DiscretionaryExpansionFrozen = 6,
    }

    /// <summary>
    /// `C-18 AcceptRemedyOrWithdraw` の受理拒否理由（Phase C①-2・判定記録 93）。
    /// `MergerFilingRejection` と同じ理由で本担当が持つ（`Commands.ReasonCode` には対応する値が無い）。
    /// </summary>
    public enum MergerDecisionRejection
    {
        None = 0,
        /// <summary>`Case` が存在しない。</summary>
        CaseNotFound = 1,
        /// <summary>買収社が不正（非プレイヤー）。</summary>
        AcquirerNotEligible = 2,
        NotPending = 3,
    }

    public static class Antitrust
    {
        /// <summary>買収社は常にプレイヤー（AT-5・§6.5「AI どうしの M&amp;A を実装しない」）。</summary>
        public static EntityId PlayerId(WorldState s) => s.CompaniesArr[0].Id;

        // ── §6.2.2 3 ゾーンの判定 ─────────────────────────────────────────────

        /// <summary>
        /// セーフハーバー条件（AT の表 1 行目）:
        /// 全 m について（HHI_m^post &lt; 1500）または（HHI_m^post &lt; 2500 かつ ΔHHI_m &lt; 150）、
        /// **かつ** S_nat^post &lt; 40%。
        /// </summary>
        public static bool MeetsSafeHarbor(WorldState s, in MergerPair pair)
        {
            for (int m = 0; m < Dim.Markets; m++)
            {
                bool a = Concentration.HhiPostLessThan(s, m, in pair, LawParams.HhiSafeLow);
                bool b = Concentration.HhiPostLessThan(s, m, in pair, LawParams.HhiSafeHigh)
                      && Concentration.DeltaHhiLessThan(s, m, in pair, LawParams.DeltaHhiSafe);
                if (!(a || b)) return false;
            }
            return Concentration.SnatPostLessThan(s, in pair, LawParams.SnatSafeBp);
        }

        /// <summary>
        /// ハードブロック条件（AT の表 3 行目）: ∃m: n_m^post &lt; 3、または S_nat^post ≥ 55%。
        /// </summary>
        public static bool MeetsHardBlock(WorldState s, in MergerPair pair, in PresenceRule rule)
        {
            if (Concentration.SnatPostAtLeast(s, in pair, LawParams.SnatHardBlockBp)) return true;
            for (int m = 0; m < Dim.Markets; m++)
                if (Concentration.OperatorCountPost(s, m, in pair, in rule) < LawParams.MinOperatorsPost)
                    return true;
            return false;
        }

        public static MergerZone Classify(WorldState s, in MergerPair pair, in PresenceRule rule)
        {
            if (MeetsHardBlock(s, in pair, in rule)) return MergerZone.HardBlock;
            if (MeetsSafeHarbor(s, in pair)) return MergerZone.SafeHarbor;
            return MergerZone.Scrutiny;
        }

        /// <summary>申請から確定まで。短縮審査でも stock-market.md §8.2 のリードタイム W を下回らない（(A) の窓を跨がずに往復させない）。</summary>
        public static int ReviewTicks(MergerZone zone)
            => Math.Max(zone == MergerZone.SafeHarbor ? LawParams.TReviewSafeHarbor : LawParams.TReview,
                        TradingParams.Default.W);

        // ── §6.4.1 不利度指数 ─────────────────────────────────────────────────

        /// <summary>
        /// **a_merger**（ppm）。
        /// `clamp(b₁·(max HHI^post/10000) + b₂·(max ΔHHI/1000) + b₃·S_nat^post + b₄·O_bigbiz + σ_AT − ℓ_merger, 0, 1)`。
        ///
        /// **[NonDisclosure]（AT-18）** —— 戻り値を事象・ログ・セーブへ載せてはならない。
        /// `lMergerPpm` は §5.3 のロビイングが供給する（本担当は所管せず、上限 0.15 の検査のみ行う）。
        /// </summary>
        public static long AMergerPpm(WorldState s, in MergerPair pair, LawParams p, long lMergerPpm)
        {
            long l = Scale.Clamp(lMergerPpm, 0, LawParams.LobbyMergerCapPpm);   // §5.3 上限 0.15
            Int128 acc = Int128.Zero;
            acc += Mul(LawParams.MergerB1Ppm, Concentration.MaxHhiPostRatioPpm(s, in pair));
            acc += Mul(LawParams.MergerB2Ppm, Concentration.MaxDeltaHhiRatioPpm(s, in pair));
            acc += Mul(LawParams.MergerB3Ppm, Concentration.SnatPostPpm(s, in pair));
            acc += Mul(LawParams.MergerB4Ppm, Scale.FxToPpm(s.Opinion[OpinionIndex.BigBiz]));
            acc += p.SigmaAt(s.Regime);
            acc -= l;
            long v = DivRound.NarrowToInt64(acc, "AMergerPpm");
            return Scale.Clamp(v, 0, Scale.Ppm);
        }

        private static Int128 Mul(long coefPpm, long valuePpm)
            => DivRound.Div((Int128)coefPpm * valuePpm, (Int128)Scale.Ppm, Rounding.Floor);

        /// <summary>§6.4.2 c₁（ppm）。**ハードブロック時は 0 に固定**。</summary>
        public static long C1Ppm(MergerZone zone, long aPpm)
        {
            if (zone == MergerZone.HardBlock) return 0;
            Int128 v = (Int128)LawParams.MergerC1BasePpm
                     - Mul(LawParams.MergerC1SlopePpm, aPpm);
            return Scale.Clamp(DivRound.NarrowToInt64(v, "C1Ppm"), 0, Scale.Ppm);
        }

        /// <summary>§6.4.2 c₂（ppm）。</summary>
        public static long C2Ppm(long c1Ppm, long aPpm)
        {
            Int128 v = (Int128)c1Ppm + LawParams.MergerC2BasePpm
                     - Mul(LawParams.MergerC2SlopePpm, aPpm);
            return Scale.Clamp(DivRound.NarrowToInt64(v, "C2Ppm"), 0, Scale.Ppm);
        }

        public static long UMergerPpm(WorldState s, EntityId target, TickIndex applyTick)
            => Scale.UnitToPpm(Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.MergerReview,
                   target.Value, applyTick.Value / LawParams.TEpoch, 0, 0, 0));

        /// <summary>**3 分岐**（§6.4.2）。u &lt; c₁ 許可／c₁ ≤ u &lt; c₂ 条件付き許可／c₂ ≤ u 不許可。</summary>
        public static MergerOutcome Branch(long uPpm, long c1Ppm, long c2Ppm)
            => uPpm < c1Ppm ? MergerOutcome.Approved
             : uPpm < c2Ppm ? MergerOutcome.ConditionalApproval
             : MergerOutcome.Denied;

        // ── 申請（AT-5・AT-6・AT-6b・AT-17b）───────────────────────────────────

        /// <summary>AT-5: 審査の対象は上場 AI 競合 3 社の買収のみ。非上場社は対象外。</summary>
        public static bool IsEligibleTarget(WorldState s, EntityId target)
        {
            int t = Concentration.SlotOf(s, target);
            if (t <= 0 || t >= Dim.Companies) return false;   // スロット 0 はプレイヤー
            Company co = s.CompaniesArr[t];
            return co.Active && co.Listed && co.Kind == CompanyKind.Ai;
        }

        public static bool HasFilingInEpoch(WorldState s, TickIndex t)
        {
            int epoch = t.Value / LawParams.TEpoch;
            for (int i = 0; i < s.MergerPending.Count; i++)
            {
                MergerCase mc = s.MergerPending[i];
                if (mc.ApplyTick.Value / LawParams.TEpoch == epoch) return true;
            }
            return false;
        }

        /// <summary>
        /// AT-17b は同じエポックで別の会社への申請だけを止める。同じ会社への再申請は AT-17 が同じ u を引くので通す
        /// （antitrust-review.md:96）。ただし同じ会社の審査が生きている間は二重に受けない。
        /// </summary>
        public static bool BlocksFilingInEpoch(WorldState s, TickIndex t, EntityId target)
        {
            int epoch = t.Value / LawParams.TEpoch;
            for (int i = 0; i < s.MergerPending.Count; i++)
            {
                MergerCase mc = s.MergerPending[i];
                if (mc.ApplyTick.Value / LawParams.TEpoch != epoch) continue;
                if (mc.Target != target) return true;
                if (mc.State == MergerState.Filed || mc.State == MergerState.UnderReview
                    || mc.State == MergerState.RemedyPending) return true;
            }
            return false;
        }

        public static Money FilingFee(WorldState s, EntityId target, long sharesToAcquire)
        {
            int t = Concentration.SlotOf(s, target);
            if (t < 0 || sharesToAcquire <= 0) return Money.Zero;
            Money consideration = s.PHat[t] * sharesToAcquire;
            return Round.Ceil(consideration, LawParams.MergerFilingFeeBp, Scale.Bp);
        }

        /// <summary>
        /// AT-7: 審査期間中、対象企業に対する追加の市場買い集めは実行不能。
        /// **`RemedyPending`（Phase C①-2・判定記録 93）も対象に含める** —— 条件付き許可の確定後、
        /// プレイヤーが受諾／取り下げを選ぶ間も案件は「開いたまま」であり（AT-14 の履行可否・
        /// `MergerSettlement` の未取得株数計算が確定していない）、審査そのものが終局していない
        /// （終局は `Approved`／`Rejected`／`Withdrawn` のみ）。判定記録 93 §3 に理由を記載。
        /// </summary>
        public static bool IsAdditionalAcquisitionBlocked(WorldState s, EntityId target)
        {
            for (int i = 0; i < s.MergerPending.Count; i++)
            {
                MergerCase mc = s.MergerPending[i];
                if (mc.Target != target) continue;
                if (mc.State == MergerState.Filed || mc.State == MergerState.UnderReview
                    || mc.State == MergerState.RemedyPending) return true;
            }
            return false;
        }

        /// <summary>申請の受理判定（副作用なし）。</summary>
        public static MergerFilingRejection CanFile(WorldState s, EntityId acquirer, EntityId target,
                                                    long sharesToAcquire)
        {
            if (acquirer != PlayerId(s)) return MergerFilingRejection.AcquirerNotEligible;
            if (!IsEligibleTarget(s, target)) return MergerFilingRejection.TargetNotListedAi;
            if (!DeploymentHalt.PermitsDiscretionaryExpansion(s, acquirer))
                return MergerFilingRejection.DiscretionaryExpansionFrozen;
            if (BlocksFilingInEpoch(s, s.Tick, target)) return MergerFilingRejection.OnePerEpoch;
            if (Market.TradingBlackout.IsBlackout(s, s.Tick)
                && Market.TradingBlackout.IsProhibitedDuringBlackout(Market.CapitalOperation.MergerInitiation))
                return MergerFilingRejection.Blackout;
            int a = Concentration.SlotOf(s, acquirer);
            if (a < 0) return MergerFilingRejection.AcquirerNotEligible;
            if (s.Cash[a] < FilingFee(s, target, sharesToAcquire)) return MergerFilingRejection.CannotPayFilingFee;
            return MergerFilingRejection.None;
        }

        /// <summary>
        /// 申請（AT-6・AT-6b）。手数料を **P-15／S7** で即時に支出し、審査中案件を登録する。
        /// 成否・取り下げ・不許可・AT-14 の不成立のいずれでも返還しない（sink であることが担保）。
        /// </summary>
        public static MergerFilingRejection File(WorldState s, EntityId acquirer, EntityId target,
                                                 long sharesToAcquire, LawParams p,
                                                 LedgerBuffer buf, EventBuffer ev)
        {
            MergerFilingRejection r = CanFile(s, acquirer, target, sharesToAcquire);
            if (r != MergerFilingRejection.None) return r;

            Money fee = FilingFee(s, target, sharesToAcquire);
            if (fee.Raw > 0)
                Economy.EconomyLedger.PostCash(buf, acquirer, Account.P15_FinesAndFees, -fee, FsCode.S7);

            var pair = new MergerPair(acquirer, target);
            MergerZone zone = Classify(s, in pair, in PresenceRule.Default);
            int horizon = ReviewTicks(zone);

            s.MergerIndex += 1;
            s.MergerPending.Add(new MergerCase
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Target = target,
                ApplyTick = s.Tick,
                A = Fx.Zero,      // AT-18: 保存しない（確定時に状態から導出する）
                C = Fx.Zero,
                State = MergerState.Filed,
            });
            ev.Add(new LawEvent.MergerFiled(acquirer, target, s.Tick + horizon, zone));
            return MergerFilingRejection.None;
        }

        public static TickIndex ResolveTick(WorldState s, in MergerCase mc, in PresenceRule rule)
        {
            var pair = new MergerPair(PlayerId(s), mc.Target);
            return mc.ApplyTick + ReviewTicks(Classify(s, in pair, in rule));
        }

        public static MergerOutcome Resolve(WorldState s, int caseIndex, LawParams p, long lMergerPpm,
                                            LedgerBuffer buf, EventBuffer ev)
        {
            MergerCase mc = s.MergerPending[caseIndex];
            EntityId acquirer = PlayerId(s);
            var pair = new MergerPair(acquirer, mc.Target);

            MergerZone zone = Classify(s, in pair, in PresenceRule.Default);
            long a = AMergerPpm(s, in pair, p, lMergerPpm);
            long c1 = C1Ppm(zone, a);
            long c2 = C2Ppm(c1, a);
            long u = UMergerPpm(s, mc.Target, mc.ApplyTick);
            MergerOutcome outcome = Branch(u, c1, c2);   // セーフハーバーでも u で不許可になりうる（antitrust-review.md:38 は無条件許可）DEFER(D-44)

            if (outcome == MergerOutcome.ConditionalApproval)
            {
                RemedyPlan plan = RemedyPlanner.Plan(s, in pair, in PresenceRule.Default);
                if (!plan.Feasible)
                {
                    ev.Add(new LawEvent.RemedyInfeasible(acquirer, mc.Target, plan.InfeasibleMarket));
                    mc.State = MergerState.Rejected;                 // AT-14: 不許可と同じ帰結
                }
                else
                {
                    // 保存して保留（Accept 時は再計算しない。AT-10 の予測可能性・ドリフト防止）。
                    mc.DivestBp = (long[])plan.DivestBp.Clone();
                    mc.Buyer = (EntityId[])plan.Buyer.Clone();
                    mc.RequiresLicenseSurrender = plan.RequiresLicenseSurrender;
                    mc.SurrenderedLicense = plan.SurrenderedLicense;
                    mc.State = MergerState.RemedyPending;
                }
            }
            else
            {
                mc.State = outcome == MergerOutcome.Approved ? MergerState.Approved : MergerState.Rejected;
            }

            s.MergerPending[caseIndex] = mc;
            ev.Add(new LawEvent.MergerResolved(acquirer, mc.Target, outcome));

            if (outcome == MergerOutcome.Approved)
                SettleApproved(s, acquirer, mc.Target, buf, ev);

            return outcome;
        }

        private static void SettleApproved(WorldState s, EntityId acquirer, EntityId target,
                                           LedgerBuffer buf, EventBuffer ev)
        {
            int aSlot = Concentration.SlotOf(s, acquirer);
            int tSlot = Concentration.SlotOf(s, target);
            if (aSlot < 0 || tSlot < 0)
            {
                ev.Add(new LawEvent.MergerSettlementRejected(
                    acquirer, target, MergerSettleRejection.AcquirerOrTargetSlotNotResolvable));
                return;
            }
            // `ImpactFunction.MarketPrice` は `S ≤ 0` で例外を投げるための事前ガード。
            // 現実のゲーム状態では「上場 ＝ S > 0」が常に成り立つ（`NewGameWorld`／IPO 実行の
            // いずれも S > 0 で初期化・加算する）ため、株式構造を持たない最小検査 fixture
            // （`M3Fixture.New` 等）でのみ到達しうる（判定記録93 §4 に探索範囲）。
            if (s.S[aSlot] <= 0 || s.S[tSlot] <= 0)
            {
                ev.Add(new LawEvent.MergerSettlementRejected(
                    acquirer, target, MergerSettleRejection.AcquirerOrTargetHasNoSharesOutstanding));
                return;
            }

            // 買収先が保有する買収社の自社株（n_a）は本経路では常に 0（AT-5・§6.5:
            // AI 競合はプレイヤー株式を保有する経路を持たない。判定記録 93 §4 に探索範囲）。
            MergerSnapshot snap = MergerSettlement.Capture(
                s, aSlot, tSlot, selfSharesHeldByTarget: 0, in TradingParams.Default);
            MergerSettleResult res = MergerSettlement.Settle(s, snap, buf, ev);
            if (!res.Accepted)
            {
                ev.Add(new LawEvent.MergerSettlementRejected(acquirer, target, res.Rejection));
                return;
            }
            Money retainedWrittenOff = MergerSettlement.RetainedEarningsWrittenOff(snap);
            ev.Add(new LawEvent.MergerSettled(acquirer, target, res.Consideration, res.Goodwill,
                res.NegativeGoodwill, retainedWrittenOff));
        }

        public static MergerDecisionRejection AcceptOrWithdraw(WorldState s, EntityId company, EntityId caseId,
                                                                bool isWithdraw, LawParams p,
                                                                LedgerBuffer buf, EventBuffer ev)
        {
            if (company != PlayerId(s)) return MergerDecisionRejection.AcquirerNotEligible;

            int idx = -1;
            for (int i = 0; i < s.MergerPending.Count; i++)
                if (s.MergerPending[i].Id == caseId) { idx = i; break; }
            if (idx < 0) return MergerDecisionRejection.CaseNotFound;

            MergerCase mc = s.MergerPending[idx];

            if (isWithdraw)
            {
                if (mc.State != MergerState.Filed && mc.State != MergerState.UnderReview
                    && mc.State != MergerState.RemedyPending)
                    return MergerDecisionRejection.NotPending;

                mc.State = MergerState.Withdrawn;
                mc.DivestBp = Array.Empty<long>();
                mc.Buyer = Array.Empty<EntityId>();
                mc.RequiresLicenseSurrender = false;
                mc.SurrenderedLicense = EntityId.None;
                s.MergerPending[idx] = mc;
                ev.Add(new LawEvent.MergerWithdrawn(company, mc.Target));
                return MergerDecisionRejection.None;
            }

            if (mc.State != MergerState.RemedyPending) return MergerDecisionRejection.NotPending;

            var pair = new MergerPair(company, mc.Target);
            var plan = new RemedyPlan(mc.DivestBp ?? Array.Empty<long>(), mc.Buyer ?? Array.Empty<EntityId>(),
                                      mc.RequiresLicenseSurrender, mc.SurrenderedLicense,
                                      feasible: true, infeasibleMarket: -1);
            RemedyPlanner.Order(s, in pair, in plan, p, buf, ev);

            mc.State = MergerState.Approved;
            s.MergerPending[idx] = mc;
            SettleApproved(s, company, mc.Target, buf, ev);
            return MergerDecisionRejection.None;
        }

        public static IReadOnlyList<OpenMergerCaseView> OpenCases(WorldState s, in PresenceRule rule)
        {
            var list = new List<OpenMergerCaseView>();
            for (int i = 0; i < s.MergerPending.Count; i++)
            {
                MergerCase mc = s.MergerPending[i];
                if (mc.State != MergerState.Filed && mc.State != MergerState.UnderReview
                    && mc.State != MergerState.RemedyPending) continue;

                int divestMarkets = 0;
                if (mc.DivestBp != null) foreach (long bp in mc.DivestBp) if (bp > 0) divestMarkets++;
                TickIndex resolveAt = ResolveTick(s, in mc, in rule);
                list.Add(new OpenMergerCaseView(mc.Id, mc.Target, mc.State, mc.ApplyTick, resolveAt,
                                                divestMarkets, mc.RequiresLicenseSurrender));
            }
            return list;
        }

        public static bool HasApprovedMerger(WorldState s)
        {
            for (int i = 0; i < s.MergerPending.Count; i++)
                if (s.MergerPending[i].State == MergerState.Approved) return true;
            return false;
        }
    }

    /// <summary>#59 `opinion[4]` の添字（`WorldState` の宣言コメントが正本）。</summary>
    public static class OpinionIndex
    {
        public const int Afford = 0;
        public const int Cover = 1;
        public const int BigBiz = 2;
        public const int Industry = 3;
    }
}
