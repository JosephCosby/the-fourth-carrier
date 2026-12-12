using System.Collections.Generic;
using Carrier.Core.Model;
using Carrier.Core.Politics;

namespace Carrier.Core.Governance
{
    /// <summary>頼んだ稟議を部署が今期に書けるか（ProposalGenerator.CheckRequest）</summary>
    public enum PresidentRequestCheck
    {
        Ready,
        // 部署が今期に書ける数（起案点）を使い切った。次の期の頭に先に書かせられる
        Busy,
        // 同じ部署・種類・地域の稟議がもう未決で残っている
        Duplicate,
        // 頼む理由が無い（圏外が無い・資金が足りている）
        NotNeeded,
        // 部署が組めない（額が 0・広告の枠を超える・命令が受理されない）
        CannotBuild,
        NoDepartment,
        // RequestProposal だけが返す: 重なる未決の稟議を断らず社長の決裁へ回した（proposalId がその稟議）
        Promoted,
    }

    /// <summary>断りの後に打てる次の手（画面が文にする）</summary>
    public enum RequestNextMove { None, Borrow, CostReview }

    // 社長が秘書を通して頼む稟議（期中の起案）。候補の作り・採点・採用は期首の起案と同じ道を通し、題の地域と規模は部署が書き換えない
    public static partial class ProposalGenerator
    {
        public static PresidentRequestCheck CheckRequest(WorldState state, PresidentRequest request)
        {
            if (state.Governance == null || state.GovernanceMode != GovernanceMode.Ringi) return PresidentRequestCheck.NoDepartment;
            PresidentRequestCheck why;
            ProposalCandidate candidate;
            if (!TryRequestCandidate(state, request, out candidate, out why)) return why;
            if (IsOpenDuplicate(state.Governance, candidate)) return PresidentRequestCheck.Duplicate;
            ProposalState built;
            if (!StarterTemplates.TryBuild(state, candidate, out built)) return PresidentRequestCheck.CannotBuild;
            return HasWork(state.Governance, candidate.DepartmentId) || CanBorrow(state.Governance, request, candidate.DepartmentId) ? PresidentRequestCheck.Ready : PresidentRequestCheck.Busy;
        }

        // 採用の頼みは前借りが残っていなければ起案点が無くても書く（ringi-spec §2.5・不足は Adopt が借りにして次の期以降に返す）。人事総務部が手いっぱいで採用を頼めず、どの部署も人が減って詰んだ（gp-supply・20261210-a2d1a51a）
        private static bool CanBorrow(GovernanceState governance, PresidentRequest request, int departmentId)
        {
            int d = Department(governance, departmentId);
            return request.Kind == PresidentRequestKind.Hire && d >= 0 && governance.Departments[d].ProposalWorkOverdraft == 0;
        }

        /// <summary>今期のうちに部署に書かせる。書けたら起案した稟議（合議の前）を返す。書けなければ null（理由は CheckRequest）</summary>
        public static ProposalState? DraftRequest(WorldState state, PresidentRequest request, IProposalEstimator? estimator)
        {
            if (CheckRequest(state, request) != PresidentRequestCheck.Ready) return null;
            GovernanceBootstrap.EnsureAuthorityRules(state.Governance); // 型を足す前の保存には新しい型の規程の行が無い（ringi-spec §2.5）
            PresidentRequestCheck why;
            ProposalCandidate candidate;
            TryRequestCandidate(state, request, out candidate, out why);
            // 銀行の話の稟議になるのは資金が足りているときだけ（足りないときは通常の稟議。Adopt が現金を押さえる前に見る）
            bool bankDraft = request.Kind == PresidentRequestKind.Funding
                && StarterTemplates.UsableCash(state) >= StarterTemplates.SafeCashLevel(state);
            List<ProposalCandidate> scored = Scored(state, estimator, new List<ProposalCandidate> { candidate }, out int reserved);
            if (scored.Count == 0) return null;
            ProposalState proposal = Adopt(state, scored[0]);
            proposal.PresidentRequested = true;
            state.Governance.NextProposalSeriesId += reserved;
            if (bankDraft) Misconduct.ConsumeBankFunding(state);
            return proposal;
        }

        /// <summary>部署の手が空かないとき、次の期の起案でほかの候補より先に書かせる（PendingRequests）</summary>
        // 同じ種類・地域・部署の頼みは 1 件にまとめ、後から頼んだ規模に置き換える（同じ稟議が 2 件届かない・rev-v36 k5）
        public static void QueueRequest(WorldState state, PresidentRequest request)
        {
            List<PresidentRequest> pending = state.Governance.PendingRequests;
            int same = pending.FindIndex(p => p.Kind == request.Kind && p.RegionId == request.RegionId && p.DepartmentId == request.DepartmentId);
            if (same >= 0) pending[same] = request;
            else pending.Add(request);
        }

        // 期首: 持ち越した頼みを先に書く。今期も手が空かなければもう 1 期持ち越し、組めなくなった・同じ稟議が残っている頼みは捨てる
        private static void DraftQueuedRequests(WorldState state, IProposalEstimator? estimator)
        {
            GovernanceState governance = state.Governance;
            if (governance.PendingRequests.Count == 0) return;
            var queued = new List<PresidentRequest>(governance.PendingRequests);
            governance.PendingRequests.Clear();
            foreach (PresidentRequest request in queued)
            {
                PresidentRequestCheck check = CheckRequest(state, request);
                if (check == PresidentRequestCheck.Ready) DraftRequest(state, request, estimator);
                else if (check == PresidentRequestCheck.Busy) governance.PendingRequests.Add(request);
            }
        }

        private static bool TryRequestCandidate(WorldState state, PresidentRequest request, out ProposalCandidate candidate, out PresidentRequestCheck why)
        {
            candidate = default;
            why = PresidentRequestCheck.NoDepartment;
            GovernanceState governance = state.Governance;
            int scale = request.ScalePct > 0 ? request.ScalePct : 100;
            int market = request.RegionId;
            bool regional = request.Kind != PresidentRequestKind.Funding && request.Kind != PresidentRequestKind.Hire && request.Kind != PresidentRequestKind.AdIncrease && request.Kind != PresidentRequestKind.LoanRepayment;
            if (regional && (market < 0 || market >= Dim.Markets)) return false;
            int d;
            switch (request.Kind)
            {
                case PresidentRequestKind.Congestion:
                case PresidentRequestKind.Quality:
                    d = DepartmentByKind(governance, DepartmentKind.Network);
                    if (d < 0) return false;
                    candidate = NewCandidate(governance, governance.Departments[d], ProposalKind.CongestionRelief, market, -1, market, scale);
                    break;
                case PresidentRequestKind.Coverage:
                {
                    d = DepartmentByKind(governance, DepartmentKind.Network);
                    if (d < 0) return false;
                    int coverage = (int)(state.Cov[WorldState.IdxCM(Player, market)].Raw * 100 / Fx.OneRaw);
                    // 被覆が 100% でも地下・屋内の圏外が残る（Core は被覆の率しか持たない）ので断らず、設備の増強（品質）へ回す
                    ProposalKind coverageKind = coverage >= 100 ? ProposalKind.CongestionRelief : ProposalKind.OutOfCoverageExpansion;
                    candidate = NewCandidate(governance, governance.Departments[d], coverageKind, market, -1, market, scale);
                    break;
                }
                case PresidentRequestKind.Acquisition:
                    d = DepartmentByKind(governance, DepartmentKind.SalesPlanning);
                    if (d < 0) return false;
                    candidate = NewCandidate(governance, governance.Departments[d], ProposalKind.CoreRegionAcquisition, market, WeakestSegment(state, market), 0, scale);
                    break;
                case PresidentRequestKind.Churn:
                    d = DepartmentByKind(governance, DepartmentKind.CustomerCare);
                    if (d < 0) return false;
                    candidate = NewCandidate(governance, governance.Departments[d], ProposalKind.ChurnPrevention, market, WeakestSegment(state, market), market, scale);
                    break;
                case PresidentRequestKind.Funding:
                {
                    d = DepartmentByKind(governance, DepartmentKind.Finance);
                    if (d < 0) return false;
                    Money safe = AuctionBidding.CashOpexPerTick(state, Player) * GovernanceConstants.SafeCashQuarters;
                    long shortfall = StarterTemplates.SafeCashLevel(state) - StarterTemplates.UsableCash(state);
                    // 銀行の担当の話を受けた後は、資金が足りていても書かせられる（misconduct.md §10）
                    bool bank = shortfall <= 0 && Misconduct.BankFundingOpen(state);
                    if (safe.Raw <= 0 || (shortfall <= 0 && !bank)) { why = PresidentRequestCheck.NotNeeded; return false; }
                    candidate = NewCandidate(governance, governance.Departments[d], ProposalKind.LiquidityDefense, -1, -1, 0, bank ? MisconductParams.BankFundingNeedPct : GovernanceMath.Min(100, (int)(shortfall * 100 / safe.Raw)));
                    break;
                }
                case PresidentRequestKind.AdIncrease:
                    d = DepartmentByKind(governance, DepartmentKind.SalesPlanning);
                    if (d < 0) return false;
                    candidate = NewCandidate(governance, governance.Departments[d], ProposalKind.AdIncrease, -1, -1, 0, scale);
                    break;
                case PresidentRequestKind.LoanRepayment:
                    d = DepartmentByKind(governance, DepartmentKind.Finance);
                    if (d < 0) return false;
                    if (state.Debt[Player].Raw <= 0) { why = PresidentRequestCheck.NotNeeded; return false; }
                    candidate = NewCandidate(governance, governance.Departments[d], ProposalKind.LoanRepayment, -1, -1, 0, scale);
                    break;
                case PresidentRequestKind.Hire:
                {
                    d = DepartmentByKind(governance, DepartmentKind.HumanResources);
                    if (d < 0 || Department(governance, request.DepartmentId) < 0) return false;
                    candidate = NewCandidate(governance, governance.Departments[d], ProposalKind.Hire, -1, request.DepartmentId, request.DepartmentId, 100);
                    break;
                }
                default:
                    return false;
            }
            // 規模の分母は期の初めの起案点（ProposalWorkAvailable）。NewCandidate の残りの点で割ると、期の後半ほど同じ「目安どおり」の額が大きくなった（rev-v36 の 3）
            if (regional)
            {
                DepartmentState department = governance.Departments[d];
                int proposable = GovernanceMath.Max(1, department.ProposalWorkAvailable / WorkPerProposal);
                candidate.StandardSize = new Money(department.BudgetGuide.Raw * candidate.Need / (100 * proposable));
            }
            candidate.Requested = true;
            return true;
        }

        // 期首の AddCandidate と同じ重複の決まり（同じ部署・種類・客層・地域の未決の稟議がある）
        private static bool IsOpenDuplicate(GovernanceState governance, ProposalCandidate candidate)
        {
            var probe = new List<ProposalCandidate>();
            AddCandidate(governance, probe, candidate);
            return probe.Count == 0;
        }

        /// <summary>重なる未決の稟議を断らず社長の決裁に回す（専決にかけない）。決裁前の稟議だけ。回せなければ null（承認済み・実行済み・無い）</summary>
        public static ProposalState? PromoteOpenDuplicate(WorldState state, PresidentRequest request)
        {
            ProposalState? p = OpenDuplicateOf(state, request);
            if (p == null) return null;
            switch (p.Status)
            {
                case ProposalStatus.Drafted:
                case ProposalStatus.Consulted:
                case ProposalStatus.WaitingPresident:
                case ProposalStatus.WaitingDelegated:
                case ProposalStatus.ReviseAfterCondition:
                case ProposalStatus.WaitingReDecision:
                    p.PresidentRequested = true;
                    return p;
                default:
                    return null;
            }
        }

        /// <summary>断られた後に打てる次の手: 現金が安全の水準に届かなければ借入、広告を削れるなら費用の見直し、どちらも無ければ None</summary>
        public static RequestNextMove NextMoveAfterRefusal(WorldState state, PresidentRequest request, PresidentRequestCheck check)
        {
            if (check == PresidentRequestCheck.Ready || check == PresidentRequestCheck.Promoted || check == PresidentRequestCheck.Busy || check == PresidentRequestCheck.NoDepartment) return RequestNextMove.None;
            if (state.Governance == null) return RequestNextMove.None;
            // 返済の断りに借入は勧めない
            if (request.Kind != PresidentRequestKind.LoanRepayment && StarterTemplates.UsableCash(state) < StarterTemplates.SafeCashLevel(state) && state.Undrawn[Player].Raw > 0) return RequestNextMove.Borrow;
            if (StarterTemplates.CostReviewCutBp(state, out _) > 0) return RequestNextMove.CostReview;
            return RequestNextMove.None;
        }

        /// <summary>広告の増額を頼んだときの増分 bp（規模 50・100・150 で 16・33・50）。秘書の文が読む</summary>
        public static int AdIncreaseStepBp(int scalePct) => (int)StarterTemplates.AdIncreaseStepBp(scalePct);

        /// <summary>借入の返済を頼んだときの額（借入残高と、使える現金のうち安全の水準を超える分×規模÷150 の小さい方）。0 以下なら返せない。秘書の文が読む</summary>
        public static Money RepaymentAmount(WorldState state, int scalePct = 150) => new Money(GovernanceMath.Max(0L, StarterTemplates.RepaymentAmount(state, scalePct)));

        /// <summary>頼みと重なる未決の稟議（CheckRequest が Duplicate を返すときの相手・系列の最新の版）。無ければ null</summary>
        public static ProposalState? OpenDuplicateOf(WorldState state, PresidentRequest request)
        {
            PresidentRequestCheck why;
            ProposalCandidate candidate;
            if (state.Governance == null || !TryRequestCandidate(state, request, out candidate, out why)) return null;
            ProposalState? found = null;
            foreach (ProposalState p in state.Governance.Proposals)
            {
                var one = new GovernanceState();
                one.Proposals.Add(p);
                if (!IsOpenDuplicate(one, candidate)) continue;
                if (found == null || (p.SeriesId == found.SeriesId && p.Id > found.Id)) found = p;
            }
            return found;
        }
    }
}
