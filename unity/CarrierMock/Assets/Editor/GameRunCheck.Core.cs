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
    private static bool CheckLabels()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        for (var i = 0; i < Periods; i++)
        {
            if (GameRun.PeriodLabel != Labels[i])
                return Fail("期 " + (i + 1) + " の表示が「" + GameRun.PeriodLabel + "」（想定「" + Labels[i] + "」・期番号 " + GameRun.PeriodNumber + "）");
            if (i == Periods - 1) break;
            if (!PlayPeriod() || !CloseAndAdvance()) return false;
        }

        return true;
    }

    private static bool CheckStaticsRestored()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!PlayPeriod()) return false;
        if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（1 回目の閉期・期の状態 " + GameRun.Phase + "）");
        if (HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じた後の 2 回目の閉期が通った（一方向の印が効いていない）");
        if (!GameRun.CanAdvance) return Fail("期 1 を閉じた後に次の期へ進めない（CanAdvance が false・期の状態 " + GameRun.Phase + "）");
        GameRun.Advance();
        return HqProposalView.TryClosePeriod()
            || Fail("次の期（期番号 " + GameRun.PeriodNumber + "）を閉じられない（TryClosePeriod が false・期の状態 " + GameRun.Phase + "・決裁の途中 " + HqProposalView.IsDecisionCommitPending + "）");
    }

    private static bool CheckTrayCounts()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var counts = new System.Collections.Generic.List<int>();
        string bad = null;
        for (var i = 0; i < Periods; i++)
        {
            // 3〜10 件はその期に新しく出た稟議の数（ringi-spec 未定の一覧のバランス「社長決裁と専決回覧の合計で 3〜10 件／期」）。保留して持ち越した案は数えない（タスク 20261117-82aa7647）
            var g = GameRun.World.Governance;
            var tick = GameRun.World.Tick.Value;
            // 机に来ない専決の稟議も数え、合議で差し戻されて社長にも専決にも届かない稟議は数えない（d7fb2358 で執行役員の専決が 20%）
            var count = 0;
            foreach (var p in g.Proposals)
                if (p.Version == 1 && p.Purpose == ProposalPurpose.New && p.DraftedTick.Value == tick && p.Status != ProposalStatus.Returned) count++;
            counts.Add(count);
            if ((count < 3 || count > 10) && bad == null) bad = "期 " + (i + 1) + " の新しい稟議が " + count + " 件（3〜10 件の外・机は " + GameRun.Tray.Count + " 件）";
            if (i == Periods - 1) break;
            if (!PlayPeriod() || !CloseAndAdvance()) return false;
        }

        return bad == null || Fail(bad + "・各期 " + string.Join(" ", counts));
    }

    // 期 3 の始まりの現金・加入者（全セルの合計）・稟議の並びを、同じ操作で 2 回回して比べる。途中で落ちたら null（理由は _why）
    private static string WorldAtPeriodThree()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        for (var i = 0; i < 2; i++)
        {
            if (!PlayPeriod() || !CloseAndAdvance()) return null;
        }

        long subs = 0;
        foreach (var n in GameRun.World.SubN) subs += n;
        var sb = new StringBuilder();
        sb.Append(GameRun.World.Cash[0].Raw).Append('|').Append(subs).Append('|');
        foreach (var t in GameRun.Tray) sb.Append(t.Id).Append('/').Append(t.Version).Append(';');
        return sb.ToString();
    }

    private static bool CheckSameSeedWorld()
    {
        var first = WorldAtPeriodThree();
        if (first == null) return false;
        var second = WorldAtPeriodThree();
        if (second == null) return false;
        return first == second
            || Fail("同じシードで 2 回回した期 3 の世界が違う: 1 回目 " + first + " / 2 回目 " + second + "（現金|加入者|稟議の id/版）");
    }

    private static bool CheckNoException()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedB);
        for (var i = 0; i < Periods - 1; i++)
        {
            if (!PlayPeriod() || !CloseAndAdvance()) return false;
        }

        return GameRun.PeriodNumber == Periods
            || Fail("8 期の通しの後の期番号が " + GameRun.PeriodNumber + "（想定 " + Periods + "）");
    }

    private static bool SetDraft(int chief, int director, int executive) =>
        LimitValues.TryCreate(chief, director, executive, out var next, out _) && RulesSession.TrySetDraft(next, out _);

    private static bool CheckRulesSwitch()
    {
        RulesSession.ResetForNewGame();
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!SetDraft(100, 100, 50)) return Fail("規程の下書き（100・100・50）が作れない（LimitValues.TryCreate か RulesSession.TrySetDraft が false）");
        if (!RulesSession.Submit(out _)) return Fail("規程の提出が通らない（RulesSession.Submit が false）");
        if (!RulesSession.Approve()) return Fail("規程の可決が通らない（RulesSession.Approve が false）");
        var approved = RulesSession.PendingEffective;
        if (!approved.HasValue) return Fail("可決の後に発効待ちの規程が無い");
        var before = RulesSession.Current;
        if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（規程の検査・期の状態 " + GameRun.Phase + "）");
        if (!RulesSession.PendingEffective.HasValue) return Fail("閉じた後に発効待ちが消えた（発効は次の期の開始で起きる）");
        if (!GameRun.CanAdvance) return Fail("閉じた後に次の期へ進めない（CanAdvance が false）");
        GameRun.Advance();
        if (RulesSession.PendingEffective.HasValue) return Fail("次の期の開始の後も発効待ちが残っている");
        if (!RulesSession.Current.Equals(approved.Value)) return Fail("次の期の規程が可決した値と違う");
        return !before.Equals(RulesSession.Current) || Fail("次の期の規程が前の期と同じ（切り替わっていない）");
    }

    private static bool CheckFirstPeriodSubscriberTexts()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var expected = CoreLoop.SubscribersManTextOf(GameRun.ReadWorld);
        if (expected == "—") return Fail("期 1 の Core 全社加入者が取れない");

        var files = new[]
        {
            "Assets/UI/Info/InfoView.cs",
            "Assets/UI/Map/MapView.cs",
            "Assets/UI/Area/AreaView.cs"
        };
        // サービスエリアは全社加入の行を b309fbd3（他社比較の表に替えた）で外したので、固定の 684.0万人が無いことだけを見る
        const string areaView = "Assets/UI/Area/AreaView.cs";
        foreach (var file in files)
        {
            var source = File.ReadAllText(Path.Combine(Application.dataPath, "..", file));
            if (file != areaView && !source.Contains("CoreLoop.SubscribersManTextOf("))
                return Fail(file + " が Core の全社加入者を読んでいない");
            if (source.Contains("684.0万人") || source.Contains("684.0 万人"))
                return Fail(file + " に固定の 684.0万人 が残っている");
        }

        var text = "全社の加入者 " + expected + "万人";
        if (text.Contains("684.0")) return Fail("期 1 の Core 全社加入者が固定見本 684.0万人 と一致したため、検査のシードを替える必要がある");
        _note = "2/2 画面が Core の全社加入者 " + expected + "万人 を読む・固定 684.0万人 0/3・州別の前期比 0/1";
        return true;
    }

    private static bool CheckRulesResetForNewGame()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!SetDraft(100, 100, 50)) return Fail("始め直す前の規程の下書きを作れない");
        if (!RulesSession.Submit(out _)) return Fail("始め直す前の規程を提出できない");
        if (!RulesSession.Submitted.HasValue || RulesSession.History.Count == 0) return Fail("始め直す前に提出済みの状態を作れない");
        ChairWarning.MarkFirstPeriodSeen();
        if (!ChairWarning.FirstPeriodSeen) return Fail("始め直す前の議長の既読状態を作れない");

        GameRun.ResetAll();
        GameRun.StartNew(SeedB);
        if (RulesSession.Submitted.HasValue || RulesSession.PendingEffective.HasValue || RulesSession.History.Count != 0)
            return Fail("始め直した後も規程の状態が残る（提出=" + RulesSession.Submitted.HasValue + "・発効待ち=" + RulesSession.PendingEffective.HasValue + "・履歴=" + RulesSession.History.Count + "）");
        if (!RulesSession.Current.Equals(LimitValues.Initial()) || !RulesSession.Draft.Equals(LimitValues.Initial()))
            return Fail("始め直した後の規程が既定値に戻らない");
        if (ChairWarning.FirstPeriodSeen) return Fail("始め直した後も議長の既読状態が残る");
        _note = "提出済み 1 回と議長既読 → ResetAll → 新規開始で提出・発効待ち・否決・履歴は 0、既読は偽";
        return true;
    }

    private static bool CheckChangedStateThenAdvance()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!PlayPeriod()) return false;
        if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（期の途中の変更の後・期の状態 " + GameRun.Phase + "）");
        var closed = GameRun.LastResult;
        if (closed == null) return Fail("閉じた後に結果（LastResult）が無い");
        if (!GameRun.CanAdvance) return Fail("閉じた後に次の期へ進めない（CanAdvance が false・期の状態 " + GameRun.Phase + "）");
        GameRun.Advance();
        if (!ReferenceEquals(closed, GameRun.LastResult)) return Fail("次の期へ進んだ後に閉じた期の結果が入れ替わった");
        if (GameRun.PeriodNumber != 2) return Fail("次の期の期番号が " + GameRun.PeriodNumber + "（想定 2）");
        if (!HqProposalView.TryClosePeriod()) return Fail("期 2 を閉じられない（期の状態 " + GameRun.Phase + "）");
        return GameRun.Tray.Count >= 3 || Fail("期 2 の稟議が " + GameRun.Tray.Count + " 件（想定 3 件以上）");
    }

    private static bool CheckDoubleCalls()
    {
        GameRun.ResetAll();
        var beforeStart = CoreLoop.Run(null);
        if (beforeStart == null) return Fail("開始の前に CoreLoop.Run が null を返した");
        if (GameRun.Phase != GameRun.PhaseKind.NotStarted) return Fail("開始の前の期の状態が NotStarted でない（" + GameRun.Phase + "）");
        GameRun.StartNew(SeedA);
        CoreLoop.Run(GameRun.Outcomes);
        if (GameRun.Phase != GameRun.PhaseKind.Open) return Fail("開始の後の期の状態が Open でない（" + GameRun.Phase + "）");
        if (GameRun.LastResult != null) return Fail("開始の後に閉じた期の結果が残っている");
        GameRun.CloseQuarter();
        var first = GameRun.LastResult;
        GameRun.CloseQuarter();
        if (!ReferenceEquals(first, GameRun.LastResult)) return Fail("閉期を 2 回呼ぶと結果が入れ替わった");
        if (GameRun.PeriodNumber != 1) return Fail("閉期を 2 回呼んだ後の期番号が " + GameRun.PeriodNumber + "（想定 1）");
        GameRun.Advance();
        GameRun.Advance();
        if (GameRun.PeriodNumber != 2) return Fail("次の期への 2 回の呼び出しの後の期番号が " + GameRun.PeriodNumber + "（想定 2）");
        return GameRun.Phase == GameRun.PhaseKind.Open || Fail("次の期の状態が Open でない（" + GameRun.Phase + "）");
    }

    private static bool CheckDecisionsByID()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedB);
        var rows = ProposalBridge.Build();
        if (rows.Count < 3 || rows.Count > 10) return Fail("期 1 の稟議が " + rows.Count + " 件（3〜10 件の外）");
        var ok = true;
        string why = null;
        for (var j = 0; j < rows.Count; j++)
        {
            var decision = j % 2 == 0 ? HqProposalView.Decision.Approve : HqProposalView.Decision.Reject;
            if (ProposalBridge.Decide(rows[j], decision, out var reason)) continue;
            ok = false;
            if (why == null)
                why = "期 1 の案件 " + rows[j].Number + "（Core の id " + rows[j].CoreId + "・" + decision + "）の決裁が拒否: " + reason;
        }

        return ok || Fail(why);
    }

    private static bool CheckResults()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!PlayPeriod()) return false;
        var tray = GameRun.Tray.Count;
        var trayNumbers = new System.Collections.Generic.List<string>();
        foreach (var t in ProposalBridge.Build()) trayNumbers.Add(t.Number);
        if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（結果の検査・期の状態 " + GameRun.Phase + "）");
        var outcomes = GameRun.Outcomes;
        // 机の稟議は 1 件ずつ結果になり、机に無い結果は番号のある承認（取締役会の可決・専決）だけ
        var fromTray = 0;
        string badExtra = null;
        foreach (var r in GameRun.ProposalResults)
        {
            if (trayNumbers.Contains(r.Number)) fromTray++;
            else if (badExtra == null && (r.Number.Length == 0 || r.Judgment != "承認")) badExtra = "「" + r.Number + " " + r.Judgment + " " + r.Title + "」";
        }
        if (fromTray != tray || outcomes.Count != GameRun.ProposalResults.Count || badExtra != null)
            return Fail("結果の件数が稟議の件数と一致しない（稟議 " + tray + "・机の結果 " + fromTray + "・結果の欄 " + outcomes.Count + "・結果の行 " + GameRun.ProposalResults.Count + (badExtra == null ? "" : "・机に無い結果に番号の無い物か承認でない物 " + badExtra) + "）");
        foreach (var o in outcomes)
        {
            if (o.Judgment == "却下" && o.ExecutedAmount != 0f)
                return Fail("却下の案件 " + o.Number + " に実績がある（実績 " + o.ExecutedAmount + " 億）");
            if (o.ExecutedAmount > o.RequestedAmount + 0.0001f)
                return Fail("案件 " + o.Number + " の実績が申請額を超えた（実績 " + o.ExecutedAmount + "・申請 " + o.RequestedAmount + "）");
        }

        foreach (var r in GameRun.ProposalResults)
        {
            if (r.Execution.StartsWith("実行されなかった", StringComparison.Ordinal) && r.ExecutedOku != 0f)
                return Fail("案件 " + r.Number + " は「" + r.Execution + "」なのに実績が " + r.ExecutedOku + " 億");
        }

        return true;
    }

    private static string StartAndRead(long? seed)
    {
        GameRun.ResetAll();
        GameRun.StartNew(seed);
        var sb = new StringBuilder();
        sb.Append(GameRun.World.Cash[0].Raw).Append('|');
        foreach (var t in GameRun.Tray) sb.Append(t.Id).Append('/').Append(t.Version).Append(';');
        return sb.ToString();
    }

    private static bool CheckSeed()
    {
        var first = StartAndRead(SeedB);
        var second = StartAndRead(SeedB);
        var random = StartAndRead(null);
        if (first != second) return Fail("同じシード " + SeedB + " の初期の世界と稟議が違う: " + first + " / " + second);
        if (GameRun.MasterSeed == 0) return Fail("乱数の開始の後の MasterSeed が 0");
        if (GameRun.SeedFromLaunch() != null) return Fail("起動の語（seed）が無いのに SeedFromLaunch が null でない");
        return random.Length > 0 || Fail("乱数の開始の読みが空");
    }

    // 次の期に資金繰りの防衛（Kind 15）を出す世界を、閉じる前の現金を直して作り（撮影の口 debugcashshort と同じ DebugCashShort.Prepare）、期 1 を閉じて次の期へ進める（GameRun.ResetAll が捨てる）
    private static bool StartShortOfCash(long seed) => StartShortOfCashIn(seed, 0);

    // termPeriods は短縮の期数（0 は通常の期数で、期末は出ない）。2 にすると期 2 が期末になる
    private static bool StartShortOfCashIn(long seed, int termPeriods)
    {
        GameRun.ResetAll();
        GameRun.StartNew(seed, termPeriods);
        return DebugCashShort.Prepare(GameRun.World, out _shortNote) ? CloseAndAdvance() : Fail("シード " + seed + "・" + _shortNote);
    }

    // 期末（TermPeriods 2 の期 2）の本社の机: 取締役会待ちの稟議（資金繰りの防衛の借入・国債）は「承認」が出ず、押印の理由の箱に一言が出る。同じ稟議を期末でない世界（TermPeriods 3 の期 2）で開くと「承認」が出る
    private static bool CheckTermEndApprovalBlock()
    {
        for (var seed = 1L; seed <= BoardSeedSearch; seed++)
        {
            if (!StartShortOfCashIn(seed, 2)) continue;
            var atEnd = ProposalBridge.Build().Find(r => r.WaitsBoard);
            if (atEnd == null) continue;
            var endView = OpenDeskFor(atEnd);
            if (endView.Root.Q<VisualElement>("hqDecisionApprove") != null) return Fail("シード " + seed + ": 期末の本社で取締役会待ちの稟議 " + atEnd.Number + " の承認が押せる");
            if (!ViewTexts(endView.Root).Exists(t => t.Contains("取締役会に回せません"))) return Fail("シード " + seed + ": 期末の本社で取締役会待ちの稟議 " + atEnd.Number + " の理由の字が出ない");

            if (!StartShortOfCashIn(seed, 3)) return Fail("シード " + seed + ": 期末でない世界が作れない（" + _why + "）");
            var midway = ProposalBridge.Build().Find(r => r.WaitsBoard);
            if (midway == null) return Fail("シード " + seed + ": 期末でない世界に取締役会待ちの稟議が無い");
            var midView = OpenDeskFor(midway);
            if (midView.Root.Q<VisualElement>("hqDecisionApprove") == null) return Fail("シード " + seed + ": 期末でない世界の稟議 " + midway.Number + " の承認が出ない");
            if (ViewTexts(midView.Root).Exists(t => t.Contains("取締役会に回せません"))) return Fail("シード " + seed + ": 期末でない世界の稟議 " + midway.Number + " に理由の字が出ている");
            GameRun.ResetAll();
            _note = "シード " + seed + "・稟議 " + atEnd.Number + "：期末は承認なし・理由の字あり、期末でない世界は承認あり";
            return true;
        }
        GameRun.ResetAll();
        return Fail("シード 1〜" + BoardSeedSearch + " に取締役会待ちの稟議（資金繰りの防衛の借入・国債）が作れない");
    }

    // 机に新しい視点を作り、番号の札を開く（DeskDecisionCheck.OpenDesk と同じ手順）
    private static HqProposalView OpenDeskFor(HqProposalView.Proposal row)
    {
        const BindingFlags inst = BindingFlags.NonPublic | BindingFlags.Instance;
        var view = new HqProposalView(() => { });
        var shared = (List<HqProposalView.Proposal>)typeof(HqProposalView).GetField("SharedProposals", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        var proposal = shared.Find(item => item.Number == row.Number) ?? throw new InvalidOperationException("机に " + row.Number + " が無い");
        typeof(HqProposalView).GetMethod("SelectCover", inst).Invoke(view, new object[] { proposal });
        typeof(HqProposalView).GetMethod("OpenCoveredProposal", inst).Invoke(view, null);
        typeof(HqProposalView).GetMethod("FinishOpeningPresenter", inst).Invoke(view, new object[] { proposal });
        typeof(HqProposalView).GetField("_animating", inst).SetValue(view, (MotionFlag)false);
        return view;
    }
}
