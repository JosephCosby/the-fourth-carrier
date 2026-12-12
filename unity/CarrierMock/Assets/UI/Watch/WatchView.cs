using System;
using UnityEngine;
using UnityEngine.UIElements;

// 観戦制御の共通の帯（C17）。場所は president-office（室内の絵は後から実時間の 3D で入る）。
// 根拠: docs/showcase/fullgame-flow.md 表 112 行（観戦時の共通枠）・「終わり・観戦・返り咲き」・
// docs/ui/components/C17-spectate.md・C02-command-band.md（下部の進行帯）
// 進行の完了・停止条件の判定・復帰の可否は計算側が返す。ここは固定の状態を映し、押した要求を onRequest で渡す。
// onRequest の値: watch:run-quarter / watch:run-continuous / watch:stop / watch:speed:standard|fast /
// watch:stop-condition:newspaper|board:on|off / watch:reserve-return / watch:cancel-return / watch:end
public sealed class WatchView
{
    // 根拠: fullgame-flow.md H10（4年度 第4四半期の取締役会の次の期）。撮影用の固定値
    private const string CurrentPeriod = "5年度 第1四半期";

    private readonly Action<string> _onRequest;
    private readonly VisualElement _root;
    private readonly VisualElement _band;
    private VisualElement _endScrim;
    private bool _running;
    private bool _fast;
    private bool _stopNewspaper = true;
    private bool _stopBoard = true;
    private bool _reserved;
    // 根拠: C17「停止理由（停止時必須）」（原因の文言「観戦の始まりで停止」「手動で止めました」は根拠: なし・未裏取り。C17「手動で止める」の言い換え）
    private string _reason = L.T("観戦の始まりで止まりました");

    public VisualElement Root => _root;

    public WatchView(Action<string> onRequest)
    {
        _onRequest = onRequest;
        _root = Box("watch");
        ScreenTag.Mark(_root, 29, "観戦制御");
        _root.name = "watchView";
        var stylesheet = Resources.Load<StyleSheet>("Watch/Watch");
        if (stylesheet == null) Debug.LogWarning("WatchView: Watch.uss could not be loaded from Resources.");
        else _root.styleSheets.Add(stylesheet);

        // 根拠: ui-policy.md「本当に仕事をしている感覚にする」・docs/showcase/play-intent.md「絵の目標」（室内は実時間の 3D で後から入る）
        var room = Box("watch__room-slot");
        room.name = "room-slot--president-office";
        room.pickingMode = PickingMode.Ignore;
        _root.Add(room);

        // 根拠: ui-policy.md「操作の部品はその部屋の物として前面に置く」・docs/showcase/ui-policy.md 原則 4（操作は少なく）・tokens.md「木」「濃い深緑（下部帯の背景）」
        _band = Box("watch__band");
        _root.Add(_band);
        Render();
    }

    private void Render()
    {
        _band.Clear();
        _band.Add(BuildStatusRow());
        _band.Add(BuildControlRow());
    }

    // 根拠: C17「現在位置（年度・四半期、工程、観戦の進行状態）」・「観戦の表示」・「閲覧専用の案内」（C17「観戦中は操作できません」）
    // 根拠: C17「停止理由（停止時必須）」・「強制停止」（保存失敗・入力待ち・資格変更）・fullgame-flow.md 表 112 行の「速度」（標準・高速）
    private VisualElement BuildStatusRow()
    {
        var row = Box("watch__row watch__row--status");
        row.Add(Text(L.F("{0}・{1}", CurrentPeriod, (_running ? L.T("進行中") : L.T("停止中"))), "watch__period"));
        row.Add(Text(L.T("観戦中は操作できません"), "watch__note"));
        row.Add(Text(_running ? string.Empty : _reason, "watch__note"));
        row.Add(Text(L.T("必ず止まる：保存失敗・入力待ち・立場の変化"), "watch__note"));
        row.Add(Box("watch__spacer"));
        row.Add(Text(L.T("速度"), "watch__note"));
        row.Add(Choice(L.T("標準"), !_fast, () => SetSpeed(false)));
        row.Add(Choice(L.T("高速"), _fast, () => SetSpeed(true)));
        return row;
    }

    // 根拠: C17「進行操作（1期進める・連続で進める・停止要求）」・「操作名を省略しない（1期・連続・止める）」
    // 根拠: C17「停止条件」（初期は新聞の到着と取締役会・株主総会）・「役員復帰の予約」（資格がある間・予約と取消）・「観戦から抜ける入口（終える）」
    private VisualElement BuildControlRow()
    {
        var row = Box("watch__row watch__row--control");
        var primaryClass = _endScrim == null ? "watch__button--primary" : "watch__button--secondary";
        if (_running)
        {
            row.Add(Button(L.T("止める"), StopNow, primaryClass));
        }
        else
        {
            row.Add(Button(L.T("1四半期進める"), () => Run("watch:run-quarter"), "watch__button--secondary"));
            row.Add(Button(L.T("連続で進める"), () => Run("watch:run-continuous"), primaryClass));
        }
        row.Add(Text(L.T("停止条件"), "watch__note"));
        row.Add(Choice(L.T("新聞の到着"), _stopNewspaper, ToggleNewspaper));
        row.Add(Choice(L.T("取締役会・株主総会"), _stopBoard, ToggleBoard));
        row.Add(Box("watch__spacer"));
        // 根拠: C17「役員復帰の予約」（予約・取消・次期の提案前に復帰予定）。「次期の提案前」は Terms の表で「起案」→「提案」に当てる語をそのまま書いた
        var reserve = Button(string.Empty, ToggleReserve, "watch__button--stack watch__button--secondary");
        reserve.Add(Ignored(Text(_reserved ? L.T("復帰予約を取り消す") : L.T("役員復帰を予約"), "watch__button-title")));
        if (_reserved) reserve.Add(Ignored(Text(L.T("翌四半期の稟議の前に役員へ復帰予定"), "watch__button-sub")));
        row.Add(reserve);
        row.Add(Button(L.T("終える"), OpenEnd, "watch__button--text"));
        return row;
    }

    private void Run(string request)
    {
        _running = true;
        _onRequest?.Invoke(request);
        Render();
    }

    private void StopNow()
    {
        _running = false;
        _reason = L.T("手動で止めました");
        _onRequest?.Invoke("watch:stop");
        Render();
    }

    private void SetSpeed(bool fast)
    {
        _fast = fast;
        _onRequest?.Invoke(fast ? "watch:speed:fast" : "watch:speed:standard");
        Render();
    }

    private void ToggleNewspaper()
    {
        _stopNewspaper = !_stopNewspaper;
        _onRequest?.Invoke("watch:stop-condition:newspaper:" + OnOff(_stopNewspaper));
        Render();
    }

    private void ToggleBoard()
    {
        _stopBoard = !_stopBoard;
        _onRequest?.Invoke("watch:stop-condition:board:" + OnOff(_stopBoard));
        Render();
    }

    private void ToggleReserve()
    {
        _reserved = !_reserved;
        _onRequest?.Invoke(_reserved ? "watch:reserve-return" : "watch:cancel-return");
        Render();
    }

    // 根拠: C17「「終える」は確認後に最終業績録へ進む本人の区切り」・ui-policy.md 原則 3（×・やめる）・原則 5（戻せない決定だけ別窓）
    // 根拠: Scrim の幕は上端を場所の上（80）・下端を帯の上（104）に止め、帯を暗くしない（ui-policy.md 層 0）
    private void OpenEnd()
    {
        if (_endScrim != null) return;
        _endScrim = Box("watch__end-scrim");
        _root.Add(_endScrim);
        Render();
        Scrim.Apply(_endScrim, CloseEnd);
        var window = Box("watch__end-window");
        window.Add(PaperClose.Create(CloseEnd));
        window.Add(Text(L.T("観戦を終える"), "watch__end-head"));
        window.Add(Text(L.T("最終業績録へ進みます。"), "watch__end-text"));
        var actions = Box("watch__end-actions");
        actions.Add(Button(L.T("観戦に戻る"), CloseEnd, "watch__button--secondary"));
        actions.Add(Button(L.T("観戦を終える"), ConfirmEnd, "watch__button--primary"));
        window.Add(actions);
        _endScrim.Add(window);
    }

    private void CloseEnd()
    {
        _endScrim?.RemoveFromHierarchy();
        _endScrim = null;
        Render();
    }

    private void ConfirmEnd()
    {
        CloseEnd();
        _onRequest?.Invoke("watch:end");
    }

    private static string OnOff(bool value) => value ? "on" : "off";

    // 根拠: ui-policy.md 原則 1（選んだ物は✓・押せる物の縁）・play-intent.md「ボタンの強さは 3 段（主＝金／副＝藍の縁／その他＝文字だけ）」
    private static Button Choice(string label, bool selected, Action action)
    {
        return Button((selected ? "✓ " : string.Empty) + label, action,
            selected ? "watch__button--choice watch__button--sel" : "watch__button--choice");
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
        AddClasses(label, classNames);
        return label;
    }

    private static Button Button(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text };
        AddClasses(button, "watch__button " + classNames);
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
