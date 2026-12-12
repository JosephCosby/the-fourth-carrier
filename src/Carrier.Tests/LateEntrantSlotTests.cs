using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>後発事業者枠（auction.md AUC-27c）: 自社がその世代の免許を持たず全国シェアが最も低いときだけ、世代つきの判定で set-aside に適格</summary>
    public class LateEntrantSlotTests
    {
        private const int Player = AuctionValuation.PlayerSlot;

        // 自社の加入者を各セル 1 人にして、全国シェアを免許事業者の中で最も低くする
        private static WorldState SmallPlayer()
        {
            WorldState s = M3AuctionFixture.Create();
            s.FoundedTick = 0;   // 後発事業者枠は創業から始めた自社だけ
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                {
                    int i = WorldState.IdxCMS(Player, m, g);
                    if (s.SubN[i] > 1) s.SubN[i] = 1;
                }
            return s;
        }

        private static int UnheldGen(WorldState s)
        {
            for (int gen = Dim.Gens - 1; gen >= 0; gen--)
            {
                bool held = false;
                foreach (License l in s.Licenses) if (l.Holder.Value == Player + 1 && l.Status == LicenseStatus.Active && l.Gen == gen) held = true;
                if (!held) return gen;
            }
            return -1;
        }

        [Fact]
        public void SmallestPlayerWithoutTheGeneration_IsEligibleOnlyForThatGeneration()
        {
            WorldState s = SmallPlayer();
            int gen = UnheldGen(s);
            Assert.True(gen >= 0, "前提: 自社が持たない世代がある");
            Assert.True(AuctionBidding.IsLateEntrant(s, gen));
            Assert.True(AuctionBidding.IsEligible(s, Player, PoolKind.SetAside, gen));
            // INV-SA: 世代を渡さない判定（新規参入者の枠・参入の判定）では今も適格にならない
            Assert.False(AuctionBidding.IsEligible(s, Player, PoolKind.SetAside));
        }

        [Fact]
        public void HoldingTheGeneration_OrNotTheSmallest_IsNotLate()
        {
            WorldState s = SmallPlayer();
            int gen = UnheldGen(s);
            s.Licenses.Add(new License { Id = EntityIdAllocator.Next(ref s.NextEntityId), Band = 0, Gen = gen, Holder = new EntityId(Player + 1), Status = LicenseStatus.Active, Expiry = new TickIndex(s.Tick.Value + 40) });
            Assert.False(AuctionBidding.IsLateEntrant(s, gen), "その世代の免許があれば枠は無い");
            WorldState est = SmallPlayer();
            est.FoundedTick = -1;
            Assert.False(AuctionBidding.IsLateEntrant(est, UnheldGen(est)), "IPO 直前の始まりには枠は無い");

            WorldState big = M3AuctionFixture.Create();
            big.FoundedTick = 0;
            int g2 = UnheldGen(big);
            // 自社より小さい免許事業者がいれば枠は無い: 自社の加入者を大きくし、ほかの社を小さくする
            for (int i = 0; i < big.SubN.Length; i++) big.SubN[i] = i / (Dim.Markets * Dim.Segments) == Player ? 1_000_000 : 1;
            Assert.False(AuctionBidding.IsLateEntrant(big, g2));
        }

        [Fact]
        public void UnsoldLateEntrantLot_IsNotStackedByTheNextAnnounce()
        {
            WorldState s = SmallPlayer();
            var P = AuctionParams.Default;
            var ledger = new Carrier.Core.Ledger.LedgerBuffer();
            int band = AuctionCalendar.BandOf(s.AuctionIndex);
            int Sa() => AuctionAnnounce.CountSetAsideLots(s, band);
            AuctionAnnounce.Announce(s, P, new Carrier.Core.Commands.EventBuffer());
            Assert.Equal(1, Sa());
            AuctionSettlement.Settle(s, P, band, ledger, new Carrier.Core.Commands.EventBuffer());   // 自社は入札しない: 売れ残って繰り越す
            AuctionAnnounce.Announce(s, P, new Carrier.Core.Commands.EventBuffer());
            Assert.Equal(1, Sa());   // 繰越の 1 枚が再凍結されるだけで、2 枚目を足さない
        }

        [Fact]
        public void UnsoldLateEntrantLot_IsDroppedWhenNobodyCanBidOnItAnymore()
        {
            WorldState s = SmallPlayer();
            s.EntrantsUsed = AuctionAnnounce.EntrantSlotsLifetime;
            // 新規参入者（免許を持ったことの無い稼働中の社）がいれば set-aside に入札できるので、全社を保有歴ありにして前提をそろえる
            for (int c = 0; c < Dim.Companies; c++)
            {
                Company co = s.CompaniesArr[c];
                if (!co.Active || c == Player) continue;
                co.EverHeldLicense = true;
                s.CompaniesArr[c] = co;
            }
            var P = AuctionParams.Default;
            var ledger = new Carrier.Core.Ledger.LedgerBuffer();
            int band = AuctionCalendar.BandOf(s.AuctionIndex);
            AuctionAnnounce.Announce(s, P, new Carrier.Core.Commands.EventBuffer());
            AuctionSettlement.Settle(s, P, band, ledger, new Carrier.Core.Commands.EventBuffer());
            // 自社が最も小さくなくなる: 売れ残った枠は誰も入札できない
            for (int i = 0; i < s.SubN.Length; i++) s.SubN[i] = i / (Dim.Markets * Dim.Segments) == Player ? 1_000_000 : 1;
            AuctionAnnounce.Announce(s, P, new Carrier.Core.Commands.EventBuffer());
            Assert.Equal(0, AuctionAnnounce.CountSetAsideLots(s, band));
            Assert.Empty(s.CarriedLots.FindAll(l => l.Band == band && l.PoolKind == PoolKind.SetAside));
        }
    }
}
