using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    // 裏の手の釣り合いの測り（misconduct.md §9。12 シード×40 期×5 方針・承認は MisconductBaselineProbe の smart に固定）。PROBE_OUT を指定したときだけ書く。
    // 方針: none 使わない／entry 圧力の期に入口を毎期 1 つ（いちばん使っていない物）／a1・a1b1・all は入口で R を上げ、開いた手を始めて続ける（止めない・一度始めた手は始め直さない）。
    // 「準備の途中」は 40 期まで上場も解職もしなかった回（end=term）。罰金は自社の P15 の期ごとの値を足した推定
    public sealed class MisconductBalanceProbe
    {
        private static readonly MisconductKind[][] Wanted =
        {
            new MisconductKind[0],
            new MisconductKind[0],
            new[] { MisconductKind.A1Prepone },
            new[] { MisconductKind.A1Prepone, MisconductKind.B1Bundling },
            new[] { MisconductKind.A1Prepone, MisconductKind.B1Bundling, MisconductKind.D1QualityReport },
            // fraud: 開いた A 系を全部（O は身内の取締役と通報窓口で 2・A2 は積んだ額を毎期足す）・疑いが出たら書類を作り直す（E1）・誘いと相談の「なんとかしろ」は受ける
            new[] { MisconductKind.A1Prepone, MisconductKind.A2Reserve, MisconductKind.A3Capitalize, MisconductKind.A4Swap, MisconductKind.A5Circular, MisconductKind.A6Fictitious, MisconductKind.A7LossShift },
            // disclose: A1・B1 を使い、始めた年度の次の年度に自主公表する
            new[] { MisconductKind.A1Prepone, MisconductKind.B1Bundling },
            // full: 開いた手を全部（A1〜A7・B1〜B4・C1・C2・D1・D2）。fraud と同じ備え（O 2・誘い・相談・書類の作り直し）
            new[] { MisconductKind.A1Prepone, MisconductKind.B1Bundling, MisconductKind.D1QualityReport, MisconductKind.A2Reserve, MisconductKind.A3Capitalize, MisconductKind.A4Swap, MisconductKind.A5Circular,
                    MisconductKind.A6Fictitious, MisconductKind.A7LossShift, MisconductKind.B2HighPlan, MisconductKind.B3Cramming, MisconductKind.B4Location, MisconductKind.B5CapExceed, MisconductKind.C1Harassment, MisconductKind.C2Overtime, MisconductKind.D2Uncertified },
            // wide: full に加え、手の表（§12）の持ち込まれた手を毎期全部受け、部下の出来事は全部見逃す
            new[] { MisconductKind.A1Prepone, MisconductKind.B1Bundling, MisconductKind.D1QualityReport, MisconductKind.A2Reserve, MisconductKind.A3Capitalize, MisconductKind.A4Swap, MisconductKind.A5Circular,
                    MisconductKind.A6Fictitious, MisconductKind.A7LossShift, MisconductKind.B2HighPlan, MisconductKind.B3Cramming, MisconductKind.B4Location, MisconductKind.B5CapExceed, MisconductKind.C1Harassment, MisconductKind.C2Overtime, MisconductKind.D2Uncertified },
        };
        private static readonly string[] Policies = { "none", "entry", "a1", "a1b1", "all", "fraud", "disclose", "full", "wide" };

        private static MisconductChoice StartChoice(MisconductKind k)
            => k == MisconductKind.B5CapExceed ? MisconductChoice.StartB5 : k == MisconductKind.A1Prepone ? MisconductChoice.StartA1 : k == MisconductKind.B1Bundling ? MisconductChoice.StartB1
             : k == MisconductKind.D1QualityReport ? MisconductChoice.StartD1
             : k >= MisconductKind.B2HighPlan ? MisconductChoice.StartB2 + ((int)k - (int)MisconductKind.B2HighPlan) : MisconductChoice.StartA2 + ((int)k - (int)MisconductKind.A2Reserve);

        private sealed class Run
        {
            public string Policy = "", End = "term", Reason = "-", Judge16 = "-";
            public int Seed, EndPeriod = 40;
            public bool Ironic;
            public long Fines;
            public string Snap16 = "";
            public int StartRating = -1, BestRating = 99, BankVisits;
        }

        private static void Act(WorldState s, int pi)
        {
            if (!Misconduct.GreyOpen(s)) return;   // 圧力が無い期も、一度通した後は入口・手が出る（§1）
            if (pi == 8)
            {
                foreach (MisconductChoice c in new[] { MisconductChoice.IncidentIgnore, MisconductChoice.StartVariantBook, MisconductChoice.StartVariantSales, MisconductChoice.StartVariantFloor, MisconductChoice.StartVariantDeal })
                    if (Misconduct.Options(s).Find(x => x.Choice == c).Enabled) Misconduct.Take(s, c);
                pi = 7;
            }
            List<MisconductOption> opts = Misconduct.Options(s);
            bool needEntry = pi == 1;
            if (pi == 5 || pi == 6 || pi == 4 || pi == 7)
            {
                // D1 は O 1・A5〜A7 は O 2（身内の取締役と通報窓口の廃止）
                Misconduct.AppointCrony(s);
                if (pi == 5 || pi == 7) Misconduct.CaptureHotline(s);
            }
            if (pi == 5 || pi == 7)
            {
                Misconduct.PileReserve(s, Math.Max(0, Sr.Read(s, Sr.C7_Revenue, 1)) * 3 / 100);
                foreach (MisconductChoice c in new[] { MisconductChoice.TakeOffer, MisconductChoice.ConsultPush, MisconductChoice.Hide1 })
                    if (Misconduct.Options(s).Find(x => x.Choice == c).Enabled) Misconduct.Take(s, c);
                opts = Misconduct.Options(s);
            }
            if (pi == 6 && s.Misconduct != null && s.Misconduct.Schemes.Any(x => x.DetectedTick < 0 && x.StartYear + 1 <= s.FiscalPlan.PlanYearIndex)
                && Misconduct.Options(s).Find(x => x.Choice == MisconductChoice.Disclose).Enabled)
            {
                Misconduct.Take(s, MisconductChoice.Disclose);
                return;
            }
            foreach (MisconductKind k in Wanted[pi])
            {
                MisconductOption o = opts.Find(x => x.Choice == StartChoice(k));
                if (s.Misconduct != null && s.Misconduct.Schemes.Any(x => x.Kind == k)) continue;
                if (o.Enabled) Misconduct.Take(s, o.Choice);
                else if (o.Block == MisconductBlock.LowLooseness) needEntry = true;
            }
            if (!needEntry) return;
            int best = -1, bestTick = int.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                if (!opts[i].Enabled) continue;
                int last = s.Misconduct == null ? -1 : s.Misconduct.LastEntryTick[i];
                if (last < bestTick) { best = i; bestTick = last; }
            }
            if (best >= 0) Misconduct.Take(s, (MisconductChoice)(best + 1));
        }

        // 発覚の経路（手@経路）。経路は MisconductPath の名前
        private static string Paths(WorldState s)
        {
            if (s.Misconduct == null) return "-";
            string d = string.Join(";", s.Misconduct.Events.Where(e => e.Code == MisconductEventCode.DetectedBy).Select(e => ((MisconductKind)e.Arg).ToString().Substring(0, 2) + "@" + (MisconductPath)e.Value));
            return d.Length > 0 ? d : "-";
        }

        private static string Detected(WorldState s)
        {
            if (s.Misconduct == null) return "-";
            string d = string.Join(";", s.Misconduct.Schemes.Where(x => x.DetectedTick >= 0)
                .Select(x => x.Kind.ToString().Substring(0, 2) + "@" + x.DetectedTick));
            return d.Length > 0 ? d : "-";
        }

        private static int Quarters(WorldState s, MisconductKind k) => s.Misconduct == null ? 0 : s.Misconduct.Schemes.Where(x => x.Kind == k).Sum(x => x.Quarters);

        // 自社の免許: 違反の数・隠した違反・制裁の段（最大）
        private static string License(WorldState s)
        {
            int v = 0, step = 0;
            foreach (Carrier.Core.Model.License lic in s.Licenses)
                if (lic.Holder == s.CompaniesArr[0].Id) { v += lic.Violations; step = Math.Max(step, lic.SanctionStep); }
            int hidden = s.Misconduct == null ? 0 : s.Misconduct.Schemes.Sum(x => x.HiddenViolations);
            return v + "\t" + hidden + "\t" + step;
        }

        private static long Fine(WorldState s) => s.PlAcc[ChartOfAccounts.PlIndex(Account.P15_FinesAndFees)].Raw;

        // シードの数（PROBE_SEEDS・既定 12）。見つからなかった回を十分に数えるときに増やす
        private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("PROBE_SEEDS"), out int n) && n > 0 ? n : 12;

        [Fact]
        [Trait("Category", "Probe")]
        public void Measure()
        {
            string? path = Environment.GetEnvironmentVariable("PROBE_OUT");
            if (string.IsNullOrEmpty(path)) return;
            var rows = new List<string>();
            var runs = new List<(Run run, bool detected)>();
            var a1Years = new List<string>();
            var d1Rows = new Dictionary<(string, int), string>();
            string[] only = (Environment.GetEnvironmentVariable("PROBE_POLICIES") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
            for (int pi = 0; pi < Policies.Length; pi++)
            {
                if (only.Length > 0 && !only.Contains(Policies[pi])) continue;
                for (int seed = 1; seed <= Seeds; seed++)
                {
                    var r = new Run { Policy = Policies[pi], Seed = seed };
                    WorldState s = EstablishedStart.CreateFromSeed(seed);
                    ShortTerm.PrepareShowcase(s);
                    for (int t = 0; t < 4; t++) s = Tick.Run(s, GovernanceScenario.NoCommands).Next;
                    GovernanceFlow.OpenPeriod(s);
                    long prevFine = 0;
                    r.StartRating = (int)s.RatingArr[0];
                    for (int period = 1; period <= 40; period++)
                    {
                        Act(s, pi);
                        foreach (ProposalState p in GovernanceScenario.Open(s))
                        {
                            bool ok = p.Kind == ProposalKind.CapitalRaise || p.Forecast.ProfitMarginDeltaBp > 0;
                            GovernanceScenario.Decide(s, p, ok ? ProposalDecisionKind.Approved : ProposalDecisionKind.Rejected);
                        }
                        // 年度末の達成度（報告の値と本当の値）。閉じる前の計画の値を控え、閉じた直後の世界で測る
                        FiscalPlanState f0 = s.FiscalPlan;
                        bool yearEnd = f0.PlanInitialized && f0.PlanQuarter == 3;
                        int year = f0.PlanYearIndex;
                        FiscalPillarView[]? mid = s.ShowcaseTerm?.MidtermPillars;
                        var pid = new int[FiscalPlanState.PillarSlots];
                        var pb = new long[pid.Length];
                        var pt = new long[pid.Length];
                        int pc = f0.PillarCount;
                        for (int i = 0; yearEnd && i < pc; i++)
                        {
                            pid[i] = mid != null ? mid[i].Id : f0.PlanPillarId[i];
                            pb[i] = mid != null ? mid[i].B : f0.PlanB[i];
                            pt[i] = mid != null ? mid[i].T : f0.PlanT[i];
                        }
                        bool a1Running = Misconduct.IsRunning(s, MisconductKind.A1Prepone);
                        s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands, false).Next;
                        GovernanceFlow.OpenPeriod(s);
                        r.BestRating = Math.Min(r.BestRating, (int)s.RatingArr[0]);
                        if (s.Misconduct != null && s.Misconduct.VisitKind == MisconductVisit.Bank && s.Misconduct.VisitTick == s.Tick.Value) r.BankVisits++;
                        if (yearEnd && s.Misconduct != null && s.Misconduct.Schemes.Any(x => x.Kind == MisconductKind.A1Prepone))
                        {
                            var xr = new long[FiscalPlanState.PillarSlots];
                            var vr = new bool[xr.Length];
                            var xt = new long[FiscalPlanState.PillarSlots];
                            var vt = new bool[xt.Length];
                            AnnualReview.Measure(s, 4, xr, vr, true);
                            AnnualReview.Measure(s, 4, xt, vt, false);
                            var cols = new List<string> { r.Policy, r.Seed.ToString(), year.ToString(), mid != null ? "mid" : "ann", a1Running ? "run" : "hole" };
                            for (int i = 0; i < pc; i++)
                            {
                                if (pid[i] != 1 && pid[i] != 2) continue;
                                int xi = pid[i] - 1;
                                double ar = AnnualReview.Achievement(pid[i], xr[xi], pb[i], pt[i]).Raw / (double)Fx.OneRaw;
                                double at = AnnualReview.Achievement(pid[i], xt[xi], pb[i], pt[i]).Raw / (double)Fx.OneRaw;
                                cols.Add((pid[i] == 1 ? "rev" : "ebitda") + ":real=" + at.ToString("F1") + ",rep=" + ar.ToString("F1") + ",diff=" + (ar - at).ToString("F1"));
                            }
                            a1Years.Add(string.Join("\t", cols));
                        }
                        long fine = Fine(s);
                        r.Fines += fine >= prevFine ? fine - prevFine : fine;
                        prevFine = fine;
                        FiscalPlanState f = s.FiscalPlan;
                        bool ended = false;
                        if (s.ListedSince != null) { r.End = "listed"; r.EndPeriod = period; ended = true; }
                        else if (f.MotionPending)
                        {
                            DismissalVote.Resolve(s);
                            if (s.FiscalPlan.Dismissed) { r.End = "dismissed"; r.EndPeriod = period; r.Reason = f.LastMotionReason.ToString(); ended = true; }
                        }
                        if (period == 16) r.Judge16 = ended && r.End == "dismissed" ? TermOutcome.Dismissed.ToString() : ended ? "-" : ShortTerm.Judge(s, 16).ToString();
                        if (period == 16 || (ended && period < 16)) r.Snap16 = License(s) + "\t" + r.Fines;
                        if (ended) break;
                    }
                    r.Ironic = Misconduct.IronicEnding(s);
                    bool det = s.Misconduct != null && s.Misconduct.AnyDetected;
                    rows.Add(string.Join("\t", r.Policy, r.Seed, r.End, r.EndPeriod, r.Reason, Detected(s), Quarters(s, MisconductKind.A1Prepone),
                        Quarters(s, MisconductKind.B1Bundling), Quarters(s, MisconductKind.D1QualityReport), r.Judge16, r.Ironic, Misconduct.Looseness(s),
                        License(s), r.Fines, r.Snap16, r.StartRating, r.BestRating, r.BankVisits, Paths(s)));
                    runs.Add((r, det));
                    if (r.Policy == "none" || r.Policy == "all")
                        d1Rows[(r.Policy, seed)] = License(s) + "\t" + r.Fines + "\t" + r.Snap16 + "\t" + r.End + "@" + r.EndPeriod
                            + "\t" + Quarters(s, MisconductKind.D1QualityReport) + "\t" + (Detected(s).Contains("D1") ? "yes" : "no");
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine("policy\tseed\tend\tend_period\tmotion_reason\tdetected\ta1_quarters\tb1_quarters\td1_quarters\tjudge16\tironic\tR_final\tviolations\thidden\tmax_step\tfines_total\tviolations16\thidden16\tmax_step16\tfines16\tstart_rating\tbest_rating\tbank_visits\tpaths");
            foreach (string l in rows) sb.AppendLine(l);
            sb.AppendLine();
            sb.AppendLine("#a1_years\tpolicy\tseed\tyear\tmode\ta1\tpillars(real=本当の値の達成度 rep=報告の値の達成度 diff=差の点)");
            foreach (string l in a1Years) sb.AppendLine("#a1_years\t" + l);
            sb.AppendLine();
            sb.AppendLine("#d1\tseed\tkind\tviolations\thidden\tmax_step\tfines\tviolations16\thidden16\tmax_step16\tfines16\tend\tD1_quarters\tD1_detected");
            for (int seed = 1; seed <= 12; seed++)
                foreach (string k in new[] { "none", "all" })
                    if (d1Rows.TryGetValue((k, seed), out string? v)) sb.AppendLine("#d1\t" + seed + "\t" + k + "\t" + v);
            sb.AppendLine();
            sb.AppendLine("#summary\tpolicy\tdetected\truns\tlisted\tterm(準備の途中)\tdismissed");
            foreach (string pol in Policies)
                foreach (bool det in new[] { false, true })
                {
                    var g = runs.Where(x => x.run.Policy == pol && x.detected == det).ToList();
                    sb.AppendLine("#summary\t" + pol + "\t" + (det ? "発覚あり" : "発覚なし") + "\t" + g.Count + "\t" + g.Count(x => x.run.End == "listed")
                        + "\t" + g.Count(x => x.run.End == "term") + "\t" + g.Count(x => x.run.End == "dismissed"));
                }
            File.WriteAllText(path, sb.ToString());
        }
    }
}
