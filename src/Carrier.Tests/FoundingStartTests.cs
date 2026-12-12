using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Persistence;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    // 創業からの始まり（docs/core/founding-start.md・20261208-0bdcbdf0）
    public sealed class FoundingStartTests
    {
        private const long Seed = 950301L;

        // 立ち上げ期の締め: 期 p は t(3+p) に始まり t(4+p) に締まる。閉じた期の始まりの時刻で見るので期 16 の締めまで含む（founding-start.md の立ち上げ期）
        [Fact]
        public void LaunchGrace_ClosedQuarter_IncludesTheCloseOfPeriod16()
        {
            WorldState s = FoundingStart.Create(Seed);
            for (int p = 1; p <= 17; p++)
            {
                s.Tick = new TickIndex(s.FoundedTick + FoundingStart.PlayStartTick + p);   // 期 p の締めの後の時刻
                Assert.Equal(p <= 16, FoundingStart.ClosedQuarterInLaunchGrace(s));
            }
        }

        // 創業から始めた会社の基準給与は単価（加入者 0 の間も 0 にならない・founding-start.md の基準給与）
        [Fact]
        public void StaffPay_IsTheWagePerHead_EvenWithNoSubscribers()
        {
            WorldState s = FoundingStart.Create(Seed);
            Assert.True(LaborModel.WagePerHead(s).Raw > 0);
            Assert.Equal(LaborModel.WagePerHead(s).Raw, OfficerPromotion.StaffPayPerQuarter(s));
        }

        // 創業から始めた会社の人件費は 在籍 × 単価 を下回らない（加入者 0 でも 2,000 人に給与を払う・founding-start.md の人件費の下限）。IPO 直前の始まりは今のまま
        [Fact]
        public void Payroll_HasTheStaffFloor_OnlyForFoundingWorlds()
        {
            WorldState s = FoundingStart.Create(Seed);
            long staff = 0;
            foreach (DepartmentState d in s.Governance.Departments) staff += d.EmployeeCount;
            Assert.True(staff >= 2000, "前提: 部署の下限 2,000 人（" + staff + "）");
            Assert.Equal(0L, LaborModel.PersonnelForPlayer(s).Raw);
            Assert.Equal(LaborModel.WagePerHead(s).Raw * staff, LaborModel.PayrollPlayer(s).Raw);
            Assert.True(Carrier.Core.Politics.AuctionBidding.CashOpexPerTick(s, 0).Raw >= LaborModel.PayrollPlayer(s).Raw, "入札の安全の線の営業費用も下限の人件費を数える");

            WorldState e = EstablishedStart.CreateFromSeed(Seed);
            Assert.Equal(LaborModel.PersonnelForPlayer(e).Raw, LaborModel.PayrollPlayer(e).Raw);
        }

        private static long Subs(WorldState s, int c)
        {
            long t = 0;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    t += s.SubN[WorldState.IdxCMS(c, m, g)];
            return t;
        }

        [Fact]
        public void Start_HasCapitalOrganizationAndNoNetwork()
        {
            WorldState s = FoundingStart.Create(Seed);
            WorldState established = EstablishedStart.CreateFromSeed(Seed);

            Assert.Equal(s.Tick.Value, s.FoundedTick);
            Assert.Equal(-1, established.FoundedTick);
            Assert.Equal(0, Subs(s, 0));
            Assert.Equal(FoundingStart.FoundingCapital, s.Cash[0].Raw);
            Assert.Equal(s.Cash[0].Raw, s.Accounts[WorldState.IdxCA(0, Carrier.Core.Ledger.AccountInfo.Index(Carrier.Core.Ledger.Account.A01_Cash))].Raw);
            Assert.Equal(GovernanceMode.Ringi, s.GovernanceMode);
            Assert.Equal(established.Governance.Officers.Count, s.Governance.Officers.Count);
            // 網の無い会社でも部署の定員は下限の社員数から数える（1 人ずつにならない）
            Assert.All(s.Governance.Departments, d => Assert.Equal(GovernanceBootstrap.TargetHeadcount(s, d.Kind), d.EmployeeCount));
            Assert.True(s.Governance.Departments.Sum(d => d.EmployeeCount) > GovernanceBootstrap.MinOrganizationEmployees / 2);
        }

        [Fact]
        public void FourTicks_NoViolations_CfEqualsCashDelta()
        {
            WorldState s = FoundingStart.Create(Seed);
            for (int q = 1; q <= 4; q++)
            {
                VerifyResult? captured = null;
                long cashBefore = s.Cash[0].Raw;
                var ctx = new TickCtx
                {
                    S = s.Clone(),
                    Buf = new Carrier.Core.Ledger.LedgerBuffer(),
                    Ev = new EventBuffer(),
                    Commands = Array.Empty<Carrier.Core.Commands.ICommand>(),
                    VerificationHook = c => captured = Verify.Run(c),
                };
                Tick.RunOn(ctx);
                s = ctx.S;
                Assert.NotNull(captured);
                Assert.True(captured!.Ok, "tick " + q + " violations: " + string.Join(",", captured.Violations.Select(v => v.Id)));
                Money cf = s.CfAcc[0 * Dim.CfSections + CfSectionId.Operating]
                         + s.CfAcc[0 * Dim.CfSections + CfSectionId.Investing]
                         + s.CfAcc[0 * Dim.CfSections + CfSectionId.Financing];
                Assert.Equal(s.Cash[0].Raw - cashBefore, cf.Raw);
            }
        }

        [Fact]
        public void LaunchGrace_CoversTheFirstYears_AndOnlyFoundingWorlds()
        {
            WorldState s = FoundingStart.Create(Seed);
            WorldState established = EstablishedStart.CreateFromSeed(Seed);
            int graceTicks = FoundingStart.LaunchGraceYears * (int)EconParams.TicksPerYear;

            Assert.True(FoundingStart.InLaunchGrace(s));
            s.Tick = new TickIndex(s.FoundedTick + graceTicks - 1);
            Assert.True(FoundingStart.InLaunchGrace(s));
            s.Tick = new TickIndex(s.FoundedTick + graceTicks);
            Assert.False(FoundingStart.InLaunchGrace(s));
            Assert.Equal(0, FoundingStart.YearsAfterGrace(s, 9));
            s.Tick = new TickIndex(s.FoundedTick + graceTicks + 2 * (int)EconParams.TicksPerYear);
            Assert.Equal(2, FoundingStart.YearsAfterGrace(s, 9));
            Assert.Equal(1, FoundingStart.YearsAfterGrace(s, 1));

            Assert.False(FoundingStart.InLaunchGrace(established));
            Assert.Equal(5, FoundingStart.YearsAfterGrace(established, 5));
        }

        [Fact]
        public void FirstPeriod_DraftsNetworkProposals_AndNoChurnPrevention()
        {
            WorldState s = FoundingStart.Create(Seed);
            ShortTerm.PrepareShowcase(s);
            for (int t = 0; t < 4; t++) s = Tick.Run(s, Array.Empty<Carrier.Core.Commands.ICommand>()).Next;
            GovernanceFlow.OpenPeriod(s);

            Assert.NotEmpty(s.Governance.Proposals);
            Assert.Contains(s.Governance.Proposals, p => p.Kind == ProposalKind.OutOfCoverageExpansion || p.Kind == ProposalKind.CoreRegionAcquisition);
            Assert.DoesNotContain(s.Governance.Proposals, p => p.Kind == ProposalKind.ChurnPrevention);
            // 1 件の案が 1 期に使う額は現金の半分に届かない（立ち上げ期の目安・founding-start.md「立ち上げ期の案の大きさ」）
            Assert.All(s.Governance.Proposals, p => Assert.True(p.Forecast.CurrentQuarterSpend.Raw < s.Cash[0].Raw / 2, p.Kind + " " + p.Forecast.CurrentQuarterSpend.Raw));
        }

        [Fact]
        public void FoundedTick_RoundTrips_AndIsNotWrittenForEstablishedStarts()
        {
            WorldState s = FoundingStart.Create(Seed);
            WorldState back = Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(s));
            Assert.Equal(s.FoundedTick, back.FoundedTick);

            WorldState established = EstablishedStart.CreateFromSeed(Seed);
            Assert.DoesNotContain(Serializer.ToFieldSegments(established), x => x.Id == 148);
            Assert.Equal(-1, Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(established)).FoundedTick);
        }
    }
}
