using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 共通メニュー（保存・読込・設定・タイトルへ）。場所は president-office（暗幕を掛けた上に重ねる窓）。
// 根拠: docs/showcase/fullgame-flow.md 表 111 行（共通メニュー）・「セーブ・設定・メニュー」・
// docs/ui/components/C16-save-menu.md・C08-overlay-panel.md（一面・内容の置き換え）・docs/showcase/ui-policy.md 層 2・原則 3
// 中身は撮影用の固定値。保存・読込・タイトル・設定の反映は onRequest で呼び出し側へ渡す（ここでは何も書き換えない）。
public sealed class MenuView
{
    private enum Section { Save, Load, Settings, Title }

    private enum Confirm { None, Overwrite, Load }

    private sealed class Slot
    {
        public readonly string Name;
        public readonly bool Empty;
        public readonly string Date;
        public readonly string Period;
        public readonly string Stage;
        public readonly string Who;
        public readonly int Generation;

        public Slot(string name, bool empty, string date, string period, string stage, string who, int generation)
        {
            Name = name;
            Empty = empty;
            Date = date;
            Period = period;
            Stage = stage;
            Who = who;
            Generation = generation;
        }
    }

    // 根拠: なし（一通りの段・未裏取り）。枠の区分（手動・自動・創業時・空き）は C16「保存枠の表示」「種類」。
    // 「手動 1」の工程は fullgame-flow.md H10 の進路選択待ち（C01 の工程表）。日時・世代・期は撮影用の固定値。
    private static readonly Slot[] Slots =
    {
        new Slot(L.T("自動保存"), false, "11/01 09:12", L.T("5年度 第1四半期"), L.T("停止中"), L.T("観戦"), 12),
        new Slot(L.T("手動 1"), false, "10/31 22:40", L.T("4年度 第4四半期"), L.T("進路選択待ち"), L.T("取締役"), 7),
        new Slot(L.T("手動 2"), true, string.Empty, string.Empty, string.Empty, string.Empty, 0),
        new Slot(L.T("創業時保存"), false, "10/20 20:05", L.T("1年度 第1四半期"), L.T("初回本社"), L.T("社長"), 1),
    };

    // 根拠: C16「現在の状態」（会社名・資格・期・工程・未保存の有無）・fullgame-flow.md H10 本文（取締役の地位は維持）。撮影用の固定値
    private static string CompanyName => AppHeader.CompanyName;
    private const string CurrentPeriod = "5年度 第1四半期";
    private const string CurrentStage = "停止中";
    private const string CurrentWho = "観戦";
    private const string RemainingRole = "取締役";

    // 根拠: fullgame-flow.md「セーブ・設定・メニュー」（未保存の進行を失うことを確認）・C16「未保存の有無」。撮影状態は保存済み
    private static readonly bool UnsavedProgress = false;

    private readonly Action<string> _onRequest;
    private readonly VisualElement _root;
    private readonly VisualElement _window;
    private readonly List<Button> _navButtons = new List<Button>();
    private VisualElement _pane;
    private Section _section = Section.Save;
    private int _slot = -1;
    private Confirm _confirm = Confirm.None;

    // 根拠: 既定値。観戦停止条件の既定は C17「初期は新聞到着と取締役会・株主総会で止まる」。文字倍率・音量・消音・動きは撮影用（根拠: なし）
    private int _textScale = 100;
    private int _volume = Sfx.Volume;
    private bool _muted = Sfx.Muted;
    private bool _reduceMotion;
    private bool _stopNewspaper = true;
    private bool _stopBoard = true;

    public VisualElement Root => _root;

    // onClose: 紙の×・幕の外を押したとき（呼び出し側は Root を外す）。aboveSpectateBand: 観戦の帯の上に出すとき true（帯を暗くしない）
    public MenuView(Action onClose, Action<string> onRequest, bool aboveSpectateBand)
    {
        _onRequest = onRequest;
        _root = Box(aboveSpectateBand ? "menu menu--above-spectate-band" : "menu");
        ScreenTag.Mark(_root, 28, "共通メニュー");
        _root.name = "menuView";
        var stylesheet = Resources.Load<StyleSheet>("Menu/Menu");
        if (stylesheet == null) Debug.LogWarning("MenuView: Menu.uss could not be loaded from Resources.");
        else _root.styleSheets.Add(stylesheet);

        // 根拠: ui-policy.md「本当に仕事をしている感覚にする」（場所の絵は室内・実時間の 3D は後から入る）・docs/showcase/play-intent.md「絵の目標」
        var room = Box("menu__room-slot");
        room.name = "room-slot--president-office";
        room.pickingMode = PickingMode.Ignore;
        _root.Add(room);

        // 根拠: ui-policy.md 層 2（下の場所を幕で暗くし、幕の外を押せば閉じる・原則 3・8）・Common/Scrim.cs（幕の押下は付けた時に 1 回だけ登録する）
        var scrim = Box("menu__scrim");
        _root.Add(scrim);
        _root.RegisterCallback<AttachToPanelEvent>(_ => Scrim.Apply(scrim, onClose));

        // 根拠: tokens.md「浮いた面の影」（補助パネル・下へ8・ぼかし16 の段差を面の陰で代える）・ui-policy.md 原則 2
        scrim.Add(Ignored(Box("menu__plate")));

        _window = Box("menu__window");
        scrim.Add(_window);

        // 根拠: C08「見出し」「閉じる・戻る口」・ui-policy.md 原則 3（紙の右上の×・Esc は PaperClose が登録）
        var head = Box("menu__head");
        head.Add(Text(L.T("メニュー"), "menu__heading"));
        _window.Add(head);
        _window.Add(PaperClose.Create(onClose));

        // 根拠: C16「現在の状態」・C17「観戦の表示」（残る本人資格は詳細へ）・C01「保存状態」（✓ 保存済み／● 未保存）
        var status = Box("menu__status");
        status.Add(Text(L.F("{0}・観戦中（立場：{1}）", CompanyName, RemainingRole), "menu__status-line"));
        status.Add(Text(L.F("{0}・{1}・{2}", CurrentPeriod, CurrentStage, SaveStateText()), "menu__status-line"));
        _window.Add(status);
        _window.Add(Box("menu__divider"));

        // 根拠: C16「メニュー項目」（保存・読込・設定・タイトル。案内・通知履歴は C16 では必須だが発注に無いため置いていない）・fullgame-flow.md 表 111 行
        var body = Box("menu__body");
        var nav = Box("menu__nav-col");
        var labels = new[] { L.T("保存"), L.T("読み込み"), L.T("設定"), L.T("タイトルへ") };
        for (var i = 0; i < labels.Length; i++)
        {
            var section = (Section)i;
            var button = Button(labels[i], () => SelectSection(section), "menu__nav");
            _navButtons.Add(button);
            nav.Add(button);
        }
        body.Add(nav);
        _pane = Box("menu__pane");
        body.Add(_pane);
        _window.Add(body);

        // 根拠: C16 振る舞い「メニュー表示中は背後の業務操作を停止する。観戦連続進行はC17へ停止要求を渡す」
        _onRequest?.Invoke("menu:opened");
        Render();
    }

    private void Render()
    {
        for (var i = 0; i < _navButtons.Count; i++)
            _navButtons[i].EnableInClassList("menu__nav--sel", i == (int)_section);
        _pane.Clear();
        if (_section == Section.Settings) _pane.Add(BuildSettings());
        else if (_section == Section.Title) _pane.Add(BuildTitle());
        else if (_slot < 0) _pane.Add(BuildList());
        else if (_confirm == Confirm.None) _pane.Add(BuildDetail());
        else _pane.Add(BuildConfirm());
    }

    // 根拠: C16「一覧を開いた時点で保存や読込を実行しない。最初の枠を自動で確定しない」（項目を押しても行は選ばない）
    private void SelectSection(Section section)
    {
        _section = section;
        _slot = -1;
        _confirm = Confirm.None;
        Render();
    }

    private void SelectSlot(int index)
    {
        _slot = index;
        _confirm = Confirm.None;
        Render();
    }

    private void ReturnToList()
    {
        _slot = -1;
        _confirm = Confirm.None;
        Render();
    }

    private void BackToDetail()
    {
        _confirm = Confirm.None;
        Render();
    }

    private void ShowConfirm(Confirm confirm)
    {
        _confirm = confirm;
        Render();
    }

    private void Notify(string request)
    {
        _onRequest?.Invoke(request);
        Render();
    }

    private void Adjust(int delta)
    {
        _volume = Math.Max(0, Math.Min(100, _volume + delta));
        Sfx.Volume = _volume;
        Sfx.ApplyMusicVolume();
        Notify("setting:volume:" + _volume);
    }

    private void SetMusic(bool on)
    {
        Sfx.MusicOn = on;
        Sfx.ApplyMusicVolume();
        Notify("setting:music:" + OnOff(on));
    }

    private void SetMotion(bool reduce)
    {
        _reduceMotion = reduce;
        Notify("setting:reduce-motion:" + OnOff(reduce));
    }

    // 根拠: C16「保存枠一覧」（枠名・会社名・保存日時・年度・四半期・工程・資格または観戦・手動か自動か）
    private VisualElement BuildList()
    {
        var list = Box("menu__list");
        list.Add(Text(L.T("セーブデータ"), "menu__section-title"));
        for (var i = 0; i < Slots.Length; i++)
        {
            var slot = Slots[i];
            var index = i;
            var row = Button(string.Empty, () => SelectSlot(index), "menu__slot");
            var line = Box("menu__slot-line");
            line.Add(Ignored(Text(slot.Name, "menu__slot-name")));
            line.Add(Ignored(Box("menu__spacer")));
            line.Add(Ignored(Text(slot.Empty ? L.T("空き") : slot.Date, "menu__slot-date")));
            row.Add(line);
            if (!slot.Empty) row.Add(Ignored(Text(L.F("{0}・{1}", slot.Period, slot.Who), "menu__slot-info")));
            list.Add(row);
        }
        return list;
    }

    // 根拠: C16「選択枠の詳細」（保存世代・工程・資格・対応可否）・「空き枠は『この枠に保存』」・「既存枠は『この枠に上書き』から確認へ進む」
    // 根拠: C16「空き枠は『空き』と理由を表示」（空きの枠は読み込めない理由文は未裏取り）
    private VisualElement BuildDetail()
    {
        var slot = Slots[_slot];
        var page = Box("menu__detail");
        page.Add(Text(slot.Name, "menu__section-title"));
        if (slot.Empty)
        {
            page.Add(InfoRow(L.T("状態"), L.T("空き")));
        }
        else
        {
            page.Add(InfoRow(L.T("保存日時"), slot.Date));
            page.Add(InfoRow(L.T("年度・四半期"), slot.Period));
            page.Add(InfoRow(L.T("場面"), slot.Stage));
            page.Add(InfoRow(L.T("立場"), slot.Who));
            page.Add(InfoRow(L.T("保存回数"), slot.Generation.ToString()));
            if (_section == Section.Load) page.Add(InfoRow(L.T("読み込み"), L.T("できます")));
        }

        var actions = Box("menu__actions");
        if (_section == Section.Save)
        {
            if (slot.Empty)
                actions.Add(Button(L.T("ここに保存"), () => _onRequest?.Invoke("save:slot:" + _slot), "menu__button--primary"));
            else
                actions.Add(Button(L.T("ここに上書き"), () => ShowConfirm(Confirm.Overwrite), string.Empty));
        }
        else
        {
            var load = Button(L.T("このデータを読み込む"), () => ShowConfirm(Confirm.Load), "menu__button--primary");
            if (slot.Empty)
            {
                Ignored(load);
                load.AddToClassList("menu__button--disabled");
                page.Add(Text(L.T("空きは読み込めません"), "menu__reason"));
            }
            actions.Add(load);
        }
        actions.Add(Button(L.T("一覧へ戻る"), ReturnToList, string.Empty));
        page.Add(actions);
        return page;
    }

    // 根拠: C16「上書き確認には保存済みの会社・期・工程・日時と、今回保存する状態を並べる」「主操作は『上書きして保存』、副操作は『一覧へ戻る』」
    // 根拠: C16「読込前に保存先の会社・期・工程・資格を確認」「未保存の進行は失う範囲を必ず表示」「『保存してから読み込む』『保存せず読み込む』『戻る』」
    private VisualElement BuildConfirm()
    {
        var slot = Slots[_slot];
        var page = Box("menu__confirm");
        if (_confirm == Confirm.Overwrite)
        {
            page.Add(Text(L.T("セーブデータの上書き"), "menu__section-title"));
            var compare = Box("menu__compare");
            compare.Add(ComparePanel(L.T("保存済み"), slot.Date, L.F("{0}・{1}", slot.Period, slot.Stage), slot.Who));
            compare.Add(ComparePanel(L.T("今回保存する状態"), L.F("{0}・{1}", CurrentPeriod, CurrentStage), CurrentWho));
            page.Add(compare);
            var actions = Box("menu__actions");
            actions.Add(Button(L.T("上書きして保存"), () => _onRequest?.Invoke("overwrite:slot:" + _slot), "menu__button--primary"));
            actions.Add(Button(L.T("一覧へ戻る"), ReturnToList, string.Empty));
            page.Add(actions);
            return page;
        }

        page.Add(Text(L.T("セーブデータの読み込み"), "menu__section-title"));
        page.Add(InfoRow(L.T("会社・保存日時"), L.F("{0}・{1}", CompanyName, slot.Date)));
        page.Add(InfoRow(L.T("時期・場面"), L.F("{0}・{1}", slot.Period, slot.Stage)));
        page.Add(InfoRow(L.T("立場"), slot.Who));
        var column = Box("menu__column");
        if (UnsavedProgress)
        {
            page.Add(Text(L.T("未保存の分は消えます"), "menu__warning"));
            column.Add(Button(L.T("保存してから読み込む"), () => _onRequest?.Invoke("load-after-save:slot:" + _slot), "menu__button--stack menu__button--primary"));
            column.Add(Button(L.T("保存せず読み込む"), () => _onRequest?.Invoke("load-without-save:slot:" + _slot), "menu__button--stack menu__button--danger"));
            column.Add(Button(L.T("やめる"), BackToDetail, "menu__button--stack"));
        }
        else
        {
            column.Add(Button(L.T("読み込む"), () => _onRequest?.Invoke("load:slot:" + _slot), "menu__button--stack menu__button--primary"));
            column.Add(Button(L.T("やめる"), BackToDetail, "menu__button--stack"));
        }
        page.Add(column);
        return page;
    }

    // 根拠: C16「設定」（文字倍率100／125／150%・言語は対応候補から選ぶ・音は全体音量と消音・音量は数値と増減でも変えられる・動きを減らす・観戦停止条件はC17と同じ設定）
    // 根拠: fullgame-flow.md「セーブ・設定・メニュー」（同じ項目）
    private VisualElement BuildSettings()
    {
        var page = Box("menu__settings");

        var scale = Box("menu__controls");
        foreach (var value in new[] { 100, 125, 150 })
        {
            var size = value;
            scale.Add(Choice(size + "%", _textScale == size, () =>
            {
                _textScale = size;
                Notify("setting:text-scale:" + size);
            }));
        }
        page.Add(SettingRow(L.T("文字の大きさ"), scale));

        // 根拠: C16「言語は対応候補から選ぶ」（候補が 1 つの時の理由文は未裏取り）
        var language = Box("menu__controls");
        language.Add(Ignored(Button(L.T("✓ 日本語"), () => { }, "menu__choice menu__button--disabled")));
        language.Add(Text(L.T("日本語のみ"), "menu__reason"));
        page.Add(SettingRow(L.T("言語"), language));

        // 根拠: C16「音は全体音量、消音…を表示。音量は数値と増減操作でも変更できる」（10 刻み・既定 70 は撮影用の固定値・根拠: なし）
        var sound = Box("menu__controls");
        sound.Add(Button(Delta.Minus, () => Adjust(-10), "menu__step"));
        sound.Add(Text(_muted ? L.T("消音中") : _volume.ToString(), "menu__value"));
        sound.Add(Button(Delta.Plus, () => Adjust(10), "menu__step"));
        sound.Add(Choice(L.T("消音"), _muted, () =>
        {
            _muted = !_muted;
            Sfx.Muted = _muted;
            Sfx.ApplyMusicVolume();
            Notify("setting:mute:" + OnOff(_muted));
        }));
        page.Add(SettingRow(L.T("音量"), sound));

        // BGM だけを切れるようにする（XAG 105「音楽・効果音の音量を別々に」）。既定は入で小さめ（Sfx.MusicShare）
        var music = Box("menu__controls");
        music.Add(Choice(L.T("入"), Sfx.MusicOn, () => SetMusic(true)));
        music.Add(Choice(L.T("切"), !Sfx.MusicOn, () => SetMusic(false)));
        page.Add(SettingRow("BGM", music));

        // 根拠: C16「動きを減らす設定では移動・揺れ・点滅を省き、処理状態は文字で残す」（fullgame-flow.md の設定の項目）
        var motion = Box("menu__controls");
        motion.Add(Choice(L.T("入"), _reduceMotion, () => SetMotion(true)));
        motion.Add(Choice(L.T("切"), !_reduceMotion, () => SetMotion(false)));
        page.Add(SettingRow(L.T("動きを減らす"), motion));

        // 根拠: C16「観戦停止条件はC17と同じ設定を編集する」・C17「初期は新聞到着と取締役会・株主総会で止まる」（この View は帯と別の複製を持つ。報告に記す）
        var stops = Box("menu__controls");
        stops.Add(Choice(L.T("新聞の到着"), _stopNewspaper, () =>
        {
            _stopNewspaper = !_stopNewspaper;
            Notify("setting:stop-newspaper:" + OnOff(_stopNewspaper));
        }));
        stops.Add(Choice(L.T("取締役会・株主総会"), _stopBoard, () =>
        {
            _stopBoard = !_stopBoard;
            Notify("setting:stop-board:" + OnOff(_stopBoard));
        }));
        page.Add(SettingRow(L.T("停止条件"), stops));

        // 根拠: C17「停止条件」の強制停止（保存失敗・処理失敗・実行確認待ち／本人の入力待ち・進路選択・資格変更）・C16「強制停止条件は解除できない」
        page.Add(Text(L.T("必ず止まる：保存失敗・入力待ち・立場の変化"), "menu__note"));
        return page;
    }

    // 根拠: C16「タイトルへ戻る際も未保存なら保存・破棄・取消を確認する」・fullgame-flow.md 表 86 行（タイトルへの入口）
    private VisualElement BuildTitle()
    {
        var page = Box("menu__title-page");
        page.Add(Text(SaveStateText(), "menu__status-line"));
        if (UnsavedProgress)
        {
            page.Add(Button(L.T("保存してから戻る"), () => Notify("title:save-then-go"), "menu__button--stack menu__button--primary"));
            page.Add(Button(L.T("保存せず戻る"), () => Notify("title:discard-then-go"), "menu__button--stack menu__button--danger"));
            page.Add(Button(L.T("やめる"), () => SelectSection(Section.Save), "menu__button--stack"));
        }
        else
        {
            page.Add(Button(L.T("タイトルへ戻る"), () => Notify("title:go"), "menu__button--stack menu__button--primary"));
        }
        return page;
    }

    private static string SaveStateText() => UnsavedProgress ? L.T("● 未保存") : L.T("✓ 保存済み");

    private static string OnOff(bool value) => value ? "on" : "off";

    // 根拠: C08「押せる物の見た目」（選んだ物は✓・藍の太い縁）・ui-policy.md 原則 1・play-intent.md「押せる物は藍か金の縁」
    private static Button Choice(string label, bool selected, Action action)
    {
        return Button((selected ? "✓ " : string.Empty) + label, action,
            selected ? "menu__choice menu__choice--sel" : "menu__choice");
    }

    private static VisualElement SettingRow(string label, VisualElement controls)
    {
        var row = Box("menu__row");
        row.Add(Text(label, "menu__row-label"));
        row.Add(controls);
        return row;
    }

    private static VisualElement InfoRow(string label, string value)
    {
        var row = Box("menu__info-row");
        row.Add(Text(label, "menu__info-label"));
        row.Add(Text(value, "menu__info-value"));
        return row;
    }

    private static VisualElement ComparePanel(string title, params string[] lines)
    {
        var panel = Box("menu__compare-panel");
        panel.Add(Text(title, "menu__compare-title"));
        foreach (var line in lines) panel.Add(Text(line, "menu__compare-line"));
        return panel;
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        AddClasses(element, classNames);
        return element;
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value) { pickingMode = PickingMode.Ignore };
        AddClasses(label, "menu__label " + classNames);
        return label;
    }

    private static Button Button(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text };
        AddClasses(button, "menu__button " + classNames);
        return button;
    }

    private static T Ignored<T>(T element) where T : VisualElement
    {
        element.pickingMode = PickingMode.Ignore;
        return element;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }
}
