using System;
using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

public sealed class OfficeView
{
    private const int SelectionMilliseconds = 200;
    private const int LocationTurnMilliseconds = 200;
    private const int DetailMilliseconds = 200;
    private const int ZoomMilliseconds = 350;
    private const int ZoomFadeDelayMilliseconds = 360;
    private const int ZoomFadeMilliseconds = 150;
    private const int BobPeriodMilliseconds = 1600;
    private const int BobIntervalMilliseconds = 33;
    private const int BobHeight = 4;
    private const int NoticeMilliseconds = 2000;
    private const int MoraleMaximum = 100;
    private const float DepartmentRowHeight = 36f;
    private const int CrisisMoraleThreshold = 40;
    private const int TopFloor = 6;
    private const int TabDepartments = 0;
    private const int TabVoices = 1;
    private const float ZoomTop = 154f;
    private const float FloorHeight = 412f;
    private const float SpeechGap = 14f;
    private const float MoraleBarWidth = 150f;
    private const string BuildingLine = "部屋を押すと、その部署の様子を見に行けます。";
    private const string AskLine = "吹き出しの出ている人を押すと、話を聞けます。";
    // 部署の板の稟議の札から本社の稟議を番号で開く入口が無いので、開けるとは言わず、聞いた後にできること（会議に上げる）を示す
    private const string DoneLine = "気になる声は「議題に加える」で会議に出せます。";
    private const string AddedNotice = "議題に加えました。会議で話し合います。";
    private const string AgendaLine = "声を議題に加えました。会議は本社の稟議の画面から開けます。";
    private const string AddedLabel = "次の経営会議で\n話し合う";
    private const string AddToMeetingLabel = "議題に加える";
    private const string RemoveFromMeetingLabel = "議題から外す";
    // 声が稟議に結ばれた（Core の EmployeeVoice.RelatedProposalId）。人事総務部が拾って採用・研修・職場の更新の稟議にした
    private const string DraftedText = "人事総務部が稟議にした\n（本社の稟議の画面で開けます）";
    private const string ProposalHint = "本社の稟議の画面で開けます";
    private const string NoProposalText = "この部署から来ている稟議はありません";
    private readonly VisualElement _root;
    // 声は Core の社員の声（GovernanceState.Voices・ringi-spec §11.1）。階の吹き出しの席（Seats の 01〜07）に、その階の部署の声を強い順に当てる
    private readonly Voice[] _voices = BuildVoices();

    // 階 → 吹き出しの席（床の絵の人の位置）
    private static readonly (int Floor, string[] Slots)[] FloorSlots =
    {
        (6, new[] { "01" }), (5, new[] { "02" }), (4, new[] { "03" }), (3, new[] { "04", "05" }), (2, new[] { "06" }), (1, new[] { "07" }),
    };

    // 話し手は声の部署の課員の席（SeatTable の m- の席・部署ごとの頭と人数）
    private static readonly Dictionary<DepartmentKind, (string Prefix, int Count)> SpeakerSeats = new()
    {
        { DepartmentKind.SalesPlanning, ("m-planning-staff-", 5) },
        { DepartmentKind.Sales, ("m-sales-promo-", 5) },
        { DepartmentKind.Network, ("m-network-plant-", 5) },
        { DepartmentKind.CustomerCare, ("m-support-area-", 5) },
        { DepartmentKind.Finance, ("m-finance-staff-", 5) },
        { DepartmentKind.HumanResources, ("m-general-staff-", 5) },
        { DepartmentKind.StrategyLegal, ("m-legal-staff-", 5) },
        { DepartmentKind.Secretariat, ("m-secretary-staff-", 1) },
    };

    private static Voice[] BuildVoices()
    {
        var g = CompanyOrg.Current;
        var result = new List<Voice>();
        foreach (var (floor, slots) in FloorSlots)
        {
            var kinds = CompanyOrg.HqFloors.First(f => f.Floor == floor).Parts;
            var voices = g.Voices
                .Where(v => g.Departments.Exists(d => d.Id == v.DepartmentId && kinds.Contains(d.Kind)))
                .OrderByDescending(v => v.Strength).ThenBy(v => v.Id).Take(slots.Length).ToList();
            for (var i = 0; i < voices.Count; i++)
            {
                var v = voices[i];
                var kind = g.Departments.Find(d => d.Id == v.DepartmentId).Kind;
                var seat = SpeakerSeats[kind];
                var speaker = seat.Prefix + (1 + v.Id % seat.Count);
                result.Add(new Voice(slots[i], v, floor, CompanyOrg.Name(kind), speaker, ProposalGenerator.PickChance(g, v, false), OrganizationStep.ReplyOf(g, v.Id)));
            }
        }
        return result.ToArray();
    }

    // 見本の hx（床の 1 倍の座標・床の帯は 1080 幅）と top（頭のてっぺん）
    private static readonly Dictionary<string, (int X, int Top)> Seats = new()
    {
        { "01", (364, 49) },
        { "02", (366, 49) },
        { "03", (466, 49) },
        { "04", (156, 59) },
        { "05", (366, 49) },
        { "06", (326, 49) },
        { "07", (457, 51) }
    };

    // 部屋の札の左端（断面の画素・office__room の left）・断面の 1 行目の上端（屋上の帯の下）・行の間隔
    private const float RoomLeft = 72f;
    private const float FirstRowTop = 24f;
    private const float RowPitch = 52f;
    // 広げた階の帯は断面の 2 倍（部屋 540×52 → 帯 1080×104・ApplyZoom）
    private const float ZoomScale = 2f;
    // 3D の建物に座らせる人: 1 枚が課員何人ぶんか・部署ごとの上限・全階の上限。上限は人の板の画素の置き場（FaceArt.LruPlates）に収める
    // （1 人の合成はエディタで約 0.8 秒。置き場からあふれると描き直しのたびに組み直しになる）
    private const int StaffPerPerson = 8;
    private const int PeoplePerDepartment = 2;
    private const int PeopleInBuilding = FaceArt.LruPlates;
    // 人の板を組む見張りの間隔（FaceArt.WarmUse と同じ）
    private const int PlateWarmMilliseconds = 300;
    // 話し手でない人の席の x（断面の画素・机の列の中）。左から順でなく散らした順で埋める
    private static readonly float[] ExtraSeatXs = { 110f, 350f, 190f, 280f, 140f, 380f, 220f, 320f, 165f, 250f };

    // 部長の欄（見本の FLOORS の boss と同じ）。部長のいない階は入れない
    private static readonly Dictionary<int, Boss> Bosses = new()
    {
        { 5, new Boss("takase", "営業企画部長", "office__boss-face--takase") },
        { 4, new Boss("kobayashi", "財務部長", "office__boss-face--kobayashi") },
        { 3, new Boss("nishimura", "ネットワーク部長", "office__boss-face--nishimura") }
    };

    // 未決の稟議（今期の決裁待ちの稟議・ProposalBridge.Build）。部署の階（DepartmentFloors）に載せる
    private static (string No, int Floor, string Title)[] RingiOfPeriod()
    {
        var result = new List<(string No, int Floor, string Title)>();
        foreach (var proposal in ProposalBridge.Build())
        {
            var floor = FloorOfDepartment(proposal.Department);
            if (floor > 0) result.Add((proposal.Number, floor, HqProposalView.TrayShortName(proposal.Number)));
        }

        return result.ToArray();
    }

    // 根拠: 暫定・社内の階の配置は部署と世界の名前をシードで作る発注で決め直す（20261104-cdca9d84）。
    // 階は CompanyOrg.HqFloors と同じ（顧客対応部は 1 階・経営企画法務室と秘書室は 6 階）
    private static readonly (string Department, int Floor)[] DepartmentFloors =
    {
        (L.T("営業部"), 2), (L.T("顧客対応部"), 1), (L.T("ネットワーク部"), 3), (L.T("財務部"), 4), (L.T("人事総務部"), 4), (L.T("営業企画部"), 5), (L.T("経営企画法務室"), 6), (L.T("秘書室"), 6)
    };

    private static int FloorOfDepartment(string department)
    {
        foreach (var entry in DepartmentFloors)
            if (entry.Department == department) return entry.Floor;
        return 0;
    }

    private VisualElement _section;
    private VisualElement _main;
    private VisualElement _floor;
    private VisualElement _zoom;
    private VisualElement _lay;
    private VisualElement _glow;
    private VisualElement _bandAbove;
    private VisualElement _bandBelow;
    private VisualElement _board;
    private VisualElement _speech;
    private Label _floorTag;
    private VisualElement _detail;
    private Label _locationLabel;
    private Button _previousLocation;
    private VisualElement _allFloorsHost;
    private Label _countLabel;
    private VisualElement _president;
    private VisualElement _popover;
    private Voice _selectedVoice;
    private Voice _speaking;
    private int _locationIndex;
    private int _floorFilter;
    private int _openFloor;
    private Vector2 _deptScroll;
    private ScrollView _deptScrollView;
    private int _voiceStart;
    private int _tab;
    private int _floorNumber;
    private int _noticeSerial;
    private bool _noticeShowing;
    private bool _detailOpen;
    private MotionFlag _sceneTransition;
    private MotionFlag _closing;
    private readonly HashSet<string> _heard = new();
    private readonly List<VisualElement> _roomBobbers = new();
    private readonly List<VisualElement> _layBobbers = new();
    // 3D の建物（拠点ごと。組めたら PNG の絵に代えて断面と床の帯に敷く・裁定 20261203-b66d55ac）。組めないときは PNG のまま
    private readonly Dictionary<int, OfficeBuildingView> _buildings = new();
    private readonly HashSet<int> _buildingFailed = new();
    private readonly HashSet<int> _buildingComplete = new();
    private IVisualElementScheduledItem _plateWarm;

    private sealed class Floor
    {
        public readonly int Number;
        public readonly string Department;
        public readonly int Staff;
        public readonly int Morale;
        public readonly string Overtime;
        public readonly string Pickup;
        public readonly string ArtClass;
        // 支社の階は Core に拠点ごとの人数・士気が無いので数を持たない（「拠点別未集計」と出す・PL 裁定 54 点の 213）
        public readonly bool Counted;

        public Floor(int number, string department, int staff, int morale, string overtime, string pickup, string artClass, bool counted = true)
        {
            Counted = counted;
            Number = number;
            Department = department;
            Staff = staff;
            Morale = morale;
            Overtime = overtime;
            Pickup = pickup;
            ArtClass = artClass;
        }

        public int OvertimeSegments => Overtime == L.T("多") ? 3 : Overtime == L.T("中") ? 2 : 1;
        public bool Crisis => Counted && Morale < CrisisMoraleThreshold;
        public string StaffText => Counted ? L.F("{0}人", Staff) : CellUncounted;
        public string OvertimeText => Counted ? Overtime : CellUncounted;
        public string MoraleText => Counted ? Morale.ToString() : CellUncounted;
    }

    private sealed class Location
    {
        public readonly string Name;
        public readonly int Staff;
        public readonly string Mood;
        public readonly Floor[] Floors;
        public readonly bool Counted;

        public Location(string name, int staff, string mood, Floor[] floors, bool counted = true)
        {
            Counted = counted;
            Name = name;
            Staff = staff;
            Mood = mood;
            Floors = floors;
        }

    }

    private sealed class Boss
    {
        private readonly string _key;
        public string Name => PersonRoster.NameOf(_key);
        public string Key => _key;
        public readonly string Role;
        public readonly string FaceClass;

        public Boss(string key, string role, string faceClass)
        {
            _key = key;
            Role = role;
            FaceClass = faceClass;
        }
    }

    private sealed class Voice
    {
        public readonly string Id;
        public readonly int CoreId;
        public readonly int Floor;
        public readonly string Department;
        public readonly string SpeakerKey;
        public string Name => PersonRoster.NameOf(SpeakerKey);
        public string Role => PersonRoster.Find(SpeakerKey).Role;
        public readonly string Quote;
        public readonly string Kind;
        public readonly string Strength;
        public readonly int Neglect;
        public readonly bool Drafting;
        public readonly int PickChance;
        private readonly long _raisedTick;

        public readonly string Reply;

        public Voice(string id, EmployeeVoice v, int floor, string department, string speakerKey, int pickChance, VoiceReplyRecord reply)
        {
            Reply = ReplyText(reply);
            Id = id;
            CoreId = v.Id;
            Floor = floor;
            Department = department;
            SpeakerKey = speakerKey;
            Quote = EmployeeVoiceText.Quote(v);
            Kind = EmployeeVoiceText.Kind(v);
            Strength = EmployeeVoiceText.Strength(v);
            Neglect = v.UnaddressedQuarters;
            Drafting = v.RelatedProposalId != 0;
            PickChance = pickChance;
            _raisedTick = v.RaisedTick.Value;
        }

        public string AttributePeriod => Id + "　" + GameRun.LabelOf(Math.Max(1, GameRun.PeriodOfTick(_raisedTick))) + (Reply.Length == 0 ? string.Empty : "　" + Reply);

        // 会議に載せた声への人事総務部長の返事（Core の VoiceReplyRecord・97-ringi-design 309 行「起案／調査中／見送り理由」・ringi-spec 725 行）。載せていない声は空
        private static string ReplyText(VoiceReplyRecord r) => r.Reply switch
        {
            VoiceReplyKind.Drafted => L.T("人事総務部長の返事 起案する"),
            VoiceReplyKind.Investigating => L.T("人事総務部長の返事 調査中"),
            VoiceReplyKind.Declined => L.F("人事総務部長の返事 見送り{0}", (r.DeclineReason == VoiceDeclineReason.TooWeak ? L.T("（声がまだ弱い）") : L.T("（今期は他を優先）"))),
            _ => string.Empty,
        };
        public string AttributeSeverity => L.F("{0}・{1}　放置{2}四半期", Kind, Strength, Neglect);
        // 起案の状況は Core の値（稟議に結ばれたか・人事総務部が拾う見込み・ringi-spec §11.1）
        public string AttributePickup => Drafting ? L.T("人事総務部が起案") : PickChance > 0 ? L.F("人事総務部が拾う見込み {0}%", PickChance) : L.T("まだ稟議にするほど強くない");
    }

    // 階の値は Core の部署から: 士気は人数で重みを付けた平均、残業は負荷（OrganizationStep.LoadPercent）が 100% 未満は少・声の閾値（原因値 40＝負荷 140%）未満は中・それ以上は多（ringi-spec §11.1）、
    // 拾った状況は階の声が稟議に結ばれているか
    private static Floor HqFloor(int number, string artClass)
    {
        var world = CompanyOrg.World;
        var g = world.Governance;
        var parts = CompanyOrg.HqFloors.First(f => f.Floor == number).Parts;
        var departments = g.Departments.Where(d => parts.Contains(d.Kind)).ToList();
        var staff = departments.Sum(d => d.EmployeeCount);
        var morale = staff == 0 ? 0 : (int)(departments.Sum(d => (long)d.Morale * d.EmployeeCount) / staff);
        var load = departments.Count == 0 ? 0 : departments.Max(d => OrganizationStep.LoadPercent(world, d));
        var overtime = load < 100 ? L.T("少") : load < 100 + OrganizationStep.VoiceCauseThreshold ? L.T("中") : L.T("多");
        var voices = g.Voices.Where(v => departments.Exists(d => d.Id == v.DepartmentId)).ToList();
        var pickup = voices.Count == 0 ? L.T("声なし") : voices.Exists(v => v.RelatedProposalId != 0) ? L.T("人事総務部が起案中") : L.T("声を拾っていない");
        return new Floor(number, CompanyOrg.HqFloors.First(f => f.Floor == number).Label, staff, morale, overtime, pickup, artClass);
    }

    // 気分は全社の士気（人数で重みを付けた平均）から。S04 の 3 つの言い方（活気・平穏・疲弊）の境は士気の危機の線（CrisisMoraleThreshold 40）と初めの士気 60
    private static string MoodOf(Floor[] floors)
    {
        var staff = floors.Sum(f => f.Staff);
        var morale = staff == 0 ? 0 : floors.Sum(f => (long)f.Morale * f.Staff) / staff;
        return morale < CrisisMoraleThreshold ? L.T("疲弊") : morale >= 60 ? L.T("活気") : L.T("平穏");
    }

    // 拠点は本社と、序章で選んだサービス開始の都市の支社 1 つ（PL 裁定 54 点の 213）。支社は階の名前だけの表示で、Core に拠点ごとの人数・士気・声が無いので数は「拠点別未集計」
    private static string Uncounted => L.T("拠点別未集計");
    // 表の欄・帯の人数の欄は狭い（76〜84px）ので短く言う
    private static string CellUncounted => L.T("未集計");
    // 社員の声と聞き取りは部署に付き、拠点ごとには分けていない（声は全社・部署共通で、本社の階で読む）
    private static string BranchPickup => L.T("本社の階で読めます");
    private static string BranchVoiceNote => L.T("本社の階で読めます");
    // Locations は GameRunCheck.Inside.cs が反射で読むので、名前と型を保つ
    private static Location[] Locations = LocationsFor(GameRun.DefaultHqCity, GameRun.DefaultBranchCity);

    private static Location[] LocationsFor(string hq, string branch)
    {
        var floors = new[]
        {
            HqFloor(6, "office__floor-art--six"),
            HqFloor(5, "office__floor-art--five"),
            HqFloor(4, "office__floor-art--four"),
            HqFloor(3, "office__floor-art--three"),
            HqFloor(2, "office__floor-art--two"),
            HqFloor(1, "office__floor-art--one")
        };
        var result = new List<Location> { new(L.F("本社ビル・{0}市", L.T(hq)), floors.Sum(f => f.Staff), MoodOf(floors), floors) };
        if (!string.IsNullOrEmpty(branch) && branch != hq)
        {
            // 支社の階: 1 階 営業部・2 階 顧客対応部・3 階 ネットワーク部。部屋の絵は本社で同じ部署が使う階の絵
            var branchFloors = new[]
            {
                new Floor(3, L.T("ネットワーク部"), 0, 0, string.Empty, BranchPickup, "office__floor-art--three", false),
                new Floor(2, L.T("顧客対応部"), 0, 0, string.Empty, BranchPickup, "office__floor-art--one", false),
                new Floor(1, L.T("営業部"), 0, 0, string.Empty, BranchPickup, "office__floor-art--two", false)
            };
            result.Add(new Location(L.F("支社・{0}市", L.T(branch)), 0, Uncounted, branchFloors, false));
        }
        return result.ToArray();
    }

    public VisualElement Root => _root;

    public OfficeView(Action returnToMeeting)
    {
        Locations = LocationsFor(GameRun.PrologueHqCity, GameRun.PrologueBranchCity);
        _root = Box("office");
        WoodGrain.Apply(_root);
        ScreenTag.Mark(_root, 9, "社内風景");
        _root.name = "officeView";
        var stylesheet = Resources.Load<StyleSheet>("Office/Office");
        if (stylesheet == null)
            Debug.LogWarning("OfficeView: Office.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);
        // 詳細の紙の縁・角丸は共通部品（Parts.uss の .parts-window-frame・8433855e A-05）。Office.uss の後に足す
        Parts.AttachTokens(_root);
        PersonSheet.AttachStyle(_root);
        // 帯のタブ・期の替わりは BeginClose を通さず画面を外すので、外れたら物音を止める（Show で戻る）
        _root.RegisterCallback<DetachFromPanelEvent>(_ => Sfx.SetAmbient(Sfx.Ambient.Office, false));
        Build();
    }

    public void Show()
    {
        // GPU の文脈が失われて建物の絵が消えていたら、組み直す（レビュー 4d29888e の 4）
        var lost = Building3D;
        if (lost != null && !lost.Target.IsCreated())
        {
            _buildings.Remove(_locationIndex);
            _buildingComplete.Remove(_locationIndex);
            lost.Dispose();
        }
        _closing = false;
        _root.style.opacity = StyleKeyword.Null;
        _root.style.translate = StyleKeyword.Null;
        // 帯の金の札は組んだ時点の値で固まる。事務室は MeetingController が使い回すので開くたびに入れ直す（rv-map-info 1 の続き）
        AppHeader.SetCash(_root, AppHeader.CashText());
        RefreshAll();
    }

    // 組んだ 3D の建物（RenderTexture・材質・メッシュ）を解放する。MeetingController が画面を捨てる前に呼ぶ（閉じるだけのときは呼ばない）
    public void Dispose()
    {
        _plateWarm?.Pause();
        _plateWarm = null;
        // 解放した絵を UI が描かないよう、先に外す
        _root.RemoveFromHierarchy();
        foreach (var building in _buildings.Values) building.Dispose();
        _buildings.Clear();
        _buildingComplete.Clear();
    }

    public void BeginClose(Action completed)
    {
        if (_closing) return;
        _closing = true;
        Sfx.SetAmbient(Sfx.Ambient.Office, false);
        _root.experimental.animation.Start(1f, 0f, SelectionMilliseconds, (element, t) =>
        {
            element.style.opacity = t;
            element.style.translate = new Translate(0f, 8f * (1f - t));
        }).OnCompleted(() =>
        {
            _root.style.opacity = StyleKeyword.Null;
            _root.style.translate = StyleKeyword.Null;
            completed?.Invoke();
        });
    }

    private Location ActiveLocation => Locations[_locationIndex];
    private bool Busy => _closing || _sceneTransition;

    private void Build()
    {
        _root.Clear();
        _root.RegisterCallback<PointerDownEvent>(ClosePopoverWhenClickedOutside, TrickleDown.TrickleDown);
        _root.Add(AppHeader.Build("hq", "office"));
        _main = Box("office__main");
        BuildObservationBar(_main);
        _section = Box("office__section");
        _main.Add(_section);
        _main.Add(BuildFloor());
        _detail = Box("office__detail");
        _main.Add(_detail);
        _root.Add(_main);
        _root.Add(BuildFooter());
        _root.schedule.Execute(() => Bob()).Every(BobIntervalMilliseconds);
        RefreshAll();
    }

    private void BuildObservationBar(VisualElement main)
    {
        _previousLocation = Button(L.T("前の拠点"), () => ChangeLocation(-1), "office__bar-prev");
        main.Add(_previousLocation);
        _locationLabel = Text(string.Empty, "office__location-name office__serif");
        main.Add(_locationLabel);
        // 拠点が 1 つのときは切り替えを出さない
        var next = Button(L.T("次の拠点"), () => ChangeLocation(1), "office__bar-next");
        next.style.display = Locations.Length > 1 ? DisplayStyle.Flex : DisplayStyle.None;
        main.Add(next);
        _allFloorsHost = Box("office__all-floors-host");
        main.Add(_allFloorsHost);
        main.Add(Button(L.T("部署一覧"), () => OpenDetailGuarded(TabDepartments), "office__main-detail"));
        _countLabel = Text(string.Empty, "office__head-count");
        main.Add(_countLabel);
        // 人数の字（日本語は 40px 前後）が英語の「3148 people」では 65px になり、?の札（左 658）が字に重なった
        main.Add(President.HelpButton(L.T("士気"), () => _root, L.IsJapanese ? 658 : 692, 8));
    }

    private VisualElement BuildFooter()
    {
        var footer = Box("office__footer");
        Parts.AttachTokens(footer);
        _president = President.Line(string.Empty);
        _president.style.left = 12f;
        _president.style.top = 0f;
        footer.Add(_president);
        return footer;
    }

    private void RefreshAll()
    {
        EnsureBuilding();
        RefreshLine();
        _locationLabel.text = Locations.Length > 1 ? L.F("{0}　拠点 {1}/{2}", ActiveLocation.Name, (_locationIndex + 1), Locations.Length) : ActiveLocation.Name;
        _previousLocation.style.display = _locationIndex > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        _countLabel.text = ActiveLocation.Counted ? L.F("{0}人", ActiveLocation.Staff) : CellUncounted;
        UpdateAllFloorsControl();
        BuildSection();
        if (_floorNumber != 0) RenderFloor();
        BuildDetail();
        ApplyVisibility();
    }

    // 一言の帯は見本の LINES と同じ。階を開いている間は、話を聞いた人が 1 人でもいれば「話を聞いた後」の一言
    private void RefreshLine()
    {
        if (_president == null || _noticeShowing) return;
        President.SetLine(_president, CurrentLine());
    }

    private string CurrentLine()
    {
        if (MeetingController.PendingVoiceTopic != null && (_speaking == null || IsOnAgenda(_speaking))) return AgendaLine;
        if (_floorNumber == 0) return BuildingLine;
        return _heard.Count > 0 && AgendaChoiceShown ? DoneLine : AskLine;
    }

    private void UpdateAllFloorsControl()
    {
        if (_allFloorsHost == null) return;
        _allFloorsHost.Clear();
        if (_floorFilter == 0)
        {
            _allFloorsHost.Add(Text(L.T("表示：全階"), "office__all-floors-state"));
            return;
        }
        _allFloorsHost.Add(Button(L.T("全階表示"), ShowAllFloors, "office__all-floors"));
    }

    private void ApplyVisibility()
    {
        _section.style.display = !_detailOpen && _floorNumber == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        _floor.style.display = !_detailOpen && _floorNumber != 0 ? DisplayStyle.Flex : DisplayStyle.None;
        _detail.style.display = _detailOpen ? DisplayStyle.Flex : DisplayStyle.None;
        // 階を拡大して見ている間だけオフィスの物音を流す
        Sfx.SetAmbient(Sfx.Ambient.Office, !_closing && !_detailOpen && _floorNumber != 0);
    }

    private void ChangeLocation(int direction)
    {
        if (Busy) return;
        _locationIndex = (_locationIndex + direction + Locations.Length) % Locations.Length;
        _floorFilter = 0;
        _openFloor = 0;
        _deptScroll = Vector2.zero;
        _voiceStart = 0;
        _selectedVoice = null;
        _floorNumber = 0;
        _speaking = null;
        ClosePopover();
        RefreshAll();
        _sceneTransition = true;
        var target = _detailOpen ? _detail : _section;
        target.experimental.animation.Start(0f, 1f, LocationTurnMilliseconds, (element, t) => element.style.opacity = t)
            .OnCompleted(() =>
            {
                target.style.opacity = StyleKeyword.Null;
                _sceneTransition = false;
            });
    }

    private void ShowAllFloors()
    {
        if (Busy) return;
        _floorFilter = 0;
        _voiceStart = 0;
        _selectedVoice = null;
        ClosePopover();
        UpdateAllFloorsControl();
        CloseDetail();
        BuildSection();
    }

    private void SelectFloor(int floor)
    {
        _floorFilter = floor;
        _voiceStart = 0;
        if (_selectedVoice != null && _selectedVoice.Floor != floor) _selectedVoice = null;
        UpdateAllFloorsControl();
    }

    // 本社の階は階の床を開く。支社には床の絵が無いので、旧の階の紙を開く（見本に無い）
    private void PressFloor(Floor floor)
    {
        if (Busy) return;
        if (_locationIndex == 0) OpenFloorView(floor);
        else ShowFloorPopover(floor);
    }

    private int FloorIndex(int floor)
    {
        for (var i = 0; i < ActiveLocation.Floors.Length; i++)
            if (ActiveLocation.Floors[i].Number == floor) return i;
        return -1;
    }

    private void OpenDetail(int tab)
    {
        _tab = tab;
        var wasOpen = _detailOpen;
        _detailOpen = true;
        BuildDetail();
        ApplyVisibility();
        if (wasOpen) return;
        _detail.style.opacity = 0f;
        _detail.experimental.animation.Start(0f, 1f, DetailMilliseconds, (element, t) => element.style.opacity = t)
            .OnCompleted(() => _detail.style.opacity = StyleKeyword.Null);
    }

    private void CloseDetail()
    {
        if (!_detailOpen) return;
        _detailOpen = false;
        ApplyVisibility();
        var target = _floorNumber != 0 ? _floor : _section;
        target.style.opacity = 0f;
        target.experimental.animation.Start(0f, 1f, DetailMilliseconds, (element, t) => element.style.opacity = t)
            .OnCompleted(() => target.style.opacity = StyleKeyword.Null);
    }

    private void BuildSection()
    {
        _section.Clear();
        _roomBobbers.Clear();
        var building = Building3D;
        _section.EnableInClassList("office__section--3d", building != null);
        _section.style.backgroundImage = building != null ? new StyleBackground(Background.FromRenderTexture(building.Target)) : StyleKeyword.Null;
        var floors = ActiveLocation.Floors;
        var offset = 52 * (TopFloor - floors.Length);
        var roof = Box("office__roof");
        roof.pickingMode = PickingMode.Ignore;
        roof.style.top = offset;
        _section.Add(roof);
        for (var i = 0; i < floors.Length; i++)
            _section.Add(BuildFloorRow(floors[i], 24 + offset + 52 * i));
    }

    private VisualElement BuildFloorRow(Floor floor, int top)
    {
        var row = Box("office__row");
        row.style.top = top;
        row.Add(Ignored(Box("office__row-wall")));
        row.Add(Button(floor.Number + "F", () => PressFloor(floor), "office__bay office__serif" + (floor.Crisis ? " office__bay--crisis" : string.Empty)));
        row.Add(Ignored(Box("office__pillar office__pillar--left")));
        row.Add(Ignored(Box("office__pillar office__pillar--right")));
        row.Add(Ignored(Box("office__slab")));
        row.Add(BuildRoom(floor));
        row.Add(BuildDepartmentLabel(floor));
        if (_floorFilter == floor.Number)
        {
            var select = Ignored(Box("office__floor-select"));
            AddCorners(select);
            row.Add(select);
        }
        return row;
    }

    private VisualElement BuildRoom(Floor floor)
    {
        // 3D の建物を敷いたら、部屋の札は絵も地も持たない当たりだけ（office__hit は地の色の付く office__control を付けない）
        var flat = Building3D != null;
        if (_locationIndex != 0)
            return Button(string.Empty, () => PressFloor(floor), flat ? "office__flat office__hit office__room" : "office__flat office__room " + floor.ArtClass);
        var room = Button(string.Empty, () => PressFloor(floor), flat ? "office__flat office__hit office__room" : "office__press office__room office__room-card office__room-empty--" + floor.Number);
        foreach (var voice in VoicesOnFloor(floor.Number))
        {
            var mark = BuildRoomMark(voice);
            if (mark != null) room.Add(mark);
        }
        if (floor.Crisis) room.Add(BuildRoomWarn());
        return room;
    }

    // 部屋の中の印（字は付けない）。議題に上げた声は書類の印（動かない）、まだ聞いていない声は吹き出しの印（ふわふわ）
    private VisualElement BuildRoomMark(Voice voice)
    {
        var seat = SeatOf(voice);
        if (IsOnAgenda(voice))
        {
            var note = Ignored(Box("office__emote office__emote-notepad"));
            note.style.left = seat.X / 2f - 8f;
            note.style.top = Building3D != null ? seat.Top / 2f - 20f : 4f;
            note.style.width = 16f;
            note.style.height = 16f;
            return note;
        }
        if (_heard.Contains(voice.Id)) return null;
        var mark = Ignored(Box("office__emote office__emote-dots"));
        mark.style.left = seat.X / 2f - 10f;
        mark.style.top = Building3D != null ? seat.Top / 2f - 24f : 0f;
        mark.style.width = 20f;
        mark.style.height = 24f;
        _roomBobbers.Add(mark);
        return mark;
    }

    private VisualElement BuildRoomWarn()
    {
        var warn = Ignored(Box("office__emote office__emote-exclamation"));
        warn.style.left = 240f;
        warn.style.top = 0f;
        warn.style.width = 20f;
        warn.style.height = 24f;
        return warn;
    }

    private VisualElement BuildDepartmentLabel(Floor floor)
    {
        return Ignored(Text(ShortDepartment(floor.Department), "office__department"));
    }

    // 階の札は 56px。階の名は L.T を通った訳で来るので、原文でも訳でも当てる（日本語以外で原文だけを見ると短縮が外れた）
    private static string ShortDepartment(string department)
    {
        var table = new (string Full, string Short)[]
        {
            ("経営企画法務室・秘書室", L.T("経営秘書")),
            ("営業企画部", L.T("営業企画")),
            ("人事総務部・財務部", L.T("人事財務")),
            ("ネットワーク部", L.T("通信網")),
            ("営業部", L.T("営業")),
            ("顧客対応部", L.IsJapanese ? L.T("顧客対応") : L.T("応対")),
        };
        foreach (var (full, shortName) in table)
            if (department == full || department == L.T(full)) return shortName;
        return department.Replace("部", string.Empty).Replace("室", string.Empty).Replace("課", string.Empty);
    }

    private IEnumerable<Voice> VoicesOnFloor(int floor)
    {
        if (_locationIndex != 0) yield break;
        foreach (var voice in _voices)
            if (voice.Floor == floor) yield return voice;
    }

    private List<Voice> VisibleVoices()
    {
        var result = new List<Voice>();
        if (_locationIndex != 0) return result;
        foreach (var voice in _voices)
            if (_floorFilter == 0 || voice.Floor == _floorFilter) result.Add(voice);
        return result;
    }

    private void OpenFloorView(Floor floor)
    {
        if (Busy) return;
        ClosePopover();
        _floorNumber = floor.Number;
        _speaking = null;
        _sceneTransition = true;
        _lay.style.opacity = 0f;
        ApplyZoom(_zoom, 0f);
        RenderFloor();
        ApplyVisibility();
        AnimateZoom();
    }

    // 見本の zoom: 部屋の札の位置・大きさから、階の帯（640×104・絵は 1080×104）へ 0.35 秒で広げる
    private void ApplyZoom(VisualElement element, float t)
    {
        var startTop = 68f + 52f * (TopFloor - _floorNumber);
        element.style.left = Mathf.Lerp(92f, 0f, t);
        element.style.top = Mathf.Lerp(startTop, ZoomTop, t);
        element.style.width = Mathf.Lerp(540f, 640f, t);
        element.style.height = Mathf.Lerp(52f, 104f, t);
        if (Building3D != null)
        {
            SetPeopleArt(element, _floorNumber, t);
            return;
        }
        element.style.backgroundSize = new BackgroundSize(
            new Length(Mathf.Lerp(540f, 1080f, t), LengthUnit.Pixel),
            new Length(Mathf.Lerp(52f, 104f, t), LengthUnit.Pixel));
    }

    private void AnimateZoom()
    {
        _zoom.experimental.animation.Start(0f, 1f, ZoomMilliseconds, (element, t) => ApplyZoom(element, t))
            .OnCompleted(() => _sceneTransition = false);
        _lay.schedule.Execute(() => _lay.experimental.animation.Start(0f, 1f, ZoomFadeMilliseconds, (element, t) => element.style.opacity = t))
            .StartingIn(ZoomFadeDelayMilliseconds);
    }

    private Floor OpenedFloor()
    {
        foreach (var floor in ActiveLocation.Floors)
            if (floor.Number == _floorNumber) return floor;
        return null;
    }

    private VisualElement BuildFloor()
    {
        _floor = Ignored(Box("office__floor"));
        var strip = Ignored(Box("office__strip"));
        strip.RegisterCallback<PointerDownEvent>(OnStripPointerDown);
        strip.Add(Box("office__closer"));
        _bandAbove = Ignored(Box("office__band office__band--above"));
        _zoom = Ignored(Box("office__zoom"));
        _lay = Ignored(Box("office__lay"));
        _floorTag = Text(string.Empty, "office__floor-tag office__serif");
        _zoom.Add(_lay);
        _zoom.Add(_floorTag);
        _bandBelow = Ignored(Box("office__band office__band--below"));
        strip.Add(_bandAbove);
        strip.Add(_zoom);
        strip.Add(_bandBelow);
        _floor.Add(strip);
        _floor.Add(Ignored(Box("office__floor-veil")));
        _board = Box("office__board");
        _floor.Add(_board);
        _floor.Add(Button(L.T("‹ ビルへ戻る"), BackToBuilding, "office__press office__floor-back"));
        _speech = Box("office__speech");
        _floor.Add(_speech);
        return _floor;
    }

    // 床の帯の空いている所を押すと、話の吹き出しを閉じる（人の当たりは閉じずに押せる）
    private void OnStripPointerDown(PointerDownEvent evt)
    {
        if (_speaking == null || evt.target is Button) return;
        CloseSpeech();
    }

    private void RenderFloor()
    {
        _floorTag.text = _floorNumber + "F";
        var hasAbove = _floorNumber < TopFloor;
        var hasBelow = _floorNumber > 1;
        _bandAbove.style.display = hasAbove ? DisplayStyle.Flex : DisplayStyle.None;
        _bandBelow.style.display = hasBelow ? DisplayStyle.Flex : DisplayStyle.None;
        SetPeopleArt(_bandAbove, hasAbove ? _floorNumber + 1 : 0, 1f);
        SetPeopleArt(_bandBelow, hasBelow ? _floorNumber - 1 : 0, 1f);
        SetPeopleArt(_zoom, _floorNumber, 1f);
        RenderLay();
        RenderBoard();
        RenderSpeech();
        RefreshLine();
    }

    // 床の帯の絵。3D の建物があれば、その階の帯を建物の絵から切り出す（t は拡大の途中: 0 は断面と同じ大きさ・1 は帯の大きさ）
    private void SetPeopleArt(VisualElement element, int number, float t)
    {
        var building = Building3D;
        for (var n = 1; n <= TopFloor; n++)
            element.EnableInClassList("office__people--" + n, building == null && n == number);
        if (building == null)
        {
            element.style.backgroundImage = StyleKeyword.Null;
            element.style.backgroundSize = StyleKeyword.Null;
            element.style.backgroundPositionX = StyleKeyword.Null;
            element.style.backgroundPositionY = StyleKeyword.Null;
            return;
        }
        if (number == 0 || FloorIndex(number) < 0)
        {
            element.style.backgroundImage = new StyleBackground(StyleKeyword.None);
            return;
        }
        var scale = Mathf.Lerp(1f, ZoomScale, t);
        element.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(building.Target));
        element.style.backgroundSize = new BackgroundSize(new Length(OfficeBuildingBuilder.SectionWidth * scale, LengthUnit.Pixel), new Length(OfficeBuildingBuilder.SectionHeight * scale, LengthUnit.Pixel));
        element.style.backgroundPositionX = new BackgroundPosition(BackgroundPositionKeyword.Left, new Length(-RoomLeft * scale, LengthUnit.Pixel));
        element.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Top, new Length(-RowTop(number) * scale, LengthUnit.Pixel));
    }

    // 階の行の上端（断面の画素）。支社は階が少ないぶん下に寄る（BuildSection と同じ）
    private float RowTop(int number)
    {
        return FirstRowTop + RowPitch * (TopFloor - ActiveLocation.Floors.Length) + RowPitch * FloorIndex(number);
    }

    // 声の席（床の帯の 1 倍の座標の hx と頭のてっぺん）。3D の建物を敷いたら、カメラの投影から測った話し手の頭の位置
    private (float X, float Top) SeatOf(Voice voice)
    {
        var seat = Seats[voice.Id];
        var building = Building3D;
        if (building == null || !building.Heads.TryGetValue(voice.Id, out var head)) return (seat.X, seat.Top);
        return ((head.x - RoomLeft) * ZoomScale, (head.y - RowTop(voice.Floor)) * ZoomScale);
    }

    private OfficeBuildingView Building3D => _buildings.TryGetValue(_locationIndex, out var building) ? building : null;

    // 今の拠点の 3D の建物を組む。開いたときは板の画素が組んである人だけで描き（約 1 秒止まる）、残りの人は操作が止まっている間に
    // 1 人ずつ組み（FaceArt.WarmUse と同じ見張り）、そろったら描き直す。組めなかった拠点は、この遊びの間は PNG の絵のまま
    private void EnsureBuilding()
    {
        var location = _locationIndex;
        if (_buildingFailed.Contains(location)) return;
        if (!_buildings.ContainsKey(location)) BuildBuilding(location);
        if (_buildingFailed.Contains(location) || _buildingComplete.Contains(location) || _plateWarm != null) return;
        var queue = new Queue<string>(FloorSpecs(location).SelectMany(spec => spec.People).OrderBy(p => p.VoiceId == null ? 1 : 0).Select(p => p.Key).Where(k => FaceArt.HasPlate(k) && !FaceArt.PlateReady(k)));
        _plateWarm = _root.schedule.Execute(() =>
        {
            if (!FaceArt.Idle) return;
            if (queue.Count > 0)
            {
                FaceArt.WarmPlateOf(queue.Dequeue());
                return;
            }
            _plateWarm.Pause();
            _plateWarm = null;
            // 古い建物を先に消す（同じ層なので、残すと新しい建物の絵に写り込む）
            if (_buildings.TryGetValue(location, out var old))
            {
                _buildings.Remove(location);
                old.Dispose();
                BuildBuilding(location);
            }
            if (location != _locationIndex) return;
            BuildSection();
            if (_floorNumber != 0) RenderFloor();
        }).Every(PlateWarmMilliseconds);
    }

    // 板の画素が組んである人だけを座らせて建物を描く。座らせるはずの人が全員そろっていれば、その拠点は描き直さない
    private void BuildBuilding(int location)
    {
        var specs = FloorSpecs(location);
        var seats = specs.SelectMany(spec => spec.People).ToList();
        var complete = true;
        try
        {
            foreach (var seat in seats)
            {
                if (FaceArt.PlateReady(seat.Key)) seat.Plate = FaceArt.PlateOf(seat.Key);
                else if (FaceArt.HasPlate(seat.Key)) complete = false;
            }
            _buildings[location] = new OfficeBuildingView(specs);
            if (complete) _buildingComplete.Add(location);
        }
        catch (Exception e)
        {
            _buildingFailed.Add(location);
            Debug.LogWarning("[office3d] 社内の建物を組めない。PNG の絵のまま: " + e.Message);
        }
        finally
        {
            foreach (var seat in seats) if (seat.Plate != null) MeetingRoomBuilder.Kill(seat.Plate);
        }
    }

    private List<OfficeFloorSpec> FloorSpecs(int location)
    {
        var result = new List<OfficeFloorSpec>();
        foreach (var floor in Locations[location].Floors)
        {
            var kinds = location == 0
                ? CompanyOrg.HqFloors.First(f => f.Floor == floor.Number).Parts
                : Enum.GetValues(typeof(DepartmentKind)).Cast<DepartmentKind>().Where(k => CompanyOrg.Name(k) == floor.Department).ToArray();
            result.Add(new OfficeFloorSpec { Number = floor.Number, Kinds = kinds });
        }
        if (location == 0) AddPeople(result);
        return result;
    }

    // 声の話し手を声の席に座らせ、残りの枠（PeopleInBuilding まで）でほかの課員を上の階から 1 部署 1 人ずつ机の列に座らせる。
    // 人数は部署の課員の数から（StaffPerPerson 人で 1 枚・PeoplePerDepartment まで）
    private void AddPeople(List<OfficeFloorSpec> specs)
    {
        var used = specs.ToDictionary(spec => spec.Number, _ => new List<float>());
        foreach (var spec in specs)
            foreach (var voice in _voices)
            {
                if (voice.Floor != spec.Number) continue;
                var x = RoomLeft + Seats[voice.Id].X / 2f;
                spec.People.Add(new OfficeSeat { Key = voice.SpeakerKey, X = x, VoiceId = voice.Id });
                used[spec.Number].Add(x);
            }
        var budget = PeopleInBuilding - specs.Sum(spec => spec.People.Count);
        for (var round = 1; round <= PeoplePerDepartment && budget > 0; round++)
            foreach (var spec in specs)
                foreach (var kind in spec.Kinds)
                {
                    if (budget <= 0 || !SpeakerSeats.TryGetValue(kind, out var keys)) continue;
                    var want = Mathf.Clamp((CompanyOrg.Headcount(kind) + StaffPerPerson - 1) / StaffPerPerson, 1, Math.Min(PeoplePerDepartment, keys.Count));
                    if (spec.People.Count(p => p.Key.StartsWith(keys.Prefix, StringComparison.Ordinal)) >= Math.Min(want, round)) continue;
                    var key = Enumerable.Range(1, keys.Count).Select(i => keys.Prefix + i).FirstOrDefault(k => !spec.People.Exists(p => p.Key == k));
                    var x = ExtraSeatXs.FirstOrDefault(c => used[spec.Number].TrueForAll(u => Mathf.Abs(u - c) >= 36f));
                    if (key == null || x == 0f) continue;
                    spec.People.Add(new OfficeSeat { Key = key, X = x });
                    used[spec.Number].Add(x);
                    budget--;
                }
    }

    // 床の上の印と、人の当たり（52×68）。議題に上げた人は書類の印（動かない）、聞いた人の吹き出しの印は消える
    private void RenderLay()
    {
        _lay.Clear();
        _layBobbers.Clear();
        _glow = null;
        if (_speaking != null)
        {
            _glow = BuildGlow(_speaking);
            _lay.Add(_glow);
        }
        foreach (var voice in VoicesOnFloor(_floorNumber))
        {
            var seat = SeatOf(voice);
            if (IsOnAgenda(voice))
            {
                var note = Ignored(Box("office__emote office__emote-notepad"));
                note.style.left = seat.X - 13f;
                note.style.top = Mathf.Max(0f, seat.Top - 34f);
                note.style.width = 26f;
                note.style.height = 26f;
                _lay.Add(note);
            }
            else if (!_heard.Contains(voice.Id))
            {
                var mark = Ignored(Box("office__emote office__emote-dots"));
                mark.style.left = seat.X - 16f;
                mark.style.top = Mathf.Max(0f, seat.Top - 40f);
                mark.style.width = 32f;
                mark.style.height = 38f;
                _layBobbers.Add(mark);
                _lay.Add(mark);
            }
            var hit = Button(string.Empty, () => OpenSpeech(voice), "office__flat office__hit");
            hit.style.left = seat.X - 26f;
            // 3D の建物では頭の位置が絵の帯より上（Seats の Top 49〜59 に対し 28 前後）なので、当たりを頭に合わせる
            hit.style.top = Building3D != null ? seat.Top - 13f : 36f;
            hit.style.width = 52f;
            hit.style.height = 68f;
            _lay.Add(hit);
        }
    }

    // 光は USS に放射グラデーションが無いので、透明度の違う丸を重ねて代える
    private VisualElement BuildGlow(Voice voice)
    {
        var seat = SeatOf(voice);
        var glow = Ignored(Box("office__glow"));
        glow.style.left = seat.X - 48f;
        glow.style.top = seat.Top + 22f - 48f;
        glow.Add(Ignored(Box("office__glow-disc office__glow-disc--outer")));
        glow.Add(Ignored(Box("office__glow-disc office__glow-disc--middle")));
        glow.Add(Ignored(Box("office__glow-disc office__glow-disc--core")));
        return glow;
    }

    private void RenderBoard()
    {
        _board.Clear();
        var floor = OpenedFloor();
        if (floor == null) return;
        _board.Add(Text(L.F("{0}階 {1}", floor.Number, ShortDepartment(floor.Department)), "office__board-head office__serif"));
        _board.Add(Text(floor.Department, "office__board-formal"));
        var boss = BossOf(floor.Number);
        if (boss != null)
        {
            var bossFace = Ignored(Box("office__board-face " + boss.FaceClass));
            // 焼き込みの緑の板（h1 の枠）は合成の絵に無いので、枠を USS で描く（OFF の絵には枠があるのでクラスを付けない）
            if (FaceArt.TryPaint(bossFace, boss.Key, FaceArt.Use.Desk)) bossFace.AddToClassList("face-frame--composed");
            _board.Add(bossFace);
            _board.Add(Text(boss.Name, "office__board-name office__serif"));
            _board.Add(Text(boss.Role, "office__board-role"));
        }
        else
        {
            _board.Add(Text(L.F("{0}人", floor.Staff), "office__board-count office__serif"));
        }
        if (floor.Crisis) _board.Add(Ignored(Box("office__emote office__emote-exclamation office__board-warn")));
        _board.Add(Text(L.T("士気"), "office__board-label office__board-label--morale office__serif"));
        var track = Ignored(Box("office__board-track"));
        var fill = Ignored(Box("office__board-fill"));
        fill.style.width = MoraleBarWidth * floor.Morale / MoraleMaximum;
        track.Add(fill);
        _board.Add(track);
        _board.Add(Ignored(Box("office__board-line")));
        _board.Add(Text(floor.Morale.ToString(), "office__board-value office__board-value--morale office__serif"));
        _board.Add(Text(L.T("残業"), "office__board-label office__board-label--overtime office__serif"));
        for (var k = 0; k < 3; k++)
        {
            var seg = Ignored(Box(k < floor.OvertimeSegments ? "office__board-seg office__board-seg--on" : "office__board-seg"));
            seg.style.left = 60f + 52f * k;
            _board.Add(seg);
        }
        _board.Add(Text(floor.Overtime, "office__board-value office__board-value--overtime office__serif"));
        _board.Add(Ignored(Box("office__board-rule")));
        _board.Add(Text(L.T("この部署から来ている稟議"), "office__board-section office__serif"));
        var ringi = RingiOn(floor.Number);
        if (ringi.Count == 0)
        {
            _board.Add(Text(NoProposalText, "office__board-none"));
        }
        else
        {
            _board.Add(Text(ProposalHint, "office__board-hint"));
            for (var k = 0; k < ringi.Count; k++)
                _board.Add(BuildRingiCard(ringi[k], k));
        }
        if (_speaking != null) _board.Add(Ignored(Box("office__board-veil")));
    }

    // 押せない字の札（押せる縁と沈みを付けない。レビューの指摘で押せない札にした）
    private VisualElement BuildRingiCard((string No, int Floor, string Title) ringi, int slot)
    {
        var card = Text(ringi.No + " " + ringi.Title, "office__board-card office__serif");
        card.style.top = 234f + 32f * slot;
        return card;
    }

    private static List<(string No, int Floor, string Title)> RingiOn(int floor)
    {
        var result = new List<(string No, int Floor, string Title)>();
        foreach (var ringi in RingiOfPeriod())
            if (ringi.Floor == floor) result.Add(ringi);
        return result;
    }

    private static Boss BossOf(int floor)
    {
        return Bosses.TryGetValue(floor, out var boss) ? boss : null;
    }

    private void RenderSpeech()
    {
        _speech.Clear();
        if (_speaking == null)
        {
            _speech.style.display = DisplayStyle.None;
            return;
        }
        var voice = _speaking;
        var seat = SeatOf(voice);
        var left = Mathf.Clamp(seat.X - 60f, 56f, 332f);
        _speech.style.left = left;
        _speech.style.bottom = FloorHeight - (ZoomTop + seat.Top - SpeechGap);
        _speech.style.display = DisplayStyle.Flex;
        var speechFace = Button(string.Empty, () => OpenVoiceSheet(voice), "office__speech-face office__face-press");
        PersonSheet.AddFace(speechFace, voice.SpeakerKey, 0f, 0f, 50f);
        _speech.Add(speechFace);
        var text = Box("office__speech-text");
        text.Add(Text(L.F("{0}（{1}）", voice.Name, voice.Role), "office__speech-name office__serif"));
        text.Add(Text(VoiceQuote(voice), "office__speech-quote"));
        _speech.Add(text);
        _speech.Add(PaperClose.Track(c => Button("×", c, "office__speech-close"), CloseSpeech));
        if (voice.Drafting)
        {
            _speech.Add(Text(DraftedText, "office__speech-state"));
        }
        else if (AgendaChoiceShown)
        {
            var row = Box("office__speech-row");
            row.Add(Button(IsOnAgenda(voice) ? RemoveFromMeetingLabel : AddToMeetingLabel, () => ToggleMeetingTopic(voice), "office__press office__speech-action"));
            if (IsOnAgenda(voice)) row.Add(Text(AddedLabel, "office__speech-added"));
            _speech.Add(row);
        }
        var tail = Ignored(Box("office__speech-tail"));
        tail.style.left = seat.X - left - 6f;
        _speech.Add(tail);
    }

    private void OpenSpeech(Voice voice)
    {
        if (Busy) return;
        _heard.Add(voice.Id);
        _speaking = voice;
        SelectVoice(voice);
        RenderFloor();
    }

    // 人事情報と同じ人の紙（S19「ほかの画面からの入口」）。「この場面で」は今の声の一言
    private void OpenVoiceSheet(Voice voice)
    {
        if (Busy) return;
        var keys = new List<string>();
        var notes = new Dictionary<string, string[]>();
        foreach (var item in _voices)
        {
            var key = item.SpeakerKey;
            keys.Add(key);
            notes[key] = new[] { item.Quote };
        }
        PersonSheet.Open(_root, keys, Array.IndexOf(_voices, voice), null, notes, scrimBottom: 492f);
    }

    // 閉じるときは人の当たりを作り直さない（押している最中の当たりを残す）
    private void CloseSpeech()
    {
        if (_speaking == null) return;
        _speaking = null;
        _glow?.RemoveFromHierarchy();
        _glow = null;
        RenderBoard();
        RenderSpeech();
        RefreshLine();
    }

    // 1 回の会議に 1 件。押すと入れ替わり、同じ声をもう一度押すと外れる（地図の議題と同じ作り）
    private void ToggleMeetingTopic(Voice voice)
    {
        var topic = MeetingTopic(voice);
        var added = MeetingController.PendingVoiceTopic != topic;
        ReleaseAgendaVoice(MeetingController.PendingVoiceTopic);
        MeetingController.PendingVoiceTopic = added ? topic : null;
        RenderFloor();
        if (added) ShowFooterNotice(AddedNotice);
    }

    // 声を議題に上げる選択（「会議に上げる」と、聞いた後の一言）を出せるか。会議に出ない期（期 16）は出さない（rationale.md の最後の期の行）。GameRunCheck の (z3) はこの値を期の状態のまま読む
    public static bool AgendaChoiceShown => MeetingController.VoiceTopicAllowed;

    private static bool IsOnAgenda(Voice voice)
    {
        return MeetingController.PendingVoiceTopic == MeetingTopic(voice);
    }


    // 議題から外れた声は、吹き出しの印に戻す（聞いていない状態に戻す）
    private void ReleaseAgendaVoice(string topic)
    {
        if (string.IsNullOrEmpty(topic)) return;
        _heard.Remove(topic.Split('|')[0]);
    }

    private static string MeetingTopic(Voice voice)
    {
        var bossName = BossOf(voice.Floor)?.Name ?? string.Empty;
        // 8 つ目は Core の声の Id（会議で丸を回すと議題の声 AgendaVoiceIds に入る）
        return string.Join("|", new[] { voice.Id, voice.Floor.ToString(), voice.Department, voice.Name, voice.Role, voice.Quote, bossName, voice.CoreId.ToString() });
    }

    private void BackToBuilding()
    {
        if (Busy) return;
        _floorNumber = 0;
        _speaking = null;
        ApplyVisibility();
        BuildSection();
        RefreshLine();
    }

    // 印のふわふわ（見本の bob・1.6 秒で 4px）。動きの回収の罠を避けるため、要素ごとの動きは使わず 1 本で書く
    private void Bob()
    {
        var period = BobPeriodMilliseconds / 1000f;
        var phase = Mathf.Repeat(Time.realtimeSinceStartup, period) / period;
        var offset = -BobHeight * (1f - Mathf.Cos(2f * Mathf.PI * phase)) / 2f;
        foreach (var element in _roomBobbers)
            element.style.translate = new Translate(0f, offset);
        foreach (var element in _layBobbers)
            element.style.translate = new Translate(0f, offset);
    }

    // 支社の階の紙（床の絵が無いので、階の名前だけ）
    private void ShowFloorPopover(Floor floor)
    {
        ClosePopover();
        const float height = 52f;
        var floorTop = 24f + 52f * FloorIndex(floor.Number);
        var top = Mathf.Clamp(44f + floorTop + 26f - height / 2f, 52f, 400f - height);
        _popover = Box("office__popover office__floor-popover");
        _popover.style.left = 330f;
        _popover.style.top = top;
        _popover.style.height = height;
        var stem = Ignored(Box("office__popover-stem"));
        stem.style.top = 44f + floorTop + 26f - top;
        _popover.Add(stem);
        var shortName = ShortDepartment(floor.Department);
        _popover.Add(Text(L.F("{0}階 {1}", floor.Number, shortName), "office__popover-heading office__floor-popover-heading"));
        if (shortName != floor.Department) _popover.Add(Text(floor.Department, "office__floor-popover-department"));
        _popover.Add(PaperClose.Create(ClosePopover));
        _main.Add(_popover);
    }

    private void ClosePopover()
    {
        if (_popover == null) return;
        _popover.RemoveFromHierarchy();
        _popover = null;
    }

    private void ClosePopoverWhenClickedOutside(PointerDownEvent evt)
    {
        var target = evt.target as VisualElement;
        if (_popover != null && (target == null || !_popover.Contains(target))) ClosePopover();
    }

    private void SelectVoice(Voice voice)
    {
        _selectedVoice = voice;
        if (_floorFilter != 0 && voice.Floor != _floorFilter) _floorFilter = 0;
        UpdateAllFloorsControl();
        var index = VisibleVoices().IndexOf(voice);
        _voiceStart = index < 0 ? 0 : index / 2 * 2;
    }

    private static string VoiceQuote(Voice voice)
    {
        return "「" + voice.Quote + "」";
    }

    private void BuildDetail()
    {
        _detail.Clear();
        BuildMini();
        var plate = Plate(312f, 0f, 608f, 364f);
        plate.AddToClassList("parts-window-frame__shadow");
        _detail.Add(plate);
        var paper = Box("office__paper parts-window-frame");
        _detail.Add(paper);
        var labels = new[] { L.T("部署"), L.T("声"), L.T("人物") };
        for (var i = 0; i < labels.Length; i++)
        {
            var tab = i;
            _detail.Add(Button(labels[i], () => SwitchTab(tab), "office__tab office__tab--" + i + (_tab == i ? " office__tab--sel" : string.Empty)));
        }
        paper.Add(PaperClose.Create(() => { if (!Busy) CloseDetail(); }));
        var body = Box("office__body");
        var ops = Box("office__ops");
        if (_tab == TabDepartments) BuildDepartmentBody(body);
        else if (_tab == TabVoices) BuildVoiceBody(body, ops);
        else BuildPeopleBody(body, ops);
        _detail.Add(body);
        _detail.Add(ops);
    }

    private void SwitchTab(int tab)
    {
        if (Busy || _tab == tab) return;
        _tab = tab;
        BuildDetail();
    }

    private void BuildMini()
    {
        _detail.Add(Box("office__mini"));
        var floors = ActiveLocation.Floors;
        var top = (364 - floors.Length * 33) / 2;
        for (var i = 0; i < floors.Length; i++)
        {
            var floor = floors[i];
            var button = Button(string.Empty, () => PickFloorInDetail(floor.Number), "office__mini-floor " + floor.ArtClass);
            button.style.top = top + 33 * i;
            if (_floorFilter == floor.Number) AddCorners(button);
            _detail.Add(button);
        }
    }

    private void PickFloorInDetail(int floor)
    {
        if (Busy) return;
        SelectFloor(floor);
        BuildSection();
        BuildDetail();
    }

    // 列は 階 44・部署 236・人数 76・残業 84・詳細 124
    private static readonly (string Title, float Left, float Width)[] DepartmentColumns =
    {
        (L.T("階"), 8f, 36f), (L.T("部署"), 44f, 236f), (L.T("人数"), 280f, 76f), (L.T("残業"), 356f, 84f), (L.T("詳細"), 440f, 124f)
    };

    private void BuildDepartmentBody(VisualElement body)
    {
        // 拠点名・人数・期は上の帯と同じなので、帯に無い気分だけを 1 行にする
        var top = Box("office__dept-top");
        top.Add(Text(L.F("{0}　士気：{1}", AppHeader.CompanyName, ActiveLocation.Mood), "office__line office__line--bold"));
        var drafting = 0;
        foreach (var voice in _voices)
            if (voice.Drafting) drafting++;
        top.Add(Text(L.F("部署が起案中：{0}件", drafting), "office__line office__dept-drafting"));
        body.Add(top);
        var head = Box("office__dept-head");
        foreach (var column in DepartmentColumns)
            head.Add(DepartmentCell(column.Title, column.Left, column.Width, "office__dept-cell office__dept-cell--head"));
        body.Add(head);
        var scroll = new ScrollView(ScrollViewMode.Vertical) { mouseWheelScrollSize = DepartmentRowHeight };
        scroll.AddToClassList("office__dept-scroll");
        scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        VisualElement openMore = null;
        foreach (var floor in ActiveLocation.Floors)
        {
            var number = floor.Number;
            var open = _openFloor == number;
            var row = Button(string.Empty, () => PickDepartmentRow(number), "office__flat office__dept-row" + (_floorFilter == number ? " office__dept-row--sel" : string.Empty));
            var cells = new[] { L.F("{0}階", floor.Number), floor.Department, floor.StaffText, floor.OvertimeText, open ? L.T("閉じる ▲") : L.T("開く ▼") };
            for (var i = 0; i < cells.Length; i++)
                row.Add(DepartmentCell(cells[i], DepartmentColumns[i].Left, DepartmentColumns[i].Width, "office__dept-cell"));
            scroll.Add(row);
            if (!open) continue;
            var more = Box("office__dept-more");
            more.Add(Text(L.F("士気 {0}", floor.MoraleText), "office__dept-more-line"));
            more.Add(Text(L.F("聞き取り／起案　{0}", floor.Pickup), "office__dept-more-line"));
            scroll.Add(more);
            openMore = more;
        }
        body.Add(scroll);
        var restore = _deptScroll;
        scroll.schedule.Execute(() =>
        {
            scroll.scrollOffset = restore;
            if (openMore != null) scroll.ScrollTo(openMore);
        }).StartingIn(0);
        _deptScrollView = scroll;
    }

    private static Label DepartmentCell(string text, float left, float width, string classNames)
    {
        var cell = Text(text, classNames);
        cell.style.left = left;
        cell.style.width = width;
        return cell;
    }

    private void PickDepartmentRow(int floor)
    {
        if (Busy) return;
        if (_deptScrollView != null) _deptScroll = _deptScrollView.scrollOffset;
        _openFloor = _openFloor == floor ? 0 : floor;
        PickFloorInDetail(floor);
    }

    private void BuildVoiceBody(VisualElement body, VisualElement ops)
    {
        var voices = VisibleVoices();
        var shown = Math.Min(2, Math.Max(0, voices.Count - _voiceStart));
        body.Add(Text(L.F("社員の声　全{0}件／表示{1}件", voices.Count, shown), "office__line office__line--bold"));
        if (voices.Count == 0)
        {
            body.Add(Text(ActiveLocation.Counted ? L.T("この拠点で声を上げた人はいません") : BranchVoiceNote, "office__line office__line--muted"));
            return;
        }

        // 字を消した行も高さは残す（下の声の札の位置を動かさない）
        body.Add(Text(string.Empty, "office__line office__line--muted"));
        body.Add(Box("office__spacer-6"));
        for (var i = 0; i < 2 && _voiceStart + i < voices.Count; i++)
        {
            body.Add(BuildVoiceBlock(voices[_voiceStart + i]));
            body.Add(Box("office__spacer-6"));
        }

        if (_voiceStart > 0)
            ops.Add(Button(L.T("前へ"), () => MoveVoicePage(-1), "office__page-prev"));
        var last = Math.Min(voices.Count, _voiceStart + 2);
        ops.Add(Text(L.F("{0}–{1}／{2}件", (_voiceStart + 1), last, voices.Count), "office__page-label"));
        if (_voiceStart + 2 < voices.Count)
            ops.Add(Button(L.T("次へ"), () => MoveVoicePage(1), "office__page-next"));
    }

    private VisualElement BuildVoiceBlock(Voice voice)
    {
        var block = Button(string.Empty, () => PickVoiceInDetail(voice), "office__btn office__voice-block" + (_selectedVoice == voice ? " office__voice-block--sel" : string.Empty));
        block.Add(Text(L.F("{0}　{1}階 {2}", voice.Id, voice.Floor, voice.Department), "office__voice-block-line"));
        block.Add(Text(voice.Quote, "office__voice-block-line"));
        block.Add(Text(voice.AttributePeriod, "office__voice-block-line"));
        block.Add(Text(voice.AttributeSeverity + "　" + voice.AttributePickup, "office__voice-block-line"));
        return block;
    }

    private void PickVoiceInDetail(Voice voice)
    {
        if (Busy) return;
        SelectVoice(voice);
        BuildSection();
        BuildDetail();
    }

    private void BuildPeopleBody(VisualElement body, VisualElement ops)
    {
        var voices = VisibleVoices();
        if (voices.Count == 0)
        {
            body.Add(Text(ActiveLocation.Counted ? L.T("この拠点で声を上げた人はいません") : BranchVoiceNote, "office__line office__line--muted"));
            return;
        }

        if (_selectedVoice == null)
        {
            foreach (var voice in voices)
            {
                var target = voice;
                body.Add(Button(L.F("{0}　{1}　{2}・{3}", voice.Id, voice.Name, voice.Department, voice.Role), () => PickVoiceInDetail(target), "office__btn office__person-row"));
            }
            return;
        }

        var person = _selectedVoice;
        var personFace = Button(string.Empty, () => OpenVoiceSheet(person), "office__person-face office__face-press");
        PersonSheet.AddFace(personFace, person.SpeakerKey, 0f, 0f, 76f);
        body.Add(personFace);
        body.Add(Text(person.Name, "office__person-name office__serif"));
        body.Add(Text(L.F("{0}・{1}", person.Department, person.Role), "office__person-line office__person-line--role"));
        body.Add(Text("「" + person.Quote + "」", "office__person-line office__person-line--quote"));
        body.Add(Text(person.AttributePeriod, "office__person-line office__person-line--a"));
        body.Add(Text(person.AttributeSeverity + "　" + person.AttributePickup, "office__person-line office__person-line--b"));
        ops.Add(Button(L.T("一覧へ戻る"), () =>
        {
            if (Busy) return;
            _selectedVoice = null;
            BuildSection();
            BuildDetail();
        }, "office__ops-list"));
    }

    private void MoveVoicePage(int direction)
    {
        if (Busy) return;
        var total = VisibleVoices().Count;
        var next = Math.Max(0, Math.Min(Math.Max(0, total - 2), _voiceStart + direction * 2));
        if (next == _voiceStart) return;
        _voiceStart = next;
        BuildDetail();
    }

    private void OpenDetailGuarded(int tab)
    {
        if (Busy) return;
        OpenDetail(tab);
    }

    private void ShowFooterNotice(string message)
    {
        if (_president == null) return;
        var serial = ++_noticeSerial;
        _noticeShowing = true;
        President.SetLine(_president, message);
        _president.schedule.Execute(() =>
        {
            if (serial != _noticeSerial) return;
            _noticeShowing = false;
            RefreshLine();
        }).StartingIn(NoticeMilliseconds);
    }

    private static void AddCorners(VisualElement host)
    {
        foreach (var corner in new[] { "tl", "tr", "bl", "br" })
            host.Add(Ignored(Box("office__corner office__corner--" + corner)));
    }

    private static VisualElement Plate(float left, float top, float width, float height)
    {
        var plate = Box("office__plate");
        plate.pickingMode = PickingMode.Ignore;
        plate.style.left = left + 3f;
        plate.style.top = top + 4f;
        plate.style.width = width;
        plate.style.height = height;
        return plate;
    }

    private static VisualElement Ignored(VisualElement element)
    {
        element.pickingMode = PickingMode.Ignore;
        return element;
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
        return element;
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value) { pickingMode = PickingMode.Ignore };
        label.AddToClassList("office__label");
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) label.AddToClassList(className);
        return label;
    }

    private static Button Button(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text };
        button.AddToClassList("office__btn");
        if (!classNames.Contains("office__hit") && !classNames.Contains("office__speech-close"))
            button.AddToClassList("office__control");
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) button.AddToClassList(className);
        return button;
    }
}
