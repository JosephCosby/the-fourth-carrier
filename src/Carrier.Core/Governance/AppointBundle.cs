using System.Collections.Generic;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 人を 1 人選ぶ稟議の束（部長の増員 OfficerPromotion・中途の課長採用 ExternalHire）の共通部品。
    /// 束は候補 1 人につき 1 行（OrganizationEffect=Appoint・OrganizationTargetId=候補の Id・Target0=配属先の部署・Quantity=推薦点×10・Amount=給与（昇進は増分）・RateBp=1 が選択中）。
    /// 型ごとに違うのは候補の Id が指す先（昇進は役員 Id・中途採用は市場の席の人物キー）と、選んだ人がいまも有効かの判定（<see cref="StillValid"/>）だけ。
    /// </summary>
    public static class AppointBundle
    {
        public static bool IsAppointKind(ProposalKind kind) => kind == ProposalKind.Promotion || kind == ProposalKind.ExternalHire;

        internal static ProposalAction Row(int sequence, int department, int targetId, long score10, long amount, bool selected) => new ProposalAction
        {
            Sequence = sequence, Target0 = department, Target1 = -1, Quantity = score10, Amount = new Money(amount),
            RateBp = selected ? 1 : 0, OrganizationEffect = OrganizationEffectKind.Appoint, OrganizationTargetId = targetId,
        };

        /// <summary>選択中の行（無ければ -1）</summary>
        internal static int SelectedIndex(ProposalState p)
        {
            for (int i = 0; i < p.Actions.Count; i++) if (p.Actions[i].OrganizationEffect == OrganizationEffectKind.Appoint && p.Actions[i].RateBp == 1) return i;
            return -1;
        }

        internal static int SelectedId(ProposalState p)
        {
            int i = SelectedIndex(p);
            return i < 0 ? 0 : p.Actions[i].OrganizationTargetId;
        }

        /// <summary>選んだ人が、いまも実行できる状態か。昇進はいまも課長・主任専門員、中途採用はまだ役員になっていない（候補の表は起案の確定で書くので、起案前の検証でも通る）</summary>
        internal static bool StillValid(GovernanceState g, ProposalKind kind, int id)
        {
            if (kind == ProposalKind.ExternalHire) return id > 0 && !g.OfficerPeople.Exists(r => r.PersonKey == id);
            int at = g.Officers.FindIndex(x => x.Id == id);
            return at >= 0 && g.Officers[at].Rank == OfficerRank.SectionChief;
        }

        /// <summary>候補の中から選び直す（未決のあいだだけ）。見込みの費用も選んだ人の給与に合わせる</summary>
        internal static bool Choose(GovernanceState g, int proposalId, ProposalKind kind, int targetId)
        {
            ProposalState? p = g.Proposals.Find(x => x.Id == proposalId && x.Kind == kind);
            if (p == null || !(p.Status == ProposalStatus.Drafted || p.Status == ProposalStatus.Consulted || p.Status == ProposalStatus.WaitingPresident || p.Status == ProposalStatus.WaitingReDecision)) return false;
            if (g.DecisionStates.Exists(x => x.ProposalId == p.Id && x.Version == p.Version)) return false;
            int to = p.Actions.FindIndex(a => a.OrganizationEffect == OrganizationEffectKind.Appoint && a.OrganizationTargetId == targetId);
            if (to < 0) return false;
            for (int i = 0; i < p.Actions.Count; i++)
            {
                ProposalAction a = p.Actions[i];
                a.RateBp = i == to ? 1 : 0;
                p.Actions[i] = a;
            }
            SetSpend(p);
            return true;
        }

        /// <summary>見込みの費用＝選んだ人の給与（当期は一度の費用または増分・4 期は当期＋次の期から毎期の 3 期分）</summary>
        internal static void SetSpend(ProposalState p)
        {
            int i = SelectedIndex(p);
            Money amount = i < 0 ? Money.Zero : p.Actions[i].Amount;
            p.Forecast.CurrentQuarterSpend = amount;
            p.Forecast.FourQuarterSpend = amount * 4;
            p.Forecast.AuthorityAmount = amount;
        }

        /// <summary>束の形の検査（保存の読込・検証）。kind でない稟議は見ない。validIds は候補の Id が指せる先</summary>
        internal static void Validate(ProposalState p, ProposalKind kind, HashSet<int> validIds)
        {
            if (p.Kind != kind || p.Actions.Count == 0) return; // 訂正稟議（§6.2）は同じ型で束が空
            int selected = 0;
            foreach (ProposalAction a in p.Actions)
            {
                if (a.OrganizationEffect != OrganizationEffectKind.Appoint || !validIds.Contains(a.OrganizationTargetId) || (a.RateBp != 0 && a.RateBp != 1) || a.Amount.Raw < 0) throw new System.InvalidOperationException("Invalid governance appointment action");
                selected += a.RateBp;
            }
            if (selected != 1) throw new System.InvalidOperationException("Invalid governance appointment selection");
        }
    }
}
