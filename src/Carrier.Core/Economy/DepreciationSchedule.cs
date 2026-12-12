using System;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    /// <summary>
    /// 設備の償却予定の輪（セル ＝ 会社×市場×世代ごとに L_dep ＝ 40 ティック。#132 dep_sched・添字 IdxCMG×40 ＋ ティック % 40）。
    /// 着地した取得原価を、そのセルでその期から 40 期の定額（残余は最終期）で配る（economy.md:143・755-760・§5.1・31 §2.1 #5）。
    /// 会社の当期の償却（P-06）と AI の値下げの床は全セルの和。設備の簿価はセルの予定どおりにそのセルから減らす。
    /// 会社で 1 本の予定を取得原価の比でセルへ配っていた頃は、尽きた古い世代のセルに当たる分が m0 から順に載り、都市部の網を食った
    /// （PL 裁定 answer-w3 の W2・タスク 20261116-e1d3e58e）
    /// </summary>
    public static class DepreciationSchedule
    {
        private const int L = EconParams.LDepTicks;
        private const int CellsPerCompany = Dim.Markets * Dim.Gens;

        private static int Slot(int cell, int k) => cell * L + k;
        private static int Now(WorldState s) => s.Tick.Value % L;

        /// <summary>セル（WorldState.IdxCMG）に着地した原価を、この期から 40 期に配る。</summary>
        public static void Add(WorldState s, int cell, Money amount)
        {
            if (amount.Raw <= 0) return;
            long each = amount.Raw / L, last = amount.Raw - each * (L - 1);
            for (int k = 0; k < L; k++)
            {
                int slot = Slot(cell, (s.Tick.Value + k) % L);
                s.DepSched[slot] = new Money(s.DepSched[slot].Raw + (k == L - 1 ? last : each));
            }
        }

        /// <summary>
        /// 経年 <paramref name="ageTicks"/> 期の原価 <paramref name="amount"/> の残りを、この期から 40 − 経年 期に 1 期 ⌊原価/40⌋ ずつ配る（最後の期に端数）。
        /// 配った和は <see cref="AgedRemaining"/>。始まりの自社の古い設備（EstablishedStart の k5）
        /// </summary>
        public static void AddAged(WorldState s, int cell, Money amount, int ageTicks)
        {
            long rest = AgedRemaining(amount.Raw, ageTicks);
            if (rest <= 0) return;
            int n = L - ageTicks;
            long each = amount.Raw / L;
            for (int k = 0; k < n; k++)
            {
                int slot = Slot(cell, (s.Tick.Value + k) % L);
                s.DepSched[slot] = new Money(s.DepSched[slot].Raw + (k == n - 1 ? rest - each * (n - 1) : each));
            }
        }

        /// <summary>経年 ageTicks 期の原価 amount の、償却の残り（簿価）。経年 0 は原価、40 以上は 0</summary>
        public static long AgedRemaining(long amount, int ageTicks)
        {
            if (amount <= 0 || ageTicks >= L) return 0;
            if (ageTicks <= 0) return amount;
            long each = amount / L;
            return amount - each * ageTicks;
        }

        /// <summary>会社の全セルの当期の分を due（市場×世代）へ取り出して空け、その和を返す。</summary>
        public static Money Take(WorldState s, int c, Span<long> due)
        {
            long sum = 0;
            for (int q = 0; q < CellsPerCompany; q++)
            {
                int slot = Slot(c * CellsPerCompany + q, Now(s));
                due[q] = s.DepSched[slot].Raw;
                s.DepSched[slot] = Money.Zero;
                sum += due[q];
            }
            return new Money(sum);
        }

        /// <summary>会社の当期の予定（全セルの和・取り出す前）。</summary>
        public static Money CompanyDue(WorldState s, int c)
        {
            long sum = 0;
            for (int q = 0; q < CellsPerCompany; q++) sum += s.DepSched[Slot(c * CellsPerCompany + q, Now(s))].Raw;
            return new Money(sum);
        }

        /// <summary>市場 m のセルの当期の予定の和（取り出す前）。</summary>
        public static Money MarketDue(WorldState s, int c, int m)
        {
            long sum = 0;
            for (int g = 0; g < Dim.Gens; g++) sum += s.DepSched[Slot(WorldState.IdxCMG(c, m, g), Now(s))].Raw;
            return new Money(sum);
        }

        public static long Pending(WorldState s, int c)
        {
            long sum = 0;
            for (int i = c * CellsPerCompany * L; i < (c + 1) * CellsPerCompany * L; i++) sum += s.DepSched[i].Raw;
            return sum;
        }

        public static long PendingCell(WorldState s, int cell)
        {
            long sum = 0;
            for (int k = 0; k < L; k++) sum += s.DepSched[Slot(cell, k)].Raw;
            return sum;
        }

        /// <summary>
        /// セルの設備の一部を手放したとき（売却・是正の分割）、そのセルの予定を手放した簿価の割合だけ減らす（removed・before は簿価）。
        /// 減らす総額は floor(予定の残り × removed ÷ before) ちょうど（各枠の切り捨ての端数を添字の若い順に載せる）。予定の残り ＝ 簿価なら、手放した後も等しい
        /// </summary>
        public static void Scale(WorldState s, int cell, Money removed, Money before)
        {
            if (removed.Raw <= 0 || before.Raw <= 0) return;
            long pending = PendingCell(s, cell);
            if (pending <= 0) return;
            long total = DivRound.NarrowToInt64(DivRound.Div((Int128)pending * removed.Raw, before.Raw, Rounding.Floor), "DepreciationSchedule.Scale");
            if (total > pending) total = pending;
            long left = total;
            for (int k = 0; k < L; k++)
            {
                int slot = Slot(cell, k);
                long cut = DivRound.NarrowToInt64(DivRound.Div((Int128)s.DepSched[slot].Raw * removed.Raw, before.Raw, Rounding.Floor), "DepreciationSchedule.Scale");
                if (cut > left) cut = left;
                s.DepSched[slot] = new Money(s.DepSched[slot].Raw - cut);
                left -= cut;
            }
            for (int k = 0; k < L && left > 0; k++)
            {
                int slot = Slot(cell, k);
                long cut = s.DepSched[slot].Raw < left ? s.DepSched[slot].Raw : left;
                s.DepSched[slot] = new Money(s.DepSched[slot].Raw - cut);
                left -= cut;
            }
        }

        /// <summary>被取得社の予定を、取得社の同じ市場×世代のセルへ移す。</summary>
        public static void MergeInto(WorldState s, int from, int to)
        {
            for (int q = 0; q < CellsPerCompany; q++)
            for (int k = 0; k < L; k++)
            {
                int a = Slot(to * CellsPerCompany + q, k), b = Slot(from * CellsPerCompany + q, k);
                s.DepSched[a] = new Money(s.DepSched[a].Raw + s.DepSched[b].Raw);
                s.DepSched[b] = Money.Zero;
            }
        }

        public static void Reset(WorldState s, int c)
        {
            for (int i = c * CellsPerCompany * L; i < (c + 1) * CellsPerCompany * L; i++) s.DepSched[i] = Money.Zero;
        }

        /// <summary>開始の世界で、各社の各セルの設備の簿価を新品として 40 期に配る。</summary>
        public static void SeedFromAccounts(WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                Reset(s, c);
                if (!s.CompaniesArr[c].Active) continue;
                for (int q = 0; q < CellsPerCompany; q++) Add(s, c * CellsPerCompany + q, s.Equip[c * CellsPerCompany + q]);
            }
        }
    }
}
