using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>PlaceCapex の拒否のうち、制裁第 4 段（新規敷設停止）によるものは専用の理由コード。免許が無い拒否と区別される。</summary>
    public sealed class CapexDeploymentHaltedReasonCodeTests
    {
        private static ReasonCode[] RejectReasons(WorldState s, int gen = 0)
        {
            EntityId player = s.CompaniesArr[0].Id;
            var cmds = new ICommand[] { new PlaceCapex(player, 0, gen, new Money(1_000_000_000L)) };
            return Tick.Run(s, cmds).Rejected.Select(r => r.Reason).ToArray();
        }

        private static int PlayerLicense(WorldState s)
            => s.Licenses.FindIndex(l => l.Holder == s.CompaniesArr[0].Id && l.Status == LicenseStatus.Active);

        [Fact]
        public void PlaceCapex_AtSanctionStep4_IsRejectedWithCapexDeploymentHalted()
        {
            WorldState s = EstablishedStart.Create(950301, 4_921_000, new Money(560_346_696_127L));
            int i = PlayerLicense(s);
            Assert.True(i >= 0);
            License lic = s.Licenses[i];
            Assert.Equal(0, lic.Gen);
            Assert.DoesNotContain(ReasonCode.NoLicenseForGeneration, RejectReasons(s.Clone()));
            Assert.DoesNotContain(ReasonCode.CapexDeploymentHalted, RejectReasons(s.Clone()));

            lic.CurrentSanctionStep = DeploymentHalt.HaltedStep;
            lic.SanctionStep = DeploymentHalt.HaltedStep;
            lic.Violations = DeploymentHalt.HaltedStep; lic.ViolationsAtStep4Entry = DeploymentHalt.HaltedStep;
            lic.SanctionEnteredTick = s.Tick;
            s.Licenses[i] = lic;
            Assert.Equal(new[] { ReasonCode.CapexDeploymentHalted }, RejectReasons(s));
        }

        [Fact]
        public void PlaceCapex_WithoutActiveLicense_IsStillRejectedWithNoLicenseForGeneration()
        {
            WorldState s = EstablishedStart.Create(950301, 4_921_000, new Money(560_346_696_127L));
            int i = PlayerLicense(s);
            Assert.NotEqual(3, s.Licenses[i].Gen);
            Assert.Equal(new[] { ReasonCode.NoLicenseForGeneration }, RejectReasons(s, gen: 3));
        }

        // 理由コードは名前で Loc の鍵になり、数値は保存に使われない（Persistence は参照しない）が、既存の番号は動かさない。
        [Theory]
        [InlineData(ReasonCode.None, 0)]
        [InlineData(ReasonCode.NoLicenseForGeneration, 1)]
        [InlineData(ReasonCode.CapexCapExceeded, 2)]
        [InlineData(ReasonCode.BidDeploymentHalted, 18)]
        [InlineData(ReasonCode.AdBudgetOutOfRange, 20)]
        [InlineData(ReasonCode.PriceAboveRegulatedCap, 36)]
        [InlineData(ReasonCode.UsoWithdrawalBlocked, 37)]
        [InlineData(ReasonCode.IpoPoolTooThin, 85)]
        [InlineData(ReasonCode.NotImplemented, 90)]
        [InlineData(ReasonCode.CapexDeploymentHalted, 91)]
        public void ReasonCodeNumbers_AreFixed(ReasonCode code, int value) => Assert.Equal(value, (int)code);
    }
}
