using System;
using System.Globalization;
using System.Linq;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Persistence;

namespace Carrier.Play
{
    // 決まった遊び方で 16 期を 1 つのプロセスで回し、年度末ごとの確定の値（柱の X・達成度・判定・安全条件・信任）を出す測り。
    // carrier-play auto <seed> <a|r> [--noshowcase] [--boardafter] [--saveload]
    // --saveload は毎期 world.bin の往復を挟む（turn と同じ読み書きで値が変わらないかを見る）
    internal static class Auto
    {
        public static int Run(long seed, string style, string[] args, System.Collections.Generic.List<string>? script = null)
        {
            int turn = 0;
            bool showcase = !args.Contains("--noshowcase");
            bool boardFirst = !args.Contains("--boardafter");
            bool saveLoad = args.Contains("--saveload");
            Program.Founding = args.Contains("--founding");
            Program.Ea = args.Contains("--ea");
            int longAt = Array.IndexOf(args, "--long");
            Program.Long = longAt >= 0 && longAt + 1 < args.Length ? int.Parse(args[longAt + 1], CultureInfo.InvariantCulture) : 0;
            var g = new Game { World = Program.NewWorld(seed, showcase), Meta = new Meta { Seed = seed, Period = 1 } };
            if (args.Contains("--probe-uso"))
            {
                WorldState w = g.World;
                long pop = 0; var pm = new long[Carrier.Core.Model.Dim.Markets];
                for (int m = 0; m < Carrier.Core.Model.Dim.Markets; m++) { for (int sg = 0; sg < Carrier.Core.Model.Dim.Segments; sg++) pm[m] += w.N[WorldState.IdxMS(m, sg)]; pop += pm[m]; }
                for (int m = 0; m < Carrier.Core.Model.Dim.Markets; m++)
                    Console.WriteLine("  市場 " + m + " 人口 " + (pm[m] * 100.0 / pop).ToString("0.0", CultureInfo.InvariantCulture) + "% 45%の網 " + Program.Dollars(Carrier.Core.Economy.NetworkPhysics.RequiredEquipRawFor(Fx.OneRaw * 45 / 100, m)) + " 60%の網 " + Program.Dollars(Carrier.Core.Economy.NetworkPhysics.RequiredEquipRawFor(Fx.OneRaw * 60 / 100, m)));
                return 0;
            }
            Console.WriteLine("seed " + seed + " style " + style + (showcase ? string.Empty : " noshowcase") + (boardFirst ? string.Empty : " boardafter") + (saveLoad ? " saveload" : string.Empty));
            double aiPeak = 0; int aiRun = 0, aiLongest = 0;
            while (g.Meta.Ended.Length == 0)
            {
                WorldState s = g.World;
                var picks = style == "p" ? Prudent(s) : style == "g" ? Reading(s) : View.Decidable(s).ToDictionary(p => p.Id, p => Choose(s, p, style));
                string decisions = script != null ? (turn < script.Count ? script[turn] : string.Empty) : string.Join(" ", View.Decidable(s).Select(p => p.Id.ToString(CultureInfo.InvariantCulture) + "=" + picks[p.Id]));
                if (args.Contains("--pl")) Console.WriteLine("    机: " + string.Join(" ", View.Decidable(s).Select(p => View.KindName(p.Kind) + (p.Kind == ProposalKind.RegulatoryCompliance || p.Kind == ProposalKind.SpectrumAcquisition || p.Kind == ProposalKind.ShareholderReturn ? "(" + Program.Dollars(p.Actions.Sum(x => x.Amount.Raw)) + (p.Kind == ProposalKind.ShareholderReturn ? " ROE " + ForecastReading.Rows(s, p).First(r => r.Kind == ForecastRowKind.Roe).Value + "bp 現金の払える額 " + Program.Dollars(ProposalGenerator.PayableCash(s).Raw) : string.Empty) + ")" : string.Empty) + "=" + picks[p.Id])));
                turn++;
                FiscalPlanState before = s.FiscalPlan;
                int quarter = before.PlanQuarter;
                long[] b = (long[])before.PlanB.Clone(), t = (long[])before.PlanT.Clone();
                int[] ids = (int[])before.PlanPillarId.Clone();
                int pillars = before.PillarCount;
                int year = before.PlanYearIndex;
                Program.Step(g, decisions, boardFirst);
                double aiTop = TopAiShare(g.World);
                // 開始時は AI 3 社で市場を分けているので、自社が加入者を持つまでの 8 期は数えない
                if (turn > 8) aiPeak = Math.Max(aiPeak, aiTop);
                aiRun = aiTop >= 70 ? aiRun + 1 : 0;
                aiLongest = Math.Max(aiLongest, aiRun);
                if (args.Contains("--pl")) Console.WriteLine("    期 " + (g.Meta.Period - (g.Meta.Ended.Length > 0 ? 0 : 1)) + PlLine(g.World));
                if (args.Contains("--pl")) foreach (string e in g.Meta.LastLog.Where(x => !x.EndsWith(": 承認", StringComparison.Ordinal) && !x.EndsWith(": 却下", StringComparison.Ordinal))) Console.WriteLine("      決裁: " + e);
                if (args.Contains("--drafts")) Console.WriteLine("      候補: " + string.Join(" ", ProposalGenerator.Drafts(g.World, null).Select(d => View.KindName(d.Proposal.Kind) + ":" + d.Score)) + " ｜ 網の作業点 " + string.Join("/", g.World.Governance.Departments.Select(d => d.Kind + "=" + d.ProposalWorkPoints + "(" + d.EmployeeCount + "人,士気" + d.Morale + ",借" + d.ProposalWorkOverdraft + ")")));
                if (args.Contains("--pl")) foreach (string e in g.Meta.LastEvents) Console.WriteLine("      出来事: " + (e.Length > 200 ? e.Substring(0, 200) : e));
                // 入札の受理の期は、決済の前の各社の入札額（公開されない値・測りのためだけに出す）
                if (args.Contains("--pl") && g.Meta.LastEvents.Any(e => e.StartsWith("BidAccepted", StringComparison.Ordinal)))
                    Console.WriteLine("      入札額: " + string.Join(" ", Enumerable.Range(0, g.World.Bids.Length).Where(c => g.World.Bids[c].Raw > 0).Select(c => "社 " + (c + 1) + " " + Program.Dollars(g.World.Bids[c].Raw))));
                if (quarter == 3 || g.Meta.Ended.Length > 0)
                {
                    WorldState n = g.World;
                    var x = new long[FiscalPlanState.PillarSlots];
                    var valid = new bool[FiscalPlanState.PillarSlots];
                    AnnualReview.Measure(n, 4, x, valid);
                    var parts = new System.Collections.Generic.List<string>();
                    for (int i = 0; i < pillars; i++)
                        parts.Add((ids[i] == 1 ? "売上" : ids[i] == 2 ? "EBITDA" : "柱" + ids[i]) + " B " + Program.Dollars(b[i]) + " T " + Program.Dollars(t[i]) + " X " + Program.Dollars(x[i])
                            + " 伸び " + Pct(x[i], b[i]) + " 達成度 " + ((double)AnnualReview.Achievement(ids[i], x[i], b[i], t[i]).Raw / Fx.OneRaw).ToString("0", CultureInfo.InvariantCulture) + "%" + (ids[i] == 2 && AnnualReview.DutyExcused(n, 2, x[i], t[i]) ? "（外因）" : string.Empty));
                    FiscalPlanState f = n.FiscalPlan;
                    string trust = string.Join("/", f.DirectorTrust.Select(v => ((double)v.Raw / Fx.OneRaw).ToString("0", CultureInfo.InvariantCulture)));
                    Console.WriteLine("  " + (7 + year) + "年度" + (quarter == 3 ? "末" : "途中（期 " + g.Meta.Period + "）") + ": " + string.Join(" ／ ", parts)
                        + " ｜ 加入者 " + BusinessEconomy.SubscriberTotal(n, 0) + " ｜ 判定 " + Verdict(f.LastVerdict) + "・判定済み " + f.JudgedYears + "・未達 " + f.MissedYears + "・段階 " + f.DismissalStage + "・信任 " + trust
                        + "・現金 " + Program.Dollars(n.Cash[0].Raw) + "・期の営業費用 " + Program.Dollars(Sr.Read(n, Sr.C6_OperatingExpense, 1))
                        + (Program.Long > 0 ? LongLine(n) : string.Empty));
                }
                if (saveLoad && g.Meta.Ended.Length == 0) g.World = Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(g.World));
            }
            // 配当（18 型）: 起案された数・実行された数と払った額の和（承認が実際に払いになったかの測り）
            var dividends = g.World.Governance.Proposals.Where(x => x.Kind == ProposalKind.ShareholderReturn).ToList();
            if (dividends.Count > 0)
                Console.WriteLine("  配当の稟議: 起案 " + dividends.Count + "・実行 " + dividends.Count(x => x.Status == ProposalStatus.Executed) + "・払った額 " + Program.Dollars(dividends.Where(x => x.Status == ProposalStatus.Executed).Sum(x => x.Actions.Sum(a => a.Amount.Raw))) + "・終わりの現金 " + Program.Dollars(g.World.Cash[0].Raw));
            if (args.Contains("--pl")) Console.WriteLine("  " + RegimeWaitLine(g.World));
            Console.WriteLine("  終わり: " + g.Meta.Ended + "（期 " + g.Meta.Period + "）" + (Program.Long > 0 ? " ｜ AI 首位の峰 " + aiPeak.ToString("0.0", CultureInfo.InvariantCulture) + "%（期 9 から）・終わり " + TopAiShare(g.World).ToString("0.0", CultureInfo.InvariantCulture) + "%・70% 以上の最長 " + aiLongest + " 期" + QualityLine(g.World) : string.Empty));
            return 0;
        }

        // 政権待ちの測り（--pl）: 選挙の数・印の付いた選挙の数・印の数・回した数・判定の 3 通り・期限切れ・印ごとの E_r（LIB/SOC/IND）と差
        internal static string RegimeWaitLine(WorldState w)
        {
            var rs = w.Governance.RegimeWaits;
            int Count(int v) => rs.Count(r => r.Verdict == v);
            string detail = string.Join(" ", rs.Select(r => "t" + r.MarkTick + "→" + r.ElectionTick + ":" + Program.Dollars(r.E0) + "/" + Program.Dollars(r.E1) + "/" + Program.Dollars(r.E2) + (r.Phase == RegimeWait.PhaseSettled ? "[" + (Regime)r.ResultRegime + (r.Verdict == 1 ? "正解" : r.Verdict == 2 ? "待ち損" : "同じ") + "]" : r.Phase == RegimeWait.PhaseWaiting ? "[回し中]" : string.Empty)));
            return "政権待ち: 選挙 " + w.ElectionIndex + " ｜ 印の付いた選挙 " + rs.Select(r => r.ElectionTick).Distinct().Count() + " ｜ 印 " + rs.Count + " ｜ 回した " + rs.Count(r => r.Phase >= RegimeWait.PhaseWaiting)
                + " ｜ 正解 " + Count(1) + " 待ち損 " + Count(2) + " 同じ " + Count(3) + " ｜ 期限切れ " + rs.Count(r => r.Expired != 0) + (rs.Count > 0 ? " ｜ " + detail : string.Empty);
        }

        // p は現金を見て決める遊び方（桜井さんレビュー 仕様 #1・参照プレイ方針の代わり）: 義務・資金繰り・上場・周波数は通し、
        // ほかは年度計画の印（m と同じ）が付く案を、4 期の支出の和が「現金 − 営業費用 2 期分」に収まる間だけ、現金の流れの良い順に通す
        private static System.Collections.Generic.Dictionary<int, string> Prudent(WorldState s)
        {
            var list = View.Decidable(s);
            var picks = list.ToDictionary(p => p.Id, _ => "r");
            long room = s.Cash[0].Raw - 2 * Sr.Read(s, Sr.C6_OperatingExpense, 1);
            foreach (ProposalState p in list.Where(p => p.Kind == ProposalKind.RegulatoryCompliance || p.Kind == ProposalKind.LiquidityDefense || p.Kind == ProposalKind.CapitalRaise || p.Kind == ProposalKind.SpectrumAcquisition || p.Kind == ProposalKind.CapitalIncrease))
            {
                picks[p.Id] = "a";
                room -= Math.Max(p.Forecast.FourQuarterSpend.Raw, p.Forecast.CurrentQuarterSpend.Raw);
            }
            // 人事の稟議（採用・研修・職場の更新・部長の増員・課長の中途採用）も通す。通さないと期 48 までに部署の人数が 1/5・士気が 0 になり、どの部署も起案できなくなった
            foreach (ProposalState p in list.Where(p => picks[p.Id] == "r" && (Choose(s, p, "m") == "a" || IsPeople(p.Kind))).OrderByDescending(p => IsPeople(p.Kind)).ThenByDescending(p => p.Forecast.CashFlowDelta.Raw))
            {
                long spend = Math.Max(p.Forecast.FourQuarterSpend.Raw, p.Forecast.CurrentQuarterSpend.Raw);
                if (spend > room) continue;
                picks[p.Id] = "a";
                room -= spend;
            }
            return picks;
        }

        // g は社長の机の見込みの表（ForecastReading・ringi-spec §2.4 の末尾）を読む遊び方: 義務・資金繰り・上場・周波数・増資は通し、
        // ほかは有利の行が 1 つ以上で不利の行以上、かつ資金の安全を割らない案を通す（使える額から承認した今期の支出を順に引く）
        private static System.Collections.Generic.Dictionary<int, string> Reading(WorldState s)
        {
            var list = View.Decidable(s);
            var picks = list.ToDictionary(p => p.Id, _ => "r");
            long committed = 0;
            foreach (ProposalState p in list)
            {
                long spend = ForecastReading.QuarterSpend(p);
                if (p.Kind == ProposalKind.RegulatoryCompliance || p.Kind == ProposalKind.LiquidityDefense || p.Kind == ProposalKind.CapitalRaise || p.Kind == ProposalKind.SpectrumAcquisition || p.Kind == ProposalKind.CapitalIncrease)
                {
                    picks[p.Id] = "a";
                    committed += spend;
                    continue;
                }
                ForecastReadingRow[] rows = ForecastReading.Rows(s, p, committed);
                if (rows.Any(r => r.Kind == ForecastRowKind.CashSafety && r.Rating == ForecastRating.Unfavorable)) continue;
                (int fav, int unfav) = ForecastReading.Count(rows);
                if (fav < 1 || fav < unfav) continue;
                // 政権待ちの印のある案は、得票率で重みを付けた効きの下振れが待つ費用より大きいときだけ、承認する代わりに選挙の後に回す（回さなければ承認していた案だけ・
                // 効きが正の案だけ。D は E_r0 が負だと負になるので）。回した案の支出は今期に使わない
                if (WaitsForElection(s, p)) { picks[p.Id] = "w"; continue; }
                picks[p.Id] = "a";
                committed += spend;
            }
            return picks;
        }

        // 見込みを読む遊び方（g）の政権待ち: Σ_r v_r × max(0, E_r0 − E_r) が D＝E_r0 × 遅れる期数 ÷ 4 より大きい
        private static bool WaitsForElection(WorldState s, ProposalState p)
        {
            if (!RegimeWait.CanWait(s, p) || !RegimeWait.TryGet(s, p, out RegimeWaitRecord r)) return false;
            long e0 = r.EffectOf(r.Regime0);
            return e0 > 0 && RegimeWait.ExpectedShortfall(s, r) > RegimeWait.WaitCost(r, RegimeWait.DelayIfHeldNow(s, r));
        }

        private static bool IsPeople(ProposalKind k) => k == ProposalKind.Hire || k == ProposalKind.Training || k == ProposalKind.Renewal || k == ProposalKind.Promotion || k == ProposalKind.ExternalHire;

        // 配当（18 型）の印: 今年度の計画に柱 3（ROE）があり、見込みの表の ROE の行が有利（ProposalBridge.Helps の柱 3 と同じ条件）
        private static bool HelpsRoe(WorldState s, ProposalState p)
        {
            FiscalPlanState f = s.FiscalPlan;
            bool plan = false;
            for (int i = 0; i < f.PillarCount; i++) if (f.PlanPillarId[i] == FiscalPlanParams.PillarRoe) plan = true;
            return plan && ForecastReading.Rows(s, p).Any(r => r.Kind == ForecastRowKind.Roe && r.Rating == ForecastRating.Favorable);
        }

        private static string Choose(WorldState s, ProposalState p, string style)
        {
            if (style != "m") return style;
            // m は印が付く案を通す。配当は営業 CF も売上の見込みも動かさないので、柱 3 の印（ROE の行）で決める（見込みの ε の揺れで決めない）
            if (p.Kind == ProposalKind.ShareholderReturn) return HelpsRoe(s, p) ? "a" : "r";
            // 資金繰り・上場・制度対応（法定の義務）は m も通す
            if (p.Kind == ProposalKind.LiquidityDefense || p.Kind == ProposalKind.CapitalRaise || p.Kind == ProposalKind.RegulatoryCompliance || p.Kind == ProposalKind.SpectrumAcquisition || p.Kind == ProposalKind.CapitalIncrease) return "a";
            ProposalForecast f = p.Forecast;
            // m は年度計画の目標の印（ProposalBridge.Helps と同じ条件: 売上＝シェアが有利で減収が無い・EBITDA＝営業 CF が有利）が 1 つでも付く案を承認する
            return (f.ShareDeltaBp > 0 && f.RevenueLoss.Raw <= 0) || f.CashFlowDelta.Raw > 0 ? "a" : "r";
        }

        // carrier-play gate [シードの数]: 3 通りの遊び方（a 全部承認・r 全部却下・g 見込みを読む）を 1..n のシードで回し、終わり方を数える。
        // 負けの終わり（解職と倒産・倒産も負けに数えないと関門の数字が良く見えるだけになる）
        private static bool Lost(string end) => end.Contains("解職") || end.Contains("倒産");

        // 出荷を止める条件: どこかのシードで 3 通りとも 16 期より前に解職される（行き止まり）か、g が 1 度も勝たない
        // ea: IPO 直前の始まりを最長 40 期・上場で勝ちとして回す。logDir: 通しごとの出力（年度末の行を含む）を seed-<n>-<遊び方>.txt に残す
        public static int Gate(int seeds, bool founding = false, bool ea = false, string? logDir = null, string[]? extra = null)
        {
            var styles = Program.Long > 0 ? new[] { "a", "r", "g", "m", "p" } : new[] { "a", "r", "g", "m" };
            var wins = styles.ToDictionary(x => x, _ => 0);
            var early = styles.ToDictionary(x => x, _ => 0);
            var lost = styles.ToDictionary(x => x, _ => 0);
            int noWin = 0;
            if (logDir != null) System.IO.Directory.CreateDirectory(logDir);
            int deadEnds = 0;
            var logLines = new System.Collections.Generic.List<(long Seed, string Style, string End)>();
            var real = Console.Out;
            for (long seed = 1; seed <= seeds; seed++)
            {
                int earlyHere = 0, winsHere = 0;
                foreach (string style in styles)
                {
                    var buf = new System.IO.StringWriter();
                    Console.SetOut(buf);
                    string[] runArgs = (founding ? new[] { "auto", "--founding" } : ea ? new[] { "auto", "--ea" } : new[] { "auto" }).Concat(extra ?? Array.Empty<string>()).ToArray();
                    try { Run(seed, style, runArgs); } finally { Console.SetOut(real); }
                    if (logDir != null) System.IO.File.WriteAllText(System.IO.Path.Combine(logDir, "seed-" + seed + "-" + style + ".txt"), buf.ToString());
                    string end = buf.ToString().Split('\n').Last(l => l.Contains("終わり:")).Trim();
                    bool win = end.Contains("勝ち");
                    bool dismissedEarly = Lost(end) && !end.Contains("（期 " + Program.EndPeriod + "）");
                    if (win) { wins[style]++; winsHere++; }
                    if (Lost(end)) lost[style]++;
                    if (dismissedEarly) { early[style]++; earlyHere++; }
                    real.WriteLine("seed " + seed + " " + style + " " + end);
                    logLines.Add((seed, style, end));
                }
                if (earlyHere == styles.Length) deadEnds++;
                if (winsHere == 0) noWin++;
            }
            real.WriteLine("勝ち " + string.Join(" ", styles.Select(x => x + "=" + wins[x])) + " ｜ 16 期前の解職 " + string.Join(" ", styles.Select(x => x + "=" + early[x])) + " ｜ 行き止まりのシード " + deadEnds);
            real.WriteLine("解職（期を問わない） " + string.Join(" ", styles.Select(x => x + "=" + lost[x])) + " ｜ 4 通りとも勝てないシード " + noWin + " ｜ g−a の勝ち " + (wins["g"] - wins["a"]));
            if (Program.Long > 0) return LongVerdict(seeds, logLines, real);
            bool pass = deadEnds == 0 && wins["g"] + wins["m"] > 0;
            real.WriteLine(pass ? "gate: 通過" : "gate: 不通過");
            return pass ? 0 : 1;
        }

        private static string Pct(long x, long b) => b == 0 ? "-" : ((x - b) * 100.0 / Math.Abs(b)).ToString("+0.0;-0.0", CultureInfo.InvariantCulture) + "%";

        private static string Verdict(int v) => v switch { 0 => "達成", 1 => "ぎりぎり", 2 => "未達", _ => "無し" };

        // 通常版の関門（docs/showcase/normal-edition.md「物差し」）。1 期 40 より前に 4 通りとも解職のシードが無い 2 g か m が半分以上のシードで最後まで残るか達成 3 p（現金を見る遊び方）で免許を失う通しが無い 4 a・g・m の半分以上が期 40 までに上場
        private static int LongVerdict(int seeds, System.Collections.Generic.List<(long Seed, string Style, string End)> lines, System.IO.TextWriter real)
        {
            int early = 0, survive = 0, lost = 0, listed = 0, runs = 0;
            for (long seed = 1; seed <= seeds; seed++)
            {
                var here = lines.Where(x => x.Seed == seed).ToList();
                if (here.All(x => Lost(x.End) && PeriodOf(x.End) < 40)) early++;
                if (here.Any(x => (x.Style == "g" || x.Style == "m" || x.Style == "p") && (x.End.Contains("を終えた") || x.End.Contains("達成")))) survive++;
            }
            foreach (var x in lines)
            {
                if (x.Style == "p" && x.End.Contains("免許 なし")) lost++;
                int at = x.End.IndexOf("上場 期 ", StringComparison.Ordinal);
                if (x.Style != "a" && x.Style != "g" && x.Style != "m") continue;   // 物差し 4 の分母は a・g・m の通し（normal-edition.md「物差し」）
                runs++;
                if (at >= 0 && int.Parse(new string(x.End.Substring(at + 5).TakeWhile(char.IsDigit).ToArray()), CultureInfo.InvariantCulture) <= 40) listed++;
            }
            bool pass = early == 0 && (Program.N1Only || survive * 2 >= seeds) && lost == 0 && listed * 2 >= runs;
            real.WriteLine("通常版の関門: 期 40 前に 4 通りとも解職のシード " + early + " ｜ g・m・p のどれかが残るシード " + survive + "/" + seeds + " ｜ 免許を失った p の通し " + lost + " ｜ 期 40 までの上場（a・g・m） " + listed + "/" + runs);
            real.WriteLine(pass ? "gate: 通過" : "gate: 不通過");
            return pass ? 0 : 1;
        }

        private static int PeriodOf(string end)
        {
            int at = end.IndexOf("（期 ", StringComparison.Ordinal);
            return at < 0 ? int.MaxValue : int.Parse(new string(end.Substring(at + 3).TakeWhile(char.IsDigit).ToArray()), CultureInfo.InvariantCulture);
        }

        // 期ごとの自社の損益の現金の仕訳（--pl）。原因を分ける測り
        private static string PlLine(WorldState n)
        {
            var acc = new[] { Carrier.Core.Ledger.Account.P01_Revenue, Carrier.Core.Ledger.Account.P02_Personnel, Carrier.Core.Ledger.Account.P03_EquipmentMaintenance,
                Carrier.Core.Ledger.Account.P04_SellingAdvertising, Carrier.Core.Ledger.Account.P05_OtherOperating, Carrier.Core.Ledger.Account.P18_LicenseAnnualFee, Carrier.Core.Ledger.Account.P11_InterestExpense };
            string[] names = { "売上", "人件", "保守", "広告", "他", "免許料", "利息" };
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < acc.Length; i++)
            {
                long sum = 0;
                foreach (Carrier.Core.Ledger.JournalEntry e in n.FsLedgerTick) if (e.Company.Value == 1 && e.Account == acc[i]) sum += e.Amount.Raw;
                sb.Append(" " + names[i] + " " + Program.Dollars(sum));
            }
            long guide = 0;
            foreach (DepartmentState d in n.Governance.Departments) guide += d.BudgetGuide.Raw;
            int step = -1;
            foreach (Carrier.Core.Model.License lic in n.Licenses) if (lic.Holder.Value == 1 && lic.Status == Carrier.Core.Model.LicenseStatus.Active) step = Math.Max(step, lic.CurrentSanctionStep);
            return sb + " 加入者 " + BusinessEconomy.SubscriberTotal(n, 0) + " 現金 " + Program.Dollars(n.Cash[0].Raw) + " 上場 " + (n.CompaniesArr[0].Listed ? "済" : "未")
                + " ｜ 上限 " + Program.Dollars(Carrier.Core.TickPipeline.Tick.CapexCap(n, new Carrier.Core.Model.EntityId(1)).Raw) + " 累積CF正 " + (n.EverPositiveOcf[0] ? "済" : "未") + " 営業CF4 " + Program.Dollars(Carrier.Core.TickPipeline.Tick.Ocf4TickSum(n, 0).Raw)
                + " 目安計 " + Program.Dollars(guide) + " 義務の網 " + Program.Dollars(Carrier.Core.Ai.AiFunds.BaseNeeds(n, 0, stackalloc long[Carrier.Core.Model.Dim.Markets])) + (n.CompaniesArr[0].Listed ? string.Empty : " 上場の可否 " + Carrier.Core.Market.IpoWiring.Propose(n.Clone(), 0, Carrier.Core.Market.IpoExecution.MinPublicShares(n.S[0], in Carrier.Core.Market.CapitalParams.Default) + 1000, n.Tick)) + " 物価 " + (n.GdpiPpm / 10000.0).ToString("0.0", CultureInfo.InvariantCulture) + "% 料金 自社 " + AvgPrice(n, 0) + "/他社 " + AvgPrice(n, 1) + " 制裁段 " + step + " 義務 " + Program.Dollars(ProposalGenerator.ComplianceState(n).Need) + "/" + Program.Dollars(ProposalGenerator.ComplianceState(n).Amount) + "（予約 " + Program.Dollars(n.Governance.Reservations.Sum(r => r.Cash.Raw)) + " 安全 " + Program.Dollars(Carrier.Core.Politics.AuctionBidding.CashOpexPerTick(n, 0).Raw) + " 発注上限 " + Program.Dollars(Carrier.Core.TickPipeline.Tick.CapexCap(n, new Carrier.Core.Model.EntityId(1)).Raw) + "）" + " 22型 " + string.Join(",", n.Governance.Proposals.Where(x => x.Kind == ProposalKind.RegulatoryCompliance).Select(x => x.Id + "v" + x.Version + ":" + x.Status + "#" + x.ReturnReasonCardId)) + SpecDiag(n) + " 被覆 " + string.Join("/", Enumerable.Range(0, Carrier.Core.Model.Dim.Markets).Select(m => ((double)n.Cov[WorldState.IdxCM(0, m)].Raw / Fx.OneRaw * 100).ToString("0", CultureInfo.InvariantCulture))) + " 品質の世代 " + string.Join("/", Enumerable.Range(0, Carrier.Core.Model.Dim.Markets).Select(m => Carrier.Core.Law.UsoRules.QualityTier(n, 0, m))) + " 今の世代 " + n.CurrentGen + " USO " + string.Join("/", Enumerable.Range(0, Carrier.Core.Model.Dim.Markets).Select(m => n.UsoBreachSince[WorldState.IdxCM(0, m)].Value)) + " 世代告知 " + string.Join("/", n.GenAnnTick.Select(t => t.Value)) + " 切替 " + string.Join("/", n.GenSwTick.Select(t => t.Value));
        }

        // 競りの段の測り（--pl）: 告知中のロットの数・自社のロット・段・推奨上限・最低価格・上限
        private static string SpecDiag(WorldState n)
        {
            int lead = Carrier.Core.Politics.AuctionCalendar.NormalSettleTick(n).Value - n.Tick.Value;
            if (lead > 8) return string.Empty;
            (int li, int step, Carrier.Core.Model.Money rec) = ProposalGenerator.SpectrumState(n);
            string lots = string.Join("/", n.ActiveLots.Select(l => "b" + l.Band + "g" + l.Gen + l.PoolKind + (Carrier.Core.Politics.AuctionBidding.IsEligibleForLot(n, 0, l) ? "可" : "否") + "R" + Program.Dollars(l.Reserve.Raw)));
            string parts = string.Empty;
            if (n.ActiveLots.Count > 0)
            {
                var l0 = n.ActiveLots[0];
                double cap = Math.Max(1, Carrier.Core.Politics.AuctionBidding.ComputeBidCapacity(n, 0).Raw);
                parts = " 内訳 R/余力 " + (l0.Reserve.Raw / cap).ToString("0.00", CultureInfo.InvariantCulture) + " K/余力 " + (l0.KBuildout.Raw / cap).ToString("0.00", CultureInfo.InvariantCulture)
                    + " Kduty/余力 " + (Carrier.Core.Politics.AuctionBidding.DutyBuildout(n, 0, in l0).Raw / cap).ToString("0.00", CultureInfo.InvariantCulture)
                    + " κ " + ((double)Carrier.Core.Politics.AuctionValuation.Kappa(n, Carrier.Core.Politics.AuctionParams.Default).Raw / Fx.OneRaw).ToString("0.00", CultureInfo.InvariantCulture)
                    + " 融資枠の未使用 " + Program.Dollars(n.Undrawn[0].Raw)
                    + " 自社の網の不足 最初 " + Program.Dollars(Carrier.Core.Politics.AuctionValuation.NetworkBuildoutTo(n, 0, Carrier.Core.Politics.AuctionLicenseTerms.FirstTargetCov(l0.Tier)).Raw)
                    + "/最終 " + Program.Dollars(Carrier.Core.Politics.AuctionValuation.NetworkBuildout(n, 0, l0.Tier).Raw) + " 段 " + l0.Tier;
            }
            parts += " 各社の入札 " + string.Join("/", n.Bids.Select(b => Program.Dollars(b.Raw))) + " 各社の余力 " + string.Join("/", Enumerable.Range(0, n.CompaniesArr.Length).Select(c => Program.Dollars(Carrier.Core.Politics.AuctionBidding.ComputeBidCapacity(n, c).Raw) + "(現" + Program.Dollars(n.Cash[c].Raw) + "+枠" + Program.Dollars(n.Undrawn[c].Raw) + ")")) + " 各社の帯域 " + string.Join("/", Enumerable.Range(0, n.CompaniesArr.Length).Select(c => n.Licenses.Count(l => l.Holder.Value == c + 1 && l.Status == Carrier.Core.Model.LicenseStatus.Active)));
            return parts + " ｜ 競り 残り" + lead + "期 ロット " + lots + " 自社 " + li + " 段 " + step + " 推奨 " + Program.Dollars(rec.Raw) + " 上限 " + Program.Dollars(n.BidCap[0].Raw) + " 余力 " + Program.Dollars(Carrier.Core.Politics.AuctionBidding.ComputeBidCapacity(n, 0).Raw)
                + " V̂ " + string.Join("/", n.ActiveLots.Select(l => Program.Dollars(Carrier.Core.Ai.AiBidPolicy.PrivateValue(n, Carrier.Core.Politics.AuctionParams.Default, 0, in l).Raw) + "(K" + Program.Dollars(l.KBuildout.Raw) + ")").Distinct())
                + " 枠 " + Carrier.Core.Market.CapitalAuthorization.CanPropose(n, 0, Carrier.Core.Market.CapitalAuthorization.MaxResolutionShares(n.S[0], in Carrier.Core.Market.CapitalParams.Default), n.Tick, in Carrier.Core.Market.CapitalParams.Default)
                + " 7%の手取り約 " + Program.Dollars((long)((double)Carrier.Core.Market.CapitalAuthorization.MaxResolutionShares(n.S[0], in Carrier.Core.Market.CapitalParams.Default) * n.PHat[0].Raw));
        }

        // 会社 c の料金の加入者の加重平均（c>0 は AI 3 社の平均の代わりに 1 社目）
        private static string AvgPrice(WorldState n, int c)
        {
            long sum = 0, subs = 0;
            for (int m = 0; m < Carrier.Core.Model.Dim.Markets; m++)
                for (int g = 0; g < Carrier.Core.Model.Dim.Segments; g++) { int k = WorldState.IdxCMS(c, m, g); sum += n.SubN[k] * n.P[k].Raw; subs += n.SubN[k]; }
            return subs == 0 ? "-" : Program.Dollars(sum / subs);
        }

        // 通常版の測り（--long）: 全国シェア・段階・商用の市場と帯域・上場・FR-113 の達成
        // USO の品質の条項（REG-7: 自社の最も新しい局の世代 ≥ 今の世代 − 2）を満たすか・USO 違反が続いている市場の数
        private static string QualityLine(WorldState n)
        {
            int best = 0, breach = 0;
            for (int m = 0; m < Carrier.Core.Model.Dim.Markets; m++)
            {
                best = Math.Max(best, Carrier.Core.Law.UsoRules.QualityTier(n, 0, m));
                if (n.UsoBreachSince[WorldState.IdxCM(0, m)].Value != 0) breach++;
            }
            return " ｜ 品質の世代 " + best + "/今 " + n.CurrentGen + (best >= n.CurrentGen - Carrier.Core.Law.LawParams.UsoMinQualityTier ? " 可" : " 不可") + "・USO 違反中 " + breach;
        }

        // FR-305 の見張り: AI のうち全国シェアが最も高い会社のシェア（%）
        private static double TopAiShare(WorldState n)
        {
            double top = 0;
            for (int c = 1; c < n.CompaniesArr.Length; c++)
                top = Math.Max(top, (double)Carrier.Core.Politics.AuctionValuation.NationalShare(n, c).Raw / Fx.OneRaw * 100);
            return top;
        }

        private static string LongLine(WorldState n)
        {
            (int bands, int markets) = Carrier.Core.Campaign.CampaignJudgment.Fr113Condition1Progress(n);
            double share = (double)Carrier.Core.Politics.AuctionValuation.NationalShare(n, 0).Raw / Fx.OneRaw * 100;
            return " ｜ シェア " + share.ToString("0.0", CultureInfo.InvariantCulture) + "%（首位の連続 " + n.ShareLeadStreak + "）・段階 " + n.Stage + "・市場 " + markets + "・帯域 " + bands
                + "・上場 " + (n.CompaniesArr[0].Listed ? "済" : "未") + (n.CampaignAchievedTick.HasValue ? "・達成 t" + n.CampaignAchievedTick.Value.Value : string.Empty)
                + "・t" + n.Tick.Value + LicenseLine(n);
        }

        // 自社の免許ごとの状態・満了・被覆の義務（期限:目標%:済み）
        private static string LicenseLine(WorldState n)
        {
            var sb = new System.Text.StringBuilder();
            foreach (Carrier.Core.Model.License lic in n.Licenses)
            {
                if (lic.Holder.Value != 1) continue;
                sb.Append(" 免許 b" + lic.Band + " " + lic.Status + " 満了 t" + lic.Expiry.Value + " 被覆 " + (Carrier.Core.Law.LicenseRules.NationalCoverageBp(n, 0) / 100.0).ToString("0", CultureInfo.InvariantCulture) + "% 義務");
                if (lic.Milestones != null)
                    foreach (Carrier.Core.Model.Milestone m in lic.Milestones)
                        sb.Append(" t" + m.Deadline.Value + ":" + ((double)m.TargetCov.Raw / Fx.OneRaw * 100).ToString("0", CultureInfo.InvariantCulture) + "%:" + (m.Met ? "済" : "未"));
            }
            return sb.ToString();
        }
    }
}
