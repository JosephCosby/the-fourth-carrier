using System;
using System.Collections.Generic;
using System.Globalization;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

// 情報・統計（上の帯の「情報・統計」＝ docs）。読むだけの画面で、ここの操作は経営の状態を変えない。
// 根拠: fullgame-flow.md 表 26 行（読むだけで経営状態を変えない）・表 104 行（会社・設備・財務・市場・料金・承認のルールの資料・未作成）
// 座標は 960×540 基準。数字は Core の世界（GameRun.ReadWorld）と FinancialStatements から読み、世界が無いときは「未集計」・「未取得」を出す。
// 閉じるのは上の帯の行き先で行う（場所の画面と同じ）。紙の × は置かない。
public sealed class InfoView
{
    private const float ShelfLeft = 16f;
    private const float ShelfTop = 96f;
    private const float ShelfWidth = 180f;
    private const float ShelfHeight = 44f;
    private const float ShelfStep = 50f;
    private const float PaperLeft = 212f;
    private const float PaperTop = 88f;
    private const float PaperWidth = 732f;
    private const float PaperHeight = 396f;

    // 財務の三表（節 1）の配置（紙の中の座標）。
    // P/L・B/S の明細の領域（FinanceListTop から固定の行の上まで）は通常の期で R-03 の下限 190px を満たす。前期が無い期は表の下の注の 1 行ぶん（14px）短く、この下限を下回る（根拠: docs/showcase/rationale.md（タスク 20261104-bee31831 の節））。
    private const int FinanceSection = 1;
    private const float FinanceTableLeft = ContentLeft;
    // 数字 3 列（当期・前期・増減）は各 144（根拠なし（案）・astra-design-g3.md）。名前列は表の幅の残り
    private const float FinanceNumberWidth = 144f;
    // 明細の縦バーの幅（Info.uss の .info__fin-scroll .unity-scroll-view__vertical-scroller と同じ値）。
    private const float FinanceScrollerWidth = 24f;
    private const float FinanceListWidth = ContentRight - ContentLeft;
    private const float FinanceTableWidth = FinanceListWidth - FinanceScrollerWidth;
    private const float FinanceNameWidth = FinanceTableWidth - 3f * FinanceNumberWidth;
    // P/L・B/S の表は幅 440・数値 3 列を各 72 にし、右に比べる図を置く（決め A・タスク 20261105-9844860a）。C/F は全幅のまま
    private const float SplitListWidth = 440f;
    private const float SplitNumberWidth = 72f;
    private const float SplitTableWidth = SplitListWidth - FinanceScrollerWidth;
    private const float SplitNameWidth = SplitTableWidth - 3f * SplitNumberWidth;
    public const string FinanceChartName = "infoFinanceChart";
    private const float ChartLeft = 472f;
    private const float ChartWidth = 244f;
    private const float ChartTop = FinanceListTop;

    // 財務の表の列と縦の位置。C/F は全幅（従来どおり）、P/L・B/S は幅 440 と右の図
    private struct FinColumns
    {
        public float List;
        public float Table;
        public float Name;
        public float Number;
        public float CaptionWidth;
        public float CaptionTop;
        public float CaptionHeight;
        public float HeadTop;
        public float HeadHeight;
        public float RuleTop;
    }

    private static readonly FinColumns FullColumns = new FinColumns
    {
        List = FinanceListWidth, Table = FinanceTableWidth, Name = FinanceNameWidth, Number = FinanceNumberWidth,
        CaptionWidth = FinanceNameWidth, CaptionTop = FinanceHeadTop, CaptionHeight = FinanceHeadHeight,
        HeadTop = FinanceHeadTop, HeadHeight = FinanceHeadHeight, RuleTop = FinanceRuleTop,
    };

    private static readonly FinColumns SplitColumns = new FinColumns
    {
        List = SplitListWidth, Table = SplitTableWidth, Name = SplitNameWidth, Number = SplitNumberWidth,
        CaptionWidth = SplitListWidth, CaptionTop = 44f, CaptionHeight = 31f,
        HeadTop = 75f, HeadHeight = 17f, RuleTop = 92f,
    };

    private const float FinanceTabTop = 18f;
    private const float FinanceTabHeight = 26f;
    private const float FinanceHeadTop = 48f;
    // 単位の文（12px）の 2 行ぶんと余白。
    private const float FinanceHeadHeight = 40f;
    private const float FinanceRuleTop = 90f;
    private const float FinanceListTop = 94f;
    // Info.uss の .info__fin-row と同じ高さ。
    private const float FinanceRowHeight = 20f;
    private const float FinanceFixedRowHeight = 22f;
    private const float FinanceBottomMargin = 6f;
    // 一番下の注の行（丸め）。根拠: 表の数字どうしの引き算が合うこと（ui-policy の画面の整合）・PM 裁定（review-fs R-05・E3）。注の慣行（決算短信の端数の注）は出典未確認
    private const float FinanceNoteHeight = 16f;
    private const string RoundingNote = "百万ドル未満を四捨五入して表示しているため、合計や増減が合わないことがあります。";
    // 前期の記録が無い期（開始時点の表）だけ、丸めの注の上に 1 行出す（根拠: docs/showcase/rationale.md（タスク 20261104-bee31831 の節））
    private const string NoPriorNote = "前四半期の記録はまだありません（第2四半期から出ます）。";
    // 行内の説明の字の下げ幅（名前の字より内側）
    private const float ExplainIndent = 28f;
    private const string RoundingName = "端数処理";
    private const string OpenMark = "▼ ";
    private const string ClosedMark = "▶ ";
    private static readonly string[] FinanceTabNames = { L.T("損益計算書"), L.T("貸借対照表"), L.T("キャッシュ・フロー計算書") };
    private static readonly float[] FinanceTabLeft = { ContentLeft, ContentLeft + 114f, ContentLeft + 228f };
    private static readonly float[] FinanceTabWidth = { 110f, 110f, 200f };
    private static readonly FinancialStatements.Kind[] FinanceKinds =
    {
        FinancialStatements.Kind.ProfitAndLoss,
        FinancialStatements.Kind.BalanceSheet,
        FinancialStatements.Kind.CashFlow,
    };

    // 頁送りを廃止した本文の左右の余白（根拠なし（案）・docs/showcase/rationale.md の info-turn の節）
    private const float ContentLeft = 16f;
    private const float ContentRight = PaperWidth - 16f;

    // 根拠: 少数行だけの節を統合（会社＋設備・市場＋料金）＝ ui-policy.md 原則 11・4（案・コメント #26〜#28）。「承認のルール」は入口のボタンと戻る先の名と同じ語（terms-consistency.md）
    private static readonly string[] SectionNames = { L.T("会社・設備"), L.T("財務"), L.T("市場・料金"), L.T("決裁規程"), L.T("政権・規制") };
    private static string CompanyName => AppHeader.CompanyName;
    // 「未取得」の説明は 1 頁 1 回だけ、頁の題の下に置く（どの行にも属さない位置。行の右に置くと、その行だけの説明に読まれるため・タスク 20261102-485bee6d）。値の字は「未取得」のまま（GameRunCheck.Info.cs が値の字で数える）。
    // 根拠: 未取得の値は「未取得」・0 で埋めない（docs/showcase/fullgame-flow.md 64 行）・空の状態は何で空かを平易に書く（inventory-pass3-sources.md A06）
    private const string UnavailableNote = "未集計は0ではありません。";
    private const float UnavailableNoteTop = 53f;
    private const float UnavailableNoteHeight = 18f;

    // 市場・料金。補足は紙の 2 行（y 52〜84）、表は矩形（16,88,700,292）に常に出す
    // 根拠: 基本設計の画面一覧 I10「料金・シェアの市場×セグメント表」（docs/design-origin/96-ui-inventory.md 72 行）・地域の市場シェアの表（rationale.md の市場・料金の表の行・coffee-inc2-interiors.md 21 行）。注の「—」「未集計」は 113 行の根拠と同じ
    private const float MarketNotesTop = 52f;
    private const float MarketNoteStep = 16f;
    private const float MarketTableTop = 88f;
    private const float MarketHeadHeight = 28f;
    private const float MarketRowHeight = 44f;
    private const float MarketNameWidth = 112f;
    private const float MarketColLeft = 128f;
    // 社の列の幅の上限: 7 字の社名の 84px に左右の余白（MarketValueInset 8）を足した 100
    private const float MarketColMaxWidth = 100f;
    private const float MarketValueInset = 8f;
    private const float MarketShareTop = 4f;
    private const float MarketPriceTop = 22f;
    private const float MarketValueHeight = 18f;
    private static readonly string[] MarketNotes =
    {
        L.T("各社の欄は、上段がシェア、下段が料金（1加入者・1四半期のドル）です。"),
        L.T("—：未参入　未集計：データなし　算出不可：市場に加入者がいない"),
    };

    private readonly Action _openRules;
    private readonly VisualElement _root;
    private readonly VisualElement _sheet;
    private readonly Button[] _shelfButtons = new Button[SectionNames.Length];
    private int _page;
    // 財務の節の中身（タブ・表）の入れ物と、選んでいるタブ（0 損益・1 貸借・2 キャッシュ・フロー）
    private VisualElement _financeHost;
    private int _financeTab;
    private FinColumns _cols = FullColumns;
    // 行内の説明（行 Button → 説明の文）。表の再構築で作り直す
    private readonly Dictionary<Button, string[]> _explanations = new Dictionary<Button, string[]>();

    public VisualElement Root => _root;

    // openRules は「承認のルール」（既存の RulesView）を開く処理。firstSection は最初に開く節（0 が会社・設備・1 が財務）。
    public InfoView(Action openRules, int firstSection = 0)
    {
        _openRules = openRules;
        _root = Box("info");
        // 地は社内の画面と同じ白樺の木目（ユーザーの v40 の指摘・地の色は USS の surface-ground）
        WoodGrain.Apply(_root);
        ScreenTag.Mark(_root, 21, "情報・統計");
        _root.name = "infoView";
        var stylesheet = Resources.Load<StyleSheet>("Info/Info");
        if (stylesheet == null)
            Debug.LogWarning("InfoView: Info.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);

        // 下地は単色（部屋を作るタスクは無い・fable-review B-5）
        var room = Box("info__room-slot");
        room.name = "room-slot--archive";
        room.pickingMode = PickingMode.Ignore;
        _root.Add(room);

        // 根拠: AppHeader.cs の MainItems（「情報・統計」＝ docs）・fullgame-flow.md 表 104 行
        _root.Add(AppHeader.BuildTitled("docs", L.T("情報・統計")));

        // 根拠: docs/showcase/ui-policy.md「このゲームでの決まり」（本当に仕事をしている感覚にする・操作の部品はその部屋の物）・fullgame-flow.md 表 104 行（節の一覧）
        var board = Box("info__board");
        Place(board, 8f, 88f, 196f, 396f);
        board.pickingMode = PickingMode.Ignore;
        _root.Add(board);
        for (var i = 0; i < SectionNames.Length; i++)
        {
            var index = i;
            var shelf = Btn(SectionNames[i], () => ShowPage(index), "info__shelf");
            Place(shelf, ShelfLeft, ShelfTop + ShelfStep * i, ShelfWidth, ShelfHeight);
            _shelfButtons[i] = shelf;
            _root.Add(shelf);
        }

        // 根拠: docs/showcase/ui-policy.md 原則 2（書類は物）・全画面の型 1（机の上で読む主の紙は層 1 で暗くしない）
        var plate = Box("info__plate");
        Place(plate, PaperLeft + 3f, PaperTop + 4f, PaperWidth, PaperHeight);
        plate.pickingMode = PickingMode.Ignore;
        _root.Add(plate);
        _sheet = Box("info__sheet");
        Place(_sheet, PaperLeft, PaperTop, PaperWidth, PaperHeight);
        _root.Add(_sheet);

        // 根拠: docs/ui/README.md 部品 C02（下部の進行帯）・Rules.uss の .rules__footer（top 492）と同じ位置・ui-policy.md 画面の文 4（案内の一言は社長）
        var footer = Box("info__footer");
        var line = President.Line(L.T("資料は読むだけ。"));
        line.style.left = 12f;
        line.style.top = 0f;
        footer.Add(line);
        _root.Add(footer);

        ShowPage(firstSection);
    }

    private void ShowPage(int index)
    {
        _page = Math.Max(0, Math.Min(index, SectionNames.Length - 1));
        for (var i = 0; i < _shelfButtons.Length; i++)
            _shelfButtons[i].EnableInClassList("info__shelf--sel", i == _page);
        _sheet.Clear();
        // 紙の題は棚の札と同じ語（同じ物に別の語を当てない・虎の巻 terms-consistency.md）。財務の節は題の段をタブに使い、三表の明細の高さを取る
        if (_page != FinanceSection) AddAt(Text(_page == 0 ? CompanyName : SectionNames[_page], "info__page-title"), ContentLeft, 22f, ContentRight - ContentLeft, 30f);
        BuildPage(_page);
    }

    private void BuildPage(int index)
    {
        switch (index)
        {
            case 0: BuildCompany(); break;
            case 1: BuildFinance(); break;
            case 2: BuildMarket(); break;
            case 3: BuildSystem(); break;
            case 4: BuildRegime(); break;
        }
    }

    private void BuildCompany()
    {
        // 根拠: PersonRoster.cs（朝倉 透・社長）
        AddRow(72f, L.T("社長"), PersonNames.Show("朝倉 透"));
        // 株主の割合（タスク 20261119-eaed34cb）。Core は友好保有 F_s と発行済み S だけを持ち（docs/core/data-model.md #42・#43・FR-116）、3 者の内訳は画面で割る（ShareholderLines）
        var (major, others) = ShareholderLines();
        AddRow(108f, L.T("株主"), major, ruleOffset: 44f);
        // 蒼穹キャピタルが出資に使う組合の名を下に添える（ユーザーの指摘・判断 20261119-8ba58d7c の付記・characters.md）
        AddAt(Text(major == L.T("未集計") ? others : L.T(FundName) + (others.Length == 0 ? string.Empty : "　" + others), "info__note"), 200f, 130f, 460f, 18f);
        AddRow(160f, L.T("加入者"), L.F("{0}人", Units.Man(CoreLoop.SubscribersManTextOf(GameRun.ReadWorld))));
        // 根拠: docs/core/economy.md:893-920（FR-719）・WorldState.RatingArr。Core に見通しは無いため格付だけを出す。
        AddRow(194f, L.T("信用格付"), CoreLoop.RatingTextOf(GameRun.ReadWorld), ruleOffset: 48f);
        // 根拠: docs/core/economy.md §6.2 の表（S&P 2012 事業×財務）・FR-719「算出根拠を UI で確認できる」
        // 内訳は「事業 普通 × 財務 非常に重い → B」の文では読めなかった（20261202-5c23c528 の B33・人「言い換えでは解決しない」）。2 本の 6 段の目盛りで見せる。表の外（デフォルト中・債務超過）は文のまま
        var basis = CoreLoop.RatingBasisOf(GameRun.ReadWorld);
        if (basis.HasValue)
        {
            AddRatingMeter(L.T("事業の強さ"), basis.Value.Business, CoreLoop.BusinessWordOf(basis.Value.Business), 200f, 218f, 100f);
            AddRatingMeter(L.T("財務の軽さ"), basis.Value.Financial, CoreLoop.FinancialWordOf(basis.Value), 444f, 218f, ContentRight - 578f);
        }
        else AddAt(Text(CoreLoop.RatingBasisTextOf(GameRun.ReadWorld), "info__note"), 200f, 218f, ContentRight - 200f, 18f);
        // 設備の段は、一番下の罫と紙の下辺の間を左右の余白（16px）と同じにする高さに置く（紙の高さ 396）
        AddHeading(250f, L.T("設備"));
        // 設備は始まりから持つので未取得と出さない（判断 20261119-8ba58d7c の付記）。局数は Core の敷設セル数（局の物量 ÷ C_new(G_0)・economy.md §4.5）。
        // 経年（EquipAge）は始まりで 0 にしてあり（EstablishedStart）創業 7 年目の会社の話と合わないので出さない
        AddRow(284f, L.T("今の局数"), StationCountText(GameRun.ReadWorld), true);
        AddRow(316f, L.T("増強の計画"), ApprovedNetworkText(), true);
        AddRow(348f, L.T("人口カバー率"), GameRun.ReadWorld == null ? L.T("未集計") : CoreLoop.NationalCoverageTextOf(GameRun.ReadWorld), true);
        if (GameRun.ReadWorld == null) AddAt(Text(UnavailableNote, "info__note"), ContentLeft, UnavailableNoteTop, ContentRight - ContentLeft, UnavailableNoteHeight);
    }

    // 株主は蒼穹キャピタル・朝倉・榎本の 3 者だけ（上場前は 3 者で 100%）。朝倉と榎本で発行済みの 3 分の 1 を超えて持ち（会社法 309 条 2 項の特別決議を一人で止められる・朝倉が株主総会で外されない理由）、朝倉が多く榎本は補助（タスク 20261118-58597ec2 のユーザーの指摘）。
    // 上場後の市場の株主（S − F_s）の分は蒼穹キャピタルが手放した物とし、創業の 2 人の持分は発行済みに対して変えない（友好保有が 2 人の分を下回るときだけ縮める）。人と出資の筋は docs/showcase/characters.md
    private const string FundName = "（蒼穹インフラ7号投資事業有限責任組合）";

    // 自社の局数（全市場・全世代の局の物量の和 ÷ C_new(G_0)・切り捨て。Core の被覆と同じ数え方）。無ければ「なし」
    private static string StationCountText(WorldState world)
    {
        if (world == null) return L.T("未集計");
        long total = 0;
        for (var m = 0; m < Dim.Markets; m++)
            for (var g = 0; g < Dim.Gens; g++)
                total += world.Stations[WorldState.IdxCMG(MapRegions.Player, m, g)].Raw;
        var cells = total / Carrier.Core.Economy.NetworkPhysics.CNewG0;
        return cells <= 0 ? L.T("なし") : L.F("{0}局", Units.Count(cells));
    }

    private const decimal AsakuraShare = 28m;
    private const decimal EnomotoShare = 10m;

    // 1 段目は 3 者、2 段目は上場後の市場の株主。世界が無いか株数が 0 なら未取得
    public static (string Major, string Others) ShareholderLines()
    {
        var world = GameRun.ReadWorld;
        if (world == null || world.S[MapRegions.Player] <= 0) return (L.T("未集計"), string.Empty);
        var friendly = Math.Min(100m, (decimal)world.FriendlyShares[MapRegions.Player] * 100m / world.S[MapRegions.Player]);
        // 友好保有が創業の 2 人の分に満たないときだけ 2 人を同じ比で縮める
        var founders = Math.Min(1m, friendly / (AsakuraShare + EnomotoShare));
        var asakura = AsakuraShare * founders;
        var enomoto = EnomotoShare * founders;
        string Pct(decimal v) => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
        var major = L.F("蒼穹キャピタル {0}・朝倉 透 {1}・{2} {3}", Pct(friendly - asakura - enomoto), Pct(asakura), BoardMainInput.Shared.PersonName("enomoto"), Pct(enomoto));
        return (major, friendly < 100m ? L.F("市場の株主（上場後）{0}", Pct(100m - friendly)) : string.Empty);
    }

    // 増強の計画（承認済みの混雑の緩和・圏外の拡大・価値の向上の数）。情報・統計と地図の全国集計がこの 1 つの式で出す（rv-map-info 5）。世界が無いときは未取得
    public static string ApprovedNetworkText()
    {
        var world = GameRun.ReadWorld;
        if (world == null) return L.T("未集計");
        var count = 0;
        foreach (var proposal in world.Governance.Proposals)
            if (proposal.Status == ProposalStatus.Approved &&
                (proposal.Kind == ProposalKind.CongestionRelief || proposal.Kind == ProposalKind.OutOfCoverageExpansion || proposal.Kind == ProposalKind.ValueUpgrade)) count++;
        return count == 0 ? L.T("なし") : L.F("{0}件", count);
    }

    // 財務の節: 三表（損益計算書・貸借対照表・キャッシュ・フロー計算書）をタブで切り替える。
    // 根拠: 発注書の決めたこと 2(a)・3・5・8。表の数字は FinancialStatements が作る（この画面では計算しない）
    private void BuildFinance()
    {
        _financeHost = new VisualElement();
        _financeHost.pickingMode = PickingMode.Ignore;
        AddAt(_financeHost, 0f, 0f, PaperWidth, PaperHeight);
        FillFinance();
    }

    private void SelectFinanceTab(int index)
    {
        _financeTab = index;
        FillFinance();
    }

    // タブ・列見出し・固定の合計は動かさず、明細の領域だけを作る（固定の行は明細の下に置く）
    private void FillFinance()
    {
        _financeHost.Clear();
        _explanations.Clear();
        _cols = FinanceKinds[_financeTab] == FinancialStatements.Kind.CashFlow ? FullColumns : SplitColumns;
        for (var i = 0; i < FinanceTabNames.Length; i++)
        {
            var index = i;
            var tab = Btn(FinanceTabNames[i], () => SelectFinanceTab(index), "info__btn info__tab");
            tab.EnableInClassList("info__tab--sel", i == _financeTab);
            Place(tab, FinanceTabLeft[i], FinanceTabTop, FinanceTabWidth[i], FinanceTabHeight);
            _financeHost.Add(tab);
        }

        if (!FinancialStatements.TryShown(out var current, out var prior)) return;
        var shown = FinancialStatements.Visible(FinancialStatements.Rows(FinanceKinds[_financeTab], current, prior), ScreenTag.Enabled);
        var fixedRows = new List<StatementRow>();
        var scrolled = new List<StatementRow>();
        foreach (var row in shown)
        {
            if (row.IsFixed) fixedRows.Add(row);
            else scrolled.Add(row);
        }

        // 列見出し（固定）。左に単位と当期・前期の期の名（前期が無いときは「—」）、右に当期・前期・増減
        // 根拠: docs/showcase/rationale.md 314 行（単位の行）
        var caption = Text(L.F("単位：百万ドル（100＝1億ドル）\n今Q {0}　前Q {1}", FinancialStatements.HeaderOf(current), FinancialStatements.HeaderOf(prior)), "info__fin-caption");
        Place(caption, FinanceTableLeft, _cols.CaptionTop, _cols.CaptionWidth, _cols.CaptionHeight);
        _financeHost.Add(caption);
        AddFinanceHead(L.T("今Q"), 0);
        AddFinanceHead(L.T("前Q"), 1);
        AddFinanceHead(L.T("増減"), 2);
        var headRule = Box("info__rule");
        Place(headRule, FinanceTableLeft, _cols.RuleTop, _cols.Table, 1f);
        _financeHost.Add(headRule);

        // 説明のある行は ▶ で行の直下に開く。説明専用の欄は置かず、明細と同じ縦スクロールに入れる。丸めの注は表末尾の「端数処理」の行
        var items = new List<VisualElement>();
        var headings = new List<bool>();

        foreach (var row in scrolled)
        {
            items.Add(Explained.TryGetValue(row.Name, out var lines) && !row.IsHeading ? ExplainRow(row, lines) : FinanceRow(row));
            headings.Add(row.IsHeading);
        }

        items.Add(ExplainRow(RoundingName, new[] { RoundingNote }));
        headings.Add(false);

        // 一番下に前期の注（前期が無い期だけ）。その上に固定の合計、明細は残りの高さでスクロールする（固定の行の数で決まる）
        var priorLines = prior == null ? HqProposalView.WrapLines(NoPriorNote, _cols.Table) : new List<string>();
        var priorTop = PaperHeight - FinanceBottomMargin - FinanceNoteHeight * priorLines.Count;
        var fixedTop = priorTop - 4f - FinanceFixedRowHeight * fixedRows.Count;
        // 根拠: docs/showcase/rationale.md の C/F の行（期末残高の位置）。P/L・B/S の固定の合計の位置は変えない（review-fs R-04〜R-07）
        if (FinanceKinds[_financeTab] == FinancialStatements.Kind.CashFlow)
            fixedTop = Math.Min(fixedTop, FinanceListTop + FinanceRowHeight * items.Count + 6f);
        // 最後の行を半分だけ見せないよう、明細の表示の高さは行の高さの整数倍にする（領域は変えない）。最下段が見出しなら見出しごと下へ送る（稟議の紙と同じ式）
        var listRegion = fixedTop - 6f - FinanceListTop;
        var listHeight = HqProposalView.PaperWindowHeight(listRegion, FinanceRowHeight, headings);
        var scroll = new ScrollView(ScrollViewMode.Vertical);
        scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        // 行の途中で止まらないよう、スクロールは行の高さの倍数に揃える（HqProposalView.NewLineScroll と同じ作り）
        scroll.mouseWheelScrollSize = FinanceRowHeight;
        scroll.verticalScroller.valueChanged += value =>
        {
            var high = scroll.verticalScroller.highValue;
            if (high <= 0f) return;
            var snapped = Mathf.Min(Mathf.Round(value / FinanceRowHeight) * FinanceRowHeight, high);
            if (!Mathf.Approximately(snapped, value)) scroll.verticalScroller.value = snapped;
        };
        scroll.AddToClassList("info__fin-scroll");
        Place(scroll, FinanceTableLeft, FinanceListTop, _cols.List, listHeight);
        foreach (var item in items) scroll.Add(item);
        _financeHost.Add(scroll);

        if (fixedRows.Count > 0)
        {
            var fixedRule = Box("info__rule");
            Place(fixedRule, FinanceTableLeft, fixedTop - 3f, _cols.Table, 1f);
            _financeHost.Add(fixedRule);
        }

        for (var i = 0; i < fixedRows.Count; i++)
        {
            var line = FinanceRow(fixedRows[i]);
            Place(line, FinanceTableLeft, fixedTop + FinanceFixedRowHeight * i, _cols.Table, FinanceFixedRowHeight);
            _financeHost.Add(line);
        }

        for (var i = 0; i < priorLines.Count; i++)
        {
            var priorNote = Text(priorLines[i], "info__fin-note");
            Place(priorNote, FinanceTableLeft, priorTop + FinanceNoteHeight * i, _cols.Table, FinanceNoteHeight);
            _financeHost.Add(priorNote);
        }

        if (FinanceKinds[_financeTab] != FinancialStatements.Kind.CashFlow) BuildFinanceChart(FinanceKinds[_financeTab], current, prior);
    }

    private void AddFinanceHead(string value, int column)
    {
        var label = Text(value, "info__fin-head");
        Place(label, FinanceTableLeft + _cols.Name + _cols.Number * column, _cols.HeadTop, _cols.Number, _cols.HeadHeight);
        _financeHost.Add(label);
    }

    // P/L・B/S の箱の図（ur87 の最終確認でユーザーが示した図の形）。B/S は左に資産・右に負債と純資産を積む箱を前期末と今期末で並べ、
    // P/L は左に売上・右に費用と利益を積む箱を今期だけ出す。高さは額に比べ（B/S の 2 つの箱は同じ縮尺）、損と債務超過は小さい側の下に積む。値は表と同じ行を読むだけ
    private void BuildFinanceChart(FinancialStatements.Kind kind, StatementSnapshot current, StatementSnapshot prior)
    {
        var rows = FinancialStatements.Rows(kind, current, prior);
        var chart = new VisualElement { name = FinanceChartName, pickingMode = PickingMode.Ignore };
        chart.style.position = Position.Absolute;
        Place(chart, ChartLeft, ChartTop, ChartWidth, ChartHeight);
        _financeHost.Add(chart);
        var title = Text(kind == FinancialStatements.Kind.ProfitAndLoss ? L.T("今四半期の売上と費用（百万ドル）") : L.T("資産と負債・純資産（百万ドル）"), "info__chart-head");
        Place(title, ChartLeft, _cols.HeadTop, ChartWidth, _cols.HeadHeight);
        _financeHost.Add(title);
        var separator = Box("info__rule");
        Place(separator, ChartLeft - 8f, _cols.CaptionTop, 1f, ChartTop + ChartHeight - _cols.CaptionTop);
        _financeHost.Add(separator);

        if (kind == FinancialStatements.Kind.ProfitAndLoss)
        {
            var sales = ChartRowOf(rows, "P-01", string.Empty);
            var net = ChartRowOf(rows, "P-20", string.Empty);
            if (sales == null || net == null || sales.Current <= 0) { AddChartNote(chart, L.T("未集計")); return; }
            var cost = sales.Current - net.Current;
            var scale = BoxHeight / (double)Math.Max(sales.Current, cost);
            var left = new List<(string, long, string)> { (L.T("売上"), sales.Current, "sales") };
            var right = new List<(string, long, string)> { (L.T("費用"), cost, "cost") };
            if (net.Current >= 0) right.Add((L.T("利益"), net.Current, "profit"));
            else left.Add((L.T("損失"), -net.Current, "loss"));
            AddAccountBox(chart, L.T("今Q"), (ChartWidth - PlBoxWidth) / 2f, PlBoxWidth, scale, left, right);
            return;
        }

        var assets = ChartRowOf(rows, string.Empty, L.T("資産合計"));
        var liabilities = ChartRowOf(rows, string.Empty, L.T("負債合計"));
        var equity = ChartRowOf(rows, string.Empty, L.T("純資産合計"));
        if (assets == null || liabilities == null || equity == null) { AddChartNote(chart, L.T("未集計")); return; }
        var hasPrior = prior != null && assets.HasPrior;
        double max = Math.Max(assets.Current, liabilities.Current);
        if (hasPrior) max = Math.Max(max, Math.Max(assets.Prior, liabilities.Prior));
        if (max <= 0) { AddChartNote(chart, L.T("未集計")); return; }
        var bsScale = BoxHeight / max;
        if (hasPrior) AddBalanceBox(chart, L.T("前Q末"), 0f, bsScale, assets.Prior, liabilities.Prior, equity.Prior);
        AddBalanceBox(chart, hasPrior ? L.T("今Q末") : L.T("今Q末（前Qは無し）"), hasPrior ? BsBoxWidth + BsBoxGap : (ChartWidth - BsBoxWidth) / 2f, bsScale, assets.Current, liabilities.Current, equity.Current);
    }

    private const float ChartHeight = 290f;
    private const float BoxTop = 22f;
    private const float BoxHeight = 240f;
    private const float BsBoxWidth = 112f;
    private const float BsBoxGap = 20f;
    private const float PlBoxWidth = 180f;

    private static void AddBalanceBox(VisualElement chart, string caption, float x, double scale, long assets, long liabilities, long equity)
    {
        var left = new List<(string, long, string)> { (L.T("資産"), assets, "asset") };
        var right = new List<(string, long, string)> { (L.T("負債"), liabilities, "liability") };
        if (equity >= 0) right.Add((L.T("純資産"), equity, "equity"));
        else left.Add((L.T("債務超過"), -equity, "loss"));
        AddAccountBox(chart, caption, x, BsBoxWidth, scale, left, right);
    }

    // 左右 2 列の箱。列ごとに上から部分を積む。部分の中に名前と額を置き、低くて入らない部分は名前だけ・さらに低ければ字を置かない
    private static void AddAccountBox(VisualElement chart, string caption, float x, float width, double scale, List<(string Name, long Value, string Kind)> left, List<(string Name, long Value, string Kind)> right)
    {
        var head = Text(caption, "info__chart-name");
        Place(head, x, 0f, width, 18f);
        chart.Add(head);
        var half = width / 2f;
        AddAccountColumn(chart, x, half, scale, left);
        AddAccountColumn(chart, x + half, half, scale, right);
    }

    private static void AddAccountColumn(VisualElement chart, float x, float width, double scale, List<(string Name, long Value, string Kind)> parts)
    {
        var y = BoxTop;
        foreach (var part in parts)
        {
            var height = (float)Math.Max(0, part.Value * scale);
            if (height < 1f) continue;
            var box = Box("info__account info__account--" + part.Kind);
            // 利益（緑）と損失（朱）の地は共通の変数で塗る（変数は要素ごとに付く Parts.uss の :root にある）
            if (part.Kind == "profit" || part.Kind == "loss") Parts.AttachTokens(box);
            Place(box, x, y, width, height);
            if (height >= 34f)
            {
                box.Add(Text(part.Name, "info__account-name"));
                box.Add(Text(FinancialStatements.Million(part.Value), "info__account-value"));
            }
            else if (height >= 16f) box.Add(Text(part.Name, "info__account-name"));
            chart.Add(box);
            y += height;
        }
    }

    private static void AddChartNote(VisualElement chart, string text)
    {
        var note = Text(text, "info__chart-value");
        Place(note, 0f, BoxTop, ChartWidth, 16f);
        chart.Add(note);
    }

    private static StatementRow ChartRowOf(List<StatementRow> rows, string code, string name)
    {
        foreach (var row in rows)
            if (code.Length > 0 ? row.Code == code : row.Name == name) return row;
        return null;
    }

    // 行内の説明の元（P/L の USO 基金拠出・C/F の 3 区分）。文は右の説明の欄から移しただけ。B/S の使える額・確保済みは Terms.Explain の文
    // 根拠: USO は総務省「ユニバーサルサービス制度」（docs/showcase/rationale.md 財務ページの行）・C/F の出入りは CashPaths.Section の割り当て（同 CF の 3 区分の行）
    private static readonly Dictionary<string, string[]> Explained = new Dictionary<string, string[]>
    {
        [L.T("USO 基金拠出")] = new[] { L.T("全国どこでも通信を届けるための費用を、各社で分けて出すお金です。") },
        [L.T("営業活動")] = new[] { L.T("料金収入・人件費・維持費・税金・利息・制裁金など、毎四半期の本業のお金です。") },
        [L.T("投資活動")] = new[] { L.T("設備・国債・株などの買い入れと売却・償還、株の受取配当です。") },
        [L.T("財務活動")] = new[] { L.T("借入と返済、株式の発行、配当の支払い、自社株買いなどです。") },
    };

    // 説明のある行（行全体が押せる Button）。名前の頭の ▶／▼ が開閉の印
    private VisualElement ExplainRow(StatementRow row, string[] lines)
    {
        var button = NewExplainButton(lines);
        FillRow(button, row, ClosedMark);
        return button;
    }

    private VisualElement ExplainRow(string name, string[] lines)
    {
        var button = NewExplainButton(lines);
        button.Add(Cell(ClosedMark + L.T(name), _cols.Name, "info__fin-cell", TextAnchor.MiddleLeft));
        return button;
    }

    private Button NewExplainButton(string[] lines)
    {
        var button = new Button();
        button.clicked += () => ToggleExplain(button);
        AddClasses(button, "info__fin-row info__fin-toggle uss-hover");
        _explanations[button] = lines;
        return button;
    }

    // 行の直下に説明を開く／閉じる。説明の高さは行の高さ（20）の整数倍（明細のスナップと同じ刻み）
    private void ToggleExplain(Button button)
    {
        var host = button.parent;
        if (host == null || !_explanations.TryGetValue(button, out var lines)) return;
        var name = button.Q<Label>();
        if (button.userData is VisualElement open)
        {
            open.RemoveFromHierarchy();
            button.userData = null;
            button.RemoveFromClassList("info__fin-toggle--open");
            name.text = ClosedMark + name.text.Substring(OpenMark.Length);
            return;
        }

        var box = Box("info__fin-explain");
        var count = 0;
        foreach (var paragraph in lines)
        {
            foreach (var line in HqProposalView.WrapLines(Terms.Convert(paragraph), _cols.Table - ExplainIndent))
            {
                var label = Text(line, "info__fin-explain-line");
                label.AddToClassList(Terms.NoConvertClass);
                label.style.left = ExplainIndent;
                label.style.top = FinanceRowHeight * count;
                label.style.height = FinanceRowHeight;
                label.style.width = _cols.Table - ExplainIndent;
                box.Add(label);
                count++;
            }
        }

        box.style.height = FinanceRowHeight * count;
        host.Insert(host.IndexOf(button) + 1, box);
        button.userData = box;
        button.AddToClassList("info__fin-toggle--open");
        // 窓の下端の行（端数処理）を開くと説明が窓の外に出るので、見える所まで送る
        var scroll = button.GetFirstAncestorOfType<ScrollView>();
        scroll?.schedule.Execute(() => scroll.ScrollTo(box));
        name.text = OpenMark + name.text.Substring(ClosedMark.Length);
    }

    // 明細の 1 行（科目・当期・前期・増減）。見出しは名前だけ、小計と固定の合計は太字。前期が無いときは「—」
    private VisualElement FinanceRow(StatementRow row)
    {
        var line = Box("info__fin-row");
        FillRow(line, row, string.Empty);
        return line;
    }

    private void FillRow(VisualElement line, StatementRow row, string namePrefix)
    {
        line.style.flexDirection = FlexDirection.Row;
        var strong = row.IsHeading || row.IsSubtotal || row.IsFixed ? " info__fin-cell--strong" : string.Empty;
        var name = Cell(namePrefix + row.Name, _cols.Name, "info__fin-cell" + strong, TextAnchor.MiddleLeft);
        name.style.paddingLeft = row.Indent > 0 ? 12f : 0f;
        line.Add(name);
        if (row.IsHeading) return;
        line.Add(Cell(FinancialStatements.Million(row.Current), _cols.Number, "info__fin-cell" + strong, TextAnchor.MiddleRight));
        line.Add(Cell(row.HasPrior ? FinancialStatements.Million(row.Prior) : "—", _cols.Number, "info__fin-cell" + strong, TextAnchor.MiddleRight));
        line.Add(Cell(row.HasPrior ? FinancialStatements.ChangeText(FinancialStatements.DisplayedChange(row)) : "—", _cols.Number, "info__fin-cell" + strong, TextAnchor.MiddleRight));
    }

    private static Label Cell(string value, float width, string classNames, TextAnchor anchor)
    {
        var label = new Label(value) { pickingMode = PickingMode.Ignore };
        AddClasses(label, "info__body " + classNames);
        label.style.width = width;
        label.style.flexShrink = 0f;
        label.style.unityTextAlign = anchor;
        return label;
    }

    // 市場・料金: 補足と表を常に出す（根拠は MarketNotesTop の上のコメント）。行＝第1〜6市場、列＝自社・他社1〜6。自社の列だけ地を塗り、上端に線を置く
    private void BuildMarket()
    {
        for (var i = 0; i < MarketNotes.Length; i++)
            AddAt(Text(MarketNotes[i], "info__note"), ContentLeft, MarketNotesTop + MarketNoteStep * i, ContentRight - ContentLeft, MarketNoteStep);

        var world = GameRun.ReadWorld;
        // 列は自社と、この遊びで動いている会社だけ（動く社はシードで変わる。動いていない会社の名前を出さない）
        var companies = new List<int>();
        for (var c = 0; c < Dim.Companies; c++)
            if (c == 0 || (world != null && CoreLoop.CompanyActiveOf(world, c))) companies.Add(c);

        // 列の幅は表の幅を動いている社の数で分け、MarketColMaxWidth で止める。7 社のときは 84（表の右端 716）。7 字の社名（ノースウィンド）は 12px の太字で 84px あり、84 の列では枠に触れる（text_width）
        var colWidth = Math.Min(MarketColMaxWidth, (ContentRight - MarketColLeft) / companies.Count);
        var tableHeight = MarketHeadHeight + MarketRowHeight * Dim.Markets;
        AddAt(Box("info__mkt-own"), MarketColLeft, MarketTableTop, colWidth, tableHeight);
        AddAt(Box("info__mkt-own-top"), MarketColLeft, MarketTableTop, colWidth, 2f);
        var lineTops = new List<float> { MarketTableTop };
        for (var r = 0; r <= Dim.Markets; r++) lineTops.Add(MarketTableTop + MarketHeadHeight + MarketRowHeight * r);
        var tableRight = MarketColLeft + colWidth * companies.Count;
        foreach (var y in lineTops) AddAt(Box("info__rule"), ContentLeft, y, tableRight - ContentLeft, 1f);
        AddAt(Box("info__rule"), ContentLeft, MarketTableTop, 1f, tableHeight);
        for (var i = 0; i <= companies.Count; i++) AddAt(Box("info__rule"), MarketColLeft + colWidth * i, MarketTableTop, 1f, tableHeight);

        AddAt(Text(L.T("市場"), "info__mkt-head"), ContentLeft, MarketTableTop, MarketNameWidth, MarketHeadHeight);
        for (var i = 0; i < companies.Count; i++)
            AddAt(Text(WorldNames.Company(companies[i]), "info__mkt-head"), MarketColLeft + colWidth * i, MarketTableTop, colWidth, MarketHeadHeight);

        for (var m = 0; m < Dim.Markets; m++)
        {
            var top = MarketTableTop + MarketHeadHeight + MarketRowHeight * m;
            // 市場は地図の州・諸島と 1 対 1。2 行目に州の名を添える（ユーザーの指摘・タスク 20261118-73e1fe2c）
            var area = System.Array.Find(MapRegions.Areas, a => a.Market == m);
            AddAt(Text(WorldNames.Market(m) + (area == null ? string.Empty : L.F("\n（{0}）", area.Name)), "info__mkt-name"), ContentLeft, top, MarketNameWidth, MarketRowHeight);
            for (var i = 0; i < companies.Count; i++)
            {
                var cell = MarketCell(world, companies[i], m);
                var x = MarketColLeft + colWidth * i + MarketValueInset;
                var width = colWidth - 2f * MarketValueInset;
                AddAt(Text(cell.Share, "info__mkt-val"), x, top + MarketShareTop, width, MarketValueHeight);
                AddAt(Text(cell.Price, "info__mkt-val"), x, top + MarketPriceTop, width, MarketValueHeight);
            }
        }
    }

    // 市場×会社の 1 欄（上段＝シェア、下段＝料金）。会社が使われていない・未参入は「—」。市場の加入者が 0 はシェアを「算出不可」。
    // 料金は 3 区分の加入者で重みづけた平均を、Money.CuPerDollar でドルに直す（Money.Show は億ドル用）
    private static (string Share, string Price) MarketCell(WorldState world, int company, int market)
    {
        if (world == null) return (L.T("未集計"), L.T("未集計"));
        if (!CoreLoop.CompanyActiveOf(world, company) || !CoreLoop.CoverageMeetsOf(world, company, market)) return ("—", "—");
        var total = CoreLoop.MarketTotalSubsOf(world, market);
        var share = total <= 0 ? L.T("算出不可") : ShareText(CoreLoop.SubsInMarketOf(world, company, market), total);
        var price = CoreLoop.TryWeightedPriceCuOf(world, company, market, out var cu)
            ? (cu / Money.CuPerDollar).ToString("0.0", CultureInfo.InvariantCulture)
            : "—";
        return (share, price);
    }

    private static string ShareText(long subs, long total)
    {
        var percent = Math.Round((decimal)subs * 100m / total, 1, MidpointRounding.AwayFromZero);
        return percent.ToString("0.0", CultureInfo.InvariantCulture) + "%";
    }

    private void BuildSystem()
    {
        // 根拠: Common/Terms.cs の説明札「判定額」（表示は「基準額」・同ファイルの注の出典）。式は Core の今の計算（ProposalForecast.AuthorityAmount＝今四半期の支出の合計・StarterTemplates.cs）。仕様の 4 期の式（ringi-spec.md 530 行）へは DEFER(D-105)
        AddHeading(72f, L.T("基準額"));
        AddBody(100f, L.T("誰が承認するかを決める金額です。"));
        AddBody(124f, L.T("基準額＝今四半期に払う額の合計です（設備・広告・借入の元本など）。"));
        // 根拠: ringi-spec §5.1（限度額と処理余力を満たす最下位の役職者が専決）・§7.1（限度額＝表×U×割合・ProposalDelegation）
        AddBody(172f, L.T("基準額が役職の限度額までなら、その役職者が決めます（専決）。"));
        // 根拠: 発注書（制度の節は「承認のルール」〔既存の RulesView.cs へ移る入口のボタン〕）
        AddAt(Btn(L.T("決裁規程を開く"), _openRules, "info__btn"), ContentLeft, 232f, 240f, 44f);
    }

    // 今の政権と、政権で変わる率（判断 f1186c6a の 231・fullgame-flow.md の情報・統計の行）。名と率の字は CoreLoop（新聞の選挙の記事と同じ口）
    private void BuildRegime()
    {
        var world = GameRun.ReadWorld;
        if (world == null)
        {
            AddAt(Text(UnavailableNote, "info__note"), ContentLeft, UnavailableNoteTop, ContentRight - ContentLeft, UnavailableNoteHeight);
            AddRow(72f, L.T("政権"), L.T("未集計"), true);
            return;
        }
        AddRow(72f, L.T("政権"), CoreLoop.RegimeNameOf(world.Regime), ruleOffset: 44f);
        // 資料の説明は です・ます（ユーザーの指示 20261121-f0c011c2）。特徴の文は新聞の記事（常体）と共用なので、末尾の「。」をここで「です。」にする
        var trait = CoreLoop.RegimeTraitOf(world.Regime);
        AddAt(Text(L.F("{0}です。", trait.TrimEnd('。')), "info__note"), 200f, 96f, 460f, 18f);
        AddRow(124f, L.T("次の選挙"), NextElectionText(), ruleOffset: 44f);
        // 根拠: elections-and-opinion.md PL-5（得票率は決定的に算出して公開し、選挙前に UI で正確に表示する）。世論は確定までに動くので「今の世論なら」の見込みと書く。選挙のない任期（unityroom 版）では出さない
        if (NextElectionPeriod() > 0)
            AddAt(Text(L.F("今の世論なら　{0}", CoreLoop.RegimeSharesText(CoreLoop.PollPercentsOf(world), true)), "info__note"), 200f, 148f, 460f, 18f);
        AddHeading(176f, L.T("政権で変わる率"));
        AddRow(206f, L.T("USO 基金への拠出"), CoreLoop.UsoRateTextOf(world.Regime, world.Difficulty));
        AddRow(238f, L.T("法人税率"), CoreLoop.TaxRateTextOf(world.Regime));
        AddRow(270f, L.T("料金の上限"), CoreLoop.PriceCapTextOf(world.Regime, world.Difficulty));
        AddAt(Text(L.T("政権が替わると、上の率も変わります。"), "info__note"), ContentLeft, 310f, ContentRight - ContentLeft, 18f);
        // 審理と制裁（regulation.md §4.5 の規制パネルの「審理中の事案」と「制裁ラダーの現在段」・REG-15 で見通しは出さない）。
        // 紙は 396px なので見出しを置かず、罫線を 24 に詰めて 2 行だけ（新しい画面にせず見るだけの頁に置く・ui-policy 原則 10）
        AddRow(340f, L.T("審理中"), RulingText(world), ruleOffset: 24f);
        AddRow(368f, L.T("制裁の段"), SanctionText(world), ruleOffset: 24f);
    }

    private static string RulingText(WorldState world)
    {
        foreach (var c in world.RulingActive)
            if (!c.Resolved)
            {
                // 開いた理由の公開の値があれば、種別の名の代わりに値を出す（k76。値の語が種別を言う）。幅 460px に収めるため、確定の期は短い形で、「見通しは非公表」は公示の短信だけに置く（regulation.md §4.5）
                var fact = NewsBriefs.RulingFactText(world, c.Kind);
                var period = GameRun.PeriodOfTick(c.SlotTick.Value);
                if (fact != null)
                    return L.F("{0}。{1}年度 第{2}四半期に裁定", fact, GameRun.YearOf(period).ToString(CultureInfo.InvariantCulture), GameRun.QuarterOf(period).ToString(CultureInfo.InvariantCulture));
                return L.F("{0}。{1}に裁定（見通しは非公表）", NewsBriefs.RulingKindName(c.Kind), GameRun.LabelOf(period));
            }
        return L.T("なし");
    }

    // 自社の有効な免許で一番重い段（SanctionLadder: 1 是正命令・2 制裁金・3 制裁金の加重・4 新しい局の工事の停止・5 免許の剥奪）
    private static string SanctionText(WorldState world)
    {
        var player = Carrier.Core.Law.Antitrust.PlayerId(world);
        License worst = default;
        bool found = false;
        foreach (var l in world.Licenses)
            if (l.Holder == player && l.Status == LicenseStatus.Active && l.CurrentSanctionStep > 0 && (!found || l.CurrentSanctionStep > worst.CurrentSanctionStep))
            {
                worst = l;
                found = true;
            }
        if (!found) return L.T("なし");
        string name = worst.CurrentSanctionStep switch
        {
            1 => L.T("是正命令"),
            2 => L.T("制裁金"),
            3 => L.T("制裁金（加重）"),
            4 => L.T("新しい局の工事を停止（直すまで）"),
            _ => L.T("免許の剥奪"),
        };
        // 段は直しても戻らない（REG-16b のラチェット）ので、違反が直った段 1〜3 は「段は残る」と添える。段 4 は工事の停止が今も続く（直すまで）ので添えない（矛盾して読めた）
        return worst.CurrentSanctionStep > 3 || Carrier.Core.Law.SanctionLadder.HasUnresolvedBreach(world, in worst)
            ? L.F("第{0}段 {1}", worst.CurrentSanctionStep, name)
            : L.F("第{0}段 {1}（違反は直ったが、段は残る）", worst.CurrentSanctionStep, name);
    }

    // 選挙の日程は固定・公開（elections-and-opinion.md PL-2）。今の期から任期の最後の期までで最初の選挙の期を言う
    private static string NextElectionText()
    {
        var period = NextElectionPeriod();
        return period > 0 ? L.F("{0}の末", GameRun.LabelOf(period)) : L.T("任期中はなし");
    }

    // 次の選挙の期（任期の中に無ければ 0）
    private static int NextElectionPeriod()
    {
        // 最長枠（unityroom 版）は Core が選挙を止めている（ShortTerm.PrepareShowcase）。日程を探して偽の期を言わない
        if (GameRun.Extended) return 0;
        var p = Carrier.Core.Politics.PoliticsStep.Params;
        var lastPeriod = GameRun.TermPeriods > 0 ? GameRun.TermPeriods : GameRun.PeriodNumber + p.CycleTicks;
        // 閉じた後の期はもう選挙を済ませている（期を閉じる tick で選挙を回す）
        var first = Math.Max(GameRun.PeriodNumber, 1) + (GameRun.Phase == GameRun.PhaseKind.Closed ? 1 : 0);
        for (var period = first; period <= lastPeriod; period++)
        {
            var tick = (int)(GameRun.PeriodStartTickOf(period));
            if (Carrier.Core.Politics.ElectionEngine.IsElectionTick(new TickIndex(tick), p))
                return period;
        }
        return 0;
    }

    // 表の 1 行（項目 | 値）。座標は紙の中の位置
    private void AddRow(float top, string label, string value, bool muteUnavailable = false, float ruleOffset = 30f)
    {
        AddAt(Text(label, "info__body info__row-label"), ContentLeft, top, 128f, 24f);
        AddAt(Text(value, muteUnavailable && value == "未集計" ? "info__body info__body--muted" : "info__body info__row-value"), 200f, top, 460f, 24f);
        AddAt(Box("info__rule"), ContentLeft, top + ruleOffset, ContentRight - ContentLeft, 1f);
    }

    private void AddHeading(float top, string value)
    {
        AddAt(Text(value, "info__heading"), ContentLeft, top, ContentRight - ContentLeft, 24f);
    }

    private void AddBody(float top, string value)
    {
        AddAt(Text(value, "info__body"), ContentLeft, top, ContentRight - ContentLeft, 22f);
    }

    // 格付の目盛り 1 本（S&P 2012 の 6 段・level は 0〜5 で右ほど良い）: 名前・6 つの升・段の語
    private const int RatingSteps = 6;
    private const float RatingCellPitch = 10f;

    private void AddRatingMeter(string name, int level, string word, float x, float y, float wordWidth)
    {
        AddAt(Text(name, "info__note"), x, y, 64f, 18f);
        for (var i = 0; i < RatingSteps; i++)
            AddAt(Box("info__meter-cell" + (i <= level ? " info__meter-cell--on" : string.Empty)), x + 68f + RatingCellPitch * i, y + 5f, 8f, 8f);
        AddAt(Text(word, "info__note info__meter-word"), x + 134f, y, wordWidth, 18f);
    }

    private void AddAt(VisualElement child, float x, float y, float width, float height)
    {
        Place(child, x, y, width, height);
        _sheet.Add(child);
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
        label.pickingMode = PickingMode.Ignore;
        AddClasses(label, "info__text " + classNames);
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
