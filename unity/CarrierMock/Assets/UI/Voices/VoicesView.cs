using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 根拠: docs/ui/README.md 画面一覧 S18「社員の声・全件と詳細」（使う部品 C01・C03・C06・C07・C11。C02 の下の帯は置かない）
public sealed class VoicesView
{
    // 根拠: docs/ui/tokens.md「操作領域と画面幅」（頻繁に押す操作は 44 以上）
    private const float RowLeft = 28f;
    private const float RowWidth = 904f;
    private const float RowTop = 158f;
    private const float RowStep = 46f;
    private const float RowHeight = 44f;

    // 根拠: docs/ui/screens/S04-office.md §6「声 7 件」の表（番号・階・部署・人物・役職・発言・種類・強さ・放置期間・拾った部署・起案状況・議題登録）
    // 根拠: docs/ui/screens/S19-hr-info.md「草案から変えた所」（社内の声の 7 人は課員の人の表に入れる。人物の鍵は PersonRoster.KeyOfVoice）
    private static readonly VoiceRow[] Voices =
    {
        new VoiceRow("01", L.T("6階・秘書室"), L.T("社員"), L.T("現場の話も聞いてほしい"), L.T("要望"), L.T("弱"), 0, null, false, false),
        new VoiceRow("02", L.T("5階・営業企画部"), L.T("社員"), L.T("調査に出る時間がほしい"), L.T("要望"), L.T("中"), 0, L.T("営業企画部"), true, true),
        new VoiceRow("03", L.T("4階・財務部"), L.T("社員"), L.T("月末、申請が一度に来すぎる…"), L.T("不満"), L.T("中"), 1, null, false, false),
        new VoiceRow("04", L.T("3階・ネットワーク部"), L.T("保守担当"), L.T("夜間保守がずっと続いてる"), L.T("不満"), L.T("強"), 3, null, false, true),
        new VoiceRow("05", L.T("3階・監視室"), L.T("監視担当"), L.T("監視の交代要員が足りない"), L.T("不満"), L.T("中"), 2, null, false, false),
        new VoiceRow("06", L.T("2階・営業部"), L.T("販売支援担当"), L.T("新しい端末の研修をやってほしい"), L.T("要望"), L.T("中"), 0, L.T("営業部"), true, true),
        new VoiceRow("07", L.T("1階・ショップ"), L.T("案内担当"), L.T("案内の看板、もう一枚ほしいな"), L.T("要望"), L.T("弱"), 1, null, false, false),
    };

    private readonly VisualElement _root;
    private readonly string[] _keys = new string[Voices.Length];
    private readonly Dictionary<string, string[]> _notes = new Dictionary<string, string[]>();

    public VisualElement Root => _root;

    public VoicesView(Action returnToOffice)
    {
        _root = Box("voices");
        ScreenTag.Mark(_root, 10, "社員の声・全件／詳細");
        _root.name = "voicesView";
        var stylesheet = Resources.Load<StyleSheet>("Voices/Voices");
        if (stylesheet == null)
            Debug.LogWarning("VoicesView: Voices.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);

        // 根拠: docs/showcase/ui-policy.md 50（行く場所には室内の絵を置く。ここへ実時間の 3D の部屋が入る）
        var room = Box("voices__room-slot");
        room.name = "room-slot--archive";
        room.pickingMode = PickingMode.Ignore;
        _root.Add(room);
        // 根拠: docs/ui/README.md 部品 C01（上の帯）・docs/showcase/ui-policy.md 原則 9（期中の行き先は上の帯。社内は第二帯）
        _root.Add(AppHeader.Build("hq", "office"));
        // 根拠: docs/showcase/ui-policy.md 原則 2（書類は机の上の紙として扱う。一覧はこの紙の上に置く）
        AddAt(_root, Box("voices__sheet"), 16f, 88f, 928f, 396f);

        // 根拠: docs/ui/screens/S04-office.md §7（S18 の戻り先は元の拠点・階・声）・docs/ui/README.md 部品 C11（参照元へ戻る）
        var back = Card("voicesBack", () => returnToOffice?.Invoke(), 28f, 96f, 128f, 32f);
        back.AddToClassList("voices__card--back");
        back.text = L.T("← 社内の風景");
        _root.Add(back);
        // 根拠: docs/ui/screens/S04-office.md §3 C07（選択拠点の全件数・表示件数）・§6 声 7 件
        AddAt(_root, Text(L.F("社員の声　全{0}件", Voices.Length), "voices__heading"), 172f, 96f, 400f, 32f);
        // 根拠: docs/ui/screens/S04-office.md §3 C07（声番号・階・部署・人物・種類・強さ・放置期間の項目）
        AddAt(_root, Text(L.T("番号"), "voices__label voices__label--sub"), 40f, 132f, 40f, 16f);
        AddAt(_root, Text(L.T("階・部署・人物"), "voices__label voices__label--sub"), 56f, 132f, 150f, 16f);
        AddAt(_root, Text(L.T("種類・強さ"), "voices__label voices__label--sub"), 628f, 132f, 96f, 16f);
        AddAt(_root, Text(L.T("放置期間"), "voices__label voices__label--sub"), 730f, 132f, 80f, 16f);
        // 根拠: docs/ui/tokens.md 色（罫線 #DACBAD）
        AddAt(_root, Box("voices__rule"), 28f, 152f, 904f, 1f);

        for (var i = 0; i < Voices.Length; i++)
        {
            // 根拠: docs/ui/screens/S04-office.md §4（表示順は上階から下階、同じ階では声番号順）
            _keys[i] = PersonRoster.KeyOfVoice(Voices[i].No);
            // 根拠: docs/ui/screens/S04-office.md §3 C06（発言全文・発言期・声番号）・§6（発言期は全件 7 年度 第 1 四半期）
            // ponytail: 放置期間・拾った部署・議題は一覧だけに出す（人の紙の「この場面で」は 2 行まで・PersonSheet の上限。3 行以上にするなら PersonSheet の拡張）
            _notes[_keys[i]] = new[]
            {
                L.F("声 {0}「{1}」", Voices[i].No, Voices[i].Quote),
                L.F("{0}・{1}・{2}", AppHeader.Period, Voices[i].Kind, Voices[i].Strength),
            };
            _root.Add(VoiceCard(i, RowTop + RowStep * i));
        }
    }

    private VisualElement VoiceCard(int index, float y)
    {
        var voice = Voices[index];
        var person = PersonRoster.Find(_keys[index]);
        var card = Card("voicesRow-" + voice.No, () => OpenVoice(index), RowLeft, y, RowWidth, RowHeight);
        // 根拠: なし（一通りの段・未裏取り）。行は 2 段（1 段目 番号・階・人物・強さ・期間、2 段目 発言・拾った部署と議題）
        // 根拠: docs/ui/screens/S04-office.md §6 声 7 件の表（番号・階・部署・人物・役職）
        AddAt(card, Text(voice.No, "voices__label voices__label--bold"), 12f, 3f, 40f, 18f);
        AddAt(card, Text(voice.Place, "voices__label"), 56f, 3f, 150f, 18f);
        AddAt(card, Text(L.F("{0}・{1}", person.Name, voice.Job), "voices__label"), 212f, 3f, 200f, 18f);
        // 根拠: docs/ui/screens/S04-office.md §4「要望／不満」「弱／中／強」を文字で示す
        AddAt(card, Text(L.F("{0}・{1}", voice.Kind, voice.Strength), "voices__label"), 628f, 3f, 96f, 18f);
        // 根拠: docs/ui/screens/S04-office.md §4 放置期間（閲覧で放置期間をリセットしない）
        AddAt(card, Text(L.F("{0}四半期", voice.Periods), "voices__label"), 730f, 3f, 60f, 18f);
        // 根拠: docs/ui/screens/S04-office.md §3 C07（発言の要約）・§6（発言全文）。見本の声は短いので、要約は発言と同じ文にする（要約の文は作らない）
        AddAt(card, Text("「" + voice.Quote + "」", "voices__label"), 56f, 23f, 540f, 18f);
        // 根拠: docs/ui/screens/S04-office.md §3 C07（拾った部署・起案状況・議題登録状況）・§4（議題への登録は印を使わない）・§6（議題登録済みは 02・04・06）
        AddAt(card, Text(StatusText(voice), "voices__label voices__label--sub"), 612f, 23f, 280f, 18f);
        return card;
    }

    private static string StatusText(VoiceRow voice)
    {
        var picked = voice.PickedBy == null ? L.T("拾った部署：なし") : voice.PickedBy + (voice.Drafting ? L.T("が起案中") : string.Empty);
        return voice.OnAgenda ? L.F("{0}・議題に登録済み", picked) : picked;
    }

    private void OpenVoice(int index)
    {
        // 根拠: docs/showcase/ui-policy.md 54（人の情報は人の紙と同じ部品で出し、その画面の話は「この場面で」に足す）
        // 根拠: docs/ui/screens/S19-hr-info.md「ほかの画面からの入口」（社内の声の人物の顔から人の紙を開く。前後の矢印は社内の声の 7 人で移る）
        PersonSheet.Open(_root, _keys, index, null, _notes);
    }

    private sealed class VoiceRow
    {
        public readonly string No;
        public readonly string Place;
        public readonly string Job;
        public readonly string Quote;
        public readonly string Kind;
        public readonly string Strength;
        public readonly int Periods;
        public readonly string PickedBy;
        public readonly bool Drafting;
        public readonly bool OnAgenda;

        public VoiceRow(string no, string place, string job, string quote, string kind, string strength, int periods, string pickedBy, bool drafting, bool onAgenda)
        {
            No = no;
            Place = place;
            Job = job;
            Quote = quote;
            Kind = kind;
            Strength = strength;
            Periods = periods;
            PickedBy = pickedBy;
            Drafting = drafting;
            OnAgenda = onAgenda;
        }
    }

    private static Button Card(string name, Action action, float x, float y, float width, float height)
    {
        var card = new Button(action);
        card.name = name;
        AddClasses(card, "voices__card");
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
