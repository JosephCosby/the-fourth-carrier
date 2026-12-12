using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>REG-4（接続義務）の効果: 他事業者の実効品質 Q' と義務者の維持費の増分。</summary>
    public class AccessObligationTests
    {
        // SOC: θ_access = 30%・η_access = 0.60。
        private static WorldState Soc()
        {
            WorldState s = M3Fixture.New();
            s.Regime = Regime.SOC;
            return s;
        }

        private static Fx Frac(long permille) => new Fx(permille * Fx.OneRaw / 1000);

        private static void Near(Fx expected, Fx actual) => Assert.InRange(actual.Raw, expected.Raw - 2, expected.Raw + 2);

        private static Fx[] Q(Fx q0, Fx q1, Fx q2)
        {
            var q = new Fx[Dim.Companies * Dim.Markets];
            q[WorldState.IdxCM(0, 0)] = q0;
            q[WorldState.IdxCM(1, 0)] = q1;
            q[WorldState.IdxCM(2, 0)] = q2;
            return q;
        }

        [Fact]
        public void Obligor_RaisesOthersQuality_ByEtaEffTimesTheGap_AndKeepsItsOwn()
        {
            WorldState s = Soc();
            M3Fixture.SetSubs(s, 0, 0, 6000);        // 全国シェア 60% ＝ θ を 30%pt 超過 ⇒ η_eff = η_access（全量）
            M3Fixture.SetSubs(s, 1, 0, 4000);
            s.AccessActive[0] = true;
            Fx[] q = Q(Frac(800), Frac(200), Frac(500));

            AccessRules.ApplyQualityTransfer(s, M3Fixture.P(), q);

            Near(Frac(800), q[WorldState.IdxCM(0, 0)]);     // 自社は Q のまま
            Near(Frac(200 + 360), q[WorldState.IdxCM(1, 0)]);   // 0.2 + 0.6 × (0.8 − 0.2)
            Near(Frac(500 + 180), q[WorldState.IdxCM(2, 0)]);   // 0.5 + 0.6 × (0.8 − 0.5)
        }

        [Fact]
        public void NoActiveObligor_LeavesQualityUntouched()
        {
            WorldState s = Soc();
            M3Fixture.SetSubs(s, 0, 0, 6000);
            M3Fixture.SetSubs(s, 1, 0, 4000);        // シェアは高いが義務の発動フラグが立っていない
            Fx[] q = Q(Frac(800), Frac(200), Frac(500));
            AccessRules.ApplyQualityTransfer(s, M3Fixture.P(), q);
            Near(Frac(200), q[WorldState.IdxCM(1, 0)]);
            Near(Frac(500), q[WorldState.IdxCM(2, 0)]);
        }

        [Fact]
        public void EtaEff_RampsLinearly_NotAStepAtTheThreshold()
        {
            WorldState s = Soc();
            M3Fixture.SetSubs(s, 0, 0, 3500);        // 35% ＝ θ + 5%pt ⇒ η_eff は半量（0.30）
            M3Fixture.SetSubs(s, 1, 0, 6500);
            s.AccessActive[0] = true;
            Assert.Equal(3_000, AccessRules.ObligorEtaEffBp(s, M3Fixture.P(), 0));
            Fx[] q = Q(Frac(800), Frac(200), Frac(200));
            AccessRules.ApplyQualityTransfer(s, M3Fixture.P(), q);
            Near(Frac(200 + 180), q[WorldState.IdxCM(2, 0)]);   // 0.2 + 0.3 × 0.6
        }

        [Fact]
        public void HysteresisBand_ObligationActiveButNoTransferYet()
        {
            WorldState s = Soc();
            M3Fixture.SetSubs(s, 0, 0, 2800);        // θ − 2%pt（解除帯の内側）
            M3Fixture.SetSubs(s, 1, 0, 7200);
            s.AccessActive[0] = true;
            Assert.Equal(0, AccessRules.ObligorEtaEffBp(s, M3Fixture.P(), 0));
        }

        [Fact]
        public void TwoObligors_TakeTheLargerTransfer_NotTheSum()
        {
            WorldState s = Soc();
            M3Fixture.SetSubs(s, 0, 0, 6000);        // 60%
            M3Fixture.SetSubs(s, 1, 0, 4000);        // 40% ＝ θ + 10%pt ⇒ 全量
            s.AccessActive[0] = true;
            s.AccessActive[1] = true;
            Fx[] q = Q(Frac(800), Frac(500), Frac(200));
            AccessRules.ApplyQualityTransfer(s, M3Fixture.P(), q);
            Near(Frac(800), q[WorldState.IdxCM(0, 0)]);
            Near(Frac(500 + 180), q[WorldState.IdxCM(1, 0)]);   // 義務者でも、より良い義務者の移転は受ける
            Near(Frac(200 + 360), q[WorldState.IdxCM(2, 0)]);   // 0.8 由来の 0.56（0.5 由来の 0.38 との max）
        }

        [Fact]
        public void MaintenanceIncrement_IsTwentyPercentTimesEtaEff_OfTheMarketMaintenance()
        {
            WorldState s = Soc();
            M3Fixture.SetSubs(s, 0, 0, 6000);
            M3Fixture.SetSubs(s, 1, 0, 4000);
            s.AccessActive[0] = true;
            s.Equip[WorldState.IdxCMG(0, 0, 0)] = new Money(1_000_000_000);
            s.Stations[WorldState.IdxCMG(0, 0, 0)] = new Money(1_000_000_000);   // 局の物量（r6）
            s.Equip[WorldState.IdxCMG(0, 1, 0)] = new Money(500_000_000);
            s.Stations[WorldState.IdxCMG(0, 1, 0)] = new Money(500_000_000);   // 局の物量（r6）
            // 維持費 ＝ 簿価 × 0.9%（切り上げ）。増分 ＝ 維持費 × 0.20 × 0.60 ＝ 維持費 × 12%。
            long expected = 9_000_000L * 12 / 100 + 4_500_000L * 12 / 100;
            Assert.Equal(expected, AccessRules.MaintenanceIncrement(s, M3Fixture.P(), 0).Raw);
            Assert.Equal(0, AccessRules.MaintenanceIncrement(s, M3Fixture.P(), 1).Raw);   // 非義務者には増えない
        }

        [Fact]
        public void SubscriberChoice_ObligationLiftsRivalsShare()
        {
            long Run(bool active)
            {
                WorldState s = Soc();
                M3Fixture.SetSubs(s, 0, 0, 6000);
                M3Fixture.SetSubs(s, 1, 0, 4000);
                M3Fixture.SetCovBp(s, 0, 0, 10_000);
                M3Fixture.SetCovBp(s, 1, 0, 3_000);   // 競合の網は貧弱 ⇒ Q が自社より低い
                s.GenPerf[0] = Fx.One;
                s.AccessActive[0] = active;
                for (int t = 0; t < 40; t++) SubscriberChoice.Step(s);   // 1 ティックでは純増の上限 0.8pt に当たって差が出ない（20261210-5ecd0448）
                long n = 0;
                for (int seg = 0; seg < Dim.Segments; seg++) n += s.SubN[WorldState.IdxCMS(1, 0, seg)];
                return n;
            }
            Assert.True(Run(true) > Run(false), "接続義務の発動中は、劣る競合の実効品質が上がり加入者が増えるはず");
        }
    }
}
