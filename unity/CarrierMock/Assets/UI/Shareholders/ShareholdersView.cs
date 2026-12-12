using System;
using UnityEngine;
using UnityEngine.UIElements;

// 所定日の株主総会の見本（docs/ui/README.md 画面一覧 S22）。部屋の id は hall。
// 固定データだけで動く。決議は見るだけで、プレイヤーは押して決めない（ui-policy.md 原則 10）。
public sealed class ShareholdersView
{
    // 上の帯の高さは AppHeader.BuildSpecial（36px）に合わせる
    private const float BandTop = 36f;
    private const float BandBottom = 492f;
    private const float CardLeft = 54f;
    private const float CardTop = 60f;
    private const float CardWidth = 164f;
    private const float CardHeight = 176f;
    private const float CardStep = 172f;
    private const float PortraitSize = 116f;
    private const float DeskTop = 262f;
    private const float AgendaTop = 284f;

    // 根拠: fullgame-flow.md 行き来の全体図（152 行）・HrInfoView.cs の取締役会（同じ 5 人・同じ並び）
    private static readonly string[] Directors = { "kuze", "asakura", "mizuno", "enomoto", "aihara" };

    private sealed class Holder
    {
        public readonly string Name;
        public readonly string Share;
        public readonly bool Against;

        public Holder(string name, string share, bool against)
        {
            Name = name;
            Share = share;
            Against = against;
        }
    }

    // 根拠: 持ち主の名は characters.md（蒼穹キャピタル 62 行・主要株主の側 64 行・榎本 茜の株 47 行）。持分の数字と票は一通りの段の見本（根拠: なし（一通りの段・未裏取り））
    private static readonly Holder[] Holders =
    {
        new Holder(L.T("蒼穹キャピタル（投資会社・主要株主）"), "62%", false),
        new Holder(L.T("朝倉 透（代表取締役社長・創業者）"), "28%", false),
        new Holder(L.T("榎本 茜（取締役・共同創業）"), "10%", false),
    };

    private readonly VisualElement _root;
    private readonly Action _onBack;

    public VisualElement Root => _root;

    public ShareholdersView(Action onBack)
    {
        _onBack = onBack;
        _root = Box("shareholders");
        ScreenTag.Mark(_root, 18, "株主総会");
        _root.name = "shareholdersView";
        var stylesheet = Resources.Load<StyleSheet>("Shareholders/Shareholders");
        if (stylesheet == null)
            Debug.LogWarning("ShareholdersView: Shareholders.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);
        PersonSheet.AttachStyle(_root);

        // 根拠: ui-policy.md「このゲームでの決まり」（本当に仕事をしている感覚にする・行く場所には室内の絵を置く）。ここに実時間の 3D の部屋が入る（今は暗い単色の仮）
        var room = Box("shareholders__room-slot");
        room.name = "room-slot--hall";
        room.pickingMode = PickingMode.Ignore;
        Put(_root, room, 0f, 0f, 960f, 540f);

        // 根拠: docs/ui/README.md 画面一覧 S22（部品 C01・C11）。日程は未定（fullgame-flow.md 220 行）なので期と日付は出さず、戻りは「← 本社」
        _root.Add(AppHeader.BuildSpecial("hq", L.T("← 本社"), _onBack, L.T("株主総会"), string.Empty));

        // 根拠: ui-policy.md「このゲームでの決まり」（操作の部品はその部屋の物として前面に置く・議長の机）
        var desk = Box("shareholders__desk");
        desk.pickingMode = PickingMode.Ignore;
        Put(_root, desk, 24f, DeskTop, 912f, 484f - DeskTop);

        BuildDirectors();
        BuildAgenda();
        BuildBoard();
        BuildFooter();
    }

    private void BuildDirectors()
    {
        for (var index = 0; index < Directors.Length; index++)
        {
            var key = Directors[index];
            var position = index;
            var person = PersonRoster.Find(key);
            var x = CardLeft + index * CardStep;
            // 根拠: fullgame-flow.md 画面一覧 101 行（取締役の選任・再任）・docs/ui/README.md 画面一覧 S22（部品 C06 人物の顔）
            _root.Add(Plate(x, CardTop, CardWidth, CardHeight));
            var card = Press(() => OpenPerson(position), "shareholders__press", x, CardTop, CardWidth, CardHeight, string.Empty);
            // 根拠: ui-policy.md「このゲームでの決まり」（人の絵は 2D・3D の場面に重ねる）。絵は PersonSheet.AddSketch の 2D の絵
            var portrait = Box("shareholders__portrait");
            portrait.pickingMode = PickingMode.Ignore;
            Put(card, portrait, (CardWidth - PortraitSize) / 2f, 4f, PortraitSize, PortraitSize);
            PersonSheet.AddSketch(portrait, key, 0f, 8f, PortraitSize);
            // 根拠: PersonRoster.cs の名簿（人名と役職は名簿の値をそのまま出す）
            card.Add(Text(person.Post, "shareholders__label shareholders__label--muted shareholders__label--center", 8f, 122f, 148f, 16f));
            card.Add(Text(person.Name, "shareholders__label shareholders__label--name shareholders__label--center", 8f, 140f, 148f, 22f));
            _root.Add(card);
        }
    }

    private void BuildAgenda()
    {
        // 根拠: docs/ui/README.md 画面一覧 S22（部品 C04 書類の紙）・ui-policy.md 原則 2（机の上の紙を押すと開く）
        _root.Add(Plate(56f, AgendaTop, 480f, 150f));
        var agenda = Press(OpenAgenda, "shareholders__press", 56f, AgendaTop, 480f, 150f, string.Empty);
        // 根拠: fullgame-flow.md 画面一覧 101 行（取締役の選任・再任等・持分による決議）。議題は再任の 1 件だけ（「等」の中身は設計に無い）
        agenda.Add(Text(L.T("議題 1"), "shareholders__label shareholders__label--muted", 20f, 14f, 120f, 16f));
        agenda.Add(Text(L.T("取締役の再任（5人）"), "shareholders__label shareholders__label--title", 20f, 34f, 440f, 26f));
        // 根拠: HrInfoView.cs の取締役会（5 人）・fullgame-flow.md 画面一覧 101 行（持分で決める）
        agenda.Add(Text(L.T("持分で決める議題。対象は上の5人。"), "shareholders__label", 20f, 70f, 340f, 20f));
        // 根拠: なし（一通りの段・未裏取り）。結果の「可決」は見本の固定値。可決の基準（持分の過半数か）は設計に無い
        agenda.Add(Text(L.T("可決"), "shareholders__stamp", 372f, 40f, 84f, 84f));
        _root.Add(agenda);
    }

    private void BuildBoard()
    {
        // 根拠: fullgame-flow.md 行き来の全体図（152 行）「所定日の株主総会 ─ 資格・役員構成を更新」・PersonRoster.cs（社外 2 人は kuze・aihara の役職）
        var board = Box("shareholders__board");
        board.pickingMode = PickingMode.Ignore;
        Put(_root, board, 560f, AgendaTop, 344f, 150f);
        board.Add(Text(L.T("役員の顔ぶれ（更新後）"), "shareholders__label shareholders__label--muted", 20f, 14f, 300f, 16f));
        board.Add(Text(L.T("取締役5人"), "shareholders__label shareholders__label--name", 20f, 40f, 300f, 24f));
        board.Add(Text(L.T("うち社外2人"), "shareholders__label", 20f, 72f, 300f, 20f));
        board.Add(Text(L.T("資格は更新済み"), "shareholders__label", 20f, 98f, 300f, 20f));
    }

    private void BuildFooter()
    {
        var footer = Box("shareholders__footer");
        footer.pickingMode = PickingMode.Ignore;
        Put(_root, footer, 0f, BandBottom, 960f, 48f);
        // 根拠: docs/ui/README.md 画面一覧 S22（部品 C02 下部の進行帯）・ui-policy.md 層 0（案内の一言は本社の外では社長）。決めることが無いので主の操作は置かない（原則 4）
        var line = President.Line(L.T("株主の持分で決まった。"));
        line.style.left = 12f;
        line.style.top = 0f;
        footer.Add(line);
    }

    private void OpenPerson(int index)
    {
        // 根拠: ui-policy.md「このゲームでの決まり」（人の情報は人事情報の人の紙と同じ部品で出す）・docs/ui/screens/S19-hr-info.md（人の紙）
        PersonSheet.Open(_root, Directors, index, scrimTop: BandTop, scrimBottom: BandBottom);
    }

    private void OpenAgenda()
    {
        var scrim = Box("shareholders__scrim");
        Put(_root, scrim, 0f, BandTop, 960f, BandBottom - BandTop);
        var plate = Plate(150f, 99f, 660f, 330f);
        _root.Add(plate);
        var sheet = Box("shareholders__detail");
        Put(_root, sheet, 150f, 99f, 660f, 330f);

        Action close = () =>
        {
            scrim.RemoveFromHierarchy();
            plate.RemoveFromHierarchy();
            sheet.RemoveFromHierarchy();
        };
        // 根拠: ui-policy.md 原則 3（閉じるは紙の右上の × に統一・Esc は補助）・「全画面の型」1（層 2 は共通の幕で暗くし、幕を押せば戻る）
        sheet.Add(PaperClose.Create(close));
        Scrim.Apply(scrim, close);

        // 根拠: fullgame-flow.md 画面一覧 101 行（持分による決議）・characters.md（持ち主の名）。数字は一通りの段の見本（根拠: なし（一通りの段・未裏取り））
        sheet.Add(Text(L.T("持分の内訳"), "shareholders__label shareholders__label--title", 24f, 22f, 500f, 26f));
        sheet.Add(Text(L.T("持ち主"), "shareholders__label shareholders__label--muted", 24f, 64f, 330f, 16f));
        sheet.Add(Text(L.T("持分"), "shareholders__label shareholders__label--muted", 370f, 64f, 60f, 16f));
        sheet.Add(Text(L.T("票"), "shareholders__label shareholders__label--muted", 450f, 64f, 60f, 16f));
        Put(sheet, Box("shareholders__rule"), 24f, 84f, 500f, 1f);
        for (var i = 0; i < Holders.Length; i++)
        {
            var holder = Holders[i];
            var y = 92f + 28f * i;
            sheet.Add(Text(holder.Name, "shareholders__label", 24f, y, 336f, 22f));
            sheet.Add(Text(holder.Share, "shareholders__label", 370f, y, 60f, 22f));
            var vote = holder.Against ? L.T("反対") : L.T("賛成");
            var voteClass = holder.Against
                ? "shareholders__label shareholders__label--against"
                : "shareholders__label shareholders__label--name";
            sheet.Add(Text(vote, voteClass, 450f, y, 60f, 22f));
        }
        Put(sheet, Box("shareholders__rule"), 24f, 206f, 500f, 1f);
        // 根拠: なし（一通りの段・未裏取り）。合計は見本の固定値で、画面内では計算しない
        sheet.Add(Text(L.T("合計 100%　賛成 90%・反対 10%"), "shareholders__label shareholders__label--name", 24f, 214f, 500f, 22f));
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        AddClasses(element, classNames);
        return element;
    }

    private static Label Text(string value, string classNames, float x, float y, float width, float height)
    {
        var label = new Label(value);
        AddClasses(label, classNames);
        label.pickingMode = PickingMode.Ignore;
        Place(label, x, y, width, height);
        return label;
    }

    private static Button Press(Action action, string classNames, float x, float y, float width, float height, string text)
    {
        var button = new Button(action) { text = text };
        AddClasses(button, classNames);
        Place(button, x, y, width, height);
        return button;
    }

    private static VisualElement Plate(float x, float y, float width, float height)
    {
        var plate = Box("shareholders__plate");
        plate.pickingMode = PickingMode.Ignore;
        Place(plate, x + 3f, y + 4f, width, height);
        return plate;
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

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }
}
