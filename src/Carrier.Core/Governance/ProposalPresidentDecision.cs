using System.Collections.Generic;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    public enum DecisionOutcome { Ok, Undecided, NotFound, VersionMismatch, ActorMismatch, RoleMismatch, RuleVersionMismatch, NotQualified, RouteRejected, InvalidStatus, InvalidRequest, HardViolation, ReturnLimit, BelowReturnLimit, ReturnCardInvalid }

    // 97-detail-03「サービスと入口契約」。Requested が None なら §5.1 の表（社長版）で判定し、それ以外は社長の選択（承認・却下・差し戻し）。
    public struct ProposalDecisionRequest
    {
        public int ProposalId;
        public int ExpectedVersion;
        public int ActorEmployeeId;
        public int ExpectedOfficerId;
        public OfficerRank ExpectedRole;
        public int ExpectedRuleVersion;
        public ProposalDecisionKind Requested;
        // 差し戻しの理由の札（ProposalReturnCards）。None は札なし（費用 8 割・今までどおり）。差し戻し以外の決裁では使わない
        public ReturnCardKind ReturnCard;
    }

    public static class ProposalPresidentDecision
    {
        internal const int ReturnLimit = 3;
        private const int RejectionQuarters = 4;
        private const int NeedLift = 20;

        // 版・人物・役職・規程版の不一致と、現在の決裁段に属さない操作者を拒否する。Ok のときだけ index が案件を指す。
        internal static DecisionOutcome Validate(WorldState s, ProposalDecisionRequest req, out int index)
        {
            GovernanceState g = s.Governance;
            index = g.Proposals.FindIndex(x => x.Id == req.ProposalId);
            if (index < 0) return DecisionOutcome.NotFound;
            ProposalState p = g.Proposals[index];
            if (p.Version != req.ExpectedVersion) return DecisionOutcome.VersionMismatch;
            int o = ProposalDecisionService.OfficerIndex(g, req.ExpectedOfficerId);
            if (o < 0 || req.ActorEmployeeId != req.ExpectedOfficerId) return DecisionOutcome.ActorMismatch;
            if (g.Officers[o].Rank != req.ExpectedRole) return DecisionOutcome.RoleMismatch;
            if (g.RuleVersion != req.ExpectedRuleVersion) return DecisionOutcome.RuleVersionMismatch;
            ResolvedRoute route = ProposalDecisionService.ResolveRoute(g, p, s.Tick);
            if (route.Error != RouteError.None) return DecisionOutcome.RouteRejected;
            if (!route.Stages.Exists(st => st.Kind == ProposalReviewStage.Decision && st.Slots.Exists(m => m.OfficerId == req.ExpectedOfficerId))) return DecisionOutcome.NotQualified;
            bool open = p.Status == ProposalStatus.Drafted || p.Status == ProposalStatus.Consulted || p.Status == ProposalStatus.WaitingPresident || p.Status == ProposalStatus.WaitingReDecision;
            if (!open || g.DecisionStates.Exists(x => x.ProposalId == p.Id && x.Version == p.Version)) return DecisionOutcome.InvalidStatus;
            bool incomplete = p.Status == ProposalStatus.Drafted;
            for (int i = 0; i < route.Stages[0].Slots.Count; i++) if (ProposalConsultationScoring.MarkIndex(p, route.Stages[0].Slots[i]) < 0) incomplete = true;
            return incomplete ? DecisionOutcome.Undecided : DecisionOutcome.Ok;
        }

        public static DecisionOutcome Decide(WorldState s, ProposalDecisionRequest req)
        {
            int index;
            DecisionOutcome outcome = Validate(s, req, out index);
            if (outcome != DecisionOutcome.Ok) return outcome;
            GovernanceState g = s.Governance;
            ProposalState p = g.Proposals[index];
            bool hard = !AmendmentProposals.IsNoOp(p) && !StarterTemplates.IsMechanicallyValid(s, p);
            ProposalDecisionKind kind = req.Requested != ProposalDecisionKind.None ? req.Requested : Judge(g, p, hard, req.ExpectedOfficerId);
            if (kind != ProposalDecisionKind.Approved && kind != ProposalDecisionKind.Rejected && kind != ProposalDecisionKind.Returned) return DecisionOutcome.InvalidRequest;
            if (kind == ProposalDecisionKind.Approved && hard) return DecisionOutcome.HardViolation;
            // 同じ料金を変える承認済みがあれば社長の承認を断る（承認しても実行の段で黙って落ちた・design-gap P2-7）。専決（Requested=None）は実行の段の先勝ちのまま
            if (req.Requested == ProposalDecisionKind.Approved && GovernanceFlow.PriceRivals(s, p, true).Count > 0) return DecisionOutcome.HardViolation;
            if (kind == ProposalDecisionKind.Returned && ReturnedCount(g, p, s.Tick) >= ReturnLimit) return DecisionOutcome.ReturnLimit;
            if (kind == ProposalDecisionKind.Approved && !AmendmentProposals.CanApply(g, p)) return DecisionOutcome.InvalidStatus;
            // 社長の決裁の段では隠れた誤りを確かめない（§6.4）。承認した稟議の誤りは実行の後に露見する
            ReturnConversion conv = default;
            if (kind == ProposalDecisionKind.Returned)
            {
                // 札つきで束にできない差し戻しは、状態を変えず（回数・作業点・予約を消費せず）拒否する
                conv = req.ReturnCard == ReturnCardKind.None ? ProposalReturnCards.Cost(s, p) : ProposalReturnCards.Convert(s, p, req.ReturnCard);
                if (req.ReturnCard != ReturnCardKind.None && conv.Error != ReturnCardError.None) return DecisionOutcome.ReturnCardInvalid;
            }
            g.Reservations.RemoveAll(x => x.ProposalId == p.Id);
            if (kind == ProposalDecisionKind.Returned) Return(s, p, req.ExpectedOfficerId, hard, conv, req.ReturnCard);
            else if (kind == ProposalDecisionKind.Rejected) { Reject(s, p, req.ExpectedOfficerId, hard); Misconduct.OnPresidentRejected(s, p); }
            else { Approve(s, p, req.ExpectedOfficerId); AmendmentProposals.AfterApprove(s, p); Misconduct.OnPresidentApproved(s, p); }
            g.Normalize();
            return DecisionOutcome.Ok;
        }

        // 上限（当期 3 回）到達後だけ選べる明示保留。無予約・未実行で、Status は期進行を止めない Returned とする。
        // regimeWait=true は印のある稟議を選挙の後に回す（PL-14）: 差し戻しの回数に関わらず選べ、外部待ちとして士気を下げず、選挙の確定の翌期まで再開しない。印が無ければ InvalidRequest
        public static DecisionOutcome Hold(WorldState s, ProposalDecisionRequest req, bool externalWait, bool regimeWait = false)
        {
            int index;
            DecisionOutcome outcome = Validate(s, req, out index);
            if (outcome != DecisionOutcome.Ok) return outcome;
            GovernanceState g = s.Governance;
            ProposalState p = g.Proposals[index];
            int wait = regimeWait ? RegimeWait.MarkedIndex(s, p) : -1;
            if (regimeWait && wait < 0) return DecisionOutcome.InvalidRequest;
            if (!regimeWait && ReturnedCount(g, p, s.Tick) < ReturnLimit) return DecisionOutcome.BelowReturnLimit;
            externalWait |= regimeWait;
            int row = RevisionRow(g, p, s.Tick);
            ProposalRevisionState rev = g.Revisions[row];
            if (rev.HeldSinceQuarter.Value == 0) rev.HeldSinceQuarter = s.Tick;
            if (!externalWait) rev.HoldMoraleAppliedQuarter = s.Tick;
            g.Revisions[row] = rev;
            int o = ProposalDecisionService.OfficerIndex(g, p.DrafterOfficerId);
            int d = o < 0 || externalWait ? -1 : ProposalDecisionService.DepartmentIndex(g, g.Officers[o].DepartmentId);
            if (d >= 0) LowerMorale(g, d, g.Officers[o].Ambition, HeldBefore(g, p.SeriesId, row));
            g.Reservations.RemoveAll(x => x.ProposalId == p.Id);
            Record(g, p, ProposalDecisionKind.Held, req.ExpectedOfficerId, s.Tick, false, 0);
            p.Status = ProposalStatus.Returned;
            if (wait >= 0) RegimeWait.OnHeld(g, wait, s.Tick);
            g.Normalize();
            return DecisionOutcome.Ok;
        }

        // 翌期以降に保留中の最新版から回数 0 の新版を作る（期限は延長しない）。束と見込みは据え置く（選挙の後に回した稟議は、営業 CF だけ結果の政権の E_r に替える・RegimeWait.OnResumed）。今の単価・需要での作り直しは起案時点の真の見込みを持たないとできない DEFER(D-98)
        // 期限の過ぎた保留は閉じ（理由 ReasonExpired）、閉じた ID を expired に入れる（画面が知らせる。黙って消えていた）
        public static int Resume(WorldState s, List<int>? expired = null)
        {
            GovernanceState g = s.Governance;
            int resumed = 0;
            RegimeWait.Settle(s);
            for (int d = 0; d < g.DecisionStates.Count; d++)
            {
                ProposalDecisionState ds = g.DecisionStates[d];
                int i = g.Proposals.FindIndex(x => x.Id == ds.ProposalId && x.Version == ds.Version);
                if (ds.Kind != ProposalDecisionKind.Held || i < 0 || s.Tick.Value <= ds.DecidedTick.Value) continue;
                ProposalState p = g.Proposals[i];
                if (g.Proposals.Exists(x => x.SeriesId == p.SeriesId && x.Version > p.Version) || p.ReturnReasonCardId == GovernanceFlow.ReasonExpired) continue;
                // 選挙の後に回した稟議は、選挙の確定の翌期まで再開しない（PL-14）
                int gate = RegimeWait.ResumeGate(g, p, s.Tick, out int wait);
                if (gate == 1) continue;
                if (p.DueTick.Value != 0 && p.DueTick.Value < s.Tick.Value)
                {
                    p.ReturnReasonCardId = GovernanceFlow.ReasonExpired;
                    expired?.Add(p.Id);
                    if (gate == 0) RegimeWait.OnExpired(g, wait);
                    continue;
                }
                ProposalState np = ProposalRewrite.Derive(g, p, p.Actions, p.Forecast);
                np.Status = ProposalStatus.Consulted;
                np.BaselineVersion = np.Version;
                if (gate == 0) RegimeWait.OnResumed(g, wait, np);
                g.Proposals.Add(np);
                RevisionRow(g, np, s.Tick);
                resumed++;
            }
            g.Normalize();
            return resumed;
        }

        // 期の初め（起案の前）に、机の未決の稟議のうち承認しても実行できない物（ApprovalIsHardViolation）を、起案した部署が取り下げる（ringi-spec §4.4）。
        // 社長の判断ではないので却下の抑止・差し戻しの回数・士気の減り・決裁の記録を付けず、予約も外す。料金の競合は取り下げない（§5.1 の社長留保で防ぐ）
        public static int WithdrawUnexecutable(WorldState s, List<int>? withdrawn = null)
        {
            GovernanceState g = s.Governance;
            int n = 0;
            for (int i = 0; i < g.Proposals.Count; i++)
            {
                ProposalState p = g.Proposals[i];
                bool open = p.Status == ProposalStatus.Drafted || p.Status == ProposalStatus.Consulted || p.Status == ProposalStatus.WaitingPresident || p.Status == ProposalStatus.WaitingReDecision;
                if (!open || g.DecisionStates.Exists(x => x.ProposalId == p.Id && x.Version == p.Version)) continue;
                if (g.Proposals.Exists(x => x.SeriesId == p.SeriesId && x.Version > p.Version)) continue;
                if (!ProposalDecisionService.ApprovalIsHardViolation(s, p)) continue;
                p.Status = ProposalStatus.Returned;
                p.ReturnReasonCardId = GovernanceFlow.ReasonWithdrawn;
                g.Reservations.RemoveAll(x => x.ProposalId == p.Id);
                withdrawn?.Add(p.Id);
                n++;
            }
            if (n > 0) g.Normalize();
            return n;
        }

        // 却下後 4 期は同一起因（系列）の再提出を抑止する。必要度＋20 か新しい法定期限で解除（方針変更は未接続）。
        public static bool IsSuppressed(GovernanceState g, int seriesId, TickIndex tick, int need, TickIndex dueTick)
            => g.RejectionSuppressions.Exists(x => x.SeriesId == seriesId && tick.Value > x.RejectedQuarter.Value && tick.Value <= x.RejectedQuarter.Value + RejectionQuarters && need < x.NeedAtRejection + NeedLift && dueTick.Value <= x.DueTickAtRejection.Value);

        // 系列の起案の時の必要度（束は地域の最大）。鍵の無い系列（変更・訂正・事後）は未定義の 0
        private static int NeedOf(GovernanceState g, int seriesId)
        {
            int need = GovernanceConstants.UndefinedNeedAtRejection;
            foreach (ProposalSeriesKey k in g.SeriesKeys) if (k.SeriesId == seriesId && k.Need > need) need = k.Need;
            return need;
        }

        private static int Row(GovernanceState g, ProposalState p, TickIndex tick) { return g.Revisions.FindIndex(x => x.SeriesId == p.SeriesId && x.Quarter.Value == tick.Value); }
        internal static int ReturnedCount(GovernanceState g, ProposalState p, TickIndex tick) { int i = Row(g, p, tick); return i < 0 ? 0 : g.Revisions[i].ReturnedCount; }

        internal static int RevisionRow(GovernanceState g, ProposalState p, TickIndex tick)
        {
            int i = Row(g, p, tick);
            if (i >= 0) return i;
            g.Revisions.Add(new ProposalRevisionState { SeriesId = p.SeriesId, Quarter = tick, OriginalProposalId = p.OriginalProposalId != 0 ? p.OriginalProposalId : p.Id });
            return g.Revisions.Count - 1;
        }

        internal static void Record(GovernanceState g, ProposalState p, ProposalDecisionKind kind, int officer, TickIndex tick, bool hard, int baseVersion)
        {
            g.DecisionStates.Add(new ProposalDecisionState { ProposalId = p.Id, Version = p.Version, Kind = kind, DeciderOfficerId = officer, AuthorityAmount = p.Forecast.AuthorityAmount, AppliedRuleId = AppliedRule(g, p, tick), DecidedTick = tick, ReasonTemplateId = p.ReasonTemplateId, HardViolationKey = hard ? 1 : 0, ConditionBaseVersion = baseVersion });
            p.DeciderOfficerId = officer;
            p.DecidedTick = tick;
            p.DecisionReasonTemplateId = p.ReasonTemplateId;
        }

        // 得点 < -10 却下 → ハード違反は差し戻し → 懸念なし >=10 承認 → 懸念あり >=30 かつ 攻め+B>=70 承認 → 差し戻し（留保は懸念外）。B は §5.2、L は IdleQuarters。
        private static ProposalDecisionKind Judge(GovernanceState g, ProposalState p, bool hard, int officerId)
        {
            int score = p.SubjectiveCompanyScore + GovernanceConstants.UndefinedPresidentScoreAdjustment;
            if (score < -10) return ProposalDecisionKind.Rejected;
            if (hard) return ProposalDecisionKind.Returned;
            bool concern = p.Consultations.Exists(x => x.Verdict == GovernanceConstants.VerdictConcern);
            if (!concern && score >= 10) return ProposalDecisionKind.Approved;
            OfficerState o = g.Officers[ProposalDecisionService.OfficerIndex(g, officerId)];
            int idle = g.CirculationIdles.FindIndex(x => x.OfficerId == o.Id);
            int bonus = idle < 0 ? 0 : GovernanceConstants.DelegatedBoldnessBonus(g.CirculationIdles[idle].IdleQuarters, o.Boldness, o.Ambition, o.Caution);
            return concern && score >= 30 && o.Boldness + bonus >= 70 ? ProposalDecisionKind.Approved : ProposalDecisionKind.Returned;
        }

        // 専決（ProposalDelegation）の承認・却下も社長と同じ記録と予約を使う
        internal static void RecordApprove(WorldState s, ProposalState p, int officer) => Approve(s, p, officer);
        internal static void RecordReject(WorldState s, ProposalState p, int officer) => Reject(s, p, officer, false);

        // 取締役会に付議する稟議か（社長・専決の決裁の後に議案として付議され、承認されるまで実行されない）。
        //  ① 資金繰りの防衛の借入・国債処分は全件（BoardMaterialityThreshold）。
        //  ② 設備投資・借入・国債の処分のうち、金額の合計が総資産の BoardMaterialityAssetBp（1%）を超えるもの（会社法 362 条 4 項の「重要な財産の処分・多額の借財」の
        //     重要性基準として実務で使われる総資産の約 1%・realism-governance。株式の発行と上場の付議は通常版で扱う DEFER(D-130)）。
        public static bool IsBoardMatter(WorldState s, ProposalState p)
        {
            bool defense = p.Kind == ProposalKind.LiquidityDefense && p.Forecast.AuthorityAmount.Raw >= GovernanceConstants.BoardMaterialityThreshold
                && p.Actions.Exists(a => a.CommandId == GovernanceConstants.CommandIdDrawOrRepayLoan || a.CommandId == GovernanceConstants.CommandIdTradeGovBond);
            if (defense) return true;
            // 返済（28 型）は多額の借財でない
            if (p.Kind == ProposalKind.LoanRepayment) return false;
            long material = 0;
            foreach (ProposalAction a in p.Actions)
                if (a.CommandId == GovernanceConstants.CommandIdPlaceCapex || a.CommandId == GovernanceConstants.CommandIdDrawOrRepayLoan || a.CommandId == GovernanceConstants.CommandIdTradeGovBond)
                    material += a.Amount.Raw;
            if (material <= 0) return false;
            Money assets = Market.PoolPositionLimits.TotalAssets(s, Market.IpoWiring.PlayerSlotOf(s));
            return assets.Raw > 0 && (System.Int128)material * 10_000 > (System.Int128)assets.Raw * GovernanceConstants.BoardMaterialityAssetBp;
        }

        // 社長承認は予約のみ。取締役会事項（IsBoardMatter）は WaitingBoard とし、出る現金は承認の時点で予約する（否決で ResolveBoard が取り消す・人の答え 20261202-6f5d532c）。
        // 取締役会事項の借入・国債売却は入る現金なので予約しない（予約に積むと使える額が借入額だけ減る・core #9）
        private static void Approve(WorldState s, ProposalState p, int officer)
        {
            bool board = IsBoardMatter(s, p);
            if (!board || !GovernanceFlow.IsInflow(p)) s.Governance.Reservations.Add(new BudgetReservation { ProposalId = p.Id, Cash = p.Forecast.CurrentQuarterSpend });
            Record(s.Governance, p, board ? ProposalDecisionKind.WaitingBoard : ProposalDecisionKind.Approved, officer, s.Tick, false, 0);
            p.Status = ProposalStatus.Approved;
        }

        private static void Reject(WorldState s, ProposalState p, int officer, bool hard)
        {
            GovernanceState g = s.Governance;
            g.RejectionSuppressions.RemoveAll(x => x.SeriesId == p.SeriesId);
            g.RejectionSuppressions.Add(new RejectionSuppression { SeriesId = p.SeriesId, RejectedQuarter = s.Tick, NeedAtRejection = NeedOf(g, p.SeriesId), DueTickAtRejection = p.DueTick });
            Record(g, p, ProposalDecisionKind.Rejected, officer, s.Tick, hard, 0);
            p.Status = ProposalStatus.Rejected;
        }

        // 回数・作業点は理由によらず消費。札なしは費用 8 割の変換（変換できる行が無ければ新版なし＝成立案なし）、札つきは conv（Decide が有効を確かめ済み）。
        private static void Return(WorldState s, ProposalState p, int officer, bool hard, ReturnConversion conv, ReturnCardKind card)
        {
            GovernanceState g = s.Governance;
            int row = RevisionRow(g, p, s.Tick);
            ProposalRevisionState rev = g.Revisions[row];
            rev.ReturnedCount++;
            g.Revisions[row] = rev;
            ProposalRewrite.ChargeWork(g, p.LeadDepartmentId);
            Record(g, p, ProposalDecisionKind.Returned, officer, s.Tick, hard, 0);
            p.Status = ProposalStatus.Returned;
            if (conv.Error != ReturnCardError.None) return;
            ProposalState np = ProposalRewrite.Derive(g, p, conv.Actions, conv.Forecast);
            np.Status = ProposalStatus.Drafted;
            np.BaselineVersion = np.Version;
            np.RegionId = conv.RegionId;
            np.SegmentId = conv.SegmentId;
            np.ReturnCardId = (int)card;
            g.Proposals.Add(np);
        }

        // 確認で隠れた誤りが見つかった版の差し戻し（§6.4）。回数・作業点は通常の差し戻しと同じ（回数は上限 3 で止める）。束は変えず、新版は未合議の起案から始める。
        internal static ProposalState ReturnForDiscovery(WorldState s, ProposalState p, int officer)
        {
            GovernanceState g = s.Governance;
            int row = RevisionRow(g, p, s.Tick);
            ProposalRevisionState rev = g.Revisions[row];
            rev.ReturnedCount = GovernanceMath.Min(ReturnLimit, rev.ReturnedCount + 1);
            g.Revisions[row] = rev;
            ProposalRewrite.ChargeWork(g, p.LeadDepartmentId);
            Record(g, p, ProposalDecisionKind.Returned, officer, s.Tick, false, 0);
            p.Status = ProposalStatus.Returned;
            ProposalState np = ProposalRewrite.Derive(g, p, p.Actions, p.Forecast);
            np.Status = ProposalStatus.Drafted;
            np.BaselineVersion = np.Version;
            g.Proposals.Add(np);
            return np;
        }

        // 保留 1 期ごとに起案者へ −min(3, 1+floor(野心/50))。人物単位の士気が無いため起案者の部署士気に適用する。
        // 同じ系列の保留由来の累計は HoldMoraleCap で止める（ringi-spec §4.2 の保留の士気の行・54 点の 112）
        public const int HoldMoraleCap = 10;

        // 保留の前に失う物（ringi-spec §4.2「保留前に失うものを表示」・design-gap P3-5）: 起案部署の士気の下げ幅と、翌期の再開の前に期限が切れて閉じるか。状態を変えない
        public static (int MoraleCut, bool Expires) HoldLoss(WorldState s, ProposalState p)
        {
            GovernanceState g = s.Governance;
            bool expires = p.DueTick.Value != 0 && p.DueTick.Value < s.Tick.Value + 1;
            int o = ProposalDecisionService.OfficerIndex(g, p.DrafterOfficerId);
            if (o < 0 || ProposalDecisionService.DepartmentIndex(g, g.Officers[o].DepartmentId) < 0) return (0, expires);
            int row = g.Revisions.FindIndex(x => x.SeriesId == p.SeriesId && x.Quarter.Value == s.Tick.Value);
            return (MoraleCut(g.Officers[o].Ambition, HeldBefore(g, p.SeriesId, row)), expires);
        }

        private static int MoraleCut(int ambition, int heldBefore)
        {
            int per = GovernanceMath.Min(3, 1 + ambition / 50);
            return GovernanceMath.Max(0, GovernanceMath.Min(per, HoldMoraleCap - heldBefore * per));
        }

        private static void LowerMorale(GovernanceState g, int department, int ambition, int heldBefore)
        {
            int cut = MoraleCut(ambition, heldBefore);
            DepartmentState x = g.Departments[department];
            x.Morale = GovernanceMath.Max(0, x.Morale - cut);
            g.Departments[department] = x;
        }

        // 同じ系列で、この行より前の期に士気を引いた保留の回数
        private static int HeldBefore(GovernanceState g, int seriesId, int row)
        {
            int n = 0;
            for (int i = 0; i < g.Revisions.Count; i++)
                if (i != row && g.Revisions[i].SeriesId == seriesId && g.Revisions[i].HoldMoraleAppliedQuarter.Value != 0) n++;
            return n;
        }

        // 適用規程は案件種別・発効期間が合う規程のうち最上位の役職のもの（同順位は ID 昇順の先頭）。
        private static int AppliedRule(GovernanceState g, ProposalState p, TickIndex tick)
        {
            int best = -1;
            for (int i = 0; i < g.AuthorityRules.Count; i++)
            {
                AuthorityRule r = g.AuthorityRules[i];
                if (r.Kind == p.Kind && r.EffectiveFrom.Value <= tick.Value && (r.EffectiveUntil.Value == 0 || tick.Value <= r.EffectiveUntil.Value) && (best < 0 || r.Rank > g.AuthorityRules[best].Rank)) best = i;
            }
            return best < 0 ? 0 : g.AuthorityRules[best].Id;
        }
    }
}
