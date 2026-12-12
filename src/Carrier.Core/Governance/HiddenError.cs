using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 隠れた誤り（ringi-spec §6.4）。初版の起案時に系列ごとに一度だけ「書面誤り」を抽選し、合議・専決の各段が確認で見つける（社長の決裁の段は確認しない）。
    /// 見つけた版は差し戻し、見つからず実行された版は露見期に起案者・見落とした確認者へ統制評価を当て、訂正稟議（空束）を起案する。
    /// 仕様からの読み: 乱数は状態を持たず、系列・版・段・役職者で位置を固定する（誤りなし・前段発見でも未使用枠は消費しない）。
    /// 確認の抽選は誤りのある版だけ保存し（HiddenChecks）、誤りなしの版は状態を増やさない。N は登録済みの経路（合議・中間承認・決裁の起案者以外の人数）で、専決者は決裁段の 1 人として数える。
    /// 歪み（§2.4）は種類を保存していないので対象外。手戻り損失は実績が無く未計算（HiddenLossKnown=false）。
    /// </summary>
    public static class HiddenError
    {
        private const int PurposeOccur = 201, PurposeKind = 202, PurposeDelay = 203, PurposeCheck = 204;
        // PL 裁定: 実行照合型 40%・事後照合型 60%・遅延 1〜4 期の等確率
        public const int AtExecutionPct = 40;
        public const int OriginatorPenalty = -4;
        public const int DiscovererBonus = 1;

        /// <summary>書面誤りの率（1/10000）。clip(2,25, 2+0.08(100−几帳面さ)+0.05(100−分析)+0.04U_d)%</summary>
        public static int WrittenErrorBp(int diligence, int analysis, int utilization)
            => Clip(200, 2500, 200 + 8 * (100 - diligence) + 5 * (100 - analysis) + 4 * Clip(0, 100, utilization));

        /// <summary>確認の深さ C_i（1/10000）。stageBonus は R_i（合議 +5・専決／中間 0）、usage は U_i</summary>
        public static int ConfirmDepthBp(int diligence, int analysis, int expertise, int usage, int stageBonus)
            => Clip(500, 9000, 1000 + 30 * diligence + 20 * analysis + 25 * expertise - 25 * usage + 100 * stageBonus);

        /// <summary>実際に気づく確率 D_i（1/10000）。confirmers は N、prior は H_i、stageDelay は T_i（合議 0・専決／中間 1）</summary>
        public static int DetectBp(int depthBp, int confirmers, int prior, int stageDelay)
            => Clip(500, 9000, depthBp - 300 * (confirmers - 1) - 500 * prior - 200 * stageDelay);

        /// <summary>見落とした確認者の監督減点（正の大きさ）。clip(1,4, 1+floor(2H/max(1,N−1))+F)</summary>
        public static int SupervisionPenalty(int prior, int confirmers, bool final)
            => Clip(1, 4, 1 + 2 * prior / GovernanceMath.Max(1, confirmers - 1) + (final ? 1 : 0));

        /// <summary>起案点の使用率 U_d（0〜100）。当期の利用可能量に対する消費済み（当該案を含む）。借越は 100</summary>
        public static int Utilization(DepartmentState d)
            => d.ProposalWorkAvailable <= 0 || d.ProposalWorkOverdraft > 0 ? 100 : Clip(0, 100, (int)(100L * d.ProposalWorkConsumed / d.ProposalWorkAvailable));

        public static int Supports(ProposalState p)
        {
            int n = 0;
            for (int i = 0; i < p.Consultations.Count; i++) if (p.Consultations[i].Verdict == GovernanceConstants.VerdictSupport) n++;
            return n;
        }

        // 初版の起案時に一度だけ（改版・差し戻しの新版は Clone で引き継ぐので引き直さない）
        internal static void Initialize(WorldState s, ProposalState p, OfficerState drafter, int utilization)
        {
            if ((int)(Draw(s, p, PurposeOccur) % 10000UL) >= WrittenErrorBp(drafter.Diligence, drafter.Analysis, utilization)) return;
            p.HasHiddenError = true;
            p.HiddenErrorKinds = HiddenErrorKinds.Written;
            bool atExecution = (int)(Draw(s, p, PurposeKind) % 100UL) < AtExecutionPct;
            p.HiddenRevealKind = atExecution ? HiddenRevealKind.AtExecution : HiddenRevealKind.AfterExecution;
            p.HiddenRevealDelay = atExecution ? 0 : 1 + (int)(Draw(s, p, PurposeDelay) % 4UL);
        }

        // 合議の直後: 合議を済ませ、合議者が誤りを見つけたら新版を作り直して合議させる
        internal static void ConsultAndCheck(WorldState s, int proposalId, Money previousRevenue)
        {
            ProposalDecisionService.CompleteConsultations(s, proposalId, previousRevenue, true);
            ProposalState? p = s.Governance.Proposals.Find(x => x.Id == proposalId);
            if (p == null || p.Status != ProposalStatus.Consulted || !p.HasHiddenError) return;
            ResolvedRoute route = ProposalDecisionService.ResolveRoute(s.Governance, p, s.Tick);
            if (route.Error != RouteError.None) return;
            var officers = new System.Collections.Generic.List<int>();
            foreach (RouteSlot slot in route.Stages[0].Slots) if (!officers.Contains(slot.OfficerId)) officers.Add(slot.OfficerId);
            officers.Sort();
            int supports = 0;
            foreach (int officer in officers)
            {
                ProposalState? next;
                if (Check(s, p, officer, ProposalReviewStage.Consultation, supports, false, out next))
                {
                    if (next != null) ProposalDecisionService.CompleteConsultations(s, next.Id, previousRevenue, true);
                    return;
                }

                ConsultationState mark = p.Consultations.Find(c => c.OfficerId == officer);
                if (mark.OfficerId == officer && mark.Verdict == GovernanceConstants.VerdictSupport) supports++;
            }
        }

        // 見つけた版の新版を合議にかける（専決の処理内で使う）
        internal static void Reconsult(WorldState s, ProposalState next)
            => ProposalDecisionService.CompleteConsultations(s, next.Id, new Money(Sr.Read(s, Sr.C7_Revenue, 1)), true);

        /// <summary>
        /// その人がその段で確認する。誤りのある版だけが対象で、人物×段で一度だけ引く（結果を保存）。見つけたら差し戻して新版を next に返す。
        /// stage は合議・専決と中間承認（IntermediateApproval）。prior はその段より前の賛成・承認の印の数、final は専決または最終決裁
        /// </summary>
        internal static bool Check(WorldState s, ProposalState p, int officerId, ProposalReviewStage stage, int prior, bool final, out ProposalState? next)
        {
            next = null;
            GovernanceState g = s.Governance;
            if (!p.HasHiddenError || (p.HiddenErrorKinds & HiddenErrorKinds.Written) == 0 || p.HiddenDiscovererId != 0 || p.HiddenPhase != HiddenPhases.Pending) return false;
            int oi = ProposalDecisionService.OfficerIndex(g, officerId);
            if (oi < 0 || officerId == p.DrafterOfficerId) return false;
            if (g.HiddenChecks.Exists(x => x.ProposalId == p.Id && x.Version == p.Version && x.Stage == stage && x.OfficerId == officerId)) return false;
            OfficerState o = g.Officers[oi];
            int di = ProposalDecisionService.DepartmentIndex(g, p.LeadDepartmentId);
            int expertise = ProposalConsultationScoring.Expertise(o, di < 0 ? DepartmentKind.StrategyLegal : g.Departments[di].Kind);
            int used = 0;
            for (int i = 0; i < g.ReviewCapacities.Count; i++)
                if (g.ReviewCapacities[i].OfficerId == officerId && g.ReviewCapacities[i].Quarter.Value == s.Tick.Value) used = g.ReviewCapacities[i].UsedPoints;
            // 当該件の点が台帳に入っていれば（合議の直後）二重に数えない
            if (!ProposalConsultationScoring.HasReceipt(g, p, officerId)) used += ProposalConsultationScoring.ReviewPoints(p);
            int usage = Clip(0, 100, 100 * used / GovernanceMath.Max(1, ProposalConsultationScoring.Capacity(g, officerId)));
            int bonus = stage == ProposalReviewStage.Consultation ? 5 : 0;
            int delay = stage == ProposalReviewStage.Consultation ? 0 : 1;
            int confirmers = Confirmers(g, p, s.Tick);
            int chance = DetectBp(ConfirmDepthBp(o.Diligence, o.Analysis, expertise, usage, bonus), confirmers, prior, delay);
            bool found = (int)(Carrier.Core.Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.Governance, p.SeriesId, p.Version, (int)stage * 1000000L + officerId, PurposeCheck, 0) % 10000UL) < chance;
            g.HiddenChecks.Add(new HiddenCheckState { ProposalId = p.Id, Version = p.Version, OfficerId = officerId, Stage = stage, Confirmers = confirmers, PriorApprovals = prior, Final = final, ChanceBp = chance, Found = found });
            if (!found) return false;
            p.HiddenDiscovererId = officerId;
            p.HiddenDiscoveredQuarter = s.Tick;
            AmendmentProposals.ApplyRating(g, officerId, p.Id, p.Version, ControlRatingReasons.Discoverer, DiscovererBonus);
            g.Reservations.RemoveAll(x => x.ProposalId == p.Id);
            next = ProposalPresidentDecision.ReturnForDiscovery(s, p, officerId);
            next.HasHiddenError = false; next.HiddenErrorKinds = 0; next.HiddenRevealKind = HiddenRevealKind.None; next.HiddenRevealDelay = 0;
            next.HiddenPhase = HiddenPhases.Pending; next.HiddenDiscovererId = 0; next.HiddenDiscoveredQuarter = new TickIndex(0);
            g.Normalize();
            return true;
        }

        // 登録済みの経路の起案者以外の人数（最低 1）
        private static int Confirmers(GovernanceState g, ProposalState p, TickIndex tick)
        {
            ResolvedRoute route = ProposalDecisionService.ResolveRoute(g, p, tick);
            var set = new System.Collections.Generic.HashSet<int>();
            foreach (RouteStage stage in route.Stages)
                foreach (RouteSlot slot in stage.Slots)
                    if (slot.OfficerId != p.DrafterOfficerId) set.Add(slot.OfficerId);
            return GovernanceMath.Max(1, set.Count);
        }

        // 実行されたとき（RunQuarter）。実行照合型は実行期、事後照合型は実行期＋遅延期を露見期にして保存する（以後は再抽選しない）
        internal static void OnExecuted(ProposalState p, TickIndex executed)
        {
            if (!p.HasHiddenError || p.HiddenPhase != HiddenPhases.Pending) return;
            p.HiddenPhase = HiddenPhases.Scheduled;
            p.HiddenRevealQuarter = new TickIndex(executed.Value + (p.HiddenRevealKind == HiddenRevealKind.AtExecution ? 0 : p.HiddenRevealDelay));
        }

        /// <summary>期の初め・実行の直後に呼ぶ（冪等）。露見期に達した誤りを処理し、訂正の提出期に達したら訂正稟議を起案する</summary>
        public static void Step(WorldState s)
        {
            GovernanceState g = s.Governance;
            if (g == null) return;
            int n = g.Proposals.Count;
            for (int i = 0; i < n; i++)
            {
                ProposalState p = g.Proposals[i];
                if (!p.HasHiddenError || p.Status != ProposalStatus.Executed) continue;
                if (p.HiddenPhase == HiddenPhases.Scheduled && s.Tick.Value >= p.HiddenRevealQuarter.Value) Reveal(g, p);
                if (p.HiddenPhase == HiddenPhases.Revealed && !p.CorrectionDone && s.Tick.Value >= p.CorrectionDueQuarter.Value) AmendmentProposals.StartCorrection(s, p);
            }

            g.Normalize();
        }

        // 露見: 起案者 −4、見落とした確認者へ監督減点、訂正の提出期（H=2×正直さ＋慎重−野心）を決める。手戻り損失は未計算のまま
        private static void Reveal(GovernanceState g, ProposalState p)
        {
            p.HiddenPhase = HiddenPhases.Revealed;
            p.HiddenDiscoveredQuarter = p.HiddenRevealQuarter;
            int responsible = AmendmentProposals.ResponsibleOfficer(g, p);
            if (responsible != 0) AmendmentProposals.ApplyRating(g, responsible, p.Id, p.Version, ControlRatingReasons.Originator, OriginatorPenalty);
            int count = g.HiddenChecks.Count;
            for (int i = 0; i < count; i++)
            {
                HiddenCheckState c = g.HiddenChecks[i];
                if (c.ProposalId != p.Id || c.Version != p.Version || c.Found) continue;
                AmendmentProposals.ApplyRating(g, c.OfficerId, p.Id, p.Version, ControlRatingReasons.Supervisor, -SupervisionPenalty(c.PriorApprovals, c.Confirmers, c.Final));
            }

            int h = 0;
            if (responsible != 0)
            {
                OfficerState o = g.Officers[ProposalDecisionService.OfficerIndex(g, responsible)];
                h = 2 * o.Honesty + o.Caution - o.Ambition;
            }

            p.CorrectionDueQuarter = new TickIndex(p.HiddenDiscoveredQuarter.Value + CorrectionOffset(h));
        }

        /// <summary>H の区分: 150 以上は発見期内、50〜149 は次期、50 未満は 2 期後（§6.2）</summary>
        public static int CorrectionOffset(int h) => h >= 150 ? 0 : h >= 50 ? 1 : 2;

        private static ulong Draw(WorldState s, ProposalState p, int purpose)
            => Carrier.Core.Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.Governance, p.SeriesId, p.DraftedTick.Value, (int)p.Kind, purpose, 0);

        private static int Clip(int lo, int hi, int x) => x < lo ? lo : x > hi ? hi : x;
    }
}
