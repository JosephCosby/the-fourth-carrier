using System;
using UnityEngine;
using UnityEngine.UIElements;

// 変更・訂正・事後の提案書（H9・画面一覧 S09）。この見本の区分は「事後」。判断は事後承認と不承認の二つだけ。
// 根拠: docs/showcase/fullgame-flow.md「### H9 関連稟議書 — 変更・訂正・事後を取り違えない」（画面構成・この見本の具体的状態・必須表示・同じ枠を他区分へ使う際の設計条件）
// 根拠: docs/ui/README.md 画面一覧 S09（使う部品 C01・C03・C04・C05・C07・C08・C10・C11・C12）
// 根拠: docs/showcase/ui-policy.md 原則 2（結果は押した紙の上にその場で出す）・原則 3（閉じるは紙の右上の × 1 か所）
// 根拠: docs/showcase/play-intent.md「見た目の決まり」（金＝主の操作・藍＝押せる物）
// 入口: new AmendView(onClosed)。onClosed は紙の右上の × で呼ぶ。
public sealed class AmendView
{
    private enum Judgment { None, Approve, Reject }

    private readonly Action _onClosed;
    private readonly VisualElement _root;
    private readonly VisualElement _desk;
    private readonly VisualElement _band;
    private Judgment _judgment;

    public VisualElement Root => _root;

    public AmendView(Action onClosed)
    {
        _onClosed = onClosed;
        _root = Box("amend");
        ScreenTag.Mark(_root, 6, "変更・訂正・事後の稟議書");
        _root.name = "amendView";
        var stylesheet = Resources.Load<StyleSheet>("Amend/Amend");
        if (stylesheet == null)
            Debug.LogWarning("AmendView: Amend.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);
        PersonSheet.AttachStyle(_root);
        var room = Box("amend__room-slot");
        room.name = "room-slot--president-office";
        room.pickingMode = PickingMode.Ignore;
        _root.Add(room);
        _root.Add(AppHeader.Build("hq", "proposals"));
        _desk = Box("amend__desk");
        _root.Add(_desk);
        _band = Box("amend__band");
        _root.Add(_band);
        Render();
    }

    private void Render()
    {
        _desk.Clear();
        _band.Clear();
        BuildBinder();
        BuildPaper();
        BuildBand();
    }

    private void Decide(Judgment judgment)
    {
        if (_judgment != Judgment.None) return;
        _judgment = judgment;
        Render();
    }

    // 根拠: fullgame-flow.md H9「左約330px：案件綴り。系列、関連文書、発見日、実行・契約記録」（左の綴りに別案件の「変更」「訂正」の例を短く置く。同時に複数の本文を開かない）
    // 根拠: なし（一通りの段・未裏取り）: 「解除・復旧の提案：なし」（設計書の例に別稟議は無い）
    private void BuildBinder()
    {
        var binder = Put(_desk, Quiet(Box("amend__binder")), 0, 0, 196, 402);
        Put(binder, Quiet(Text(L.T("稟議の綴り"), "amend__bold")), 12, 12, 172, 22);
        Put(binder, Quiet(Text(L.T("変更の例（別の案件）"), "amend__text--small amend__muted amend__bold")), 12, 44, 172, 14);
        // 根拠: fullgame-flow.md H9「同じ枠を他区分へ使う際の設計条件」（変更では原案・承認版・実行結果・今回の変更案を分け、追加差分だけを判断する）
        Put(binder, Quiet(Text(L.T("原案・承認版・実行結果・変更案。判断するのは差分だけ。"), "amend__text--small")), 12, 60, 172, 48);
        Put(binder, Quiet(Text(L.T("訂正の例（別の案件）"), "amend__text--small amend__muted amend__bold")), 12, 116, 172, 14);
        // 根拠: fullgame-flow.md H9「同じ枠を他区分へ使う際の設計条件」（訂正では正誤と発見時点を示し、過去の実績は巻き戻さない）
        Put(binder, Quiet(Text(L.T("誤りと発見時点を示す。過去の実績は戻さない。"), "amend__text--small")), 12, 132, 172, 32);
        var current = Put(binder, Quiet(Box("amend__row amend__row--current")), 8, 176, 180, 46);
        Put(current, Quiet(Text(L.T("事後承認の稟議（今回）"), "amend__bold amend__text--small")), 12, 15, 160, 16);
        Put(binder, Quiet(Text(L.T("関連文書"), "amend__text--small amend__muted amend__bold")), 12, 236, 172, 14);
        Put(binder, Quiet(Text(L.T("元の契約（監視サービス）"), "amend__text--small")), 12, 252, 172, 16);
        Put(binder, Quiet(Text(L.T("解除・復旧の稟議：なし"), "amend__text--small")), 12, 270, 172, 16);
        // 根拠: fullgame-flow.md H9「この見本の具体的状態」（発見者は後任担当者）
        Put(binder, Quiet(Text(L.T("発見日"), "amend__text--small amend__muted amend__bold")), 12, 296, 172, 14);
        Put(binder, Quiet(Text(L.T("今四半期、後任の担当者が見つけた"), "amend__text--small")), 12, 312, 172, 32);
        // 根拠: fullgame-flow.md H9「この見本の具体的状態」（契約条項により当期から4期分が自動更新）
        Put(binder, Quiet(Text(L.T("実行・契約記録"), "amend__text--small amend__muted amend__bold")), 12, 350, 172, 14);
        Put(binder, Quiet(Text(L.T("自動更新 4四半期分（契約の条項）"), "amend__text--small")), 12, 366, 172, 30);
    }

    private void BuildPaper()
    {
        var paper = Put(_desk, Quiet(Box("amend__paper")), 212, 0, 712, 402);
        // 根拠: docs/showcase/ui-policy.md 原則 3（閉じるは紙の右上の × 1 か所）
        paper.Add(PaperClose.Create(() => _onClosed?.Invoke()));
        // 根拠: fullgame-flow.md H9「画面構成」（紙の上部に「元の記録を見る」「経緯を見る」の参照口）
        Put(paper, Btn(L.T("元の記録を見る"), OpenRecord, "amend__btn amend__btn--small"), 16, 12, 118, 26);
        Put(paper, Btn(L.T("経緯を見る"), OpenHistory, "amend__btn amend__btn--small"), 142, 12, 96, 26);
        // 根拠: fullgame-flow.md H9「必須表示」（大きく「事後稟議」「自動更新済み」「保留・差し戻し不可」）
        // 注意: 「事後稟議」は Terms.cs の置き換えで「あとから出す提案」
        Put(paper, Quiet(Text(L.T("事後承認"), "amend__tag")), 16, 48, 150, 26);
        Put(paper, Quiet(Text(L.T("自動更新済み"), "amend__tag")), 176, 48, 112, 26);
        Put(paper, Quiet(Text(L.T("保留・差し戻し不可"), "amend__tag")), 298, 48, 170, 26);
        // 根拠: fullgame-flow.md H9「この見本の具体的状態」（件名「監視サービス契約の更新失念に関する事後稟議」）・Terms.cs の「更新を忘れたため、あとから出す提案」
        Put(paper, Quiet(Text(L.T("監視サービス契約の更新漏れ（事後承認）"), "amend__bold amend__text--big")), 16, 84, 690, 26);
        BuildApplicant(paper);
        BuildReason(paper);
        BuildJudgmentNote(paper);
        BuildFacts(paper);
        // 根拠: docs/showcase/ui-policy.md 原則 2（判断の結果は押した紙の上に押印で出す）
        if (_judgment != Judgment.None)
            Put(paper, Quiet(Text(StampText, "amend__seal")), 598, 40, 84, 84);
    }

    // 根拠: fullgame-flow.md H9「この見本の具体的状態」（発見者は後任担当者）・「必須表示」（発見者の報告姿勢と失念責任を別欄にする）
    // 根拠: なし（一通りの段・未裏取り）: 実行者・監督者の役職（前任の担当者・前任の上司）
    private static void BuildApplicant(VisualElement paper)
    {
        var card = Put(paper, Quiet(Box("amend__card")), 16, 118, 690, 40);
        Put(card, Quiet(Text(L.T("発見した人　後任の担当者"), "amend__text--small")), 10, 6, 300, 16);
        Put(card, Quiet(Text(L.T("忘れた人（実行）　前任の担当者"), "amend__text--small")), 10, 22, 300, 16);
        Put(card, Quiet(Text(L.T("監督　前任の上司"), "amend__text--small")), 340, 22, 300, 16);
    }

    // 根拠: fullgame-flow.md H9「理由書に「経緯」「更新期間」「解約可能時点」「回避可能損失」「再発防止の担当・期限」を入れる」
    // 根拠: fullgame-flow.md H9「この見本の具体的状態」（更新通知期限は前四半期末・担当異動後の引継ぎ漏れ・当期から4期分が自動更新）
    // 注意: 「中途解約不可」は Terms.cs の置き換えで「途中ではやめられない」。「回避可能損失」は「ふせげる損失」
    // 根拠: なし（一通りの段・未裏取り）: 「ふせげる損失」「再発防止の担当・期限」の値（未算定・未定）
    private static void BuildReason(VisualElement paper)
    {
        var box = Put(paper, Quiet(Box("amend__reason")), 16, 168, 446, 144);
        Put(box, Quiet(Text(L.T("理由書"), "amend__bold")), 10, 6, 200, 18);
        ReasonRow(box, 24, 34, L.T("経緯"), L.T("引継ぎ漏れで、更新の通知期限（前の四半期末）を忘れた。"));
        ReasonRow(box, 62, 16, L.T("更新期間"), L.T("今四半期から4四半期分（契約の条項で自動更新）"));
        ReasonRow(box, 82, 16, L.T("解約可能時点"), L.T("途中は不可"));
        ReasonRow(box, 102, 16, L.T("防げる損失"), L.T("未算定"));
        ReasonRow(box, 122, 16, L.T("再発防止の担当・期限"), L.T("未定"));
    }

    private static void ReasonRow(VisualElement box, float y, float height, string label, string value)
    {
        Put(box, Quiet(Text(label, "amend__text--small amend__muted amend__bold")), 10, y, 124, 16);
        Put(box, Quiet(Text(value, "")), 136, y, 300, height);
    }

    // 根拠: fullgame-flow.md H9「必須表示」（判断は追認／不承認の二つ・「不承認でも契約事実・支払義務・損失は消えません」・「追認しても元の契約・支払いを再実行しません」）
    // 注意: 「追認」は Terms.cs の置き換えで「事後承認」
    // 根拠: なし（一通りの段・未裏取り）: 「この件を認める」「この件を認めない」の説明文
    private static void BuildJudgmentNote(VisualElement paper)
    {
        var box = Put(paper, Quiet(Box("amend__decide")), 476, 168, 220, 144);
        Put(box, Quiet(Text(L.T("二つの判断"), "amend__bold")), 10, 6, 200, 18);
        Put(box, Quiet(Text(L.T("不承認でも契約・支払義務・損失は残る。"), "amend__text--small amend__warn")), 10, 72, 200, 32);
        Put(box, Quiet(Text(L.T("承認しても契約・支払いは再実行しない。"), "amend__text--small")), 10, 108, 200, 32);
    }

    // 根拠: fullgame-flow.md H9「紙面の比較は「本来の予定〈未承認〉／発生した事実／今回判断できること」。存在しなかった承認版を捏造しない」
    // 根拠: fullgame-flow.md H9「この見本の具体的状態」（追加の支払義務 120CU・うち 30CU 支払済み・90CU 未払い）
    // 根拠: なし（一通りの段・未裏取り）: 「本来の予定」の文（期限前に承認する予定だったが承認は無い）
    private static void BuildFacts(VisualElement paper)
    {
        Fact(paper, 16, 200, L.T("本来の予定"), L.T("期限前に承認するはずだった"));
        Fact(paper, 228, 260, L.T("発生した事実"), L.T("4四半期分が自動更新。支払 120万ドル（うち30万ドル済み・90万ドル未払い）"));
        Fact(paper, 500, 190, L.T("今回判断できること"), L.T("事後承認か、不承認か。"));
    }

    private static void Fact(VisualElement paper, float x, float width, string label, string value)
    {
        var cell = Put(paper, Quiet(Box("amend__fact")), x, 322, width, 64);
        Put(cell, Quiet(Text(label, "amend__text--small amend__muted amend__bold")), 8, 6, width - 16, 16);
        Put(cell, Quiet(Text(value, "")), 8, 24, width - 16, 36);
    }

    // 根拠: fullgame-flow.md H9「下部固定：この区分で可能な判断のみ。通常稟議の4判断を流用しない」
    // 根拠: docs/showcase/ui-policy.md 層 0（下の帯の案内の一言は本社では秘書）
    private void BuildBand()
    {
        PersonSheet.AddFace(_band, "miura", 12, 6, 36);
        Put(_band, Quiet(Text(L.F("秘書　{0}", PersonRoster.NameOf("miura")), "amend__text--small amend__bold")), 58, 4, 300, 16);
        Put(_band, Quiet(Text(BandLine(), "amend__bold")), 58, 20, 580, 22);
        var locked = _judgment != Judgment.None;
        Put(_band, Btn(L.T("不承認"), () => Decide(Judgment.Reject), "amend__btn" + (locked ? " amend__btn--done" : string.Empty)), 632, 8, 130, 32);
        Put(_band, Btn(L.T("事後承認"), () => Decide(Judgment.Approve), "amend__btn amend__btn--main" + (locked ? " amend__btn--done" : string.Empty)), 774, 8, 150, 32);
    }

    private string BandLine()
    {
        if (_judgment == Judgment.Approve) return L.T("事後承認しました。元の契約は再実行しません。");
        if (_judgment == Judgment.Reject) return L.T("不承認にしました。契約の事実と支払義務は残ります。");
        return L.T("事後承認か不承認か、どちらかを選びましょう。");
    }

    private string StampText => _judgment == Judgment.Approve ? L.T("事後承認") : L.T("不承認");

    // 根拠: fullgame-flow.md H9「紙の上部に「元の記録を見る」「経緯を見る」の参照口」（読むだけの紙を重ねる。判断はしない）
    // 根拠: なし（一通りの段・未裏取り）: 両紙の中身
    private void OpenRecord()
    {
        President.ShowResult(_root, null, L.T("元の契約"), new[] { L.T("監視サービス契約（4四半期分が自動更新）"), L.T("途中ではやめられない。") });
    }

    private void OpenHistory()
    {
        President.ShowResult(_root, null, L.T("経緯"), new[] { L.T("前の四半期末：更新の通知期限（引継ぎ漏れで忘れた）"), L.T("今四半期：契約が4四半期分、自動で更新された"), L.T("今四半期：後任の担当者が見つけた") });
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
        AddClasses(label, "amend__label " + classNames);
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
        child.AddToClassList("amend__abs");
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
