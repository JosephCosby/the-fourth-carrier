using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>DEC-077（KI-1433）: USO 由来の制裁は保有者につき最小 Id の 1 枚だけ前進・課金する。</summary>
    public class Ki1433Tests
    {
        /// <summary>同一保有者に Active 免許 3 枚（band 違い）を、既存の Grant 経路で持たせる。</summary>
        private static (WorldState s, EntityId[] ids) ThreeLicensesSameHolder(int slot = 0)
        {
            WorldState s = M3Fixture.New();
            M3Fixture.SetSubs(s, slot, 0, 1_000);
            M3Fixture.SetPrice(s, slot, 0, 1_000);   // 課徴金基数を非ゼロにする（REG-16 §4.4 の基数）
            var ids = new EntityId[3];
            for (int i = 0; i < 3; i++) ids[i] = M3Fixture.Grant(s, slot, i, 0, 0, 1_000_000);
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                lic.Milestones = null;              // マイルストーン起因ではないことを固定する
                lic.CurrentSanctionStep = 1;         // Fine（switch case 1）へ直行させる
                lic.SanctionEnteredTick = new TickIndex(0);
                s.Licenses[i] = lic;
            }
            return (s, ids);
        }

        private static int IndexOf(WorldState s, EntityId id)
        {
            for (int i = 0; i < s.Licenses.Count; i++) if (s.Licenses[i].Id == id) return i;
            return -1;
        }

        [Fact]
        public void HasUnresolvedBreach_IsTrueOnlyForLowestIdActiveLicense_OfTheSameHolder()
        {
            (WorldState s, EntityId[] ids) = ThreeLicensesSameHolder();
            s.Tick = new TickIndex(10);
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(1);   // elapsed=9 ≥ UsoBreachTicks(2)

            License lic0 = s.Licenses[IndexOf(s, ids[0])];
            License lic1 = s.Licenses[IndexOf(s, ids[1])];
            License lic2 = s.Licenses[IndexOf(s, ids[2])];
            Assert.True(SanctionLadder.HasUnresolvedBreach(s, in lic0),
                "対照が空虚 —— 最小 Id ですら未解消と判定されない");
            Assert.False(SanctionLadder.HasUnresolvedBreach(s, in lic1));
            Assert.False(SanctionLadder.HasUnresolvedBreach(s, in lic2));
        }

        [Fact]
        public void Step_FinesOnlyOnce_ForOneUsoBreachAcrossThreeLicensesOfOneHolder()
        {
            (WorldState s, EntityId[] ids) = ThreeLicensesSameHolder();
            s.Tick = new TickIndex(10);
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(1);
            LawParams p = M3Fixture.P();
            var (buf, ev) = M3Fixture.Buffers();

            for (int i = 0; i < s.Licenses.Count; i++) SanctionLadder.Step(s, i, p, buf, ev);

            int fineCount = 0;
            for (int i = 0; i < buf.Count; i++)
                if (buf.At(i).Account == Account.P15_FinesAndFees) fineCount++;
            Assert.Equal(1, fineCount);
        }

        [Fact]
        public void Step_AdvancesOnlyTheLowestIdLicense_ForOneUsoBreachAcrossThreeLicensesOfOneHolder()
        {
            (WorldState s, EntityId[] ids) = ThreeLicensesSameHolder();
            s.Tick = new TickIndex(10);
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(1);
            LawParams p = M3Fixture.P();
            var (buf, ev) = M3Fixture.Buffers();

            for (int i = 0; i < s.Licenses.Count; i++) SanctionLadder.Step(s, i, p, buf, ev);

            Assert.Equal(2, s.Licenses[IndexOf(s, ids[0])].CurrentSanctionStep);
            Assert.Equal(1, s.Licenses[IndexOf(s, ids[1])].CurrentSanctionStep);
            Assert.Equal(1, s.Licenses[IndexOf(s, ids[2])].CurrentSanctionStep);
        }

        /// <summary>対照（回帰防止）: マイルストーン未達は行ごと・従来どおり独立に前進・課金する。</summary>
        [Fact]
        public void Step_StillFinesAndAdvancesEachRow_ForIndependentMissedMilestones()
        {
            WorldState s = M3Fixture.New();
            EntityId id0 = M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
            EntityId id1 = M3Fixture.Grant(s, 0, 1, 0, 2, 1_000_000);
            LawParams p = M3Fixture.P();
            s.Tick = new TickIndex(10);

            for (int i = 0; i < 2; i++)
            {
                License lic = s.Licenses[i];
                lic.Milestones = new[] { new Milestone { Deadline = new TickIndex(1), TargetCov = Fx.One, Met = false } };
                lic.CurrentSanctionStep = 1;
                lic.SanctionEnteredTick = new TickIndex(0);
                s.Licenses[i] = lic;
            }

            var (buf, ev) = M3Fixture.Buffers();
            for (int i = 0; i < s.Licenses.Count; i++) SanctionLadder.Step(s, i, p, buf, ev);

            int fineCount = 0;
            for (int i = 0; i < buf.Count; i++)
                if (buf.At(i).Account == Account.P15_FinesAndFees) fineCount++;
            Assert.Equal(2, fineCount);
            Assert.Equal(2, s.Licenses[IndexOf(s, id0)].CurrentSanctionStep);
            Assert.Equal(2, s.Licenses[IndexOf(s, id1)].CurrentSanctionStep);
        }
    }
}
