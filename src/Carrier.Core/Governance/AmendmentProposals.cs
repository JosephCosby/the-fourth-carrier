using System.Collections.Generic;
using Carrier.Core.Economy;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    public enum AmendmentOutcome { Ok, NotFound, NotPending, InvalidRequest, Duplicate, NoResponsible }

    /// <summary>
    /// 変更・訂正・事後の稟議（ringi-spec §6.1〜6.3）と統制評価の台帳。
    /// 仕様からの読み（PL 裁定）: 変更は承認済み・未実行の親の全量置換だけ（自動の起案条件・追加差分は実績が無いので作らない）。訂正は空束で、実行は何も動かさず注記の結びだけ。
    /// 事後は追認／不承認の二択で元操作を再実行しない。契約・通知・災害との接続は無いので、失念と緊急先行実行の率は純関数だけ。
    /// </summary>
    public static class AmendmentProposals
    {
        // 統制評価は 0〜100・初期 50。人事・権限への接続は無い
        public static int ControlRatingOf(GovernanceState g, int officerId)
        {
            int i = g.ControlRatings.FindIndex(x => x.OfficerId == officerId);
            return i < 0 ? ControlRatingReasons.Initial : g.ControlRatings[i].Value;
        }

        /// <summary>同じ（役職者・稟議・版・理由）は一度だけ適用する。適用したら true</summary>
        internal static bool ApplyRating(GovernanceState g, int officerId, int proposalId, int version, int reason, int delta)
        {
            if (ProposalDecisionService.OfficerIndex(g, officerId) < 0) return false;
            if (g.RatingApplications.Exists(x => x.OfficerId == officerId && x.ProposalId == proposalId && x.Version == version && x.Reason == reason)) return false;
            g.RatingApplications.Add(new ControlRatingApplication { OfficerId = officerId, ProposalId = proposalId, Version = version, Reason = reason, Delta = delta });
            int i = g.ControlRatings.FindIndex(x => x.OfficerId == officerId);
            int now = i < 0 ? ControlRatingReasons.Initial : g.ControlRatings[i].Value;
            var row = new ControlRating { OfficerId = officerId, Value = GovernanceMath.Max(0, GovernanceMath.Min(100, now + delta)) };
            if (i < 0) g.ControlRatings.Add(row); else g.ControlRatings[i] = row;
            return true;
        }

        // 起案者、不在なら主管部署の現責任者（§6.1 の引継ぎ）
        internal static int ResponsibleOfficer(GovernanceState g, ProposalState p)
        {
            if (ProposalDecisionService.OfficerIndex(g, p.DrafterOfficerId) >= 0) return p.DrafterOfficerId;
            int d = ProposalDecisionService.DepartmentIndex(g, p.LeadDepartmentId);
            return d >= 0 && ProposalDecisionService.OfficerIndex(g, g.Departments[d].LeaderOfficerId) >= 0 ? g.Departments[d].LeaderOfficerId : 0;
        }

        // 訂正と事後は束を持たない（原文への注記・報告の決裁だけ）ので、機械検証と実行の命令化を通さず実行済みにする
        internal static bool IsNoOp(ProposalState p) => (p.Purpose == ProposalPurpose.Correction || p.Purpose == ProposalPurpose.ExPost) && p.Actions.Count == 0;

        private static bool IsOpen(ProposalStatus s) => s == ProposalStatus.Drafted || s == ProposalStatus.Consulted || s == ProposalStatus.WaitingPresident || s == ProposalStatus.WaitingDelegated || s == ProposalStatus.WaitingReDecision || s == ProposalStatus.ReviseAfterCondition;

        private static ProposalState NewProposal(WorldState s, ProposalState basis, ProposalPurpose purpose, int drafter)
        {
            GovernanceState g = s.Governance;
            return new ProposalState
            {
                Id = g.NextProposalId++, SeriesId = g.NextProposalSeriesId++, Version = 1, DraftedTick = s.Tick, DrafterOfficerId = drafter,
                LeadDepartmentId = basis.LeadDepartmentId, Kind = basis.Kind, TitleTemplateId = basis.TitleTemplateId, ReasonTemplateId = basis.ReasonTemplateId,
                RegionId = basis.RegionId, SegmentId = basis.SegmentId, Status = ProposalStatus.Drafted, Purpose = purpose,
            };
        }

        // ---- 変更（§6.1・全量置換） ----

        /// <summary>
        /// 承認済み・未実行の親を、新しい束（変更後の全束）で置き換える変更稟議を起案して合議・専決にかける。起案者は親の起案者（不在なら主管の責任者）。
        /// 権限判定額は同系列（親の連鎖）の直近 4 期に実行済みの額に今回の額を足す（過去の支出を引いて専決枠を作らない）。置換は承認の時に行い、起案・却下では親の予約を変えない
        /// </summary>
        public static AmendmentOutcome CreateChange(WorldState s, int parentProposalId, IList<ProposalAction> actions, out int newProposalId)
        {
            newProposalId = 0;
            GovernanceState g = s.Governance;
            ProposalState? parent = g.Proposals.Find(x => x.Id == parentProposalId);
            if (parent == null) return AmendmentOutcome.NotFound;
            if (!IsReplaceable(g, parent, parent.Version)) return AmendmentOutcome.NotPending;
            if (actions == null || actions.Count == 0 || !StarterTemplates.IsMechanicallyValid(s, new ProposalState { Kind = parent.Kind, Actions = new List<ProposalAction>(actions) })) return AmendmentOutcome.InvalidRequest;
            if (g.Proposals.Exists(x => x.ParentProposalId == parent.Id && x.Purpose == ProposalPurpose.Change && IsOpen(x.Status))) return AmendmentOutcome.Duplicate;
            int drafter = ResponsibleOfficer(g, parent);
            if (drafter == 0) return AmendmentOutcome.NoResponsible;
            ProposalState np = NewProposal(s, parent, ProposalPurpose.Change, drafter);
            np.RelatedDepartmentIds = new List<int>(parent.RelatedDepartmentIds);
            np.DueTick = parent.DueTick;
            np.ParentProposalId = parent.Id;
            np.ParentVersion = parent.Version;
            np.BaselineVersion = np.Version;
            np.Actions = new List<ProposalAction>(actions);
            np.Forecast = ProposalRewrite.Spend(parent, np.Actions);
            np.Forecast.AuthorityAmount = new Money(np.Forecast.AuthorityAmount.Raw + StarterTemplates.PriceCutLoss(s, np.Actions, np.Forecast.RevenueLoss).Raw + ExecutedFamilyAuthority(g, parent, s.Tick));
            g.Proposals.Add(np);
            g.Normalize();
            // 合議は必須（§3）。同じ期の専決にかける（社長の机に残るのは限度を超えた変更）
            ProposalDecisionService.CompleteConsultations(s, np.Id, new Money(Sr.Read(s, Sr.C7_Revenue, 1)), true);
            ProposalDelegation.Process(s);
            newProposalId = np.Id;
            return AmendmentOutcome.Ok;
        }

        // 親が承認済み・未実行（取締役会待ちでない）で、変更を起案した時の版のまま
        private static bool IsReplaceable(GovernanceState g, ProposalState parent, int version)
        {
            if (parent.Status != ProposalStatus.Approved || parent.Version != version) return false;
            int ds = g.DecisionStates.FindIndex(x => x.ProposalId == parent.Id && x.Version == parent.Version);
            return ds >= 0 && g.DecisionStates[ds].Kind == ProposalDecisionKind.Approved;
        }

        // 変更の承認の時に親がまだ置換できるか（実行済み・差し戻し済みなら承認を拒む＝二重実行を防ぐ）
        internal static bool CanApply(GovernanceState g, ProposalState p)
        {
            if (p.Purpose != ProposalPurpose.Change) return true;
            ProposalState? parent = g.Proposals.Find(x => x.Id == p.ParentProposalId);
            return parent != null && IsReplaceable(g, parent, p.ParentVersion);
        }

        // 変更の承認の直後: 親の予約と実行対象を一括で外す（親は差し戻し済みの扱い）
        internal static void AfterApprove(WorldState s, ProposalState p)
        {
            if (p.Purpose != ProposalPurpose.Change) return;
            GovernanceState g = s.Governance;
            ProposalState? parent = g.Proposals.Find(x => x.Id == p.ParentProposalId);
            if (parent == null) return;
            g.Reservations.RemoveAll(x => x.ProposalId == parent.Id);
            parent.Status = ProposalStatus.Returned;
            parent.ReturnReasonCardId = GovernanceFlow.ReasonReplaced;
            g.Decisions.Add(new DecisionHistory
            {
                ProposalId = parent.Id, Version = parent.Version, FinalStatus = ProposalStatus.Returned, DeciderOfficerId = p.DeciderOfficerId,
                AuthorityAmount = parent.Forecast.AuthorityAmount, ReasonTemplateId = GovernanceFlow.ReasonReplaced, Tick = s.Tick, ExecutionResult = GovernanceFlow.ReasonReplaced,
            });
            g.Normalize();
        }

        private static int RootSeries(GovernanceState g, ProposalState p)
        {
            for (int guard = 0; p.ParentProposalId != 0 && guard < 64; guard++)
            {
                ProposalState? parent = g.Proposals.Find(x => x.Id == p.ParentProposalId);
                if (parent == null) break;
                p = parent;
            }

            return p.SeriesId;
        }

        // 同系列（親の連鎖）で直近 4 期（今期を含む）に実行された権限判定額の合計
        private static long ExecutedFamilyAuthority(GovernanceState g, ProposalState parent, TickIndex tick)
        {
            int root = RootSeries(g, parent);
            long sum = 0;
            foreach (ProposalState q in g.Proposals)
                if (q.Status == ProposalStatus.Executed && q.DecidedTick.Value >= tick.Value - 3 && RootSeries(g, q) == root) sum += q.Forecast.AuthorityAmount.Raw;
            return sum;
        }

        // ---- 訂正（§6.2） ----

        // 露見した誤りの訂正稟議（空束）。提出期は HiddenError.Reveal が決める。自発の当期訂正は +2、遅れは 1 期ごと −2
        internal static void StartCorrection(WorldState s, ProposalState origin)
        {
            GovernanceState g = s.Governance;
            origin.CorrectionDone = true;
            int drafter = ResponsibleOfficer(g, origin);
            if (drafter == 0) return;
            int late = origin.CorrectionDueQuarter.Value - origin.HiddenDiscoveredQuarter.Value;
            ApplyRating(g, drafter, origin.Id, origin.Version, ControlRatingReasons.SelfCorrection, late <= 0 ? 2 : -2 * late);
            ProposalState np = NewProposal(s, origin, ProposalPurpose.Correction, drafter);
            np.ParentProposalId = origin.Id;
            np.ParentVersion = origin.Version;
            np.BaselineVersion = np.Version;
            g.Proposals.Add(np);
        }

        // ---- 事後・出し忘れ（§6.3） ----

        /// <summary>事後の稟議を起案して社長の決裁待ちにする（合議・専決は通さない）。元の操作は再実行しない</summary>
        public static AmendmentOutcome SubmitExPost(WorldState s, int drafterOfficerId, ProposalKind kind, ExPostCause cause, bool avoidable, out int newProposalId)
        {
            newProposalId = 0;
            GovernanceState g = s.Governance;
            int oi = ProposalDecisionService.OfficerIndex(g, drafterOfficerId);
            if (oi < 0 || cause == ExPostCause.None || !System.Enum.IsDefined(typeof(ExPostCause), cause) || !System.Enum.IsDefined(typeof(ProposalKind), kind)) return AmendmentOutcome.InvalidRequest;
            ProposalState np = NewProposal(s, new ProposalState { Kind = kind, LeadDepartmentId = g.Officers[oi].DepartmentId }, ProposalPurpose.ExPost, drafterOfficerId);
            np.ExPostCause = cause;
            np.ExPostAvoidable = avoidable;
            np.Status = ProposalStatus.WaitingPresident;
            g.Proposals.Add(np);
            g.Normalize();
            newProposalId = np.Id;
            return AmendmentOutcome.Ok;
        }

        /// <summary>
        /// 追認／不承認の二択（差し戻し・保留は不可）。一度だけ確定し、元操作は再実行しない。
        /// 評価: 緊急対応以外で回避可能なら起案者 −4（追認でも残る）。不承認で回避可能なら追加 −6。正当な緊急対応は追認で手続き減点なし
        /// </summary>
        public static DecisionOutcome ResolveExPost(WorldState s, int proposalId, int deciderOfficerId, bool ratify)
        {
            GovernanceState g = s.Governance;
            ProposalState? p = g.Proposals.Find(x => x.Id == proposalId);
            if (p == null) return DecisionOutcome.NotFound;
            if (p.Purpose != ProposalPurpose.ExPost || p.Status != ProposalStatus.WaitingPresident) return DecisionOutcome.InvalidStatus;
            if (ProposalDecisionService.OfficerIndex(g, deciderOfficerId) < 0 || deciderOfficerId == p.DrafterOfficerId) return DecisionOutcome.ActorMismatch;
            ProposalPresidentDecision.Record(g, p, ratify ? ProposalDecisionKind.Approved : ProposalDecisionKind.Rejected, deciderOfficerId, s.Tick, false, 0);
            p.Status = ratify ? ProposalStatus.Executed : ProposalStatus.Rejected;
            g.Decisions.Add(new DecisionHistory { ProposalId = p.Id, Version = p.Version, FinalStatus = p.Status, DeciderOfficerId = deciderOfficerId, AuthorityAmount = p.Forecast.AuthorityAmount, ReasonTemplateId = p.ReasonTemplateId, Tick = s.Tick });
            if (p.ExPostAvoidable && p.ExPostCause != ExPostCause.Emergency) ApplyRating(g, p.DrafterOfficerId, p.Id, p.Version, ControlRatingReasons.ExPostBase, -4);
            if (!ratify && p.ExPostAvoidable) ApplyRating(g, p.DrafterOfficerId, p.Id, p.Version, ControlRatingReasons.ExPostRejected, -6);
            g.Normalize();
            return DecisionOutcome.Ok;
        }

        /// <summary>失念の担当者・監督課長の几帳面さ G=(2×担当者＋監督課長)/3（整数・切り捨て）</summary>
        public static int ForgetCare(int assigneeDiligence, int supervisorDiligence) => (2 * assigneeDiligence + supervisorDiligence) / 3;

        /// <summary>失念の確率（1/10000）。clip(0,6000, 200+20T+25B+15(100−G)−20C)。T・B・C の測り方と契約の抽選は未接続で、呼び出し元はまだ無い</summary>
        public static int ForgetBp(int handoverShare, int busyness, int care, int safeguards)
            => GovernanceMath.Max(0, GovernanceMath.Min(6000, 200 + 20 * handoverShare + 25 * busyness + 15 * (100 - care) - 20 * safeguards));

        /// <summary>適格な緊急事象で先行実行を選ぶ率（%）。clip(0,80, 10+攻め/2+野心/5−慎重/3+B)。B は §5.2 の大胆化</summary>
        public static int EmergencyChoicePct(int boldness, int ambition, int caution, int boldnessBonus)
            => GovernanceMath.Max(0, GovernanceMath.Min(80, 10 + boldness / 2 + ambition / 5 - caution / 3 + boldnessBonus));
    }
}
