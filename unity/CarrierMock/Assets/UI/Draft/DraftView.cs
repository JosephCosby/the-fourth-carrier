using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 役員の机（H11・画面一覧 S11）。固定の候補 3 つから 1 つを選び、手直し 1 札を選んで、上申するか見送るかを決める。
// 根拠: docs/showcase/fullgame-flow.md「### H11 役員の起案机」（画面構成・この見本の具体的状態・必須表示・返り咲きの欄）
// 根拠: docs/ui/README.md 画面一覧 S11（使う部品 C01・C02・C03・C04・C06・C08・C11・C12・C14）
// 根拠: docs/showcase/ui-policy.md 原則 3（閉じるは紙の右上の × 1 か所）・原則 4（主の操作は下の帯の右に 1 つ）
// 根拠: docs/showcase/play-intent.md「見た目の決まり」（金＝主の操作・藍＝押せる物・押せない物は縁なし）
// 入口: new DraftView(onClosed, onSubordinateCases)。onClosed は紙の右上の × で呼ぶ。onSubordinateCases は「部下の判断待ち」で呼ぶ。
public sealed class DraftView
{
    private sealed class Candidate
    {
        public readonly string Letter;
        public readonly string Title;
        public readonly string Basis;
        public readonly string Cost;
        public readonly string Outlook;
        public readonly bool CanAdjust;
        public readonly string AdjustedCost;
        public readonly string Deferred;

        public Candidate(string letter, string title, string basis, string cost, string outlook, bool canAdjust, string adjustedCost, string deferred)
        {
            Letter = letter;
            Title = title;
            Basis = basis;
            Cost = cost;
            Outlook = outlook;
            CanAdjust = canAdjust;
            AdjustedCost = adjustedCost;
            Deferred = deferred;
        }
    }

    // 根拠: fullgame-flow.md H11「中央：短い企画書3枚」・「この見本の具体的状態」（企画書 A は設備 600CU・主観見込み 品質＋2～5・混雑は実測／B は売却と更新の束・移行リスクを併記／C は開通時期を保証しない）
    // 根拠: なし（一通りの段・未裏取り）: B と C の費用・見込みの「未定」
    private static readonly Candidate[] Candidates =
    {
        new Candidate("A", L.T("霧浜の混雑を緩和する"), L.T("混雑は実測"), L.T("600万ドル"), L.T("品質+2〜5"), true, L.T("420万ドル"), L.T("180万ドル")),
        new Candidate("B", L.T("旧設備を整理する"), L.T("売却と更新のセット・移行リスクあり"), L.T("未定"), L.T("未定"), false, null, null),
        new Candidate("C", L.T("圏外の需要へ段階的に投資する"), L.T("開通の時期は保証しない"), L.T("未定"), L.T("未定"), false, null, null),
    };

    // 根拠: fullgame-flow.md H11「この見本の具体的状態」（［設備投資量］を［3割］［後に回して］・今回 420CU・後続候補 180CU）
    private const int KeepOriginal = 0;
    private const int ReduceAndDefer = 1;

    // 根拠: fullgame-flow.md H11「企画書」の後（予想経路は「関係部署合議→新社長」・合議は Terms.cs の置き換えで「相談」）
    private const string Approver = "相談 → 新しい社長";

    // 根拠: fullgame-flow.md H11「返り咲きの欄」（取締役の顔に短い発言を添える。発言の文は設計書の例文）
    // 根拠: なし（一通りの段・未裏取り）: 発言を付ける 2 人の取締役
    private static readonly string[] DirectorKeys = { "mizuno", "aihara" };
    private static readonly string[] DirectorSpeech = { L.T("もう1四半期、改善を見たい"), L.T("予算内で終えた点は評価する") };

    private readonly Action _onClosed;
    private readonly Action _onSubordinateCases;
    private readonly VisualElement _root;
    private readonly VisualElement _board;
    private readonly VisualElement _band;
    private readonly int[] _choices = { ReduceAndDefer, KeepOriginal, KeepOriginal };
    private int _selected;
    private bool _submitted;
    private bool _held;

    public VisualElement Root => _root;

    public DraftView(Action onClosed, Action onSubordinateCases)
    {
        _onClosed = onClosed;
        _onSubordinateCases = onSubordinateCases;
        _root = Box("draft");
        ScreenTag.Mark(_root, 8, "役員の起案机");
        _root.name = "draftView";
        var stylesheet = Resources.Load<StyleSheet>("Draft/Draft");
        if (stylesheet == null)
            Debug.LogWarning("DraftView: Draft.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);
        PersonSheet.AttachStyle(_root);
        var room = Box("draft__room-slot");
        room.name = "room-slot--president-office";
        room.pickingMode = PickingMode.Ignore;
        _root.Add(room);
        _root.Add(AppHeader.Build("hq", "proposals"));
        _board = Box("draft__board");
        _root.Add(_board);
        _band = Box("draft__band");
        _root.Add(_band);
        Render();
    }

    private bool Locked => _submitted || _held;

    private Candidate Current => Candidates[_selected];

    private int Choice => _choices[_selected];

    private void Render()
    {
        _board.Clear();
        _band.Clear();
        BuildBoard();
        BuildBand();
    }

    private void Select(int index)
    {
        if (Locked || index == _selected) return;
        _selected = index;
        Render();
    }

    private void Adjust(int choice)
    {
        if (Locked || !Current.CanAdjust) return;
        _choices[_selected] = choice;
        Render();
    }

    private void Submit()
    {
        if (Locked) return;
        _submitted = true;
        Render();
    }

    private void Hold()
    {
        if (Locked) return;
        _held = true;
        Render();
    }

    private void BuildBoard()
    {
        Put(_board, Quiet(Text(L.T("役員の机　朝倉 透（あなた）"), "draft__bold draft__text--title")), 16, 12, 360, 22);
        _board.Add(PaperClose.Create(() => _onClosed?.Invoke()));
        BuildOwner();
        BuildWork();
        BuildOpportunity();
        Put(_board, Btn(L.T("部下の判断待ち 2件 ›"), () => _onSubordinateCases?.Invoke(), "draft__link"), 12, 296, 196, 22);
        for (var index = 0; index < Candidates.Length; index++)
            BuildCandidate(index);
        BuildAdjustPanel();
        BuildRehire();
        BuildDirectors();
    }

    // 根拠: fullgame-flow.md H11「画面構成」左（担当部署）・「この見本の具体的状態」（ネットワーク担当として発令済み・資格「取締役・ネットワーク担当」）
    // 根拠: fullgame-flow.md H11「必須表示」（起案者が自分なので自己決裁不可）
    private void BuildOwner()
    {
        var card = Put(_board, Quiet(Box("draft__card")), 12, 40, 196, 84);
        Put(card, Quiet(Text(L.T("担当の部署"), "draft__text--small draft__muted")), 10, 8, 176, 16);
        Put(card, Quiet(Text(L.T("ネットワーク部"), "draft__bold draft__text--value")), 10, 24, 176, 20);
        Put(card, Quiet(Text(L.T("立場　取締役・ネットワーク担当"), "draft__text--small")), 10, 46, 180, 14);
        Put(card, Quiet(Text(L.T("自分では承認できない"), "draft__text--small draft__muted")), 10, 62, 176, 16);
    }

    // 根拠: fullgame-flow.md H11「この見本の具体的状態」（共有作業点は残 3,600 点・義務案件の処理済み・借越 0・今回提出 1,800 点・提出後の残り 1,800 点）
    // 根拠: fullgame-flow.md H11「必須表示」（提出成功時だけ作業点を消費する意味が伝わること）
    // 注意: 「借越」は Terms.cs の置き換え表に無いので設計書の語のまま出す
    private void BuildWork()
    {
        var card = Put(_board, Quiet(Box("draft__card")), 12, 130, 196, 96);
        Put(card, Quiet(Text(L.T("共有の作業点"), "draft__text--small draft__muted")), 10, 6, 176, 16);
        var remain = _submitted ? L.T("残 1,800 点") : L.T("残 3,600 点");
        Put(card, Quiet(Text(remain, "draft__bold draft__text--big")), 10, 22, 176, 26);
        Put(card, Quiet(Text(L.T("借越なし"), "draft__text--small")), 10, 50, 180, 14);
        var spend = _submitted ? L.T("今回　1,800 点を使った") : L.T("今回の提出　1,800 点");
        Put(card, Quiet(Text(spend, "draft__text--small")), 10, 66, 180, 14);
        Put(card, Quiet(Text(L.T("提出後 1,800点"), "draft__text--small")), 10, 80, 180, 14);
    }

    // 根拠: fullgame-flow.md H11「画面構成」左（現在の起案機会）・「この見本の具体的状態」（本人へ割り当てられた通常起案機会を開いている）
    // 注意: 表示は Terms.cs の「起案→提案」に合わせて「提案の機会」
    private void BuildOpportunity()
    {
        var card = Put(_board, Quiet(Box("draft__card")), 12, 234, 196, 54);
        Put(card, Quiet(Text(L.T("提案の機会"), "draft__text--small draft__muted")), 10, 6, 176, 16);
        Put(card, Quiet(Text(L.T("提案できる枠 1件"), "draft__text--small")), 10, 22, 176, 30);
    }

    // 根拠: fullgame-flow.md H11「中央：短い企画書3枚」（目的・根拠・当期費用・見込み幅・期限・決裁先）・「必須表示」（見込みは本人の主観・正解の採算点や未来結果は出さない）
    // 注意: 当期→今期、決裁先→承認先（Terms.cs の置き換えに合わせる）
    // 根拠: なし（一通りの段・未裏取り）: 期限は全案とも「未定」と書く
    private void BuildCandidate(int index)
    {
        var candidate = Candidates[index];
        var selected = index == _selected;
        var classes = "draft__candidate" + (selected ? " draft__candidate--selected" : string.Empty);
        var paper = Btn(string.Empty, () => Select(index), classes);
        Put(_board, paper, 220 + index * 160, 40, 150, 272);
        Put(paper, Quiet(Text(candidate.Letter, "draft__bold")), 8, 6, 24, 22);
        if (selected && Locked)
            Put(paper, Quiet(Text(_submitted ? L.T("提案") : L.T("見送り"), "draft__seal")), 88, 2, 56, 56);
        Put(paper, Quiet(Text(candidate.Title, "draft__bold")), 8, 60, 134, 40);
        Put(paper, Quiet(Text(L.T("根拠・注意"), "draft__text--small draft__muted")), 8, 106, 134, 14);
        Put(paper, Quiet(Text(candidate.Basis, "draft__text--small")), 8, 120, 134, 28);
        Put(paper, Quiet(Text(L.T("今四半期の費用"), "draft__text--small draft__muted")), 8, 154, 134, 14);
        Put(paper, Quiet(Text(candidate.Cost, "draft__bold draft__text--value")), 8, 168, 134, 22);
        Put(paper, Quiet(Text(L.T("見込み（本人の主観）"), "draft__text--small draft__muted")), 8, 194, 134, 14);
        Put(paper, Quiet(Text(candidate.Outlook, "draft__text--small")), 8, 208, 134, 16);
        Put(paper, Quiet(Text(L.T("承認先"), "draft__text--small draft__muted")), 8, 228, 134, 14);
        Put(paper, Quiet(Text(L.F("期限は未定。\n{0}", Approver), "draft__text--small")), 8, 242, 134, 30);
    }

    // 根拠: fullgame-flow.md H11「右：選択案の手直しと差分」・「この見本の具体的状態」（手直し札・今回 420CU・後続候補 180CU）
    // 根拠: fullgame-flow.md H11「必須表示」（手直しは1札。原案から選び直せるが重ね掛けしない）
    // 注意: 設計書の「後続分は今回の承認・予約・自動実行に含まれない」を「今回の承認に含まれない」と短くした
    private void BuildAdjustPanel()
    {
        var panel = Put(_board, Quiet(Box("draft__panel")), 700, 46, 220, 262);
        Put(panel, Quiet(Text(L.T("選んだ案"), "draft__text--small draft__muted")), 12, 10, 196, 14);
        Put(panel, Quiet(Text(Current.Title, "draft__bold")), 12, 26, 196, 36);
        Put(panel, Quiet(Text(L.T("手直し（1回）"), "draft__text--small draft__muted")), 12, 66, 196, 14);
        var adjusted = Current.CanAdjust && Choice == ReduceAndDefer;
        if (Current.CanAdjust)
        {
            Put(panel, Btn(L.T("原案どおり"), () => Adjust(KeepOriginal), ChoiceClasses(KeepOriginal)), 12, 84, 196, 28);
            Put(panel, Btn(L.T("設備投資量を3割にし、残りは後に回す"), () => Adjust(ReduceAndDefer), ChoiceClasses(ReduceAndDefer) + " draft__choice--long"), 12, 114, 196, 40);
        }
        else
        {
            Put(panel, Quiet(Text(L.T("この案は手直ししない"), "draft__text--small")), 12, 84, 196, 16);
        }
        Put(panel, Quiet(Text(L.T("今四半期の費用"), "draft__text--small draft__muted")), 12, 166, 196, 14);
        var costLine = adjusted ? Current.Cost + " → " + Current.AdjustedCost : Current.Cost;
        Put(panel, Quiet(Text(costLine, "draft__bold")), 12, 180, 196, 18);
        Put(panel, Quiet(Text(L.T("後続の候補"), "draft__text--small draft__muted")), 12, 204, 196, 14);
        var deferLine = adjusted ? L.F("なし → {0}", Current.Deferred) : L.T("なし");
        Put(panel, Quiet(Text(deferLine, "draft__text--small")), 12, 218, 196, 16);
        if (adjusted)
            Put(panel, Quiet(Text(L.T("後続分は今回の承認に含まれない"), "draft__text--small draft__muted")), 12, 240, 196, 16);
    }

    private string ChoiceClasses(int choice)
    {
        var classes = "draft__btn draft__choice";
        if (Choice == choice) classes += " draft__choice--on";
        if (Locked) classes += " draft__btn--done";
        return classes;
    }

    // 根拠: fullgame-flow.md H11「返り咲きの欄」（担当期間・実行成果の観測・担当実績・支持表明を分ける・条件を満たしても就任保証ではない）
    // 根拠: なし（一通りの段・未裏取り）: 各欄の値（見本に値が無い）
    private void BuildRehire()
    {
        var box = Put(_board, Quiet(Box("draft__card")), 12, 318, 520, 78);
        Put(box, Quiet(Text(L.T("返り咲きの条件"), "draft__bold")), 10, 6, 240, 18);
        RehireCell(box, 10, 26, L.T("担当期間"), L.T("任命の四半期から今四半期まで"));
        RehireCell(box, 262, 26, L.T("成果の確認"), L.T("まだ確認していない"));
        RehireCell(box, 10, 46, L.T("担当実績"), L.T("今四半期の実績はまだない"));
        RehireCell(box, 262, 46, L.T("支持表明"), L.T("右の取締役の発言"));
        Put(box, Quiet(Text(L.T("条件を満たしても、就任は保証されない。"), "draft__text--small draft__muted")), 10, 62, 480, 14);
    }

    private static void RehireCell(VisualElement box, float x, float y, string label, string value)
    {
        Put(box, Quiet(Text(label, "draft__text--small draft__bold")), x, y, 88, 16);
        Put(box, Quiet(Text(value, "draft__text--small")), x + 90, y, 166, 16);
    }

    // 根拠: fullgame-flow.md H11「返り咲きの欄」（取締役の顔に短い発言を添える）・「画面構成」下部（取締役の顔・発言）
    // 根拠: docs/showcase/ui-policy.md「このゲームでの決まり」（人の情報は人事情報の人の紙と同じ部品で出す）
    // 注意: 押すと人事情報の人の紙を開き、「この場面で」に発言を出す
    private void BuildDirectors()
    {
        for (var i = 0; i < DirectorKeys.Length; i++)
        {
            var index = i;
            var person = PersonRoster.Find(DirectorKeys[i]);
            var card = Btn(string.Empty, () => OpenDirector(index), "draft__director");
            Put(_board, card, 544 + i * 196, 318, 184, 78);
            PersonSheet.AddFace(card, DirectorKeys[i], 8, 8, 48);
            Put(card, Quiet(Text(person.Post, "draft__text--small draft__muted")), 62, 8, 116, 14);
            Put(card, Quiet(Text(person.Name, "draft__bold")), 62, 24, 116, 18);
            Put(card, Quiet(Text(DirectorSpeech[i], "draft__text--small draft__bubble")), 8, 56, 168, 16);
        }
    }

    private void OpenDirector(int index)
    {
        var notes = new Dictionary<string, string[]>();
        for (var i = 0; i < DirectorKeys.Length; i++)
            notes[DirectorKeys[i]] = new[] { DirectorSpeech[i] };
        PersonSheet.Open(_root, DirectorKeys, index, null, notes, 80f, 492f);
    }

    private void BuildBand()
    {
        // 根拠: docs/showcase/ui-policy.md 層 0（下の帯の案内の一言は本社では秘書）
        PersonSheet.AddFace(_band, "miura", 12, 6, 36);
        Put(_band, Quiet(Text(L.F("秘書　{0}", PersonRoster.NameOf("miura")), "draft__text--small draft__bold")), 58, 4, 300, 16);
        Put(_band, Quiet(Text(BandLine(), "draft__bold")), 58, 20, 580, 22);
        // 根拠: fullgame-flow.md H11「必須表示」（副ボタン「今回は見送る」・主ボタン「この案を上申する」）
        Put(_band, Btn(L.T("見送る"), Hold, "draft__btn" + (Locked ? " draft__btn--done" : string.Empty)), 652, 8, 124, 32);
        Put(_band, Btn(L.T("提案する"), Submit, "draft__btn draft__btn--main" + (Locked ? " draft__btn--done" : string.Empty)), 790, 8, 150, 32);
    }

    private string BandLine()
    {
        if (_submitted) return L.T("提案しました。合議に回ります。");
        if (_held) return L.T("今回は見送りました。");
        return L.T("候補を選んで、手直しして、提案しましょう。");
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
        AddClasses(label, "draft__label " + classNames);
        return label;
    }

    private static Button Btn(string label, Action action, string classNames)
    {
        var button = new Button(action) { text = label };
        AddClasses(button, classNames);
        return button;
    }

    private static T Quiet<T>(T element) where T : VisualElement
    {
        element.pickingMode = PickingMode.Ignore;
        return element;
    }

    private static T Put<T>(VisualElement parent, T child, float x, float y, float width, float height) where T : VisualElement
    {
        child.AddToClassList("draft__abs");
        child.style.left = x;
        child.style.top = y;
        child.style.width = width;
        child.style.height = height;
        parent.Add(child);
        return child;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }
}
