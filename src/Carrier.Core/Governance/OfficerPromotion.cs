using System.Collections.Generic;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    /// <summary>候補 1 人の表示用の値（画面が Core の状態から読む・R-041 の比較画面）</summary>
    public struct PromotionCandidateView
    {
        public int OfficerId;
        public int DepartmentId;
        public bool Selected;
        public bool IsSpecialist;
        /// <summary>推薦点 ×10（4×管理＋3×専門性＋2×調整＋忠誠・専門性＝(分析＋実行)/2）</summary>
        public int Score10;
        /// <summary>昇進前・後の審査の処理能力（点）。主任専門員の前は 0・課長は 8k</summary>
        public int CapacityBefore, CapacityAfter;
        /// <summary>部署横断の審査の消費の倍率（%）＝100−調整/2</summary>
        public int CrossReviewPercent;
        /// <summary>給与の固定費の増分（1 期あたり）</summary>
        public Money SalaryDeltaPerQuarter;
    }

    /// <summary>
    /// 部長の増員（昇進）の稟議（R-041・PL 裁定 scratch/dec097/coreall/astra-r041-answer.md）。
    /// 全社の審査の借越が 2 期続いたら人事総務部が起案する。同時 1 件・決裁の後 4 期は起案しない。候補は 勤続 4 期・管理 40 以上の課長・主任専門員から推薦点の上位 3 人を起案時に固定する。
    /// 稟議の束は候補 1 人につき 1 行（OrganizationEffect=Appoint・OrganizationTargetId=役員 Id・Quantity=推薦点×10・Amount=給与の増分・RateBp=1 が選択中・Sequence 0 が推薦）。
    /// 承認で期末に選んだ人が部長になり（審査 16k 追加・課長なら 8k 除去）、給与の差は実行の次の期から毎期 PayOrganizationCost（固定費）で払う。社長留保（ringi-spec §7.1 役職者人事）。
    /// 部長以上の自発の退職と後任の起案は無い（仕様も欠員の経路 ringi-spec 549 行と解任 832 行だけ）DEFER(D-62)
    /// </summary>
    public static class OfficerPromotion
    {
        public const int StreakQuarters = 2;
        public const int CooldownQuarters = 4;
        public const int MinTenureQuarters = 4;
        public const int MinManagement = 40;
        public const int MaxCandidates = 3;
        // 給与倍率（ringi-spec §12.1・÷10）。課長 1.5・部長 2.5・主任専門員 1.4（課長相当・32 点の 4 の決定）
        private const int DirectorPayTenths = 25, ChiefPayTenths = 15, SpecialistPayTenths = 14;

        /// <summary>審査の処理能力（点・課長 8／部長 16／執行役員 24 に (50+管理)/100・主任専門員は 0）。画面の審査枠の表示が読む</summary>
        public static int ReviewCapacity(GovernanceState g, int officerId) => ProposalConsultationScoring.Capacity(g, officerId);

        public static int Score10(OfficerState o) => 4 * o.Management + 3 * ((o.Analysis + o.Execution) / 2) + 2 * o.Coordination + o.Loyalty;

        public static bool IsEligible(OfficerState o) => o.Rank == OfficerRank.SectionChief && o.TenureQuarters >= MinTenureQuarters && o.Management >= MinManagement;

        /// <summary>推薦点の上位 3 人（同点は役員 Id 昇順）。条件を満たす人が居なければ空</summary>
        public static List<OfficerState> Candidates(GovernanceState g)
        {
            var list = new List<OfficerState>();
            foreach (OfficerState o in g.Officers) if (IsEligible(o)) list.Add(o);
            list.Sort((a, b) => Score10(a) != Score10(b) ? Score10(b).CompareTo(Score10(a)) : a.Id.CompareTo(b.Id));
            if (list.Count > MaxCandidates) list.RemoveRange(MaxCandidates, list.Count - MaxCandidates);
            return list;
        }

        /// <summary>その期に、どこかの役職者の審査の借越が出ていたか</summary>
        public static bool IsOverdrawn(GovernanceState g, int quarter)
        {
            foreach (OfficerReviewCapacity c in g.ReviewCapacities) if (c.Quarter.Value == quarter && c.MandatoryDebt > 0) return true;
            return false;
        }

        /// <summary>この期に起案するか: 直前 2 期とも借越・決裁の後 4 期は不可・未決の増員が無い</summary>
        public static bool IsDue(GovernanceState g, TickIndex tick)
        {
            int t = tick.Value;
            if (t < StreakQuarters) return false;
            for (int q = t - StreakQuarters; q < t; q++) if (!IsOverdrawn(g, q)) return false;
            foreach (ProposalDecisionState d in g.DecisionStates)
            {
                ProposalState? p = g.Proposals.Find(x => x.Id == d.ProposalId && x.Version == d.Version);
                if (p != null && p.Kind == ProposalKind.Promotion && t - d.DecidedTick.Value <= CooldownQuarters) return false;
            }
            return Candidates(g).Count > 0;
        }

        /// <summary>課員 1 人 1 期の基準給与（会社の費用・法定福利込み）＝StarterTemplates.BaseWage</summary>
        public static long StaffPayPerQuarter(WorldState state) => StarterTemplates.BaseWage(state);

        /// <summary>課長・部長の 1 期の給与＝基準給与×役職の倍率（部長 2.5・課長 1.5・専門職の課長 1.4）。ほかの役職は倍率が無いので -1</summary>
        public static long PayPerQuarter(WorldState state, OfficerState o)
        {
            int tenths = o.Rank == OfficerRank.Director ? DirectorPayTenths : o.Rank == OfficerRank.SectionChief ? (o.Specialist ? SpecialistPayTenths : ChiefPayTenths) : -1;
            return tenths < 0 ? -1 : StarterTemplates.BaseWage(state) * tenths / 10;
        }

        /// <summary>給与の増分（1 期）＝基準給与×(2.5−いまの倍率)</summary>
        public static long SalaryDelta(long wage, OfficerState o) => wage * (DirectorPayTenths - (o.Specialist ? SpecialistPayTenths : ChiefPayTenths)) / 10;

        // 部長の処理能力（ProposalConsultationScoring.Capacity の部長の行と同じ）
        private static int DirectorCapacity(OfficerState o) => 16 * (50 + o.Management) / 100;
        internal static int CurrentCapacity(OfficerState o) => o.Specialist ? 0 : 8 * (50 + o.Management) / 100;

        /// <summary>起案時の束（推薦の順・先頭が選択中）。候補が無ければ空</summary>
        internal static List<ProposalAction> BuildActions(GovernanceState g, long wage)
        {
            var actions = new List<ProposalAction>();
            foreach (OfficerState o in Candidates(g)) actions.Add(AppointBundle.Row(actions.Count, o.DepartmentId, o.Id, Score10(o), SalaryDelta(wage, o), actions.Count == 0));
            return actions;
        }

        public static int SelectedIndex(ProposalState p) => AppointBundle.SelectedIndex(p);

        public static int SelectedOfficerId(ProposalState p) => AppointBundle.SelectedId(p);

        /// <summary>選んだ人が、いまも課長・主任専門員か（実行の可否・IsMechanicallyValid が使う）</summary>
        internal static bool SelectedStillValid(GovernanceState g, ProposalState p) => AppointBundle.StillValid(g, ProposalKind.Promotion, SelectedOfficerId(p));

        /// <summary>画面が候補を並べる元。承認前は候補の値を、いまの役員の状態から出す</summary>
        public static List<PromotionCandidateView> View(GovernanceState g, ProposalState p)
        {
            var list = new List<PromotionCandidateView>();
            foreach (ProposalAction a in p.Actions)
            {
                if (a.OrganizationEffect != OrganizationEffectKind.Appoint) continue;
                int at = g.Officers.FindIndex(x => x.Id == a.OrganizationTargetId);
                if (at < 0) continue;
                OfficerState o = g.Officers[at];
                list.Add(new PromotionCandidateView
                {
                    OfficerId = o.Id, DepartmentId = o.DepartmentId, Selected = a.RateBp == 1, IsSpecialist = o.Specialist, Score10 = (int)a.Quantity,
                    CapacityBefore = CurrentCapacity(o), CapacityAfter = DirectorCapacity(o), CrossReviewPercent = 100 - o.Coordination / 2, SalaryDeltaPerQuarter = a.Amount,
                });
            }
            return list;
        }

        /// <summary>候補の中から選び直す（未決のあいだだけ）。見込みの費用も選んだ人の給与の増分に合わせる</summary>
        public static bool Choose(GovernanceState g, int proposalId, int officerId) => AppointBundle.Choose(g, proposalId, ProposalKind.Promotion, officerId);

        /// <summary>実行した期の終わりに、選んだ人を部長にする（次の期から審査の能力が部長の分になる）</summary>
        public static void ApplyExecuted(GovernanceState g, ProposalState p)
        {
            int at = g.Officers.FindIndex(x => x.Id == SelectedOfficerId(p));
            if (at < 0 || g.Officers[at].Rank != OfficerRank.SectionChief) return;
            OfficerState o = g.Officers[at];
            o.Rank = OfficerRank.Director;
            o.Specialist = false;
            g.Officers[at] = o;
        }

        /// <summary>実行済みの増員の給与の増分の合計（1 期）。実行の次の期から毎期の固定費に乗る</summary>
        public static long Payroll(GovernanceState g)
        {
            long sum = 0;
            foreach (ProposalState p in g.Proposals)
            {
                if (p.Kind != ProposalKind.Promotion || p.Status != ProposalStatus.Executed) continue;
                int i = SelectedIndex(p);
                if (i >= 0) sum += p.Actions[i].Amount.Raw;
            }
            return sum;
        }

        internal static void Validate(ProposalState p, HashSet<int> officers) => AppointBundle.Validate(p, ProposalKind.Promotion, officers);
    }
}
