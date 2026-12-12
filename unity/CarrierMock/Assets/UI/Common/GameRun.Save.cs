using System;
using System.Collections.Generic;
using System.IO;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.Politics;

// 続きから（AutoSave・20261203-9cb4361b）が保存する GameRun の通しの状態。保存するのは期の始め（Phase が Open になった直後）だけなので、
// 期中・閉じた後だけの値（PendingWorld・起案の途中・終わりの値・前期の新聞の Core の結果 LastResult と LastEvents）は持たない。
// 未決箱・期首の刻み・解職の段階は BeginPeriod が World から作り直す
public static partial class GameRun
{
    internal static void WriteRun(BinaryWriter w)
    {
        w.Write(MasterSeed);
        w.Write(PeriodNumber);
        w.Write(TermPeriods);
        w.Write(GatePeriod);
        w.Write(_listingEnds);
        w.Write(IpoRejectReason ?? string.Empty);
        w.Write(ListedCeremonyPending);
        w.Write(PrologueHqCity ?? DefaultHqCity);
        w.Write(PrologueBranchCity ?? DefaultBranchCity);
        w.Write(ProloguePlayed);
        w.Write(ClosedYearPeriod);
        w.Write(ClosedYearPillars != null);
        if (ClosedYearPillars != null)
        {
            w.Write(ClosedYearPillars.Length);
            foreach (var p in ClosedYearPillars)
            {
                w.Write(p.Id);
                w.Write(p.B);
                w.Write(p.T);
                w.Write(p.X);
                w.Write(p.Achievement.Raw);
                w.Write(p.ForecastValid);
            }
        }
        WriteResults(w, ResultRows);
        w.Write(OutcomeRows.Count);
        foreach (var o in OutcomeRows)
        {
            w.Write(o.Number);
            w.Write(o.Judgment);
            w.Write(o.Version);
            w.Write(o.RequestedAmount);
            w.Write(o.ExecutedAmount);
            w.Write(o.NotExecuted);
            w.Write(o.Note ?? string.Empty);
        }
        w.Write(NumberById.Count);
        foreach (var pair in NumberById)
        {
            w.Write(pair.Key);
            w.Write(pair.Value);
        }
        w.Write(StatementRows.Count);
        foreach (var s in StatementRows) WriteStatement(w, s);
        w.Write(StartStatement != null);
        if (StartStatement != null) WriteStatement(w, StartStatement);
        w.Write(FigureRows.Count);
        foreach (var f in FigureRows)
        {
            w.Write(f.Period);
            w.Write(f.SubscribersMan);
            w.Write(f.CashOku);
            w.Write(f.OperatingOku);
        }
        WriteResults(w, ApprovedRows);
        w.Write(LastResultPeriod);
        w.Write(LastElection != null);
        if (LastElection != null)
        {
            w.Write(LastElection.Period);
            w.Write((int)LastElection.Before);
            w.Write((int)LastElection.After);
            w.Write((int)LastElection.Difficulty);
            w.Write(LastElection.Shares.Length);
            foreach (var share in LastElection.Shares) w.Write(share);
        }
        w.Write(LastBriefs.Count);
        foreach (var b in LastBriefs)
        {
            w.Write(b.Rank);
            w.Write(b.Title ?? string.Empty);
            w.Write(b.Line ?? string.Empty);
            var paragraphs = b.Paragraphs ?? Array.Empty<string>();
            w.Write(paragraphs.Length);
            foreach (var p in paragraphs) w.Write(p ?? string.Empty);
        }
        w.Write(AppliedByPeriod.Count);
        foreach (var pair in AppliedByPeriod)
        {
            w.Write(pair.Key);
            w.Write(pair.Value.Count);
            foreach (var name in pair.Value) w.Write(name);
        }
    }

    // 保存の World を今の期の始まりの世界にし、通しの状態を戻して未決箱を並べ直す。読めなければ例外（AutoSave が捨てる）
    internal static void ReadRun(BinaryReader r, WorldState world)
    {
        ResetAll();
        MasterSeed = r.ReadInt64();
        PeriodNumber = r.ReadInt32();
        TermPeriods = r.ReadInt32();
        GatePeriod = r.ReadInt32();
        _listingEnds = r.ReadBoolean();
        IpoRejectReason = r.ReadString();
        ListedCeremonyPending = r.ReadBoolean();
        PrologueHqCity = r.ReadString();
        PrologueBranchCity = r.ReadString();
        ProloguePlayed = r.ReadBoolean();
        ClosedYearPeriod = r.ReadInt32();
        if (r.ReadBoolean())
        {
            var pillars = new FiscalPillarView[r.ReadInt32()];
            for (var i = 0; i < pillars.Length; i++)
            {
                pillars[i].Id = r.ReadInt32();
                pillars[i].B = r.ReadInt64();
                pillars[i].T = r.ReadInt64();
                pillars[i].X = r.ReadInt64();
                pillars[i].Achievement = new Fx(r.ReadInt64());
                pillars[i].ForecastValid = r.ReadBoolean();
            }
            ClosedYearPillars = pillars;
        }
        ReadResults(r, ResultRows);
        for (int i = 0, n = r.ReadInt32(); i < n; i++)
        {
            OutcomeRows.Add(new HqProposalView.ProposalOutcome(r.ReadString(), r.ReadString(), r.ReadString(), r.ReadSingle(), r.ReadSingle(), r.ReadBoolean(), r.ReadString()));
        }
        for (int i = 0, n = r.ReadInt32(); i < n; i++) NumberById[r.ReadInt32()] = r.ReadString();
        for (int i = 0, n = r.ReadInt32(); i < n; i++) StatementRows.Add(ReadStatement(r));
        StartStatement = r.ReadBoolean() ? ReadStatement(r) : null;
        for (int i = 0, n = r.ReadInt32(); i < n; i++) FigureRows.Add(new PeriodFigures(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
        ReadResults(r, ApprovedRows);
        LastResultPeriod = r.ReadInt32();
        if (r.ReadBoolean())
        {
            var news = new ElectionNews { Period = r.ReadInt32(), Before = (Regime)r.ReadInt32(), After = (Regime)r.ReadInt32(), Difficulty = (Difficulty)r.ReadInt32() };
            news.Shares = new decimal[r.ReadInt32()];
            for (var i = 0; i < news.Shares.Length; i++) news.Shares[i] = r.ReadDecimal();
            LastElection = news;
        }
        var briefs = new List<NewsBrief>();
        for (int i = 0, n = r.ReadInt32(); i < n; i++)
        {
            var b = new NewsBrief { Rank = r.ReadInt32(), Title = r.ReadString(), Line = r.ReadString() };
            b.Paragraphs = new string[r.ReadInt32()];
            for (var j = 0; j < b.Paragraphs.Length; j++) b.Paragraphs[j] = r.ReadString();
            briefs.Add(b);
        }
        LastBriefs = briefs;
        for (int i = 0, n = r.ReadInt32(); i < n; i++)
        {
            var period = r.ReadInt32();
            var names = new List<string>();
            for (int j = 0, m = r.ReadInt32(); j < m; j++) names.Add(r.ReadString());
            AppliedByPeriod[period] = names;
        }
        PersonRoster.Rebuild(MasterSeed, world.FoundedTick >= 0);
        World = world;
        PendingWorld = null;
        Phase = PhaseKind.Open;
        BeginPeriod();
    }

    private static void WriteResults(BinaryWriter w, List<ProposalResult> rows)
    {
        w.Write(rows.Count);
        foreach (var p in rows)
        {
            w.Write(p.PeriodNumber);
            w.Write(p.Number);
            w.Write(p.Id);
            w.Write(p.Version);
            w.Write(p.Judgment);
            w.Write(p.Execution);
            w.Write(p.ForecastOku);
            w.Write(p.ExecutedOku);
            w.Write(p.IsIpo);
            w.Write(p.Title ?? string.Empty);
            w.Write(p.Proposer ?? string.Empty);
            w.Write(p.Executed);
            w.Write(p.AppointeeKey != null);
            if (p.AppointeeKey == null) continue;
            w.Write(p.AppointeeKey);
            w.Write(p.AppointeeName ?? string.Empty);
            w.Write(p.AppointeeDepartment ?? string.Empty);
            w.Write(p.AppointeeExternal);
        }
    }

    private static void ReadResults(BinaryReader r, List<ProposalResult> rows)
    {
        for (int i = 0, n = r.ReadInt32(); i < n; i++)
        {
            var p = new ProposalResult(r.ReadInt32(), r.ReadString(), r.ReadInt32(), r.ReadInt32(), r.ReadString(), r.ReadString(), r.ReadSingle(), r.ReadSingle(), r.ReadBoolean(), r.ReadString(), r.ReadString());
            p.Executed = r.ReadBoolean();
            if (r.ReadBoolean())
            {
                p.AppointeeKey = r.ReadString();
                p.AppointeeName = r.ReadString();
                p.AppointeeDepartment = r.ReadString();
                p.AppointeeExternal = r.ReadBoolean();
            }
            rows.Add(p);
        }
    }

    private static void WriteStatement(BinaryWriter w, StatementSnapshot s)
    {
        w.Write(s.PeriodNumber);
        w.Write(s.OpeningCash);
        w.Write(s.OpeningRetained);
        WriteLongs(w, s.Accounts);
        WriteLongs(w, s.PlAcc);
        WriteLongs(w, s.CfAcc);
        w.Write(s.ReportedRevenue);
        w.Write(s.ReportedOperating);
    }

    private static StatementSnapshot ReadStatement(BinaryReader r) =>
        new StatementSnapshot(r.ReadInt32(), r.ReadInt64(), r.ReadInt64(), ReadLongs(r), ReadLongs(r), ReadLongs(r), r.ReadInt64(), r.ReadInt64());

    private static void WriteLongs(BinaryWriter w, long[] values)
    {
        w.Write(values?.Length ?? -1);
        if (values == null) return;
        foreach (var v in values) w.Write(v);
    }

    private static long[] ReadLongs(BinaryReader r)
    {
        var n = r.ReadInt32();
        if (n < 0) return null;
        var values = new long[n];
        for (var i = 0; i < n; i++) values[i] = r.ReadInt64();
        return values;
    }
}
