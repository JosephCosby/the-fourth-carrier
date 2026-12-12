using System;
using UnityEngine;
using UnityEngine.UIElements;

// 見本の一覧（開発用の入口。タイトルの「見本の一覧」から開く）。14 画面を固定の見本の引数で、一覧の上に重ねて開く。
// 閉じる系の押し（onClose・onClosed・onBack・returnToOffice・backToBoard・backToProposal）は一覧に戻る。
// 行き先を変える押しは右上に「（見本）○○が押されました」を 1 行出すだけ。
// 根拠: docs/showcase/fullgame-flow.md「## 主タブと奥の画面」の表と「### H9・H10・H11・H13・H14」の節（画面の名前と 1 行の説明）
public sealed class GalleryView
{
    private const float Column0Left = 24f;
    private const float Column1Left = 492f;
    private const float EntryWidth = 444f;
    private const float EntryHeight = 40f;
    private const float RowTop = 62f;
    private const float RowStep = 46f;

    private readonly VisualElement _root;
    private readonly Label _note;
    private VisualElement _shown;
    private Button _backButton;

    public VisualElement Root => _root;

    public GalleryView(Action onClose, Action<string> onSceneEntry = null)
    {
        _root = Box("gallery");
        ScreenTag.Mark(_root, 30, "見本の一覧");
        _root.name = "galleryView";
        var stylesheet = Resources.Load<StyleSheet>("Gallery/Gallery");
        if (stylesheet == null)
            Debug.LogWarning("GalleryView: Gallery.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);
        _note = Text(string.Empty, "gallery__note");

        // 根拠: なし（一通りの段・未裏取り）。一覧からタイトルへ戻る手段
        _root.Add(Btn("← タイトル", onClose, "gallery__title-back"));
        // 根拠: なし（一通りの段・未裏取り）。見出しは一覧の名前
        _root.Add(Text("見本の一覧", "gallery__heading"));
        // 根拠: なし（一通りの段・未裏取り）。押し方の一言（開いた画面の左上に戻るボタンが出る）
        _root.Add(Text("見たい物を押す。", "gallery__sub"));

        // 根拠: fullgame-flow.md「### H11 役員の起案机」の節・表「役員の起案机」の行（役員継続時のみ・固定候補から選び上申）
        AddEntry(0, "役員の起案机", "役員継続時のみ。固定候補から選び、提案する。",
            () => Open(new DraftView(Back, () => Note("下位の案件を見る")).Root));
        // 根拠: fullgame-flow.md「### H9 関連稟議書」の節・表「変更・訂正・事後の稟議書」の行（同じ文書枠を区分別に切替）
        AddEntry(1, "変更・訂正・事後の稟議書", "同じ文書枠で、区分ごとに切り替える。",
            () => Open(new AmendView(Back).Root));
        // 根拠: fullgame-flow.md「### H14 中期経営計画」の節・表「中期経営計画の3案」の行（堅実／標準／挑戦を比較→取締役会へ戻る）
        AddEntry(2, "中期経営計画の3案", "堅実・標準・挑戦を比べ、取締役会へ戻る。",
            () => Open(new PlanView(Note, Back).Root));
        // 根拠: fullgame-flow.md「### H10 社長室を去る」の節・表「社長室を去る・三択」の行（敗北／観戦／役員継続）
        AddEntry(3, "社長室を去る", "敗北・観戦・役員継続の三択。",
            () => Open(new LeaveView(() => Note("敗北の画面へ"), () => Note("観戦へ"), () => Note("役員継続へ")).Root));
        // 根拠: fullgame-flow.md 表「主タブと奥の画面」の「株主総会」の行（取締役の選任・再任等。持分による決議）
        AddEntry(4, "株主総会", "取締役の選任・再任など。持分による決議。",
            () => Open(new ShareholdersView(Back).Root));
        // 根拠: fullgame-flow.md 表「主タブと奥の画面」の「最終業績録・エンディング」の行・「## 終わり・観戦・返り咲き」の節（終了理由・在任史・会社の推移・保存／タイトル）
        AddEntry(5, "最終業績録・エンディング", "終了理由・在任史・会社の推移・保存。",
            () => Open(new EndingView(() => Note("タイトルへ")).Root));
        // 根拠: fullgame-flow.md 表「主タブと奥の画面」の「主：資料」の行（会社・設備・財務・市場・料金・承認のルールの資料。表・グラフ・説明）
        AddEntry(6, "情報・統計", "会社・設備・財務・市場・料金・決裁規程の資料。",
            () => Open(new InfoView(openRules: () => Note("決裁規程"), firstSection: 0).Root));
        // 根拠: fullgame-flow.md 表「主タブと奥の画面」の「進行専用・集計中／不成立通知」の行（入力を直列化・不成立なら該当案件へ）
        AddEntry(7, "集計中の通知", "四半期末の集計中。入力は止める。",
            () => Open(BuildProgress(false)));
        // 根拠: 同じ表の行（不成立なら該当案件へ）。一覧に「不成立を見る」の札を別に出すのは見本の都合（根拠なし）
        AddEntry(8, "不成立を見る", "不成立なら該当案件へ。提案を開いて決め直す。",
            () => Open(BuildProgress(true)));
        // 根拠: fullgame-flow.md 表「主タブと奥の画面」の「社員の声・全件／詳細」の行（所属・強さ・継続期・対応経緯。会議掲載）
        AddEntry(9, "社員の声・全件／詳細", "所属・強さ・継続期・対応経緯。会議に載せる。",
            () => Open(new VoicesView(Back).Root));
        // 根拠: fullgame-flow.md 表「主タブと奥の画面」の「人事情報・全社員一覧／個人詳細」の行（人物の正本を見る。直接の異動・採用操作は置かない）
        AddEntry(10, "人事情報・全社員一覧／個人詳細", "人物の正本を見る。異動・採用は置かない。",
            () => Open(new RosterView().Root));
        // 根拠: fullgame-flow.md 表「主タブと奥の画面」の「共通メニュー」の行・「## セーブ・設定・メニュー」の節（セーブ・ロード・設定・タイトルへ）
        AddEntry(11, "共通メニュー", "セーブ・ロード・設定・タイトルへ。",
            () => Open(new MenuView(Back, Note, false).Root));
        // 根拠: fullgame-flow.md 表「主タブと奥の画面」の「観戦制御」の行・「## 終わり・観戦・返り咲き」の節（1期・連続・標準・高速、停止条件、役員復帰予約）
        AddEntry(12, "観戦制御", "1四半期・連続・標準・高速。停止条件、役員復帰予約。",
            () => Open(new WatchView(Note).Root));
        // 根拠: fullgame-flow.md「### H13 人事稟議の候補比較」の節（固定候補と一括人事の影響を確認→元の稟議）
        AddEntry(13, "人事稟議の候補比較", "固定候補と一括人事の影響を確認し、元の稟議へ。",
            () => Open(new CompareView(Back, () => Note("差し戻す")).Root));
        // 根拠: fullgame-flow.md 表「主タブと奥の画面」の「条件プレビュー・差し戻し理由・保留確認」の行（原案／変更後／差分。原画面へ戻る）
        AddEntry(14, "条件プレビュー", "原案・変更後・差分を見て、原画面へ戻る。",
            () => Open(BuildJudge(JudgeFace.Condition)));
        // 根拠: 同じ表の行（差し戻し理由の面・JudgeFace.Return）
        AddEntry(15, "差し戻し理由", "原案・変更後・差分を見て、原画面へ戻る。",
            () => Open(BuildJudge(JudgeFace.Return)));
        // 根拠: 同じ表の行（保留確認の面・JudgeFace.Hold）
        AddEntry(16, "保留確認", "原案・変更後・差分を見て、原画面へ戻る。",
            () => Open(BuildJudge(JudgeFace.Hold)));
        // 根拠: 共通部品の見本（開発用・本編には出さない）。値は docs/ui/tokens.md
        AddEntry(17, "共通部品", "窓・紙・札・ボタン・吹き出し・タブ・表の行と状態。",
            () => Open(new PartsSampleView().Root));
        // 演出の入口（SceneEntry・開発版だけ）。選ぶと新しいゲームを、その演出が通常の流れで起こる直前の状態で始める（ユーザーの答え 5323ae73）
        if (onSceneEntry != null)
            AddEntry(18, "演出の入口", "演出の直前の状態から新しいゲームを始める。",
                () => Open(BuildSceneEntries(onSceneEntry)));
    }

    private static VisualElement BuildSceneEntries(Action<string> onSceneEntry)
    {
        var screen = Box("gallery");
        screen.Add(Text("演出の入口", "gallery__heading"));
        screen.Add(Text("押すと新しいゲームが始まる。説明の操作をすると、通常の流れでその演出に入る。", "gallery__sub"));
        for (var i = 0; i < SceneEntry.All.Count; i++)
        {
            var e = SceneEntry.All[i];
            AddEntry(screen, i, e.Label, e.HowTo, () => onSceneEntry(e.Name));
        }
        return screen;
    }

    // 根拠: fullgame-flow.md 表「主タブと奥の画面」の「集計中／不成立通知」の行（入力を直列化。不成立なら該当案件へ）
    private VisualElement BuildProgress(bool failure)
    {
        var view = new ProgressView(() => Note("稟議を開いて決め直す"));
        if (failure) view.ShowFailure();
        return view.Root;
    }

    // 根拠: fullgame-flow.md 表「主タブと奥の画面」の「条件プレビュー・差し戻し理由・保留確認」の行（一度に開くのは 1 面・JudgeFace）
    private VisualElement BuildJudge(JudgeFace face)
    {
        return new JudgeView(face, Back).Root;
    }

    // 根拠: なし（一通りの段・未裏取り）。一覧の上に 1 つだけ重ね、開き直すときは前の画面を外す
    private void Open(VisualElement screen)
    {
        Back();
        _shown = screen;
        _root.Add(screen);
        // 根拠: なし（一通りの段・未裏取り）。閉じる手段の無い画面にも戻れるよう、開いた画面の上の左上角に常に重ねる。左下では観戦制御（WatchView）の下の帯の最初のボタンに重なったため左上にした（ビルド 352 の撮影）
        _backButton = Btn("← 見本の一覧", Back, "gallery__back");
        _root.Add(_backButton);
    }

    // 根拠: なし（一通りの段・未裏取り）。開いている画面と戻るボタンを外して一覧に戻る
    private void Back()
    {
        if (_shown != null && _shown.parent != null) _shown.RemoveFromHierarchy();
        if (_backButton != null && _backButton.parent != null) _backButton.RemoveFromHierarchy();
        _shown = null;
        _backButton = null;
    }

    // 根拠: なし（一通りの段・未裏取り）。行き先を変える押しは見本では動かさず、押したことだけを返す
    private void Note(string pressed)
    {
        _note.text = "（見本）" + pressed + "を押しました";
        _root.Add(_note);
    }

    // 根拠: なし（一通りの段・未裏取り）。2 列・行の寸法は一覧の見やすさの決め
    private void AddEntry(int index, string name, string description, Action open) => AddEntry(_root, index, name, description, open);

    private static void AddEntry(VisualElement parent, int index, string name, string description, Action open)
    {
        var entry = Btn(string.Empty, open, "gallery__entry");
        Place(entry, index % 2 == 0 ? Column0Left : Column1Left, RowTop + RowStep * (index / 2), EntryWidth, EntryHeight);
        entry.Add(Text(name, "gallery__entry-name"));
        entry.Add(Text(description, "gallery__entry-desc"));
        parent.Add(entry);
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

    // 画面の名前と説明は設計書の言葉のまま出す（やさしい言葉への置き換えを止める）
    private static Label Text(string value, string classNames)
    {
        var label = new Label(value);
        label.pickingMode = PickingMode.Ignore;
        AddClasses(label, "gallery__text " + classNames + " " + Terms.NoConvertClass);
        return label;
    }

    private static Button Btn(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text };
        AddClasses(button, classNames);
        return button;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }
}
