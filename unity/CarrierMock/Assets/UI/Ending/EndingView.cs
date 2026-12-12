using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

// 最終業績録・エンディング（docs/ui/README.md 画面一覧 S24）。部屋の id は lobby（受付）。
// 解職で終わる道と、短縮の終わり（勝ち・準備未了）の道は同じ紙・同じ位置。終わっていない画面（ギャラリーの見本）は推移を「履歴未取得」、判断を「承認履歴：未取得」で出す。
// 根拠: fullgame-flow.md 219 行（創業からの会社推移・在任史・代表的な判断・終了理由を同じ枠で振り返る）
public sealed class EndingView
{
    private const float BandBottom = 492f;
    // 紙の矩形（astra-decision.md C の表）。紙の中の物は画面の左上（PaperX・PaperY）から引いた位置で置く
    private const float PaperX = 104f;
    private const float PaperY = 56f;
    private const float PaperWidth = 752f;
    private const float PaperHeight = 424f;
    // 理由と在任の行（13px の字）は 18px ずつ。上の段が 3 行を越えた分だけ、在任史より下を Shift ずつ下げる
    private const float RowHeight = 18f;
    private const float Shift = 18f;
    private const int BaseReasonLines = 3;
    // 代表的な判断の行の高さ（既定 32・詰めても 22）と、紙の下端との余白
    private const float DecisionRow = 32f;
    private const float DecisionMinRow = 22f;
    private const float DecisionBottomMargin = 6f;
    private const string Body = "ending__label ending__label--body";
    private const string Caption = "ending__label ending__label--caption";
    private const string Item = "ending__label ending__label--item";
    private const string Value = "ending__label ending__label--value";
    private const string Row = "ending__label ending__label--row";
    private const string RowPeriod = "ending__label ending__label--row-period";
    private const string Axis = "ending__label ending__axis";
    private const string Heading = "ending__label ending__label--heading";
    // 解職の後は社長でないため、案内の名は本人の名にする（PersonRoster の名。社長の肩書きは付けない）
    private const string PlayerName = "朝倉 透（あなた）";

    // 根拠: fullgame-flow.md H10 の三択（358 行「敗北として終える」）・201 行（代表取締役の解職は敗北・観戦・役員継続のどれか）
    private const string Reason = "代表取締役を解職され、在任を終えた。";

    // 根拠（見本の行）: characters.md 朝倉 透の表（30 行「創業」・33 行「上場」・34 行「6 年度の年度計画が未達」）。7 年度の解職は時期の見本（根拠: なし（一通りの段・未裏取り））
    private static readonly string[] SampleTenure =
    {
        L.T("1年度〜　代表取締役社長（創業者）・5年度 上場"),
        L.T("6年度 年度計画が未達・7年度 取締役会で解職"),
    };

    // 終わった後の値（GameRun）。終わっていない画面（ギャラリーの見本）は見本の固定の行と「履歴未取得」を出す
    private static bool Live => GameRun.EndWorld != null;

    // 短縮の終わり（勝ち・準備未了）。札・文・数字が解職の版と違う（design-short-end.md §3・§5）
    private static bool Term => Live && (Won || GameRun.EndedBy == GameRun.EndKind.TermUnfinished);

    // 勝ち（申請準備完了）と、閉期で実際に上場が成立した勝ち（Listed）と、通常版の勝ち（FR-113・CampaignWon）
    private static bool Won => GameRun.EndedBy == GameRun.EndKind.TermWon || Listed || Campaign;

    private static bool Campaign => GameRun.EndedBy == GameRun.EndKind.CampaignWon;

    private static bool Listed => GameRun.EndedBy == GameRun.EndKind.Listed;
    private static bool Bankrupt => GameRun.EndedBy == GameRun.EndKind.Bankrupt;

    // 最長枠（期 16 を越えて続けた対局）の終わり。期 16 までの終わりと文・図の長さが違う
    private static bool Long => Live && GameRun.EndPeriodNumber > GameRun.ShortTermPeriods;

    // 終わった期までの年数（慣らしの年も数える）と、図の横軸の期数（期 16 までは 16 の固定）
    private static int EndYears => GameRun.YearOf(GameRun.EndPeriodNumber) - GameRun.YearOf(1) + 1;

    private static int AxisPeriods => Live ? Math.Max(GameRun.ShortTermPeriods, GameRun.EndPeriodNumber) : GameRun.ShortTermPeriods;

    // 理由の文（GameRun.EndReason は AnnualReview の発議の理由・GS:52 と §1.3 の経路）
    private static string ReasonLabel(int reason) =>
        reason == Carrier.Core.Governance.AnnualReview.ReasonDistrust ? L.T("未達の残りと取締役の不信任")
        // 札の幅（600px）に収める短い言い方（条件の根拠は docs/governance/goal-system.md §1.3・数字は下の行の CoreLoop.ReasonFigures）
        : reason == Carrier.Core.Governance.AnnualReview.ReasonLoss ? L.T("営業赤字が続いた")
        : reason == Carrier.Core.Governance.AnnualReview.ReasonCash ? L.T("使える現金の不足")
        : reason == Carrier.Core.Governance.AnnualReview.ReasonScandal ? L.T("不正の発覚で信頼を失った")
        : string.Empty;

    private readonly VisualElement _root;
    private readonly Action _onTitle;
    private readonly Action _onContinue;

    public VisualElement Root => _root;

    // onContinue は通常版の勝ちの「会社を続ける」（null なら出さない）
    public EndingView(Action onTitle, Action onContinue = null)
    {
        _onTitle = onTitle;
        _onContinue = onContinue;
        // 勝ちはクリアの曲、解任と準備未了は敗北の曲（終わっていないとき・ギャラリーからは替えない）
        if (GameRun.EndedBy != GameRun.EndKind.None) Sfx.EnterSceneMusic(Won ? "clear" : "gameover");
        _root = Box("ending");
        ScreenTag.Mark(_root, 27, "最終業績録・エンディング");
        _root.name = "endingView";
        // 色の変数（--color-…・共通の Parts.uss）を使えるように、画面の根に共通の変数を付ける
        Parts.AttachTokens(_root);
        var stylesheet = Resources.Load<StyleSheet>("Ending/Ending");
        if (stylesheet == null)
            Debug.LogWarning("EndingView: Ending.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);

        // 根拠: ui-policy.md「このゲームでの決まり」（本当に仕事をしている感覚にする）。ここに実時間の 3D の部屋が入る（今は暗い単色の仮）
        var room = Box("ending__room-slot");
        room.name = "room-slot--lobby";
        room.pickingMode = PickingMode.Ignore;
        Put(_root, room, 0f, 0f, 960f, 540f);

        // 根拠: docs/ui/README.md 画面一覧 S24（部品 C01）・ui-policy.md 原則 6（行き先のない期末は上の帯を置かない＝AppHeader.BuildSpecial）
        _root.Add(AppHeader.BuildSpecial("record", null, null, L.T("最終業績録"), string.Empty));

        // 根拠: ui-policy.md「このゲームでの決まり」（操作の部品はその部屋の物として前面に置く・受付の机）
        var desk = Box("ending__desk");
        desk.pickingMode = PickingMode.Ignore;
        Put(_root, desk, 24f, 262f, 912f, 222f);

        _root.Add(Plate(PaperX, PaperY, PaperWidth, PaperHeight));
        var paper = Box("ending__paper");
        Put(_root, paper, PaperX, PaperY, PaperWidth, PaperHeight);
        BuildPaper(paper);

        BuildFooter();
    }

    private void BuildPaper(VisualElement paper)
    {
        // 理由・終わりの文（上の段）。3 行を越えたら、在任史より下を Shift ずつ下げる（紙の高さは変えない）
        var reason = ReasonLinesOf();
        var shift = Math.Max(0, reason.Count - BaseReasonLines) * Shift;
        for (var i = 0; i < reason.Count; i++)
            paper.Add(PaperText(reason[i].Text, reason[i].Classes, 124f, 72f + RowHeight * i, 600f, RowHeight));

        // 結果の印。解職は vermilion の「解職」、勝ちは green-dark の「申請準備完了」、準備未了は墨の「準備の途中」
        // 根拠: fullgame-flow.md 317 行・338 行（赤は不可逆な事実と注意に使う・勝ちは注意でないので緑）。準備未了は危機でも好転でもないので赤も緑も使わない（rationale.md (13) の方針）
        if (Term)
            paper.Add(PaperText(Campaign ? L.T("目標\n達成") : Listed ? L.T("上場\n済み") : Won ? L.T("申請準備\n完了") : L.T("準備の\n途中"), Won ? "ending__stamp ending__stamp--term ending__stamp--won" : "ending__stamp ending__stamp--term ending__stamp--neutral", 748f, 72f, 88f, 88f));
        else
            paper.Add(PaperText(Bankrupt ? L.T("倒産") : Live ? L.T("解職") : L.T("終了"), "ending__stamp", 748f, 72f, 88f, 88f));

        // 在任史（2 行）
        var tenure = TenureLinesOf();
        for (var i = 0; i < tenure.Count; i++)
            paper.Add(PaperText(tenure[i].Text, tenure[i].Classes, 124f, 132f + shift + RowHeight * i, 600f, RowHeight));

        // 会社の推移（3 図・横は期 1〜16 の固定・縦は図ごとに独立）
        // 根拠: fullgame-flow.md 219 行（会社の推移）・design-short-end.md §5（加入者・現金・営業損益。営業損益は 4 期和と混ぜない）
        var top = 180f + shift;
        var figures = GameRun.FigureHistory;
        var subscribers = SeriesOf(figures, f => f.SubscribersMan);
        var cash = SeriesOf(figures, f => f.CashOku);
        var operating = SeriesOf(figures, f => f.OperatingOku);
        // 終了期の値は閉じた後の世界（EndWorld）の既存の読み口。書式は解職・短縮の版と同じ（検査の字と一致させる）
        // 旧い億は Money.Show で億ドルに直す（根拠: タスク 20261109-83c7a715・F8。新聞と同じ換算）
        AddChart(paper, 0, top, L.T("加入者（四半期末・万人）"), subscribers, Live ? L.F("加入者　{0}人", Units.Man(CoreLoop.SubscribersManTextOf(GameRun.EndWorld))) : null, false);
        AddChart(paper, 1, top, L.T("現金（四半期末・億ドル）"), cash, Live ? L.F("現金　{0}ドル", Money.Show(CoreLoop.CashOkuOf(GameRun.EndWorld))) : null, true);
        AddChart(paper, 2, top, L.T("営業損益（各四半期・億ドル）"), operating, Live ? L.F("営業損益　{0}ドル", Money.Show(CoreLoop.OkuOf(CoreLoop.ReportedOperatingIncomeCu(GameRun.EndWorld, 1)))) : null, true);

        // 代表的な判断（承認した稟議）。見本は履歴が無いので「承認履歴：未取得」
        var decisionTop = 352f + shift;
        paper.Add(PaperText(L.T("代表的な判断（承認した稟議）"), Heading, 124f, decisionTop, 712f, 20f));
        if (Live) AddDecisions(paper, 376f + shift);
        else paper.Add(PaperText(L.T("承認履歴：なし"), Body, 124f, 376f + shift, 712f, 20f));

        // 根拠: docs/ui/README.md 画面一覧 S24（部品 C16 保存・共通メニュー）・docs/ui/screens/README.md 10 行（未接続の操作は理由を出し、成功を見せない）
        // 解職の後は保存が無い（unityroom 版）。見本の保存の窓だけに置く（裁定 P2-5）
        if (!Live)
        {
            paper.Add(Plate(736f - PaperX, 440f - PaperY, 112f, 30f));
            paper.Add(Press(ShowSaveNotice, "ending__press", 736f - PaperX, 440f - PaperY, 112f, 30f, L.T("保存")));
        }
    }

    // 理由・終わりの文の行（字と classes）。解職は理由・理由の数字（GS §1.3）、勝ち・準備未了は文節で手で区切った行（1 行 1 札・Terms.Convert で言い方をそろえる）
    private static List<(string Text, string Classes)> ReasonLinesOf()
    {
        var lines = new List<(string Text, string Classes)>();
        if (Term)
        {
            var plan = CoreLoop.PlanOf(GameRun.EndWorld);
            var source = Campaign ? CampaignLines(EndYears) : Listed ? ListedLines(EndYears) : Won ? WonLines : Long ? LongUnfinishedLines(EndYears, GameRun.EndWorld.IpoApplyTick.HasValue) : UnfinishedLines(plan.MissedYears);
            foreach (var text in source) lines.Add((Terms.Convert(text), Body + " " + Terms.NoConvertClass));
            return lines;
        }

        // 倒産は解職の理由の行を出さない（economy.md §6.1「自社の倒産」・fullgame-flow.md の終了理由）
        if (Bankrupt)
        {
            lines.Add((L.T("資金が尽きて倒産し、会社を終えた。"), Body));
            return lines;
        }

        lines.Add((Reason, Body));
        if (!Live) return lines;
        // 理由の数字は並べるだけ（下回ったとは書かない）。開発用の強制議案は理由の数字を出さない
        if (GameRun.ForcedMotion)
        {
            lines.Add((L.T("理由：（開発用の強制議案）"), Caption));
            return lines;
        }

        lines.Add((L.F("理由：{0}", ReasonLabel(GameRun.EndReason)), Caption));
        lines.Add((CoreLoop.ReasonFigures(GameRun.EndWorld, GameRun.EndReason, GameRun.ClosedYearPillarsOf(GameRun.EndPeriodNumber)), Caption));
        // 根拠: GS §1.3 の 3 経路の数字（並べるだけ）。使用可能現金は Core の StarterTemplates.UsableCash（現金から稟議の確保額を引く）
        if (GameRun.EndReason == Carrier.Core.Governance.AnnualReview.ReasonCash)
            lines.Add((L.T("使える現金は、現金から稟議の確保済みを引いた額。"), Caption));
        return lines;
    }

    // 在任史の 2 行。解職は就任の期と解職の期・勝ちと準備未了は在任期数と年度計画の判定・未達（全国シェアを付ける）
    private static List<(string Text, string Classes)> TenureLinesOf()
    {
        var lines = new List<(string Text, string Classes)>();
        if (!Live)
        {
            foreach (var text in SampleTenure) lines.Add((text, Body));
            return lines;
        }

        if (Term)
        {
            // 根拠: design-short-end.md §5（在任 16 期（4 年）・GameRun.ShortTermPeriods と YearOf）・docs/governance/goal-system.md 38 行（慣らしの年も判定に数え、未達と解任には数えない・判断 20261205-6efa2912 の A）
            var plan = CoreLoop.PlanOf(GameRun.EndWorld);
            var years = EndYears;
            lines.Add((L.F("在任{0}四半期（{1}年）", GameRun.EndPeriodNumber, years), Item));
            // 最長枠は中計の評価なので、年度ごとの判定・未達の数は言わない（期 17 以降は年度判定を数えない）
            lines.Add((Long ? L.F("全国シェア {0}", ShareText()) : L.F("判定{0}年・未達{1}年・全国シェア {2}", Carrier.Core.Governance.ShortTerm.ScoredYears(plan.JudgedYears), plan.MissedYears, ShareText()), Body));
            return lines;
        }

        lines.Add((L.F("{0}〜　代表取締役社長", GameRun.LabelOf(1)), Body));
        lines.Add((Bankrupt ? L.F("資金が尽きて倒産（在任{0}四半期）", GameRun.EndPeriodNumber) : L.F("取締役会で解職（在任{0}四半期）", GameRun.EndPeriodNumber), Body));
        return lines;
    }

    // 代表的な判断の行。承認が 0 件なら「承認した稟議はありません」。3 件が紙に収まらないときは最初と最後の 2 件
    private void AddDecisions(VisualElement paper, float top)
    {
        var approved = GameRun.ApprovedHistory;
        if (approved.Count == 0)
        {
            paper.Add(PaperText(L.T("承認した稟議はありません"), Body, 124f, top, 712f, 20f));
            return;
        }

        // 終わりの文が長いと見出しが下がり、32px の行では紙の下端と下の帯にかかった（版 17 の通しプレイ A の 326）。行は紙の下端の内側に収め、
        // 3 件が 32px で入らなければ 12px の字が読める 22px まで詰め、それでも入らない件は出さない（最初と最後を優先・PickDecisions）
        var room = PaperY + PaperHeight - DecisionBottomMargin - top;
        var max = (int)Math.Min(3f, Math.Floor(room / DecisionMinRow));
        if (max < 1) max = 1;
        var picks = PickDecisions(approved, max);
        var rowHeight = Math.Min(DecisionRow, (float)Math.Floor(room / Math.Max(1, picks.Count)));
        for (var i = 0; i < picks.Count; i++)
        {
            var y = top + rowHeight * i;
            paper.Add(PaperText(L.F("第{0}四半期", picks[i].PeriodNumber), RowPeriod, 124f, y, 72f, rowHeight));
            // 条件付き承認は題の後ろに「（条件付き）」を付ける（承認の種類を読み違えないため）
            var conditional = GameRun.JudgmentKey(picks[i].Judgment) == "条件付き承認";
            paper.Add(PaperText(picks[i].Title + (conditional ? L.T("（条件付き）") : string.Empty), Row, 196f, y, 640f, rowHeight));
            paper.Add(PaperBox("ending__rule", 124f, y + rowHeight - 1f, 712f, 1f));
        }
    }

    // 承認を時系列に並べた行から、最初・中央・最後を選ぶ（2 件以下は全件・2 件だけのときは最初と最後）
    private static List<GameRun.ProposalResult> PickDecisions(IReadOnlyList<GameRun.ProposalResult> rows, int max)
    {
        var n = rows.Count;
        if (n <= max) return rows.ToList();
        if (max <= 1) return new List<GameRun.ProposalResult> { rows[n - 1] };
        if (max == 2) return new List<GameRun.ProposalResult> { rows[0], rows[n - 1] };
        return new List<GameRun.ProposalResult> { rows[0], rows[n / 2], rows[n - 1] };
    }

    // 会社の推移の 1 図。枠（224×164）の中: 項目名・終わりの値・描画部（168×88）・期の目盛
    private void AddChart(VisualElement paper, int index, float top, string name, float?[] values, string endText, bool money)
    {
        var x = 124f + 240f * index;
        var status = StatusOf(values);
        paper.Add(PaperText(name, Item, x, top, 224f, 18f));
        // 欠けの字は目盛の行の下（見出しの右では「営業損益（各期・億ドル）」と重なった）。代表的な判断の見出し（top + 172）より上に収める
        if (status.Length > 0) paper.Add(PaperText(status, Caption + " ending__end", x + 104f, top + 156f, 120f, 14f));
        if (endText != null) paper.Add(PaperText(endText, Value, x, top + 20f, 224f, 18f));

        var (lo, hi) = RangeOf(values);
        var area = new TrendChart(values, lo, hi);
        PlaceAt(area, x + 48f, top + 46f, 168f, 88f);
        paper.Add(area);

        if (values.Any(v => v.HasValue))
        {
            // 上端の値は「0」と同じく字の中心を線（図の上端 top + 46）に合わせる。字の上端を合わせると 7px 下にずれ、最大の点と並ばなかった
            // 全部が 0 以下だと上端が 0 で零線の「0」と同じ位置に重なるので、そのときは下端（最小）の値を下端の線に置く
            if (hi > 0f) paper.Add(PaperText(AxisText(hi, money), Axis, x, top + 39f, 44f, 14f));
            else paper.Add(PaperText(AxisText(lo, money), Axis, x, top + 46f + 88f - 7f, 44f, 14f));
            // 零線の位置（0 が範囲の下端のときは下端）
            var zeroY = top + 46f + 88f * hi / (hi - lo);
            paper.Add(PaperText("0", Axis, x, zeroY - 7f, 44f, 14f));
        }

        // 期の目盛（横軸は期 1〜AxisPeriods・期 16 までは 1・8・16。最長枠は 1・中央・最後を位置どおりに）
        foreach (var period in new[] { 1, AxisPeriods / 2, AxisPeriods })
        {
            var centerX = x + 48f + (period - 1) / (AxisPeriods - 1f) * 168f;
            paper.Add(PaperText(period.ToString(CultureInfo.InvariantCulture) + "Q", Axis + " ending__axis--center", centerX - 18f, top + 140f, 36f, 16f));
        }
    }

    // 期ごとの値を期の番号の位置へ置く（欠けた期は空・線もつながない）
    private static float?[] SeriesOf(IReadOnlyList<GameRun.PeriodFigures> rows, Func<GameRun.PeriodFigures, float> pick)
    {
        var values = new float?[AxisPeriods];
        foreach (var row in rows)
            if (row.Period >= 1 && row.Period <= values.Length) values[row.Period - 1] = pick(row);
        return values;
    }

    // 縦の範囲（0 を必ず含める・1 点だけのときも幅を持たせる）
    private static (float Lo, float Hi) RangeOf(float?[] values)
    {
        float lo = 0f;
        float hi = 0f;
        foreach (var v in values)
            if (v.HasValue)
            {
                lo = Math.Min(lo, v.Value);
                hi = Math.Max(hi, v.Value);
            }

        if (hi - lo < 0.0001f) hi = lo + 1f;
        return (lo, hi);
    }

    // 図の状態の字。1 点以下は履歴未取得。間に欠けた期があればその期を書く（線が切れた区間がどこかを字でも示す）
    private static string StatusOf(float?[] values)
    {
        var first = -1;
        var last = -1;
        var count = 0;
        for (var i = 0; i < values.Length; i++)
        {
            if (!values[i].HasValue) continue;
            if (first < 0) first = i;
            last = i;
            count++;
        }

        if (count <= 1) return L.T("記録なし");
        var gaps = new List<(int From, int To)>();
        for (var i = first + 1; i < last; i++)
        {
            if (values[i].HasValue) continue;
            var from = i;
            while (i + 1 < last && !values[i + 1].HasValue) i++;
            gaps.Add((from + 1, i + 1));
        }

        if (gaps.Count == 0) return string.Empty;
        var head = gaps[0].From == gaps[0].To ? gaps[0].From + "Q" : gaps[0].From + "〜" + gaps[0].To + "Q";
        return gaps.Count == 1 ? L.F("{0}は記録なし", head) : L.F("{0}Qほか記録なし", gaps[0].From);
    }

    // 図の目盛りは見出しの単位（億ドル）のまま
    private static string AxisText(float value, bool money) => money ? Money.ShowOku(value) : value.ToString("0.0", CultureInfo.InvariantCulture);

    // 全国シェア（%）。終わった世界の今の値（自社の加入者 ÷ 稼働中の全社の加入者・Tick の A4n と同じ分母）。取れないときは「—」
    // unityroom のシェアのランキングと同じ値（UnityroomRanking.SharePercent）
    private static string ShareText()
    {
        var share = UnityroomRanking.SharePercent(GameRun.EndWorld);
        if (!share.HasValue) return "—";
        var pct = share.Value;
        return pct.ToString("0.0", CultureInfo.InvariantCulture) + "%";
    }

    // 勝ち・準備未了の文（発注書の案のとおり）。N は FiscalPlanView.MissedYears。N = 0 の文は出ない（ShortTerm.Judge は未達が 0 のとき勝ち）。
    // 文節で行を分けた固定の行（1 行 17 字以内）。語の途中で割らず、行頭に句読点を置かない（rationale.md の終わりの文の行）
    private static readonly string[] WonLines = { L.T("慣らしの1年の後、"), L.T("3年度とも年度計画を守り、"), L.T("上場を申請できる体制が整った。") };

    // 実際に上場した勝ち（最長枠の途中でも）。上場済みで、申請の準備ではない
    private static string[] ListedLines(int years) => new[]
    {
        L.F("この{0}年。", years.ToString(CultureInfo.InvariantCulture)),
        L.T("上場が成立した。"),
    };

    // 通常版の勝ち（FR-113・docs/core/game-design.md §12.1: 全市場の免許と提供・上場の維持・全国シェアの首位の連続）。続ける操作があるので終わりの言い方はしない
    private static string[] CampaignLines(int years) => new[]
    {
        L.F("この{0}年。", years.ToString(CultureInfo.InvariantCulture)),
        L.T("全国に網を広げ、"),
        L.T("全国シェアの首位を守り続けた。"),
    }.Concat(CampaignNumberLines(GameRun.EndWorld)).ToArray();

    // 勝ちの数字（終わりの世界から読む・保存の型は足さない）。首位の連続の四半期数と 2 位との差、今の全国シェアと実在の首位の幅。
    // 世界は最高のシェアを持たないので「今の」シェアにする。2 位との差は自社と他社の最大の加入者の差を全社の加入者で割る（ShareText と同じ分母）。出せない行は出さない
    // 根拠: 桜井政博「スコアは見せ方で化ける」（sakurai §3）・FR-113 条件 3（game-design.md §12.1。実在の首位は 32〜41% もこの注）
    public static string[] CampaignNumberLines(Carrier.Core.Model.WorldState world)
    {
        var lines = new List<string>();
        var share = UnityroomRanking.SharePercent(world);
        if (!share.HasValue) return lines.ToArray();
        long all = 0;
        long best = 0;
        for (var c = 0; c < Carrier.Core.Model.Dim.Companies; c++)
        {
            if (!world.CompaniesArr[c].Active) continue;
            var n = Carrier.Core.Politics.AuctionValuation.Subscribers(world, c);
            all += n;
            if (c != MapRegions.Player && n > best) best = n;
        }

        var mine = Carrier.Core.Politics.AuctionValuation.Subscribers(world, MapRegions.Player);
        var streak = Carrier.Core.Campaign.CampaignJudgment.Fr113Condition3StreakTicks(world);
        if (all > 0 && streak > 0 && mine > best)
            lines.Add(L.F("首位を{0}四半期続け、2位に{1}pt差をつけた。", streak.ToString(CultureInfo.InvariantCulture), Units.Fixed((decimal)(100.0 * (mine - best) / all), 1, 1)));
        lines.Add(L.F("全国シェア {0}（実在の首位は32〜41%）", Units.Fixed((decimal)share.Value, 1, 1) + "%"));
        return lines.ToArray();
    }

    // 最長枠の末まで未上場（有効な申請があっても準備未了）。見送る時制の文は使わない（上場を示す演出を出さない）。
    // 終わった理由（最長の期に達した）を先に書き、続ける操作が無いので「挑戦はまだ続く」は言わない（Terra の検収 A-05・A-07）
    // 申請していた遊びは、申請まで届いたことを分けて書く（申請前に終わったのか申請後に成立しなかったのかが読めない・Terra の検収 2 回目 A-04）
    private static string[] LongUnfinishedLines(int years, bool applied) => new[]
    {
        L.F("この{0}年。", years.ToString(CultureInfo.InvariantCulture)),
        L.F("最長の{0}年に達した。", (GameRun.YearOf(GameRun.UnityroomMaxPeriods) - GameRun.YearOf(1) + 1).ToString(CultureInfo.InvariantCulture)),
        applied ? L.T("上場申請はしたが、成立していない。") : L.T("上場には届かなかった。"),
    };

    // 式典の最後の紙（2 行に収める・IpoCeremonyMovie.BuildClear の紙は 150px）
    public static string[] LongClearLines() => new[]
    {
        L.F("この{0}年。最長の{1}年に達した。", EndYears.ToString(CultureInfo.InvariantCulture), (GameRun.YearOf(GameRun.UnityroomMaxPeriods) - GameRun.YearOf(1) + 1).ToString(CultureInfo.InvariantCulture)),
        GameRun.EndWorld.IpoApplyTick.HasValue ? L.T("上場申請はしたが、成立していない。") : L.T("上場には届かなかった。"),
    };

    private static string[] UnfinishedLines(int missedYears) => new[]
    {
        L.T("慣らしの後の3年度で、"),
        L.F("年度計画の未達が{0}年あった。", missedYears.ToString(CultureInfo.InvariantCulture)),
        IpoCeremonyMovie.PostponedFiled,
    };

    // 下の帯のボタン（タイトルへ・ご意見を送る）の位置と寸法。「同じ条件でもう一度」は、2 つのボタンの間と同じ間をあけてご意見を送るの左に置く
    private const float FooterButtonY = 8f;
    private const float FooterButtonWidth = 136f;
    private const float FooterButtonHeight = 34f;
    private const float TitleButtonX = 800f;
    private const float FeedbackButtonX = 648f;
    private const float FooterButtonGap = TitleButtonX - FeedbackButtonX - FooterButtonWidth;
    // 幅は字（太字 14px で 126px）と左右の余白（Ending.uss の ending__press の padding）が入る値（tools/text_width.py）
    private const float RetryWidth = 160f;
    private const float RetryX = FeedbackButtonX - FooterButtonGap - RetryWidth;

    private void BuildFooter()
    {
        var footer = Box("ending__footer");
        footer.pickingMode = PickingMode.Ignore;
        Put(_root, footer, 0f, BandBottom, 960f, 48f);
        // 根拠: docs/ui/README.md 画面一覧 S24（部品 C02 下部の進行帯）・fullgame-flow.md 341 行（解職された後の本人）。案内の名は PlayerName
        // 社長の一言（次にすること・ui-policy「画面の文 4」）。終わった後は「タイトルへ戻ろう。」、見本は従来の保存の案内（PM 裁定・P2-5）
        var line = President.Line(_onContinue != null ? L.T("会社を続けるか、タイトルへ戻ろう。") : Live ? L.T("タイトルへ戻ろう。") : L.T("まだ保存していない。先に保存しよう。"));
        foreach (var name in line.Query<Label>(className: "pres__name").ToList())
            name.text = PlayerName;
        line.style.left = 12f;
        line.style.top = 0f;
        footer.Add(line);
        // 根拠: fullgame-flow.md 画面一覧 110 行（タイトルへ）・ui-policy.md 原則 4（主の操作は下の帯の右に 1 つ）
        footer.Add(Plate(TitleButtonX, FooterButtonY, FooterButtonWidth, FooterButtonHeight));
        footer.Add(Press(() => _onTitle?.Invoke(), "ending__press ending__main", TitleButtonX, FooterButtonY, FooterButtonWidth, FooterButtonHeight, L.T("タイトルへ")));
        // 通常版の勝ちは、同じ会社のまま次の期へ続けられる（fullgame-flow.md「エンディング」: 継続可能な目標達成だけ「会社を続ける」）
        if (_onContinue != null)
        {
            footer.Add(Plate(RetryX, FooterButtonY, RetryWidth, FooterButtonHeight));
            footer.Add(Press(() => _onContinue(), "ending__press", RetryX, FooterButtonY, RetryWidth, FooterButtonHeight, L.T("会社を続ける")));
        }
        // 勝てなかった対局は、同じ種（同じ競合・人・地域）ですぐやり直せる。根拠: 桜井政博 #116 リトライは迅速に・判断 20261206-08337e40 の 6
        if (Live && !Won && GameRun.MasterSeed != 0)
        {
            var seed = GameRun.MasterSeed;
            footer.Add(Plate(RetryX, FooterButtonY, RetryWidth, FooterButtonHeight));
            footer.Add(Press(() => BoardView.RestartGameWithSeed(seed), "ending__press", RetryX, FooterButtonY, RetryWidth, FooterButtonHeight, L.T("同じ条件でもう一度")));
        }
#if UNITYROOM
        // 目安箱（20261201-68b336e4）。主の操作の左に控えの見た目で置き、終わり方・年数・シェアを添えて開く
        if (Live)
        {
            footer.Add(Plate(FeedbackButtonX, FooterButtonY, FooterButtonWidth, FooterButtonHeight));
            // 日本語は今までどおり「ご意見を送る」。ほかの言語は「ご意見を送る」の訳が 136px のボタンに収まらない（10 言語）ので短い「ご意見」の訳（k95）
            var feedback = Press(null, "ending__press", FeedbackButtonX, FooterButtonY, FooterButtonWidth, FooterButtonHeight, L.Code == "ja" ? "ご意見を送る" : L.T("ご意見"));
            FeedbackForm.Attach(feedback);
            footer.Add(feedback);
        }
#endif
    }

    private void ShowSaveNotice()
    {
        // 根拠: docs/ui/README.md 部品 C15（案内・状態通知）・docs/ui/screens/README.md 10 行（未接続の操作は理由を書く）
        President.ShowResult(_root, null, L.T("保存"), new[] { L.T("見本のため、保存はまだつながっていません。") });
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

    // 紙の中の字（ax・ay は画面の左上からの位置）
    private static Label PaperText(string value, string classNames, float ax, float ay, float width, float height) =>
        Text(value, classNames, ax - PaperX, ay - PaperY, width, height);

    private static VisualElement PaperBox(string classNames, float ax, float ay, float width, float height)
    {
        var box = Box(classNames);
        PlaceAt(box, ax, ay, width, height);
        return box;
    }

    private static void PlaceAt(VisualElement element, float ax, float ay, float width, float height) =>
        Place(element, ax - PaperX, ay - PaperY, width, height);

    private static Button Press(Action action, string classNames, float x, float y, float width, float height, string text)
    {
        var button = new Button(action) { text = text };
        AddClasses(button, classNames);
        Place(button, x, y, width, height);
        return button;
    }

    private static VisualElement Plate(float x, float y, float width, float height)
    {
        var plate = Box("ending__plate");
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

    // 推移の 1 図の線・点・零線。painter2D で描く（手本: UI/Common/RivalMark.cs）。横は期 1〜n の固定、縦は [Lo, Hi]
    private sealed class TrendChart : VisualElement
    {
        // 色は Tokens.uss の .paint-trend の役を UiRole で読む
        private Color Green;
        private Color Ink;
        private Color Line;
        private Color LineStrong;

        private readonly float?[] _values;
        private readonly float _lo;
        private readonly float _hi;

        public TrendChart(float?[] values, float lo, float hi)
        {
            _values = values;
            _lo = lo;
            _hi = hi;
            // 紙の他の部品と同じく absolute（既定は relative で、紙の中の流れに乗って 2 図目以降が下にずれる）
            style.position = Position.Absolute;
            pickingMode = PickingMode.Ignore;
            AddToClassList("paint-trend");
            UiRole.Watch(this, "--paint-trend-line", c => { Green = c; MarkDirtyRepaint(); });
            UiRole.Watch(this, "--paint-trend-dot", c => { Ink = c; MarkDirtyRepaint(); });
            UiRole.Watch(this, "--paint-trend-rule", c => { Line = c; MarkDirtyRepaint(); });
            UiRole.Watch(this, "--paint-trend-zero", c => { LineStrong = c; MarkDirtyRepaint(); });
            generateVisualContent += Paint;
        }

        private void Paint(MeshGenerationContext context)
        {
            var area = contentRect;
            if (area.width < 1f || area.height < 1f) return;
            var painter = context.painter2D;
            painter.lineCap = LineCap.Round;
            painter.lineJoin = LineJoin.Round;
            var n = _values.Length;
            float X(int i) => area.xMin + i / (float)(n - 1) * area.width;
            float Y(float v) => area.yMax - (v - _lo) / (_hi - _lo) * area.height;

            // 上の補助線と零線（零線は濃い線）
            painter.lineWidth = 1f;
            painter.strokeColor = Line;
            Horizontal(painter, area, area.yMin);
            painter.strokeColor = LineStrong;
            Horizontal(painter, area, Y(0f));

            // 線は両側の期に値があるときだけつなぐ（欠けた期は線をつながない）
            painter.strokeColor = Green;
            painter.lineWidth = 1.5f;
            for (var i = 1; i < n; i++)
            {
                if (!_values[i - 1].HasValue || !_values[i].HasValue) continue;
                painter.BeginPath();
                painter.MoveTo(new Vector2(X(i - 1), Y(_values[i - 1].Value)));
                painter.LineTo(new Vector2(X(i), Y(_values[i].Value)));
                painter.Stroke();
            }

            // 点（値のある期ごと）
            painter.fillColor = Ink;
            for (var i = 0; i < n; i++)
            {
                if (!_values[i].HasValue) continue;
                painter.BeginPath();
                painter.Arc(new Vector2(X(i), Y(_values[i].Value)), 2.5f, Angle.Degrees(0f), Angle.Degrees(360f), ArcDirection.Clockwise);
                painter.Fill();
            }
        }

        private static void Horizontal(Painter2D painter, Rect area, float y)
        {
            painter.BeginPath();
            painter.MoveTo(new Vector2(area.xMin, y));
            painter.LineTo(new Vector2(area.xMax, y));
            painter.Stroke();
        }
    }
}
