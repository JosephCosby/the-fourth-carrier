using System;
using System.Reflection;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

[InitializeOnLoad]
internal static class FortyShotProbe
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static bool ready;
    private static double continuedAt;
    private static bool endShown;

    static FortyShotProbe()
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-fortyShot") >= 0) EditorApplication.update += Drive;
    }

    private static void Drive()
    {
        if (!EditorApplication.isPlaying || endShown) return;
        try
        {
            if (!ready)
            {
                var controller = UnityEngine.Object.FindAnyObjectByType<MeetingController>();
                if (controller == null) return;
                var root = (VisualElement)typeof(MeetingController).GetField("_root", Hidden).GetValue(controller);
                if (root == null || root.panel == null) return;
                typeof(MeetingController).GetMethod("CloseAllScreens", Hidden).Invoke(controller, null);
                GameRun.ResetAll();
                GameRun.StartNew(GameRun.Start.Unityroom(17));
                CloseAt(GameRun.ShortTermPeriods, FiscalPlanParams.TrainingPillars + 2);
                root.Add(new BoardView(() => {}).Root);
                Require(GameRun.AtGate && GameRun.GateCanEnd, "checkpoint is not actionable");
                Require(GameRun.CloseBoardAtTermEnd() && root.Q("gateChoiceWindow") != null, "checkpoint window did not open");
                Debug.Log("forty-fixture: real checkpoint window opened at period 16");
                ready = true;
                return;
            }
            if (GameRun.PeriodNumber != GameRun.ShortTermPeriods + 1 || GameRun.Phase != GameRun.PhaseKind.Open) return;
            if (continuedAt == 0)
            {
                continuedAt = EditorApplication.timeSinceStartup;
                Require(GameRun.World.ShowcaseTermEnabled && GameRun.World.FiscalPlan.JudgedYears == 4, "continuation lost the world");
                Require(FiscalPlanView.Read(GameRun.World).IsMidterm, "period 17 should have the midterm plan");
                Debug.Log("forty-fixture: actual Continue button opened period 17");
                return;
            }
            // -fortyStay: 17 期に留め、会議・新聞・取締役会の中計の字を台本で撮る
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-fortyStay") >= 0) { endShown = true; return; }
            if (EditorApplication.timeSinceStartup - continuedAt < 6) return;

            GameRun.World.IpoApplyTick = GameRun.World.Tick;
            GameRun.World.IpoShares = 1;
            CloseAt(GameRun.UnityroomMaxPeriods, 9);
            Require(GameRun.PendingWorld.IpoApplyTick.HasValue, "pending application missing from cutoff fixture");
            Require(GameRun.CloseBoardAtTermEnd(), "cutoff should end the game");
            Require(GameRun.EndedBy == GameRun.EndKind.TermUnfinished, "pending application should be unfinished");
            Require(GameRun.EndPeriodNumber == GameRun.UnityroomMaxPeriods, "wrong cutoff period");
            Debug.Log("forty-fixture: period 40 pending application ended as unfinished");
            endShown = true;
        }
        catch (Exception ex)
        {
            Debug.LogError("shot: ERROR forty-fixture: " + ex);
            endShown = true;
        }
    }

    private static void CloseAt(int period, int yearIndex)
    {
        typeof(GameRun).GetProperty(nameof(GameRun.PeriodNumber)).SetValue(null, period);
        var f = GameRun.World.FiscalPlan;
        f.PlanYearIndex = yearIndex;
        f.PlanCycleYear = 3;
        f.PlanQuarter = 3;
        f.JudgedYears = period == GameRun.ShortTermPeriods ? 3 : 4;
        f.MissedYears = 1;
        f.LossConcern = false;
        f.FundWarnActive = false;
        for (int i = 0; i < f.DirectorTrust.Length; i++) f.DirectorTrust[i] = Fx.FromInt(100);
        GameRun.CloseQuarter();
        Require(GameRun.Phase == GameRun.PhaseKind.Closed, "period did not close");
        if (GameRun.PendingWorld.FiscalPlan.MotionPending) GameRun.ResolveDismissal();
        Require(GameRun.Phase == GameRun.PhaseKind.Closed, "dismissal blocked the fixture");
    }

    private static void Require(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException(description);
    }
}
