using Carrier.Core.Ai;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>DEC-076（KI-1432）: 既保有世代の需要ゼロ・適格数からの除外。</summary>
    public class Ki1432Tests
    {
        private const int HeldGen = 0;      // フィクスチャで会社 0 が保有する世代
        private const int UnheldGen = 9;     // どの会社も保有していない世代

        [Fact]
        public void PrivateValue_IsZero_WhenBidderAlreadyHoldsTheLotsGeneration()
        {
            WorldState s = M3AuctionFixture.Create();
            Lot lot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, Money.Zero, Money.Zero, band: 1, gen: HeldGen);

            Assert.True(AuctionBidding.HoldsGeneration(s, 0, HeldGen), "対照が空虚 —— 会社0が世代0を保有していない");
            Money v = AiBidPolicy.PrivateValue(s, AuctionParams.Default, 0, in lot);

            Assert.Equal(Money.Zero, v);
        }

        [Fact]
        public void PrivateValue_IsUnaffected_WhenBidderDoesNotHoldTheLotsGeneration()
        {
            WorldState s = M3AuctionFixture.Create();
            Lot lot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, Money.Zero, Money.Zero, band: 1, gen: UnheldGen);

            Assert.False(AuctionBidding.HoldsGeneration(s, 0, UnheldGen));
            Money v = AiBidPolicy.PrivateValue(s, AuctionParams.Default, 0, in lot);

            Assert.True(v.Raw > 0, "対照が空虚 —— 保有しない世代でも V_i が 0 のまま");
        }

        // Submit は c == PlayerSlot(0) を即 return するため、以下は AI スロット（会社1・世代1を保有）で検査する。
        private const int AiSlot = 1;
        private const int AiHeldGen = 1;      // フィクスチャで会社1が保有する世代

        [Fact]
        public void Submit_DoesNotBid_WhenBidderAlreadyHoldsTheLotsGeneration()
        {
            WorldState s = M3AuctionFixture.Create();
            s.Tick = new TickIndex(18);   // AcceptBids・BandOf(AuctionIndex=0)=0
            M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), new Money(0), band: 0, gen: AiHeldGen);
            var (buf, ev) = (new LedgerBuffer(), new EventBuffer());

            AiBidPolicy.Submit(s, AuctionParams.Default, AiSlot, 0, buf, ev);

            Assert.Equal(Money.Zero, s.Bids[AiSlot]);
        }

        [Fact]
        public void Submit_BidsAsBefore_WhenBidderDoesNotHoldTheLotsGeneration()
        {
            WorldState s = M3AuctionFixture.Create();
            s.Tick = new TickIndex(18);
            M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), new Money(0), band: 0, gen: UnheldGen);
            var (buf, ev) = (new LedgerBuffer(), new EventBuffer());

            AiBidPolicy.Submit(s, AuctionParams.Default, AiSlot, 0, buf, ev);

            Assert.True(s.Bids[AiSlot].Raw > 0, "対照が空虚 —— 保有しない世代でも入札しない");
        }

        [Fact]
        public void IsEligible_ExcludesHolderOfTheGeneration_FromTheNormalPool()
        {
            WorldState s = M3AuctionFixture.Create();

            // KI-1451（DEC-076 4）: 会社0はプレイヤーであり本節の除外対象外。AI（会社1）で検査する。
            Assert.False(AuctionBidding.IsEligible(s, AiSlot, PoolKind.Normal, AiHeldGen),
                "会社1は世代1の Active 免許を保有 —— 適格から除かれるべき（AI）");
            Assert.True(AuctionBidding.IsEligible(s, AiSlot, PoolKind.Normal, UnheldGen),
                "対照が空虚 —— 保有しない世代では適格のまま");
            Assert.True(AuctionBidding.IsEligible(s, AiSlot, PoolKind.Normal),
                "対照が空虚 —— 世代省略（既存呼び出し面）は保有排除を適用しない");
        }

        [Fact]
        public void IsEligible_DoesNotExcludePlayerSlot_EvenWhenHoldingTheGeneration()
        {
            WorldState s = M3AuctionFixture.Create();

            Assert.True(AuctionBidding.HoldsGeneration(s, AuctionValuation.PlayerSlot, HeldGen),
                "対照が空虚 —— プレイヤーが世代0を保有していない");
            Assert.True(AuctionBidding.IsEligible(s, AuctionValuation.PlayerSlot, PoolKind.Normal, HeldGen),
                "DEC-076 4: プレイヤーは既保有世代でも適格から除かれない");
        }

        [Fact]
        public void EnforceInvLotOnSupply_DoesNotCountGenerationHolders_AsEligible()
        {
            WorldState s = M3AuctionFixture.Create();
            const int band = 2, gen = UnheldGen;

            // KI-1451（DEC-076 4）: 会社1・2（AI）に世代 gen の Active 免許を追加保有させる
            // （フィクスチャの世代とは別枠）。会社0はプレイヤーであり本除外の対象外のため使わない。
            s.Licenses.Add(new License
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Holder = new EntityId(2), Status = LicenseStatus.Active,
                Band = band, Gen = gen, Expiry = new TickIndex(400),
                Tier = AuctionParams.TierLow, VPubFrozen = Money.Zero, GrantedTick = new TickIndex(-100),
            });
            s.Licenses.Add(new License
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Holder = new EntityId(3), Status = LicenseStatus.Active,
                Band = band, Gen = gen, Expiry = new TickIndex(400),
                Tier = AuctionParams.TierLow, VPubFrozen = Money.Zero, GrantedTick = new TickIndex(-100),
            });

            // 適格母数(世代考慮): 会社 0,3,4（1・2 は gen 保有で除外）＝3 → lim = max(1,3-1) = 2
            for (int i = 0; i < 3; i++)
                M3AuctionFixture.MakeLot(s, PoolKind.Normal, Money.Zero, Money.Zero, band: band, gen: gen);

            AuctionAnnounce.EnforceInvLotOnSupply(s, band, gen);

            int openAfter = 0;
            for (int i = 0; i < s.ActiveLots.Count; i++)
                if (s.ActiveLots[i].Band == band && s.ActiveLots[i].PoolKind == PoolKind.Normal) openAfter++;

            Assert.Equal(2, openAfter);
            Assert.Single(s.CarriedLots);
        }

        [Fact]
        public void EnforceInvLotOnSupply_WithoutGeneration_CountsAllEverHeldLicense_AsBefore()
        {
            WorldState s = M3AuctionFixture.Create();
            const int band = 3, gen = UnheldGen;

            s.Licenses.Add(new License
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Holder = new EntityId(1), Status = LicenseStatus.Active,
                Band = band, Gen = gen, Expiry = new TickIndex(400),
                Tier = AuctionParams.TierLow, VPubFrozen = Money.Zero, GrantedTick = new TickIndex(-100),
            });

            // 母数(世代を見ない・従来どおり): 会社 0..4 の 5 者 → lim = max(1,5-1) = 4
            for (int i = 0; i < 3; i++)
                M3AuctionFixture.MakeLot(s, PoolKind.Normal, Money.Zero, Money.Zero, band: band, gen: gen);

            AuctionAnnounce.EnforceInvLotOnSupply(s, band);   // gen 省略

            int openAfter = 0;
            for (int i = 0; i < s.ActiveLots.Count; i++)
                if (s.ActiveLots[i].Band == band && s.ActiveLots[i].PoolKind == PoolKind.Normal) openAfter++;

            Assert.Equal(3, openAfter);
            Assert.Empty(s.CarriedLots);
        }
    }
}
