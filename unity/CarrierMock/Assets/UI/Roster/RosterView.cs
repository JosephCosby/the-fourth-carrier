using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 根拠: docs/ui/README.md 画面一覧 S19「人事情報・社員一覧と個人詳細」・docs/showcase/fullgame-flow.md 95 行（人物の正本を見る。直接の異動・採用の操作は置かない）
public sealed class RosterView
{
    // 根拠: docs/ui/tokens.md「操作領域と画面幅」（頻繁に押す操作は 44 以上・頁送りは 32 高・48 幅以上）
    // 根拠: なし（一通りの段・未裏取り）。3 列 × 6 行の 18 人を 1 頁とする
    private const int PerPage = 18;
    private const int RowsPerColumn = 6;
    private const float ColumnLeft = 32f;
    private const float ColumnStep = 300f;
    private const float ColumnWidth = 288f;
    private const float RowTop = 136f;
    private const float RowStep = 50f;
    private const float RowHeight = 44f;
    private const float PagerTop = 440f;
    private const float PagerHeight = 36f;
    private const float PagerWidth = 48f;
    private const float PrevLeft = 728f;
    private const float PageLabelLeft = 776f;
    private const float PageLabelWidth = 96f;
    private const float NextLeft = 872f;

    // 根拠: docs/ui/screens/S19-hr-info.md「人のデータ」（役員・部長・課長・室長・秘書の人の表）
    // 根拠: なし（一通りの段・未裏取り）。役職のある人を先に並べ、課員は BuildKeys の部署の順
    private static readonly string[] Leaders =
    {
        "asakura", "kuze", "mizuno", "enomoto", "aihara",
        "miura",
        "takase",
        "miyamoto", "mori", "sato",
        "nishimura", "kuroda", "aoki", "endo", "onishi", "yuzuki", "manabe",
        "hara", "ishii",
        "kobayashi",
        "tanabe",
        "seo",
    };

    private readonly VisualElement _root;
    private readonly string[] _keys;
    private readonly List<VisualElement> _pageElements = new List<VisualElement>();
    private int _page;

    public VisualElement Root => _root;

    public RosterView()
    {
        _keys = BuildKeys();
        _root = Box("roster");
        ScreenTag.Mark(_root, 12, "人事情報・全社員一覧／個人詳細");
        _root.name = "rosterView";
        var stylesheet = Resources.Load<StyleSheet>("Roster/Roster");
        if (stylesheet == null)
            Debug.LogWarning("RosterView: Roster.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);

        // 根拠: docs/showcase/ui-policy.md 50（行く場所には室内の絵を置く。ここへ実時間の 3D の部屋が入る）
        var room = Box("roster__room-slot");
        room.name = "room-slot--archive";
        room.pickingMode = PickingMode.Ignore;
        _root.Add(room);
        // 根拠: docs/ui/README.md 部品 C01（上の帯）・docs/showcase/ui-policy.md 原則 9（期中の行き先は上の帯。人事情報は第二帯）
        _root.Add(AppHeader.Build("hq", "hr"));
        // 根拠: docs/showcase/ui-policy.md 原則 2（書類は机の上の紙として扱う。名簿はこの紙の上に置く）
        AddAt(_root, Box("roster__sheet"), 16f, 88f, 928f, 396f);
        // 根拠: docs/ui/screens/S19-hr-info.md「人のデータ」（名・部署・役職・入社の年）。人数は名簿の人（PersonRoster）の数で、全社員 1,248 人との内訳は未裏取り
        AddAt(_root, Text(L.F("社員一覧　{0}人", _keys.Length), "roster__heading"), 28f, 96f, 400f, 32f);
        ShowPage(0);
    }

    private static string[] BuildKeys()
    {
        var keys = new List<string>(Leaders);
        // 根拠: PersonRoster.MembersOf（課員 56 人の名簿・ArtSource/people.json から生成。部署と課の順は MemberRoster.g.cs の並び）
        AddMembers(keys, "planning", null);
        AddMembers(keys, "sales", L.T("商品課"));
        AddMembers(keys, "sales", L.T("販売促進課"));
        AddMembers(keys, "network", L.T("地域課"));
        AddMembers(keys, "network", L.T("設備課"));
        AddMembers(keys, "network", L.T("工事課"));
        AddMembers(keys, "network", L.T("運用課"));
        AddMembers(keys, "support", L.T("地域課"));
        AddMembers(keys, "finance", null);
        AddMembers(keys, "general", null);
        AddMembers(keys, "legal", null);
        AddMembers(keys, "secretary", null);
        return keys.ToArray();
    }

    private static void AddMembers(List<string> keys, string dept, string section)
    {
        var members = PersonRoster.MembersOf(dept, section);
        if (members == null) throw new InvalidOperationException("RosterView: 課員の名簿が無い: " + dept + " " + section);
        keys.AddRange(members);
    }

    private void ShowPage(int page)
    {
        foreach (var element in _pageElements) element.RemoveFromHierarchy();
        _pageElements.Clear();
        _page = page;
        var first = page * PerPage;
        var last = Math.Min(_keys.Length, first + PerPage);
        for (var index = first; index < last; index++)
        {
            var slot = index - first;
            AddPersonCard(index, ColumnLeft + ColumnStep * (slot / RowsPerColumn), RowTop + RowStep * (slot % RowsPerColumn));
        }
        AddPager();
    }

    private void AddPersonCard(int index, float x, float y)
    {
        var person = PersonRoster.Find(_keys[index]);
        // 根拠: docs/ui/screens/S19-hr-info.md「人のデータ」（名前・部署・役職・入社の年の 4 項目）・docs/showcase/ui-policy.md 原則 1（押せる物は押せる見た目）
        var card = Card("rosterRow-" + person.Key, () => OpenPerson(index), x, y, ColumnWidth, RowHeight);
        // 根拠: なし（一通りの段・未裏取り）。1 行は 2 段（1 段目 名前と入社の年、2 段目 部署・役職）
        AddAt(card, Text(person.Name, "roster__label roster__label--name"), 12f, 4f, 180f, 18f);
        if (person.Joined != null)
            AddAt(card, Text(person.Joined, "roster__label roster__label--sub roster__label--right"), 192f, 5f, 84f, 16f);
        AddAt(card, Text(person.Post, "roster__label roster__label--sub"), 12f, 24f, 264f, 16f);
        _root.Add(card);
        _pageElements.Add(card);
    }

    private void OpenPerson(int index)
    {
        // 根拠: docs/showcase/ui-policy.md 54（人の情報は人の紙と同じ部品で出す）・docs/ui/screens/S19-hr-info.md「3 段目」（人の紙の中身と、紙の下の「‹」「›」で同じ並びの前後へ閉じずに移る）
        PersonSheet.Open(_root, _keys, index);
    }

    private void AddPager()
    {
        var pages = (_keys.Length + PerPage - 1) / PerPage;
        // 根拠: docs/ui/README.md「全画面共通の要件」（スクロールは上下の矢印ボタンでも行える。一覧の頁は矢印で送る）
        if (_page > 0)
            AddPagerButton("‹", PrevLeft, _page - 1);
        else
            AddPagerOff("‹", PrevLeft);
        // 根拠: なし（一通りの段・未裏取り）。頁の表示「1 / 5」
        var label = Text((_page + 1) + " / " + pages, "roster__label roster__label--center");
        AddAt(_root, label, PageLabelLeft, PagerTop, PageLabelWidth, PagerHeight);
        _pageElements.Add(label);
        if (_page < pages - 1)
            AddPagerButton("›", NextLeft, _page + 1);
        else
            AddPagerOff("›", NextLeft);
    }

    private void AddPagerButton(string label, float x, int target)
    {
        var button = Card("rosterPage-" + target, () => ShowPage(target), x, PagerTop, PagerWidth, PagerHeight);
        button.text = label;
        AddClasses(button, "roster__card--arrow");
        _root.Add(button);
        _pageElements.Add(button);
    }

    // 端の頁では押せない見た目（押せる縁を付けず、押しても何も起きない物を作らない）
    private void AddPagerOff(string label, float x)
    {
        var off = Box("roster__page--off");
        AddAt(_root, off, x, PagerTop, PagerWidth, PagerHeight);
        AddAt(off, Text(label, "roster__label roster__label--center roster__label--arrow"), 0f, 0f, PagerWidth, PagerHeight);
        _pageElements.Add(off);
    }

    private static Button Card(string name, Action action, float x, float y, float width, float height)
    {
        var card = new Button(action);
        card.name = name;
        AddClasses(card, "roster__card");
        Place(card, x, y, width, height);
        return card;
    }

    private static void AddAt(VisualElement parent, VisualElement child, float x, float y, float width, float height)
    {
        Place(child, x, y, width, height);
        child.pickingMode = PickingMode.Ignore;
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
        AddClasses(label, classNames);
        return label;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }
}
