using System;
using System.Collections.Generic;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

public sealed class HrInfoView
{
    // 座標は S19（docs/ui/screens/S19-hr-info.md）の 960×540 基準
    private const float BustSize = 150f;
    // 経営会議の 2 段を紙の下端（y 480）に収めるため
    private const float ExecBustSize = 120f;
    private const float SectionWidth = 196f;
    // 4 つの課の列を紙の内側（左右 12px 以上）に収めるため
    private const float SectionGap = 40f;
    private const float SectionStep = SectionWidth + SectionGap;
    private const float SectionTop = 224f;
    // 根拠: docs/ui/screens/S19-hr-info.md「2 段目」
    private const float StaffCardWidth = 36f;
    private const float StaffCardHeight = 52f;
    private const float StaffCardStep = 40f;
    private const int StaffCardMax = 5;

    private static readonly string[] UnitKeys =
    {
        "board",
        "meeting",
        "planning",
        "sales",
        "network",
        "support",
        "finance",
        "general",
        "legal",
        "secretary",
    };

    private static readonly Section[] NoSections = Array.Empty<Section>();

    // 部署の人数は Core（CompanyOrg・部長を含む）。課の重みは S19 の表の課員数の比で、部署の課員をこの比で課に分ける
    private static readonly Department[] Departments =
    {
        new Department("planning", DepartmentKind.SalesPlanning, L.T("部長"), "takase", null, NoSections),
        new Department("sales", DepartmentKind.Sales, L.T("部長（執行役員）"), "miyamoto", null, new[]
        {
            new Section(L.T("商品課"), "mori", 58, null),
            new Section(L.T("販売促進課"), "sato", 59, null),
        }),
        new Department("network", DepartmentKind.Network, L.T("部長"), "nishimura", "kuroda", new[]
        {
            new Section(L.T("地域課"), "aoki", 40, null),
            new Section(L.T("設備課"), "endo", 34, null),
            new Section(L.T("工事課"), "onishi", 32, null),
            new Section(L.T("運用課"), "yuzuki", 30, "manabe"),
        }),
        new Department("support", DepartmentKind.CustomerCare, L.T("部長（執行役員）"), "hara", null, new[]
        {
            new Section(L.T("地域課"), "ishii", 70, null),
        }),
        new Department("finance", DepartmentKind.Finance, L.T("部長"), "kobayashi", null, NoSections),
        new Department("general", DepartmentKind.HumanResources, L.T("部長（執行役員）"), "tanabe", null, NoSections),
        new Department("legal", DepartmentKind.StrategyLegal, L.T("室長"), "seo", null, NoSections),
        new Department("secretary", DepartmentKind.Secretariat, L.T("秘書"), "miura", null, NoSections),
    };

    private readonly VisualElement _root;
    private readonly VisualElement _content;
    private VisualElement _unitTopRow;

    private sealed class Section
    {
        public readonly string Title;
        public readonly string Head;
        public readonly int Weight;
        public readonly string Extra;

        public Section(string title, string head, int weight, string extra)
        {
            Title = title;
            Head = head;
            Weight = weight;
            Extra = extra;
        }
    }

    private sealed class Department
    {
        public readonly string Key;
        public readonly DepartmentKind Kind;
        public readonly string HeadLabel;
        public readonly string Head;
        public readonly string Deputy;
        public readonly Section[] Sections;

        public string Name => CompanyOrg.Name(Kind);
        public int Headcount => CompanyOrg.Headcount(Kind);

        // 課員＝部署の人数から部長・部長代理・課長を除いた数を、課の重みで分ける（最後の課に端数）
        public int SectionStaff(int index)
        {
            var rest = System.Math.Max(0, Headcount - 1 - (Deputy != null ? 1 : 0) - Sections.Length);
            var total = 0;
            foreach (var s in Sections) total += s.Weight;
            if (index < Sections.Length - 1) return rest * Sections[index].Weight / total;
            var used = 0;
            for (var i = 0; i < Sections.Length - 1; i++) used += rest * Sections[i].Weight / total;
            return rest - used;
        }

        public Department(string key, DepartmentKind kind, string headLabel, string head, string deputy, Section[] sections)
        {
            Key = key;
            Kind = kind;
            HeadLabel = headLabel;
            Head = head;
            Deputy = deputy;
            Sections = sections;
        }
    }

    public VisualElement Root => _root;

    public HrInfoView()
    {
        _root = Box("hi");
        // 地は社内の画面と同じ白樺の木目（ユーザーの v40 の指摘・地の色は USS の surface-ground）
        WoodGrain.Apply(_root);
        ScreenTag.Mark(_root, 11, "人事情報");
        _root.name = "hrInfoView";
        var stylesheet = Resources.Load<StyleSheet>("Hr/HrInfo");
        if (stylesheet == null)
            Debug.LogWarning("HrInfoView: HrInfo.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);
        PersonSheet.AttachStyle(_root);
        _root.Add(AppHeader.Build("hq", "hr"));
        _root.Add(Box("hi__desk"));
        _content = Box("hi__content");
        _root.Add(_content);
        ShowFirst();
    }

    private void ShowFirst()
    {
        _unitTopRow = null;
        _content.Clear();
        _content.Add(Box("hi__sheet"));
        AddAt(_content, Text(L.T("組織図"), "hi__text--title hi__serif"), 28, 92, 200, 26);
        // 全社の人数の合計は部署の札を足さないと分からなかった（台帳 20261116-0161b452 の k74・20261117-08de1504 の k26）。委託の人数は Core に無いので出さない。桁区切りは承認のルールの金額と同じ口（汎用の数量の口は未実装・docs/conventions/components.md）
        AddAt(_content, Text(L.F("社員数：{0}人", Limits.Num(CompanyOrg.Total)), string.Empty), 28, 120, 240, 20);

        var stock = Box("hi__frame");
        AddAt(_content, stock, 330, 104, 140, 24);
        AddAt(stock, Text(L.T("株主総会"), "hi__text--center"), 0, 0, 140, 24);
        _content.Add(Line(399, 128, 2, 18));

        var board = Card("hrOrgBoard", () => ShowUnit(UnitIndex("board")), 270, 146, 260, 50);
        AddAt(board, Text(L.T("取締役会"), "hi__text--name"), 12, 6, 236, 20);
        AddAt(board, Text(L.T("議長 久世 修・5人"), string.Empty), 12, 27, 236, 17);
        _content.Add(board);
        _content.Add(Line(399, 196, 2, 30));

        var meeting = Card("hrOrgMeeting", () => ShowUnit(UnitIndex("meeting")), 270, 226, 260, 50);
        AddAt(meeting, Text(L.T("経営会議"), "hi__text--name"), 12, 6, 236, 20);
        AddAt(meeting, Text(L.T("社長 朝倉 透・4人"), string.Empty), 12, 27, 236, 17);
        _content.Add(meeting);
        _content.Add(Line(399, 276, 2, 105));

        // 札は下の縁が 5px あり、2 行目の字（上から 21〜38px）が 40px の札では縁に切れた（ur74）。札を 46px にし、中心を線に合わせる
        _content.Add(Line(530, 250, 120, 2));
        var secretary = Card("hrOrgSecretary", () => ShowUnit(UnitIndex("secretary")), 650, 228, 170, 46);
        AddAt(secretary, Text(L.T("秘書室"), "hi__text--name"), 12, 3, 146, 20);
        // 人数も出す。社内の本社の人数は秘書室を含むので、出さないと部署の札の合計と食い違う
        AddAt(secretary, Text(L.F("秘書 {0}・{1}人", PersonRoster.NameOf("miura"), Units.Count(CompanyOrg.Headcount(DepartmentKind.Secretariat))), TightIfLong(PersonRoster.NameOf("miura"))), 12, 21, 146, 17);
        _content.Add(secretary);

        _content.Add(Line(400, 305, 250, 2));
        var legal = Card("hrOrgLegal", () => ShowUnit(UnitIndex("legal")), 650, 283, 170, 46);
        AddAt(legal, Text(L.T("経営企画法務室"), "hi__text--name"), 12, 3, 146, 20);
        AddAt(legal, Text(L.F("室長 {0}・{1}人", PersonRoster.NameOf("seo"), Units.Count(CompanyOrg.Headcount(DepartmentKind.StrategyLegal))), TightIfLong(PersonRoster.NameOf("seo"))), 12, 21, 146, 17);
        _content.Add(legal);

        _content.Add(Line(93, 380, 767, 2));
        for (var i = 0; i < 6; i++)
        {
            var x = 28f + i * 153f;
            var department = Departments[i];
            _content.Add(Line(x + 65f, 382, 2, 24));
            var card = Card(OrgName(department.Key), () => ShowUnit(UnitIndex(department.Key)), x, 406, 132, 70);
            AddAt(card, Text(department.Name, "hi__text--name"), 8, 6, 116, 20);
            AddAt(card, Text(L.F("部長 {0}", PersonRoster.Find(department.Head).Name), string.Empty), 8, 26, 116, 17);
            AddAt(card, Text(L.F("{0}人", Units.Count(department.Headcount)), string.Empty), 8, 43, 116, 17);
            _content.Add(card);
        }
    }

    private void ShowUnit(int index)
    {
        _content.Clear();
        _content.Add(Box("hi__sheet"));
        AddUnitTopRow(index);
        var key = UnitKeys[index];
        if (key == "board")
            BuildBoard();
        else if (key == "meeting")
            BuildMeeting();
        else
            BuildDepartment(FindDepartment(key));
    }

    private void AddUnitTopRow(int index)
    {
        var row = Box("hi__content");
        _content.Add(row);
        _unitTopRow = row;
        Put(row, TextButton(L.T("← 組織図"), ShowFirst, "hi__card--tab"), 28, 88, 96, 28);
        AddAt(row, Text(UnitTitle(index), "hi__text--title hi__serif"), 136, 88, 720, 28);
        if (index > 0)
            Put(row, TextButton("‹", () => ShowUnit(index - 1), "hi__card--arrow"), 28, 440, 44, 32);
        AddAt(row, Text((index + 1) + " / " + UnitKeys.Length, "hi__text--center"), 80, 446, 64, 20);
        if (index < UnitKeys.Length - 1)
            Put(row, TextButton("›", () => ShowUnit(index + 1), "hi__card--arrow"), 888, 440, 44, 32);
    }

    private void BuildBoard()
    {
        var keys = new List<string>();
        AddDirector(keys, "kuze", L.T("議長"), 28f);
        AddDirector(keys, "asakura", L.T("社長"), 212f);
        AddDirector(keys, "mizuno", L.T("取締役"), 396f);
        AddDirector(keys, "enomoto", L.T("取締役"), 580f);
        AddDirector(keys, "aihara", L.T("社外取締役"), 764f);
    }

    private void AddDirector(List<string> keys, string key, string label, float x)
    {
        var person = PersonRoster.Find(key);
        var index = keys.Count;
        keys.Add(key);
        var card = Card(CardName(key), () => OpenPerson(keys, index), x, 130, 168, 230);
        AddBust(card, key, 9, 10, BustSize);
        AddAt(card, Text(label, "hi__text--center"), 6, 170, 156, 17);
        AddAt(card, Text(person.Name, "hi__text--name hi__text--center"), 6, 189, 156, 20);
        _content.Add(card);
    }

    private void BuildMeeting()
    {
        var keys = new List<string>();
        AddBigHead(keys, "asakura", L.T("社長"), 396f, 128f);
        _content.Add(Line(479, 296, 2, 6));
        _content.Add(Line(289, 302, 382, 2));
        AddExec(keys, "miyamoto", L.T("執行役員・営業部長"), 206f);
        AddExec(keys, "tanabe", L.T("執行役員・人事総務部長"), 396f);
        AddExec(keys, "hara", L.T("執行役員・顧客対応部長"), 586f);
    }

    private void AddBigHead(List<string> keys, string key, string label, float x, float y)
    {
        var person = PersonRoster.Find(key);
        var index = keys.Count;
        keys.Add(key);
        var card = Card(CardName(key), () => OpenPerson(keys, index), x, y, 168, 168);
        AddBust(card, key, 24, 6, ExecBustSize);
        AddAt(card, Text(label, "hi__text--center"), 6, 128, 156, 17);
        AddAt(card, Text(person.Name, "hi__text--name hi__text--center"), 6, 145, 156, 20);
        _content.Add(card);
    }

    private void AddExec(List<string> keys, string key, string label, float x)
    {
        var person = PersonRoster.Find(key);
        var index = keys.Count;
        keys.Add(key);
        var card = Card(CardName(key), () => OpenPerson(keys, index), x, 308, 168, 168);
        AddSketchBust(card, key, 24, 6, ExecBustSize);
        AddAt(card, Text(label, "hi__text--center"), 6, 128, 156, 17);
        AddAt(card, Text(person.Name, "hi__text--name hi__text--center"), 6, 145, 156, 20);
        _content.Add(card);
        _content.Add(Line(x + 83f, 304, 2, 4));
    }

    private void BuildDepartment(Department department)
    {
        var keys = new List<string>();
        AddHead(keys, department.Head, department.HeadLabel, 380f, 128f);
        if (department.Deputy != null)
        {
            _content.Add(Line(580, 159, 16, 2));
            AddHead(keys, department.Deputy, L.T("部長代理"), 596f, 128f);
        }
        if (department.Sections.Length == 0)
        {
            AddAt(_content, Text(L.F("部員 {0}人", Units.Count(department.Headcount - 1)), "hi__text--center"), 380, 200, 200, 17);
            AddStaffCards(keys, department.Key, null, department.Headcount - 1, null, 382f, 223f, 281f);
            return;
        }

        var sections = department.Sections;
        var count = sections.Length;
        var total = count * SectionWidth + (count - 1) * SectionGap;
        var startX = 480f - total / 2f;
        _content.Add(Line(479, 192, 2, 17));
        if (count > 1)
            _content.Add(Line(startX + SectionWidth / 2f - 1f, 209, (count - 1) * SectionStep + 2f, 2));
        // 前後の矢印の順（部長 → 部長代理 → 課長 → 名前のある社員 → 課員）は作った順で決まるため、種類ごとに作る
        for (var i = 0; i < count; i++)
            AddSectionHead(keys, sections[i], startX + i * SectionStep);
        for (var i = 0; i < count; i++)
            if (sections[i].Extra != null)
                AddExtra(keys, sections[i].Extra, startX + i * SectionStep);
        for (var i = 0; i < count; i++)
            AddSectionStaff(keys, department.Key, sections[i], department.SectionStaff(i), startX + i * SectionStep);
    }

    private void AddHead(List<string> keys, string key, string label, float x, float y)
    {
        var person = PersonRoster.Find(key);
        var index = keys.Count;
        keys.Add(key);
        var card = Card(CardName(key), () => OpenPerson(keys, index), x, y, 200, 64);
        PersonSheet.AddFace(card, key, 8, 8, 48);
        AddAt(card, Text(label, string.Empty), 64, 10, 128, 17);
        AddAt(card, Text(person.Name, "hi__text--name"), 64, 30, 128, 20);
        _content.Add(card);
    }

    private void AddSectionHead(List<string> keys, Section section, float x)
    {
        _content.Add(Line(x + 97f, 211, 2, 13));
        var person = PersonRoster.Find(section.Head);
        var index = keys.Count;
        keys.Add(section.Head);
        var card = Card(CardName(section.Head), () => OpenPerson(keys, index), x, SectionTop, SectionWidth, 56);
        PersonSheet.AddFace(card, section.Head, 8, 8, 40);
        AddAt(card, Text(L.F("{0} 課長", section.Title), string.Empty), 56, 8, 132, 17);
        AddAt(card, Text(person.Name, "hi__text--name"), 56, 28, 132, 20);
        _content.Add(card);
    }

    private void AddSectionStaff(List<string> keys, string deptKey, Section section, int staff, float x)
    {
        AddAt(_content, Text(L.F("課員 {0}人", Units.Count(staff)), string.Empty), x + 8f, 288, 180, 17);
        var otherY = section.Extra != null ? 412f : 366f;
        AddStaffCards(keys, deptKey, section.Title, staff, section.Extra, x, 308f, otherY);
    }

    private void AddExtra(List<string> keys, string key, float x)
    {
        var person = PersonRoster.Find(key);
        var index = keys.Count;
        keys.Add(key);
        var card = Card(CardName(key), () => OpenPerson(keys, index), x, 366, SectionWidth, 40);
        PersonSheet.AddFace(card, key, 4, 4, 32);
        AddAt(card, Text(L.T("主任専門員"), string.Empty), 44, 3, 148, 17);
        AddAt(card, Text(person.Name, "hi__text--name-small"), 44, 20, 148, 17);
        _content.Add(card);
    }

    private void OpenPerson(IReadOnlyList<string> keys, int index)
    {
        if (_unitTopRow != null) _unitTopRow.style.display = DisplayStyle.None;
        PersonSheet.Open(_root, keys, index, RestoreUnitTopRow);
    }

    private void RestoreUnitTopRow()
    {
        if (_unitTopRow != null) _unitTopRow.style.display = DisplayStyle.Flex;
    }

    private static void AddBust(VisualElement parent, string key, float x, float y, float size)
    {
        var frame = Box("hi__face");
        AddAt(parent, frame, x, y, size, size);
        var image = Box("hi__face-img hi__bust--" + key);
        image.pickingMode = PickingMode.Ignore;
        FaceArt.Paint(image, key, FaceArt.Use.Bust);
        frame.Add(image);
    }

    private static void AddSketchBust(VisualElement parent, string key, float x, float y, float size)
    {
        var frame = Box("hi__face");
        AddAt(parent, frame, x, y, size, size);
        PersonSheet.AddSketch(frame, key, 0f, 8f, size);
    }

    // named は課員の札とは別に出す名前のある社員の数（「ほか」の数から引く）
    private void AddStaffCards(List<string> keys, string deptKey, string section, int staff, string extra, float x, float y, float otherY)
    {
        var members = PersonRoster.MembersOf(deptKey, section) ?? new string[0];
        var shown = Math.Min(members.Length, StaffCardMax);
        for (var i = 0; i < shown; i++)
            AddStaffCard(keys, members[i], x + i * StaffCardStep, y);
        var others = staff - shown - (extra != null ? 1 : 0);
        if (others <= 0) return;
        // 押すと課の全員を並べる窓を開く（unityroom コメント #18・スレッド ca28a13f「別ウィンドウ開いてスクロールで全員見えるように」）
        // 人事情報の押せる札（hi__card）と同じ見た目にする。共通の釦の寸法は札の座標の組みに合わない（大きく流れて重なった）
        var more = Card("hrMoreStaff", () => OpenAllStaff(keys, deptKey, section, members, extra, others), x, otherY - 4f, 120, 24);
        more.text = L.F("ほか{0}人 ›", Units.Count(others));
        more.AddToClassList("hi__more-staff");
        _content.Add(more);
    }

    // 課の全員の窓。名前のある課員の行は押すと人の紙が開き、ほかの人は名前と役職だけ（個人は Core に無いので、名前は遊びの種から作る）。
    // 千人を超える課があるので、見えている行だけを作る ListView にする
    private void OpenAllStaff(List<string> keys, string deptKey, string section, string[] members, string extra, int others)
    {
        // 名前のある人（札の課員と、課員の札とは別に出す名前のある社員）を先に並べる
        var named = new string[members.Length + (extra != null ? 1 : 0)];
        members.CopyTo(named, 0);
        if (extra != null) named[members.Length] = extra;
        Parts.Window window = null;
        window = Parts.MakeWindow((section == null ? L.F("部員（{0}人）", Units.Count(named.Length + others)) : L.F("{0}の課員（{1}人）", section, Units.Count(named.Length + others))), () => window.Overlay.RemoveFromHierarchy());
        var count = named.Length + others;
        var list = new ListView
        {
            itemsSource = new int[count],
            fixedItemHeight = 28f,
            selectionType = SelectionType.Single,
            makeItem = () =>
            {
                var label = new Label();
                label.AddToClassList("hi__all-staff-row");
                return label;
            },
            bindItem = (element, i) =>
            {
                var label = (Label)element;
                label.text = i < named.Length
                    ? PersonRoster.NameOf(named[i]) + "　" + (named[i] == extra ? L.T("主任専門員") : L.T("課員")) + " ›"
                    : L.F("{0}　課員", StaffNames.Name(GameRun.MasterSeed, deptKey, section, i));
                label.EnableInClassList("hi__all-staff-row--named", i < named.Length);
            },
        };
        list.AddToClassList("hi__all-staff");
        list.selectionChanged += _ =>
        {
            var i = list.selectedIndex;
            list.ClearSelection();
            if (i < 0 || i >= named.Length) return;
            var index = keys.IndexOf(named[i]);
            if (index < 0) return;
            window.Overlay.RemoveFromHierarchy();
            OpenPerson(keys, index);
        };
        window.Body.Add(list);
        _root.Add(window.Overlay);
    }

    private void AddStaffCard(List<string> keys, string key, float x, float y)
    {
        var index = keys.Count;
        keys.Add(key);
        var card = Card("hrMember-" + key, () => OpenPerson(keys, index), x, y, StaffCardWidth, StaffCardHeight);
        PersonSheet.AddFace(card, key, 1f, 0f, 32f);
        var surname = Surname(PersonRoster.Find(key).Name);
        // 3 字以上の姓は字間を詰めて札の内側（34px）に収める（ur68 の秘書室で『大久保』が札からはみ出した）
        AddAt(card, Text(surname, surname.Length >= 3 ? "hi__text--center hi__text--tight" : "hi__text--center"), 0f, 32f, StaffCardWidth - 2f, 17f);
        _content.Add(card);
    }

    // 日本語でない長い名前は、字間を詰めて役職・人数まで札（146px）に収める
    private static string TightIfLong(string name) => !L.IsJapanese && name.Length > 14 ? "hi__text--tight" : string.Empty;

    private static string Surname(string name)
    {
        return name.Split(' ')[0];
    }

    private static string UnitTitle(int index)
    {
        var key = UnitKeys[index];
        if (key == "board") return L.T("取締役会　5人");
        if (key == "meeting") return L.T("経営会議　4人");
        var department = FindDepartment(key);
        return L.F("{0}　{1}人", department.Name, Units.Count(department.Headcount));
    }

    private static int UnitIndex(string key)
    {
        return Array.IndexOf(UnitKeys, key);
    }

    private static Department FindDepartment(string key)
    {
        foreach (var department in Departments)
            if (department.Key == key) return department;
        throw new InvalidOperationException("HrInfoView: 部署の鍵が無い: " + key);
    }

    private static string CardName(string key)
    {
        return "hrCard" + Capitalize(key);
    }

    private static string OrgName(string key)
    {
        return "hrOrg" + Capitalize(key);
    }

    private static string Capitalize(string key)
    {
        return char.ToUpperInvariant(key[0]) + key.Substring(1);
    }

    private static Button Card(string name, Action action, float x, float y, float width, float height)
    {
        var card = new Button(action);
        card.name = name;
        AddClasses(card, "hi__card");
        Place(card, x, y, width, height);
        return card;
    }

    private static Button TextButton(string label, Action action, string classNames)
    {
        var button = new Button(action) { text = label };
        AddClasses(button, "hi__card " + classNames);
        return button;
    }

    private static VisualElement Line(float x, float y, float width, float height)
    {
        var line = Box("hi__line");
        Place(line, x, y, width, height);
        line.pickingMode = PickingMode.Ignore;
        return line;
    }

    private static void AddAt(VisualElement parent, VisualElement child, float x, float y, float width, float height)
    {
        Place(child, x, y, width, height);
        child.pickingMode = PickingMode.Ignore;
        parent.Add(child);
    }

    private static void Put(VisualElement parent, VisualElement child, float x, float y, float width, float height)
    {
        Place(child, x, y, width, height);
        parent.Add(child);
    }

    private static void Place(VisualElement element, float x, float y, float width, float height)
    {
        element.style.left = x;
        element.style.top = y;
        element.style.width = width;
        element.style.height = height;
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        AddClasses(element, classNames);
        return element;
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value);
        AddClasses(label, "hi__label " + classNames);
        return label;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }
}
