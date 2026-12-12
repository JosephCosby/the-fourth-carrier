using System;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    public static class NetworkPhysics
    {
        /// <summary>`area_m` ［km²・確定］。`docs/core/balance-sheet.md` §1.10 の表。合計 32,000 km²。</summary>
        private static readonly long[] AreaKm2 = { 1600, 3200, 4800, 6400, 8000, 8000 };

        /// <summary>`a_cell = 1.60 km²／セル`（`docs/core/balance-sheet.md` §1.10 #7）。分数で保持する（浮動小数点は C9 で禁止）。</summary>
        public const long ACellNum = 160, ACellDen = 100;

        /// <summary>`C_new(G_0) = 2.249×10^7 CU／セル`（`docs/core/balance-sheet.md` §1.10 #9）。</summary>
        public const long CNewG0 = 22_490_000L;

        /// <summary>`area_m` ［km²］。目録・検査から読むために公開する。</summary>
        public static long AreaOf(int market)
        {
            if (market < 0 || market >= Dim.Markets)
                throw new ArgumentOutOfRangeException(nameof(market), market, "market ∉ [0, Dim.Markets)");
            return AreaKm2[market];
        }

        /// <summary>
        /// `必要セル数(m) = ⌈ area_m / a_cell ⌉`（`docs/core/economy.md` §4.5.1 (1)［確定］）。
        /// **マーケットごとの定数**であり `t`・`G`・加入者数に依存しない。
        /// </summary>
        public static long RequiredCells(int market)
            => DivRound.NarrowToInt64(
                   DivRound.Div((Int128)AreaOf(market) * ACellDen, (Int128)ACellNum, Rounding.Ceiling),
                   "NetworkPhysics.RequiredCells");

        /// <summary>
        /// **被覆率の分母 `D_m = 必要セル数(m) × C_new(G_0)`［CU］。**
        /// **`cov = 1.0` に要する設備簿価の合計**そのものである。
        /// </summary>
        public static long CoverageDenominatorRaw(int market)
            => DivRound.NarrowToInt64(
                   (Int128)RequiredCells(market) * CNewG0, "NetworkPhysics.CoverageDenominatorRaw");

        /// <summary>
        /// **順写像（正本）**: 設備簿価の合計［CU］→ 被覆率 `Fx`。
        /// `cov = min(1, Σ_g Equip / D_m)`（`docs/core/economy.md` §4.5 の `min(1, ·)` を含む）。
        ///
        /// **丸めは `Floor`** —— 被覆は義務の達成判定に使われる量であり、
        /// **切り上げると 1 CU 足りない設備で義務を満たしたことになる。**
        /// 逆写像 <see cref="RequiredEquipRawFor"/> は対に `Ceiling` を用いる（下記）。
        /// </summary>
        public static Fx Coverage(long equipRawSum, int market)
        {
            if (equipRawSum <= 0) return Fx.Zero;
            Int128 num = (Int128)equipRawSum * Fx.OneRaw;
            Int128 q = DivRound.Div(num, (Int128)CoverageDenominatorRaw(market), Rounding.Floor);
            return q >= (Int128)Fx.OneRaw ? Fx.One : new Fx((long)q);
        }

        public static void RefreshCoverage(WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++)
            for (int m = 0; m < Dim.Markets; m++)
            {
                long sum = 0;
                int running = Law.ForcedRoaming.RunningGenMask(s, c);   // LIC-10d
                for (int g = 0; g < Dim.Gens; g++)
                    if ((running & (1 << g)) != 0) sum += s.Stations[WorldState.IdxCMG(c, m, g)].Raw;
                s.Cov[WorldState.IdxCM(c, m)] = Coverage(sum, m);
            }
        }

        public static long RequiredEquipRawFor(long covRaw, int market)
        {
            if (covRaw <= 0) return 0;
            long d = CoverageDenominatorRaw(market);
            if (covRaw >= Fx.OneRaw) return d;              // 100% 以上は満被覆の分母ちょうど
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)covRaw * d, (Int128)Fx.OneRaw, Rounding.Ceiling),
                "NetworkPhysics.RequiredEquipRawFor");
        }
    }
}
