using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// KI-1371/DEC-074/DEC-075: 免許の一意性キーを（保有者, 帯域, 世代）にする。
    /// 同一（帯域, 世代）は別保有者どうしなら複数枚 Active でよく（lot モデル）、
    /// 同一保有者は同一（帯域, 世代）の 2 枚目を得ない。合併移転は無条件（DEC-075）。
    /// </summary>
    public sealed class Ki1371Tests
    {
        private static readonly AuctionParams P = AuctionParams.Default;

        /// <summary>同一（帯域, 世代）の 2 ロットが別々の落札者に付与される（DEC-074 の核）。</summary>
        [Fact]
        public void Settle_TwoLotsSameBandAndGen_GoToTwoDifferentWinners()
        {
            WorldState s = M3AuctionFixture.Create();
            const int band = 2, gen = 9;                    // 未使用の (band, gen)（フィクスチャの帯域 5 と衝突しない）
            const int top = 0, second = 1, loser = 2;        // いずれも既存事業者（開放プール適格）

            Money reserve = new Money(500_000_000L);
            M3AuctionFixture.MakeLot(s, PoolKind.Normal, reserve, Money.Zero, band: band, gen: gen);
            M3AuctionFixture.MakeLot(s, PoolKind.Normal, reserve, Money.Zero, band: band, gen: gen);

            s.Bids[top] = new Money(900_000_000L);
            s.Bids[second] = new Money(800_000_000L);
            s.Bids[loser] = reserve;                         // 3 人目の有効入札（INV-LOT の分母を満たす）

            var ledger = new LedgerBuffer();
            var events = new EventBuffer();
            AuctionSettlement.Settle(s, P, band, ledger, events);

            var topId = new EntityId(top + 1);
            var secondId = new EntityId(second + 1);
            Assert.True(HoldsActiveLicense(s, topId, band, gen), "最高値入札者が免許を得ていない");
            Assert.True(HoldsActiveLicense(s, secondId, band, gen),
                "DEC-074（per-holder key）により、別保有者の 2 枚目も同一 (band, gen) の免許を得ること");

            var r = new VerifyResult();
            VerifyRegulation.CheckLicenseHolding(s, r);
            Assert.Empty(r.Violations);
        }

        /// <summary>同一保有者は競売で 2 枚目を得ない（既存の Active を per-holder ガードが繰越に回す）。</summary>
        [Fact]
        public void Settle_IncumbentAlreadyHoldingTheBandAndGen_DoesNotWinASecondLicense_LotCarried()
        {
            WorldState s = M3AuctionFixture.Create();
            const int incumbent = 0;
            const int band = M3AuctionFixture.IncumbentBand, gen = 0;   // c=0 は既に (band=5, gen=0) を保有

            var incumbentId = new EntityId(incumbent + 1);
            Assert.True(HoldsActiveLicense(s, incumbentId, band, gen), "前提: フィクスチャの初期保有が崩れている");

            Money reserve = new Money(500_000_000L);
            M3AuctionFixture.MakeLot(s, PoolKind.Normal, reserve, Money.Zero, band: band, gen: gen);
            s.Bids[incumbent] = reserve;

            var ledger = new LedgerBuffer();
            var events = new EventBuffer();
            int licenseCountBefore = s.Licenses.Count;
            AuctionSettlement.Settle(s, P, band, ledger, events);

            Assert.Equal(licenseCountBefore, s.Licenses.Count);   // 新規免許が発行されていない

            bool charged = false;
            for (int i = 0; i < ledger.Count; i++)
            {
                ref readonly JournalEntry e = ref ledger.At(i);
                if (e.Company == incumbentId && e.Fs == FsCode.S6) charged = true;
            }
            Assert.False(charged, "2 枚目を得られないのに落札代金を取られている");

            bool unsold = false;
            foreach (GameEvent e in events.Items)
                if (e is AuctionEvent.AuctionUnsold au && au.Band == band && au.Pool == PoolKind.Normal) unsold = true;
            Assert.True(unsold, "占有中の (band, gen) のロットが未落札で繰越されていない");
        }

        /// <summary>合併移転で同一保有者が同一（帯域, 世代）を 2 枚持っても Verify は赤にならない（DEC-075）。</summary>
        [Fact]
        public void Merger_AcquirerEndsUpWithTwoLicensesOfSameBandAndGen_VerifyStaysClean()
        {
            WorldState s = M4PoolFixture.Create();
            License target = s.Licenses[1];
            target.Band = s.Licenses[0].Band;               // 譲渡先（licenses[0] の保有者）と同一 (band, gen) にする
            s.Licenses[1] = target;

            EntityId acquirer = s.Licenses[0].Holder;
            var ev = new EventBuffer();
            bool ok = LicenseTransfer.Transfer(s, target.Id, acquirer, ev);
            Assert.True(ok);

            int acquirerActiveCount = 0;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Holder == acquirer && l.Band == s.Licenses[0].Band && l.Gen == s.Licenses[0].Gen
                    && LicenseRules.IsActive(l.Status))
                    acquirerActiveCount++;
            }
            Assert.Equal(2, acquirerActiveCount);            // 同一保有者が同一 (band, gen) を 2 枚持つ

            var r = new VerifyResult();
            VerifyRegulation.CheckLicenseHolding(s, r);
            Assert.Empty(r.Violations);
        }

        private static bool HoldsActiveLicense(WorldState s, EntityId holder, int band, int gen)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder == holder && lic.Band == band && lic.Gen == gen
                    && LicenseRules.IsActive(lic.Status))
                    return true;
            }
            return false;
        }
    }
}
