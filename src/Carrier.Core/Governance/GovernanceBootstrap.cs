using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.People;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 新しいゲーム（EstablishedStart）に Ringi の役員・部署・規程を置く。部署 1..8 = DepartmentKind の順（人物設定の組織図 S19 の 8 部署）。
    /// 長は 役員 1..6（営業部だけ役員 8・営業企画部は役員 1・秘書室は役員 7）・役員 7 = 企画法務の執行役員（決裁段）・役員 9.. = 課長。
    /// 設計と数値の理由は docs/core/established-start.md「役員・部署の初期化」。
    /// </summary>
    public static class GovernanceBootstrap
    {
        public const int ExecutiveOfficerId = 7;
        // 部署の人数＝会社の従業員数 E（economy.md §4.6.1 LAB-0・LaborModel.ComputeEmployeesPlayer・加入者から決まる）× 部署の割合（‰）。
        // 割合は携帯事業者の機能別の人員構成（IIJ 有報の 技術67・営業20・管理12%・米 EEO-1 の無線通信の職種別）からの推定（scratch/dec097/coreall/org-share-research.md 第 3 部）。並びは DepartmentKind の順（営業・ネットワーク・顧客対応・人事総務・財務・経営企画法務・営業企画・秘書室）
        private static readonly int[] SharePermille = { 150, 400, 250, 60, 30, 40, 60, 10 };
        // 起案の目安額の配分（ringi-spec §2.2）。市場・料金の稟議は営業企画部が起案するので営業の分は営業企画部へ。営業部と秘書室は起案しない
        private static readonly int[] AllocationPct = { 0, 30, 15, 10, 15, 5, 25, 0 };
        public const int DepartmentCount = 8;
        // 営業部の長（宮本・執行役員・席の表の executive-sales）。役員 1 は営業企画部の長（高瀬）
        public const int SalesDirectorOfficerId = 8;
        private const int SalesDirectorSeatKey = 171;
        // 部署に属する課長の席（SeatTable の課長で所属のある 7 席）。役員 Id は SalesDirectorOfficerId + 1 からこの順
        // 末尾の manabe は主任専門員（席の表の Staff・Specialist）。課長と同じ起案者の候補で、審査・専決の枠は持たない（R-041）
        private static readonly string[] SectionChiefSeats = { "mori", "aoki", "sato", "ishii", "endo", "onishi", "yuzuki", "manabe" };
        public static int OfficerCount => SalesDirectorOfficerId + SectionChiefSeats.Length;

        /// <summary>主任専門員（専決・審査の枠を持たない専門職・昇進で部長になるまで）か</summary>
        public static bool IsSpecialist(OfficerState o) => o.Specialist;

        /// <summary>課長の役員 Id → 席の鍵（画面が人の名前と絵を引く）。課長でなければ null。</summary>
        public static string SectionChiefSeatOf(int officerId)
        {
            int i = officerId - SalesDirectorOfficerId - 1;
            return i >= 0 && i < SectionChiefSeats.Length ? SectionChiefSeats[i] : null;
        }
        /// <summary>役員 Id → 人物キー（席の表の personKey）。役員席 1〜7・営業部の長・初期の課長は席から、中途採用の課長は表（OfficerPeople）から。人が結ばれていなければ -1</summary>
        public static int PersonKeyOfOfficer(GovernanceState g, int officerId)
        {
            int at = g.OfficerPeople.FindIndex(x => x.OfficerId == officerId);
            if (at >= 0) return g.OfficerPeople[at].PersonKey;
            if (officerId >= 1 && officerId <= SeatTable.OfficerSeatCount) return officerId;
            if (officerId == SalesDirectorOfficerId) return SalesDirectorSeatKey;
            string seat = SectionChiefSeatOf(officerId);
            return seat == null ? -1 : SeatTable.PersonKeyOf(seat);
        }

        /// <summary>課長の役員 Id → 席の鍵（中途採用の課長は表から "market-N"）。画面が人の名前と絵を引く。課長でなければ null</summary>
        public static string SectionChiefSeatOf(GovernanceState g, int officerId)
        {
            int at = g.OfficerPeople.FindIndex(x => x.OfficerId == officerId);
            return at >= 0 ? SeatTable.Of(g.OfficerPeople[at].PersonKey).Key : SectionChiefSeatOf(officerId);
        }
        private const int InitialMorale = 60;
        // 創業から 6 年の会社（established-start.md）。研修は 8 割済み・職場は少し古い（声の閾値 40 の下から始める）
        private const int InitialTrainingCoverage = 80;
        private const int InitialWorkplaceAging = 20;
        // 部署の定員（会社の従業員数 E × 割合）。期ごとに E が加入者で変わるので、そのときの世界から読む（OrganizationStep の負荷と人手不足の元）
        // E は人件費（網と加入者で決まる）から出すので、網を持つ前の創業の会社では 0 になり、部署が 1 人ずつで稟議を 1 件も起案できなかった（20261208-0bdcbdf0）。
        // 全国の免許を持つ会社の本社の組織は網の大きさに比例して縮まないので、創業から始めた対局（FoundedTick ≥ 0）だけ、定員を数える E に下限を置く（IPO 直前の始まりは E が 2,000 を割る放置の遊びでも前のまま）。新規参入の楽天モバイルの社員は約 2,200 人（Revelio Labs）〜4,830 人（2023 年・Wikipedia）
        public const long MinOrganizationEmployees = 2_000;
        public static int TargetHeadcount(WorldState s, DepartmentKind kind) => (int)GovernanceMath.Max(1L, (s.FoundedTick >= 0 ? GovernanceMath.Max(MinOrganizationEmployees, LaborModel.ComputeEmployeesPlayer(s)) : LaborModel.ComputeEmployeesPlayer(s)) * SharePermille[(int)kind] / 1000);
        // 起案の目安額 = CapexCap × 配分 × 倍率（%）。狙いは標準の額が CapexCap の 10〜35% だが、実測で届いたのは型 3 だけ（core-proposal-generator.md の測定表）。
        public const int GuideScalePct = 300;

        public static void Apply(WorldState s, long masterSeed)
        {
            var g = new GovernanceState { RuleVersion = 1, GeneratedThroughTick = new TickIndex(-1) };
            bool founding = s.FoundedTick >= 0;   // 創業の会社の人は全員 1年度入社（在任 0 期・PeopleGen.Person の founding）
            int salesPlanning = (int)DepartmentKind.SalesPlanning + 1;
            for (int i = 1; i <= DepartmentCount; i++)
            {
                var kind = (DepartmentKind)(i - 1);
                // 長: 営業部＝役員 8（宮本）・営業企画部＝役員 1（高瀬）・秘書室＝役員 7・ほかは同じ番号の役員
                int leader = kind == DepartmentKind.Sales ? SalesDirectorOfficerId : kind == DepartmentKind.SalesPlanning ? 1 : kind == DepartmentKind.Secretariat ? ExecutiveOfficerId : i;
                g.Departments.Add(new DepartmentState
                {
                    Id = i, Kind = kind, RegionId = -1, LeaderOfficerId = leader,
                    EmployeeCount = TargetHeadcount(s, kind), Morale = InitialMorale, LastCauseAverage = -1,
                    TrainingCoverage = InitialTrainingCoverage, WorkplaceAging = InitialWorkplaceAging,
                });
                if (i > 6) continue;
                OfficerState o = PeopleGen.Officer(masterSeed, i, kind, OfficerRank.Director, founding);
                o.Id = i; o.DepartmentId = i == 1 ? salesPlanning : i;
                g.Officers.Add(o);
            }
            OfficerState exec = PeopleGen.Officer(masterSeed, ExecutiveOfficerId, DepartmentKind.StrategyLegal, OfficerRank.ExecutiveOfficer, founding);
            exec.Id = ExecutiveOfficerId; exec.DepartmentId = 6;
            g.Officers.Add(exec);
            OfficerState salesDirector = PeopleGen.Officer(masterSeed, SalesDirectorSeatKey, DepartmentKind.Sales, OfficerRank.Director, founding);
            salesDirector.Id = SalesDirectorOfficerId; salesDirector.DepartmentId = 1; salesDirector.Rank = OfficerRank.Director;
            g.Officers.Add(salesDirector);
            // 課長（人物設定の組織図 S19・SeatTable の課長の席）。役員 9 から席の表の順。課長は起案者の候補になる（ringi-spec §2.2 の 3）。審査・決裁は部長以上（権限表の規則の段）なので経路は変わらない
            int nextOfficer = SalesDirectorOfficerId + 1;
            for (int i = 0; i < SectionChiefSeats.Length; i++)
            {
                Seat seat = SeatTable.Of(SeatTable.PersonKeyOf(SectionChiefSeats[i]));
                DepartmentKind home = seat.Home.Value;
                OfficerState chief = PeopleGen.Officer(masterSeed, seat.PersonKey, home, OfficerRank.SectionChief, founding);
                chief.Id = nextOfficer++; chief.DepartmentId = (int)home + 1; chief.Rank = OfficerRank.SectionChief; chief.Specialist = seat.Post == OrgPost.Staff;
                g.Officers.Add(chief);
            }
            EnsureAuthorityRules(g);
            g.NextDepartmentId = DepartmentCount + 1; g.NextOfficerId = nextOfficer;
            ProposalDelegation.Initialize(g); g.NextProposalId = 1; g.NextProposalSeriesId = 1;
            s.Governance = g;
            s.GovernanceMode = GovernanceMode.Ringi;
            RefreshBudgetGuides(s);
            CustomerSignalAdapter.Refresh(s);
            g.Normalize();
        }

        /// <summary>型ごとの初期規程の行を、まだ無い型にだけ足す（新規は全型・旧版のセーブは後から増えた型の分・Id は最大の次から）</summary>
        public static void EnsureAuthorityRules(GovernanceState g)
        {
            int ruleId = 1;
            foreach (AuthorityRule r in g.AuthorityRules) if (r.Id >= ruleId) ruleId = r.Id + 1;
            foreach (ProposalKind kind in System.Enum.GetValues(typeof(ProposalKind)))
                if (!g.AuthorityRules.Exists(r => r.Kind == kind))
                    g.AuthorityRules.Add(new AuthorityRule { Id = ruleId++, Kind = kind, Rank = OfficerRank.ExecutiveOfficer, Jurisdiction = DepartmentKind.StrategyLegal, RequiredConsultationMask = InitialConsultationMask(kind), EffectiveFrom = new TickIndex(0) });
        }

        // 初期規程の必須合議（ringi-spec §3: 自部署以外の影響先すべて。価格・広告＝営業、設備＝技術、社員・給与＝人事、支出・金融＝財務、法定手続き＝法務）。
        // 種類ごとの操作（core-proposal-generator.md の束）から引き、起案する部署（市場＝営業企画・設備＝ネットワーク・解約抑止＝顧客対応・資金＝財務・人事＝人事総務）を除く
        private static int InitialConsultationMask(ProposalKind kind)
        {
            int sales = 1 << (int)DepartmentKind.Sales, network = 1 << (int)DepartmentKind.Network, finance = 1 << (int)DepartmentKind.Finance, legal = 1 << (int)DepartmentKind.StrategyLegal;
            switch (kind)
            {
                case ProposalKind.CoreRegionAcquisition: case ProposalKind.ValueUpgrade: return sales | network | finance; // 価格・設備・広告
                case ProposalKind.LowPriceService: case ProposalKind.CompetitorCounter: case ProposalKind.ChurnPrevention: case ProposalKind.PriceRevision: case ProposalKind.CostReview: case ProposalKind.AdIncrease: return sales | finance; // 価格・広告
                case ProposalKind.CongestionRelief: case ProposalKind.OutOfCoverageExpansion: return sales | finance; // 設備（自部署）・広告
                case ProposalKind.CapitalRaise: case ProposalKind.CapitalIncrease: case ProposalKind.ShareholderReturn: return legal; // 上場・増資・配当は法定手続き（会社法 461 条・資金は自部署）
                case ProposalKind.LiquidityDefense: case ProposalKind.LoanRepayment: return 0; // 借入・返済・国債は財務の自部署
                case ProposalKind.RegulatoryCompliance: case ProposalKind.SpectrumAcquisition: return legal | finance; // 法定の手続き・義務と支出（設備は自部署）
                default: return finance; // 人事の稟議の費用（社員・給与は自部署）
            }
        }

        // CapexCap は営業 CF が出始める 1 期目で 741e9 → 6e9 に落ちる（実測）ので、起案のたびに現在の CapexCap から取り直す。
        public static void RefreshBudgetGuides(WorldState s)
        {
            Money pool = Tick.CapexCap(s, new EntityId(1));
            if (pool.Raw < 0) pool = Money.Zero;
            // 創業から始めた会社の立ち上げ期は CS-1（現金＋借入枠）が上限で、目安はその GuideScalePct 倍まで膨らむ。1 件の案が 1 期に使う額を CS-1 の 1/4 に収めるよう、
            // 1 年（4 期）×倍率で割る。4 で割るだけでは網の案が 15 億ドル（現金の 8 割）になり、全部承認で期 5 に現金切れの解職が出た（20261208-0bdcbdf0）
            if (Economy.FoundingStart.InLaunchGrace(s)) pool = new Money(pool.Raw / Economy.EconParams.TicksPerYear * 100 / GuideScalePct);
            GovernanceState g = s.Governance;
            for (int i = 0; i < g.Departments.Count; i++)
            {
                DepartmentState d = g.Departments[i];
                d.BudgetGuide = new Money(pool.Raw / 100 * AllocationPct[(int)d.Kind] / 100 * GuideScalePct);
                g.Departments[i] = d;
            }
        }
    }
}
