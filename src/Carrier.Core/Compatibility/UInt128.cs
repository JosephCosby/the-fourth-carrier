#if NETSTANDARD2_1 || CARRIER_COMPAT_CHECK
#if CARRIER_COMPAT_CHECK
namespace Carrier.Compat.Check
#else
namespace System
#endif
{
#nullable enable
    public readonly struct UInt128
    {
        internal readonly ulong _upper;
        internal readonly ulong _lower;

        internal UInt128(ulong upper, ulong lower)
        {
            _upper = upper;
            _lower = lower;
        }

        public static UInt128 Zero => default;
        public static implicit operator UInt128(ulong value) => new UInt128(0, value);
        public static explicit operator ulong(UInt128 value) => value._lower;

        public static UInt128 operator +(UInt128 left, UInt128 right)
        {
            unchecked
            {
                ulong lower = left._lower + right._lower;
                ulong carry = lower < left._lower ? 1UL : 0UL;
                return new UInt128(left._upper + right._upper + carry, lower);
            }
        }

        private static void Multiply64(
            ulong left, ulong right, out ulong upper, out ulong lower)
        {
            unchecked
            {
                ulong a0 = (uint)left;
                ulong a1 = left >> 32;
                ulong b0 = (uint)right;
                ulong b1 = right >> 32;
                ulong w0 = a0 * b0;
                ulong t = a1 * b0 + (w0 >> 32);
                ulong w1 = (uint)t;
                ulong w2 = t >> 32;
                w1 += a0 * b1;
                upper = a1 * b1 + w2 + (w1 >> 32);
                lower = (w1 << 32) | (uint)w0;
            }
        }

        public static UInt128 operator *(UInt128 left, UInt128 right)
        {
            unchecked
            {
                Multiply64(left._lower, right._lower, out ulong upper, out ulong lower);
                upper += left._upper * right._lower + left._lower * right._upper;
                return new UInt128(upper, lower);
            }
        }

        public static UInt128 operator >>(UInt128 value, int shift)
        {
            shift &= 127;
            if (shift == 0)
                return value;
            if (shift < 64)
            {
                return new UInt128(
                    value._upper >> shift,
                    (value._lower >> shift) | (value._upper << (64 - shift)));
            }
            return new UInt128(0, value._upper >> (shift - 64));
        }

        public static bool operator ==(UInt128 left, UInt128 right) =>
            left._upper == right._upper && left._lower == right._lower;
        public static bool operator !=(UInt128 left, UInt128 right) => !(left == right);

        public bool Equals(UInt128 other) => this == other;
        public override bool Equals(object? obj) => obj is UInt128 other && Equals(other);
        public override int GetHashCode() =>
            (_lower ^ _upper).GetHashCode(); // System.HashCode はプロセスごとに種が変わる（決定性検査 C9）

        internal static UInt128 DivRem(
            UInt128 dividend, UInt128 divisor, out UInt128 remainder)
        {
            if ((divisor._upper | divisor._lower) == 0)
                throw new global::System.DivideByZeroException();

            unchecked
            {
                ulong quotientUpper = 0;
                ulong quotientLower = 0;
                ulong remainderUpper = 0;
                ulong remainderLower = 0;
                for (int bitIndex = 127; bitIndex >= 0; --bitIndex)
                {
                    ulong carry = remainderUpper >> 63;
                    ulong bit = bitIndex >= 64
                        ? (dividend._upper >> (bitIndex - 64)) & 1UL
                        : (dividend._lower >> bitIndex) & 1UL;
                    remainderUpper = (remainderUpper << 1) | (remainderLower >> 63);
                    remainderLower = (remainderLower << 1) | bit;

                    if (carry != 0 ||
                        remainderUpper > divisor._upper ||
                        (remainderUpper == divisor._upper &&
                         remainderLower >= divisor._lower))
                    {
                        ulong borrow = remainderLower < divisor._lower ? 1UL : 0UL;
                        remainderLower -= divisor._lower;
                        remainderUpper = remainderUpper - divisor._upper - borrow;
                        if (bitIndex >= 64)
                            quotientUpper |= 1UL << (bitIndex - 64);
                        else
                            quotientLower |= 1UL << bitIndex;
                    }
                }
                remainder = new UInt128(remainderUpper, remainderLower);
                return new UInt128(quotientUpper, quotientLower);
            }
        }

        public override string ToString()
        {
            if ((_upper | _lower) == 0)
                return "0";

            unchecked
            {
                char[] digits = new char[39];
                int index = digits.Length;
                ulong upper = _upper;
                ulong lower = _lower;
                while ((upper | lower) != 0)
                {
                    ulong part = upper >> 32;
                    ulong quotientUpper = (part / 10) << 32;
                    part = ((part % 10) << 32) | (uint)upper;
                    quotientUpper |= part / 10;
                    part = ((part % 10) << 32) | (lower >> 32);
                    ulong quotientLower = (part / 10) << 32;
                    part = ((part % 10) << 32) | (uint)lower;
                    quotientLower |= part / 10;
                    digits[--index] = (char)('0' + part % 10);
                    upper = quotientUpper;
                    lower = quotientLower;
                }
                return new string(digits, index, digits.Length - index);
            }
        }
    }
#nullable restore
}
#endif
