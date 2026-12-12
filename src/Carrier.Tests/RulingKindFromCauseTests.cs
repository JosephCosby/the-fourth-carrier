using System.Linq;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Log;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>REG-14: 公示の種別は開催を決めた REG-13 の条件で決まる（複数なら条件の番号の若い方）。</summary>
    public sealed class RulingKindFromCauseTests
    {
        private static readonly LawParams P = M3Fixture.P();

        private static WorldState Base()
        {
            WorldState s = M3Fixture.New(11);
            s.Tick = new TickIndex(16);             // 判定のティック（スロット 20 の 4 ティック前）
            return s;
        }

        private static void Cond1(WorldState s)
        {
            M3Fixture.Grant(s, 0, 0, 0, 1, 1_000_000);
            License l = s.Licenses[0];
            l.Milestones = new[] { new Milestone { Deadline = new TickIndex(8), TargetCov = Fx.One, Met = false } };
            s.Licenses[0] = l;
        }

        private static void Cond2(WorldState s) => s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(12);

        private static void Cond3(WorldState s)
        {
            s.Opinion[OpinionIndex.Afford] = Fx.One;
            int seg = PriceCapRules.RegulatedSegment;
            s.SubN[WorldState.IdxCMS(1, 0, seg)] = 100;
            s.P[WorldState.IdxCMS(1, 0, seg)] = new Money(100);
            s.P[WorldState.IdxCMS(0, 0, seg)] = new Money(200);
        }

        private static void Cond4(WorldState s) => s.ComplianceFlagUntil = new TickIndex(s.Tick.Value + 4);

        private static RulingKind Opened(WorldState s)
        {
            var (_, ev) = M3Fixture.Buffers();
            RulingEngine.OpenIfDue(s, P, ev);
            RulingCase rc = s.RulingActive[s.RulingActive.Count - 1];
            return rc.Kind;
        }

        [Fact] public void Cond1Only_IsSpectrum() { var s = Base(); Cond1(s); Assert.Equal(RulingKind.Spectrum, Opened(s)); }
        [Fact] public void Cond2Only_IsUso() { var s = Base(); Cond2(s); Assert.Equal(RulingKind.Uso, Opened(s)); }
        [Fact] public void Cond3Only_IsTariff() { var s = Base(); Cond3(s); Assert.Equal(RulingKind.Tariff, Opened(s)); }
        [Fact] public void Cond4Only_IsConduct() { var s = Base(); Cond4(s); Assert.Equal(RulingKind.Conduct, Opened(s)); }

        [Fact]
        public void Cond1And3_LowerNumberWins()
        {
            var s = Base(); Cond3(s); Cond1(s);
            Assert.Equal(RulingKind.Spectrum, Opened(s));
        }

        [Fact]
        public void Cond3And4_LowerNumberWins()
        {
            var s = Base(); Cond4(s); Cond3(s);
            Assert.Equal(RulingKind.Tariff, Opened(s));
        }

        [Fact]
        public void NoCondition_OpensNothing()
        {
            var s = Base();
            Assert.Null(RulingEngine.OpenCause(s, P));
            Assert.False(RulingEngine.OpenConditionMet(s, P));
        }

        [Fact]
        public void OpenedEvent_CarriesTheSameKindAsTheCase()
        {
            var s = Base(); Cond2(s);
            var (_, ev) = M3Fixture.Buffers();
            RulingEngine.OpenIfDue(s, P, ev);
            Assert.Equal(RulingKind.Uso, s.RulingActive[0].Kind);
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.RulingOpened>(ev));
            var opened = Assert.IsType<LawEvent.RulingOpened>(ev.Items.Single(e => e is LawEvent.RulingOpened));
            Assert.Equal(RulingKind.Uso, opened.Kind);
            Assert.Equal(s.RulingActive[0].Kind, opened.Kind);
        }

        [Fact]
        public void EventCatalog_HasAWordForEveryUsedKind()
        {
            Assert.Equal("a1.rulingkind.conduct", EventCatalog.EventA1EnumValueKeyOf(26, (long)RulingKind.Conduct));
            Assert.Equal("a1.rulingkind.spectrum", EventCatalog.EventA1EnumValueKeyOf(26, (long)RulingKind.Spectrum));
            Assert.Equal("a1.rulingkind.uso", EventCatalog.EventA1EnumValueKeyOf(26, (long)RulingKind.Uso));
            Assert.Equal("a1.rulingkind.tariff", EventCatalog.EventA1EnumValueKeyOf(26, (long)RulingKind.Tariff));
        }

        /// <summary>保存は Int32 のまま（保存の版は上げない）。既存のセーブの値 0〜3 も、新しい値 4 も往復で同じ値で戻る。</summary>
        [Theory]
        [InlineData(RulingKind.Tariff)]
        [InlineData(RulingKind.Access)]
        [InlineData(RulingKind.Spectrum)]
        [InlineData(RulingKind.Uso)]
        [InlineData(RulingKind.Conduct)]
        public void Kind_RoundTripsThroughSerializer(RulingKind kind)
        {
            var s = Base();
            s.RulingActive.Add(new RulingCase { Id = new EntityId(900), SlotTick = new TickIndex(20), Kind = kind });
            byte[] bytes = Carrier.Persistence.Serializer.ToCanonicalBytes(s);
            WorldState back = Carrier.Persistence.Serializer.FromCanonicalBytes(bytes);
            Assert.Equal(kind, back.RulingActive[0].Kind);
        }
    }
}
