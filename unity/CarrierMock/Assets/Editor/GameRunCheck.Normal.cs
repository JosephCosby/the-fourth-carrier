using System.Linq;
using UnityEngine.UIElements;

// 通常版（docs/showcase/normal-edition.md）の画面の側の通し: 短縮モードなし・創業からで、競り・選挙・世代交代が動く世界を無人で進め、
// 机の稟議（22・23 型を含む）の題が空にならず、閉期・解職の採決・次の期が止まらないことを見る。回し方: GameRunCheck.Run -items n1
public static partial class GameRunCheck
{
    private const int NormalPeriods = 48;

    private static bool CheckNormalLongRun()
    {
        foreach (long seed in new long[] { 1, 2 })
        {
            GameRun.ResetAll();
            GameRun.StartNew(GameRun.Start.Normal(seed));
            if (GameRun.World.ShowcaseTermEnabled) return Fail("通常版の始まりが短縮モードになっている（seed " + seed + "）");
            if (GameRun.World.FoundedTick < 0) return Fail("通常版の始まりが創業からでない（seed " + seed + "）");
            for (var period = 1; period <= NormalPeriods; period++)
            {
                var rows = ProposalBridge.Build();
                var blank = rows.FirstOrDefault(r => string.IsNullOrEmpty(r.Title) || string.IsNullOrEmpty(r.ListTitle));
                if (blank != null) return Fail("seed " + seed + " 期 " + period + " の稟議（Core の id " + blank.CoreId + "）の題が空");
                foreach (var row in rows)
                    if (ProposalBridge.ApprovalBlockedText(row) == null) ProposalBridge.Decide(row, HqProposalView.Decision.Approve, out _);
                if (!HqProposalView.TryClosePeriod()) return Fail("seed " + seed + " 期 " + period + " を閉じられない（期の状態 " + GameRun.Phase + "）");
                if (GameRun.PendingWorld is { FiscalPlan: { MotionPending: true } })
                {
                    var vote = GameRun.ResolveDismissal();
                    if (vote.Outcome != Carrier.Core.Governance.DecisionOutcome.Ok) return Fail("seed " + seed + " 期 " + period + " の解職の議案を採決できない（" + vote.Outcome + "）");
                    if (vote.Passed)
                    {
                        UnityEngine.Debug.Log("[gamerun-check] 通常版 seed " + seed + " は期 " + period + " に解職（全部承認）");
                        break;
                    }
                }
                if (!GameRun.CanAdvance) return Fail("seed " + seed + " 期 " + period + " を閉じた後に次の期へ進めない（期の状態 " + GameRun.Phase + "）");
                GameRun.Advance();
                if (GameRun.PeriodNumber != period + 1) return Fail("seed " + seed + " 期 " + period + " の次の期番号が " + GameRun.PeriodNumber);
            }
            UnityEngine.Debug.Log("[gamerun-check] 通常版 seed " + seed + " は期 " + GameRun.PeriodNumber + " まで（上場 " + GameRun.World.CompaniesArr[0].Listed + "）");
        }
        return true;
    }

    // 勝ちの録の数字の行（首位の期間・2 位との差・全国シェア）。世界を一時的に自社 600・他社 300 の首位 12 四半期にして読み、終わったら戻す
    private static bool CheckCampaignNumberLines(Carrier.Core.Model.WorldState w)
    {
        var subs = (long[])w.SubN.Clone();
        var streak = w.ShareLeadStreak;
        var active = w.CompaniesArr.Select(c => c.Active).ToArray();
        try
        {
            System.Array.Clear(w.SubN, 0, w.SubN.Length);
            for (var c = 0; c < w.CompaniesArr.Length; c++) w.CompaniesArr[c].Active = c == MapRegions.Player || c == 1;
            w.SubN[Carrier.Core.Model.WorldState.IdxCMS(MapRegions.Player, 0, 0)] = 600;
            w.SubN[Carrier.Core.Model.WorldState.IdxCMS(1, 0, 0)] = 300;
            w.ShareLeadStreak = 12;
            var lines = EndingView.CampaignNumberLines(w);
            if (lines.Length != 2 || lines[0] != "首位を12四半期続け、2位に33.3pt差をつけた。" || lines[1] != "全国シェア 66.7%（実在の首位は32〜41%）")
                return Fail("勝ちの録の数字の行が違う（" + string.Join(" / ", lines) + "）");
            w.ShareLeadStreak = 0;
            lines = EndingView.CampaignNumberLines(w);
            if (lines.Length != 1 || lines[0].Contains("四半期続け")) return Fail("首位でない世界で首位の行が出る（" + string.Join(" / ", lines) + "）");
            return true;
        }
        finally
        {
            System.Array.Copy(subs, w.SubN, subs.Length);
            w.ShareLeadStreak = streak;
            for (var c = 0; c < active.Length; c++) w.CompaniesArr[c].Active = active[c];
        }
    }

    // 通常版の勝ち（normal-edition.md「勝ち」）。達成は Core では帯域 6 枚などが要り無人では届かないので、撮影の口（debugwin）で期 1 の閉期を達成として扱う
    private static bool CheckNormalWinContinue()
    {
        var enabledBefore = AutoSave.Enabled;
        AutoSave.Enabled = true;
        DebugWin.ForcedByCheck = true;
        try
        {
            GameRun.ResetAll();
            GameRun.StartNew(GameRun.Start.Normal(1));
            AutoSave.Write();
            if (!AutoSave.Exists) return Fail("期 1 の続きからを書けない");
            if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない");
            if (GameRun.Phase != GameRun.PhaseKind.Ended || GameRun.EndedBy != GameRun.EndKind.CampaignWon) return Fail("達成した閉期で勝ちの終わりにならない（" + GameRun.Phase + "・" + GameRun.EndedBy + "）");
            if (!AutoSave.Exists) return Fail("勝ちの終わりで続きからが消えた");
            var continued = false;
            var view = new EndingView(null, () => continued = GameRun.ContinueAfterWin());
            var press = view.Root.Query<UnityEngine.UIElements.Button>().ToList().FirstOrDefault(b => b.text == L.T("会社を続ける"));
            if (press == null) return Fail("勝ちの最終業績録に「会社を続ける」が無い");
            if (!CheckCampaignNumberLines(GameRun.EndWorld)) return false;
            InvokeClick(press);
            if (!continued) return Fail("「会社を続ける」を押しても続かない");
            if (GameRun.Phase != GameRun.PhaseKind.Closed || GameRun.EndedBy != GameRun.EndKind.None || GameRun.PeriodNumber != 1) return Fail("続けた後が期 1 の閉じた状態でない（" + GameRun.Phase + "・" + GameRun.EndedBy + "・期 " + GameRun.PeriodNumber + "）");
            if (GameRun.PendingWorld is { FiscalPlan: { MotionPending: true } } && GameRun.ResolveDismissal().Passed) return Fail("期 1 で解職が可決した");
            if (!GameRun.CanAdvance) return Fail("続けた後に次の期へ進めない（" + GameRun.Phase + "）");
            GameRun.Advance();
            if (!HqProposalView.TryClosePeriod()) return Fail("期 2 を閉じられない");
            if (GameRun.Phase == GameRun.PhaseKind.Ended) return Fail("続けた後の期 2 でまた終わった（" + GameRun.EndedBy + "）");
            return true;
        }
        finally
        {
            DebugWin.ForcedByCheck = false;
            AutoSave.Clear();
            AutoSave.Enabled = enabledBefore;
            GameRun.ResetAll();
        }
    }
}
