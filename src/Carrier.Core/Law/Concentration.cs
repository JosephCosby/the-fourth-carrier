using System;
using Carrier.Core.Model;

namespace Carrier.Core.Law
{
    /// <summary>
    /// 「マーケット m で商用サービスを提供している」の判定規則。
    ///
    /// **所管は `docs/core/economy.md` §4.3 であり、本書（`docs/core/politics-law.md` AT-4）は参照する側である**〔部長裁定 3〕。
    /// `docs/core/economy.md` §4.3 の閾値 `cov ≥ 0.05` は**新設ではなく既存の選択関数の閾値の昇格**であり、
    /// 同じ 1 個の閾値が「`share` を 0 から正へ切り替える」ことと同一の事象を指す。
    ///
    /// **規則を型として外から差し替えられるようにしてあるのは、裏技検査の陽性対照のためである**
    /// （閾値を 0 にした規則・カバレッジを見ない規則を渡すと軟化が実際に起きることを示し、
    /// 検査に検出力があることを証明する）。**製品コードは `Default` 以外を渡してはならない。**
    /// </summary>
    public readonly struct PresenceRule : System.IEquatable<PresenceRule>
    {
        public long CovThresholdBp { get; }
        public bool RequireCoverage { get; }
        public bool RequireActiveLicense { get; }
        public PresenceRule(long CovThresholdBp, bool RequireCoverage, bool RequireActiveLicense)
        {
            this.CovThresholdBp = CovThresholdBp;
            this.RequireCoverage = RequireCoverage;
            this.RequireActiveLicense = RequireActiveLicense;
        }
        public void Deconstruct(out long CovThresholdBp, out bool RequireCoverage, out bool RequireActiveLicense)
        {
            CovThresholdBp = this.CovThresholdBp;
            RequireCoverage = this.RequireCoverage;
            RequireActiveLicense = this.RequireActiveLicense;
        }
        public bool Equals(PresenceRule other) => System.Collections.Generic.EqualityComparer<long>.Default.Equals(CovThresholdBp, other.CovThresholdBp) && System.Collections.Generic.EqualityComparer<bool>.Default.Equals(RequireCoverage, other.RequireCoverage) && System.Collections.Generic.EqualityComparer<bool>.Default.Equals(RequireActiveLicense, other.RequireActiveLicense);
        public override bool Equals(object? obj) => obj is PresenceRule other && Equals(other);
        public override int GetHashCode() { unchecked { return ((System.Collections.Generic.EqualityComparer<long>.Default.GetHashCode(CovThresholdBp!)) * -1521134295 + System.Collections.Generic.EqualityComparer<bool>.Default.GetHashCode(RequireCoverage!)) * -1521134295 + System.Collections.Generic.EqualityComparer<bool>.Default.GetHashCode(RequireActiveLicense!); } }
        public static bool operator ==(PresenceRule left, PresenceRule right) => left.Equals(right);
        public static bool operator !=(PresenceRule left, PresenceRule right) => !left.Equals(right);
        public override string ToString() => $"PresenceRule {{ CovThresholdBp = {CovThresholdBp}, RequireCoverage = {RequireCoverage}, RequireActiveLicense = {RequireActiveLicense} }}";
        /// <summary>
        /// **`docs/core/economy.md` §4.3 の唯一の閾値**（`cov_{j,m,t} ≥ 0.05`）。
        /// 本定数がこの値の**コード上の単一の出所**である（他所に 0.05 を書かない）。
        /// </summary>
        public const long PresenceCovThresholdBp = 500;

        /// <summary>製品コードが用いる唯一の規則。</summary>
        public static readonly PresenceRule Default =
            new PresenceRule(PresenceCovThresholdBp, true, true);
    
    }

    /// <summary>統合の当事者。`EntityId.None` を渡すと「統合前」の指標になる。</summary>
    public readonly struct MergerPair : System.IEquatable<MergerPair>
    {
        public EntityId Acquirer { get; }
        public EntityId Target { get; }
        public MergerPair(EntityId Acquirer, EntityId Target)
        {
            this.Acquirer = Acquirer;
            this.Target = Target;
        }
        public void Deconstruct(out EntityId Acquirer, out EntityId Target)
        {
            Acquirer = this.Acquirer;
            Target = this.Target;
        }
        public bool Equals(MergerPair other) => System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Acquirer, other.Acquirer) && System.Collections.Generic.EqualityComparer<EntityId>.Default.Equals(Target, other.Target);
        public override bool Equals(object? obj) => obj is MergerPair other && Equals(other);
        public override int GetHashCode() { unchecked { return (System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Acquirer!)) * -1521134295 + System.Collections.Generic.EqualityComparer<EntityId>.Default.GetHashCode(Target!); } }
        public static bool operator ==(MergerPair left, MergerPair right) => left.Equals(right);
        public static bool operator !=(MergerPair left, MergerPair right) => !left.Equals(right);
        public override string ToString() => $"MergerPair {{ Acquirer = {Acquirer}, Target = {Target} }}";
        public static readonly MergerPair None = new MergerPair(EntityId.None, EntityId.None);
        public bool IsMerger => Acquirer.IsValid && Target.IsValid;
    
    }

    /// <summary>
    /// 集中度指標（`docs/core/politics-law.md` §6.1 AT-1〜AT-4）。
    ///
    /// **判定は丸めを持ち込まない。**`HHI_m &lt; 1500` は
    /// `10000 × Σn_i² &lt; 1500 × N²`（Int128 の厳密整数比較）として評価する。
    /// 丸めが避けられないのは a_merger の 2 項（HHI/10000・ΔHHI/1000 を ppm へ落とす）だけであり、
    /// そこは切り捨てで一意に固定して §12 の疑義に登録する。
    /// </summary>
    public static class Concentration
    {
        /// <summary>会社スロット（0..6）→ EntityId。`WorldState.CreateMinimal` の割当と同じ規約。</summary>
        public static EntityId IdOf(WorldState s, int slot) => s.CompaniesArr[slot].Id;

        /// <summary>EntityId → 会社スロット。見つからなければ −1（添字順走査。C9）。</summary>
        public static int SlotOf(WorldState s, EntityId id)
        {
            for (int c = 0; c < Dim.Companies; c++)
                if (s.CompaniesArr[c].Id == id) return c;
            return -1;
        }

        /// <summary>AUC/LIC 裁定: 免許は帯域単位・全国 1 枚。**マーケットの一致要件は無い。**</summary>
        public static bool HoldsActiveLicense(WorldState s, EntityId c)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
                if (s.Licenses[i].Holder == c && s.Licenses[i].Status == LicenseStatus.Active) return true;
            return false;
        }

        /// <summary>`docs/core/economy.md` §4.3 の presence 述語。`cov_{j,m,t} ≥ 閾値`。</summary>
        public static bool CoverageMeetsThreshold(WorldState s, int slot, int m, in PresenceRule rule)
        {
            long cov = s.Cov[WorldState.IdxCM(slot, m)].Raw;
            // cov / 2^32 ≥ thr / 10000  ⇔  cov × 10000 ≥ thr × 2^32（厳密比較）
            return (Int128)cov * Scale.Bp >= (Int128)rule.CovThresholdBp * Fx.OneRaw;
        }

        /// <summary>
        /// AT-4 の主語。「マーケット m で**免許を持ち商用サービスを提供している**事業者」。
        /// </summary>
        public static bool IsPresent(WorldState s, int slot, int m, in PresenceRule rule)
        {
            if (slot < 0 || slot >= Dim.Companies) return false;
            if (!s.CompaniesArr[slot].Active) return false;
            if (rule.RequireActiveLicense && !HoldsActiveLicense(s, IdOf(s, slot))) return false;
            if (rule.RequireCoverage && !CoverageMeetsThreshold(s, slot, m, in rule)) return false;
            return true;
        }

        /// <summary>統合後の presence。被買収社は吸収され、買収社は被買収社の設備・免許を引き継ぐ。</summary>
        public static bool IsPresentPost(WorldState s, int slot, int m, in MergerPair pair, in PresenceRule rule)
        {
            if (!pair.IsMerger) return IsPresent(s, slot, m, in rule);
            int a = SlotOf(s, pair.Acquirer), t = SlotOf(s, pair.Target);
            if (slot == t) return false;                       // 吸収されて消える
            if (slot == a) return IsPresent(s, a, m, in rule) || IsPresent(s, t, m, in rule);
            return IsPresent(s, slot, m, in rule);
        }

        /// <summary>**AT-4** `n_m`。マーケット m の事業者数。</summary>
        public static int OperatorCount(WorldState s, int m, in PresenceRule rule)
        {
            int n = 0;
            for (int c = 0; c < Dim.Companies; c++) if (IsPresent(s, c, m, in rule)) n++;
            return n;
        }

        /// <summary>**AT-4** `n_m^post`。</summary>
        public static int OperatorCountPost(WorldState s, int m, in MergerPair pair, in PresenceRule rule)
        {
            int n = 0;
            for (int c = 0; c < Dim.Companies; c++) if (IsPresentPost(s, c, m, in pair, in rule)) n++;
            return n;
        }

        // ── 加入者ベースの量（AT-1〜AT-3）──────────────────────────────────────

        public static long SubsInMarket(WorldState s, int slot, int m)
        {
            long n = 0;
            for (int g = 0; g < Dim.Segments; g++) n += s.SubN[WorldState.IdxCMS(slot, m, g)];
            return n;
        }

        public static long MarketTotalSubs(WorldState s, int m)
        {
            long n = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                n += SubsInMarket(s, c, m);
            }
            return n;
        }

        public static long NationalSubs(WorldState s, int slot)
        {
            long n = 0;
            for (int m = 0; m < Dim.Markets; m++) n += SubsInMarket(s, slot, m);
            return n;
        }

        public static long NationalTotalSubs(WorldState s)
        {
            long n = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                n += NationalSubs(s, c);
            }
            return n;
        }

        /// <summary>統合後の加入者数（買収社は合算・被買収社は 0）。</summary>
        public static long SubsInMarketPost(WorldState s, int slot, int m, in MergerPair pair)
        {
            if (!pair.IsMerger) return SubsInMarket(s, slot, m);
            int a = SlotOf(s, pair.Acquirer), t = SlotOf(s, pair.Target);
            if (slot == t) return 0;
            if (slot == a) return SubsInMarket(s, a, m) + SubsInMarket(s, t, m);
            return SubsInMarket(s, slot, m);
        }

        /// <summary>Σ_i n_i²（統合後）。HHI の分子（`× 10000 / N²` が HHI）。</summary>
        public static Int128 SumSqPost(WorldState s, int m, in MergerPair pair)
        {
            Int128 acc = Int128.Zero;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                long n = SubsInMarketPost(s, c, m, in pair);
                acc += (Int128)n * n;
            }
            return acc;
        }

        /// <summary>Σ_i n_i²（統合前）。</summary>
        public static Int128 SumSqPre(WorldState s, int m) => SumSqPost(s, m, MergerPair.None);

        // ── 厳密比較の述語（丸めを持ち込まない）───────────────────────────────

        /// <summary>`HHI_m^post &lt; threshold` の厳密判定。加入者 0 のマーケットは HHI ＝ 0 とみなす。</summary>
        public static bool HhiPostLessThan(WorldState s, int m, in MergerPair pair, long threshold)
        {
            long total = MarketTotalSubs(s, m);
            if (total <= 0) return 0 < threshold;
            // 10000 × Σn² / N² < thr  ⇔  10000 × Σn² < thr × N²
            return (Int128)10_000 * SumSqPost(s, m, in pair) < (Int128)threshold * total * total;
        }

        /// <summary>
        /// `ΔHHI_m &lt; threshold` の厳密判定。
        /// **ΔHHI ＝ 10000 × (Σpost² − Σpre²) / N² ＝ 20000 × n_a × n_t / N²**
        /// （総加入者数はマーケット内で不変であるため分母が共通になる）。
        /// </summary>
        public static bool DeltaHhiLessThan(WorldState s, int m, in MergerPair pair, long threshold)
        {
            if (!pair.IsMerger) return 0 < threshold;
            long total = MarketTotalSubs(s, m);
            if (total <= 0) return 0 < threshold;
            Int128 d = (Int128)10_000 * (SumSqPost(s, m, in pair) - SumSqPre(s, m));
            return d < (Int128)threshold * total * total;
        }

        /// <summary>`S_nat^post &lt; bp` の厳密判定。</summary>
        public static bool SnatPostLessThan(WorldState s, in MergerPair pair, long bp)
        {
            long total = NationalTotalSubs(s);
            if (total <= 0) return 0 < bp;
            long post = SnatPostSubs(s, in pair);
            return (Int128)post * Scale.Bp < (Int128)bp * total;
        }

        /// <summary>`S_nat^post ≥ bp` の厳密判定。</summary>
        public static bool SnatPostAtLeast(WorldState s, in MergerPair pair, long bp)
            => !SnatPostLessThan(s, in pair, bp);

        /// <summary>統合後の買収社の全国加入者数。</summary>
        public static long SnatPostSubs(WorldState s, in MergerPair pair)
        {
            if (!pair.IsMerger) return 0;
            int a = SlotOf(s, pair.Acquirer), t = SlotOf(s, pair.Target);
            if (a < 0 || t < 0) return 0;
            return NationalSubs(s, a) + NationalSubs(s, t);
        }

        // ── a_merger の入力（丸めが避けられない 2 項 ＋ 1 項）──────────────────

        public static long MaxHhiPostRatioPpm(WorldState s, in MergerPair pair)
        {
            long best = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long total = MarketTotalSubs(s, m);
                if (total <= 0) continue;
                Int128 num = SumSqPost(s, m, in pair) * Scale.Ppm;
                long v = DivRound.NarrowToInt64(
                    DivRound.Div(num, (Int128)total * total, Rounding.Floor), "MaxHhiPostRatioPpm");
                if (v > best) best = v;
            }
            return best;
        }

        public static long MaxDeltaHhiRatioPpm(WorldState s, in MergerPair pair)
        {
            if (!pair.IsMerger) return 0;
            long best = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long total = MarketTotalSubs(s, m);
                if (total <= 0) continue;
                Int128 d = SumSqPost(s, m, in pair) - SumSqPre(s, m);
                if (d <= Int128.Zero) continue;
                Int128 num = d * 10 * Scale.Ppm;
                long v = DivRound.NarrowToInt64(
                    DivRound.Div(num, (Int128)total * total, Rounding.Floor), "MaxDeltaHhiRatioPpm");
                if (v > best) best = v;
            }
            return best;
        }

        public static long SnatPostPpm(WorldState s, in MergerPair pair)
        {
            long total = NationalTotalSubs(s);
            if (total <= 0) return 0;
            Int128 num = (Int128)SnatPostSubs(s, in pair) * Scale.Ppm;
            return DivRound.NarrowToInt64(DivRound.Div(num, (Int128)total, Rounding.Floor), "SnatPostPpm");
        }

        /// <summary>全国シェア（統合を伴わない現況。REG-3 の義務者判定に用いる）を bp で返す。</summary>
        public static long NationalShareBp(WorldState s, int slot)
        {
            long total = NationalTotalSubs(s);
            if (total <= 0) return 0;
            Int128 num = (Int128)NationalSubs(s, slot) * Scale.Bp;
            return DivRound.NarrowToInt64(DivRound.Div(num, (Int128)total, Rounding.Floor), "NationalShareBp");
        }

        // ── UI 表示専用（Phase C①-2 Order B・判定記録 94・論点2）─────────────────
        //
        // **`HhiPostLessThan`／`DeltaHhiLessThan` と同じ内部量（`SumSqPost`／`MarketTotalSubs`）を
        // 使う軽量な公開 API。** 法的な 3 ゾーン判定（`Classify`）は依然として丸め無しの厳密比較
        // （上記 2 メソッド自身）を直接使い、本メソッドを経由しない —— 本メソッドは
        // **「3 ゾーン判定表示」の表示専用**であり、判定そのものには使わない。
        // AT-18 が禁じる `a_merger`／`c₁`／`c₂`／`u_merger` にも `MergerCase.A`／`.C` にも触れない
        // （引数・戻り値ともに公開の加入者数量のみ）。**発明ではない** —— `HhiPostLessThan` の
        // コメントが明記する式（`10000 × Σn_i² / N²`）をそのまま計算するだけである。

        /// <summary>
        /// **表示用 `HHI_m^post`**（0..10000 の慣行スケール。丸めは切り捨て）。
        /// `pair = MergerPair.None` を渡すと統合前（現在）の `HHI_m` になる。
        /// </summary>
        public static long HhiPostBp(WorldState s, int m, in MergerPair pair)
        {
            long total = MarketTotalSubs(s, m);
            if (total <= 0) return 0;
            Int128 num = (Int128)10_000 * SumSqPost(s, m, in pair);
            return DivRound.NarrowToInt64(
                DivRound.Div(num, (Int128)total * total, Rounding.Floor), "Concentration.HhiPostBp");
        }

        /// <summary>**表示用 `ΔHHI_m`**（0..10000 の慣行スケール。丸めは切り捨て。負にはならない）。</summary>
        public static long DeltaHhiBp(WorldState s, int m, in MergerPair pair)
        {
            if (!pair.IsMerger) return 0;
            long total = MarketTotalSubs(s, m);
            if (total <= 0) return 0;
            Int128 d = (Int128)10_000 * (SumSqPost(s, m, in pair) - SumSqPre(s, m));
            if (d <= Int128.Zero) return 0;
            return DivRound.NarrowToInt64(
                DivRound.Div(d, (Int128)total * total, Rounding.Floor), "Concentration.DeltaHhiBp");
        }
    }
}
