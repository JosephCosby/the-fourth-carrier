using System;
using UnityEngine;
using UnityEngine.UIElements;

// 人事提案の候補比較（H13）。960×540 基準（docs/ui/README.md）。部屋は president-office（社長室＝本社）。
// 根拠: docs/showcase/fullgame-flow.md「### H13 人事稟議の候補比較」（488 行付近）・表の行 96（人事情報または人事稟議から候補比較へ）
public sealed class CompareView
{
    private const string RoomId = "president-office";
    private const int CloseMilliseconds = 200;

    // 根拠: fullgame-flow.md H13「理由『現場の調整を重視』を選んだ状態」。既存の HqProposalView.cs の差し戻し理由も「調整」の 1 件だけなので、選択肢は 1 件に固定（迷って決めた）
    private const string ReturnReason = "現場の調整を重視";

    // 根拠: fullgame-flow.md H13「固定候補集合からの再推薦予告」（候補は yuzuki・名前は名簿から引く）。HrCandidates.Candidates の添字 1
    private const int ReRecommendIndex = 1;

    // 根拠: fullgame-flow.md H13「必須表示」（関係能力 3 項目）。添字は HqProposalView.cs の Skills の使い方（0 管理・1 ネットワーク専門性・2 調整）に合わせる
    private static readonly string[] AbilityLabels = { L.T("管理"), L.T("ネットワーク専門性"), L.T("調整") };

    private readonly VisualElement _root;
    private readonly Action _onClose;
    private readonly Action _onSendBack;
    private readonly string[] _keys;
    private MotionFlag _closing;

    public VisualElement Root => _root;

    // onClose は紙の×と紙の外（元の人事提案へ戻る）。onSendBack は「この理由で差し戻す」。
    // 根拠: fullgame-flow.md H13「戻った際に比較状態を保持する」。親は同じインスタンスを持ち続ける（人の紙を重ねて閉じても比較の状態が残る）
    public CompareView(Action onClose, Action onSendBack)
    {
        _onClose = onClose;
        _onSendBack = onSendBack;
        var candidates = HrCandidates.Candidates;
        // 根拠: HrCandidates.cs（候補の固定データ・重複させない）。人の紙を開く鍵に Portrait を使う
        _keys = new string[candidates.Length];
        for (var index = 0; index < candidates.Length; index++) _keys[index] = candidates[index].Portrait;

        _root = Box("compare");
        ScreenTag.Mark(_root, 13, "人事稟議の候補比較");
        _root.name = "compareView";
        var stylesheet = Resources.Load<StyleSheet>("Compare/Compare");
        if (stylesheet == null)
            Debug.LogWarning("CompareView: Compare.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);
        PersonSheet.AttachStyle(_root);

        _root.Add(RoomSlot());
        // 根拠: docs/showcase/ui-policy.md 原則 3（紙の外を押せば閉じる）。帯は後から足すので、紙の外の押しは帯の下にだけ届く
        var outside = Box("compare__outside");
        Place(outside, 0f, 0f, 960f, 540f);
        outside.RegisterCallback<PointerDownEvent>(evt =>
        {
            if (evt.target == outside) Close();
        });
        _root.Add(outside);
        // 根拠: docs/showcase/ui-policy.md 原則 6（上の帯は共通部品 AppHeader で作る）・fullgame-flow.md H13 の「上部」（本社の稟議から開く）
        _root.Add(AppHeader.Build("hq", "proposals"));
        _root.Add(BuildPaper());
        _root.Add(BuildBand());
    }

    // 根拠: docs/showcase/play-intent.md「絵の目標」・ui-policy.md「このゲームでの決まり」（行く場所には室内の絵を置く）。実時間 3D の試作（タスク 20261101-c385d388）が入る差し込み口
    private static VisualElement RoomSlot()
    {
        var slot = Box("compare__room-slot");
        slot.name = "room-slot--" + RoomId;
        slot.pickingMode = PickingMode.Ignore;
        Place(slot, 0f, 0f, 960f, 540f);
        return slot;
    }

    // 根拠: fullgame-flow.md H13「絵柄」（人事台帳と推薦書を机上に並べる）・「画面構成」（左約280px・中央の固定候補 3 人の横並び）
    // 根拠: ui-policy.md 原則 3（閉じる＝紙の右上の×）・「全画面の型」層 1（机の上で読む主の紙は暗くしない）
    private VisualElement BuildPaper()
    {
        var paper = Box("compare__paper");
        Place(paper, 16f, 84f, 928f, 396f);
        paper.Add(PaperClose.Create(Close));
        paper.Add(BuildProposalPanel());
        var candidates = HrCandidates.Candidates;
        for (var index = 0; index < candidates.Length; index++) paper.Add(BuildCandidateCard(index));
        return paper;
    }

    // 根拠: fullgame-flow.md H13「画面構成」左約280px（人事稟議の概要・一括異動の図・予定期）
    // 根拠: fullgame-flow.md H13「必須表示」（二人まとめて発令・一人でも資格・在籍条件を失えば全体を未発令に戻す・所属・給与・権限は今は変わらない・専門職転換だけで専決権が付くように見せない）
    // 根拠: 件名と人事案の文は fullgame-flow.md H13。現部長の人名は設計本文の名前ではなく HrInfoView.cs の部長（nishimura）に合わせた（食い違いは報告）
    // 根拠: なし（一通りの段・未裏取り）。提案者（hara）は設計に無い。PersonRoster.cs の「人事稟議を起案」に合わせて選んだ（迷って決めた）。人物の評価は設計に無く未取得
    // 根拠: 今期の差し戻し 1／3 回は fullgame-flow.md H13「上部」。「？」は Terms.cs の「差し戻し」の説明札
    private VisualElement BuildProposalPanel()
    {
        var panel = Box("compare__panel");
        Place(panel, 12f, 12f, 272f, 380f);
        Text(panel, L.T("戻り先：人事稟議 R-041／第2版"), "compare__note", 0f, 0f, 256f, 16f);
        Text(panel, L.T("人事稟議の概要"), "compare__head", 0f, 22f, 256f, 22f);
        Text(panel, L.T("ネットワーク部長交代と専門職転換"), "compare__bold compare__body", 0f, 48f, 256f, 20f);
        Text(panel, L.F("現部長（{0}）を上級専門員へ転換し、新部長を任命する2人セット。", PersonRoster.NameOf("nishimura")), "compare__body", 0f, 72f, 256f, 52f);
        Text(panel, L.T("標準予定：翌四半期から。未承認・未内示。"), "compare__note", 0f, 128f, 256f, 16f);
        Text(panel, L.F("{0}（部長）　→　上級専門員へ転換", PersonRoster.NameOf("nishimura")), "compare__small", 0f, 152f, 256f, 16f);
        Text(panel, L.T("新部長　←　候補3人から1人を任命"), "compare__small", 0f, 170f, 256f, 16f);
        Text(panel, L.T("2人まとめて発令。どちらかが条件を外れたら白紙に戻す。"), "compare__small", 0f, 190f, 256f, 30f);
        Text(panel, L.T("専門職への転換だけでは、単独承認の権限は付きません。"), "compare__small", 0f, 226f, 256f, 30f);
        Text(panel, L.T("所属・給与・権限は今は変わりません。"), "compare__small", 0f, 262f, 256f, 16f);
        Text(panel, L.T("今四半期の差し戻し　1／3回"), "compare__small compare__bold", 0f, 292f, 150f, 16f);
        panel.Add(President.HelpButton(L.T("差し戻し"), () => _root, 150, 288));
        Text(panel, L.F("起案者　{0}", PersonRoster.NameOf("hara")), "compare__small", 0f, 324f, 256f, 16f);
        Text(panel, L.T("顧客対応部・執行役員"), "compare__small", 0f, 340f, 256f, 16f);
        Text(panel, L.T("人物の評価：なし"), "compare__small", 0f, 356f, 256f, 16f);
        return panel;
    }

    // 根拠: fullgame-flow.md H13「必須表示」（初期表示は関係能力 3 項目・実績 2 項目まで・性格は人物評のみ・生の性格数値と総合点は出さない・管理職／専門職の区分を別項目・起案者欄と候補比較は別の規則）
    // 根拠: docs/ui/components/C14-choice-cards.md「比較のみ」（札を押しただけで任命・差し戻しをしない）・「比較の配置」（同じ比較項目の開始位置をそろえる）
    // 根拠: 玉突きと注意は fullgame-flow.md H13「比べるもの：人・役割・実績・玉突きの影響」。値は HrCandidates.cs の固定データ
    // 根拠: 資格適合は HrCandidates.CandidateData に項目が無いので「未取得」（docs/ui/components/C14-choice-cards.md「値の無い項目は未取得と示す」）
    // 根拠: なし（一通りの段・未裏取り）。札の寸法と行の位置は 960×540 の一通りの段で決めた（迷って決めた）
    // 根拠: 「人事情報の詳細へ」は人の紙（PersonSheet.Open）を重ねて開く（ui-policy.md「このゲームでの決まり」・人の情報は人事情報の紙と同じ部品で出す）
    private VisualElement BuildCandidateCard(int index)
    {
        var candidate = HrCandidates.Candidates[index];
        var card = Box(index == ReRecommendIndex ? "compare__card compare__card--next" : "compare__card");
        card.name = "compareCard-" + candidate.Portrait;
        Place(card, 300f + index * 208f, 12f, 196f, 380f);
        PersonSheet.AddFace(card, candidate.Portrait, 12f, 10f, 40f);
        var department = PersonRoster.TryFind(candidate.Portrait, out var person) ? person.Department : "―";
        Text(card, candidate.Name, "compare__name", 60f, 10f, 128f, 20f);
        Text(card, department, "compare__note", 60f, 30f, 128f, 16f);
        Text(card, Terms.Convert(candidate.Trait), "compare__small", 12f, 56f, 172f, 16f);
        var (course, grade) = SplitCourse(candidate.Course);
        Text(card, L.T("コース"), "compare__note", 12f, 80f, 56f, 16f);
        Text(card, course, "compare__small", 68f, 80f, 52f, 16f);
        Text(card, L.T("等級"), "compare__note", 120f, 80f, 30f, 16f);
        Text(card, grade, "compare__small", 150f, 80f, 36f, 16f);
        Text(card, L.T("役職"), "compare__note", 12f, 100f, 56f, 16f);
        Text(card, candidate.Post, "compare__small", 68f, 100f, 116f, 16f);
        Text(card, L.T("権限"), "compare__note", 12f, 120f, 56f, 16f);
        Text(card, Terms.Convert(candidate.Authority), "compare__small", 68f, 120f, 116f, 16f);
        Text(card, L.T("資格適合"), "compare__note", 12f, 140f, 56f, 16f);
        Text(card, "―", "compare__small", 68f, 140f, 116f, 16f);
        Text(card, L.T("主な能力"), "compare__small compare__bold", 12f, 166f, 172f, 16f);
        for (var row = 0; row < AbilityLabels.Length; row++)
        {
            var y = 186f + row * 18f;
            Text(card, AbilityLabels[row], "compare__small", 12f, y, 120f, 18f);
            Text(card, candidate.Skills[row].ToString(), "compare__value", 132f, y, 52f, 18f);
        }
        Text(card, L.F("・{0}", candidate.RecordOne), "compare__small", 12f, 250f, 172f, 16f);
        Text(card, L.F("・{0}", candidate.RecordTwo), "compare__small", 12f, 268f, 172f, 16f);
        Text(card, L.F("玉突き：{0}", Terms.Convert(candidate.Impact)), "compare__small", 12f, 286f, 172f, 32f);
        Text(card, L.F("注意：{0}", Terms.Convert(candidate.Caution)), "compare__small", 12f, 322f, 172f, 32f);
        card.Add(Btn(L.T("詳細を見る"), () => PersonSheet.Open(_root, _keys, index, null, null, 80f, 484f), "compare__btn compare__btn--secondary", 12f, 356f, 172f, 22f));
        return card;
    }

    // 根拠: fullgame-flow.md H13「管理職／専門職のコース、等級、ポスト、権限を別項目で示す」。HrCandidates の「管理職 M3」を空白で「コース」と「等級」に分ける（等級が無ければ「未取得」）
    private static (string Course, string Grade) SplitCourse(string course)
    {
        var parts = course.Split(' ');
        return parts.Length >= 2 ? (parts[0], parts[1]) : (course, "―");
    }

    // 根拠: docs/ui/components/C02-command-band.md「各画面で入れる中身」H13 の行（左＝選択した差し戻し理由・中＝再推薦予告・任命はしない・使用後の回数・右＝決裁「この理由で差し戻す」）
    // 根拠: docs/showcase/ui-policy.md 原則 3（下の帯に「閉じる」を置かない）・原則 4（主の操作は下の帯の右に 1 つ・金）。閉じるは紙の×と紙の外
    // 根拠: 「今期 2／3 回」は fullgame-flow.md H13「差し戻すと当期2／3回となり、当期中に新版が戻る」。今期（Terms の置き換え）
    private VisualElement BuildBand()
    {
        var band = Box("compare__band");
        Place(band, 0f, 484f, 960f, 56f);
        Text(band, L.F("差し戻し理由：{0}", ReturnReason), "compare__bold compare__body", 16f, 492f, 280f, 20f);
        Text(band, L.T("選択中・未確定"), "compare__note", 16f, 514f, 280f, 16f);
        var next = HrCandidates.Candidates[ReRecommendIndex].Name;
        Text(band, L.F("次の推薦：{0}。任命はしません。", next), "compare__small", 316f, 492f, 380f, 16f);
        Text(band, L.T("差し戻すと今四半期 2／3回。今四半期中に新版が戻ります。"), "compare__small", 316f, 512f, 380f, 16f);
        band.Add(Btn(L.T("この理由で差し戻す"), () => _onSendBack?.Invoke(), "compare__btn compare__btn--primary", 724f, 494f, 220f, 36f));
        return band;
    }

    // 根拠: docs/showcase/ui-policy.md 原則 3（紙の×と紙の外で閉じる）。閉じ方は RulesView.cs の BeginClose と同じ（フェードのあとに完了を呼ぶ）
    public void BeginClose(Action completed)
    {
        if (_closing) return;
        _closing = true;
        _root.experimental.animation.Start(1f, 0f, CloseMilliseconds, (element, t) =>
        {
            element.style.opacity = t;
            element.style.translate = new Translate(0f, 12f * (1f - t));
        }).OnCompleted(() => completed?.Invoke());
    }

    private void Close() => BeginClose(_onClose);

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        AddClasses(element, classNames);
        return element;
    }

    private static Label Text(VisualElement parent, string value, string classNames, float x, float y, float width, float height)
    {
        var label = new Label(value) { pickingMode = PickingMode.Ignore };
        AddClasses(label, "compare__text " + classNames);
        Place(label, x, y, width, height);
        parent.Add(label);
        return label;
    }

    private static Button Btn(string label, Action action, string classNames, float x, float y, float width, float height)
    {
        var button = new Button(action) { text = label };
        AddClasses(button, classNames);
        Place(button, x, y, width, height);
        return button;
    }

    private static void Place(VisualElement element, float x, float y, float width, float height)
    {
        element.AddToClassList("compare__abs");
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
