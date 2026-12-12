using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    public sealed class Ki022Ki023Ki025Ki027AuctionTests
    {
        // ══════════════════════════════════════════════════════════════════
        //  KI-022: 難易度「過酷」のティアシフトがオークション付与経路に未適用
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public void Ki022_HarshDifficulty_ShiftsAnnounceTier()
        {
            WorldState s = M3AuctionFixture.Create();   // Regime=LIB → TierCov[LIB]=TierLow(0)
            s.Difficulty = Difficulty.Harsh;

            var ev = new EventBuffer();
            AuctionAnnounce.Announce(s, AuctionParams.Default, ev);

            var announced = ev.Items.OfType<AuctionEvent.AuctionAnnounced>().Single();
            Assert.Equal(AuctionParams.TierMid, announced.Tier);   // 低(0)+過酷シフト(+1)=中(1)
        }

        [Fact]
        public void Ki022_StandardDifficulty_DoesNotShiftAnnounceTier()
        {
            WorldState s = M3AuctionFixture.Create();
            s.Difficulty = Difficulty.Standard;

            var ev = new EventBuffer();
            AuctionAnnounce.Announce(s, AuctionParams.Default, ev);

            var announced = ev.Items.OfType<AuctionEvent.AuctionAnnounced>().Single();
            Assert.Equal(AuctionParams.TierLow, announced.Tier);   // 標準ではシフト無し（陽性対照）
        }

        // ══════════════════════════════════════════════════════════════════
        //  KI-023: 免許更新が敗者復活判定と混同
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public void Ki023_LicenseRenewal_DoesNotSuppressLossRecovery()
        {
            WorldState s = M3AuctionFixture.Create();
            s.Tick = new TickIndex(50);
            var playerCo = new EntityId(1);

            var lic = new License
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Holder = playerCo,
                Status = LicenseStatus.Active,
                Band = 3,
                Gen = 2,
                Expiry = s.Tick,                       // 更新審査の到来ティックちょうど
                Tier = AuctionParams.TierLow,
                Milestones = LicenseRules.MakeMilestones(new TickIndex(0), AuctionParams.TierLow),
                VPubFrozen = new Money(1_000_000_000L),
                GrantedTick = new TickIndex(0),
                CurrentSanctionStep = 0,
                SanctionEnteredTick = new TickIndex(0),
                ViolationsAtStep4Entry = 0,
            };
            for (int i = 0; i < lic.Milestones.Length; i++)
            {
                Milestone m = lic.Milestones[i];
                m.Met = true;
                lic.Milestones[i] = m;
            }
            s.Licenses.Add(lic);
            int licIdx = s.Licenses.Count - 1;   // ★M3AuctionFixture が既存事業者 5 枚を先に積む
            s.Cash[0] = new Money(1_000_000_000_000L);

            var ledger = new LedgerBuffer();
            var ev = new EventBuffer();
            LawParams p = LawModule.ParamsFor(s.Difficulty);
            RenewalDenial denial = LicenseRenewalReview.Review(s, licIdx, p, lic.VPubFrozen, false, ledger, ev);
            Assert.Equal(RenewalDenial.None, denial);                       // 前提: 実際に更新された
            Assert.Equal(s.Tick.Value, s.Licenses[licIdx].GrantedTick.Value);   // 更新でも GrantedTick が動く（混同の種）

            // プレイヤーは本ラウンドで入札したが、落札できるロットが無い（敗北）。
            s.Bids[AuctionValuation.PlayerSlot] = new Money(2_000_000_000L);

            AuctionSettlement.Settle(s, AuctionParams.Default, band: 0, ledger, ev);

            Assert.True(s.AuctionLossRecovery.LossTick.HasValue,
                "更新を落札と混同し、敗者復活（A-20）の起算が起きなかった");
            Assert.Equal(s.Tick.Value, s.AuctionLossRecovery.LossTick!.Value.Value);
        }

        /// <summary>陽性対照: 本ティックに実際に落札したなら敗者復活を起算しない。</summary>
        [Fact]
        public void Ki023_PlayerWinsThisTick_DoesNotTriggerLossRecovery()
        {
            WorldState s = M3AuctionFixture.Create();
            M3AuctionFixture.MakeLot(s, PoolKind.Normal, reserve: new Money(1_000_000), k: new Money(0), band: 0);
            s.Bids[AuctionValuation.PlayerSlot] = new Money(1_000_000);

            var ledger = new LedgerBuffer();
            var ev = new EventBuffer();
            AuctionSettlement.Settle(s, AuctionParams.Default, band: 0, ledger, ev);

            var playerCo = new EntityId(AuctionValuation.PlayerSlot + 1);
            Assert.Contains(ev.Items, e => e is AuctionEvent.AuctionResult r && r.Company == playerCo);
            Assert.False(s.AuctionLossRecovery.LossTick.HasValue,
                "プレイヤーが落札したのに敗者復活の起算が起きた");
        }

        // ══════════════════════════════════════════════════════════════════
        //  KI-025: 決済不能判定が同ティック解放保証金を含まない
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public void Ki025_Insolvency_IncludesOwnSameTickReleasedBond()
        {
            WorldState s = M3AuctionFixture.Create();
            const int w = 4;   // 既存事業者（開放プール適格）
            M3AuctionFixture.MakeLot(s, PoolKind.Normal, reserve: new Money(1_000_000), k: new Money(0), band: 0);

            s.Bids[w] = new Money(1_000_000);                  // reserve ちょうど（唯一の有効入札）
            s.Cash[w] = new Money(900_000);                    // 現金単体では pClear(=1,000,000) に不足
            s.BidBondLocked[w] = AuctionBidding.Bond(AuctionParams.Default, s.Bids[w]);   // 150,000

            var ledger = new LedgerBuffer();
            var ev = new EventBuffer();
            AuctionSettlement.Settle(s, AuctionParams.Default, band: 0, ledger, ev);

            var winnerCo = new EntityId(w + 1);
            Assert.Contains(ev.Items, e => e is AuctionEvent.AuctionResult r && r.Company == winnerCo);
            Assert.DoesNotContain(ev.Items, e => e is AuctionEvent.BidderSuspended bs && bs.Company == winnerCo);
        }

        [Fact]
        public void Ki025_Insolvency_StillDefaultsWhenBondAlsoInsufficient()
        {
            WorldState s = M3AuctionFixture.Create();
            const int w = 4;
            M3AuctionFixture.MakeLot(s, PoolKind.Normal, reserve: new Money(1_000_000), k: new Money(0), band: 0);

            s.Bids[w] = new Money(1_000_000);
            s.Cash[w] = new Money(100_000);                    // 現金＋保証金でも不足（150,000+100,000<1,000,000）
            s.BidBondLocked[w] = AuctionBidding.Bond(AuctionParams.Default, s.Bids[w]);

            var ledger = new LedgerBuffer();
            var ev = new EventBuffer();
            AuctionSettlement.Settle(s, AuctionParams.Default, band: 0, ledger, ev);

            var co = new EntityId(w + 1);
            Assert.Contains(ev.Items, e => e is AuctionEvent.BidderSuspended bs && bs.Company == co);   // 陽性対照
        }

        // ══════════════════════════════════════════════════════════════════
        //  KI-027: 臨時オークションに MaybeSpawnEntrant 未呼出
        // ══════════════════════════════════════════════════════════════════

        [Fact]
        public void Ki027_ExtraordinaryAnnounce_CallsMaybeSpawnEntrant()
        {
            WorldState s = M3AuctionFixture.Create();
            const int band = 3;   // 通常帯域（BandOf(0)=0）と衝突しない帯域
            s.Tick = new TickIndex(18);   // phase 18 ＝ 臨時 Announce
            s.ExtraordinaryPending[band] = true;
            s.EntrantsUsed = 0;

            for (int c = 5; c <= 6; c++)
            {
                Company co = s.CompaniesArr[c];
                co.Active = false; co.EverHeldLicense = false; s.CompaniesArr[c] = co;
            }

            s.CarriedLots.Add(new Lot
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Band = band, Gen = 2, PoolKind = PoolKind.SetAside,
                VPub = new Money(400_000_000_000L), Reserve = new Money(1_000_000),
                Tier = AuctionParams.TierLow, KBuildout = new Money(100),
            });

            var ledger = new LedgerBuffer();
            var ev = new EventBuffer();
            AuctionEngine.Step(s, AuctionParams.Default, ledger, ev);

            Assert.Contains(ev.Items, e => e is AuctionEvent.EntrantAdmitted a && a.Band == band);
        }
    }
}
