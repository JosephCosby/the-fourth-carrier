using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Governance
{
    public struct QuarterPreviewItem
    {
        public int ProposalId;
        public bool Executes;
        public int Reason;
    }

    /// <summary>
    /// 稟議を本番の世界で回す入口（α）。決裁そのものは ProposalDecisionService.DecideByPresident を使う。
    /// 四半期の確定は RunQuarter 1 つにまとめる（途中の状態を外に出さない）。理由コードは ProposalState.ReturnReasonCardId に残す。
    /// </summary>
    public static class GovernanceFlow
    {
        public const int ReasonNone = 0;
        public const int ReasonBudgetExceeded = 1;
        public const int ReasonConflict = 2;
        public const int ReasonRejectedByTick = 3;
        public const int ReasonNotExecutable = 4;
        public const int ReasonBoardRejected = 5;
        // 変更稟議が承認されて、置き換えられた親（未実行の承認済み）
        public const int ReasonReplaced = 6;
        // 保留の間に期限が過ぎて閉じた（ProposalPresidentDecision.Resume）
        public const int ReasonExpired = 7;
        // 同時承認 (d): 入札を払えなくするので見送った 22 型以外の設備／22 型を実行した後の払える現金が入札額を割るので実行しない入札
        public const int ReasonKeptCashForBid = 8;
        public const int ReasonBidUnfunded = 9;
        // 期の初めに、承認しても実行できなくなった未決の稟議を部署が取り下げた（ringi-spec §4.4）
        public const int ReasonWithdrawn = 10;
        private const int Player = 0;

        private sealed class PlanItem
        {
            public ProposalState Proposal = null!;
            public bool Executes;
            public int Reason;
            public List<int> CommandIndexes = new List<int>();
            // 広告以外の命令と、広告の起案時点からの差（全社の広告は 1 本にまとめて出す）
            public List<ICommand> Body = new List<ICommand>();
            public long AdDelta;
            public bool HasAd;
        }

        private sealed class Plan
        {
            public List<PlanItem> Items = new List<PlanItem>();
            public List<ICommand> Commands = new List<ICommand>();
            public int AdCommandIndex = -1;
        }

        // 期首: 起案の目安額を現在の CapexCap から取り直し、その期の稟議を作る（ゲームの始まりと各期の確定の後に呼ぶ）。
        public static void OpenPeriod(WorldState s)
        {
            BeginOpenPeriod(s).RunToEnd();
        }

        /// <summary>
        /// OpenPeriod を小刻みに進める形で始める（WebGL で期の転換の演出の間に起案を進める・PL 裁定 answer-v2 の D）。期の初めの処理はここで済ませ、
        /// 起案と合議・専決は返す仕事の Step で進む。終わるまでの世界は起案の前のまま（稟議は最後の 1 歩で増える）。終わり方は OpenPeriod と同じ
        /// </summary>
        public static OpenPeriodJob BeginOpenPeriod(WorldState s)
        {
            if (s.FiscalPlan.Dismissed) return new OpenPeriodJob(s, null);
            AnnualReview.EnsureInitialized(s);
            GovernanceBootstrap.RefreshBudgetGuides(s);
            var withdrawn = new List<int>();
            if (s.Governance != null)
            {
                // 期の初め: 可決した規程の改定を効かせ、回覧の未閲を綴じ、前の期の未閲の期数を数える（§5.2・§7.2）
                ProposalDelegation.ApplyPending(s.Governance);
                CirculationService.CloseUnread(s.Governance, s.Tick);
                if (s.Tick.Value > 0) CirculationService.EvaluateIdle(s.Governance, new TickIndex(s.Tick.Value - 1));
                HiddenError.Step(s);
                // 起案の前に、承認しても実行できなくなった机の稟議を取り下げる（同じ期に書き直せるように・ringi-spec §4.4）
                ProposalPresidentDecision.WithdrawUnexecutable(s, withdrawn);
            }
            List<VoiceReplyRecord> picks = s.Governance != null ? OrganizationStep.AgendaPicks(s) : new List<VoiceReplyRecord>();
            return new OpenPeriodJob(s, new ProposalGenerationJob(s, ProposalEstimator.Default), picks, withdrawn);
        }

        public sealed class OpenPeriodJob
        {
            private readonly WorldState _s;
            private readonly ProposalGenerationJob? _generation;
            // 会議に載せた声を拾うかの判定（起案の前の状態で決めた物・部長の返事の元）
            private readonly List<VoiceReplyRecord> _picks;
            // 政権待ちの印の計算（PL-13・Tick.Run 1 回ずつの刻み）。起案と合議・専決が済んだ後に始まる
            private IEnumerator<bool>? _mark;
            public bool Done { get; private set; }
            // 期の初めに取り下げた稟議の ID（画面が新聞の短信で知らせる・ringi-spec §4.4）
            public IReadOnlyList<int> Withdrawn { get; }

            internal OpenPeriodJob(WorldState s, ProposalGenerationJob? generation, List<VoiceReplyRecord>? picks = null, List<int>? withdrawn = null)
            {
                _s = s;
                _generation = generation;
                _picks = picks ?? new List<VoiceReplyRecord>();
                Withdrawn = withdrawn ?? new List<int>();
                Done = generation == null;
            }

            /// <summary>1 歩進める。終わったら true</summary>
            public bool Step()
            {
                if (Done) return true;
                if (_mark == null)
                {
                    if (!_generation!.Step()) return false;
                    ConsultDrafted(_s);
                    ProposalDelegation.Process(_s);
                    _mark = RegimeWait.MarkSteps(_s).GetEnumerator();
                }

                if (_mark.MoveNext()) return false;
                // 会議の議題の声は、この期の起案に加点を使ったら外す（次の会議で載せ直す・ringi-spec §11.1 の会議加点は議題に載った期だけ）
                if (_s.Governance != null) { OrganizationStep.RecordReplies(_s, _picks); _s.Governance.Meeting.AgendaVoiceIds.Clear(); }
                return Done = true;
            }

            public void RunToEnd()
            {
                while (!Step()) { }
            }
        }
        // 起案した稟議を、社長の机に載る前に影響先の部署へ合議に回す（ringi-spec §3）。初期規程の合議は必須なので、審査の処理能力を超えたら借越で通す（§5.1）。
        // 前期の売上は P/L の売上（1 期前）。合議の印（賛成・留保・懸念）と審査の点の消費はここで決まる
        private static void ConsultDrafted(WorldState s)
        {
            if (s.Governance == null) return;
            var previousRevenue = new Money(Economy.Sr.Read(s, Economy.Sr.C7_Revenue, 1));
            var drafted = new List<int>();
            foreach (ProposalState p in s.Governance.Proposals)
                if (p.Status == ProposalStatus.Drafted) drafted.Add(p.Id);
            foreach (int id in drafted) HiddenError.ConsultAndCheck(s, id, previousRevenue);
        }

        /// <summary>
        /// 期中に社長が秘書を通して稟議を頼む（ringi-spec の「社長指示」）。部署が今期に書ければ起案して合議まで済ませ、proposalId に返す（社長の机へ・専決にかけない）。
        /// 部署の起案点が足りず queueIfBusy なら次の期の起案で先に書かせる。どちらでもなければ書けない理由を返し、世界を変えない
        /// </summary>
        public static PresidentRequestCheck RequestProposal(WorldState s, PresidentRequest request, bool queueIfBusy, out int proposalId)
        {
            proposalId = 0;
            PresidentRequestCheck check = ProposalGenerator.CheckRequest(s, request);
            if (check == PresidentRequestCheck.Busy && queueIfBusy) ProposalGenerator.QueueRequest(s, request);
            // 重なる未決の稟議があるときは、その稟議を返す（秘書が番号を言う）
            if (check == PresidentRequestCheck.Duplicate)
            {
                // 断らず、未決の稟議を社長の決裁へ回す（決裁済みのときだけ Duplicate で返す）
                ProposalState? open = ProposalGenerator.PromoteOpenDuplicate(s, request);
                proposalId = open?.Id ?? ProposalGenerator.OpenDuplicateOf(s, request)?.Id ?? 0;
                return open != null ? PresidentRequestCheck.Promoted : check;
            }
            if (check != PresidentRequestCheck.Ready) return check;
            ProposalState? p = ProposalGenerator.DraftRequest(s, request, ProposalEstimator.Default);
            if (p == null) return PresidentRequestCheck.CannotBuild;
            HiddenError.ConsultAndCheck(s, p.Id, new Money(Economy.Sr.Read(s, Economy.Sr.C7_Revenue, 1)));
            // 合議の確認で隠れた誤りが見つかると新版が起きる（HiddenError）。机に載せるのは系列の最新の版
            proposalId = p.Id;
            foreach (ProposalState q in s.Governance.Proposals)
                if (q.SeriesId == p.SeriesId && q.Id > proposalId) proposalId = q.Id;
            return PresidentRequestCheck.Ready;
        }

        public static List<QuarterPreviewItem> PreviewQuarter(WorldState s)
        {
            var result = new List<QuarterPreviewItem>();
            foreach (PlanItem item in BuildPlan(s).Items)
                result.Add(new QuarterPreviewItem { ProposalId = item.Proposal.Id, Executes = item.Executes, Reason = item.Reason });
            return result;
        }

        // s は変えない。承認済みの稟議を命令にして Tick.Run に渡し、結果の世界（Next）に Executed／Returned と次の期の稟議を書いて返す。
        // 解任後・未採決の議案がある間は何もせず、同じ Tick の複製を返す（呼び出し側は Next.Tick が進んだかで見分ける）。
        // openPeriod=false は次の期の起案（OpenPeriod）をしない。画面は期を閉じた後に経営会議で方針の札を決め、札を書いてから OpenPeriod を呼ぶ（会議の札がその次の期の起案に効くように・policy.md §5「今期の起案に使われた印」）
        public static TickResult RunQuarter(WorldState s, IReadOnlyList<ICommand> extraCommands, bool openPeriod = true)
        {
            if (IsQuarterBlocked(s))
                return new TickResult(s.Clone(), System.Array.Empty<GameEvent>(), System.Array.Empty<Rejection>());
            Plan plan = BuildPlan(s);
            // 実行済みの部長の増員の給与の増分は毎期の固定費（R-041）。実行した期は含まず、次の期から
            long payroll = OfficerPromotion.Payroll(s.Governance) + ExternalHire.Payroll(s.Governance);
            // 稟議の束は全部か無しか（54 点の 116）: 束の命令が 1 本でも拒否されたら、その束を外して期を回し直す。
            // Tick.Run は s を変えないので、回し直しは束の途中まで効いた分を巻き戻すのと同じ
            TickResult result;
            long penaltyDue = 0, penaltyPaid = 0;
            while (true)
            {
                Assemble(s, plan);
                var commands = new List<ICommand>(plan.Commands);
                commands.AddRange(extraCommands);
                if (payroll > 0) commands.Add(new PayOrganizationCost(new EntityId(Player + 1), new Money(payroll)));
                // 裏の手: B1〜B4 の本物の売上・C2 の人件費の戻しと、発覚した手の返金・制裁金（前の期の発覚の分）
                long real = Misconduct.RealRevenue(s);
                if (real > 0) commands.Add(new PostMisconductRevenue(new EntityId(Player + 1), new Money(real)));
                long saving = Misconduct.PayrollSaving(s);
                if (saving > 0) commands.Add(new PostMisconductSaving(new EntityId(Player + 1), new Money(saving)));
                // 罰は、その期の他の引き落としを済ませた後の現金で切って払う（C-31）。払う額を知るために罰なしで 1 度回し、期末の現金の範囲で命令にする
                penaltyDue = Misconduct.PenaltyDue(s);
                penaltyPaid = 0;
                if (penaltyDue > 0)
                {
                    TickResult dry = Tick.Run(s, commands);
                    penaltyPaid = GovernanceMath.Min(penaltyDue, GovernanceMath.Max(0, dry.Next.Cash[Player].Raw));
                    if (penaltyPaid > 0) commands.Add(new PayMisconductPenalty(new EntityId(Player + 1), new Money(penaltyPaid)));
                    result = penaltyPaid > 0 ? Tick.Run(s, commands) : dry;
                }
                else result = Tick.Run(s, commands);
                var rejectedNow = new HashSet<int>();
                foreach (Rejection r in result.Rejected) rejectedNow.Add(r.CommandIndex);
                bool dropped = false;
                foreach (PlanItem item in plan.Items)
                {
                    if (!item.Executes || !item.CommandIndexes.Exists(rejectedNow.Contains)) continue;
                    item.Executes = false;
                    item.Reason = ReasonRejectedByTick;
                    dropped = true;
                }

                if (!dropped) break;
            }

            WorldState next = result.Next;
            GovernanceState g = next.Governance;
            foreach (PlanItem item in plan.Items)
            {
                ProposalState p = g.Proposals.Find(x => x.Id == item.Proposal.Id)!;
                int reason = item.Reason;
                if (reason == ReasonNone)
                {
                    p.Status = ProposalStatus.Executed;
                    OrganizationStep.ApplyExecuted(next, p);
                    HiddenError.OnExecuted(p, s.Tick);
                }
                else
                {
                    p.Status = ProposalStatus.Returned;
                    p.ReturnReasonCardId = reason;
                }

                g.Reservations.RemoveAll(x => x.ProposalId == p.Id);
                int ds = DecisionStateIndex(g, p);
                g.Decisions.Add(new DecisionHistory
                {
                    ProposalId = p.Id, Version = p.Version, FinalStatus = p.Status, DeciderOfficerId = p.DeciderOfficerId,
                    AuthorityAmount = p.Forecast.AuthorityAmount, AuthorityRuleId = ds < 0 ? 0 : g.DecisionStates[ds].AppliedRuleId,
                    ReasonTemplateId = reason, Tick = s.Tick, ExecutionResult = reason,
                });
            }

            g.Normalize();
            int headcount = (int)Awards.Headcount(g);
            OrganizationStep.Run(next);
            Misconduct.AfterPenalty(next, penaltyDue, penaltyPaid, s.Tick.Value);
            var lawEvents = new EventBuffer();
            Misconduct.Step(next, lawEvents);
            AnnualReview.Step(next);
            Misconduct.AfterReview(next);
            Awards.Step(next, headcount);
            HiddenError.Step(next);
            RegimeWait.Settle(next);
            if (openPeriod) OpenPeriod(next);
            if (lawEvents.Items.Count == 0) return result;
            var allEvents = new List<GameEvent>(result.Events);
            allEvents.AddRange(lawEvents.Items);
            return result with { Events = allEvents };
        }

        public static bool IsQuarterBlocked(WorldState s) => s.FiscalPlan.Dismissed || s.FiscalPlan.MotionPending;

        // 解職議案の採決。ResolveBoard と同じく Tick を進めない。渡された世界に対して行い、議案が無い・2 回目の呼び出しは世界を変えず失敗を返す。
        public static DismissalResult ResolveDismissal(WorldState s) => DismissalVote.Resolve(s);

        // 取締役会待ち（資金繰り防衛の借入・国債）を解く。true は承認済みに戻す（実行は次の RunQuarter）、false は差し戻す。
        // 対象でない稟議・無い案件・2 回目の呼び出しは世界を変えず失敗を返す。Tick は進めない。
        public static DecisionOutcome ResolveBoard(WorldState s, int proposalId, bool approved)
        {
            GovernanceState g = s.Governance;
            ProposalState? p = g.Proposals.Find(x => x.Id == proposalId);
            if (p == null) return DecisionOutcome.NotFound;
            int ds = DecisionStateIndex(g, p);
            if (ds < 0 || g.DecisionStates[ds].Kind != ProposalDecisionKind.WaitingBoard || p.Status != ProposalStatus.Approved) return DecisionOutcome.InvalidStatus;
            ProposalDecisionState state = g.DecisionStates[ds];
            if (approved)
            {
                state.Kind = ProposalDecisionKind.Approved;
                // 借入・国債売却の CurrentQuarterSpend は入る現金（core #9）。予約に積むと使える額が借入額だけ減る。
                // 出る現金は社長の承認の時点で予約済み（ProposalPresidentDecision.Approve）。その前に承認した保存の世界のために、無いときだけ足す（予約が無いと実行の期に予算超過で黙って落ちる・review.md P2-1）
                if (!IsInflow(p) && !g.Reservations.Exists(x => x.ProposalId == p.Id))
                    g.Reservations.Add(new BudgetReservation { ProposalId = p.Id, Cash = p.Forecast.CurrentQuarterSpend });
            }
            else
            {
                state.Kind = ProposalDecisionKind.Returned;
                p.Status = ProposalStatus.Returned;
                p.ReturnReasonCardId = ReasonBoardRejected;
                g.Reservations.RemoveAll(x => x.ProposalId == p.Id);
                g.Decisions.Add(new DecisionHistory
                {
                    ProposalId = p.Id, Version = p.Version, FinalStatus = ProposalStatus.Returned, DeciderOfficerId = p.DeciderOfficerId,
                    AuthorityAmount = p.Forecast.AuthorityAmount, AuthorityRuleId = state.AppliedRuleId, ReasonTemplateId = ReasonBoardRejected,
                    Tick = s.Tick, ExecutionResult = ReasonBoardRejected,
                });
            }

            g.DecisionStates[ds] = state;
            g.Normalize();
            return DecisionOutcome.Ok;
        }

        // 借入・国債売却の稟議（入る現金）。予約しない。返済（28 型）は出る現金
        public static bool IsInflow(ProposalState p) =>
            p.Kind != ProposalKind.LoanRepayment && p.Actions.Exists(x => x.CommandId == GovernanceConstants.CommandIdDrawOrRepayLoan || x.CommandId == GovernanceConstants.CommandIdTradeGovBond);

        private static int DecisionStateIndex(GovernanceState g, ProposalState p)
        {
            return g.DecisionStates.FindIndex(x => x.ProposalId == p.Id && x.Version == p.Version);
        }

        // 同じ料金（地域×区分）を変える他の稟議（基本設計 97-ringi-design 389-395「異値は互いを競合稟議として表示。後勝ち禁止」）。
        // approved=true は実行待ちの承認済み（BuildPlan が後の方を ReasonConflict で落とす相手）、false は未決の最新版
        public static List<ProposalState> PriceRivals(WorldState s, ProposalState p, bool approved)
        {
            var list = new List<ProposalState>();
            var cells = PriceCells(p);
            if (cells.Count == 0) return list;
            GovernanceState g = s.Governance;
            foreach (ProposalState x in g.Proposals)
            {
                // 変更稟議と、それが置き換える親（承認済み）は競合でない（承認で親が置き換えられる・AmendmentProposals.AfterApprove）
                if (x.SeriesId == p.SeriesId || x.Id == p.ParentProposalId || p.Id == x.ParentProposalId || !PriceCells(x).Exists(cells.Contains)) continue;
                int ds = DecisionStateIndex(g, x);
                bool waiting = x.Status == ProposalStatus.Approved && ds >= 0 && g.DecisionStates[ds].Kind == ProposalDecisionKind.Approved;
                bool open = ds < 0 && (x.Status == ProposalStatus.Drafted || x.Status == ProposalStatus.Consulted || x.Status == ProposalStatus.WaitingPresident || x.Status == ProposalStatus.WaitingDelegated || x.Status == ProposalStatus.WaitingReDecision)
                    && !g.Proposals.Exists(y => y.SeriesId == x.SeriesId && y.Version > x.Version);
                if (approved ? waiting : open) list.Add(x);
            }
            return list;
        }

        private static List<long> PriceCells(ProposalState p)
        {
            var cells = new List<long>();
            foreach (ProposalAction a in p.Actions)
                if (a.CommandId == GovernanceConstants.CommandIdSetPlanPrice) cells.Add(a.Target0 * 16L + a.Target1);
            return cells;
        }

        // 承認の順（決裁の期・案件 ID）に、同時承認の規則 (a)(b)(c) を当てて実行する稟議と命令を決める。
        private static Plan BuildPlan(WorldState s)
        {
            GovernanceState g = s.Governance;
            var approved = new List<ProposalState>();
            foreach (ProposalState p in g.Proposals)
            {
                int ds = DecisionStateIndex(g, p);
                if (p.Status == ProposalStatus.Approved && ds >= 0 && g.DecisionStates[ds].Kind == ProposalDecisionKind.Approved) approved.Add(p);
            }

            // 22 型（制度対応・法定の義務）は同時承認の中で先に設備の枠を取る（規則 CS-3。後ろに回ると先に承認した任意の設備が枠を使い、義務が予算超過で戻った）
            approved.Sort((a, b) => (a.Kind == ProposalKind.RegulatoryCompliance) != (b.Kind == ProposalKind.RegulatoryCompliance) ? (a.Kind == ProposalKind.RegulatoryCompliance ? -1 : 1)
                : a.DecidedTick.Value != b.DecidedTick.Value ? a.DecidedTick.Value.CompareTo(b.DecidedTick.Value) : a.Id.CompareTo(b.Id));
            var plan = new Plan();
            EntityId me = new EntityId(Player + 1);
            long capexCap = Tick.CapexCap(s, me).Raw;
            long capexTotal = 0;
            var usedPrices = new HashSet<long>();
            // (d) 入札を実行する期は、入札を払えなくする設備を実行しない（core-proposal-generator.md の同時承認の規則）。22 型だけで割るときは入札を実行しない
            BidGuard bid = BidGuard.Of(s, approved);
            // (e) 立ち上げ期（CS-1 は現金と借入枠の和）の外は、22 型以外の設備で現金を安全の線（更新料の取り置きを含む）の下へ落とさない。
            // CapexCap は営業 CF の 2 倍だけで現金を見ず、借入枠が尽きた期に承認した設備で現金が負になり倒産した（k101・seed 5・23・25 m）
            bool cashGuard = !Economy.FoundingStart.InLaunchGrace(s);
            long cashBase = CashOutsidePlan(s, approved);
            int bidOk = -1;   // 入札が払えるか（-1 未定）。22 型は並べ替えで先頭に来るので、最初の 22 型以外の稟議で、実際に実行した 22 型の額で決める
            foreach (ProposalState p in approved)
            {
                var item = new PlanItem { Proposal = p };
                plan.Items.Add(item);
                // 部長の増員は命令を持たない（効きは実行の後の OfficerPromotion.ApplyExecuted・給与は RunQuarter が毎期払う）。中途の課長採用の命令は採用費の 1 本だけ（給与は同じく毎期）
                List<ICommand>? commands = p.Kind == ProposalKind.Promotion ? new List<ICommand>() : p.Kind == ProposalKind.ExternalHire ? ExternalHire.FeeCommands(p) : null;
                if (AmendmentProposals.IsNoOp(p))
                {
                    item.Executes = true;
                    continue;
                }

                if (!StarterTemplates.IsMechanicallyValid(s, p) || (commands == null && !CommandBundleExecutor.TryBuild(p, out commands)))
                {
                    item.Reason = ReasonNotExecutable;
                    continue;
                }

                long capex = 0;
                List<long> cells = PriceCells(p);
                foreach (ProposalAction a in p.Actions)
                    if (a.CommandId == GovernanceConstants.CommandIdPlaceCapex) capex += a.Amount.Raw;

                if (capex > 0 && capexTotal + capex > capexCap)
                {
                    item.Reason = ReasonBudgetExceeded;
                    continue;
                }

                if (bid.Active && p.Kind != ProposalKind.RegulatoryCompliance && bidOk < 0) bidOk = bid.Payable(s, capexTotal) ? 1 : 0;
                if (bid.Active && p.Id == bid.ProposalId && bidOk == 0)
                {
                    item.Reason = ReasonBidUnfunded;
                    continue;
                }
                if (bid.Active && p.Id != bid.ProposalId && bidOk == 1 && capex > 0 && p.Kind != ProposalKind.RegulatoryCompliance && !bid.Payable(s, capexTotal + capex))
                {
                    item.Reason = ReasonKeptCashForBid;
                    continue;
                }

                if (cashGuard && capex > 0 && p.Kind != ProposalKind.RegulatoryCompliance
                    && cashBase - StarterTemplates.DueWithin(s, 3, capexTotal + capex, true) - StarterTemplates.SafetyLine(s) < 0)
                {
                    item.Reason = ReasonBudgetExceeded;
                    continue;
                }

                if (cells.Exists(usedPrices.Contains))
                {
                    item.Reason = ReasonConflict;
                    continue;
                }

                capexTotal += capex;
                foreach (long c in cells) usedPrices.Add(c);
                for (int i = 0; i < commands!.Count; i++)
                {
                    if (commands[i] is SetAdBudget)
                    {
                        item.HasAd = true;
                        item.AdDelta += p.Actions[i].RateBp - p.Actions[i].Quantity;
                    }
                    else
                    {
                        item.Body.Add(commands[i]);
                    }
                }

                item.Executes = true;
            }

            Assemble(s, plan);
            return plan;
        }

        // 同時承認の規則 (d) の材料。払える現金は、この期に実行する設備を同じ期の設備として数え直し、この期に実行しない稟議の予約だけを引いた現金で数える
        private readonly struct BidGuard
        {
            public readonly bool Active;
            public readonly int ProposalId;
            public readonly long Amount;
            private readonly long _base;

            private BidGuard(int proposalId, long amount, long baseCash)
            {
                Active = true; ProposalId = proposalId; Amount = amount; _base = baseCash;
            }

            public bool Payable(WorldState s, long capexThisTick) =>
                _base - StarterTemplates.DueWithin(s, 2, capexThisTick, true) - StarterTemplates.SafetyLine(s) >= Amount;

            public static BidGuard Of(WorldState s, List<ProposalState> approved)
            {
                int id = -1;
                long amount = 0;
                foreach (ProposalState p in approved)
                    foreach (ProposalAction a in p.Actions)
                        if (a.CommandId == GovernanceConstants.CommandIdSubmitBid && id < 0) { id = p.Id; amount = a.Amount.Raw; }
                if (id < 0) return default;
                return new BidGuard(id, amount, CashOutsidePlan(s, approved));
            }
        }

        // 現金 − この期の承認に入っていない稟議の予約。実行する稟議の予約は外す（設備は同じ期の設備として数え直す。設備以外の予約は広告などの営業費用の見込みで、営業 CF と二重になり入札を落とした・gate-f23a）
        private static long CashOutsidePlan(WorldState s, List<ProposalState> approved)
        {
            long reserved = 0;
            foreach (BudgetReservation r in s.Governance.Reservations)
                if (!approved.Exists(p => p.Id == r.ProposalId)) reserved += r.Cash.Raw;
            return s.Cash[Player].Raw - reserved;
        }

        // 実行する稟議の命令を並べ、各稟議が持つ命令の番号を振り直す。広告は実行する稟議の差を足して 1 本にする
        private static void Assemble(WorldState s, Plan plan)
        {
            plan.Commands.Clear();
            plan.AdCommandIndex = -1;
            int index = 0;
            long adDelta = 0;
            bool anyAd = false;
            foreach (PlanItem item in plan.Items)
            {
                item.CommandIndexes.Clear();
                if (!item.Executes) continue;
                foreach (ICommand c in item.Body)
                {
                    item.CommandIndexes.Add(index++);
                    plan.Commands.Add(c);
                }

                if (item.HasAd) { anyAd = true; adDelta += item.AdDelta; }
            }

            if (!anyAd) return;
            long merged = GovernanceMath.Max(0L, GovernanceMath.Min(GameConstants.AdBudgetMaxBps, s.AdBudget[Player].Raw + adDelta));
            plan.AdCommandIndex = index;
            plan.Commands.Add(new SetAdBudget(new EntityId(Player + 1), merged));
            foreach (PlanItem item in plan.Items) if (item.Executes && item.HasAd) item.CommandIndexes.Add(index);
        }
    }
}
