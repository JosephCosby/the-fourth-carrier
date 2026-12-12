using System;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    /// <summary>
    /// **33 §3.3 世論の状態変数**（PL-3・PL-4）と **40-03 §6.3**。
    ///
    /// 4 変数はいずれも [0, 1] の実数で、**値が大きいほど不満・警戒が強い。**
    /// 添字は #59 `opinion[4]` の並びと同一。
    ///
    /// **PL-3（慣性）**: `O ← O + α × (O* − O)、α = 0.25`。
    /// **単一ティックの操作で世論を反転させることはできない**（4 ティックで目標値との差が約 68% 縮む）。
    /// **これは偵察ロードに対する構造的な防御である** —— 選挙の 1 ティック前に料金を下げても間に合わない。
    ///
    /// **PL-4**: O はすべて公開である（`[NonDisclosure]` を付けない）。
    /// </summary>
    public static class OpinionModel
    {
        public const int IAfford = 0;
        public const int ICover = 1;
        public const int IBigBiz = 2;
        public const int IIndustry = 3;

        // ── 目標値 O*（毎ティック算出）───────────────────────────────────────

        /// <summary>
        /// **O_afford ＝ clamp( (ARPU_mkt / INCOME_idx) / afford_ref − 1 + 0.5, 0, 1 )**。
        /// 第 1 引数は既に `ARPU_mkt / INCOME_idx` を取った無次元量である。
        /// </summary>
        public static Fx TargetAfford(Fx arpuOverIncome, Fx affordRef)
        {
            if (affordRef.Raw == 0) throw new DivideByZeroException("TargetAfford: afford_ref == 0");
            Fx q = Fx.Div(arpuOverIncome, affordRef, Rounding.Nearest);
            return PoliticsNumerics.Clamp01(q - Fx.One + PoliticsNumerics.Ratio(5, 10));
        }

        /// <summary>**O_cover ＝ clamp( 1 − (全国人口カバレッジ加重品質指数) / q_ref, 0, 1 )**。</summary>
        public static Fx TargetCover(Fx nationalWeightedQuality, Fx qRef)
        {
            if (qRef.Raw == 0) throw new DivideByZeroException("TargetCover: q_ref == 0");
            return PoliticsNumerics.Clamp01(Fx.One - Fx.Div(nationalWeightedQuality, qRef, Rounding.Nearest));
        }

        /// <summary>
        /// **O_bigbiz ＝ clamp( a₁ × (HHI_nat / 10000) + a₂ × S_top + a₃ × SCANDAL, 0, 1 )**。
        /// `hhiOver10000` は `Σ_i share_i²`（＝ `HHI_nat / 10000`。`HHI_nat ＝ Σ_i (share_i × 100)²`）。
        /// **本変数だけが 33 の与える 3 係数のみで完結し、較正待ちの定数を含まない。**
        /// </summary>
        public static Fx TargetBigBiz(Fx hhiOver10000, Fx sTop, Fx scandal, PoliticsParams p)
        {
            Fx v = Fx.Mul(p.BigBizA1, hhiOver10000, Rounding.Nearest)
                 + Fx.Mul(p.BigBizA2, sTop, Rounding.Nearest)
                 + Fx.Mul(p.BigBizA3, scandal, Rounding.Nearest);
            return PoliticsNumerics.Clamp01(v);
        }

        /// <summary>
        /// **O_industry ＝ clamp( 1 − (業界 capex + 雇用)の直近 8 ティック成長率 / g_ref, 0, 1 )**。
        /// </summary>
        public static Fx TargetIndustry(Fx growth8, Fx gRef)
        {
            if (gRef.Raw == 0) throw new DivideByZeroException("TargetIndustry: g_ref == 0");
            return PoliticsNumerics.Clamp01(Fx.One - Fx.Div(growth8, gRef, Rounding.Nearest));
        }

        /// <summary>
        /// **`GdpiPpm` の尺度**（`1.0 ＝ 1,000,000`）。
        /// **出所は状態フィールド <see cref="WorldState.GdpiPpm"/> 自身の契約**であり、
        /// `Market`／`Law` の同名定数の写しではない（**`Politics` から両者への依存を新設しないため**。
        /// 尺度はフィールドの性質であってモジュールの性質ではない）。
        /// </summary>
        public const long GdpiScalePpm = 1_000_000L;

        public static Int128 IncomeIndexAt(WorldState s, PoliticsParams p)
        {
            if (!p.IncomeIdx.HasValue || p.IncomeIdx.Value.Raw == 0) return Int128.Zero;
            long gdpi = s.GdpiPpm;
            if (gdpi <= 0) return Int128.Zero;          // GDPI が未設定・異常なら O_afford を動かさない
            return DivRound.Div((Int128)p.IncomeIdx.Value.Raw * gdpi,
                                (Int128)GdpiScalePpm, Rounding.Nearest);
        }

        // ── 集中指標（33 §6.1・§2.6）────────────────────────────────────────

        /// <summary>
        /// 全国加入者シェアから **`Σ_i share_i²`（＝ HHI_nat / 10000）** と **S_top** を求める。
        /// 対象は `Active` な会社のみ。分母は全事業者の加入者合計。
        /// **プレイヤーが支配する量ではない**（§0.4 の横断規律 —— 公的な式にプレイヤーが支配する量を入れない
        /// に対し、シェアは全事業者の相対量であり、単独では動かせない）。
        /// </summary>
        public static void NationalConcentration(WorldState s, out Fx hhiOver10000, out Fx sTop)
        {
            Int128 total = Int128.Zero;
            Int128 sumSq = Int128.Zero;
            long top = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                long subs = 0;
                for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                    subs += s.SubN[WorldState.IdxCMS(c, m, seg)];
                if (subs <= 0) continue;
                total += subs;
                sumSq += (Int128)subs * subs;
                if (subs > top) top = subs;
            }
            if (total <= Int128.Zero) { hhiOver10000 = Fx.Zero; sTop = Fx.Zero; return; }

            hhiOver10000 = new Fx(DivRound.NarrowToInt64(
                DivRound.Div(sumSq * Fx.OneRaw, total * total, Rounding.Nearest), "NationalConcentration.hhi"));
            sTop = new Fx(DivRound.NarrowToInt64(
                DivRound.Div((Int128)top * Fx.OneRaw, total, Rounding.Nearest), "NationalConcentration.sTop"));
        }

        /// <summary>
        /// 市場平均 ARPU（加入者加重）。O_afford の入力。
        /// **プレイヤー 1 社では動かせない量にするため全事業者で加重平均する**（§0.4）。
        /// </summary>
        public static Money MarketArpu(WorldState s)
        {
            Int128 num = Int128.Zero;
            Int128 den = Int128.Zero;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    int k = WorldState.IdxCMS(c, m, seg);
                    long n = s.SubN[k];
                    if (n <= 0) continue;
                    num += (Int128)s.P[k].Raw * n;
                    den += n;
                }
            }
            if (den <= Int128.Zero) return Money.Zero;
            // 受取側でも支払側でもない統計量。既定の同値点規則（half-to-even）で丸める。
            return new Money(DivRound.NarrowToInt64(DivRound.Div(num, den, Rounding.Nearest), "MarketArpu"));
        }

        // ── SCANDAL（33 §3.3）──────────────────────────────────────────────

        /// <summary>
        /// SCANDAL の加算。ロビイング発覚（§5.4）・制裁金・ストライキで **+0.15**、上限 1.0。
        /// **加算は「発生した」側が呼ぶ**（LOB-10② の呼び出し点は `LobbyEngine`）。
        /// </summary>
        public static Fx RaiseScandal(Fx scandal, PoliticsParams p)
            => PoliticsNumerics.Clamp01(scandal + p.ScandalStep);

        /// <summary>SCANDAL の減衰。**毎ティック 0.85 倍**（33 §3.3）。</summary>
        public static Fx DecayScandal(Fx scandal, PoliticsParams p)
            => Fx.Mul(scandal, p.ScandalDecay, Rounding.Nearest);

        // ── PL-3 の適用 ─────────────────────────────────────────────────────

        /// <summary>PL-3: `O ← O + α × (O* − O)`。値域 [0,1] を保つ。</summary>
        public static Fx Relax(Fx current, Fx target, PoliticsParams p)
            => PoliticsNumerics.Clamp01(current + Fx.Mul(p.AlphaOpinion, target - current, Rounding.Nearest));

        /// <summary>
        /// **1 ティックの世論更新（40-03 §6.3）。**
        /// `snapshot` はティック開始時点の 4 変数（共有段の暫定コードによる摂動を排除するため、
        /// 呼び出し側が T6 の先頭で採取したものを渡す。`PoliticsStep` を参照）。
        ///
        /// **較正定数が無い変数は目標値を算出できないため、その変数を動かさない**
        /// （40-03 §0.3「較正待ちの量をコード中の literal にしてはならない」の帰結。
        /// 値を発明するより凍結する方が安全である。→ 欠陥 D-M3P-4）。
        /// 戻り値は「実際に O* を算出できた変数」のビット集合。
        /// </summary>
        public static int Step(WorldState s, PoliticsParams p, ReadOnlySpan<Fx> snapshot, Fx scandalSnapshot,
                              Fx? nationalWeightedQuality, Fx? industryGrowth8)
        {
            int updated = 0;

            // **40-03 §6.3 の並びは「世論の更新 → SCANDAL の減衰」である**（L968-969 を逐語確認）:
            //     for i in 0..3: s.opinion[i] += α × (target[i] − s.opinion[i])
            //     s.scandal *= 0.85
            // ∴ O_bigbiz の目標値には **減衰前の SCANDAL**（期首値）が入る。
            // 減衰を先に行うと a₃ ＝ 1.0 の項が毎ティック 15% 過小になる。
            Fx scandal = scandalSnapshot;

            Int128 incomeT = IncomeIndexAt(s, p);
            if (p.AffordCalibrated && incomeT > Int128.Zero)
            {
                Fx arpuOverIncome = new Fx(DivRound.NarrowToInt64(
                    DivRound.Div((Int128)MarketArpu(s).Raw * Fx.OneRaw,
                                 incomeT, Rounding.Nearest), "OpinionModel.arpuOverIncome"));
                s.Opinion[IAfford] = Relax(snapshot[IAfford], TargetAfford(arpuOverIncome, p.AffordRef!.Value), p);
                updated |= 1 << IAfford;
            }
            else s.Opinion[IAfford] = snapshot[IAfford];

            // ② O_cover —— q_ref に加え「全国人口カバレッジ加重品質指数」（経済側の Q[m]）が要る
            if (p.CoverCalibrated && nationalWeightedQuality.HasValue)
            {
                s.Opinion[ICover] = Relax(snapshot[ICover],
                    TargetCover(nationalWeightedQuality.Value, p.QRef!.Value), p);
                updated |= 1 << ICover;
            }
            else s.Opinion[ICover] = snapshot[ICover];

            // ③ O_bigbiz —— **較正待ちの定数を含まない。常に算出する。**
            NationalConcentration(s, out Fx hhi, out Fx sTop);
            s.Opinion[IBigBiz] = Relax(snapshot[IBigBiz], TargetBigBiz(hhi, sTop, scandal, p), p);
            updated |= 1 << IBigBiz;

            // ④ O_industry —— g_ref に加え「業界 capex ＋ 雇用の直近 8 ティック成長率」が要る
            if (p.IndustryCalibrated && industryGrowth8.HasValue)
            {
                s.Opinion[IIndustry] = Relax(snapshot[IIndustry],
                    TargetIndustry(industryGrowth8.Value, p.GRef!.Value), p);
                updated |= 1 << IIndustry;
            }
            else s.Opinion[IIndustry] = snapshot[IIndustry];

            // 世論 4 変数を更新し**終えてから** SCANDAL を減衰させる（40-03 §6.3 の並び）。
            s.Scandal = DecayScandal(scandalSnapshot, p);

            return updated;
        }
    }
}
