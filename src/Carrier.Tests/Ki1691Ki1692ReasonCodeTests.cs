using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>REV-059 中1・中2是正: KI-1691（SC-10敷設停止処分）・KI-1692（SetPlanPrice価格上限・
    /// SellEquipment USO撤退制限）を、共通のNotEligibleから個別ReasonCodeへ分ける回帰検査。</summary>
    public class Ki1691Ki1692ReasonCodeTests
    {
        private const int Player = AuctionValuation.PlayerSlot;

        // ═════════════════════ KI-1691: CanSubmitBid の敷設停止処分（第4段） ═════════════════════

        /// <summary>REV-059 Failing case: 自社免許が制裁第4段にある状態で、盤上のロットに
        /// リザーブ以上の金額で入札すると、プール排他（NotEligible）ではなく敷設停止処分固有の
        /// コードで棄却される。名簿側の固定はKi1691Ki1692Tests（Carrier.Shell.Ui.Tests）にある。</summary>
        [Fact]
        public void SubmitBid_PlayerLicenseAtSanctionStep4_IsRejectedWithBidDeploymentHalted_NotNotEligible()
        {
            WorldState s = M3AuctionFixture.Create();
            s.Tick = new TickIndex(18);   // AcceptBids・BandOf(AuctionIndex=0)=0
            s.BidCap[Player] = new Money(long.MaxValue / 4);
            Lot lot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero, band: 0, gen: 2);

            License lic = s.Licenses[0];   // company 0 = player（M3AuctionFixtureはHolder=EntityId(c+1)の順で追加）
            Assert.Equal(Player + 1, lic.Holder.Value);
            lic.CurrentSanctionStep = DeploymentHalt.HaltedStep;
            s.Licenses[0] = lic;

            ReasonCode r = AuctionBidding.CanSubmitBid(s, AuctionParams.Default, Player, in lot, new Money(2_000));

            Assert.Equal(ReasonCode.BidDeploymentHalted, r);
            Assert.NotEqual(ReasonCode.NotEligible, r);

            bool rosterEligible = AuctionBidding.IsEligible(s, Player, PoolKind.Normal, lot.Gen)
                && DeploymentHalt.PermitsDiscretionaryExpansion(s, Concentration.IdOf(s, Player));
            Assert.False(rosterEligible, "第4段では名簿も不適格のはず（CanSubmitBidと一致する述語）");
        }

        // ═════════════════════ KI-1692 (a): SetPlanPrice・REG-1 価格上限 ═════════════════════

        [Fact]
        public void SetPlanPrice_AboveRegulatedCap_IsRejectedWithPriceAboveRegulatedCap_NotNotEligible()
        {
            const int market = 0;
            int regSeg = PriceCapRules.RegulatedSegment;
            WorldState s = M3Fixture.New(20260909);
            s.Regime = Regime.IND;   // φ_price有り
            int k = WorldState.IdxCMS(0, market, regSeg);
            s.SubN[k] = 1_000;
            s.P[k] = new Money(1_000);
            LawParams p = M3Fixture.P();
            Money cap = PriceCapRules.Cap(s, p, market);

            TickCtx ctx = new TickCtx
            {
                S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(),
                Commands = new ICommand[] { new SetPlanPrice(M3Fixture.Id(s, 0), market, regSeg, new Money(cap.Raw + 1)) },
            };
            Tick.T1_ApplyCommands(ctx);

            Assert.Single(ctx.Rejected);
            Assert.Equal(ReasonCode.PriceAboveRegulatedCap, ctx.Rejected[0].Reason);
            Assert.NotEqual(ReasonCode.NotEligible, ctx.Rejected[0].Reason);
        }

        // ═════════════════════ KI-1692 (b): SellEquipment・REG-8 USO撤退制限 ═════════════════════

        [Fact]
        public void SellEquipment_BreaksUsoCoverageDuty_IsRejectedWithUsoWithdrawalBlocked_NotNotEligible()
        {
            WorldState s = M3Fixture.New(20260909);
            s.Regime = Regime.SOC;   // n_USO > 0
            LawParams p = M3Fixture.P();
            M3Fixture.GrantAll(s);   // REG-8は免許保有を要求

            Span<bool> designated = stackalloc bool[Dim.Markets];
            UsoRules.Designate(s, p, designated);
            int market = -1;
            for (int m = 0; m < Dim.Markets; m++) if (designated[m]) { market = m; break; }
            Assert.True(market >= 0, "前提: 少なくとも1市場がUSO指定される");

            Fx sixtyPct = LicenseRules.BpToFx(LawParams.UsoMinCoverageBp);
            long book = NetworkPhysics.RequiredEquipRawFor(sixtyPct.Raw, market);
            M3Fixture.SetEquip(s, 0, market, 0, book, book);
            s.Pool = new Money(1_000_000_000_000_000L);   // 十分なプール（枠で失敗させない）

            TickCtx ctx = new TickCtx
            {
                S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(), OpeningPool = s.Pool,
                Commands = new ICommand[] { new SellEquipment(M3Fixture.Id(s, 0), market, 0, new Money(book)) },
            };
            Tick.T1_ApplyCommands(ctx);

            Assert.Single(ctx.Rejected);
            Assert.Equal(ReasonCode.UsoWithdrawalBlocked, ctx.Rejected[0].Reason);
            Assert.NotEqual(ReasonCode.NotEligible, ctx.Rejected[0].Reason);
        }
    }
}
