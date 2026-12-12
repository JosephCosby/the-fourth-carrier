using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // ringi-spec §11.3: Core が市場ごとに 4 種の顧客の信号を作り、型 7（混雑の緩和）の起案が知れた混雑の信号を読む
    public class CustomerSignalAdapterTests
    {
        [Fact]
        public void Start_HasFourKnownSignalsPerMarket_WithSpecFormulas()
        {
            var s = EstablishedStart.CreateFromSeed(1L);
            var g = s.Governance;
            Assert.Equal(Dim.Markets * 4, g.CustomerSignals.Count);
            foreach (var signal in g.CustomerSignals)
            {
                Assert.True(signal.IsKnown);
                Assert.Equal(signal.Kind == SignalKind.Indoor || signal.Kind == SignalKind.Underground, signal.IsEstimated);
                Assert.InRange(signal.Weakness, 0, 100);
                Assert.Equal(CustomerSignalAdapter.Weakness(s, signal.RegionId, signal.Kind), signal.Weakness);
            }
            int m = 3;
            int coverage = (int)(s.Cov[WorldState.IdxCM(0, m)].Raw * 100 / Fx.OneRaw);
            Assert.Equal(100 - coverage, CustomerSignalAdapter.Weakness(s, m, SignalKind.NoService));
            int quality = (int)(QualityIndex.Quality100(s, 0, m).Raw / Fx.OneRaw);
            Assert.Equal(100 - quality, CustomerSignalAdapter.Weakness(s, m, SignalKind.Indoor));
        }

        [Fact]
        public void Congestion_IsCapacityShortfallShare()
        {
            var s = EstablishedStart.CreateFromSeed(1L);
            for (int m = 0; m < Dim.Markets; m++)
            {
                long load = QualityIndex.Load(s, 0, m), capacity = QualityIndex.Capacity(s, 0, m);
                int expected = load <= capacity || load <= 0 ? 0 : (int)((load - capacity) * 100 / load);
                Assert.Equal(expected, CustomerSignalAdapter.Weakness(s, m, SignalKind.Congestion));
            }
        }

        [Fact]
        public void Refresh_RecordsPreviousDelta()
        {
            var s = EstablishedStart.CreateFromSeed(1L);
            var g = s.Governance;
            int at = g.CustomerSignals.FindIndex(x => x.RegionId == 0 && x.Kind == SignalKind.NoService);
            var old = g.CustomerSignals[at];
            old.Weakness = 0;
            g.CustomerSignals[at] = old;
            CustomerSignalAdapter.Refresh(s);
            var now = g.CustomerSignals.Find(x => x.RegionId == 0 && x.Kind == SignalKind.NoService);
            Assert.Equal(now.Weakness, now.PreviousDelta);
        }
    }
}
