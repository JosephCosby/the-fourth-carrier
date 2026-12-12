using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// KI-1312: 1 回の決済で 2 人以上の落札者が出たとき（Normal と SetAside が同一（帯域, 世代）を
    /// 同時に決済する — AUC-4「N_lots ≥ 2」により通常起こりうる局面）、2 人目以降は代金だけ払い
    /// 免許を得られなかった（`Law.LicenseGrant.Grant` が旧・全体一意性ガードにより静かに
    /// `EntityId.None` を返すのに、`AuctionSettlement.SettlePool` がその戻り値を見ず記帳と
    /// `AuctionResult`（勝利）事象を先に確定させていたため）。
    /// b55 の是正は REG-LIC-safe な暫定実装（`Licensing.Grant` の一意性キーは変えず、
    /// `SettlePool` 側で保有者を問わず同一（帯域, 世代）の Active 免許があれば未落札で繰越）だった
    /// （KI-1371）。DEC-074/DEC-075 が一意性キーを per-holder（保有者, 帯域, 世代）へ改め、
    /// 別保有者どうしが同一（帯域, 世代）を分け合うことを正本どおりの姿とした結果、本シナリオ
    /// （incumbent と entrant が別保有者）は両者とも代金を払い免許を得るのが正しい挙動になった。
    /// 「代金だけ払い何も得ない」という KI-1312 の本体不具合が再発しないことは、両者が代金と免許を
    /// 対で得ている（片方だけ課金されない）ことで検証する。同一保有者が 2 枚目を拒否される経路は
    /// `Ki1371Tests`。
    /// </summary>
    public sealed class Ki1312Tests
    {
        private static readonly AuctionParams P = AuctionParams.Default;
        private const int Band = 1;
        private const int Gen = 9;

        [Fact]
        public void Settle_TwoWinnersOfSameBandAndGenDifferentHolders_BothPayAndBothLicensed()
        {
            WorldState s = M3AuctionFixture.Create();

            // c=0: 既存事業者（開放プール適格）。c=5: 参入候補（set-aside 適格。フィクスチャ既定で EverHeldLicense=false）。
            const int incumbent = 0;
            const int entrant = 5;

            Money normalReserve = new Money(500_000_000L);
            Money setAsideReserve = new Money(300_000_000L);
            M3AuctionFixture.MakeLot(s, PoolKind.Normal, normalReserve, Money.Zero, band: Band, gen: Gen);
            M3AuctionFixture.MakeLot(s, PoolKind.SetAside, setAsideReserve, Money.Zero, band: Band, gen: Gen);

            s.Bids[incumbent] = normalReserve;
            s.Bids[entrant] = setAsideReserve;

            var ledger = new LedgerBuffer();
            var events = new EventBuffer();
            AuctionSettlement.Settle(s, P, Band, ledger, events);

            var incumbentId = new EntityId(incumbent + 1);
            var entrantId = new EntityId(entrant + 1);

            Assert.True(HoldsActiveLicense(s, incumbentId, Band, Gen),
                "開放プールの落札者は免許を得ること");
            Assert.True(HoldsActiveLicense(s, entrantId, Band, Gen),
                "DEC-074/075（per-holder key）により、別保有者の set-aside 側も同一 (band, gen) の免許を得ること");

            // 両者とも落札代金（FsCode.S6）を取られていること——片方だけ課金されない（KI-1312 の再発なし）。
            bool incumbentCharged = false, entrantCharged = false;
            for (int i = 0; i < ledger.Count; i++)
            {
                ref readonly JournalEntry e = ref ledger.At(i);
                if (e.Fs != FsCode.S6) continue;
                if (e.Company == incumbentId) incumbentCharged = true;
                if (e.Company == entrantId) entrantCharged = true;
            }
            Assert.True(incumbentCharged, "incumbent の落札代金（S6）が記帳されていない");
            Assert.True(entrantCharged, "entrant の落札代金（S6）が記帳されていない —— 免許を得たのに無課金");

            // 落札失敗（デフォルト）としても扱われないこと。
            bool entrantSuspended = false, entrantLotReturned = false;
            int resultCount = 0, unsoldSetAsideCount = 0;
            foreach (GameEvent e in events.Items)
            {
                if (e is AuctionEvent.BidderSuspended bs && bs.Company == entrantId) entrantSuspended = true;
                if (e is AuctionEvent.LotReturnedToRegulator) entrantLotReturned = true;
                if (e is AuctionEvent.AuctionResult ar && ar.Band == Band) resultCount++;
                if (e is AuctionEvent.AuctionUnsold au && au.Band == Band && au.Pool == PoolKind.SetAside)
                    unsoldSetAsideCount = au.CarriedLots;
            }
            Assert.False(entrantSuspended, "資金不足のデフォルトではないので入札停止（AUC-8c）は発生しないこと");
            Assert.False(entrantLotReturned, "デフォルト経路（OnSettlementFailure）を通っていないこと");
            Assert.Equal(2, resultCount);
            Assert.Equal(0, unsoldSetAsideCount);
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
