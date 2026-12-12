using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;

namespace Carrier.Tests
{
    public static class M3AuctionFixture
    {
        public const int Companies = Dim.Companies;
        public const int PlayerSlot = 0;
        /// <summary>免許保有歴あり（開放プール適格）のスロット: 0〜4。</summary>
        public const int LastIncumbent = 4;

        public const int IncumbentBand = 5;
        /// <summary>1 マーケット × 1 セグメントの加入可能人口。</summary>
        public const long PopPerCell = 1_000_000;
        public const long BasePriceRaw = 30_000;

        public static WorldState Create(long seed = 1234)
        {
            var s = WorldState.CreateMinimal(seed);
            s.Tick = new TickIndex(0);
            s.Phase = new Phase(0);
            s.Difficulty = Difficulty.Standard;
            s.Regime = Regime.LIB;
            s.Stage = Stage.Growth;
            s.CurrentGen = 2;
            s.AuctionIndex = 0;                 // BandOf(0) = 0
            s.SetasideTriggerActive = false;
            s.EntrantsUsed = 0;

            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    s.N[WorldState.IdxMS(m, g)] = PopPerCell;

            for (int c = 0; c < Companies; c++)
            {
                // 価格は会社ごとに僅かに変える（V_i を相異にし、タイブレークの検査を意味あるものにする）
                long price = BasePriceRaw + c * 100;
                for (int m = 0; m < Dim.Markets; m++)
                    for (int g = 0; g < Dim.Segments; g++)
                    {
                        s.P[WorldState.IdxCMS(c, m, g)] = new Money(price);
                        s.SubN[WorldState.IdxCMS(c, m, g)] = 50_000 + c * 1_000;
                    }
                s.Cash[c] = new Money(200_000_000_000L);
                s.Undrawn[c] = new Money(100_000_000_000L);
                // 各市場で低い段の最終マイルストーンの被覆に届く設備を持たせる。AI の私的価値は網を張り足す額（会社別の K_buildout・answer-cash2 の W1 の 2）を引くので、
                // 設備 0 のままだと AI が入札せず、競りの仕組みの試験が成り立たない。設備は第 1 世代に置く
                for (int m = 0; m < Dim.Markets; m++)
                {
                    s.Equip[WorldState.IdxCMG(c, m, 0)] = new Money(NetworkPhysics.RequiredEquipRawFor(AuctionLicenseTerms.FinalTargetCov(AuctionParams.TierLow).Raw, m));
                    s.Stations[WorldState.IdxCMG(c, m, 0)] = new Money(NetworkPhysics.RequiredEquipRawFor(AuctionLicenseTerms.FinalTargetCov(AuctionParams.TierLow).Raw, m));   // 局の物量（r6）
                }
                s.BidBondLocked[c] = Money.Zero;
                s.Bids[c] = Money.Zero;
                s.BidCap[c] = Money.Zero;       // #78 の既定値（プレイヤーの事前内部決定。未設定 ＝ 0）

                Company co = s.CompaniesArr[c];
                co.Active = true;
                co.EverHeldLicense = c <= LastIncumbent;   // 0〜4 は既存事業者・5〜6 は参入候補
                s.CompaniesArr[c] = co;
            }

            for (int c = 0; c <= LastIncumbent; c++)
                s.Licenses.Add(new License
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Holder = new EntityId(c + 1),
                    Status = LicenseStatus.Active,
                    Band = IncumbentBand, Gen = c,
                    Expiry = new TickIndex(400),
                    Tier = AuctionParams.TierLow,
                    Milestones = AuctionLicenseTerms.MakeMilestones(new TickIndex(0), AuctionParams.TierLow),
                    VPubFrozen = Money.Zero,
                    GrantedTick = new TickIndex(-100),   // 直近落札ではない（AUC-10 (b)）
                });
            return s;
        }

        public static void CloseBondAccounts(WorldState s, LedgerBuffer buf)
        {
            for (int i = 0; i < buf.Count; i++)
            {
                ref readonly JournalEntry e = ref buf.At(i);
                int c = e.Company.Value - 1;
                if (c < 0 || c >= Dim.Companies) continue;
                if (e.Account == Account.A01_Cash) s.Cash[c] += e.Amount;
                else if (e.Account == Account.A02_RestrictedCashBidBond) s.BidBondLocked[c] += e.Amount;
            }
            buf.Clear();
        }

        /// <summary>会社 c の加入者を他社の合計の 2 倍にし、全国シェアを 2/3 にする（AUC-6 は支配的な単独入札者だけに発動する）</summary>
        public static void MakeDominant(WorldState s, int c)
        {
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                {
                    long others = 0;
                    for (int o = 0; o < Dim.Companies; o++) if (o != c) others += s.SubN[WorldState.IdxCMS(o, m, g)];
                    s.SubN[WorldState.IdxCMS(c, m, g)] = others * 2;
                }
        }

        /// <summary>
        /// 自社を競りから外す。入札しない自社も INV-LOT の資格者に数えるので、残すと有効入札がロット以下になり全員が R で落札する（AUC-5・AUC-9）。
        /// 第二価格・決済不能・繰り上げなしの試験は、資格者が全員入札して 1 者が負ける形で組む
        /// </summary>
        public static void DropPlayer(WorldState s)
        {
            Company p = s.CompaniesArr[PlayerSlot];
            p.Active = false;
            s.CompaniesArr[PlayerSlot] = p;
        }

        /// <summary>ロット 1 枚を直接置く（受理判定の単体検査用）。</summary>
        public static Lot MakeLot(WorldState s, PoolKind pool, Money reserve, Money k, int band = 0, int gen = 2)
        {
            var lot = new Lot
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Band = band, Gen = gen, PoolKind = pool,
                VPub = new Money(400_000_000_000L),
                Reserve = reserve, Tier = AuctionParams.TierLow, KBuildout = k,
            };
            s.ActiveLots.Add(lot);
            return lot;
        }

        /// <summary>会社別・勘定別の仕訳合計（順序に依存しない比較のため）。</summary>
        public static long[] LedgerTotals(LedgerBuffer buf)
        {
            var t = new long[Dim.Companies * 64];
            for (int i = 0; i < buf.Count; i++)
            {
                ref readonly JournalEntry e = ref buf.At(i);
                int c = e.Company.Value - 1;
                if (c < 0 || c >= Dim.Companies) continue;
                t[c * 64 + (int)e.Account % 64] += e.Amount.Raw;
            }
            return t;
        }
    }
}
