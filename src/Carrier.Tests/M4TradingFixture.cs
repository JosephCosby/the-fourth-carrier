using System;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;

namespace Carrier.Tests
{
    /// <summary>
    /// M4（取引制限・資本政策取引・IPO）の検査用の最小世界。
    /// **他担当の fixture（`M2Fixture`・`M3Fixture`・`M3AuctionFixture`）には触れない。**
    /// </summary>
    internal static class M4TradingFixture
    {
        public const int Player = 0;
        public const long Shares = 1_000_000;          // S
        public const long Friendly = 400_000;          // F^s → φ = 60% ≥ φ_min
        public const long PriceCu = 1_000;             // P̂
        public const long PoolCu = 100_000_000_000;    // プールは厚めに置く（数量制約を主役にしない）
        public const long CashCu = 100_000_000_000;

        /// <summary>上場済みのプレイヤー会社を持つ世界。</summary>
        public static WorldState Listed(long seed = 1, int tick = 0)
        {
            var s = Unlisted(seed, tick);
            s.S[Player] = Shares;
            s.FriendlyShares[Player] = Friendly;
            s.ListedSince = new TickIndex(0);
            s.PHat[Player] = new Money(PriceCu);
            FillPriceHist(s, Player, PriceCu, vol: 0, count: 4);
            return s;
        }

        /// <summary>未上場（IPO の検査用）。</summary>
        public static WorldState Unlisted(long seed = 1, int tick = 0)
        {
            var s = new WorldState { MasterSeed = seed, NextEntityId = 1 };
            for (int c = 0; c < Dim.Companies; c++)
                s.CompaniesArr[c] = new Company
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Kind = c == Player ? CompanyKind.Player : CompanyKind.Ai,
                    Listed = c >= 1 && c <= 3,
                    Active = true,
                    EntryTick = new TickIndex(0),
                };
            for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(CashCu);
            s.Pool = new Money(PoolCu);
            s.Tick = new TickIndex(tick);
            s.Phase = new Phase(((tick % 20) + 20) % 20);
            return s;
        }

        public static EntityId Id(WorldState s, int slot) => s.CompaniesArr[slot].Id;

        /// <summary>`#47 price_hist` に `count` 件書く（`R_t` の入力）。</summary>
        public static void FillPriceHist(WorldState s, int c, long price, long vol, int count)
        {
            for (int i = 0; i < count; i++) PushPrice(s, c, price, vol);
        }

        public static void PushPrice(WorldState s, int c, long price, long vol)
        {
            int head = s.PriceHistHead[c];
            s.PriceHistPrice[c * Dim.RingLen + head] = new Money(price);
            s.PriceHistVol[c * Dim.RingLen + head] = vol;
            s.PriceHistHead[c] = (head + 1) % Dim.RingLen;
        }

        /// <summary>事象確定ティック `te` のブラックアウトを `#74` へ OR 合成する。</summary>
        public static void PlaceBlackout(WorldState s, int te, int lBo = 3)
            => TradingBlackout.Contribute(s.BlackoutSet, new TickIndex(te), lBo);

        public static void ClearBlackout(WorldState s)
        {
            for (int i = 0; i < s.BlackoutSet.Length; i++) s.BlackoutSet[i] = false;
        }

        /// <summary>有効な発行承認枠を `t` の時点で使える状態にする（付議 → `D_auth` 経過）。</summary>
        public static void GrantAuth(WorldState s, long shares, TickIndex proposeAt, in CapitalParams p)
        {
            s.AuthRemaining = shares;
            s.AuthPendingTick = proposeAt;
            s.AuthExpiry = new TickIndex(proposeAt.Value + p.DAuth + p.AuthValidity);
        }

        /// <summary>指定科目の仕訳合計（借方正）。</summary>
        public static Money Sum(LedgerBuffer buf, Account a)
        {
            Money t = Money.Zero;
            for (int i = 0; i < buf.Count; i++) if (buf.At(i).Account == a) t += buf.At(i).Amount;
            return t;
        }

        /// <summary>指定 FsCode の現金脚（A-01／A-02／A-11）の合計。</summary>
        public static Money CashSum(LedgerBuffer buf, FsCode fs)
        {
            Money t = Money.Zero;
            for (int i = 0; i < buf.Count; i++)
            {
                JournalEntry e = buf.At(i);
                if (e.Fs == fs && AccountInfo.IsCashAccount(e.Account)) t += e.Amount;
            }
            return t;
        }

        /// <summary>全仕訳の借方正合計（I-1 の即時版。0 でなければ貸借が合っていない）。</summary>
        public static Money TrialBalance(LedgerBuffer buf)
        {
            Money t = Money.Zero;
            for (int i = 0; i < buf.Count; i++) t += buf.At(i).Amount;
            return t;
        }

        /// <summary>会社の現金（A-01）の増減だけを取り出す。</summary>
        public static Money CompanyCashDelta(LedgerBuffer buf, EntityId co)
        {
            Money t = Money.Zero;
            for (int i = 0; i < buf.Count; i++)
            {
                JournalEntry e = buf.At(i);
                if (e.Company == co && e.Account == Account.A01_Cash) t += e.Amount;
            }
            return t;
        }

        /// <summary>プール（A-11）の増減。</summary>
        public static Money PoolDelta(LedgerBuffer buf)
        {
            Money t = Money.Zero;
            for (int i = 0; i < buf.Count; i++)
                if (buf.At(i).Account == Account.A11_AiInvestorPoolCash) t += buf.At(i).Amount;
            return t;
        }

        /// <summary>(A) の取引記録を直接置く（照合アルゴリズムの単体検査用）。</summary>
        public static void Rec(WorldState s, int tick, TradeKind kind, EntityId issuer, long qty, long unit)
            => TradingShortSwing.Record(s, new TickIndex(tick), kind, issuer, qty, new Money(unit));

        /// <summary>IPO の公開指標（`32` §11.2 の網羅列挙）を素直な値で組む。</summary>
        public static IpoPublicInputs IpoInputs(long s = 1_000_000, long nIpo = 600_000,
                                                long poolK = 100_000_000_000,
                                                long equity = 800_000_000, long ni4 = 80_000_000,
                                                long rev4 = 400_000_000, long reBps = 900)
            => new IpoPublicInputs
            {
                Revenue4 = new Money(rev4),
                Ebitda4 = new Money(rev4 / 4),
                NetIncome4 = new Money(ni4),
                Equity = new Money(equity),
                Debt = new Money(200_000_000),
                CashAndEquivalents = new Money(100_000_000),
                Subscribers = 500_000,
                Arpu = new Money(800),
                ChurnBps = 200,
                QualityIndexBps = 6_000,
                RfBps = 200,
                ErpBps = 700,
                ReBps = reBps,
                PiBps = 150,
                GdpIndexBps = 10_000,
                PoolK = new Money(poolK),
                S = s,
                NIpo = nIpo,
            };
    }
}
