using System;
using System.Collections.Generic;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    public readonly struct QualityWeights : IEquatable<QualityWeights>
    {
        public long CovNum { get; }
        public long HeadNum { get; }
        public long GenNum { get; }
        public long Den { get; }
        public QualityWeights(long covNum, long headNum, long genNum, long den) { CovNum = covNum; HeadNum = headNum; GenNum = genNum; Den = den; }
        public void Deconstruct(out long covNum, out long headNum, out long genNum, out long den) { covNum = CovNum; headNum = HeadNum; genNum = GenNum; den = Den; }
        public bool Equals(QualityWeights other) => EqualityComparer<long>.Default.Equals(CovNum, other.CovNum) && EqualityComparer<long>.Default.Equals(HeadNum, other.HeadNum) && EqualityComparer<long>.Default.Equals(GenNum, other.GenNum) && EqualityComparer<long>.Default.Equals(Den, other.Den);
        public override bool Equals(object? obj) => obj is QualityWeights other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(CovNum, HeadNum, GenNum, Den);
        public static bool operator ==(QualityWeights a, QualityWeights b) => a.Equals(b);
        public static bool operator !=(QualityWeights a, QualityWeights b) => !a.Equals(b);
    }

    public static class QualityIndex
    {
        // ── §4.5 の重み［確定］。`docs/core/economy.md` L529 ＝ `docs/core/balance-sheet.md` §1.3 行 41 ──────────────
        public const long WCovNum = 40;
        public const long WHeadNum = 35;
        public const long WGenNum = 25;
        public const long WDen = 100;

        /// <summary>`w_c = 0.40`／`w_h = 0.35`／`w_g = 0.25`［確定］。</summary>
        public static readonly QualityWeights DefaultWeights =
            new QualityWeights(WCovNum, WHeadNum, WGenNum, WDen);

        /// <summary>`cap_base = 1,000 加入者／セル`（`docs/core/balance-sheet.md` §1.10 **#8**［確定］）。</summary>
        public const long CapBase = 1_000;

        /// <summary>
        /// **容量 `容量_{j,m,t} = Σ_G ( 敷設セル数_G × cap_cell(G) )`［加入者］**（`docs/core/economy.md` §4.5.1 (2)）。
        /// `cap_cell(G) = cap_base · perf_G / perf_{G_0}`、`敷設セル数_G = Equip[c,m,G] / C_new(G_0)`。
        ///
        /// **`perf_{G_0}` は `#25 gen_perf[0]`。**`NewGameWorld` L156 が `Fx.One` を入れる。
        /// **0 のとき（世代が初期化されていない世界）は 0 を返す** —— 発明で埋めない。
        /// 丸めは **`Floor`**（容量を過大にしない。過大にすると `headroom` が不当に高く出る）。
        /// </summary>
        public static long Capacity(WorldState s, int c, int m)
        {
            long perf0 = s.GenPerf[0].Raw;
            if (perf0 <= 0) return 0;                     // 世代未初期化。埋めない（判定記録 88 §1.6）

            // Σ_g Equip[c,m,g] · perf_g を Int128 で積み上げ、最後に 1 回だけ割る（A-2）。
            Int128 acc = Int128.Zero;
            int running = Law.ForcedRoaming.RunningGenMask(s, c);   // LIC-10d
            for (int g = 0; g < Dim.Gens; g++)
            {
                if ((running & (1 << g)) == 0) continue;
                long e = s.Stations[WorldState.IdxCMG(c, m, g)].Raw;
                if (e <= 0) continue;
                long pg = s.GenPerf[g].Raw;
                if (pg <= 0) continue;
                acc += (Int128)e * pg;
            }
            if (acc == Int128.Zero) return 0;

            // 容量 = ( Σ_g Equip_g·perf_g ) · cap_base / ( C_new(G_0) · perf_0 )
            Int128 num = acc * CapBase;
            Int128 den = (Int128)NetworkPhysics.CNewG0 * perf0;
            return DivRound.NarrowToInt64(DivRound.Div(num, den, Rounding.Floor), "QualityIndex.Capacity");
        }

        /// <summary>**負荷 ＝ 当該マーケットの自社加入者数**［加入者］（次元からの導出。上の注記）。</summary>
        public static long Load(WorldState s, int c, int m)
        {
            long n = 0;
            for (int seg = 0; seg < Dim.Segments; seg++) n += s.SubN[WorldState.IdxCMS(c, m, seg)];
            return n;
        }

        /// <summary>
        /// `headroom = clamp( 1 − 負荷/容量 , 0 , 1 )`。
        /// **容量 0（設備なし）のときは 0** —— 網が無い事業者に空き容量は無い。
        /// 比 `負荷/容量` は **`Ceiling`** で丸める ∴ **`headroom` は切り下がる**
        /// （`NetworkPhysics.Coverage` が `cov` を `Floor` するのと同じ向き。品質を過大にしない）。
        /// </summary>
        public static Fx Headroom(long load, long capacity)
        {
            if (capacity <= 0) return Fx.Zero;
            if (load <= 0) return Fx.One;
            Int128 ratio = DivRound.Div((Int128)load * Fx.OneRaw, (Int128)capacity, Rounding.Ceiling);
            if (ratio >= (Int128)Fx.OneRaw) return Fx.Zero;
            return new Fx(Fx.OneRaw - (long)ratio);
        }

        /// <summary>
        /// `genmix = Σ_G ( 容量比率_G · perf_G ) / perf_{G_current}`。
        ///
        /// `容量比率_G = 容量_G / Σ_K 容量_K` であり `容量_G ∝ Equip_G · perf_G` であるから
        /// **`cap_base` と `C_new(G_0)` と `perf_{G_0}` は比の中で相殺する**:
        /// <code>genmix = ( Σ_G Equip_G·perf_G² ) / ( ( Σ_G Equip_G·perf_G ) · perf_{G_current} )</code>
        /// **式を変えたのではなく約分しただけである**（丸めを 1 回に減らすため。`PriceMath` §「安定形」と同じ規律）。
        ///
        /// ### `[0,1]` へのクランプは `SF-8` が必要にしている〔設計の変更ではない・解消条件つき〕
        /// `docs/core/economy.md` §4.5 は `genmix` をクランプしていない。**`G_current` が保有世代の最大であれば
        /// `genmix ≤ 1` は自動的に成り立つ**からである。しかし **`SF-8`（`#22 current_gen` を進める者が 0 人）**の下では
        /// **`current_gen` より上の世代を `PlaceCapex(…, Gen, …)` で買える**（`Commands.cs` L16）ため
        /// `genmix > 1` に到達でき、**`Q > 100` になる。**
        /// ∴ **上限 1 でクランプする。`SF-8` が解消され `current_gen` が真に最新世代を指すようになれば、
        /// 本クランプは<u>作用しなくなる</u>（消してよい）。**
        /// </summary>
        public static Fx GenMix(WorldState s, int c, int m)
        {
            int cur = s.CurrentGen;
            if (cur < 0 || cur >= Dim.Gens) return Fx.Zero;
            long perfCur = s.GenPerf[cur].Raw;
            if (perfCur <= 0) return Fx.Zero;             // 世代未初期化。埋めない

            Int128 acc = Int128.Zero, wSum = Int128.Zero;
            int running = Law.ForcedRoaming.RunningGenMask(s, c);   // LIC-10d
            for (int g = 0; g < Dim.Gens; g++)
            {
                if ((running & (1 << g)) == 0) continue;
                long e = s.Stations[WorldState.IdxCMG(c, m, g)].Raw;
                if (e <= 0) continue;
                long pg = s.GenPerf[g].Raw;
                if (pg <= 0) continue;
                Int128 w = (Int128)e * pg;                                   // 容量比率の分子（∝ 容量_G）
                Int128 r = DivRound.Div((Int128)pg * Fx.OneRaw, (Int128)perfCur, Rounding.Floor);
                wSum += w;
                acc += w * r;
            }
            if (wSum == Int128.Zero) return Fx.Zero;     // 設備 0 ＝ 世代構成が存在しない

            Int128 q = DivRound.Div(acc, wSum, Rounding.Floor);
            if (q <= Int128.Zero) return Fx.Zero;
            if (q >= (Int128)Fx.OneRaw) return Fx.One;    // SF-8 の下でのみ到達する（上の注記）
            return new Fx((long)q);
        }

        /// <summary>
        /// **`Q / 100`（無次元・`[0,1]`）。**`docs/core/economy.md` §4.3 は `β_g · (Q/100)` を、
        /// §4.4 は `κ_q · max(0, Q̄ − Q)/100` を使う ∴ **内部表現は分数側が自然である。**
        /// 100 倍した表示用の値は <see cref="Quality100"/>。
        /// </summary>
        public static Fx QualityFraction(WorldState s, int c, int m)
        {
            if (Law.ForcedRoaming.IsRoaming(s, c))   // LIC-10c: 自社の局は数えず、相手の網の品質で客に届く
            {
                int host = Law.ForcedRoaming.Host(s, c, m);
                return host < 0 ? Fx.Zero : Law.ForcedRoaming.Quality(QualityFraction(s, host, m));   // 相手は免許を持つので再帰は 1 段
            }
            Fx cov = s.Cov[WorldState.IdxCM(c, m)];
            Fx head = Headroom(Load(s, c, m), Capacity(s, c, m));
            Fx gen = GenMix(s, c, m);
            return Combine(cov, head, gen);
        }

        public static Fx Combine(Fx cov, Fx headroom, Fx genmix)
            => Combine(cov, headroom, genmix, in DefaultWeightsRef);

        private static readonly QualityWeights DefaultWeightsRef = DefaultWeights;

        public static Fx Combine(Fx cov, Fx headroom, Fx genmix, in QualityWeights w)
        {
            Int128 acc = (Int128)cov.Raw * w.CovNum
                       + (Int128)headroom.Raw * w.HeadNum
                       + (Int128)genmix.Raw * w.GenNum;
            Int128 q = DivRound.Div(acc, (Int128)w.Den, Rounding.Floor);
            return new Fx(DivRound.NarrowToInt64(q, "QualityIndex.Combine"));
        }

        /// <summary>`Q`（0〜100 の指数。`docs/core/economy.md` §4.5 の表記そのもの）。表示・`O_cover` 用。</summary>
        public static Fx Quality100(WorldState s, int c, int m)
            => new Fx(checked(QualityFraction(s, c, m).Raw * 100));

        /// <summary>
        /// **マーケット `m` の品質指数（`SR-B1` 群）＝ 加入者加重平均の `Q/100`。**
        /// **そのマーケットの人が実際に受けている品質**であり、事業者の単純平均ではない
        /// （加入者のいない事業者の品質は誰も経験していない）。
        /// 加入者が 1 人もいないマーケットは **0**（＝ 品質を経験している人がいない ⇒ 不満は最大）。
        /// </summary>
        public static Fx MarketQuality(WorldState s, int m)
        {
            Int128 acc = Int128.Zero; long w = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                long n = 0;
                for (int seg = 0; seg < Dim.Segments; seg++) n += s.SubN[WorldState.IdxCMS(c, m, seg)];
                if (n <= 0) continue;
                acc += (Int128)QualityFraction(s, c, m).Raw * n;
                w += n;
            }
            if (w <= 0) return Fx.Zero;
            return new Fx(DivRound.NarrowToInt64(DivRound.Div(acc, (Int128)w, Rounding.Floor),
                                                 "QualityIndex.MarketQuality"));
        }

        public static Money SwitchEstimate(WorldState s, int c, int targetGen)
        {
            if (c < 0 || c >= Dim.Companies) return Money.Zero;
            if (targetGen < 0 || targetGen >= Dim.Gens) return Money.Zero;
            long unitCost = s.GenCapex[targetGen].Raw;
            if (unitCost <= 0) return Money.Zero;                 // 世代未初期化。埋めない

            Int128 heldNonTarget = Int128.Zero;
            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Gens; g++)
            {
                if (g == targetGen) continue;
                long e = s.Stations[WorldState.IdxCMG(c, m, g)].Raw;
                if (e > 0) heldNonTarget += e;
            }
            if (heldNonTarget == Int128.Zero) return Money.Zero;  // 対象世代以外を保有していない

            // 見積り = (対象世代以外の保有設備をセル数へ換算) × 対象世代の単価/セル
            //        = heldNonTarget / C_new(G_0) × unitCost
            Int128 num = heldNonTarget * unitCost;
            Int128 est = DivRound.Div(num, (Int128)NetworkPhysics.CNewG0, Rounding.Ceiling);
            return new Money(DivRound.NarrowToInt64(est, "QualityIndex.SwitchEstimate"));
        }

        public static Fx NationalPopWeightedQuality(WorldState s)
        {
            Int128 acc = Int128.Zero; long popTotal = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long popM = 0;
                for (int seg = 0; seg < Dim.Segments; seg++) popM += s.N[WorldState.IdxMS(m, seg)];
                if (popM <= 0) continue;
                acc += (Int128)MarketQuality(s, m).Raw * popM;
                popTotal += popM;
            }
            if (popTotal <= 0) return Fx.Zero;
            return new Fx(DivRound.NarrowToInt64(DivRound.Div(acc, (Int128)popTotal, Rounding.Floor),
                                                 "QualityIndex.NationalPopWeightedQuality"));
        }
    }
}
