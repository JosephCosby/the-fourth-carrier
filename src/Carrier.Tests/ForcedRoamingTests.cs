using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>LIC-10c: 免許を全部失った会社は他社網へのローミングで営業し、割高な料金を払う（判断 20261118-f8916e94 の 3C）。</summary>
    public sealed class ForcedRoamingTests
    {
        private static (WorldState s, int c) WorldWithLicensedAi()
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            s = Tick.Run(s, Array.Empty<ICommand>()).Next;   // EverHeldLicense は期の処理で立つ
            for (int c = 1; c < Dim.Companies; c++)
                if (s.CompaniesArr[c].Active && Concentration.HoldsActiveLicense(s, s.CompaniesArr[c].Id)
                    && BusinessEconomy.SubscriberTotal(s, c) > 0)
                    return (s, c);
            throw new InvalidOperationException("免許と加入者を持つ AI がいない（前提）");
        }

        /// <summary>会社 c の Active 免許をすべて満了扱いにする（Expire と同じく保有者を外す）。</summary>
        private static void StripLicenses(WorldState s, int c)
        {
            EntityId id = s.CompaniesArr[c].Id;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Holder != id || l.Status != LicenseStatus.Active) continue;
                l.Status = LicenseStatus.Expired;
                l.Holder = EntityId.None;
                s.Licenses[i] = l;
            }
        }

        [Fact]
        public void Roamer_GetsHostQualityTimes85_FromTheLicensedRivalWithTheHighestCoverage()
        {
            (WorldState s, int c) = WorldWithLicensedAi();
            Assert.False(ForcedRoaming.IsRoaming(s, c));
            StripLicenses(s, c);
            Assert.True(ForcedRoaming.IsRoaming(s, c));

            for (int m = 0; m < Dim.Markets; m++)
            {
                int oracle = -1; long best = -1;
                for (int j = 0; j < Dim.Companies; j++)
                {
                    if (j == c || !s.CompaniesArr[j].Active || !Concentration.HoldsActiveLicense(s, s.CompaniesArr[j].Id)) continue;
                    long cov = s.Cov[WorldState.IdxCM(j, m)].Raw;
                    if (cov > best) { best = cov; oracle = j; }
                }
                Assert.Equal(oracle, ForcedRoaming.Host(s, c, m));
                Assert.True(oracle >= 0);
                long hostQ = QualityIndex.QualityFraction(s, oracle, m).Raw;
                Assert.Equal(hostQ * 8_500 / 10_000, QualityIndex.QualityFraction(s, c, m).Raw);
            }
        }

        [Fact]
        public void NoLicensedRival_QualityIsZero()
        {
            (WorldState s, int c) = WorldWithLicensedAi();
            for (int j = 0; j < Dim.Companies; j++) StripLicenses(s, j);
            for (int m = 0; m < Dim.Markets; m++)
            {
                Assert.Equal(-1, ForcedRoaming.Host(s, c, m));
                Assert.Equal(Fx.Zero, QualityIndex.QualityFraction(s, c, m));
            }
        }

        [Fact]
        public void RegainingALicense_RestoresTheOwnNetwork()
        {
            (WorldState s, int c) = WorldWithLicensedAi();
            Fx[] before = Enumerable.Range(0, Dim.Markets).Select(m => QualityIndex.QualityFraction(s, c, m)).ToArray();
            int idx = Enumerable.Range(0, s.Licenses.Count).First(i => s.Licenses[i].Holder == s.CompaniesArr[c].Id && s.Licenses[i].Status == LicenseStatus.Active);
            StripLicenses(s, c);
            License l = s.Licenses[idx];
            l.Status = LicenseStatus.Active; l.Holder = s.CompaniesArr[c].Id;
            s.Licenses[idx] = l;

            Assert.False(ForcedRoaming.IsRoaming(s, c));
            for (int m = 0; m < Dim.Markets; m++) Assert.Equal(before[m], QualityIndex.QualityFraction(s, c, m));
        }

        [Fact]
        public void Fee_IsHalfTheReferencePricePerSubscriber_AndRaisesTheVariableCostFloor()
        {
            (WorldState s, int c) = WorldWithLicensedAi();
            Assert.Equal(Money.Zero, ForcedRoaming.Fee(s, c));
            Assert.True(BusinessEconomy.TryVariableCostFloor(s, c, out Money floorOwn));
            StripLicenses(s, c);

            long pRef = SubscriberChoice.ReferencePrice(s).Raw;
            long perSub = (pRef * 5_000 + 9_999) / 10_000;
            long n = BusinessEconomy.SubscriberTotal(s, c);
            Assert.Equal(new Money(perSub * n), ForcedRoaming.Fee(s, c));

            long den = 10_000 - BusinessEconomy.UsoRateBp(s) - s.AdBudget[c].Raw;
            Assert.True(BusinessEconomy.TryVariableCostFloor(s, c, out Money floorRoam));
            Assert.Equal(floorOwn.Raw + (perSub * 10_000 + den - 1) / den, floorRoam.Raw);
        }

        [Fact]
        public void RoamingAi_OrdersNoEquipment()
        {
            (WorldState s, int c) = WorldWithLicensedAi();
            StripLicenses(s, c);
            s.Cash[c] = new Money(1_000_000_000_000_000L);
            int before = s.CapexOrders.Count(o => o.Company == s.CompaniesArr[c].Id);
            var ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            AiEquipmentInvestment.Apply(ctx);
            Assert.Equal(before, s.CapexOrders.Count(o => o.Company == s.CompaniesArr[c].Id));
            Assert.DoesNotContain(ctx.Ev.Items, e => e is AiEquipmentInvestmentOrdered a && a.Company == s.CompaniesArr[c].Id);
        }

        [Fact]
        public void RoamingTick_IsDeterministic()
        {
            long[] Run()
            {
                (WorldState s, int c) = WorldWithLicensedAi();
                StripLicenses(s, c);
                for (int t = 0; t < 3; t++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
                return s.SubN.Concat(s.Cash.Select(x => x.Raw)).ToArray();
            }
            Assert.Equal(Run(), Run());
        }
    }
}
