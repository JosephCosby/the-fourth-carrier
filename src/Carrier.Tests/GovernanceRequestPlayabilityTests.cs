using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Persistence;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    // 稟議の頼みが「打つ手」になる（gp-request・20261210-a2d1a51a）: 断りで詰まらず、品質・広告・返済を頼める
    public class GovernanceRequestPlayabilityTests
    {
        private const int Player = 0;

        private static WorldState Opened(int seed, int quarters)
        {
            WorldState s = EstablishedStart.CreateFromSeed(seed);
            for (int t = 0; t < 4; t++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            GovernanceFlow.OpenPeriod(s);
            for (int q = 0; q < quarters; q++)
            {
                s = GovernanceFlow.RunQuarter(s, Array.Empty<ICommand>(), openPeriod: false).Next;
                GovernanceFlow.OpenPeriod(s);
            }
            return s;
        }

        private static void ClearDesk(WorldState s)
        {
            foreach (ProposalState open in s.Governance.Proposals)
                if (open.Status != ProposalStatus.Executed) open.Status = ProposalStatus.Rejected;
        }

        private static PresidentRequest Req(PresidentRequestKind kind, int region = 0, int scale = 100) =>
            new PresidentRequest { Kind = kind, RegionId = region, ScalePct = scale };

        // 5 件目: 設備の増強を頼むと、机に同じ稟議があるだけで「もうあります」と断られた
        [Fact]
        public void Duplicate_IsNotRefused_TheOpenProposalIsBroughtToThePresident()
        {
            WorldState s = Opened(3, 3);
            ClearDesk(s);
            GovernanceFlow.RequestProposal(s, Req(PresidentRequestKind.Congestion), false, out int first);
            ProposalState open = s.Governance.Proposals.Find(x => x.Id == first)!;
            open.PresidentRequested = false;
            int count = s.Governance.Proposals.Count;
            PresidentRequestCheck r = GovernanceFlow.RequestProposal(s, Req(PresidentRequestKind.Congestion), true, out int id);
            Assert.Equal(PresidentRequestCheck.Promoted, r);
            Assert.Equal(first, id);
            Assert.True(s.Governance.Proposals.Find(x => x.Id == id)!.PresidentRequested);
            Assert.Equal(count, s.Governance.Proposals.Count);
            Assert.Empty(s.Governance.PendingRequests);
        }

        // 2 件目: 被覆が 100% でも（地下・屋内の圏外が残る）設備の増強へ回す
        [Fact]
        public void Coverage_AtFullCoverage_FallsBackToQuality_NotNeededIsGone()
        {
            WorldState s = Opened(2, 3);
            ClearDesk(s);
            for (int m = 0; m < Dim.Markets; m++) s.Cov[WorldState.IdxCM(Player, m)] = new Fx(Fx.OneRaw);
            PresidentRequestCheck r = GovernanceFlow.RequestProposal(s, Req(PresidentRequestKind.Coverage, 1), false, out int id);
            Assert.Equal(PresidentRequestCheck.Ready, r);
            Assert.Equal(ProposalKind.CongestionRelief, s.Governance.Proposals.Find(x => x.Id == id)!.Kind);
        }

        // 設備の増強は、既存の設備があっても・広告が低くても頼める
        [Fact]
        public void Quality_IsAskableWithLowAdBudget()
        {
            WorldState s = Opened(2, 3);
            ClearDesk(s);
            s.AdBudget[Player] = Money.Zero;
            PresidentRequestCheck r = GovernanceFlow.RequestProposal(s, Req(PresidentRequestKind.Quality, 1), false, out int id);
            Assert.Equal(PresidentRequestCheck.Ready, r);
            ProposalState p = s.Governance.Proposals.Find(x => x.Id == id)!;
            Assert.Equal(ProposalKind.CongestionRelief, p.Kind);
            Assert.True(p.PresidentRequested);
            Assert.True(CommandBundleExecutor.TryBuild(p, out List<ICommand>? commands));
            Assert.True(Tick.Run(s, commands!).Rejected.Count == 0);
        }

        // 断りが残るときは次の手を返す（画面が文にする）
        [Fact]
        public void Refusals_NameTheNextMove()
        {
            WorldState s = Opened(2, 3);
            ClearDesk(s);
            s.Cash[Player] = Money.Zero;
            Assert.Equal(RequestNextMove.Borrow, ProposalGenerator.NextMoveAfterRefusal(s, Req(PresidentRequestKind.Quality, 1), PresidentRequestCheck.CannotBuild));
            Assert.Equal(RequestNextMove.None, ProposalGenerator.NextMoveAfterRefusal(s, Req(PresidentRequestKind.Quality, 1), PresidentRequestCheck.Ready));
        }

        private const PresidentRequestKind AskAd = PresidentRequestKind.AdIncrease, AskRepay = PresidentRequestKind.LoanRepayment;
        private const ProposalKind AdKind = ProposalKind.AdIncrease, RepayKind = ProposalKind.LoanRepayment;

        // 期首の起案で作業点を使い切った部署に 1 件分を足す（頼みが Busy にならないように）
        private static void GiveWork(WorldState s, DepartmentKind kind)
        {
            int d = s.Governance.Departments.FindIndex(x => x.Kind == kind);
            DepartmentState dep = s.Governance.Departments[d];
            dep.ProposalWorkPoints += 1800;
            s.Governance.Departments[d] = dep;
        }

        private static void Approve(WorldState s, ProposalState p) =>
            Assert.Equal(DecisionOutcome.Ok, ProposalPresidentDecision.Decide(s, new ProposalDecisionRequest
            {
                ProposalId = p.Id, ExpectedVersion = p.Version,
                ActorEmployeeId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedOfficerId = GovernanceBootstrap.ExecutiveOfficerId,
                ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = s.Governance.RuleVersion, Requested = ProposalDecisionKind.Approved,
            }));

        // 遊び手の声「広告だけを増やす手が無い」: 広告の増額を頼むと広告 1 本の稟議ができ、承認して期を回すと広告の率だけが上がる
        [Fact]
        public void AdIncrease_IsAskable_AndApprovingRaisesTheAdBudget()
        {
            WorldState s = Opened(2, 3);
            ClearDesk(s);
            GiveWork(s, DepartmentKind.SalesPlanning);
            long ad = s.AdBudget[Player].Raw;
            PresidentRequestCheck r = GovernanceFlow.RequestProposal(s, Req(AskAd, -1, 100), false, out int id);
            Assert.Equal(PresidentRequestCheck.Ready, r);
            ProposalState p = s.Governance.Proposals.Find(x => x.Id == id)!;
            Assert.Equal(AdKind, p.Kind);
            ProposalAction a = Assert.Single(p.Actions);
            Assert.Equal(GovernanceConstants.CommandIdSetAdBudget, a.CommandId);
            Assert.Equal(ad + 33, a.RateBp);
            Assert.Equal(ad, a.Quantity);
            Approve(s, p);
            WorldState next = GovernanceFlow.RunQuarter(s, Array.Empty<ICommand>(), openPeriod: false).Next;
            Assert.Equal(ProposalStatus.Executed, next.Governance.Proposals.Find(x => x.Id == id)!.Status);
            Assert.Equal(ad + 33, next.AdBudget[Player].Raw);
        }

        // 遊び手の声「借りたお金を返せない」: 返済を頼むと返済の稟議ができ、承認して期を回すと、承認しない同じ世界より借入残高と現金が返済の額だけ減る
        [Fact]
        public void LoanRepayment_IsAskable_AndCutsDebtAndCashByTheAmount()
        {
            WorldState s = Opened(2, 3);
            ClearDesk(s);
            GiveWork(s, DepartmentKind.Finance);
            Assert.True(s.Debt[Player].Raw > 0);
            s.Undrawn[Player] = Money.Zero; // 返済は借入の枠を使わない（借入と取り違えると枠 0 で組めない）
            PresidentRequestCheck r = GovernanceFlow.RequestProposal(s, Req(AskRepay, -1), false, out int id);
            Assert.Equal(PresidentRequestCheck.Ready, r);
            ProposalState p = s.Governance.Proposals.Find(x => x.Id == id)!;
            Assert.Equal(RepayKind, p.Kind);
            ProposalAction a = Assert.Single(p.Actions);
            Assert.Equal(GovernanceConstants.CommandIdDrawOrRepayLoan, a.CommandId);
            long amount = a.Amount.Raw;
            Assert.True(amount > 0 && amount <= s.Debt[Player].Raw);
            Assert.False(GovernanceFlow.IsInflow(p));
            Assert.False(ProposalPresidentDecision.IsBoardMatter(s, p));
            // 真の見込みも返済の向き（利息が減り営業 CF が増える）
            Assert.True(ProposalEstimator.Default.EstimateOne(s, p).CashFlowDelta.Raw > 0);
            WorldState control = GovernanceFlow.RunQuarter(s.Clone(), Array.Empty<ICommand>(), openPeriod: false).Next;
            Approve(s, p);
            WorldState next = GovernanceFlow.RunQuarter(s, Array.Empty<ICommand>(), openPeriod: false).Next;
            Assert.Equal(ProposalStatus.Executed, next.Governance.Proposals.Find(x => x.Id == id)!.Status);
            Assert.Equal(control.Debt[Player].Raw - amount, next.Debt[Player].Raw);
            // 返した額の利息が減り、その分は営業 CF に戻る（利息は営業 CF で払う）
            long interestSaved = Sr.Read(next, Sr.C9_OperatingCf, 1) - Sr.Read(control, Sr.C9_OperatingCf, 1);
            Assert.True(interestSaved > 0 && interestSaved < amount / 20);
            Assert.Equal(control.Cash[Player].Raw - amount + interestSaved, next.Cash[Player].Raw);
        }

        // 返済の額は頼みの規模で安全の水準を超える分の 1/3・2/3・全部（ringi-spec §2.5）。直す前は規模に関わらず全部で、現金が安全の水準ちょうどまで減った
        [Fact]
        public void LoanRepayment_AmountFollowsTheRequestedScale()
        {
            WorldState s = Opened(2, 3);
            ClearDesk(s);
            GiveWork(s, DepartmentKind.Finance);
            // この世界は借入残高が安全の水準を超える分より大きい（全部＝超える分）
            long spare = ProposalGenerator.RepaymentAmount(s, 150).Raw;
            Assert.True(spare > 0 && spare < s.Debt[Player].Raw);
            Assert.Equal(spare / 3, ProposalGenerator.RepaymentAmount(s, 50).Raw);
            Assert.Equal(spare * 100 / 150, ProposalGenerator.RepaymentAmount(s, 100).Raw);
            GovernanceFlow.RequestProposal(s, Req(AskRepay, -1, 50), false, out int id);
            Assert.Equal(spare / 3, Assert.Single(s.Governance.Proposals.Find(x => x.Id == id)!.Actions).Amount.Raw);
        }

        // 返済の断り: 借入が無ければ NotNeeded・現金が安全の水準を上回らなければ CannotBuild。返済の断りに「借りる」を勧めない
        [Fact]
        public void LoanRepayment_Refusals()
        {
            WorldState s = Opened(2, 3);
            ClearDesk(s);
            WorldState noDebt = s.Clone();
            noDebt.Debt[Player] = Money.Zero;
            Assert.Equal(PresidentRequestCheck.NotNeeded, ProposalGenerator.CheckRequest(noDebt, Req(AskRepay, -1)));
            s.Cash[Player] = Money.Zero;
            Assert.Equal(PresidentRequestCheck.CannotBuild, ProposalGenerator.CheckRequest(s, Req(AskRepay, -1)));
            Assert.NotEqual(RequestNextMove.Borrow, ProposalGenerator.NextMoveAfterRefusal(s, Req(AskRepay, -1), PresidentRequestCheck.CannotBuild));
        }

        // 型を足す前の保存（新しい型の規程の行が無い）でも、頼んだ稟議を社長が決裁できる
        [Fact]
        public void NewKinds_WorkOnASaveWithoutTheirAuthorityRules()
        {
            WorldState s = Opened(2, 3);
            ClearDesk(s);
            GiveWork(s, DepartmentKind.SalesPlanning);
            s.Governance.AuthorityRules.RemoveAll(x => x.Kind == AdKind || x.Kind == RepayKind);
            Assert.Equal(PresidentRequestCheck.Ready, GovernanceFlow.RequestProposal(s, Req(AskAd, -1, 50), false, out int id));
            Approve(s, s.Governance.Proposals.Find(x => x.Id == id)!);
        }

        // 条件付き承認: 返済は「8 割を残す」で額が減り、広告の増額は「増やして」で増分が 1.25 倍になる
        [Fact]
        public void NewKinds_TakeConditions()
        {
            WorldState s = Opened(2, 3);
            ClearDesk(s);
            GiveWork(s, DepartmentKind.Finance);
            GiveWork(s, DepartmentKind.SalesPlanning);
            GovernanceFlow.RequestProposal(s, Req(AskRepay, -1), false, out int repayId);
            GovernanceFlow.RequestProposal(s, Req(AskAd, -1, 150), false, out int adId);
            ProposalState repay = s.Governance.Proposals.Find(x => x.Id == repayId)!, ad = s.Governance.Proposals.Find(x => x.Id == adId)!;
            ProposalRewriteResult cut = ProposalRewrite.TryRewrite(s, repay, new ConditionSelection { ProposalId = repay.Id, Version = repay.Version, ActionId = 0, TargetId = 0, Tenths = 8, Verb = (int)ConditionVerb.Keep });
            Assert.Equal(RewriteError.None, cut.Error);
            Assert.Equal(repay.Actions[0].Amount.Raw * 8 / 10, cut.Actions[0].Amount.Raw);
            long baseAd = ad.Actions[0].Quantity;
            Assert.Equal(baseAd + 50, ad.Actions[0].RateBp);
            ProposalRewriteResult up = ProposalRewrite.TryRewrite(s, ad, new ConditionSelection { ProposalId = ad.Id, Version = ad.Version, ActionId = 0, TargetId = 0, Tenths = 1, Verb = (int)ConditionVerb.Raise });
            Assert.Equal(RewriteError.None, up.Error);
            Assert.Equal(baseAd + 62, up.Actions[0].RateBp);
            // 机が読む物（差し戻しの札・増やしての段・見込みの表・期末の下見）が新しい型で落ちない
            foreach (ProposalState x in new[] { repay, ad })
            {
                var req = new ProposalDecisionRequest
                {
                    ProposalId = x.Id, ExpectedVersion = x.Version,
                    ActorEmployeeId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedOfficerId = GovernanceBootstrap.ExecutiveOfficerId,
                    ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = s.Governance.RuleVersion,
                };
                Assert.Equal(4, ProposalReturnCards.List(s, req).Count);
                ProposalRewrite.ListRaiseOptions(s, req);
                Assert.NotEmpty(ForecastReading.Rows(s, x));
            }
            Assert.Contains(ProposalReturnCards.List(s, new ProposalDecisionRequest { ProposalId = repay.Id, ExpectedVersion = repay.Version, ActorEmployeeId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedOfficerId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = s.Governance.RuleVersion }), o => o.Card == ReturnCardKind.Target && o.Error == ReturnCardError.NotApplicable);
            Approve(s, repay);
            Approve(s, ad);
            List<QuarterPreviewItem> plan = GovernanceFlow.PreviewQuarter(s).FindAll(i => i.ProposalId == repay.Id || i.ProposalId == ad.Id);
            Assert.Equal(2, plan.Count);
            Assert.All(plan, i => Assert.True(i.Executes));
        }
    }
}
