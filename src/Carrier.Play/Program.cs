using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Persistence;

namespace Carrier.Play
{
    // 画面を通さずに unityroom 版の 16 期を遊ぶ道具（LLM の通しプレイで年度計画の厳しさを測る・20261205-f8cfd5a3）。
    // 流れは Unity の GameRun（StartNewStages・CloseQuarter・ResolveDismissal・ResolveBoardItem・FinishTerm・Advance）と同じ Core の呼び出しの順。
    // 経営会議の方針の札・規程の改定・条件付き承認・社長の指示は入れない（画面の遊びより選べる手が少ない）。
    // 使い方: carrier-play new <seed> <dir> ／ carrier-play show <dir> ／ carrier-play turn <dir> "<稟議ID>=a|r|ret|h ..."（書かない稟議は持ち越し）
    public static class Program
    {
        private const int Player = 0;
        private const int WarmupTicks = 4;
        private const long CuPerDollar = 120L;

        public static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            try
            {
                if (args.Length >= 3 && args[0] == "new") { Founding = Array.IndexOf(args, "--founding") >= 0; return New(long.Parse(args[1], CultureInfo.InvariantCulture), args[2]); }
                if (args.Length >= 2 && args[0] == "show") { var g = Game.Load(args[1]); Console.Write(View.Render(g)); return 0; }
                if (args.Length >= 2 && args[0] == "turn") return Turn(args[1], args.Length >= 3 ? args[2] : string.Empty);
                if (args.Length >= 2 && args[0] == "replay") { var m = Game.Load(args[1]).Meta; return Auto.Run(m.Seed, "replay", args, m.Decisions); }
                if (args.Length >= 3 && args[0] == "auto") return Auto.Run(long.Parse(args[1], CultureInfo.InvariantCulture), args[2], args);
            if (args.Length >= 1 && args[0] == "gate")
            {
                int logAt = Array.IndexOf(args, "--logdir");
                int longGate = Array.IndexOf(args, "--long");
                if (longGate >= 0 && longGate + 1 < args.Length) Long = int.Parse(args[longGate + 1], CultureInfo.InvariantCulture);
                var extra = new List<string>();
                if (Array.IndexOf(args, "--noshowcase") >= 0) extra.Add("--noshowcase");
                if (Long > 0) { extra.Add("--long"); extra.Add(Long.ToString(CultureInfo.InvariantCulture)); }
                N1Only = Array.IndexOf(args, "--n1") >= 0;
                return Auto.Gate(args.Length >= 2 && !args[1].StartsWith("--", StringComparison.Ordinal) ? int.Parse(args[1], CultureInfo.InvariantCulture) : 8, Array.IndexOf(args, "--founding") >= 0, Array.IndexOf(args, "--ea") >= 0, logAt >= 0 && logAt + 1 < args.Length ? args[logAt + 1] : null, extra.ToArray());
            }
                Console.Error.WriteLine("使い方: carrier-play new <seed> <dir> | show <dir> | turn <dir> \"<稟議ID>=a|r|ret|h ...\"");
                return 2;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("失敗: " + e.Message);
                return 1;
            }
        }

        private static int New(long seed, string dir)
        {
            WorldState s = Founding ? FoundingStart.Create(seed) : EstablishedStart.CreateFromSeed(seed);
            ShortTerm.PrepareShowcase(s);
            for (int i = 0; i < WarmupTicks; i++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            GovernanceFlow.OpenPeriod(s);
            var g = new Game { World = s, Meta = new Meta { Seed = seed, Period = 1 } };
            g.Save(dir);
            Console.Write(View.Render(g));
            return 0;
        }

        private static int Turn(string dir, string decisions)
        {
            Game g = Game.Load(dir);
            Founding = g.World.FoundedTick >= 0;
            if (g.Meta.Ended.Length == 0) Step(g, decisions, true);
            g.Save(dir);
            Console.Write(View.Render(g));
            return 0;
        }

        // --founding: 創業から始める（FoundingStart）。終わりは EA と同じ期 40 か上場（20261208-0bdcbdf0）
        internal static bool Founding;        // --ea: IPO 直前の始まりも EA と同じく最長 40 期・上場で勝ちとして回す（16 期の申請準備の判定で打ち切らない・20261209-dcd364c5）
        internal static bool Ea;
        internal static bool ToLimit => Founding || Ea;
        // --long N: 通常版の測り。上場しても終えず、解職か期 N まで回す（20261209-08e7a772）
        internal static int Long;
        internal static bool N1Only;   // 通常版の N1 の完了条件: 物差し 2（期 120 まで残る・N2）を合否に入れない
        // 長い通しの終わりの文に足す: 上場の期・自社の有効な免許の有無・FR-113 の達成
        internal static string LongTail(Game g, WorldState w)
        {
            if (Long == 0) return string.Empty;
            bool license = w.Licenses.Exists(l => l.Holder.Value == Player + 1 && l.Status == Carrier.Core.Model.LicenseStatus.Active);
            return " ｜ 上場 " + (g.Meta.ListedPeriod > 0 ? "期 " + g.Meta.ListedPeriod : "なし") + " ｜ 免許 " + (license ? "あり" : "なし") + (w.CampaignAchievedTick.HasValue ? " ｜ 達成" : string.Empty);
        }
        internal static int EndPeriod => Long > 0 ? Long : ToLimit ? ShortTerm.ShowcaseLimitPeriods : ShortTerm.ShowcaseCheckpointPeriods;

        internal static WorldState NewWorld(long seed, bool showcase)
        {
            WorldState s = Founding ? FoundingStart.Create(seed) : EstablishedStart.CreateFromSeed(seed);
            if (showcase) ShortTerm.PrepareShowcase(s);
            for (int i = 0; i < WarmupTicks; i++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            GovernanceFlow.OpenPeriod(s);
            return s;
        }

        // 1 期を進める（決裁 → 取締役会待ちの採決 → 閉期 → 解職の採決 → 16 期の終わりか次の期）。boardFirst は取締役会待ちを閉期の前に採決する今の順（62586b17・ProposalBridge.ResolveBoardBeforeClose）。false は前の順（閉期の後に採決し、実行が 1 期遅れる）
        internal static void Step(Game g, string decisions, bool boardFirst)
        {
            WorldState s = g.World;
            var log = new List<string>();
            foreach (string token in decisions.Split(new[] { ' ', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] kv = token.Split('=');
                if (kv.Length != 2 || !int.TryParse(kv[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) { log.Add(token + ": 書き方が違う（ID=a|r|ret|h）"); continue; }
                log.Add(id + ": " + Decide(s, id, kv[1]));
            }

            if (boardFirst)
                foreach (ProposalDecisionState d0 in s.Governance.DecisionStates.FindAll(x => x.Kind == ProposalDecisionKind.WaitingBoard)) BoardVote.Resolve(s, d0.ProposalId);
            g.Meta.Decisions.Add(decisions);
            // 期を閉じる（GameRun.CloseQuarter）
            TickResult result = GovernanceFlow.RunQuarter(s, Array.Empty<ICommand>(), openPeriod: false);
            WorldState next = result.Next;
            next.Governance.Meeting.ConfirmedPolicies.Clear();
            next.Governance.Meeting.IsConfirmed = false;
            ProposalDecisionService.ResumeHeldProposals(next, new List<int>());
            bool listedNow = !s.CompaniesArr[Player].Listed && next.CompaniesArr[Player].Listed;
            g.Meta.LastLog = log.ToArray();
            g.Meta.LastClose = View.CloseSummary(s, next, result.Rejected.Count);
            g.Meta.LastEvents = result.Events.Where(e => { string n = e.GetType().FullName ?? string.Empty; return n.Contains("Law") || n.Contains("Auction") || n.Contains("Generation") || n.Contains("Dividend"); }).Select(EventText).ToArray();
            if (listedNow && Long == 0) { g.World = next; g.Meta.Ended = "上場して勝ち"; return; }
            if (listedNow) g.Meta.ListedPeriod = g.Meta.Period;
            // 倒産は解職の議案より先に見る（economy.md §6.1「自社の倒産」・goal-system.md §1.3）
            if (!listedNow && Carrier.Core.Economy.BusinessEconomy.PlayerBankrupt(next)) { g.World = next; g.Meta.Ended = "倒産して負け" + LongTail(g, next); return; }

            // 取締役会（解職の議案 → 取締役会待ちの稟議の採決）
            var board = new List<string>();
            if (next.FiscalPlan.MotionPending)
            {
                DismissalResult d = GovernanceFlow.ResolveDismissal(next);
                board.Add("解職の議案: " + (d.Passed ? "可決" : "否決") + "（賛成 " + d.Yes + "・反対 " + d.No + "）");
                if (d.Outcome == DecisionOutcome.Ok && d.Passed)
                {
                    g.World = d.World;
                    g.Meta.Board = board.ToArray();
                    g.Meta.Ended = "解職されて負け" + LongTail(g, d.World);
                    return;
                }
            }
            foreach (ProposalState p in next.Governance.Proposals.ToArray())
            {
                if (p.Status != ProposalStatus.Approved) continue;
                if (!next.Governance.DecisionStates.Exists(x => x.ProposalId == p.Id && x.Version == p.Version && x.Kind == ProposalDecisionKind.WaitingBoard)) continue;
                BoardVoteResult v = BoardVote.Resolve(next, p.Id);
                board.Add("取締役会待ちの " + p.Id + "（" + View.KindName(p.Kind) + "）: " + (v.Outcome != DecisionOutcome.Ok ? v.Outcome.ToString() : v.Passed ? "可決" : "否決"));
            }
            g.Meta.Board = board.ToArray();

            // 16 期の終わり（GameRun.FinishTerm）。勝ちは年度計画を 1 年度も落とさないこと（ShortTerm.Judge）
            if (g.Meta.Period >= EndPeriod)
            {
                if (Long > 0) { g.World = next; g.Meta.Ended = "期 " + EndPeriod + " を終えた" + LongTail(g, next); return; }
                if (ToLimit) { g.World = next; g.Meta.Ended = "期 " + EndPeriod + " を終えて未上場"; return; }
                TermOutcome o = ShortTerm.Judge(next, ShortTerm.ShowcaseCheckpointPeriods);
                g.World = next;
                g.Meta.Ended = o == TermOutcome.Won ? "16 期を終えて勝ち（上場の申請準備完了）" : "16 期を終えて準備の途中（未達の年度あり）";
                return;
            }

            // 次の期へ（GameRun.Advance）
            GovernanceFlow.OpenPeriod(next);
            ProposalDelegation.StartPeriod(next);
            g.World = next;
            g.Meta.Period++;
        }

        // 社長の決裁（ProposalBridge.Decide と同じ: 合議の前なら合議に回し、決裁の段の役員として決める）
        internal static string Decide(WorldState s, int id, string word)
        {
            GovernanceState g = s.Governance;
            ProposalState? p = View.Decidable(s).Find(x => x.Id == id);
            if (p == null) return "決裁できる稟議に無い";
            if (p.Status == ProposalStatus.Drafted)
            {
                ConsultationOutcome c = ProposalDecisionService.CompleteConsultations(s, p.Id, new Money(Sr.Read(s, Sr.C7_Revenue, 1)), true);
                if (c != ConsultationOutcome.Completed) return "合議できない: " + c;
            }
            ResolvedRoute route = ProposalDecisionService.ResolveRoute(g, p, s.Tick);
            RouteStage? stage = route.Error != RouteError.None ? null : route.Stages.Find(x => x.Kind == ProposalReviewStage.Decision);
            if (stage == null || stage.Slots.Count == 0) return "決裁者が無い";
            int officerId = stage.Slots[0].OfficerId;
            int oi = g.Officers.FindIndex(x => x.Id == officerId);
            var req = new ProposalDecisionRequest
            {
                ProposalId = p.Id, ExpectedVersion = p.Version, ActorEmployeeId = officerId, ExpectedOfficerId = officerId,
                ExpectedRole = g.Officers[oi].Rank, ExpectedRuleVersion = g.RuleVersion,
            };
            DecisionOutcome outcome;
            switch (word)
            {
                case "a": req.Requested = ProposalDecisionKind.Approved; outcome = ProposalDecisionService.DecideByPresident(s, req); break;
                case "r": req.Requested = ProposalDecisionKind.Rejected; outcome = ProposalDecisionService.DecideByPresident(s, req); break;
                case "ret": req.Requested = ProposalDecisionKind.Returned; req.ReturnCard = ReturnCardKind.None; outcome = ProposalDecisionService.DecideByPresident(s, req); break;
                case "h": outcome = ProposalDecisionService.HoldAfterReturnLimit(s, req, false); break;
                case "w": outcome = ProposalDecisionService.HoldForRegimeWait(s, req); break;
                default: return "決裁の語が違う（a 承認・r 却下・ret 差し戻し・h 保留・w 選挙の後に回す）";
            }
            string name = word == "a" ? "承認" : word == "r" ? "却下" : word == "ret" ? "差し戻し" : word == "w" ? "選挙の後に回す" : "保留";
            return outcome == DecisionOutcome.Ok ? name : name + "できない: " + outcome;
        }

        // 出来事の 1 行（競りの結果と入札の受理は社と額を読める形に。既定の ToString は Money と EntityId を型の名前で出す）
        private static string EventText(object e) => e switch
        {
            Carrier.Core.Politics.AuctionEvent.AuctionResult r => "AuctionResult 帯域 " + r.Band + " 社 " + r.Company.Value + " 価格 " + Dollars(r.ClearingPrice.Raw),
            Carrier.Core.Politics.AuctionEvent.BidAccepted b => "BidAccepted 社 " + b.Company.Value,
            _ => e.ToString() ?? string.Empty,
        };

        internal static string Dollars(long cu)
        {
            double d = (double)cu / CuPerDollar;
            double a = Math.Abs(d);
            string sign = d < 0 ? "-" : string.Empty;
            if (a >= 1e8) return sign + (a / 1e8).ToString("0.00", CultureInfo.InvariantCulture) + "億ドル";
            if (a >= 1e4) return sign + (a / 1e4).ToString("0", CultureInfo.InvariantCulture) + "万ドル";
            return sign + a.ToString("0", CultureInfo.InvariantCulture) + "ドル";
        }
    }

    public sealed class Meta
    {
        public long Seed { get; set; }
        public int Period { get; set; }
        public string Ended { get; set; } = string.Empty;
        public int ListedPeriod { get; set; }
        public string[] LastLog { get; set; } = Array.Empty<string>();
        public string[] LastClose { get; set; } = Array.Empty<string>();
        public string[] LastEvents { get; set; } = Array.Empty<string>();
        public string[] Board { get; set; } = Array.Empty<string>();
        public List<string> Decisions { get; set; } = new List<string>();
    }

    public sealed class Game
    {
        public WorldState World = null!;
        public Meta Meta = new Meta();

        public void Save(string dir)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "world.bin"), Serializer.ToCanonicalBytes(World));
            File.WriteAllText(Path.Combine(dir, "meta.json"), JsonSerializer.Serialize(Meta, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        }

        public static Game Load(string dir) => new Game
        {
            World = Serializer.FromCanonicalBytes(File.ReadAllBytes(Path.Combine(dir, "world.bin"))),
            Meta = JsonSerializer.Deserialize<Meta>(File.ReadAllText(Path.Combine(dir, "meta.json")))!,
        };
    }
}
