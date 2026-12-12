using System;
using System.Collections.Generic;
using Carrier.Core.Governance;
using UnityEngine;
using UnityEngine.UIElements;

// 全画面の上の帯（DEC-097・scratch/dec097/astra-header.md の共通①〜④）。座標は 960×540 基準で固定。
// 項目は Label＋Clickable ではなく Button（Label＋Clickable は実機で押せなかった）。
public static class AppHeader
{
    // 行き先: hq meeting map docs record proposals circulation office hr
    public static Action<string> Navigate;
    // 情報・統計を節を指定して開く（節は 0 会社・1 財務）。登録は MeetingController
    public static Action<int> NavigateToInfoSection;
    public static Action<string> ReferenceRequested;
    // 本社（ReferenceRequested を持つ画面）の外で帯の年度計画・財務の札を押したときの口。MeetingController が置く
    public static Action<string> DefaultReferenceRequested;
    private static Action<string> ReferenceOpener => ReferenceRequested ?? DefaultReferenceRequested;

    // 表示の期（7年度 第1四半期 の形）。ID に使うときは GameRun.PeriodKey を使う
    public static string Period => GameRun.PeriodLabel;
    // 自社の名前。既定はオープニング・序章と同じ「あけぼの通信」で、開始の確認（FoundingView）の候補から切り替えられる（タスク 20261119-e767ea10 の k15）
    public const string DefaultCompanyName = "あけぼの通信";
    // 日本語以外は、社名の欄（10 字）と社章に収まる短い訳の名（20261201-d623f9db）
    public static string DefaultName => L.IsJapanese ? DefaultCompanyName : L.T("あけぼの通信", "社名の既定");
    private static string _companyName;
    public static string CompanyName { get => _companyName ?? DefaultName; set => _companyName = value; }
    public const string OperatorRole = "代表取締役社長";

    public static IReadOnlyList<string> StoryDismissalConditions => DismissalConditions;

    public static string CashText() => CashText(HqProposalView.CashCapacity, HqProposalView.BeginningCash, HqProposalView.ReservedCash);

    // 値は今の状態をそのまま並べ、単位は金額のすぐ横に付ける。値は計算せず状態から受け取る。
    // 根拠: ユーザーの感想 2026-11-10（空きがあるので別記しなくてよい）を、research/money-terms-quarters-direction.md:208「単位を金額の横に付ける点は支える」が裏づける
    // 現金を先に大きく、使える額と確保済みは括弧の中に小さく（「現金 51億5,000万ドル（使える額：40.0億ドル｜確保済み：11.5億ドル）」。使える額と確保済みは億ドルのまま・ユーザーの答え 58597ec2）・タスク 20261118-73e1fe2c）。全角の空きで札の 2 つの段に分ける
    public static string CashText(float capacity, float cash, float reserved) => L.F("現金 {0}　（使える額：{1}ドル｜確保済み：{2}ドル）", Money.Dollars(cash), Units.Oku(Money.ShowOkuFine(Money.ShownUsable(capacity, cash, reserved))), Units.Oku(Money.ShowOkuFine(reserved)));

    // W は日本語の幅、Wide はほかの言語の幅（訳は日本語より長く、日本語の幅のままでは字が縮んで隣の札と 1 つの札に読めた・予告の検収 shots-v7）。
    // 主タブの Wide は社名の欄の右（272）と年度計画の札（586）の間に収める
    private static readonly (string Label, string Id, int X, int W, int Wide)[] MainItems =
    {
        // 「経営会議」は置かない: 会議へは本社の「経営会議を開く」から入る（ユーザー指示 2026-10-15）
        (L.T("本社"), "hq", 292, 64, 70), (L.T("全国地図"), "map", 356, 88, 96),
        // 「記録」は置かない: 期中に見せられる記録が無く、過去・期末の新聞は読ませない（ユーザーの答え・タスク f96baa79 の 5）
        (L.T("情報・統計"), "docs", 444, 102, 110)
    };

    private static readonly (string Label, string Id, int X, int W, int Wide)[] SubItems =
    {
        // 回覧のタブは置かない（回覧は本社の机の束で読む・帯から開くと台帳が「回覧はありません」と食い違った・ユーザーの指示 20261121-f0c011c2）
        (L.T("稟議"), "proposals", 12, 52, 76), (L.T("社内"), "office", 64, 52, 76),
        (L.T("人事情報"), "hr", 116, 80, 92)
    };

    private static readonly (string Label, string Id, int X, int W, int Wide)[] MapSubItems =
    {
        (L.T("全国"), "map", 12, 52, 76), (L.T("サービスエリア"), "area", 64, 100, 124)
    };

    // 隣り合う札の間の空き。札の地と縁が接すると、2 つの札の字が 1 つの札に読めた（予告の検収 shots-v7 の 6〜8 コマ）
    private const int NavGap = 6;

    private static int Width((string Label, string Id, int X, int W, int Wide) item) => L.IsJapanese ? item.W : item.Wide;

    // 保存の札「✓ 保存済み」は出さない。自動保存（AutoSave）は期の始めに 1 回だけで期中の決裁は保存しないので、帯の札で「保存済み」と告げると嘘になる。保存の範囲と帯の札は未決（k95・20261209-8a5e11ed の逆起こし A1・A3）
    private const string SavedStatusText = "✓ 保存済み";

    // 第二帯の項目は「本社」のときだけ。ほかの画面は BuildTitled を使う。
    public static VisualElement Build(string selectedMain, string selectedSub)
    {
        var root = BuildTop(selectedMain);
        var second = Abs(new VisualElement(), "ah__second");
        second.Add(Abs(new VisualElement(), "ah__second-line"));
        foreach (var item in SubItems)
        {
            var button = NavButton(item.Label, item.Id, item.Id == selectedSub, "ah__sub");
            Place(button, item.X, Width(item));
            second.Add(button);
        }
        second.name = "ah-second";
        LayoutNavigationItems(second, SubItems, 12);
        AddCash(second, root);
        root.Add(second);
        return root;
    }

    public static VisualElement BuildMap(string selectedSub)
    {
        var root = BuildTop("map");
        var second = Abs(new VisualElement(), "ah__second");
        second.Add(Abs(new VisualElement(), "ah__second-line"));
        foreach (var item in MapSubItems)
        {
            var button = NavButton(item.Label, item.Id, item.Id == selectedSub, "ah__sub");
            Place(button, item.X, Width(item));
            second.Add(button);
        }
        second.name = "ah-second";
        LayoutNavigationItems(second, MapSubItems, 12);
        AddCash(second, root);
        root.Add(second);
        return root;
    }

    // 序章の帯: 本社と全国地図の 2 つだけ（情報・統計・期・計画・現金・保存の札は出さない）。行き先は go が受ける（本編の Navigate は使わない）
    public static VisualElement BuildPrologue(string selectedMain, Action<string> go)
    {
        var root = new VisualElement { name = "appHeader" };
        root.AddToClassList("ah");
        var sheet = Resources.Load<StyleSheet>("Common/AppHeader");
        if (sheet == null) Debug.LogWarning("AppHeader: AppHeader.uss could not be loaded from Resources.");
        else root.styleSheets.Add(sheet);
        var top = Abs(new VisualElement(), "ah__top");
        top.name = "ah-top";
        foreach (var item in MainItems)
        {
            if (item.Id == "docs") continue;
            var button = NavButton(item.Label, item.Id, item.Id == selectedMain, "ah__main", go);
            Place(button, item.X, Width(item));
            top.Add(button);
        }
        LayoutNavigationItems(top, MainItems, 292);
        root.Add(top);
        return root;
    }

    // 第二帯を見出し 1 つにする画面用（項目列は出さない。onBack があるときは左に戻るボタンを足す）。
    // 根拠: docs/showcase/ui-policy.md 原則 11（別の場所を見てから戻ると元の場所の同じ位置に戻る）・62 行（戻る・閉じるをゲーム全体でそろえる）
    public static VisualElement BuildTitled(string selectedMain, string title, string backText = null, Action onBack = null)
    {
        var root = BuildTop(selectedMain);
        var second = Abs(new VisualElement(), "ah__second");
        second.Add(Abs(new VisualElement(), "ah__second-line"));
        if (onBack != null) second.Add(Abs(new Button(onBack) { text = backText }, "ah__back"));
        var heading = Abs(new Label(title) { pickingMode = PickingMode.Ignore }, "ah__issue");
        Place(heading, onBack != null ? 136 : 12, 248);
        second.Add(heading);
        AddCash(second, root);
        root.Add(second);
        return root;
    }

    // 新聞・取締役会の帯。期末は行き先のない一本道なので、上の帯を置かない。
    public static VisualElement BuildSpecial(string selectedMain, string backText, Action onBack, string issue,
        string rightText)
    {
        var root = new VisualElement { name = "appHeader" };
        root.AddToClassList("ah");
        root.AddToClassList("ah--special");
        var sheet = Resources.Load<StyleSheet>("Common/AppHeader");
        if (sheet == null) Debug.LogWarning("AppHeader: AppHeader.uss could not be loaded from Resources.");
        else root.styleSheets.Add(sheet);
        var second = Abs(new VisualElement(), "ah__second");
        second.Add(Abs(new VisualElement(), "ah__second-line"));
        // onBack が null なら戻るボタンを置かない（期末の新聞から期中の経営会議へは戻れない・タスク f96baa79 の 5）
        if (onBack != null) second.Add(Abs(new Button(onBack) { text = backText }, "ah__back"));
        var issueLabel = Abs(new Label(issue), "ah__issue");
        if (onBack == null) issueLabel.style.left = 12;
        second.Add(issueLabel);
        // 新聞・取締役会・結果・決裁規程は保存の札を文字列で渡すので、ここで空にする（上の SavedStatusText の理由）
        if (rightText == SavedStatusText) rightText = string.Empty;
        second.Add(Abs(new Label(rightText), "ah__right"));
        root.Add(second);
        return root;
    }

    // 第二帯の選択の印だけを付け替える。回覧の窓は机の上の層で画面が変わらないため、窓の開閉に合わせて呼ぶ（F1）
    public static void SetSub(VisualElement header, string selectedSub)
    {
        foreach (var item in SubItems)
            header.Q<Button>("nav-" + item.Id)?.EnableInClassList("ah__sub--sel", item.Id == selectedSub);
    }

    public static void SetCash(VisualElement header, string text)
    {
        var cash = header.Q("ah-cash");
        if (cash == null) return;
        var parts = text.Split('　');
        var slots = cash.Query<VisualElement>(className: "ah__cash-slot").ToList();
        for (var i = 0; i < parts.Length && i < slots.Count; i++)
        {
            slots[i].Clear();
            slots[i].RemoveFromClassList("ah__cash-slot--changing");
            var label = new Label(parts[i]) { userData = parts[i], pickingMode = PickingMode.Ignore };
            label.AddToClassList("ah__cash-part");
            slots[i].Add(label);
        }
    }

    public static void ShowCashChange(VisualElement header, string before, string after, bool reservedChanged, bool capacityChanged)
    {
        var cash = header.Q("ah-cash");
        if (cash == null) return;
        var beforeParts = before.Split('　');
        var afterParts = after.Split('　');
        var slots = cash.Query<VisualElement>(className: "ah__cash-slot").ToList();
        for (var i = 0; i < slots.Count && i < afterParts.Length; i++)
        {
            // 承認で動くのは使える額と確保済み（2 つ目の段）。現金は期末まで動かない
            if (i != 1 || (!capacityChanged && !reservedChanged)) continue;
            AnimateCashSlot(slots[i], beforeParts[i], afterParts[i]);
        }
        cash.schedule.Execute(() => SetCash(header, after)).StartingIn(300);
    }

    private static void AnimateCashSlot(VisualElement slot, string before, string after)
    {
        slot.Clear();
        slot.AddToClassList("ah__cash-slot--changing");
        var oldValue = new Label(before) { pickingMode = PickingMode.Ignore };
        oldValue.AddToClassList("ah__cash-part");
        var newValue = new Label(after) { pickingMode = PickingMode.Ignore };
        newValue.AddToClassList("ah__cash-part");
        newValue.AddToClassList("ah__cash-part--incoming");
        slot.Add(oldValue);
        slot.Add(newValue);
        slot.experimental.animation.Start(0f, 1f, 300, (_, t) =>
        {
            oldValue.style.translate = new Translate(0, -18f * t);
            newValue.style.translate = new Translate(0, 18f * (1f - t));
        });
    }

    private static double FirstNumber(string text)
    {
        var match = System.Text.RegularExpressions.Regex.Match(text, @"\d+(\.\d+)?");
        return match.Success ? double.Parse(match.Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
    }

    // 金の札の 2 段の中身は CashText が決める。
    private static void AddCash(VisualElement second, VisualElement root)
    {
        second.Add(BuildCash(root));
    }

    private static VisualElement BuildCash(VisualElement header)
    {
        var referenceAvailable = ReferenceOpener != null;
        VisualElement cash = referenceAvailable
            ? Abs(new Button(() => ReferenceOpener?.Invoke("finance")) { text = string.Empty }, "ah__cash")
            : Abs(new VisualElement { pickingMode = PickingMode.Ignore }, "ah__cash");
        if (!referenceAvailable) cash.AddToClassList("ah__reference-unavailable");
        cash.name = "ah-cash";
        var parts = CashText().Split('　');
        for (var i = 0; i < parts.Length; i++)
        {
            var slot = new VisualElement { pickingMode = PickingMode.Ignore };
            slot.AddToClassList("ah__cash-slot");
            if (i == 0) slot.AddToClassList("ah__cash-slot--primary");
            var part = new Label(parts[i]) { userData = parts[i], pickingMode = PickingMode.Ignore };
            part.AddToClassList("ah__cash-part");
            slot.Add(part);
            cash.Add(slot);
        }
        // 押すと財務の説明が開くのに、使える額・確保済みの意味が分からないと毎回言われた（ab268〜272）。段の外に置くので SetCash で消えない
        if (referenceAvailable)
        {
            // 灰色の字だけでは見落とされた（ab273）
            var hint = new Label(L.T("？")) { pickingMode = PickingMode.Ignore };
            hint.AddToClassList("ah__cash-hint");
            cash.Add(hint);
        }
        return cash;
    }

    private const string SettingsName = "ah-settings";
    private static readonly HashSet<IPanel> SettingsHooked = new();

    private static void OpenSettings(IPanel panel)
    {
        var host = panel?.visualTree;
        if (host != null) TitleView.OpenSettingsOn(host.childCount > 0 ? host[0] : host, inGame: true);
    }

    // 設定は、帯の上に何か（止まった幕・閉じない窓）が被っていても社章の場所を押せば開く（進行不能の逃げ道・最終確認 20261117-08de1504 の k47）。
    // 押しを画面の根で先に受け、見えている社章の範囲なら設定を開いて、下の要素へは渡さない
    private static void HookSettings(IPanel panel)
    {
        if (panel == null || !SettingsHooked.Add(panel)) return;
        // 押したときは下の要素へ渡さないだけにし、開くのと音は離したときだけ（音は離したときだけ・タスク 20261118-11f110f2）
        var pressed = false;
        bool Hit(Vector2 position)
        {
            var tree = panel.visualTree;
            if (tree.Q("settingsOverlay") != null) return false;
            foreach (var button in tree.Query<Button>(SettingsName).ToList())
                if (Shown(button) && button.worldBound.Contains(position)) return true;
            return false;
        }
        panel.visualTree.RegisterCallback<PointerDownEvent>(evt =>
        {
            pressed = Hit(evt.position);
            if (pressed) evt.StopPropagation();
        }, TrickleDown.TrickleDown);
        panel.visualTree.RegisterCallback<PointerUpEvent>(evt =>
        {
            var wasPressed = pressed;
            pressed = false;
            if (!wasPressed || !Hit(evt.position)) return;
            evt.StopPropagation();
            Sfx.Play(Sfx.Cue.Click);
            OpenSettings(panel);
        }, TrickleDown.TrickleDown);
    }

    // 自分と親のどれかが隠れていれば見えていない（隠れた画面に残った帯の社章で開かない）
    private static bool Shown(VisualElement element)
    {
        if (element.panel == null) return false;
        for (var e = element; e != null; e = e.parent)
            if (e.resolvedStyle.display == DisplayStyle.None || e.resolvedStyle.visibility == Visibility.Hidden || e.resolvedStyle.opacity <= 0f) return false;
        return true;
    }

    private static VisualElement BuildTop(string selectedMain)
    {
        var root = new VisualElement { name = "appHeader" };
        root.AddToClassList("ah");
        var sheet = Resources.Load<StyleSheet>("Common/AppHeader");
        if (sheet == null) Debug.LogWarning("AppHeader: AppHeader.uss could not be loaded from Resources.");
        else root.styleSheets.Add(sheet);
        var top = Abs(new VisualElement(), "ah__top");
        top.name = "ah-top";
        // 開始の確認で選んだ社章を帯の左端に小さく出す（根拠: docs/showcase/structure-fixes.md 案 A「帯の左端の小さな社章の絵」・fable-review code2-desk B-2）。絵は EmblemView が描くので USS に角丸は書かない
        // 社章を押すと設定の紙（画面の言葉）が開く（ゲームの中の設定の入口・最終確認 20261117-08de1504 の k39）
        var emblem = Abs(new EmblemView(Emblem.Frame, Emblem.Mark, Emblem.Color), "ah__emblem");
        var settings = Abs(new Button(() => OpenSettings(root.panel)) { text = string.Empty }, "ah__settings");
        settings.name = SettingsName;
        settings.RegisterCallback<AttachToPanelEvent>(evt => HookSettings(evt.destinationPanel));
        settings.Add(emblem);
        top.Add(settings);
        // 会社名と操作資格（仕様 C01 の帯の要素のうち、54 点の 219 で出すと決めた 2 つ）。社章と主タブの間の空きに置く
        top.Add(Abs(new Label(CompanyName) { pickingMode = PickingMode.Ignore }, "ah__company"));
        top.Add(Abs(new Label(OperatorRole) { pickingMode = PickingMode.Ignore }, "ah__role"));
        foreach (var item in MainItems)
        {
            var button = NavButton(item.Label, item.Id, item.Id == selectedMain, "ah__main");
            Place(button, item.X, Width(item));
            top.Add(button);
        }
        LayoutNavigationItems(top, MainItems, 292);
        // 帯の上段は期中の画面だけ（決算の後の画面は BuildSpecial が別に組む）
        var period = Abs(new VisualElement(), "ah__period");
        var periodName = Abs(new Label(Period), "ah__period-line");
        periodName.AddToClassList("ah__period-line--name");
        period.Add(periodName);
        var periodState = Abs(new Label(L.T("四半期中")), "ah__period-line");
        periodState.AddToClassList("ah__period-line--state");
        period.Add(periodState);
        top.Add(period);
        // 社章だけでは設定の入口と分からなかった（判断票 20261118-7688a166 の設定のひとこと）。帯の右端に歯車の札を足す。同じ名前で HookSettings の逃げ道にも入る
        var gear = Abs(new Button(() => OpenSettings(root.panel)) { text = string.Empty }, "ah__gear");
        gear.name = SettingsName;
        top.Add(gear);
        top.Add(BuildPlanTag(root));
        root.Add(top);
        return root;
    }

    // 年度計画の読み出し（Core の FiscalPlanView）。渡す世界は GameRun.ReadWorld。期が無いとき（見本の画面）は null
    public static FiscalPlanView Plan => CoreLoop.PlanOf(GameRun.ReadWorld);

    // 柱の達成の語（GS:31-35 の 100・80 の幅を見込みに当てる。goal-display.md 19 の 3 つの印）
    public const string OnTrackWord = "達成見込み";
    public const string TightWord = "ぎりぎり";
    public const string LateWord = "未達見込み";

    // 段階の語（GS §1.3 の段階名。平常は GS §1.3 の札の緑＝達成見込み）
    public static string StageWord(int stage) =>
        stage == 1 ? L.T("懸念") : stage == 2 ? L.T("予告") : stage == 3 ? L.T("最終通知") : stage == 4 ? L.T("解職議案") : OnTrackWord;

    // 判定の語（GS:31-35 の判定の 3 つ。0 達成・1 ぎりぎり・2 未達）
    public static string VerdictWord(int verdict) => verdict == 0 ? L.T("達成") : verdict == 1 ? L.T("ぎりぎり") : L.T("未達");

    // 札の 2 行（段階と判定までの期）
    public static (string Name, string Status, string Period) AnnualPlanTag
    {
        get
        {
            var plan = Plan;
            if (plan == null) return (L.T("年度計画"), string.Empty, string.Empty);
            // 16 期を閉じて続けるかを選ぶ前は、世界にはもう中期経営計画の目標が決まっているが、続けると決まるまで札は年度計画のまま出す。判定までの期の代わりに今すること（40 期のレビュー P2-1）
            if (GameRun.AtGate) return (L.T("年度計画"), StageWord(plan.Stage), L.T("続けるかを選ぶ"));
            // 1 年目も判定するので「慣らしの年（数えません）」とは書かない（判断 20261118-77c7ec16）
            var period = L.F("判定まであと{0}四半期", plan.QuartersToJudgment);
            return (PlanNameOf(plan), StageWord(plan.Stage), period);
        }
    }

    public static string PlanNameOf(FiscalPlanView plan) => plan?.IsMidterm == true ? L.T("中期経営計画") : L.T("年度計画");
    // 文の中で計画を指す語。中計の間は「中計」（16 期の関所で続けると決まるまでは上の帯と同じく年度計画のまま）
    public static string PlanWordOf(FiscalPlanView plan) => plan?.IsMidterm == true && !GameRun.AtGate ? L.T("中計") : L.T("年度計画");

    public static string PlanBaseLabel(FiscalPlanView plan) =>
        plan?.IsMidterm == true ? L.T("中計の基準") : BaseYearLabel(plan?.NextYearIndex ?? 0);

    // 柱の数は慣らしの年は 1 本、翌年度から 2 本、上場の次の年度から 3 本（FiscalPlanView.PillarCount）
    public static IReadOnlyList<PlanPillar> PlanPillars
    {
        get
        {
            var plan = Plan;
            return plan == null ? new List<PlanPillar>() : PillarsOf(plan.Pillars, plan.PillarCount);
        }
    }

    // 柱の並び（今の計画か、年度末に閉じた年度の柱 GameRun.ClosedYearPillarsOf）を表示用の字にする
    public static IReadOnlyList<PlanPillar> PillarsOf(FiscalPillarView[] pillars, int count)
    {
        var list = new List<PlanPillar>();
        for (var i = 0; i < count; i++)
        {
            var pillar = pillars[i];
            var valid = pillar.ForecastValid;
            list.Add(new PlanPillar(
                L.F("目標{0}", PillarNumbers[i]), PillarName(pillar.Id), PillarUnit(pillar.Id),
                PillarValue(pillar.Id, pillar.B), PillarValue(pillar.Id, pillar.T),
                valid ? PillarValue(pillar.Id, pillar.X) : "—",
                valid ? ((int)CoreLoop.FxValueOf(pillar.Achievement.Raw)).ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty,
                valid ? PillarWord(pillar) : string.Empty,
                pillar.T <= pillar.B));
        }
        return list;
    }

    private static readonly string[] PillarNumbers = { "①", "②", "③" };

    // 柱は Core の FiscalPlanParams の番号（1 売上・2 EBITDA・3 ROE。案 D・20261122-70a69eed）
    public static string PillarName(int id) => id == 1 ? L.T("売上") : id == 2 ? "EBITDA" : "ROE";

    // 売上と EBITDA は年の額（億ドル・新聞と同じ換算）・ROE は %（FiscalPillarView の定義・GS §1.2）
    private static string PillarUnit(int id) => id == 3 ? "%" : L.T("ドル");

    private static string PillarValue(int id, long raw) =>
        id == 3
            ? CoreLoop.FxValueOf(raw).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
            : Money.ShowCu(raw);

    // 基準 b を取った年度末（「基準」が何か分からないと言われた・タスク 20261118-73e1fe2c）。b は 1 年目の始め（前の年度末）に取り、
    // 1 年目の終わり以降は 3 年度ごとに取り直す（docs/core/fiscal-plan.md「b は 3 年度固定」）。8 年度なら 7 年度末＝昨年度末
    public static string BaseYearLabel(int yearIndex)
    {
        var baseIndex = yearIndex <= 0 ? -1 : 3 * ((yearIndex - 1) / 3);
        // 創業から始めた対局の 1 年目は基準が 1年度より前（創業の時点の 0）。「0年度末」と出て存在しない年を指した（検収 20261208-0bdcbdf0 の 1）
        if (GameRun.YearOfIndex(baseIndex) < 1) return L.T("創業時");
        return L.F("{0}年度末", GameRun.YearOfIndex(baseIndex));
    }

    private static string PillarWord(FiscalPillarView pillar)
    {
        var achievement = CoreLoop.FxValueOf(pillar.Achievement.Raw);
        return achievement >= 100 ? OnTrackWord : achievement >= 80 ? TightWord : LateWord;
    }

    // 柱（Core の柱の番号 1〜3）の印が未達見込みか。画面の印と同じ判定（PillarWord）を使う
    public static bool PillarLate(int id)
    {
        var plan = Plan;
        if (plan == null) return false;
        for (var i = 0; i < plan.PillarCount; i++)
        {
            var pillar = plan.Pillars[i];
            if (pillar.Id == id) return pillar.ForecastValid && PillarWord(pillar) == LateWord;
        }

        return false;
    }

    // 出典: docs/governance/goal-system.md（年度末の判定）
    public const string PlanJudgement = "年度末の取締役会で判定";


    // 経路 B の懸念（前の年度末に立つ・段階 1）の議長の一言。取締役会の台詞と本社の年度計画の紙で同じ文を使う
    // 根拠: docs/governance/goal-system.md §1.3（別経路の段落「直前に段階 1 と同じ懸念の通知」）・§4.1 の予告の台詞の型
    public const string LossConcernSpeech = "営業赤字が続いています。次の年度も赤字だと、解職の議案が出ます。";

    // unityroom 版の 4 年度（16 期）の間、年度計画の紙に常に出す上場までの道のりと解職までの段階（muse が「上場条件がどこにも無い」と読んだ・20261205-bbbb5d8e）。
    // 上場の行は ShortTerm.Judge（慣らしの年を除く未達の年度が 0 で終えれば勝ち・1 以上は準備未了）、解職の行は goal-system.md §1.3 の段階の表。信任値と票は出さない（同 §1.3 の通知の出所）。
    // 幅は窓の本文 600px・16px で測った（最長 575px）。続けた後（中計）は出さない
    public static string[] ShowcaseRoadLines(FiscalPlanView plan)
    {
        if (plan == null || plan.IsMidterm || GameRun.ReadWorld?.ShowcaseTermEnabled != true) return Array.Empty<string>();
        // 慣らしの 1 年目は勝ち負けに数えない（判断 20261205-6efa2912 の A）。数える年度は ShortTerm.ShowcaseScoredYears
        const int years = ShortTerm.ShowcaseScoredYears;
        var road = plan.MissedYears > 0
            ? L.F("上場まで　未達の年度があり、{0} 期で終えると準備の途中。続ければ最長10年", ShortTerm.ShowcaseCheckpointPeriods)
            : plan.IsTrainingYear
                ? L.F("上場まで　1年目は慣らし。続く{0}年度とも年度計画を達成で上場の申請へ", years)
                : L.F("上場まで　慣らしの後の{0}年度で達成 {1} / {2}。{3} 年度とも達成で上場の申請へ", years, (ShortTerm.ScoredYears(plan.JudgedYears) - plan.MissedYears), years, years);
        var dismissal = plan.Stage switch
        {
            1 => L.T("解職まで　懸念。年度末に未達で、取締役に不信があると予告が出ます"),
            2 => L.T("解職まで　予告。次の年度末も未達なら、解職の議案が出ます"),
            3 => L.T("解職まで　最終通知。この年度末も未達なら、解職の議案が出ます"),
            4 => L.T("解職まで　解職の議案が出ています（取締役会で採決）"),
            _ => plan.IsTrainingYear ? L.T("解職まで　平常。1 年目は未達でも予告は出ません") : L.T("解職まで　平常。年度末に未達で、取締役に不信があると予告が出ます"),
        };
        return new[] { road, dismissal };
    }

    // 通常版の勝ちまでの道のり（FR-113・game-design.md §12.1: 上場を保ち、全国シェアの首位を 12 四半期続ける）。年度計画の窓に常に出す
    // （首位かどうかと残りの期数が画面に無かった・桜井さんレビュー 12/10 の §3「目標は目の前に」）。幅は窓の本文 600px・16px で測った（最長 410px）
    public static string[] NormalRoadLines()
    {
        var s = GameRun.ReadWorld;
        if (s == null || !GameRun.Start.IsNormalEdition || s.ShowcaseTermEnabled) return Array.Empty<string>();
        if (s.CampaignAchievedTick.HasValue) return new[] { L.T("勝ちまで　達成した。会社はこのまま続く") };
        int target = Carrier.Core.Campaign.CampaignJudgment.LeadStreakTargetTicks;
        int streak = Carrier.Core.Campaign.CampaignJudgment.Fr113Condition3StreakTicks(s);
        if (Carrier.Core.Campaign.CampaignJudgment.IsShareLeader(s))
            return new[] { streak >= target ? L.T("勝ちまで　首位の条件は満たした。上場すると勝ち") : L.F("勝ちまで　全国シェアの首位を {0} / {1} 四半期続けている", streak, target) };
        // 首位でない間は、一番大きい AI との差と今の順位（同率は首位でないので、同じシェアの AI は前に数える）
        decimal mine = ShareOf(s, 0), best = 0m;
        int ahead = 0;
        for (int c = 1; c < s.CompaniesArr.Length; c++)
        {
            if (!s.CompaniesArr[c].Active) continue;
            decimal share = ShareOf(s, c);
            if (share > best) best = share;
            if (share >= mine) ahead++;
        }
        var rounded = Math.Round(best - mine, 1, MidpointRounding.AwayFromZero) + 0.0m;
        // 同率（表示が 0.0pt）は「あと 0pt」と言わず、並んでいると言う
        if (rounded <= 0m) return new[] { L.F("勝ちまで　全国シェアの首位に並んでいる（今 {0}位）", ahead + 1) };
        var gap = rounded.ToString(System.Globalization.CultureInfo.InvariantCulture) + "pt";
        return new[] { L.F("勝ちまで　全国シェアの首位まで あと {0}（今 {1}位）", gap, ahead + 1) };
    }

    // 全国シェア（%）。Core の NationalShare（Fx）を % の decimal に
    private static decimal ShareOf(Carrier.Core.Model.WorldState s, int c)
        => (decimal)Carrier.Core.Politics.AuctionValuation.NationalShare(s, c).Raw * 100m / Carrier.Core.Model.Fx.OneRaw;

    // 柱 1 本の表示用の文字（数の表記は PlanPillars が指標ごとに作る）。達成度は整数の % の文字
    public sealed class PlanPillar
    {
        public readonly string Label;
        public readonly string Name;
        public readonly string Unit;
        public readonly string BaseText;
        public readonly string TargetText;
        public readonly string NowText;
        public readonly string Achievement;
        public readonly string State;
        // 目標が基準以下の年は、目標を保てば達成（ROE の上限・Core の AnnualReview.Achievement の保つ目標・20261120-40fcba5e）。「基準 83 → 目標 80」を下げる目標と読ませない
        public readonly bool Keep;
        public string TargetShown => With(TargetText) + (Keep ? L.T("以上") : string.Empty);
        // 数に単位を言語の語順で付ける（ドルは「{0}ドル」の型・en は「$1.5B」）
        public string With(string number) => Units.WithUnit(number, Unit);

        public PlanPillar(string label, string name, string unit, string baseText, string targetText, string nowText, string achievement, string state, bool keep)
        {
            Keep = keep;
            Label = label;
            Name = name;
            Unit = unit;
            BaseText = baseText;
            TargetText = targetText;
            NowText = nowText;
            Achievement = achievement;
            State = state;
        }
    }

    // 解職の条件（GS §1.2 の判定・§1.3 の段階・GS:41-52 の発議と別経路。数字と語は GS のまま）
    private static readonly string[] DismissalConditions =
    {
        L.T("・未達が残り、不信の取締役がいる"),
        L.T("　→ 予告"),
        L.T("・予告中の年度の第3四半期に、まだ8割未満"),
        L.T("　→ 最終通知"),
        L.T("・解消されていない未達が2回で、予告後の年度末に過半数の取締役が不信"),
        L.T("　→ 解職の議案"),
        L.T("・ぎりぎりは未達の数も予告も残り、達成で解除"),
        L.T("・営業赤字が3年度続く／直近5年度の通算が赤字／使える現金が営業費用の0.75四半期分未満"),
        L.T("　→ 直前に懸念の通知が出ていれば、解職の議案（通知は前の年度末に出る）")
    };

    // 「やること」札を置く幅（x 624〜788）が無いので、年度計画札の読み物の中に統合してある
    private static VisualElement BuildPlanTag(VisualElement header)
    {
        var referenceAvailable = ReferenceOpener != null;
        VisualElement tag = referenceAvailable
            ? Abs(new Button(() => ReferenceOpener?.Invoke("plan")) { text = string.Empty }, "ah__plan")
            : Abs(new VisualElement { pickingMode = PickingMode.Ignore }, "ah__plan");
        if (!referenceAvailable) tag.AddToClassList("ah__reference-unavailable");
        var plan = AnnualPlanTag;
        var name = PlanPart(new Label(plan.Name), "ah__plan-rest", 176);
        name.AddToClassList("ah__plan-rest--name");
        tag.Add(name);
        // 2 行目は「印・柱の見込みの語｜判定まであと N 期」（タスク 20261118-73e1fe2c のユーザーの指摘）。語は柱の見込みから決める:
        // 全部達成見込み＝✓緑「達成見込み」・全部未達見込み＝×赤「未達見込み」・ほか（どれかが未達見込みかぎりぎり）＝▲黄。予告以上（段階 2〜4）は段階の語を×赤で出す（赤は不可逆な事実と注意・fullgame-flow.md H9 317 行）。
        // 印は Fluent UI System Icons の素材（Assets/Art/Icons）。「判定まであと N 期」の色は変えない
        var row = new VisualElement { pickingMode = PickingMode.Ignore };
        row.AddToClassList("ah__plan-status");
        var (word, level) = PlanForecast();
        // 見込みがまだ無い（期の初めで柱が測れない）ときは印と語を出さず、判定までの期だけ
        if (word.Length > 0)
        {
            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("ah__plan-icon");
            icon.AddToClassList("ah__plan-icon--" + level);
            row.Add(icon);
            var wordLabel = new Label(word) { pickingMode = PickingMode.Ignore };
            wordLabel.AddToClassList("ah__plan-word");
            wordLabel.AddToClassList("ah__plan-word--" + level);
            row.Add(wordLabel);
        }
        if (plan.Period.Length > 0 && (Plan == null || Plan.Stage != 4))
        {
            var period = new Label((word.Length > 0 ? L.T("｜") : string.Empty) + plan.Period) { pickingMode = PickingMode.Ignore };
            period.AddToClassList("ah__plan-period");
            row.Add(period);
        }
        tag.Add(row);
        return tag;
    }

    // 札の見込みの語と色の段（ok 緑・warn 黄・ng 赤）。測れない柱は数えない。柱が無いときは段階の語
    public static (string Word, string Level) PlanForecast()
    {
        var plan = Plan;
        if (plan != null && plan.Stage >= 2) return (StageWord(plan.Stage), "ng");
        var states = new List<string>();
        foreach (var pillar in PlanPillars)
            if (pillar.State.Length > 0) states.Add(pillar.State);
        if (states.Count == 0) return (string.Empty, "none");
        if (states.TrueForAll(s => s == OnTrackWord)) return (OnTrackWord, "ok");
        if (states.TrueForAll(s => s == LateWord)) return (LateWord, "ng");
        return (states.Contains(LateWord) ? LateWord : TightWord, "warn");
    }

    private static VisualElement PlanRow()
    {
        var row = new VisualElement { pickingMode = PickingMode.Ignore };
        row.AddToClassList("ah__plan-row");
        return row;
    }

    private static Label PlanPart(Label label, string className, int w)
    {
        label.pickingMode = PickingMode.Ignore;
        label.AddToClassList(className);
        label.style.width = w;
        return label;
    }

    private static Button NavButton(string label, string id, bool selected, string kind, Action<string> go = null)
    {
        // 選択中も押せば移る（回覧・社内・人事情報から「本社」、サービスエリアから「全国地図」で戻る。押して何も起きないボタンを置かない・UI-POLICY 原則 7）
        var button = new Button(() =>
        {
            if (HqProposalView.IsDecisionCommitPending) return;
            if (go != null) go(id);
            else Navigate?.Invoke(id);
        }) { text = label, name = "nav-" + id };
        Abs(button, kind);
        button.AddToClassList("ah__btn");
        if (selected) button.AddToClassList(kind + "--sel");
        return button;
    }

    private static void LayoutNavigationItems(VisualElement host, (string Label, string Id, int X, int W, int Wide)[] items, int startX)
    {
        if (host == null) return;
        var x = startX;
        foreach (var item in items)
        {
            var button = host.Q<Button>("nav-" + item.Id);
            if (button == null) continue;
            button.style.left = x;
            x += Width(item) + NavGap;
        }
    }

    private static void Place(VisualElement element, int x, int w)
    {
        element.style.left = x;
        element.style.width = w;
    }

    private static T Abs<T>(T element, string className) where T : VisualElement
    {
        element.AddToClassList("ah__abs");
        element.AddToClassList(className);
        if (element is Button) element.AddToClassList("uss-hover");
        return element;
    }
}
