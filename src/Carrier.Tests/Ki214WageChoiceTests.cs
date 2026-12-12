using System;
using Carrier.Core.Commands;
using Carrier.Core.MinorEvents;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public sealed class Ki214WageChoiceTests
    {
        private static readonly EntityId Player = new EntityId(1);

        private static WorldState WorldWithUnresolvedPoaching(int variant, Fx wageIndex)
        {
            WorldState s = WorldState.CreateMinimal(masterSeed: 1);
            s.WageIndex = wageIndex;
            s.MinorEventLog.Add(new MinorEvent
            {
                Id = new EntityId(700),
                Kind = MinorEventKind.Poaching,
                Target = new EntityId(0),
                RaisedTick = new TickIndex(0),
                Resolved = false,
                Variant = variant,
                Choice = -1,
            });
            return s;
        }

        [Theory]
        [InlineData(1)] // E4-1
        [InlineData(3)] // E4-3
        public void Choice1_HoldWages_LowersWageIndexByExactlyTheCapFraction(int variant)
        {
            Fx before = new Fx(Fx.OneRaw); // r = 1.00
            WorldState s = WorldWithUnresolvedPoaching(variant, before);

            var cmd = new RespondToMinorEvent(Player, new EntityId(700), 1); // choice 1 = 据え置き
            TickResult r = Tick.Run(s, new ICommand[] { cmd });

            // 記録は Id 順（期中に生まれた事象は Id が小さく前に入る）なので、Id で探す
            MinorEvent after = r.Next.MinorEventLog.Find(e => e.Id == new EntityId(700));
            Assert.True(after.Resolved);
            Assert.Equal(1, after.Choice);

            long capBp = MinorEventCatalog.CapBp(MinorEventKind.Poaching, variant);
            long expectedFracRaw = capBp * Fx.OneRaw / 10_000L;
            long expectedRaw = before.Raw - expectedFracRaw;

            Assert.True(r.Next.WageIndex.Raw < before.Raw,
                "「据え置き」は WageIndex を下げるはず（何もしない選択肢ではない・KI-214）");
            Assert.Equal(expectedRaw, r.Next.WageIndex.Raw);
        }

        [Theory]
        [InlineData(1)] // E4-1
        [InlineData(3)] // E4-3
        public void Choice0_RaiseWages_RaisesWageIndexByExactlyTheCapFraction(int variant)
        {
            Fx before = new Fx(Fx.OneRaw); // r = 1.00
            WorldState s = WorldWithUnresolvedPoaching(variant, before);

            var cmd = new RespondToMinorEvent(Player, new EntityId(700), 0); // choice 0 = 賃金改定
            TickResult r = Tick.Run(s, new ICommand[] { cmd });

            long capBp = MinorEventCatalog.CapBp(MinorEventKind.Poaching, variant);
            long expectedFracRaw = capBp * Fx.OneRaw / 10_000L;
            long expectedRaw = before.Raw + expectedFracRaw;

            Assert.True(r.Next.WageIndex.Raw > before.Raw, "「賃金改定」は WageIndex を上げるはず");
            Assert.Equal(expectedRaw, r.Next.WageIndex.Raw);
        }
    }
}
