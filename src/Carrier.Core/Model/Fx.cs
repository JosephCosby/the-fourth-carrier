using System;

namespace Carrier.Core.Model
{
    /// <summary>
    /// Q32.32 固定小数点。Int64 バッキング。data/types-ids §2.5・40-01 §7.2／§7.2.1。
    /// 規則 A-1〜A-12 の実装点。
    /// A-10: 演算子には丸めが発生しない（スケールが同一のため桁合わせが不要）。
    /// A-11: 加減算・単項マイナスの桁溢れは例外（checked）。飽和させない。
    /// A-12: == を等値判定に用いてよい（正規形を持ち NaN・-0.0・非正規化数が無い）。
    /// </summary>
    public readonly partial struct Fx : IEquatable<Fx>, IComparable<Fx>
    {
        /// <summary>Q32.32 の小数部ビット数。</summary>
        public const int FracBits = 32;
        /// <summary>1.0 の Raw 値 ＝ 2^32。</summary>
        public const long OneRaw = 1L << FracBits;

        public long Raw { get; }

        public Fx(long raw) { Raw = raw; }

        public static readonly Fx One = new Fx(OneRaw);
        public static readonly Fx Zero = new Fx(0);
        public static readonly Fx MinValue = new Fx(long.MinValue);
        public static readonly Fx MaxValue = new Fx(long.MaxValue);

        /// <summary>A-7: |v| ≤ 2^31 − 1 を要求する（Q32.32 の整数部）。超過は例外。</summary>
        public static Fx FromInt(long v)
        {
            if (v > int.MaxValue || v < -(long)int.MaxValue)
                throw new OverflowException($"Fx.FromInt: |{v}| > 2^31-1 (A-7)");
            return new Fx(v << FracBits);
        }

        /// <summary>A-6: Abs(Fx.MinValue) は例外（−2^63 に正の対応値が無い）。</summary>
        public static Fx Abs(Fx x)
        {
            if (x.Raw == long.MinValue) throw new OverflowException("Fx.Abs(Fx.MinValue) (A-6)");
            return new Fx(x.Raw < 0 ? -x.Raw : x.Raw);
        }

        // ── 乗除（スケールが変わるため丸め方向を必須引数とする。A-1） ───────────────
        /// <summary>a × b。中間は Int128（A-2）。narrowing 超過は例外（A-3）。</summary>
        public static Fx Mul(Fx a, Fx b, Rounding r)
        {
            Int128 p = (Int128)a.Raw * b.Raw;                 // Q64.64
            Int128 q = DivRound.Div(p, (Int128)OneRaw, r);    // → Q32.32
            return new Fx(DivRound.NarrowToInt64(q, "Fx.Mul"));
        }

        /// <summary>a ÷ b。中間は Int128（A-2）。narrowing 超過は例外（A-3）。</summary>
        public static Fx Div(Fx a, Fx b, Rounding r)
        {
            if (b.Raw == 0) throw new DivideByZeroException("Fx.Div: b == 0");
            Int128 n = (Int128)a.Raw * OneRaw;
            Int128 q = DivRound.Div(n, (Int128)b.Raw, r);
            return new Fx(DivRound.NarrowToInt64(q, "Fx.Div"));
        }

        /// <summary>
        /// A-9: 金額尺度の結果は必ずこちら。Money × Fx → Money。
        /// 中間は Int128、Int64 へ落とすのは最後の 1 回だけ（A-2）。
        /// </summary>
        public static Money MulToMoney(Money m, Fx f, Rounding r)
        {
            Int128 p = (Int128)m.Raw * f.Raw;                 // Q32.32 スケールの金額
            Int128 q = DivRound.Div(p, (Int128)OneRaw, r);    // → 整数 CU
            return new Money(DivRound.NarrowToInt64(q, "Fx.MulToMoney"));
        }

        /// <summary>
        /// A-9: 「金額に比例するが金額ではない無次元量」を Fx で受ける場合にのみ用いる。
        /// 現時点で用例は存在せず宣言のみを保持する（40-02 V-M6l が Ψ での使用を拘束的に禁止）。
        /// 積 m.Raw × f.Raw はそのまま Q32.32 であり丸めは構造的に生じない
        /// （r は A-1 の規律により署名上必須だが、本 API では narrowing の範囲検査のみが働く）。
        /// </summary>
        public static Fx MulMoney(Money m, Fx f, Rounding r)
        {
            Int128 p = (Int128)m.Raw * f.Raw;                 // 既に Q32.32
            return new Fx(DivRound.NarrowToInt64(p, "Fx.MulMoney"));
        }

        /// <summary>
        /// 閾値の可否判定は有理数の厳密比較。a/b ≥ c/d ⇔ a·d ≥ c·b（Int128）。
        /// 固定小数点の丸め誤差を判定に持ち込まない（contracts/rounding-determinism §1.2）。
        /// </summary>
        public static bool RatioGe(long a, long b, long c, long d)
        {
            if (b == 0 || d == 0) throw new DivideByZeroException("Fx.RatioGe: 分母が 0");
            Int128 lhs = (Int128)a * d;
            Int128 rhs = (Int128)c * b;
            // 分母の符号で不等号の向きが変わる
            bool flip = (b < 0) ^ (d < 0);
            return flip ? lhs <= rhs : lhs >= rhs;
        }

        // ── 演算子群（A-10: 丸めは発生しない／A-11: 桁溢れは例外） ────────────────
        public static Fx operator +(Fx a, Fx b) => new Fx(checked(a.Raw + b.Raw));
        public static Fx operator -(Fx a, Fx b) => new Fx(checked(a.Raw - b.Raw));
        public static Fx operator -(Fx a)
            => a.Raw == long.MinValue
                ? throw new OverflowException("-Fx.MinValue (A-11)")
                : new Fx(-a.Raw);

        public static bool operator ==(Fx a, Fx b) => a.Raw == b.Raw;
        public static bool operator !=(Fx a, Fx b) => a.Raw != b.Raw;
        public static bool operator <(Fx a, Fx b) => a.Raw < b.Raw;
        public static bool operator <=(Fx a, Fx b) => a.Raw <= b.Raw;
        public static bool operator >(Fx a, Fx b) => a.Raw > b.Raw;
        public static bool operator >=(Fx a, Fx b) => a.Raw >= b.Raw;

        public int CompareTo(Fx other) => Raw.CompareTo(other.Raw);
        public bool Equals(Fx other) => Raw == other.Raw;
        public override bool Equals(object? obj) => obj is Fx f && Raw == f.Raw;
        /// <summary>A-12: 整数ハッシュは決定的（禁じられているのは文字列ハッシュ）。</summary>
        public override int GetHashCode() => Raw.GetHashCode();
        public override string ToString() => $"Fx({Raw})";
    }
}
