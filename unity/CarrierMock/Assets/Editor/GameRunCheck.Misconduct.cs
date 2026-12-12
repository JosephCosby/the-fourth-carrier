using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

// 裏の手の画面の検査（z71〜z73）。世界は GameRun の本流（何もせず期を閉じて圧力の立つ期まで進める）で作り、手は Core の入口（Take・Reveal）で動かす。
public static partial class GameRunCheck
{
    private const int MisconductSeeds = 30;
    private const int MisconductMaxPeriods = 12;
    private const int NewsTitleLimit = 16;

    // 圧力（懸念）が立った期の Open の世界まで進める。立たないシードは次へ
    private static bool ToPressureWorld()
    {
        for (var seed = 1L; seed <= MisconductSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            for (var period = 1; period <= MisconductMaxPeriods; period++)
            {
                if (Misconduct.Pressure(GameRun.World)) return true;
                if (CloseWithoutDecisions(out _, out _) != 0) break;
            }
        }
        return Fail("圧力の立つ世界を " + MisconductSeeds + " シードで作れない");
    }

    // 手を始める。入口 3 つで R を開けて Take（選べない手は手の記録だけ足す。UsedFraud は Take だけが立てるので、不正の手は Take が通ること）
    private static bool StartScheme(MisconductKind kind, MisconductChoice choice)
    {
        var world = GameRun.World;
        Misconduct.Take(world, MisconductChoice.Agency);
        Misconduct.Take(world, MisconductChoice.ChannelStuffing);
        Misconduct.Take(world, MisconductChoice.Scold);
        if (Misconduct.Take(world, choice)) return true;
        var m = world.Misconduct;
        if (m == null) return false;
        m.Schemes.Add(new MisconductScheme { Kind = kind, Id = m.NextSchemeId });
        m.NextSchemeId++;
        return true;
    }

    // 期を閉じ、閉じた期の世界へ発覚を当てる
    private static WorldState CloseAndReveal(MisconductKind kind)
    {
        if (!HqProposalView.TryClosePeriod()) { Fail("期を閉じられない"); return null; }
        var pending = GameRun.PendingWorld;
        if (pending == null) { Fail("閉じた後の世界が無い"); return null; }
        if (!Misconduct.Reveal(pending, kind)) { Fail(kind + " の発覚を当てられない"); return null; }
        return pending;
    }

    private static TickResult NoEvents(WorldState world) => new TickResult(world, new List<GameEvent>(), new List<Rejection>());

    // (z71) 発覚の新聞: 前倒しの発覚の短信（Rank 0）が 1 件・題は 16 字以内。発覚させない世界には出ない
    private static bool CheckMisconductNews()
    {
        var kinds = new[] { (MisconductKind.A1Prepone, MisconductChoice.StartA1), (MisconductKind.B1Bundling, MisconductChoice.StartB1), (MisconductKind.D1QualityReport, MisconductChoice.StartD1) };
        foreach (var (kind, choice) in kinds)
        {
            if (!ToPressureWorld()) return false;
            if (!StartScheme(kind, choice)) return Fail(kind + " を始められない");
            var pending = CloseAndReveal(kind);
            if (pending == null) return false;
            var hits = NewsBriefs.Of(NoEvents(pending), pending).Where(b => b.Rank == 0).ToList();
            if (hits.Count != 1) return Fail(kind + ": 発覚の短信が " + hits.Count + " 件（想定 1）");
            var brief = hits[0];
            if (string.IsNullOrEmpty(brief.Line)) return Fail(kind + ": 短信の行が空");
            if (brief.Title.Length > NewsTitleLimit) return Fail(kind + ": 題「" + brief.Title + "」が " + brief.Title.Length + " 字（上限 " + NewsTitleLimit + "）");
        }

        if (!ToPressureWorld()) return false;
        if (!StartScheme(MisconductKind.A1Prepone, MisconductChoice.StartA1)) return Fail("A1 を始められない");
        if (!HqProposalView.TryClosePeriod()) return Fail("期を閉じられない");
        var quiet = GameRun.PendingWorld;
        if (NewsBriefs.Of(NoEvents(quiet), quiet).Any(b => b.Rank == 0))
            return Fail("発覚していない世界に発覚の短信が出ている");
        GameRun.ResetAll();
        return true;
    }

    // (z72) 解職の理由 4: 重大の手（A6・D1）の発覚で議案と理由 4 が立ち、台本の議長の 1 枚目が不正の発覚の筋。BoardView.MotionReasonText は private で _in が要るので台本だけを見る
    private static bool CheckMisconductDismissal()
    {
        var order = new[] { "enomoto", "mizuno", "aihara" };
        var votes = new[] { true, true, true, true };
        foreach (var kind in new[] { MisconductKind.A6Fictitious, MisconductKind.D1QualityReport })
        {
            if (!ToPressureWorld()) return false;
            var m = GameRun.World.Misconduct ??= new MisconductState();
            m.Schemes.Add(new MisconductScheme { Kind = kind, Id = m.NextSchemeId, Gain = 100 });
            m.NextSchemeId++;
            var pending = CloseAndReveal(kind);
            if (pending == null) return false;
            var plan = pending.FiscalPlan;
            if (!plan.MotionPending) return Fail(kind + ": 重大の発覚で解職の議案が立たない");
            if (plan.MotionReason != AnnualReview.ReasonScandal) return Fail(kind + ": 議案の理由が " + plan.MotionReason + "（想定 " + AnnualReview.ReasonScandal + "）");
            var beats = DismissalVoteScript.Build(plan.MotionReason, false, AnnualReview.ReasonDistrust, AnnualReview.ReasonLoss, AnnualReview.ReasonCash, 1,
                votes, true, order, id => id, AnnualReview.ReasonScandal);
            var first = beats.Count == 0 ? (DismissalVoteScript.Beat?)null : beats[0];
            if (first == null || string.IsNullOrEmpty(first.Value.Text)) return Fail(kind + ": 理由 4 の台本が空");
            if (first.Value.Portrait != DismissalVoteScript.Chair || !first.Value.Text.Contains("不正")) return Fail(kind + ": 議長の 1 枚目が不正の発覚の筋でない（" + first.Value.Text + "）");
            var loss = DismissalVoteScript.Build(AnnualReview.ReasonLoss, false, AnnualReview.ReasonDistrust, AnnualReview.ReasonLoss, AnnualReview.ReasonCash, 1,
                votes, true, order, id => id, AnnualReview.ReasonScandal);
            if (loss[0].Text == first.Value.Text) return Fail(kind + ": 理由 4 の 1 枚目が営業赤字の理由と同じ");
        }

        GameRun.ResetAll();
        return true;
    }

    // (z73) 皮肉の終わり: 不正の手を使い未発覚なら真で IronicClearLines（IpoCeremonyMovie の 104 行と同じ式）・発覚後と B1（グレー）だけなら偽
    private static bool CheckMisconductIronic()
    {
        if (!ToPressureWorld()) return false;
        if (!StartScheme(MisconductKind.A1Prepone, MisconductChoice.StartA1)) return Fail("A1 を始められない");
        var world = GameRun.ReadWorld;
        if (!Misconduct.IronicEnding(world)) return Fail("不正の手を使い未発覚なのに IronicEnding が偽");
        if (!ReferenceEquals(ClearLinesOf(world), IpoCeremonyMovie.IronicClearLines)) return Fail("未発覚の不正で皮肉の一言が選ばれない");
        if (!Misconduct.Reveal(world, MisconductKind.A1Prepone)) return Fail("A1 の発覚を当てられない");
        if (Misconduct.IronicEnding(world)) return Fail("発覚した後も IronicEnding が真");
        if (ReferenceEquals(ClearLinesOf(world), IpoCeremonyMovie.IronicClearLines)) return Fail("発覚した後も皮肉の一言が選ばれる");

        if (!ToPressureWorld()) return false;
        if (!StartScheme(MisconductKind.B1Bundling, MisconductChoice.StartB1)) return Fail("B1 を始められない");
        world = GameRun.ReadWorld;
        if (Misconduct.IronicEnding(world)) return Fail("グレーの B1 だけで IronicEnding が真");
        if (ReferenceEquals(ClearLinesOf(world), IpoCeremonyMovie.IronicClearLines)) return Fail("グレーの B1 だけで皮肉の一言が選ばれる");
        GameRun.ResetAll();
        return true;
    }

    // IpoCeremonyMovie の上場の終わりの一言の選び方（`world != null && IronicEnding(world) ? IronicClearLines : ClearLines`）と同じ式
    private static string[] ClearLinesOf(WorldState world) =>
        world != null && Misconduct.IronicEnding(world) ? IpoCeremonyMovie.IronicClearLines : IpoCeremonyMovie.ClearLines;
}
