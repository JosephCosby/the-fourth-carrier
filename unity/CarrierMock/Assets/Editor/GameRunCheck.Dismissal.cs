using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Carrier.Core.Governance;
using Carrier.Core.Politics;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class GameRunCheck
{
    private const int DismissalSeeds = 20;
    private const int DismissalMaxPeriods = 40;
    private const int PillarPeriods = 40;
    private const int TrainingSeeds = 10;

    // (z37) 警告の入口と中央の言葉の説明札。入口の押しは既存の右の参照紙でなく President.ShowResult を開く。
    private static bool CheckChairWarningSlip()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var view = new HqProposalView(() => { });
        var type = typeof(HqProposalView);
        var entry = (VisualElement)type.GetMethod("BuildChairWarningEntry", BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(view, null);
        if (entry == null) return Fail("警告の入口を作れない");
        if (!entry.ClassListContains("hq__right-entry") || !entry.ClassListContains("hq__right-entry--dismissal"))
            return Fail("警告の入口が右の押せる札の見た目を持たない");
        var entryTexts = ViewTexts(entry);
        if (!entryTexts.Contains("▲！") || !entryTexts.Contains("議長の警告"))
            return Fail("警告の入口に危機の印と名称が無い（" + string.Join("・", entryTexts) + "）");

        type.GetMethod("OpenChairWarning", BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(view, null);
        var veil = view.Root.Q<VisualElement>(className: "slip-veil");
        var slip = view.Root.Q<VisualElement>(className: "slip");
        var lines = view.Root.Query<Label>(className: "slip__line").ToList();
        if (veil == null || slip == null) return Fail("警告を押しても中央の言葉の説明札と幕が出ない");
        // 行は本社の ChairWarningLines の数だけ（字の直しで行数が変わる・af593172 で 9 行）。札は 12 行まで
        var expected = ((string[])type.GetField("ChairWarningLines", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null)).Length;
        if (slip.style.width.value.value != 720f || lines.Count != expected || lines.Count > 12)
            return Fail("警告の札の幅または行数が違う（幅 " + slip.style.width.value.value + "・行 " + lines.Count + "・期待 " + expected + "）");
        if (view.Root.Q<VisualElement>(name: "hqRightReference") != null)
            return Fail("警告の入口が旧い右の参照紙を開いた");
        if (string.Concat(lines.Select(line => line.text)) != string.Concat(AppHeader.StoryDismissalConditions))
            return Fail("警告の本文が解職条件の全行と一致しない");

        (veil.userData as Action)?.Invoke();
        if (view.Root.Q<VisualElement>(className: "slip-veil") != null)
            return Fail("警告の幕を押しても札が閉じない");
        if (!entry.ClassListContains("hq__right-entry") || !entryTexts.SequenceEqual(ViewTexts(entry)))
            return Fail("警告を閉じた後に入口の札が元の状態でない");
        GameRun.ResetAll();
        return true;
    }

    // (z38) 本編の机には秘書の案内の箱を出さない（案内を外した）。箱の寸法と右欄の札の位置は USS の値で見る（序章の箱も同じ寸法で使う）。
    private static bool CheckSecretaryGuideBox()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var view = new HqProposalView(() => { });
        if (view.Root.Q<VisualElement>(className: "hq__table-secretary") != null) return Fail("本編の机に秘書の案内の箱が出ている");
        if (view.Root.Query<Label>().ToList().Any(label => label.text == "秘書からの案内")) return Fail("本編の机に「秘書からの案内」の字が出ている");

        var ussPath = Path.Combine(Application.dataPath, "UI", "Hq", "HqProposals.uss");
        var uss = File.ReadAllText(ussPath);
        if (!Regex.IsMatch(uss, @"\.hq__table-secretary\s*\{[\s\S]*?top:\s*60px;[\s\S]*?height:\s*64px;[\s\S]*?\}") ||
            !Regex.IsMatch(uss, @"\.hq__right-reference\s*\{\s*top:\s*196px;") ||
            !Regex.IsMatch(uss, @"\.hq__outcome-box\s*\{\s*top:\s*196px;"))
            return Fail("秘書の箱（60〜124）と下の右欄の紙（196 以降）の USS の寸法または間隔が違う");

        GameRun.ResetAll();
        return true;
    }

    // 何もしない（稟議を決めずに閉じる）。閉じた後の議案の数を issued・閉じた期の年度計画を closed に返す。
    // 議案が出ていれば取締役会で採決し、可決なら 1（終わり）・否決か議案なしなら次の期へ進んで 0・失敗は -1（理由は _why）
    private static int CloseWithoutDecisions(out int issued, out FiscalPlanView closed)
    {
        issued = 0;
        closed = null;
        var period = GameRun.PeriodNumber;
        if (!HqProposalView.TryClosePeriod())
        {
            Fail("期 " + period + " を何もせずに閉じられない（TryClosePeriod が false・期の状態 " + GameRun.Phase + "）");
            return -1;
        }

        WorldState pending = GameRun.PendingWorld;
        if (pending == null)
        {
            Fail("期 " + period + " を閉じた後の世界が無い（期の状態 " + GameRun.Phase + "）");
            return -1;
        }

        closed = CoreLoop.PlanOf(pending);
        issued = pending.FiscalPlan.MotionIssuedCount;
        if (pending.FiscalPlan.MotionPending)
        {
            GameRun.ResolveDismissal();
            if (GameRun.Phase == GameRun.PhaseKind.Ended) return 1;
        }

        if (!GameRun.CanAdvance)
        {
            Fail("期 " + period + " の後に次の期へ進めない（CanAdvance が false・期の状態 " + GameRun.Phase + "）");
            return -1;
        }

        GameRun.Advance();
        return 0;
    }

    // (m) 何もしない方針で議案の出たシード（分母つき・出なくても赤にしない）と、可決の経路の本体（ForceDismissalMotion で必ず 1 回通す）
    private static bool CheckDismissalPath()
    {
        var seedsIssued = 0;
        var seedsEnded = 0;
        for (var seed = 1L; seed <= DismissalSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            var issuedHere = 0;
            for (var period = 1; period <= DismissalMaxPeriods; period++)
            {
                var step = CloseWithoutDecisions(out var issued, out _);
                if (step < 0) return false;
                issuedHere = System.Math.Max(issuedHere, issued);
                if (step == 1)
                {
                    seedsEnded++;
                    break;
                }
            }

            if (issuedHere > 0) seedsIssued++;
        }

        _note = "何もしない方針で議案の出たシード " + seedsIssued + " / " + DismissalSeeds + "・可決で終わったシード " + seedsEnded;

        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!HqProposalView.TryClosePeriod()) return Fail("本体: 期 1 を閉じられない");
        if (!CoreLoop.ForceDismissalMotion(GameRun.PendingWorld)) return Fail("本体: ForceDismissalMotion が false（議案を出せない）");
        if (GameRun.CanAdvance) return Fail("本体: 未採決の議案があるのに CanAdvance が真");
        var openedPeriod = GameRun.PeriodNumber;
        GameRun.Advance();
        if (GameRun.PeriodNumber != openedPeriod || GameRun.Phase != GameRun.PhaseKind.Closed)
            return Fail("本体: 未採決の議案で Advance が進んだ（期 " + GameRun.PeriodNumber + "・期の状態 " + GameRun.Phase + "）");
        var closedResult = GameRun.LastResult;
        GameRun.CloseQuarter();
        if (GameRun.Phase != GameRun.PhaseKind.Closed || !ReferenceEquals(closedResult, GameRun.LastResult))
            return Fail("本体: 閉じた後の CloseQuarter が動いた（期の状態 " + GameRun.Phase + "）");
        var vote = GameRun.ResolveDismissal();
        if (!vote.Passed || GameRun.Phase != GameRun.PhaseKind.Ended)
            return Fail("本体: 採決が可決で終わらない（可決 " + vote.Passed + "・期の状態 " + GameRun.Phase + "）");
        if (GameRun.EndedBy != GameRun.EndKind.Dismissed) return Fail("本体: 終わった理由が解任でない");
        if (GameRun.CanAdvance) return Fail("本体: 終わった後に CanAdvance が真");
        GameRun.Advance();
        if (GameRun.PeriodNumber != openedPeriod || GameRun.Phase != GameRun.PhaseKind.Ended)
            return Fail("本体: 終わった後に Advance が進んだ（期 " + GameRun.PeriodNumber + "・期の状態 " + GameRun.Phase + "）");
        GameRun.CloseQuarter();
        if (GameRun.Phase != GameRun.PhaseKind.Ended || !ReferenceEquals(closedResult, GameRun.LastResult))
            return Fail("本体: 終わった後に CloseQuarter が動いた");
        GameRun.ResetAll();
        return GameRun.Phase == GameRun.PhaseKind.NotStarted || Fail("本体: ResetAll の後に NotStarted でない（" + GameRun.Phase + "）");
    }

    // (v) 自然に出た議案の画面の数字が、その経路の条件を満たす（全部承認・シード 1〜20・最大 40 期）。判定は画面に出る数字（CoreLoop）で行う。
    // A は画面の達成度（整数の %）のどれかが 80 未満・B は画面の直近 3 年度の営業利益が 3 年度とも負、または直近の通算が負に加え、前の年度末（期 P−4）に予告（LossConcern）が立っていた・C は画面の使用可能現金が画面の 0.75 期分未満
    // 予告は期ごとに閉じた直後の値を控える（期 P の値は判定のあとに取り直されるので使わない）。根拠: Core の AnnualReview.Step（経路 B は前の年度末の LossConcern を見てから取り直す）
    private static bool CheckNaturalReasonFigures()
    {
        var byRoute = new int[4];
        var mismatches = new List<string>();
        var seedsWithMotion = 0;
        var motions = 0;
        var lossMotions = 0;
        var lossForecastStood = 0;
        for (var seed = 1L; seed <= DismissalSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            var seen = false;
            var forecastAfterClose = new bool[DismissalMaxPeriods + 1];
            for (var period = 1; period <= DismissalMaxPeriods; period++)
            {
                if (GameRun.Phase != GameRun.PhaseKind.Open) return Fail("シード " + seed + "・期 " + period + ": 期が開いていない（期の状態 " + GameRun.Phase + "）");
                ApproveAllThisPeriod();
                if (!HqProposalView.TryClosePeriod()) return Fail("シード " + seed + "・期 " + period + ": 全部承認の後に閉じられない（期の状態 " + GameRun.Phase + "）");
                if (GameRun.ForcedMotion) return Fail("シード " + seed + "・期 " + period + ": 起動語が無いのに開発用の強制議案の印が立った");
                var world = GameRun.ReadWorld;
                var plan = CoreLoop.PlanOf(world);
                forecastAfterClose[period] = plan != null && plan.LossConcern;
                if (plan != null && plan.MotionPending)
                {
                    if (!seen) seedsWithMotion++;
                    seen = true;
                    motions++;
                    var reason = plan.MotionReason;
                    if (reason >= 1 && reason <= 3) byRoute[reason]++;
                    // 経路 B は前の年度末（期 P−4）に予告が立っていたときだけ出る。期 P の値は判定のあとの値なので見ない
                    var forecastStood = reason == AnnualReview.ReasonLoss && period - 4 >= 1 && forecastAfterClose[period - 4];
                    if (reason == AnnualReview.ReasonLoss)
                    {
                        lossMotions++;
                        if (forecastStood) lossForecastStood++;
                    }

                    var mismatch = FigureMismatch(world, reason, seed, period, forecastStood);
                    if (mismatch != null) mismatches.Add(mismatch);
                    GameRun.ResolveDismissal();
                    if (GameRun.Phase == GameRun.PhaseKind.Ended) break;
                }

                if (!GameRun.CanAdvance) return Fail("シード " + seed + "・期 " + period + ": 次の期へ進めない（期の状態 " + GameRun.Phase + "）");
                GameRun.Advance();
            }
        }

        _note = "自然に出た議案 " + motions + " 件（シード " + seedsWithMotion + " / " + DismissalSeeds + "）・A 達成度 " + RouteCount(byRoute[1]) + "・B 営業赤字 " + RouteCount(byRoute[2]) + "・経路 B の議案 " + lossMotions + " 件中 " + lossForecastStood + " 件で前の年度末に予告が立っていた・C 使用可能現金 " + RouteCount(byRoute[3]) + "・食い違い " + mismatches.Count + " 件";
        if (mismatches.Count == 0) return true;
        return Fail("食い違い " + mismatches.Count + " 件（自然に出た議案 " + motions + " 件・A " + RouteCount(byRoute[1]) + "・B " + RouteCount(byRoute[2]) + "・C " + RouteCount(byRoute[3]) + "）: " + string.Join(" ／ ", mismatches.Take(6)));
    }

    // 全部承認: この期の稟議を承認で決裁する（通らない案は残して閉じる）
    private static void ApproveAllThisPeriod()
    {
        var rows = ProposalBridge.Build();
        for (var j = 0; j < rows.Count; j++) ProposalBridge.Decide(rows[j], HqProposalView.Decision.Approve, out _);
    }

    // 経路の条件を画面の数字が満たさないときは、その数字を書いた文を返す（満たすなら null）。経路 B は前の年度末の予告（forecastStood）も満たす
    private static string FigureMismatch(WorldState world, int reason, long seed, int period, bool forecastStood)
    {
        var where = "シード " + seed + "・期 " + period + "・経路 " + RouteName(reason);
        if (reason == AnnualReview.ReasonDistrust)
        {
            // 経路 A は閉じた年度の柱の達成度を画面に出す。測れない柱は「—」で出るので、測れた柱のどれかが 80 未満かを見る
            var pillars = GameRun.ClosedYearPillarsOf(period);
            if (pillars == null) return where + ": 閉じた年度の柱が控えられていない";
            var percents = Array.ConvertAll(pillars, p => p.ForecastValid ? CoreLoop.PercentOf(p.Achievement) : -1);
            if (Array.Exists(percents, p => p >= 0 && p < 80)) return null;
            var shown = string.Join("・", Array.ConvertAll(percents, p => p < 0 ? "—" : p + "%"));
            var plan = CoreLoop.PlanOf(world);
            var verdict = plan.LastVerdict == AnnualReview.VerdictMiss ? "未達" : plan.LastVerdict == AnnualReview.VerdictMarginal ? "ぎりぎり" : plan.LastVerdict == AnnualReview.VerdictAchieved ? "達成" : "判定なし";
            var cashLow = CoreLoop.OkuPrintedOf(CoreLoop.UsableCashOf(world)) < CoreLoop.OkuPrintedOf(CoreLoop.Cost075Cu(world));
            return where + ": 画面の達成度（" + shown + "）のどれも 80 未満でない（閉じた年度の判定 " + verdict + "・使用可能現金が 0.75 期分未満 " + (cashLow ? "はい" : "いいえ") + "）";
        }

        if (reason == AnnualReview.ReasonLoss)
        {
            // 根拠: タスク 20261109-83c7a715（F8）。画面の字は新聞と同じ換算で作った字と全部一致する
            var shownLoss = CoreLoop.ReasonFigures(world, reason, null);
            if (shownLoss != ReasonFiguresByNewspaper(world, reason)) return where + ": 画面の字「" + shownLoss + "」が新聞と同じ換算の字と違う";
            var window = CoreLoop.LossWindowOf(world);
            if (!((window.Latest < 0 && window.Previous < 0 && window.Oldest < 0) || window.Total < 0))
                return where + ": 画面の直近 3 年度の営業利益 " + CoreLoop.OkuText(window.Latest) + "・" + CoreLoop.OkuText(window.Previous) + "・" + CoreLoop.OkuText(window.Oldest)
                    + " が 3 年度とも負でなく、直近 " + window.Span + " 年度の通算 " + CoreLoop.OkuText(window.Total) + " も負でない";
            if (!forecastStood) return where + ": 予告が前の年度末に立っていない（前の年度末は期 " + (period - 4) + "・その期の終わりの予告が偽、または期が無い）";
            return null;
        }

        if (reason == AnnualReview.ReasonCash)
        {
            // 根拠: タスク 20261109-83c7a715（F8）。画面の字は新聞と同じ換算で作った字と全部一致する
            var shownCash = CoreLoop.ReasonFigures(world, reason, null);
            if (shownCash != ReasonFiguresByNewspaper(world, reason)) return where + ": 画面の字「" + shownCash + "」が新聞と同じ換算の字と違う";
            var usable = CoreLoop.OkuPrintedOf(CoreLoop.UsableCashOf(world));
            var cost = CoreLoop.OkuPrintedOf(CoreLoop.Cost075Cu(world));
            if (usable < cost) return null;
            return where + ": 画面の使用可能現金 " + CoreLoop.OkuText(CoreLoop.UsableCashOf(world)) + " が 0.75 期分 " + CoreLoop.OkuText(CoreLoop.Cost075Cu(world)) + " 以上";
        }

        return where + ": 理由の番号 " + reason + " は経路に無い";
    }

    private static string RouteName(int reason) => reason == AnnualReview.ReasonDistrust ? "A 達成度" : reason == AnnualReview.ReasonLoss ? "B 営業赤字" : reason == AnnualReview.ReasonCash ? "C 使用可能現金" : "不明";

    private static string RouteCount(int count) => count > 0 ? count + " 件" : "未到達";

    // (n) 開いた期の年度・四半期と、閉じた後の期の位置（直近に閉じた期）が、GameRun の期番号の年度・四半期と一致する（議案で終わるまで最大 40 期）
    private static bool CheckFiscalPeriods()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var checkedPeriods = 0;
        for (var period = 1; period <= PillarPeriods; period++)
        {
            var index = period - 1;
            var open = CoreLoop.PlanOf(GameRun.World);
            if (open == null) return Fail("期 " + period + "（開いた期）の年度計画が読めない");
            if (open.NextYearIndex != index / 4 || open.NextQuarter != index % 4)
                return Fail("期 " + period + "（開いた期）の位置が (" + open.NextYearIndex + "," + open.NextQuarter + ")（想定 (" + index / 4 + "," + index % 4 + ")）");
            if (GameRun.YearOfIndex(open.NextYearIndex) != GameRun.YearOf(period) || open.NextQuarter + 1 != GameRun.QuarterOf(period))
                return Fail("期 " + period + " の年度・四半期が GameRun の「" + GameRun.LabelOf(period) + "」と違う");
            var step = CloseWithoutDecisions(out _, out var closed);
            if (step < 0) return false;
            if (!closed.LastClosedValid || closed.LastClosedYearIndex != index / 4 || closed.LastClosedQuarter != index % 4)
                return Fail("期 " + period + "（閉じた期）の位置が (" + closed.LastClosedYearIndex + "," + closed.LastClosedQuarter + ")（想定 (" + index / 4 + "," + index % 4 + ")）");
            checkedPeriods++;
            if (step == 1) break;
        }

        _note = checkedPeriods + " 期ぶん（議案で終わったらそこまで）";
        return checkedPeriods > 0 || Fail("1 期も調べられなかった");
    }

    // (o) 画面に出す柱の今の値（AppHeader.PlanPillars）が、履歴から算出した表示と一致する
    private static bool CheckPillarText()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var compared = 0;
        for (var period = 1; period <= PillarPeriods; period++)
        {
            WorldState world = GameRun.World;
            var view = CoreLoop.PlanOf(world);
            var shown = AppHeader.PlanPillars;
            if (shown.Count != view.PillarCount)
                return Fail("期 " + period + " の柱の数が画面 " + shown.Count + "・Core " + view.PillarCount + " で違う");
            for (var i = 0; i < view.PillarCount; i++)
            {
                var pillar = view.Pillars[i];
                if (!pillar.ForecastValid) continue;
                var expected = ExpectedPillar(world, view.NextQuarter, pillar.Id);
                var text = shown[i].NowText;
                if (text != expected)
                    return Fail("期 " + period + " の柱 " + pillar.Id + " の画面の今の値「" + text + "」が読み直し（" + expected + "）と違う");
                compared++;
            }

            var step = CloseWithoutDecisions(out _, out _);
            if (step < 0) return false;
            if (step == 1) break;
        }

        _note = compared + " 件の柱の値を比べた";
        return compared > 0 || Fail("比べられた柱が 0 件");
    }

    // 柱の今の値を読み直す（AnnualReview.Measure の式）。柱 1 は売上・柱 2 は EBITDA（営業利益＋その年度の四半期ごとの償却）の年換算（億ドル・表示と同じ単位）・柱 3 は ROE の %
    private static string ExpectedPillar(WorldState world, int elapsed, int id)
    {
        if (id == 3)
        {
            long equity = Carrier.Core.Economy.BusinessEconomy.Equity(world, 0).Raw;
            return equity > 0
                ? (100.0 * Carrier.Core.Market.IpoWiring.NetIncome4Of(world, 0).Raw / equity)
                    .ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                : "—";
        }

        long sum = 0;
        for (var k = 1; k <= elapsed; k++)
            sum += Carrier.Core.Economy.Sr.Read(world, id == 1 ? Carrier.Core.Economy.Sr.C7_Revenue : Carrier.Core.Economy.Sr.C8_OperatingIncome, k);
        if (id == 2)
            for (var q = 0; q < elapsed; q++) sum += world.FiscalPlan.DaQuarter[q];
        return Money.ShowCu(sum * 4 / elapsed);
    }

    // (z70) 出荷物の始め方で、関所の期（16）は次の期で効く仕組みを止めない。何もしない遊びは 12 期で解任されるので、毎期の前に信任を満たして進める
    private static bool CheckGateKeepsNextPeriodMechanics()
    {
        GameRun.ResetAll();
        GameRun.StartNew(GameRun.Start.Unityroom(SeedA));
        var gate = GameRun.GatePeriod;
        if (gate != GameRun.ShortTermPeriods || GameRun.TermPeriods != GameRun.UnityroomMaxPeriods)
            return Fail("関所 " + gate + "・最後の期 " + GameRun.TermPeriods + "（想定 " + GameRun.ShortTermPeriods + "・" + GameRun.UnityroomMaxPeriods + "）");
        while (GameRun.PeriodNumber < gate)
        {
            var f = GameRun.World.FiscalPlan;
            for (var d = 0; d < f.DirectorTrust.Length; d++) f.DirectorTrust[d] = Carrier.Core.Model.Fx.FromInt(100);
            var step = CloseWithoutDecisions(out _, out _);
            if (step < 0) return false;
            if (step == 1) return Fail("期 " + GameRun.PeriodNumber + " で解任で終わった（信任を満たしても）");
        }
        if (!GameRun.IsTermEndPeriod(gate) || GameRun.IsFinalPeriod(gate)) return Fail("期 16 の語と仕組みの区別が違う（語 " + GameRun.IsTermEndPeriod(gate) + "・本当の最後 " + GameRun.IsFinalPeriod(gate) + "）");
        if (!GameRun.IsFinalPeriod(GameRun.UnityroomMaxPeriods)) return Fail("期 40 が本当の最後の期になっていない");
        if (!MeetingController.VoiceTopicAllowed) return Fail("期 16 の経営会議で声の議題が止まる");
        if (MeetingController.LeftAgendaTitles().Length < 3)
            return Fail("期 16 の経営会議に方針の議題が無い（" + string.Join("・", MeetingController.LeftAgendaTitles()) + "）");
        var fp = GameRun.World.FiscalPlan;
        for (var d = 0; d < fp.DirectorTrust.Length; d++) fp.DirectorTrust[d] = Carrier.Core.Model.Fx.FromInt(100);
        if (!HqProposalView.TryClosePeriod()) return Fail("期 16 を閉じられない");
        if (GameRun.PendingWorld != null && GameRun.PendingWorld.FiscalPlan.MotionPending) GameRun.ResolveDismissal();
        if (!GameRun.AtGate) return Fail("期 16 を閉じた後に関所に止まらない（期の状態 " + GameRun.Phase + "）");
        var input = new BoardMainInput();
        if (input.IsFinalTerm || !input.WaitingAgendaShown || !input.IsLastTerm)
            return Fail("関所の取締役会: 本当の最後 " + input.IsFinalTerm + "・取締役会待ちの議題 " + input.WaitingAgendaShown + "・語の最後 " + input.IsLastTerm + "（想定 偽・真・真）");
        _note = "シード " + SeedA + "・期 1〜16 を信任を満たして閉じ、関所で止まった";
        return true;
    }

    // (z77) 関所なしの出荷物の始め方（EARLYACCESS の ShowcaseGatePeriod 0 と同じ開き方を引数で作る）。信任を満たして毎期を閉じ、上場か期 40 まで回す
    private static bool CheckNoGateRunsToForty()
    {
        GameRun.ResetAll();
        GameRun.StartNew(new GameRun.Start(SeedA, GameRun.UnityroomMaxPeriods, 0, true));
        if (GameRun.GatePeriod != 0) return Fail("関所が " + GameRun.GatePeriod + "（想定 0）");
        var reachedMidterm = false;
        while (GameRun.Phase != GameRun.PhaseKind.Ended)
        {
            var period = GameRun.PeriodNumber;
            if (period > GameRun.UnityroomMaxPeriods) return Fail("期 " + period + " まで進んだ（最長 " + GameRun.UnityroomMaxPeriods + "）");
            var f = GameRun.World.FiscalPlan;
            for (var d = 0; d < f.DirectorTrust.Length; d++) f.DirectorTrust[d] = Carrier.Core.Model.Fx.FromInt(100);
            if (!HqProposalView.TryClosePeriod()) return Fail("期 " + period + " を閉じられない（期の状態 " + GameRun.Phase + "）");
            if (GameRun.Phase == GameRun.PhaseKind.Ended) break;
            if (GameRun.PendingWorld != null && GameRun.PendingWorld.FiscalPlan.MotionPending)
            {
                GameRun.ResolveDismissal();
                if (GameRun.Phase == GameRun.PhaseKind.Ended) break;
            }
            if (period == GameRun.ShortTermPeriods && (GameRun.AtGate || GameRun.IsLastTermPeriod))
                return Fail("期 16 を閉じた後に最後の期として止まった（関所 " + GameRun.AtGate + "）");
            if (GameRun.IsLastTermPeriod)
            {
                if (!GameRun.CloseBoardAtTermEnd()) return Fail("期 " + period + " の取締役会を閉じても終わらない");
                break;
            }
            if (!GameRun.CanAdvance) return Fail("期 " + period + " の後に次の期へ進めない（期の状態 " + GameRun.Phase + "）");
            GameRun.Advance();
            if (GameRun.PeriodNumber == GameRun.ShortTermPeriods + 1)
            {
                if (CoreLoop.PlanOf(GameRun.World)?.IsMidterm != true) return Fail("期 17 が中計になっていない（議長の場面が中計を告げない）");
                reachedMidterm = true;
            }
        }
        if (GameRun.EndPeriodNumber <= GameRun.ShortTermPeriods)
            return Fail("期 " + GameRun.EndPeriodNumber + " で終わった（" + GameRun.EndedBy + "・期 16 を越えていない）");
        if (!reachedMidterm) return Fail("期 17 を通っていない");
        if (GameRun.EndedBy == GameRun.EndKind.TermUnfinished && GameRun.EndPeriodNumber != GameRun.UnityroomMaxPeriods)
            return Fail("準備の途中で期 " + GameRun.EndPeriodNumber + " に終わった（想定 期 " + GameRun.UnityroomMaxPeriods + "）");
        _note = "シード " + SeedA + "・期 " + GameRun.EndPeriodNumber + " で " + GameRun.EndedBy + " で終わった（期 16 は止まらず期 17 は中計）";
        return true;
    }

    // (p) 慣らしの年（期 1〜4）は、現金を 0 にして閉じても議案が出ず、段階は 2 以上にならない（B・C も含む）
    private static bool CheckTrainingYear()
    {
        var closes = 0;
        for (var seed = 1L; seed <= TrainingSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            for (var period = 1; period <= 4; period++)
            {
                GameRun.World.Cash[0] = new Carrier.Core.Model.Money(0L);
                var step = CloseWithoutDecisions(out var issued, out var closed);
                if (step < 0) return false;
                closes++;
                if (issued > 0 || closed.MotionPending || closed.Stage >= 2)
                    return Fail("シード " + seed + "・期 " + period + "（慣らしの年）: 議案 " + issued + "・未採決 " + closed.MotionPending + "・段階 " + closed.Stage + "（想定 議案 0・段階 0〜1）");
                if (step == 1) return Fail("シード " + seed + "・期 " + period + "（慣らしの年）が可決で終わった");
            }
        }

        _note = closes + " 期ぶん（" + TrainingSeeds + " シード×慣らしの年の 4 期・現金 0 で閉じた）";
        return true;
    }

    // (q) debugdismiss の判定は UNITYROOM の定義で無効・起動語が無ければ議案を出さない（判定の表の 4 通りを実行で確かめる）
    private static bool CheckDebugDismissGate()
    {
        if (DebugDismissal.Allowed(true, true)) return Fail("UNITYROOM の定義があるのに起動語で有効になる");
        if (DebugDismissal.Allowed(true, false) || DebugDismissal.Allowed(false, false)) return Fail("起動語が無いのに有効になる");
        if (!DebugDismissal.Allowed(false, true)) return Fail("UNITYROOM の定義が無く起動語があるのに無効になる");
        if (DebugDismissal.Requested) return Fail("バッチの起動（-opts なし）で有効になっている");
        if (DebugCashShort.Requested) return Fail("バッチの起動（-opts なし）で debugcashshort が有効になっている");
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（(q)）");
        var plan = GameRun.PendingWorld.FiscalPlan;
        _note = "起動語なしの期 1 の議案 " + plan.MotionIssuedCount + " 件";
        return (plan.MotionIssuedCount == 0 && !plan.MotionPending) || Fail("起動語が無いのに期 1 の後に議案が出た");
    }

    // (r) 解職の採決 → 社長室を去る（一択）→ 最終業績録（採決の後の値・見本の判断は出ない）→ タイトルへ（ResetAll）→ 再開始
    private static bool CheckEndingPath()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（(r)）");
        if (!CoreLoop.ForceDismissalMotion(GameRun.PendingWorld)) return Fail("議案を出せない（(r)）");
        var vote = GameRun.ResolveDismissal();
        if (!vote.Passed || GameRun.Phase != GameRun.PhaseKind.Ended) return Fail("採決が可決で終わらない（可決 " + vote.Passed + "・期の状態 " + GameRun.Phase + "）");
        var leave = new LeaveView(() => { }, GameRun.LabelOf(GameRun.EndPeriodNumber) + " 取締役会").Root;
        var choices = leave.Query<Button>(className: "leave__choice").ToList().Count(button => button.enabledSelf);
        if (choices != 1) return Fail("一択の社長室を去る画面の押せる選択が " + choices + " 件（想定 1）");
        if (leave.Query(className: "leave__not-built").ToList().Count != 2) return Fail("一択の画面に作っていない道の札（バツと帯）が 2 枚無い");
        var ending = new EndingView(() => { }).Root;
        var texts = ending.Query<Label>().ToList().Select(label => label.text).ToList();
        var subs = CoreLoop.SubscribersManOf(GameRun.EndWorld).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "万人";
        if (!texts.Exists(text => text != null && text.Contains(subs))) return Fail("最終業績録に採決の後の加入者（" + subs + "）が無い");
        if (texts.Exists(text => text != null && text.Contains("承認履歴：なし"))) return Fail("終わった後の最終業績録に見本の「承認履歴：未取得」が残っている（承認の履歴は読めている）");
        if (!DecisionRowsInside(ending, out var rowError)) return Fail(rowError);
        GameRun.ResetAll();
        if (GameRun.Phase != GameRun.PhaseKind.NotStarted) return Fail("タイトルへ（ResetAll）の後に NotStarted でない");
        GameRun.StartNew(SeedA);
        return GameRun.Phase == GameRun.PhaseKind.Open || Fail("再開始の後に Open でない");
    }

    // (z67) 採決の演出の台本は Core の票と同じ結果を言う（演出は採決の前に DirectorVotes を読み、確定は ResolveDismissal）
    private static bool CheckVoteMovieScript()
    {
        string Name(string portrait) => portrait;
        var order = new List<string> { "enomoto", "mizuno", "aihara" };
        foreach (var low in new[] { 2, 4 })
        {
            GameRun.ResetAll();
            GameRun.StartNew(SeedA);
            if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（(z67)）");
            var plan = GameRun.PendingWorld.FiscalPlan;
            for (var d = 0; d < FiscalPlanState.Directors; d++) plan.DirectorTrust[d] = Carrier.Core.Model.Fx.FromInt(d < low ? 20 : 80);
            AnnualReview.IssueMotion(plan, AnnualReview.ReasonCash);
            var votes = DismissalVote.DirectorVotes(plan, out var passed);
            var beats = DismissalVoteScript.Build(plan.MotionReason, false, AnnualReview.ReasonDistrust, AnnualReview.ReasonLoss, AnnualReview.ReasonCash, 2, votes, passed, order, Name);
            var speakers = beats.Where(b => b.Kind == DismissalVoteScript.BeatKind.Vote).Select(b => b.Portrait).ToList();
            if (speakers.Count != 4 || speakers.Distinct().Count() != 4) return Fail("票を言う人が 4 人 1 回ずつでない: " + string.Join(",", speakers));
            if (beats[0].Text.Contains("未達")) return Fail("経路 C の議長の 1 枚目が未達を言う: " + beats[0].Text);
            var yes = DismissalVoteScript.YesCount(beats);
            var result = GameRun.ResolveDismissal();
            if (yes != result.Yes || passed != result.Passed) return Fail("演出の賛成 " + yes + "・可決 " + passed + " が Core の採決（賛成 " + result.Yes + "・可決 " + result.Passed + "）と違う");
            var said = beats.First(b => b.Kind == DismissalVoteScript.BeatKind.Result).Text;
            if (!said.Contains("賛成" + result.Yes + "、反対" + result.No) || !said.Contains(result.Passed ? "可決" : "否決")) return Fail("結果の台詞が採決と違う: " + said);
        }
        GameRun.ResetAll();
        _note = "否決（賛成 2）と可決（賛成 4）の台本が Core の採決と一致";
        return true;
    }

    // (s) ギャラリーの社長室を去る画面は従来の三択（選択のボタン 3 つ）
    private static bool CheckGalleryLeave()
    {
        var root = new LeaveView(() => { }, () => { }, () => { }).Root;
        var count = root.Query<Button>(className: "leave__choice").ToList().Count;
        return count == 3 || Fail("ギャラリーの社長室を去る画面の選択が " + count + " 件（想定 3）");
    }

    // (t) 終了の通知（GameRun.GameEnded）は可決のときだけ 1 回出る。画面の購読（MeetingController）は batch では動かせないので、通知の契約を見る
    private static bool CheckEndNotice()
    {
        var saved = GameRun.GameEnded;
        var notices = 0;
        GameRun.GameEnded = () => notices++;
        try
        {
            GameRun.ResetAll();
            GameRun.StartNew(SeedA);
            if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（(t) の否決）");
            var plan = GameRun.PendingWorld.FiscalPlan;
            for (var d = 0; d < FiscalPlanState.Directors; d++) plan.DirectorTrust[d] = Carrier.Core.Model.Fx.FromInt(d < 2 ? 20 : 80);
            AnnualReview.IssueMotion(plan, AnnualReview.ReasonCash);
            var rejected = GameRun.ResolveDismissal();
            if (rejected.Passed || notices != 0) return Fail("否決のとき通知が出た（可決 " + rejected.Passed + "・通知 " + notices + "）");

            GameRun.ResetAll();
            GameRun.StartNew(SeedA);
            if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（(t) の可決）");
            if (!CoreLoop.ForceDismissalMotion(GameRun.PendingWorld)) return Fail("議案を出せない（(t) の可決）");
            var passed = GameRun.ResolveDismissal();
            if (!passed.Passed || notices != 1) return Fail("可決のとき通知が 1 回出ていない（可決 " + passed.Passed + "・通知 " + notices + "）");
            _note = "否決 0 回・可決 1 回で通知を確かめた";
            return true;
        }
        finally
        {
            GameRun.GameEnded = saved;
        }
    }

    // (u) 最終業績録の値は採決の後の世界（GameRun.EndWorld）そのもので、その値を出している
    private static bool CheckEndingWorld()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（(u)）");
        WorldState pending = GameRun.PendingWorld;
        if (!CoreLoop.ForceDismissalMotion(pending)) return Fail("議案を出せない（(u)）");
        var vote = GameRun.ResolveDismissal();
        if (!vote.Passed) return Fail("採決が可決でない（(u)）");
        if (!ReferenceEquals(GameRun.EndWorld, pending)) return Fail("終わった後の世界が採決した世界と違う");
        var ending = new EndingView(() => { }).Root;
        var texts = ending.Query<Label>().ToList().Select(label => label.text).ToList();
        // 根拠: タスク 20261109-83c7a715（F8）。期待値は新聞と同じ換算（Money.Show の旧い億）で作る
        var cash = Money.Show(GameRun.LastResult.CashAfter) + "ドル";
        var subs = CoreLoop.SubscribersManOf(GameRun.EndWorld).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "万人";
        if (!texts.Exists(text => text != null && text.Contains(cash)) || !texts.Exists(text => text != null && text.Contains(subs)))
            return Fail("最終業績録の値（" + subs + "・" + cash + "）が採決の後の世界と一致しない");
        _note = "最終の値 " + subs + "・" + cash;
        return true;
    }

    // (z50) 解職の理由の字（直近 3 年度の営業利益・使用可能現金と 0.75 期分）は、新聞と同じ換算（Money.Show の旧い億）で作った字と全部一致する。期 1 の世界で見る（議案は要らない）
    // 根拠: タスク 20261109-83c7a715（F8）。旧い換算（ToString("0.0")）と字が変わる値だけを使う（変わらない値では旧い換算でも通るため）
    private static bool CheckReasonFiguresNewspaperConversion()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（(z50)）");
        var world = GameRun.PendingWorld;
        var usable = CoreLoop.UsableCashOf(world);
        var cost = CoreLoop.Cost075Cu(world);
        if (!Distinguishes(usable) || !Distinguishes(cost)) return Fail("見分けの付く現金の値が無い（旧い換算でも同じ字になる）");
        foreach (var reason in new[] { AnnualReview.ReasonLoss, AnnualReview.ReasonCash })
        {
            var shown = CoreLoop.ReasonFigures(world, reason, null);
            var expected = ReasonFiguresByNewspaper(world, reason);
            if (shown != expected) return Fail(RouteName(reason) + "の字「" + shown + "」が新聞と同じ換算の字「" + expected + "」と違う");
        }
        _note = "使用可能現金 " + ShownOku(usable) + "・0.75 期分 " + ShownOku(cost);
        return true;
    }

    // 解職の理由の字（経路 B と C）を新聞と同じ換算（Money.Show の旧い億 → 億ドル）で作り直す。CoreLoop.ReasonFigures と同じ並びで、字の比べに使う
    private static string ReasonFiguresByNewspaper(WorldState world, int reason)
    {
        if (reason == AnnualReview.ReasonLoss)
        {
            var window = CoreLoop.LossWindowOf(world);
            return "直近3年度の営業利益 " + ShownOku(window.Latest) + "・" + ShownOku(window.Previous) + "・" + ShownOku(window.Oldest)
                + "／" + window.Span + "年度の通算 " + ShownOku(window.Total);
        }
        return "使える現金 " + ShownOku(CoreLoop.UsableCashOf(world)) + "／営業費用の0.75四半期分 " + ShownOku(CoreLoop.Cost075Cu(world));
    }

    // 億ドルの字（新聞と同じ換算）
    private static string ShownOku(long cu) => Money.ShowCu(cu) + "ドル";

    // 旧い換算（ToString("0.0")）と新聞の換算で字が変わる値か
    private static bool Distinguishes(long cu) => Money.Show(Money.OkuLegacy(cu)) != Money.OkuLegacy(cu).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    // (z51) 閉期後の確保済み（新聞・取締役会の持ち越し・次の期の帯）は、閉期後の世界（GameRun.PendingWorld）の予約の字で揃う。(a) と (b) を両方通す
    // 根拠: タスク 20261109-9a41cd41（予約は今期の支出で閉期に消え、取締役会の承認分だけが残る）。期中の値（HqProposalView.ReservedCash）を出す旧い作りでは (a) が赤になる
    private static bool CheckClosedReservedAgreement() => CheckReservedWithoutBoardApproval() && CheckReservedAfterBoardApproval();

    // (a) 取締役会が待ちの稟議を可決しない期: 期 1 で稟議を承認して閉じる。新聞の確保済みと次の期の帯は閉期後の予約の字、持ち越しの行は予約が 0 のとき出さない
    private static bool CheckReservedWithoutBoardApproval()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var refusals = ApproveAllAsStamped();
        if (!(ReservedSumCu(GameRun.World) > 0L))
            return Fail("期 1 の決裁で Core に予約が立たない（決裁の拒否: " + (refusals.Count == 0 ? "なし" : string.Join("、", refusals.Take(3))) + "）");
        if (!(HqProposalView.ReservedCash > 0f)) return Fail("押印のあとの現金の読み直しで期中の確保済みが立たない（検査の前提）");
        if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（(z51)・(a)）");
        var shown = ClosedReservedShown(GameRun.PendingWorld);
        // 新聞の確保済みの字（一面・比較・会社値は同じ Reserved() から作る）。非公開の Reserved() を反射で読む
        var reservedMethod = typeof(NewspaperView).GetMethod("Reserved", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMemberException("NewspaperView.Reserved が無い（GameRunCheck の (z51) を直す）");
        var newspaperValue = (float)reservedMethod.Invoke(null, null);
        if (Money.ShowOkuFine(newspaperValue) != shown)
            return Fail("新聞の確保済み " + Money.ShowOkuFine(newspaperValue) + "億ドルが閉期後の予約（" + shown + "億ドル）と違う（期中の値は " + Money.Show(HqProposalView.ReservedCash) + "億ドル）");
        var carry = BoardCarryTexts();
        if (shown == Money.ZeroOkuFine)
        {
            if (carry.Exists(text => text.Contains("翌四半期へ持ち越します"))) return Fail("予約が 0 の期に持ち越しの行が出る");
        }
        else if (!carry.Exists(text => text.Contains("確保済み" + shown + "億ドルを翌四半期へ持ち越します。")))
        {
            return Fail("取締役会の持ち越しの行が閉期後の予約（" + shown + "億ドル）と違う");
        }

        GameRun.Advance();
        if (!AppHeader.CashText().Contains("確保済み：" + shown + "億ドル）")) return Fail("次の期の帯の確保済みが閉期後の予約（" + shown + "億ドル）と違う");
        _note = "閉期後の確保済み " + shown + "億ドル（新聞・取締役会・次の期の帯）";
        GameRun.ResetAll();
        return true;
    }

    // (b) 取締役会が待ちの稟議を可決した期: 可決で予約が足され、取締役会の持ち越しの額と次の期の帯の確保済みが同じ（持ち越しが 0 でない道）
    // 組めないときは「未確認」と書いて通す（(a) の赤の判定は変わらない）
    private static bool CheckReservedAfterBoardApproval()
    {
        for (var seed = 1L; seed <= BoardSeedSearch; seed++)
        {
            if (!StartShortOfCash(seed)) continue;
            int? id = null;
            foreach (var row in ProposalBridge.Build())
            {
                var state = GameRun.World.Governance.Proposals.Find(x => x.Id == row.CoreId);
                if (state != null && state.Kind == ProposalKind.LiquidityDefense)
                {
                    id = row.CoreId;
                    break;
                }
            }

            if (id == null) continue;
            var target = ProposalBridge.Build().Find(x => x.CoreId == id.Value);
            if (target == null || !ProposalBridge.Decide(target, HqProposalView.Decision.Approve, out _)) continue;
            if (!HqProposalView.TryClosePeriod()) continue;
            var pending = GameRun.PendingWorld;
            if (pending.Governance.DecisionStates.FindIndex(x => x.ProposalId == id.Value && x.Kind == ProposalDecisionKind.WaitingBoard) < 0) continue;
            if (GovernanceFlow.ResolveBoard(pending, id.Value, true) != DecisionOutcome.Ok)
                return Fail("シード " + seed + "・可決: 取締役会の可決（ResolveBoard true）が通らない（(z51)・(b)）");
            var shown = ClosedReservedShown(pending);
            if (shown == Money.ZeroOkuFine) continue;
            if (!BoardCarryTexts().Exists(text => text.Contains("確保済み" + shown + "億ドルを翌四半期へ持ち越します。")))
                return Fail("シード " + seed + "・可決: 取締役会の持ち越しの行が、可決で足された予約（" + shown + "億ドル）と違う");
            GameRun.Advance();
            if (!AppHeader.CashText().Contains("確保済み：" + shown + "億ドル）"))
                return Fail("シード " + seed + "・可決: 次の期の帯の確保済みが、持ち越しの額（" + shown + "億ドル）と違う");
            _note = "シード " + seed + "・取締役会の可決で足された予約 " + shown + "億ドル（持ち越し・次の期の帯）";
            GameRun.ResetAll();
            return true;
        }

        GameRun.ResetAll();
        _note = "可決の道は未確認（シード 1〜" + BoardSeedSearch + " で、取締役会の可決で予約が 0 でない道を組めなかった）";
        return true;
    }

    // 閉期後の世界の予約の合計の字（億ドル）。新聞・取締役会の持ち越し・次の期の帯が同じ字で出すべき値。Core の予約を直接足す（画面の読み方には頼らない）
    private static string ClosedReservedShown(WorldState world)
    {
        long reserved = 0;
        foreach (var r in world.Governance.Reservations) reserved += r.Cash.Raw;
        return Money.ShowOkuFine(Money.OkuLegacy(reserved));
    }

    // 全部承認を押印（HqProposalView.CommitStagedDecision）と同じ経路で行う。決裁は ProposalBridge.Decide、そのあと押印の末尾と同じく現金の欄を Core の予約から読み直す。
    // 現金の欄は非公開の SharedState にあるので、確保済みと使える額を反射で入れる（検査の中だけ）。拒否された稟議と理由の一覧を返す
    private static List<string> ApproveAllAsStamped()
    {
        var sharedState = typeof(HqProposalView).GetField("SharedState", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null)
            ?? throw new MissingMemberException("HqProposalView.SharedState が無い（GameRunCheck の (z51) を直す）");
        var reservedField = sharedState.GetType().GetField("Reserved")
            ?? throw new MissingMemberException("HqProposalView の現金の欄 Reserved が無い（GameRunCheck の (z51) を直す）");
        var capacityField = sharedState.GetType().GetField("Capacity")
            ?? throw new MissingMemberException("HqProposalView の現金の欄 Capacity が無い（GameRunCheck の (z51) を直す）");
        var refusals = new List<string>();
        foreach (var row in ProposalBridge.Build())
        {
            if (!ProposalBridge.Decide(row, HqProposalView.Decision.Approve, out var reason))
            {
                refusals.Add(row.Number + "（" + reason + "）");
                continue;
            }

            ProposalBridge.CashOfPeriod(out _, out var reserved, out var usable);
            reservedField.SetValue(sharedState, reserved);
            capacityField.SetValue(sharedState, usable);
        }

        return refusals;
    }

    // 世界の予約の合計（CU）。決裁で足された予約の確かめに使う
    private static long ReservedSumCu(WorldState world)
    {
        long reserved = 0;
        foreach (var r in world.Governance.Reservations) reserved += r.Cash.Raw;
        return reserved;
    }

    // 取締役会の報告の本文の字（閉じた期の持ち越しの行を含む）。BoardView.PageLines を反射で呼ぶ（RulesSessionCheck と同じ・非公開の経路）
    private static List<string> BoardCarryTexts()
    {
        var board = typeof(BoardView);
        var itemType = board.GetNestedType("BoardItem", BindingFlags.NonPublic);
        var pageType = board.GetNestedType("BoardPage", BindingFlags.NonPublic);
        var pageLines = board.GetMethod("PageLines", BindingFlags.NonPublic | BindingFlags.Static);
        if (itemType == null || pageType == null || pageLines == null)
            throw new MissingMemberException("BoardView の名前が変わった（GameRunCheck の (z51) を直す）");
        var texts = new List<string>();
        foreach (var row in (Array)pageLines.Invoke(null, new[] { Enum.Parse(itemType, "Report"), Enum.Parse(pageType, "Body") }))
            texts.Add((string)row.GetType().GetField("Item1").GetValue(row));
        return texts;
    }
}
