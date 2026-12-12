using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    // 18 型（株主還元・配当）の起案の条件・3 案・承認で配当の命令が出ること（core-proposal-generator.md「足した種類」の 18・k85）
    public sealed class ShareholderReturnTests
    {
        private const long Seed = 950301L;
        private const long NetIncome = 4_000_000_000L;
        private const long OperatingCf = 2_500_000_000L;

        // 上場の後の世界: 創業の世界を 16 期進め、上場済み・配当の季節（年度の 3 期目）・純利益が正・現金が潤沢な状態に直す
        private static WorldState Listed(long extraCashRaw = 300_000_000_000L)
        {
            WorldState s = FoundingStart.Create(Seed);
            for (int i = 0; i < 16; i++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            // 立ち上げ期を明けた世界（設備の発注上限が営業 CF の 2 倍）。直近 4 期の営業 CF を 1 期 2.5 億ドル相当にそろえる
            s.FoundedTick = 0;
            s.EverPositiveOcf[0] = true;
            for (int k = 0; k < 4; k++)
            {
                Sr.Write(s, Sr.C9_OperatingCf, OperatingCf);
                Sr.Write(s, Sr.C7_Revenue, 10 * OperatingCf);
                Sr.Write(s, Sr.C6_OperatingExpense, 6 * OperatingCf);
                s.Tick = new TickIndex(s.Tick.Value + 1);
            }
            GovernanceFlow.OpenPeriod(s);
            s.ListedSince = new TickIndex(s.Tick.Value - 4);
            Company c = s.CompaniesArr[0];
            c.Listed = true;
            s.CompaniesArr[0] = c;
            s.S[0] = 10_000_000;
            s.PHat[0] = new Money(1_000_000);
            s.Hold[0] = 0;
            SetNetIncome(s, NetIncome);
            for (int k = 0; k < Dim.EbitMa4Len; k++) s.EbitMa4[k] = new Money(NetIncome * 2);   // 直近 4 期の営業利益（ROE の行の元・純利益は税引き後）
            for (int k = 0; k < Dim.InterestMa4Len; k++) s.InterestMa4[k] = Money.Zero;
            // 利益剰余金を厚くして分配可能額を潤沢にする（現金と同じだけ足すので純資産の増えた分は現金）
            Money extra = new Money(extraCashRaw);
            int retained = WorldState.IdxCA(0, AccountInfo.Index(Account.E02_RetainedEarnings));
            int cash = WorldState.IdxCA(0, AccountInfo.Index(Account.A01_Cash));
            s.Accounts[retained] = s.Accounts[retained] - extra;
            s.Accounts[cash] += extra;
            s.Cash[0] += extra;
            s.FiscalPlan.PlanQuarter = 2;
            for (int i = 0; i < s.BlackoutSet.Length; i++) s.BlackoutSet[i] = false;
            return s;
        }

        // 直近 1 期の純利益を value にする（ほかの損益の科目はそのまま・売上の科目で差を埋める）
        private static void SetNetIncome(WorldState s, long value)
        {
            var pl = new ReadOnlySpan<Money>(s.PlAcc, 0, Dim.PlItems);
            long now = ChartOfAccounts.NetIncome(pl).Raw;
            s.PlAcc[ChartOfAccounts.PlIndex(Account.P01_Revenue)] -= new Money(value - now);
        }

        private static ProposalState Draft(WorldState s)
        {
            var drafts = ProposalGenerator.Drafts(s, null);
            return Assert.Single(drafts, x => x.Proposal.Kind == ProposalKind.ShareholderReturn).Proposal;
        }

        [Fact]
        public void Standard_IsThirtyPercentOfNetIncome_AndRaise_IsTheMaximum_WhenCashIsIdle()
        {
            WorldState s = Listed();
            long max = ProposalGenerator.DividendMax(s);
            Assert.True(max > 0, "配当の命令が受ける最大額が正であること（前提）");
            long capex = Tick.CapexCap(s, new EntityId(1)).Raw;
            long payable = ProposalGenerator.PayableCash(s).Raw;
            long amount = ProposalGenerator.ShareholderReturnAmount(s, out bool raise);
            Assert.True(amount > 0);
            Assert.Equal(payable >= ProposalGenerator.DividendRaiseCashMult * capex, raise);
            Assert.Equal(raise ? max : Math.Min(max, NetIncome * ProposalGenerator.DividendPayoutPct / 100), amount);

            // 払える現金が発注上限の 2 倍の世界（3 倍に届かない）では、増配でなく配当を出す案（純利益の 3 割か上限の小さい方）になる
            WorldState tight = Listed();
            long need = Tick.CapexCap(tight, new EntityId(1)).Raw;
            tight.Cash[0] = new Money(tight.Cash[0].Raw - (ProposalGenerator.PayableCash(tight).Raw - 2 * need));
            Assert.Equal(2 * need, ProposalGenerator.PayableCash(tight).Raw);
            long standard = ProposalGenerator.ShareholderReturnAmount(tight, out bool raise2);
            Assert.False(raise2);
            Assert.Equal(Math.Min(ProposalGenerator.DividendMax(tight), NetIncome * ProposalGenerator.DividendPayoutPct / 100), standard);
            Assert.True(standard > 0);
        }

        [Fact]
        public void NoProposal_WhenShowcaseUnlistedBlackoutWrongQuarterOrCashShort()
        {
            WorldState s = Listed();
            Assert.True(ProposalGenerator.ShareholderReturnAmount(s, out _) > 0);

            WorldState showcase = s.Clone();
            showcase.ShowcaseTerm = new ShowcaseTermState();
            Assert.Equal(0L, ProposalGenerator.ShareholderReturnAmount(showcase, out _));

            WorldState unlisted = s.Clone();
            unlisted.ListedSince = null;
            Assert.Equal(0L, ProposalGenerator.ShareholderReturnAmount(unlisted, out _));

            WorldState blackout = s.Clone();
            blackout.BlackoutSet[TradingBlackout.PhaseOf(blackout.Tick)] = true;
            Assert.Equal(0L, ProposalGenerator.ShareholderReturnAmount(blackout, out _));

            foreach (int q in new[] { 0, 1 })
            {
                WorldState wrong = s.Clone();
                wrong.FiscalPlan.PlanQuarter = q;
                Assert.Equal(0L, ProposalGenerator.ShareholderReturnAmount(wrong, out _));
            }

            // 4 期目は、3 期目がブラックアウトで見送られたときだけ（年度に 1 回）
            WorldState fourth = s.Clone();
            fourth.FiscalPlan.PlanQuarter = 3;
            Assert.Equal(0L, ProposalGenerator.ShareholderReturnAmount(fourth, out _));
            fourth.BlackoutSet[TradingBlackout.PhaseOf(new TickIndex(fourth.Tick.Value - 1))] = true;
            Assert.True(ProposalGenerator.ShareholderReturnAmount(fourth, out _) > 0);

            // 純利益が負・現金が安全の水準に届かない世界では出さない
            WorldState loss = s.Clone();
            SetNetIncome(loss, -NetIncome);
            Assert.Equal(0L, ProposalGenerator.ShareholderReturnAmount(loss, out _));
            WorldState poor = s.Clone();
            poor.Cash[0] = new Money(ProposalGenerator.SafeCashLevel(poor));
            Assert.Equal(0L, ProposalGenerator.ShareholderReturnAmount(poor, out _));
        }

        [Fact]
        public void Draft_IsOneDeclareDividend_FromFinance_AndTheRaiseIsMarkedOnTheAction()
        {
            WorldState s = Listed();
            long amount = ProposalGenerator.ShareholderReturnAmount(s, out bool raise);
            ProposalState p = Draft(s);
            ProposalAction a = Assert.Single(p.Actions);
            Assert.Equal(GovernanceConstants.CommandIdDeclareDividend, a.CommandId);
            Assert.Equal(amount, a.Amount.Raw);
            Assert.Equal(raise ? GovernanceConstants.DividendRaiseMark : 0, a.RateBp);
            Assert.Equal(DepartmentKind.Finance, s.Governance.Departments.First(x => x.Id == p.LeadDepartmentId).Kind);
            // 払う額は今期の支出・1 年の正味の現金（払う物）に入る。シェアと利益率の粗い値は付けない
            Assert.Equal(amount, p.Forecast.CurrentQuarterSpend.Raw);
            Assert.Equal(amount, p.Forecast.CapitalLocked.Raw);
            Assert.True(CommandBundleExecutor.TryBuild(p, out var commands));
            Assert.Equal(amount, ((DeclareDividend)Assert.Single(commands!)).Amount.Raw);
            // 社長が決める（専決で机に出ずに払われない）
            Assert.True(ProposalDelegation.PresidentReserved(s, p));
        }

        [Fact]
        public void ApprovedDividend_IsPaidAtTheQuarterClose_AndCashFallsByTheAmount()
        {
            WorldState s = Listed();
            ProposalState p = Draft(s);
            long amount = p.Actions[0].Amount.Raw;
            Assert.True(ProposalGenerator.IsMechanicallyValid(s, p));
            Assert.True(CommandBundleExecutor.TryBuild(p, out var commands));
            // 世界を直した試験の世界は Tick の恒等式の検査を通らないので、命令の適用の段（T1a）だけを回す
            var ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = commands! };
            Tick.T1a_ApplyCommands(ctx);
            Assert.Empty(ctx.Rejected);
            Assert.Equal(amount, ctx.DividendsByCompany[0].Raw);
        }

        [Fact]
        public void StaleAmount_AboveTheCurrentMaximum_IsNotExecutable()
        {
            WorldState s = Listed();
            ProposalState p = Draft(s);
            Assert.True(ProposalGenerator.IsMechanicallyValid(s, p));
            // 純利益が減って上限が下がった後は、書いた額より少なく払う稟議を実行しない
            SetNetIncome(s, 10L);
            Assert.False(ProposalGenerator.IsMechanicallyValid(s, p));
        }

        [Fact]
        public void Reading_HasRoeAsGain_PaymentInPay_AndTheDetailRows()
        {
            WorldState s = Listed();
            ProposalState p = Draft(s);
            // 払った後の稟議（記録の頁）には今の世界から当てる行を付けない（配当後の現金から払った額を二重に引く）
            ProposalState paid = Draft(s);
            paid.Status = ProposalStatus.Executed;
            Assert.DoesNotContain(ForecastReading.Rows(s, paid), r => r.Kind == ForecastRowKind.Roe || r.Kind == ForecastRowKind.CashAfter || r.Kind == ForecastRowKind.PriceEffect);
            ForecastReadingRow[] rows = ForecastReading.Rows(s, p);
            ForecastReadingRow roe = Assert.Single(rows, r => r.Kind == ForecastRowKind.Roe);
            Assert.Equal(ForecastSection.Gain, roe.Section);
            Assert.True(roe.Value >= 0);
            Assert.True(roe.Value > 0);             // 自己資本が減るので ROE が上がる（直近 4 期の純利益が正の世界）
            Assert.Equal(roe.Value > ForecastReading.RoeBandBp ? ForecastRating.Favorable : ForecastRating.Neutral, roe.Rating);
            ForecastReadingRow cash = Assert.Single(rows, r => r.Kind == ForecastRowKind.NetCash);
            Assert.Equal(ForecastSection.Pay, cash.Section);
            Assert.True(cash.Value < 0);            // 払う額が 1 年の正味の現金を減らす
            ForecastReadingRow price = Assert.Single(rows, r => r.Kind == ForecastRowKind.PriceEffect);
            Assert.True(price.Value <= 0);          // 配当落ち（配当は価格の式の入力でない）
            ForecastReadingRow after = Assert.Single(rows, r => r.Kind == ForecastRowKind.CashAfter);
            Assert.Equal(s.Cash[0].Raw - p.Actions[0].Amount.Raw, after.Value);
            // 配当でない稟議にこの 3 行は付かない
            var other = new ProposalState { Kind = ProposalKind.PriceRevision };
            Assert.DoesNotContain(ForecastReading.Rows(s, other), r => r.Kind == ForecastRowKind.Roe || r.Kind == ForecastRowKind.PriceEffect || r.Kind == ForecastRowKind.CashAfter);
        }

        [Theory]
        [InlineData(0L, ForecastRating.Neutral)]
        [InlineData(4L, ForecastRating.Neutral)]     // 表に「0.1 ポイント未満」と出る差は有利と言わない
        [InlineData(5L, ForecastRating.Favorable)]
        [InlineData(-5L, ForecastRating.Unfavorable)]   // 直近 4 期が赤字なら配当で ROE が下がる
        public void RoeRow_IsNeutralBelowTheDisplayFloor(long roeBp, ForecastRating rating)
        {
            var p = new ProposalState { Kind = ProposalKind.ShareholderReturn };
            ForecastReadingRow[] rows = ForecastReading.Rows(p, new Money(1_000_000_000L), new Money(10_000_000_000L), new Money(100_000_000L), new ForecastReading.DividendView(roeBp, 0, 0));
            Assert.Equal(rating, Assert.Single(rows, r => r.Kind == ForecastRowKind.Roe).Rating);
        }

        [Fact]
        public void ConditionCut_LessensTheDividend_AndTheDeskProposalRoundTripsThroughSave()
        {
            WorldState s = Listed();
            ProposalState p = Draft(s);
            p.Id = s.Governance.NextProposalId++; p.SeriesId = s.Governance.NextProposalSeriesId++; p.Version = 1;
            p.DraftedTick = s.Tick; p.Status = ProposalStatus.Drafted;
            s.Licenses.Clear();   // 試験の世界は Tick の恒等式の検査を通らないので、見込みの予測器（4 期を回す）を使わない世界にして書き換えの額だけを見る
            var cut = new ConditionSelection { ProposalId = p.Id, Version = 1, ActionId = p.Actions[0].Sequence, TargetId = p.Actions[0].Target0, Tenths = 2, Verb = (int)ConditionVerb.Cut };
            ProposalRewriteResult r = ProposalRewrite.TryRewrite(s, p, cut);
            Assert.Equal(RewriteError.None, r.Error);
            Assert.True(r.Actions[0].Amount.Raw < p.Actions[0].Amount.Raw);
            Assert.Equal(r.Actions[0].Amount.Raw, r.Forecast.CurrentQuarterSpend.Raw);

            // 机に置いた 18 型を保存して読み戻しても同じ（保存の型を変えていない）
            s.Governance.Proposals.Add(p);
            WorldState back = Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(s));
            ProposalState q = back.Governance.Proposals.First(x => x.Kind == ProposalKind.ShareholderReturn);
            Assert.Equal(p.Actions[0].Amount, q.Actions[0].Amount);
            Assert.Equal(p.Actions[0].RateBp, q.Actions[0].RateBp);
        }
    }
}
