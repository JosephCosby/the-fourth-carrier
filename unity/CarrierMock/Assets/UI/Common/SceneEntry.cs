using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Governance;
using Carrier.Core.MinorEvents;
using Carrier.Core.Model;

// 演出の入口（開発版だけ・UNITYROOM のビルドでは無効）。新しいゲームを、その演出が通常の流れで起こる直前の状態で始める。
// 場面を直に流さず（debugscene と違う）、遊ぶ人の最後の操作から通常の呼び出し元を通して出す（ユーザーの答え 5323ae73「直前の動作から観れるように」）。
// 選び方はタイトルの「演出の入口」の一覧か、起動の debugenter=<名>
public static class SceneEntry
{
#if UNITYROOM
    private const bool UnityRoomDefined = true;
#else
    private const bool UnityRoomDefined = false;
#endif

    public sealed class Entry
    {
        public readonly string Name, Label, HowTo;
        public Entry(string name, string label, string howTo) { Name = name; Label = label; HowTo = howTo; }
    }

    // 並びと始め方の文は inventory（scratch/entry/inventory.md）の「遊ぶ人の最後の操作」から
    public static readonly IReadOnlyList<Entry> All = new[]
    {
        new Entry("visit-bank", L.T("銀行の担当の来客"), L.T("経営会議・新聞・取締役会と進め、次の四半期へ進む")),
        new Entry("press", L.T("自主公表の記者会見"), L.T("本社で「秘書を呼ぶ」→「数字の相談」→「自分から公表する」")),
        new Entry("incident", L.T("設備の故障の知らせ"), L.T("経営会議・新聞・取締役会と進め、次の四半期へ進む")),
        new Entry("chair-final", L.T("議長の最終通知"), L.T("経営会議を開いて決め、四半期末の新聞へ進む")),
    };

    private static string _picked;

    public static string Current
    {
        get
        {
            var value = _picked ?? LaunchOptions.Value("debugenter");
            return Allowed(UnityRoomDefined, value) ? value : null;
        }
    }

    public static bool Allowed(bool unityRoomDefined, string value)
    {
        if (unityRoomDefined || value == null) return false;
        foreach (var e in All) if (e.Name == value) return true;
        return false;
    }

    public static void Pick(string name) => _picked = name;

    // 議長の場面は DebugChair の期 1 の強制（取締役会が開いた所で通常の TryPlayOpeningScene が流す）に乗せる
    public static string ChairWord => Current == "chair-final" ? "final" : null;

    // 期 1 を開いた直後（GameRun.StartNewStages）。来客と会見の前提を世界に置く
    public static void Prepare(WorldState world)
    {
        var name = Current;
        if (name == null) return;
        var tick = world.Tick.Value;
        if (name == "visit-bank")
        {
            // 年度の初めの格付けを今より悪い値にしておく。期 1 を閉じる Misconduct.AfterReview が「格付けが上がった」と見て、次の期の始めに銀行の来訪を立てる（通常の流れ）
            var m = Ensure(world);
            m.RatingYear = world.FiscalPlan.PlanYearIndex;
            m.YearRating = int.MaxValue;
        }
        else if (name == "press")
        {
            // 未発覚の手が 1 つ走っていると、秘書の「数字の相談」に「自分から公表する」が出る（Misconduct.AnyUndetected）
            var m = Ensure(world);
            m.Schemes.Add(new MisconductScheme { Kind = MisconductKind.A2Reserve, Id = m.NextSchemeId++, StartTick = tick, StartYear = world.FiscalPlan.PlanYearIndex });
            m.UsedFraud = true;
        }
    }

    // 期 1 を閉じた直後（GameRun.CloseQuarter）。故障の知らせは閉じた期の出来事から AfterPeriod が拾う
    public static IReadOnlyList<GameEvent> AfterClose(IReadOnlyList<GameEvent> events, int periodNumber, int tick)
    {
        if (Current != "incident" || periodNumber != 1) return events;
        var list = new List<GameEvent>(events) { new MinorEventRaised(new EntityId(0), MinorEventKind.Failure, 0, new EntityId(0), new TickIndex(tick)) };
        return list;
    }

    private static MisconductState Ensure(WorldState world)
    {
        if (world.Misconduct == null) world.Misconduct = new MisconductState { TrackedYear = world.FiscalPlan.PlanYearIndex };
        return world.Misconduct;
    }
}
