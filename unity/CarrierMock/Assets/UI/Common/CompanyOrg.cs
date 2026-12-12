using System.Linq;
using Carrier.Core.Economy;
using Carrier.Core.Model;

// 社内（OfficeView）と人事情報（HrInfoView）の人数の出どころ。Core の部署の人数（GovernanceState.Departments の EmployeeCount
// ＝会社の従業員数 × 部署の割合・GovernanceBootstrap）。遊んでいる間は GameRun の世界、始まる前は同じ種の始まりの世界から読む
public static class CompanyOrg
{
    // 並びは人事情報の組織図（docs/ui/screens/S19-hr-info.md）の並び
    public static readonly DepartmentKind[] Departments =
    {
        DepartmentKind.SalesPlanning, DepartmentKind.Sales, DepartmentKind.Network, DepartmentKind.CustomerCare,
        DepartmentKind.Finance, DepartmentKind.HumanResources, DepartmentKind.StrategyLegal, DepartmentKind.Secretariat,
    };

    // 本社の階 → 表示名と部署（部署を階にまたがらせない）。階への割り方は根拠なし（案）
    public static readonly (int Floor, string Label, DepartmentKind[] Parts)[] HqFloors =
    {
        (6, L.T("経営企画法務室・秘書室"), new[] { DepartmentKind.StrategyLegal, DepartmentKind.Secretariat }),
        (5, L.T("営業企画部"), new[] { DepartmentKind.SalesPlanning }),
        (4, L.T("人事総務部・財務部"), new[] { DepartmentKind.HumanResources, DepartmentKind.Finance }),
        (3, L.T("ネットワーク部"), new[] { DepartmentKind.Network }),
        (2, L.T("営業部"), new[] { DepartmentKind.Sales }),
        (1, L.T("顧客対応部"), new[] { DepartmentKind.CustomerCare }),
    };

    private static long _startSeed;
    private static bool _startFounding;
    private static WorldState _start;

    public static GovernanceState Current => World.Governance;

    public static string Name(DepartmentKind kind) => ProposalBridge.DepartmentKindName(kind);

    public static int Headcount(DepartmentKind kind)
    {
        foreach (var department in Current.Departments)
            if (department.Kind == kind) return department.EmployeeCount;
        return 0;
    }

    public static int FloorStaff(int floor) => HqFloors.First(f => f.Floor == floor).Parts.Sum(Headcount);

    public static int Total => Departments.Sum(Headcount);

    // 遊んでいる間は GameRun の世界（閉じた期は次の期の世界）、始まる前は同じ種・同じ始め方の始まりの世界（創業なら創業の世界の人数・k79）
    public static WorldState World
    {
        get
        {
            var world = GameRun.ReadWorld;
            if (world?.Governance != null) return world;
            var seed = GameRun.MasterSeed != 0 ? GameRun.MasterSeed : GameRun.PlannedSeed;
            bool founding = GameRun.StartingFounding;
            if (_start == null || _startSeed != seed || _startFounding != founding)
            {
                _start = founding ? FoundingStart.Create(seed) : EstablishedStart.CreateFromSeed(seed);
                _startSeed = seed;
                _startFounding = founding;
            }
            return _start;
        }
    }
}
