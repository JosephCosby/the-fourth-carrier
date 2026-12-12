using System;
using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Tests
{
    /// <summary>
    /// M3（規制・免許・独禁）の検査用の最小世界。
    /// **M2 の `M2Fixture` には触れない**（別担当のファイルであり追記のみが許される）。
    /// </summary>
    internal static class M3Fixture
    {
        public const long Bp = 10_000;

        public static WorldState New(long seed = 1)
        {
            var s = new WorldState { MasterSeed = seed, NextEntityId = 1 };
            for (int c = 0; c < Dim.Companies; c++)
                s.CompaniesArr[c] = new Company
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Kind = c == 0 ? CompanyKind.Player : CompanyKind.Ai,
                    Listed = c >= 1 && c <= 3,      // 上場 AI 競合は常に 3 社（FR-601）
                    Active = true,
                    EntryTick = new TickIndex(0),
                };
            // 人口（POP_m ＝ Σ_g N[m,g]）
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    s.N[WorldState.IdxMS(m, g)] = 1_000_000;
            for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(10_000_000);
            s.Regime = Regime.IND;
            return s;
        }

        public static EntityId Id(WorldState s, int slot) => s.CompaniesArr[slot].Id;

        /// <summary>加入者をセグメント 0 に置く（マーケット単位の集計だけを見る検査のため）。</summary>
        public static void SetSubs(WorldState s, int slot, int m, long n)
        {
            s.SubN[WorldState.IdxCMS(slot, m, 0)] = n;
            s.SubN[WorldState.IdxCMS(slot, m, 1)] = 0;
            s.SubN[WorldState.IdxCMS(slot, m, 2)] = 0;
        }

        public static void SetPrice(WorldState s, int slot, int m, long price)
        {
            for (int g = 0; g < Dim.Segments; g++) s.P[WorldState.IdxCMS(slot, m, g)] = new Money(price);
        }

        public static void SetCovBp(WorldState s, int slot, int m, long bp)
            => s.Cov[WorldState.IdxCM(slot, m)] = LicenseRules.BpToFx(bp);

        public static void SetCovAll(WorldState s, int slot, long bp)
        {
            for (int m = 0; m < Dim.Markets; m++) SetCovBp(s, slot, m, bp);
        }

        public static void SetEquip(WorldState s, int slot, int m, int gen, long cost, long book)
        {
            s.EquipCost[WorldState.IdxCMG(slot, m, gen)] = new Money(cost);
            s.Equip[WorldState.IdxCMG(slot, m, gen)] = new Money(book);
            s.Stations[WorldState.IdxCMG(slot, m, gen)] = new Money(book);   // 局の物量（r6）
        }

        /// <summary>免許を 1 枚付与する（`LicenseGrant` を通す ＝ 実装経路そのもの）。</summary>
        public static EntityId Grant(WorldState s, int slot, int band, int gen, int tier, long vPub)
            => LicenseGrant.Grant(s, band, gen, tier, new Money(vPub), Id(s, slot), new EventBuffer());

        /// <summary>全社に免許を配る（presence の免許条件を満たすため）。</summary>
        public static void GrantAll(WorldState s, int tier = 0, long vPub = 1_000_000)
        {
            for (int c = 0; c < Dim.Companies; c++) Grant(s, c, c, 0, tier, vPub);
        }

        public static LawParams P() => LawParams.ForDifficulty(Difficulty.Standard);

        public static (LedgerBuffer Buf, EventBuffer Ev) Buffers()
            => (new LedgerBuffer(), new EventBuffer());

        /// <summary>指定科目の仕訳合計（借方正）。</summary>
        public static Money Sum(LedgerBuffer buf, Account a)
        {
            Money t = Money.Zero;
            for (int i = 0; i < buf.Count; i++) if (buf.At(i).Account == a) t += buf.At(i).Amount;
            return t;
        }

        /// <summary>指定 FsCode の現金脚の合計。</summary>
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

        public static int CountEvents<T>(EventBuffer ev) where T : GameEvent
        {
            int n = 0;
            for (int i = 0; i < ev.Items.Count; i++) if (ev.Items[i] is T) n++;
            return n;
        }

        /// <summary>ティックを進める（本担当の段だけを回す軽量ループ。`Tick.Run` は他担当の段を含む）。</summary>
        public static void Advance(WorldState s, LawParams p, LedgerBuffer buf, EventBuffer ev, int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                LawModule.StepT6(s, p, ev);
                LawModule.StepT8(s, p, buf, ev);
                s.Tick = new TickIndex(s.Tick.Value + 1);
                s.Phase = new Phase(s.Tick.Value % 20);
            }
        }
    }
}
