using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Model;
using Carrier.Core.People;

namespace Carrier.Core.Governance
{
    /// <summary>候補 1 人の表示用の値（画面が Core の状態から読む）。能力は起案時に固定した人物（席の鍵と種）から決まる</summary>
    public struct ExternalHireCandidateView
    {
        public int PersonKey;
        public int DepartmentId;
        public bool Selected;
        /// <summary>推薦点 ×10（OfficerPromotion.Score10 と同じ式）</summary>
        public int Score10;
        /// <summary>着任後の審査の処理能力（点・課長 8k）</summary>
        public int CapacityAfter;
        /// <summary>部署横断の審査の消費の倍率（%）＝100−調整/2</summary>
        public int CrossReviewPercent;
        /// <summary>課長の給与（1 期）。採用費はこの 1 期分を一度、着任の次の期から毎期の固定費</summary>
        public Money SalaryPerQuarter;
    }

    /// <summary>
    /// 中途の課長採用の稟議（ringi-spec §12.1 外部管理職採用: 候補 3 人を期首固定・採用費は役職給与 1 期分・次期着任・再抽選不可）。
    /// 年度の初めの期（最初の年度＝慣らしの年を除く）に、人事総務部が、負荷の最も高い部署（同点は部署 Id 昇順）へ 1 件起案する。同時 1 件・その年度に 1 回だけ。
    /// 候補は市場の席（SeatTable の market-N）から年度 y の 3 席。y は FiscalPlan.PlanYearIndex（0 始まり・席は 10 年度分で、最初の年度は起案しないので 1〜9 年度）。乱数は使わず、人物は席の鍵と種だけで決まる（PeopleGen）。
    /// 束の形は <see cref="AppointBundle"/>（OrganizationTargetId＝候補の人物キー）。承認で実行した期の終わりに、選んだ人が課長（OfficerState）になる。
    /// 採用費は課長の給与 1 期分を一度（実行の期の PayOrganizationCost）、実行の次の期から毎期の課長の給与を固定費で払う（<see cref="Payroll"/>・R-041 と同じ形）。社長留保（役職者人事・§7.1）。
    /// 候補の値（配属先・推薦点）は起案の確定で表（GovernanceState.HireCandidates）に固定して保存する。
    /// </summary>
    public static class ExternalHire
    {
        private const int Player = 0;
        private static readonly HashSet<int> MarketKeys = BuildMarketKeys();

        private static HashSet<int> BuildMarketKeys()
        {
            var keys = new HashSet<int>();
            for (int k = 0; k < SeatTable.MarketCandidatesPerYear * SeatTable.MarketYears; k++) keys.Add(SeatTable.FirstMarketKey + k);
            return keys;
        }

        /// <summary>この期に起案するなら配属先の部署 Id、起案しないなら -1</summary>
        public static int DueDepartment(WorldState s)
        {
            GovernanceState g = s.Governance;
            FiscalPlanState f = s.FiscalPlan;
            if (!f.PlanInitialized || f.PlanQuarter != 0 || f.PlanYearIndex < 1) return -1;
            int year = f.PlanYearIndex;
            if (year >= SeatTable.MarketYears || g.HireCandidates.Exists(c => c.YearIndex == year)) return -1;
            foreach (ProposalState p in g.Proposals) if (p.Kind == ProposalKind.ExternalHire && p.Actions.Count > 0 && IsOpen(p.Status)) return -1;
            int best = -1, bestLoad = -1;
            foreach (DepartmentState d in g.Departments)
            {
                if (!HasSectionChiefs(d.Kind)) continue;
                int load = OrganizationStep.LoadPercent(s, d);
                if (load > bestLoad || (load == bestLoad && d.Id < best)) { best = d.Id; bestLoad = load; }
            }
            return best;
        }

        // 課長を置く 6 部署（営業・ネットワーク・顧客対応・人事総務・財務・経営企画法務）だけに配属する。営業企画部・秘書室は課長の居ない小さな部署（全社の 6%・1%）なので入れない（確認 20261125-45f93eca の 2 問目）
        private static bool HasSectionChiefs(DepartmentKind kind)
        {
            return kind == DepartmentKind.Sales || kind == DepartmentKind.Network || kind == DepartmentKind.CustomerCare
                || kind == DepartmentKind.HumanResources || kind == DepartmentKind.Finance || kind == DepartmentKind.StrategyLegal;
        }

        // 決裁・実行の途中の稟議（差し戻しは新しい版が引き継ぐ。却下・実行済み・差し戻し済みは閉じている。束が空の訂正稟議は採用の稟議として数えない）
        private static bool IsOpen(ProposalStatus status) => status != ProposalStatus.Executed && status != ProposalStatus.Rejected && status != ProposalStatus.Returned;

        /// <summary>起案する年度（FiscalPlan.PlanYearIndex・0 始まり。最初の年度は起案しないので market-1〜3 は使われない）</summary>
        public static int YearOf(WorldState s) => s.FiscalPlan.PlanYearIndex;

        /// <summary>候補を課長にしたときの役員の状態（Id は 0・配属先の部署は部署の種類で能力・専門性を作る）</summary>
        internal static OfficerState Make(WorldState s, int personKey, int departmentId)
        {
            int at = s.Governance.Departments.FindIndex(d => d.Id == departmentId);
            OfficerState o = PeopleGen.Officer(s.MasterSeed, personKey, s.Governance.Departments[at].Kind, OfficerRank.SectionChief, s.FoundedTick >= 0);   // 創業の会社は市場の席の経歴も 1年度入社の引き直し（GovernanceBootstrap と同じ）
            o.DepartmentId = departmentId;
            o.TenureQuarters = 0;
            o.Specialist = false;
            return o;
        }

        /// <summary>起案時の束（推薦点の高い順・先頭が選択中）。配属先の部署が無ければ空</summary>
        internal static List<ProposalAction> BuildActions(WorldState s, int departmentId)
        {
            var actions = new List<ProposalAction>();
            int year = YearOf(s);
            if (year < 0 || year >= SeatTable.MarketYears || !s.Governance.Departments.Exists(d => d.Id == departmentId)) return actions;
            var rows = new List<(int Key, int Slot, OfficerState Officer)>();
            for (int j = 0; j < SeatTable.MarketCandidatesPerYear; j++)
            {
                int key = SeatTable.MarketKeyOf(year, j);
                rows.Add((key, j, Make(s, key, departmentId)));
            }
            rows.Sort((a, b) => OfficerPromotion.Score10(a.Officer) != OfficerPromotion.Score10(b.Officer) ? OfficerPromotion.Score10(b.Officer).CompareTo(OfficerPromotion.Score10(a.Officer)) : a.Slot.CompareTo(b.Slot));
            foreach (var r in rows)
                actions.Add(AppointBundle.Row(actions.Count, departmentId, r.Key, OfficerPromotion.Score10(r.Officer), OfficerPromotion.PayPerQuarter(s, r.Officer), actions.Count == 0));
            return actions;
        }

        /// <summary>起案の確定（ProposalGenerator.Adopt）で、束の候補を表に固定する</summary>
        internal static void Record(GovernanceState g, ProposalState p)
        {
            foreach (ProposalAction a in p.Actions)
            {
                if (a.OrganizationEffect != OrganizationEffectKind.Appoint) continue;
                int index = a.OrganizationTargetId - SeatTable.FirstMarketKey;
                g.HireCandidates.RemoveAll(c => c.PersonKey == a.OrganizationTargetId);
                g.HireCandidates.Add(new ExternalHireCandidate
                {
                    PersonKey = a.OrganizationTargetId, YearIndex = index / SeatTable.MarketCandidatesPerYear, Slot = index % SeatTable.MarketCandidatesPerYear,
                    DepartmentId = a.Target0, Score10 = (int)a.Quantity,
                });
            }
            g.Normalize();
        }

        public static int SelectedPersonKey(ProposalState p) => AppointBundle.SelectedId(p);

        /// <summary>画面が候補を並べる元（束の行の順＝推薦の順）</summary>
        public static List<ExternalHireCandidateView> View(WorldState s, ProposalState p)
        {
            var list = new List<ExternalHireCandidateView>();
            foreach (ProposalAction a in p.Actions)
            {
                if (a.OrganizationEffect != OrganizationEffectKind.Appoint || !s.Governance.Departments.Exists(d => d.Id == a.Target0)) continue;
                OfficerState o = Make(s, a.OrganizationTargetId, a.Target0);
                list.Add(new ExternalHireCandidateView
                {
                    PersonKey = a.OrganizationTargetId, DepartmentId = a.Target0, Selected = a.RateBp == 1, Score10 = (int)a.Quantity,
                    CapacityAfter = OfficerPromotion.CurrentCapacity(o), CrossReviewPercent = 100 - o.Coordination / 2, SalaryPerQuarter = a.Amount,
                });
            }
            return list;
        }

        /// <summary>候補の中から選び直す（未決のあいだだけ・再抽選は無い）。見込みの費用も選んだ人の給与に合わせる</summary>
        public static bool Choose(GovernanceState g, int proposalId, int personKey) => AppointBundle.Choose(g, proposalId, ProposalKind.ExternalHire, personKey);

        /// <summary>実行の期に払う採用費（選んだ人の課長の給与 1 期分・一度）の命令。束に選択中の行が無ければ空</summary>
        internal static List<ICommand> FeeCommands(ProposalState p)
        {
            int i = AppointBundle.SelectedIndex(p);
            var list = new List<ICommand>();
            if (i >= 0 && p.Actions[i].Amount.Raw > 0) list.Add(new PayOrganizationCost(new EntityId(Player + 1), p.Actions[i].Amount));
            return list;
        }

        /// <summary>実行した期の終わりに、選んだ人を課長にする（役員 Id を採番し、人物キーと着任の期を表に残す）。次の期から審査の能力が増える</summary>
        public static void ApplyExecuted(WorldState s, ProposalState p)
        {
            GovernanceState g = s.Governance;
            int key = SelectedPersonKey(p);
            int at = g.HireCandidates.FindIndex(c => c.PersonKey == key);
            if (at < 0 || g.OfficerPeople.Exists(r => r.PersonKey == key) || !g.Departments.Exists(d => d.Id == g.HireCandidates[at].DepartmentId)) return;
            OfficerState o = Make(s, key, g.HireCandidates[at].DepartmentId);
            o.Id = g.NextOfficerId++;
            g.Officers.Add(o);
            g.OfficerPeople.Add(new OfficerPersonRecord { OfficerId = o.Id, PersonKey = key, ArrivalTick = s.Tick });
            g.Normalize();
        }

        /// <summary>実行済みの中途採用の課長の給与の合計（1 期）。実行の次の期から毎期の固定費に乗る</summary>
        public static long Payroll(GovernanceState g)
        {
            long sum = 0;
            foreach (ProposalState p in g.Proposals)
            {
                if (p.Kind != ProposalKind.ExternalHire || p.Status != ProposalStatus.Executed) continue;
                int i = AppointBundle.SelectedIndex(p);
                if (i >= 0) sum += p.Actions[i].Amount.Raw;
            }
            return sum;
        }

        /// <summary>束の形の検査。候補の Id は市場の席の人物キーの範囲（表は別の保存欄なので、読み込みの途中でも表に頼らない）</summary>
        internal static void Validate(ProposalState p)
        {
            if (p.Kind != ProposalKind.ExternalHire) return;
            AppointBundle.Validate(p, ProposalKind.ExternalHire, MarketKeys);
        }
    }
}
