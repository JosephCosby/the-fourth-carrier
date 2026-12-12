using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.MinorEvents;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.Rng;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// 小粒事象（`docs/core/game-design.md` §11.3）: 毎ティックの確率判定で 1〜3 件・0 件なら ID 昇順で強制 1 件、
    /// 放置の代償（未対応時の作用先）、規則 5（未対応 4 件超で作用先を増やさず 1 段階上げる）。
    /// </summary>
    public sealed class MinorEventGenerationTests
    {
        private static WorldState NoTriggers()
        {
            WorldState s = WorldState.CreateMinimal(masterSeed: 7);
            s.WageIndex = Fx.One;   // Poaching-1・3 を偽にする
            return s;
        }

        /// <summary>市場 <paramref name="market"/> の設備を稼働率 90% にする（Failure-1 が成立）。</summary>
        private static void OverloadMarket(WorldState s, int market)
        {
            s.GenPerf[0] = Fx.One;
            s.Equip[WorldState.IdxCMG(0, market, 0)] = new Money(1_000_000_000);
            s.Stations[WorldState.IdxCMG(0, market, 0)] = new Money(1_000_000_000);   // 局の物量（r6）
            s.EquipAge[WorldState.IdxCMG(0, market, 0)] = Fx.One;
            long load = QualityIndex.Capacity(s, 0, market) * 90 / 100;
            s.SubN[WorldState.IdxCMS(0, market, 0)] = load;
        }

        private static List<MinorEventRaised> Generate(WorldState s)
        {
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            MinorEventEngine.Generate(s, buf, ev);
            return ev.Items.OfType<MinorEventRaised>().ToList();
        }

        private static bool DrawFails(WorldState s, int market, MinorEventKind family)
        {
            ulong u = Rng.Draw((ulong)s.MasterSeed, StreamId.Event, s.Tick.Value, market, (int)family, 0, 0);
            return Rng.ToUnitFx(u).Raw >= MinorEventCatalog.EventRateBp * Fx.OneRaw / 10_000L;
        }

        [Fact]
        public void EveryTick_ProducesOneToThreeEvents_AndTheCountVaries()
        {
            var counts = new HashSet<int>();
            for (int t = 0; t < 120; t++)
            {
                WorldState s = NoTriggers();
                for (int m = 0; m < Dim.Markets; m++) OverloadMarket(s, m);   // Failure が 6 市場すべてで成立
                s.WageIndex = new Fx(Fx.OneRaw / 2);                         // Poaching-1 も 6 市場で成立
                s.Tick = new TickIndex(t);
                int n = Generate(s).Count;
                Assert.InRange(n, 1, 3);
                counts.Add(n);
            }
            Assert.True(counts.Count >= 2, "件数が毎ティック同じ ＝ 確率判定が効いていない");
        }

        [Fact]
        public void ZeroDraws_ForcesTheLowestIdTriggeredCandidate_AndIsDeterministic()
        {
            int forcedTicks = 0;
            for (int t = 0; t < 200; t++)
            {
                WorldState s = NoTriggers();
                OverloadMarket(s, 2);                                     // 成立するのは Failure-1（市場 2）だけ
                s.Tick = new TickIndex(t);
                var raised = Generate(s);
                var again = Generate(Clone(s, t));
                Assert.Single(raised);
                Assert.Equal(MinorEventKind.Failure, raised[0].Family);
                Assert.Equal(1, raised[0].Variant);
                Assert.Equal(2, raised[0].Market.Value);
                Assert.Equal(raised[0].Family, again[0].Family);
                if (DrawFails(s, 2, MinorEventKind.Failure)) forcedTicks++;
            }
            Assert.True(forcedTicks > 0, "強制発生の経路が一度も通っていない");
        }

        private static WorldState Clone(WorldState s, int t)
        {
            WorldState c = NoTriggers();
            OverloadMarket(c, 2);
            c.Tick = new TickIndex(t);
            return c;
        }

        private static MinorEvent Open(WorldState s, MinorEventKind kind, int variant, int market, int raised)
        {
            var e = new MinorEvent
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Kind = kind, Target = new EntityId(market), RaisedTick = new TickIndex(raised),
                Resolved = false, Variant = variant, Choice = -1,
            };
            s.MinorEventLog.Add(e);
            return e;
        }

        private static long PlayerSubs(WorldState s, int market)
        {
            long n = 0;
            for (int seg = 0; seg < Dim.Segments; seg++) n += s.SubN[WorldState.IdxCMS(0, market, seg)];
            return n;
        }

        [Fact]
        public void Neglect_LapsesAfterTwoTicks_AndMovesItsTargetVariable()
        {
            WorldState s = NoTriggers();
            s.SubN[WorldState.IdxCMS(0, 3, 0)] = 100_000;
            for (int seg = 0; seg < Dim.Segments; seg++)
                s.P[WorldState.IdxCMS(0, 3, seg)] = new Money(1_000_000);   // 直近売上が正でも作用は現金でなく加入者
            MinorEvent e = Open(s, MinorEventKind.Failure, 1, 3, raised: 0);

            s.Tick = new TickIndex(1);                                       // 経過 1 ティック: まだ猶予
            Generate(s);
            Assert.Equal(100_000, PlayerSubs(s, 3));
            Assert.False(s.MinorEventLog.Single(x => x.Id == e.Id).Resolved);

            s.Tick = new TickIndex(2);                                       // 経過 2 ティック: 失効
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            MinorEventEngine.Generate(s, buf, ev);
            Assert.True(PlayerSubs(s, 3) < 100_000, "E1-1 放置は q（加入者）を下げる");
            MinorEvent after = s.MinorEventLog.Single(x => x.Id == e.Id);
            Assert.True(after.Resolved);
            Assert.Equal(MinorEventEngine.ChoiceLapsed, after.Choice);
            Assert.Contains(ev.Items, x => x is MinorEventResolved r && r.Id == e.Id && r.Choice == MinorEventEngine.ChoiceLapsed);
            Assert.Equal(0, buf.Count);                                      // 放置は現金を記帳しない
        }

        [Fact]
        public void Neglect_DoesNotTouchAnsweredEvents()
        {
            WorldState s = NoTriggers();
            s.SubN[WorldState.IdxCMS(0, 3, 0)] = 100_000;
            MinorEvent e = Open(s, MinorEventKind.Failure, 1, 3, raised: 0);
            e.Resolved = true; e.Choice = 0;
            s.MinorEventLog[0] = e;
            s.Tick = new TickIndex(5);
            Generate(s);
            Assert.Equal(100_000, PlayerSubs(s, 3));
        }

        [Fact]
        public void Neglect_OfComplaint_MovesOpinion_AndOfInquiry_RaisesViolations()
        {
            WorldState s = NoTriggers();
            s.Licenses.Add(new License
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId), Holder = new EntityId(1),
                Status = LicenseStatus.Active, Expiry = new TickIndex(1000), Tier = 1,
                Milestones = System.Array.Empty<Milestone>(), GrantedTick = new TickIndex(0),
            });
            Open(s, MinorEventKind.Complaint, 1, 0, raised: 0);
            Open(s, MinorEventKind.RegulatoryInquiry, 1, 0, raised: 0);
            Fx coverBefore = s.Opinion[OpinionModel.ICover];
            s.Tick = new TickIndex(2);
            Generate(s);
            Assert.NotEqual(coverBefore, s.Opinion[OpinionModel.ICover]);
            Assert.Equal(1, s.Licenses[0].Violations);
        }

        [Fact]
        public void Rule5_MoreThanFourUnattendedInAFamily_StopsTheEffectAndEscalatesInstead()
        {
            long Run(int deferredCount, out MinorEvent e, out bool escalated, out Fx cover)
            {
                WorldState s = NoTriggers();
                s.SubN[WorldState.IdxCMS(0, 5, 0)] = 100_000;
                MinorEvent opened = Open(s, MinorEventKind.Failure, 1, 5, raised: 0);
                for (int m = 0; m < deferredCount; m++)
                    s.DeferredEvents.Add(new MinorEvent
                    {
                        Id = EntityIdAllocator.Next(ref s.NextEntityId), Kind = MinorEventKind.Failure,
                        Target = new EntityId(m), RaisedTick = new TickIndex(-3 - m), Variant = 1, Choice = -1,
                    });
                Fx coverBefore = s.Opinion[OpinionModel.ICover];
                s.Tick = new TickIndex(2);
                var buf = new LedgerBuffer();
                var ev = new EventBuffer();
                MinorEventEngine.Generate(s, buf, ev);
                escalated = ev.Items.Any(x => x is MinorEventEscalated es && es.Id == opened.Id);
                cover = s.Opinion[OpinionModel.ICover] - coverBefore;
                e = s.MinorEventLog.Single(x => x.Id == opened.Id);
                return PlayerSubs(s, 5);
            }

            long subs4 = Run(4, out MinorEvent e4, out bool esc4, out Fx cover4);
            Assert.True(subs4 < 100_000);                 // 4 件までは通常の作用先が動く
            Assert.False(esc4);
            Assert.Equal(MinorEventEngine.ChoiceLapsed, e4.Choice);

            long subs5 = Run(5, out MinorEvent e5, out bool esc5, out Fx cover5);
            Assert.Equal(100_000, subs5);                 // 5 件目以降は作用先が増えない
            Assert.True(esc5);
            Assert.Equal(-2, e5.Choice);
            Assert.NotEqual(Fx.Zero, cover5);             // 代わりに O_* が 1 段階動く
        }
    }
}
