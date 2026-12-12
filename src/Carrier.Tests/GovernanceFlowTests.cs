using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    public class GovernanceFlowTests
    {
        private static ProposalState First(WorldState s, ProposalKind kind)
        {
            return s.Governance.Proposals.Find(p => p.Kind == kind)!;
        }

        // 値下げ系は得点の順で机に出ないことがある（PL 裁定 answer-v2 の B）。机の稟議 target の束を、この期の値下げの候補の束に差し替える
        // 期末に実行される稟議の広告の差の和（専決で承認された稟議の広告も入る・全社の広告は 1 本にまとめる）
        private static long ExpectedAd(WorldState s)
        {
            long e = s.AdBudget[0].Raw;
            foreach (QuarterPreviewItem item in GovernanceFlow.PreviewQuarter(s))
            {
                if (!item.Executes) continue;
                foreach (ProposalAction a in s.Governance.Proposals.Find(x => x.Id == item.ProposalId)!.Actions)
                    if (a.CommandId == 4) e += a.RateBp - a.Quantity;
            }
            return Math.Max(0, Math.Min(e, 10000));
        }

        private static void UsePriceBundle(WorldState s, ProposalState target)
        {
            ScoredDraft d = ProposalGenerator.Drafts(s, null).Find(x => x.Proposal.Kind == ProposalKind.LowPriceService || x.Proposal.Kind == ProposalKind.CompetitorCounter);
            Assert.NotNull(d.Proposal);
            target.Actions = new List<ProposalAction>(d.Proposal.Actions);
            target.Forecast = d.Proposal.Forecast;
        }

        // 資金繰り防衛(Kind 15)を社長決裁で承認して WaitingBoard にした世界。
        private static WorldState WithBoardWait(out ProposalState p)
        {
            WorldState s = GovernanceScenario.Start(4, false);
            // 安全資金（営業費用 × GovernanceConstants.SafeCashQuarters）の半分に置き、資金繰り防衛を出させる
            GovernanceScenario.SetCashByRepaying(s, Carrier.Core.Politics.AuctionBidding.CashOpexPerTick(s, 0).Raw * GovernanceConstants.SafeCashQuarters / 2);
            GovernanceFlow.OpenPeriod(s);
            ProposalState q = First(s, ProposalKind.LiquidityDefense);
            Assert.NotNull(q);
            Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, q, ProposalDecisionKind.Approved));
            Assert.Equal(ProposalStatus.Approved, q.Status);
            Assert.Equal(ProposalDecisionKind.WaitingBoard, s.Governance.DecisionStates.Find(x => x.ProposalId == q.Id).Kind);
            p = q;
            return s;
        }

        // 総資産の 1% を超える設備投資・借入・国債処分は社長の決裁の後に取締役会の議案になる（ProposalPresidentDecision.IsBoardMatter）。
        // 実行の仕組みを見る試験は、取締役会で承認して実行できる状態にしてから回す
        private static void BoardApprovesIfWaiting(WorldState s, ProposalState p)
        {
            if (s.Governance.DecisionStates.Exists(x => x.ProposalId == p.Id && x.Version == p.Version && x.Kind == ProposalDecisionKind.WaitingBoard))
                Assert.Equal(DecisionOutcome.Ok, GovernanceFlow.ResolveBoard(s, p.Id, true));
        }

        private static long Liquidity(WorldState s)
        {
            return s.Cash[0].Raw + s.Undrawn[0].Raw;
        }

        [Fact]
        public void ApprovedProposal_BecomesCommands_AndIsExecuted_RejectedAndOpenOnesAreNot()
        {
            WorldState s = GovernanceScenario.Start(1);
            List<ProposalState> open = GovernanceScenario.Open(s);
            Assert.True(open.Count >= 3);
            ProposalState approved = open[0];
            ProposalState rejected = open[1];
            GovernanceScenario.Decide(s, approved, ProposalDecisionKind.Approved);
            BoardApprovesIfWaiting(s, approved);
            GovernanceScenario.Decide(s, rejected, ProposalDecisionKind.Rejected);
            byte[] before = Serializer.ToCanonicalBytes(s);
            TickResult r = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            Assert.Equal(before, Serializer.ToCanonicalBytes(s));
            Assert.Empty(r.Rejected);
            GovernanceState g = r.Next.Governance;
            Assert.Equal(ProposalStatus.Executed, g.Proposals.Find(p => p.Id == approved.Id)!.Status);
            Assert.Equal(ProposalStatus.Rejected, g.Proposals.Find(p => p.Id == rejected.Id)!.Status);
            Assert.Equal(ProposalStatus.Consulted, g.Proposals.Find(p => p.Id == open[2].Id)!.Status); // 起案の直後に合議を済ませる（GovernanceFlow.ConsultDrafted）ので、決めていない稟議は合議済みのまま
            // 実行した期の予約は消える。残ってよいのは次の期の初めに専決者が承認した稟議の予約だけ
            Assert.All(g.Reservations, x => Assert.Equal(r.Next.Tick.Value, g.Proposals.Find(p => p.Id == x.ProposalId)!.DecidedTick.Value));
            Assert.Equal(s.Tick.Value + 1, r.Next.Tick.Value);
            Assert.Contains(g.Decisions, d => d.ProposalId == approved.Id && d.FinalStatus == ProposalStatus.Executed);
            // 次の期の稟議が同じ応答で出ている。
            Assert.NotEmpty(GovernanceScenario.NewThisPeriod(r.Next));
        }

        [Fact]
        public void ApprovedPriceAndAd_ReachTheWorld()
        {
            WorldState s = GovernanceScenario.Start(2);
            ProposalState p = GovernanceScenario.Open(s)[0];
            UsePriceBundle(s, p);
            GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
            ProposalAction price = p.Actions.Find(a => a.CommandId == 3);
            ProposalAction ad = p.Actions.Find(a => a.CommandId == 4);
            long expectedAd = ExpectedAd(s);
            TickResult r = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            Assert.Empty(r.Rejected);
            Assert.True(r.Next.P[WorldState.IdxCMS(0, price.Target0, price.Target1)].Raw <= price.Amount.Raw * 11 / 10);
            Assert.Equal(expectedAd, r.Next.AdBudget[0].Raw);
        }

        [Fact]
        public void SimultaneousApproval_PreviewMatchesRun_AndBlockedOnesAreReturnedWithReason()
        {
            // 設備の案 2 件とほかの案 2 件が同じ期に並ぶ最初の種と期（決裁せずに期を進めると未決の案が積もる・起案の数は種で変わる）。ほかの 2 件は値下げの束に差し替えて価格の案にする
            WorldState s = null!;
            List<ProposalState> open = null!;
            // 設備の案は価格の行を持たない物（解約防止などの束は値下げも持ち、価格の案と同じ枠で競合して前提が崩れる）
            static bool CapexOnly(ProposalState p) => p.Actions.Exists(x => x.CommandId == 1) && !p.Actions.Exists(x => x.CommandId == 3);
            bool Ready() { var capex = open.FindAll(CapexOnly); return capex.Count >= 2 && open.Count >= 4; }
            for (int seed = 3; seed < 30; seed++)
            {
                s = GovernanceScenario.Start(seed, open: false);
                // 専決（既定の限度）が設備の案を先に通すと設備の枠を食い、ここで並べる 4 件の結果が変わるので、起案の前に止める
                GovernanceState g = s.Governance;
                g.DelegationChiefPct = g.DelegationDirectorPct = g.DelegationExecutivePct = 0;
                g.PendingChiefPct = g.PendingDirectorPct = g.PendingExecutivePct = -1;
                GovernanceFlow.OpenPeriod(s);
                open = GovernanceScenario.Open(s);
                for (int q = 0; q < 4 && !Ready(); q++)
                {
                    s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
                    open = GovernanceScenario.Open(s);
                }
                if (Ready()) break;
            }
            Assert.True(Ready(), "価格の案 2 件と設備の案 2 件が並ぶ期が見つからない");
            ProposalState c = open.FindAll(CapexOnly)[0];
            ProposalState d = open.FindAll(CapexOnly)[1];
            ProposalState a = open.Find(p => p != c && p != d)!;
            ProposalState b = open.Find(p => p != c && p != d && p != a)!;
            UsePriceBundle(s, a);
            UsePriceBundle(s, b);
            // (c) 同じ (市場, セグメント) の価格を変える 2 案: 同じ価格の行をもう 1 件の案へ移す。
            ProposalAction pa = a.Actions.Find(x => x.CommandId == 3);
            int idx = b.Actions.FindIndex(x => x.CommandId == 3);
            ProposalAction pb = b.Actions[idx];
            pb.Target0 = pa.Target0; pb.Target1 = pa.Target1;
            b.Actions[idx] = pb;
            Assert.Contains(GovernanceFlow.PriceRivals(s, b, false), x => x.Id == a.Id);
            // (a) 設備: 1 件で CapexCap の 60% になる 2 案。
            long cap = Tick.CapexCap(s, new EntityId(1)).Raw;
            foreach (ProposalState p in new[] { c, d })
            {
                int i = p.Actions.FindIndex(x => x.CommandId == 1);
                ProposalAction x = p.Actions[i];
                x.Amount = new Money(cap * 6 / 10);
                p.Actions[i] = x;
            }
            foreach (ProposalState p in new[] { a, c, d }) Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved));
            // 社長は同じ料金の承認済みがある案を承認できない（design-gap P2-7）
            Assert.Equal(DecisionOutcome.HardViolation, GovernanceScenario.Decide(s, b, ProposalDecisionKind.Approved));
            Assert.Equal(ProposalDecisionService.PriceConflictReason, ProposalDecisionService.NotExecutableReason(s, b));
            // 実行の段の先勝ち（専決が通した場合の残りの守り）: a の料金の行を一時ずらして b を承認させ、戻して重ねる
            var kept = new List<ProposalAction>(a.Actions);
            for (int i = 0; i < a.Actions.Count; i++)
            {
                ProposalAction moved = a.Actions[i];
                moved.Target1 += 100;
                a.Actions[i] = moved;
            }
            Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, b, ProposalDecisionKind.Approved));
            a.Actions = kept;
            foreach (ProposalState p in new[] { a, b, c, d }) BoardApprovesIfWaiting(s, p);

            List<QuarterPreviewItem> preview = GovernanceFlow.PreviewQuarter(s);
            Assert.Equal(4, preview.Count);
            Assert.True(preview.Find(x => x.ProposalId == a.Id).Executes);
            QuarterPreviewItem pv = preview.Find(x => x.ProposalId == b.Id);
            Assert.False(pv.Executes);
            Assert.Equal(GovernanceFlow.ReasonConflict, pv.Reason);
            Assert.False(preview.Find(x => x.ProposalId == d.Id).Executes);
            Assert.Equal(GovernanceFlow.ReasonBudgetExceeded, preview.Find(x => x.ProposalId == d.Id).Reason);

            TickResult r = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            foreach (QuarterPreviewItem item in preview)
            {
                ProposalState after = r.Next.Governance.Proposals.Find(p => p.Id == item.ProposalId)!;
                Assert.Equal(item.Executes ? ProposalStatus.Executed : ProposalStatus.Returned, after.Status);
                if (!item.Executes) Assert.Equal(item.Reason, after.ReturnReasonCardId);
            }
        }

        [Fact]
        public void ApprovedCapex_MovesTheWorldInTheForecastDirection()
        {
            WorldState s = GovernanceScenario.Start(12);
            // 合議で差し戻された稟議（隠れた誤りの発見など）は社長が決裁できないので、合議を終えた稟議を選ぶ
            ProposalState p = s.Governance.Proposals.Find(x => x.Kind == ProposalKind.OutOfCoverageExpansion && x.Status == ProposalStatus.Consulted)!;
            Assert.NotNull(p);
            ProposalForecast truth = ProposalEstimator.Default.EstimateOne(s, p);
            Assert.True(truth.QualityDelta > 0 && truth.ShareDeltaBp > 0);
            GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
            BoardApprovesIfWaiting(s, p);
            WorldState idle = Carrier.Core.TickPipeline.Tick.Run(s, GovernanceScenario.NoCommands).Next;
            TickResult r = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            Assert.Empty(r.Rejected);
            Assert.True(r.Next.CapexOrders.Count > idle.CapexOrders.Count);
            Assert.True(r.Next.AdBudget[0].Raw > idle.AdBudget[0].Raw);
        }

        [Fact]
        public void AdBudgets_AreMergedAsSumOfDeltas()
        {
            WorldState s = GovernanceScenario.Start(5);
            List<ProposalState> withAd = GovernanceScenario.Open(s).FindAll(p => p.Actions.Exists(x => x.CommandId == 4));
            Assert.True(withAd.Count >= 2);
            long expected = s.AdBudget[0].Raw;
            for (int i = 0; i < 2; i++)
            {
                ProposalAction ad = withAd[i].Actions.Find(x => x.CommandId == 4);
                expected += ad.RateBp - ad.Quantity;
                GovernanceScenario.Decide(s, withAd[i], ProposalDecisionKind.Approved);
            }
            WorldState before = s;
            TickResult r = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            // 組合せ不良の悪案は広告の設定を 0 にすることがあり、差の和が負になると 0 で止まる
            Assert.Equal(ExpectedAd(before), r.Next.AdBudget[0].Raw);
        }

        [Fact]
        public void SaveAndLoadBeforeRunQuarter_GivesTheSameResult()
        {
            WorldState s = GovernanceScenario.Start(6);
            GovernanceScenario.DecideAlternately(s);
            WorldState loaded = Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(s));
            Assert.Equal(Serializer.ToCanonicalBytes(s), Serializer.ToCanonicalBytes(loaded));
            TickResult direct = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            TickResult viaSave = GovernanceFlow.RunQuarter(loaded, GovernanceScenario.NoCommands);
            Assert.Equal(Serializer.ToCanonicalBytes(direct.Next), Serializer.ToCanonicalBytes(viaSave.Next));
            // 後の世界も保存して読み戻せ、全 Kind の提案・予測の値が残る。
            WorldState back = Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(direct.Next));
            Assert.Equal(Serializer.ToCanonicalBytes(direct.Next), Serializer.ToCanonicalBytes(back));
            Assert.Equal(direct.Next.Governance.Proposals.Count, back.Governance.Proposals.Count);
            for (int i = 0; i < back.Governance.Proposals.Count; i++)
            {
                Assert.Equal(direct.Next.Governance.Proposals[i].Forecast, back.Governance.Proposals[i].Forecast);
                Assert.Equal(direct.Next.Governance.Proposals[i].Kind, back.Governance.Proposals[i].Kind);
            }
        }

        [Fact]
        public void RunQuarter_ThatThrows_LeavesTheWorldUnchanged()
        {
            WorldState s = GovernanceScenario.Start(7);
            GovernanceScenario.DecideAlternately(s);
            byte[] before = Serializer.ToCanonicalBytes(s);
            Assert.ThrowsAny<Exception>(() => GovernanceFlow.RunQuarter(s, new ICommand[] { null! }));
            Assert.Equal(before, Serializer.ToCanonicalBytes(s));
        }

        [Fact]
        public void ConditionalApproval_RecomputesForecastFromTheNewBundle()
        {
            WorldState s = GovernanceScenario.Start(8);
            ProposalState p = GovernanceScenario.Open(s).Find(x => x.Actions.Exists(a => a.CommandId == 1))!;
            ProposalAction capex = p.Actions.Find(a => a.CommandId == 1);
            ProposalForecast original = p.Forecast;
            ProposalDecisionService.CompleteConsultations(s, p.Id, Money.Zero, false);
            byte[] before = Serializer.ToCanonicalBytes(s);
            var request = new ProposalDecisionRequest
            {
                ProposalId = p.Id, ExpectedVersion = p.Version, ActorEmployeeId = GovernanceBootstrap.ExecutiveOfficerId,
                ExpectedOfficerId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = s.Governance.RuleVersion,
            };
            var card = new ConditionSelection { ProposalId = p.Id, Version = p.Version, ActionId = capex.Sequence, TargetId = capex.Target0, Tenths = 5, Verb = (int)ConditionVerb.Keep };
            ProposalRewriteResult preview = ProposalDecisionService.PreviewCondition(s, request, card);
            Assert.Equal(RewriteError.None, preview.Error);
            Assert.Equal(before, Serializer.ToCanonicalBytes(s));
            Assert.True(preview.Forecast.CurrentQuarterSpend.Raw < original.CurrentQuarterSpend.Raw);
            Assert.NotEqual(original.FixedCostDelta, preview.Forecast.FixedCostDelta);
            Assert.Equal(original.Width, preview.Forecast.Width);
            ProposalRewriteResult commit = ProposalDecisionService.CommitCondition(s, request, card);
            Assert.Equal(RewriteError.None, commit.Error);
            Assert.Equal(preview.Forecast, commit.Forecast);
        }

        // 条件の候補（ListConditions）: 設備の稟議に 1 件以上あり、読むだけで世界を変えず、候補はどれも確定できる
        [Fact]
        public void ConditionalApproval_ListConditionsArePureAndCommittable()
        {
            WorldState s = GovernanceScenario.Start(8);
            ProposalState p = GovernanceScenario.Open(s).Find(x => x.Actions.Exists(a => a.CommandId == 1))!;
            ProposalDecisionService.CompleteConsultations(s, p.Id, Money.Zero, false);
            var request = new ProposalDecisionRequest
            {
                ProposalId = p.Id, ExpectedVersion = p.Version, ActorEmployeeId = GovernanceBootstrap.ExecutiveOfficerId,
                ExpectedOfficerId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = s.Governance.RuleVersion,
            };
            byte[] before = Serializer.ToCanonicalBytes(s);
            var options = ProposalRewrite.ListConditions(s, request);
            Assert.Equal(before, Serializer.ToCanonicalBytes(s));
            Assert.NotEmpty(options);
            Assert.Contains(options, o => o.Selection.Verb == (int)ConditionVerb.Cut);
            ProposalRewriteResult commit = ProposalDecisionService.CommitCondition(s, request, options[0].Selection);
            Assert.Equal(RewriteError.None, commit.Error);
            Assert.Equal(ProposalStatus.ReviseAfterCondition, s.Governance.Proposals.Find(x => x.Id == commit.NewProposalId)!.Status);
        }

        // RunQuarter(openPeriod: false) は次の期の起案をしない。後から OpenPeriod を呼ぶと、続けて呼んだときと同じ稟議が出る（会議の札を書いてから起案する画面の流れ）
        [Fact]
        public void RunQuarter_WithoutOpenPeriod_DefersDraftingToOpenPeriod()
        {
            WorldState s = GovernanceScenario.Start(8);
            WorldState together = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            WorldState later = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands, openPeriod: false).Next;
            Assert.DoesNotContain(later.Governance.Proposals, p => p.DraftedTick.Value == later.Tick.Value);
            GovernanceFlow.OpenPeriod(later);
            Assert.Equal(Serializer.ToCanonicalBytes(together), Serializer.ToCanonicalBytes(later));
        }

        // ── 取締役会待ち ──────────────────────────────────────────────

        [Fact]
        public void ResolveBoard_a_WaitingBoardIsNotExecutedAndIsCarriedOver()
        {
            WorldState s = WithBoardWait(out ProposalState p);
            TickResult r = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            ProposalState after = r.Next.Governance.Proposals.Find(x => x.Id == p.Id)!;
            Assert.Equal(ProposalStatus.Approved, after.Status);
            Assert.Equal(ProposalDecisionKind.WaitingBoard, r.Next.Governance.DecisionStates.Find(x => x.ProposalId == p.Id).Kind);
            Assert.Empty(GovernanceFlow.PreviewQuarter(s));
            // 借入も国債売却も Tick.Run の命令に入っていない（現金余力は何もしない場合と同じ）。
            WorldState idle = Tick.Run(s, GovernanceScenario.NoCommands).Next;
            Assert.Equal(Liquidity(idle), Liquidity(r.Next));
        }

        [Fact]
        public void ResolveBoard_b_Approve_ExecutesInNextRunQuarter_AndRaisesLiquidity()
        {
            WorldState s = WithBoardWait(out ProposalState p);
            WorldState idle = Tick.Run(s, GovernanceScenario.NoCommands).Next;
            Assert.Equal(DecisionOutcome.Ok, GovernanceFlow.ResolveBoard(s, p.Id, true));
            Assert.Equal(ProposalStatus.Approved, p.Status);
            TickResult r = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            Assert.Empty(r.Rejected);
            Assert.Equal(ProposalStatus.Executed, r.Next.Governance.Proposals.Find(x => x.Id == p.Id)!.Status);
            Assert.True(Liquidity(r.Next) > Liquidity(idle) || r.Next.Debt[0].Raw > idle.Debt[0].Raw);
            Assert.True(r.Next.Cash[0].Raw > idle.Cash[0].Raw);
        }

        // 借入・国債売却は現金が入る案件。予約（これから払う額）に積むと使える額が借入額だけ減って帯が嘘になる（fix3-loan）。
        [Fact]
        public void ResolveBoard_e_Approve_DoesNotReserveCash()
        {
            WorldState s = WithBoardWait(out ProposalState p);
            Assert.Equal(DecisionOutcome.Ok, GovernanceFlow.ResolveBoard(s, p.Id, true));
            Assert.DoesNotContain(s.Governance.Reservations, x => x.ProposalId == p.Id);
        }

        // 出る現金の取締役会事項（設備投資など）は社長の承認の時点で予約し、可決で二重に積まず、否決で取り消す（人の答え 20261202-6f5d532c）
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ResolveBoard_f_OutflowBoardMatter_ReservedAtApproval(bool pass)
        {
            WorldState s = GovernanceScenario.Start(4, false);
            GovernanceFlow.OpenPeriod(s);
            ProposalState? q = s.Governance.Proposals.Find(x =>
                (x.Status == ProposalStatus.Drafted || x.Status == ProposalStatus.Consulted || x.Status == ProposalStatus.WaitingPresident)
                && ProposalPresidentDecision.IsBoardMatter(s, x) && !GovernanceFlow.IsInflow(x) && x.Forecast.CurrentQuarterSpend.Raw > 0);
            Assert.NotNull(q);
            Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, q!, ProposalDecisionKind.Approved));
            Assert.Equal(ProposalDecisionKind.WaitingBoard, s.Governance.DecisionStates.Find(x => x.ProposalId == q!.Id).Kind);
            Assert.Single(s.Governance.Reservations, x => x.ProposalId == q!.Id && x.Cash.Raw == q.Forecast.CurrentQuarterSpend.Raw);
            Assert.Equal(DecisionOutcome.Ok, GovernanceFlow.ResolveBoard(s, q!.Id, pass));
            if (pass) Assert.Single(s.Governance.Reservations, x => x.ProposalId == q.Id);
            else Assert.DoesNotContain(s.Governance.Reservations, x => x.ProposalId == q.Id);
        }

        [Fact]
        public void ResolveBoard_c_Reject_ReturnsAndReleasesReservation_NoCommands()
        {
            WorldState s = WithBoardWait(out ProposalState p);
            Assert.Equal(DecisionOutcome.Ok, GovernanceFlow.ResolveBoard(s, p.Id, false));
            Assert.Equal(ProposalStatus.Returned, p.Status);
            Assert.Equal(GovernanceFlow.ReasonBoardRejected, p.ReturnReasonCardId);
            Assert.DoesNotContain(s.Governance.Reservations, x => x.ProposalId == p.Id);
            Assert.Empty(GovernanceFlow.PreviewQuarter(s));
            WorldState idle = Tick.Run(s, GovernanceScenario.NoCommands).Next;
            TickResult r = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            Assert.Equal(Liquidity(idle), Liquidity(r.Next));
        }

        // 取締役会の採決（BoardVote）: 5 人・3 票で可決。読むだけでは世界を変えず、同じ世界から同じ票が出る。Resolve は票どおりに解く
        [Fact]
        public void BoardVote_TallyIsPureAndResolveFollowsTheVote()
        {
            WorldState s = WithBoardWait(out ProposalState p);
            byte[] before = Serializer.ToCanonicalBytes(s);
            BoardVoteResult a = BoardVote.Tally(s, p.Id);
            BoardVoteResult b = BoardVote.Tally(s, p.Id);
            Assert.Equal(before, Serializer.ToCanonicalBytes(s));
            Assert.Equal(DecisionOutcome.Ok, a.Outcome);
            Assert.Equal(BoardVote.Attendees, a.Yes + a.No);
            Assert.Equal(a.Votes, b.Votes);
            Assert.True(a.Votes[0]);
            Assert.Equal(a.Yes >= BoardVote.YesNeeded, a.Passed);
            BoardVoteResult r = BoardVote.Resolve(s, p.Id);
            Assert.Equal(DecisionOutcome.Ok, r.Outcome);
            Assert.Equal(a.Passed ? ProposalStatus.Approved : ProposalStatus.Returned, p.Status);
            Assert.Equal(DecisionOutcome.InvalidStatus, BoardVote.Tally(s, p.Id).Outcome);
        }

        // 会議の議題に載った声は人事総務部が拾う確率が 25 上がり（上限 95）、起案した後は議題から外れる（ringi-spec §11.1）
        [Fact]
        public void AgendaVoice_RaisesPickChance_AndIsClearedAfterDrafting()
        {
            WorldState s = GovernanceScenario.Start(1);
            GovernanceState g = s.Governance;
            var voice = new EmployeeVoice { Id = 900, DepartmentId = g.Departments[1].Id, RegionId = -1, Kind = VoiceKind.Overwork, Strength = 50, TextTemplateId = 1 };
            int off = ProposalGenerator.PickChance(g, voice, false);
            int on = ProposalGenerator.PickChance(g, voice, true);
            Assert.True(off > 0);
            Assert.Equal(Math.Min(95, off + 25), on);
            voice.Strength = 10;
            Assert.Equal(0, ProposalGenerator.PickChance(g, voice, true));
            g.Meeting.AgendaVoiceIds.Add(1);
            GovernanceFlow.OpenPeriod(s);
            Assert.Empty(s.Governance.Meeting.AgendaVoiceIds);
        }

        // 稟議の議案は信任が低くても全員賛成で可決する（ユーザーの答え 20261126-ad80e397）
        [Fact]
        public void BoardVote_ProposalsAlwaysPass_EvenWithLowTrust()
        {
            WorldState s = WithBoardWait(out ProposalState p);
            s.FiscalPlan.PlanInitialized = true;
            for (int d = 0; d < FiscalPlanState.Directors; d++) s.FiscalPlan.DirectorTrust[d] = Fx.FromInt(30);
            BoardVoteResult r = BoardVote.Tally(s, p.Id);
            Assert.True(r.Passed);
            Assert.Equal(BoardVote.Attendees, r.Yes);
        }

        [Fact]
        public void ResolveBoard_d_InvalidTargets_FailWithoutChangingTheWorld()
        {
            WorldState s = WithBoardWait(out ProposalState p);
            ProposalState other = GovernanceScenario.Open(s).Find(x => x.Kind != ProposalKind.LiquidityDefense)!;
            byte[] before = Serializer.ToCanonicalBytes(s);
            Assert.NotEqual(DecisionOutcome.Ok, GovernanceFlow.ResolveBoard(s, other.Id, true));
            Assert.Equal(DecisionOutcome.NotFound, GovernanceFlow.ResolveBoard(s, 99999, true));
            Assert.Equal(before, Serializer.ToCanonicalBytes(s));
            Assert.Equal(DecisionOutcome.Ok, GovernanceFlow.ResolveBoard(s, p.Id, true));
            byte[] after = Serializer.ToCanonicalBytes(s);
            Assert.NotEqual(DecisionOutcome.Ok, GovernanceFlow.ResolveBoard(s, p.Id, true));
            Assert.NotEqual(DecisionOutcome.Ok, GovernanceFlow.ResolveBoard(s, p.Id, false));
            Assert.Equal(after, Serializer.ToCanonicalBytes(s));
        }

        [Fact]
        public void ResolveBoard_e_SaveAndLoadBetweenResolveAndRun_IsTransparent()
        {
            WorldState s = WithBoardWait(out ProposalState p);
            Assert.Equal(DecisionOutcome.Ok, GovernanceFlow.ResolveBoard(s, p.Id, true));
            WorldState loaded = Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(s));
            TickResult direct = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            TickResult viaSave = GovernanceFlow.RunQuarter(loaded, GovernanceScenario.NoCommands);
            Assert.Equal(Serializer.ToCanonicalBytes(direct.Next), Serializer.ToCanonicalBytes(viaSave.Next));
        }

        [Fact]
        public void ResolveBoard_f_DoesNotAdvanceTheTick()
        {
            WorldState s = WithBoardWait(out ProposalState p);
            int tick = s.Tick.Value;
            GovernanceFlow.ResolveBoard(s, p.Id, true);
            Assert.Equal(tick, s.Tick.Value);
            WorldState t = WithBoardWait(out ProposalState q);
            tick = t.Tick.Value;
            GovernanceFlow.ResolveBoard(t, q.Id, false);
            Assert.Equal(tick, t.Tick.Value);
        }
    }
}
