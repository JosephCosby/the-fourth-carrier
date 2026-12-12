using System;
using System.Collections.Generic;

namespace Carrier.Core.Model
{
    /// <summary>
    /// 金額。通貨最小単位 CU の Int64。NFR-010。
    /// contracts/rounding-determinism §1.2「加減算は checked。桁溢れは不変条件違反として検知する」。
    /// </summary>
    public readonly struct Money : IComparable<Money>, IEquatable<Money>
    {
        public long Raw { get; }
        public Money(long raw) { Raw = raw; }
        public void Deconstruct(out long raw) { raw = Raw; }
        public bool Equals(Money other) => EqualityComparer<long>.Default.Equals(Raw, other.Raw);
        public override bool Equals(object? obj) => obj is Money other && Equals(other);
        public override int GetHashCode() => EqualityComparer<long>.Default.GetHashCode(Raw);
        public static bool operator ==(Money a, Money b) => a.Equals(b);
        public static bool operator !=(Money a, Money b) => !a.Equals(b);
        public static readonly Money Zero = new Money(0);

        public static Money operator +(Money a, Money b) => new Money(checked(a.Raw + b.Raw));
        public static Money operator -(Money a, Money b) => new Money(checked(a.Raw - b.Raw));
        public static Money operator -(Money a) => new Money(checked(-a.Raw));

        /// <summary>整数倍。checked（桁溢れは I-7a の検出対象）。</summary>
        public static Money operator *(Money a, long k) => new Money(checked(a.Raw * k));

        public static bool operator <(Money a, Money b) => a.Raw < b.Raw;
        public static bool operator >(Money a, Money b) => a.Raw > b.Raw;
        public static bool operator <=(Money a, Money b) => a.Raw <= b.Raw;
        public static bool operator >=(Money a, Money b) => a.Raw >= b.Raw;

        public int CompareTo(Money other) => Raw.CompareTo(other.Raw);

        public static Money Min(Money a, Money b) => a.Raw <= b.Raw ? a : b;
        public static Money Max(Money a, Money b) => a.Raw >= b.Raw ? a : b;
        public static Money Abs(Money a) =>
            a.Raw == long.MinValue
                ? throw new OverflowException("Money.Abs(long.MinValue)")
                : new Money(a.Raw < 0 ? -a.Raw : a.Raw);
    }

    /// <summary>
    /// 丸めの 3 プリミティブ。40-01 §4.4・contracts/rounding-determinism §1.7。
    /// 各呼び出し点に 31 §2.1 の番号をコメントで残すこと（検査 5「網羅性」）。
    /// </summary>
    public static class Round
    {
        /// <summary>E-R1: 切り捨て側（収入・上限枠）。floor(a * num / den)。</summary>
        public static Money Floor(Money a, long num, long den)
            => new Money(DivRound.NarrowToInt64(
                DivRound.Div((Int128)a.Raw * num, (Int128)den, Rounding.Floor), "Round.Floor"));

        /// <summary>E-R1: 切り上げ側（支出・課税）。ceil(a * num / den)。</summary>
        public static Money Ceil(Money a, long num, long den)
            => new Money(DivRound.NarrowToInt64(
                DivRound.Div((Int128)a.Raw * num, (Int128)den, Rounding.Ceiling), "Round.Ceil"));

        /// <summary>
        /// E-R2: 端数の帰属。最大剰余法 ＋ 配分先 ID 昇順。
        /// E-R3（総和保存）: 出力の総和は total に厳密一致する（事後表明で検査）。
        /// </summary>
        public static void LargestRemainder(Money total, ReadOnlySpan<long> weights, Span<Money> outAlloc)
        {
            if (weights.Length != outAlloc.Length)
                throw new ArgumentException("LargestRemainder: weights と outAlloc の長さが違う");
            int n = weights.Length;
            if (n == 0) return;

            Int128 wsum = Int128.Zero;
            for (int i = 0; i < n; i++)
            {
                if (weights[i] < 0) throw new ArgumentException("LargestRemainder: 負の重み");
                wsum += weights[i];
            }

            if (wsum == Int128.Zero)
            {
                // 重み総和 0 のときは配分しない。残余は先頭へ（帰属先を一意に定める）。
                for (int i = 0; i < n; i++) outAlloc[i] = Money.Zero;
                outAlloc[0] = total;
                return;
            }

            Int128 t = total.Raw;
            Int128 allocated = Int128.Zero;
            // 第 1 段: floor 配分
            Span<Int128> rem = n <= 64 ? stackalloc Int128[n] : new Int128[n];
            for (int i = 0; i < n; i++)
            {
                Int128 numer = t * weights[i];
                Int128 q = DivRound.Div(numer, wsum, Rounding.Floor);
                outAlloc[i] = new Money(DivRound.NarrowToInt64(q, "LargestRemainder"));
                rem[i] = numer - q * wsum;   // 剰余（0 <= rem < wsum）
                allocated += q;
            }
            // 第 2 段: 剰余の大きい順に 1 単位ずつ。同着は配分先 ID（添字）昇順。
            Int128 residue = t - allocated;
            for (Int128 k = Int128.Zero; k < residue; k++)
            {
                int best = -1;
                Int128 bestRem = Int128.MinValue;
                for (int i = 0; i < n; i++)
                {
                    if (rem[i] > bestRem) { bestRem = rem[i]; best = i; }
                }
                if (best < 0) break;
                outAlloc[best] = outAlloc[best] + new Money(1);
                rem[best] = Int128.MinValue; // 1 度きり
            }

            // E-R3 事後表明
            Money sum = Money.Zero;
            for (int i = 0; i < n; i++) sum += outAlloc[i];
            if (sum.Raw != total.Raw)
                throw new InvalidOperationException(
                    $"E-R3 総和保存違反: LargestRemainder sum={sum.Raw} total={total.Raw}");
        }

        /// <summary>
        /// 等価規則: 残余を最終期へ寄せる（減価償却 #5・元利均等 #9・capex #19）。
        /// E-R3（総和保存）を事後表明で検査する。
        /// </summary>
        public static void TailResidue(Money total, ReadOnlySpan<long> ratioNum, long ratioDen, Span<Money> outAlloc)
        {
            if (ratioNum.Length != outAlloc.Length)
                throw new ArgumentException("TailResidue: ratioNum と outAlloc の長さが違う");
            int n = ratioNum.Length;
            if (n == 0) return;
            if (ratioDen == 0) throw new DivideByZeroException("TailResidue: ratioDen == 0");

            Money acc = Money.Zero;
            for (int i = 0; i < n - 1; i++)
            {
                outAlloc[i] = Floor(total, ratioNum[i], ratioDen);   // 各期は切り捨て
                acc += outAlloc[i];
            }
            outAlloc[n - 1] = total - acc;   // 残余は最終期へ

            Money sum = Money.Zero;
            for (int i = 0; i < n; i++) sum += outAlloc[i];
            if (sum.Raw != total.Raw)
                throw new InvalidOperationException(
                    $"E-R3 総和保存違反: TailResidue sum={sum.Raw} total={total.Raw}");
        }
    }
}
