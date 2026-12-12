#if NETSTANDARD2_1 || CARRIER_COMPAT_CHECK
#if CARRIER_COMPAT_CHECK
namespace Carrier.Compat.Check
#else
namespace System
#endif
{
#nullable enable
    public readonly struct Int128 :
        global::System.IEquatable<Int128>,
        global::System.IComparable<Int128>
    {
        private readonly ulong _upper;
        private readonly ulong _lower;

        private Int128(ulong upper, ulong lower)
        {
            _upper = upper;
            _lower = lower;
        }

        public static Int128 Zero => default;
        public static Int128 One => new Int128(0, 1);
        public static readonly Int128 MinValue =
            new Int128(0x8000000000000000UL, 0);
        public static readonly Int128 MaxValue =
            new Int128(0x7FFFFFFFFFFFFFFFUL, ulong.MaxValue);

        public static implicit operator Int128(int value) => (Int128)(long)value;
        public static implicit operator Int128(short value) => (Int128)(long)value;
        public static implicit operator Int128(byte value) => (Int128)(ulong)value;
        public static implicit operator Int128(uint value) => (Int128)(ulong)value;
        public static implicit operator Int128(ulong value) => new Int128(0, value);
        public static implicit operator Int128(long value) =>
            new Int128(value < 0 ? ulong.MaxValue : 0UL, unchecked((ulong)value));

        public static explicit operator long(Int128 value) =>
            unchecked((long)value._lower);
        public static explicit operator int(Int128 value) =>
            unchecked((int)value._lower);
        public static explicit operator ulong(Int128 value) => value._lower;
        public static explicit operator UInt128(Int128 value) =>
            new UInt128(value._upper, value._lower);
        public static explicit operator Int128(UInt128 value) =>
            new Int128(value._upper, value._lower);

        public static Int128 operator +(Int128 left, Int128 right)
        {
            unchecked
            {
                ulong lower = left._lower + right._lower;
                ulong carry = lower < left._lower ? 1UL : 0UL;
                return new Int128(left._upper + right._upper + carry, lower);
            }
        }

        public static Int128 operator -(Int128 left, Int128 right)
        {
            unchecked
            {
                ulong borrow = left._lower < right._lower ? 1UL : 0UL;
                return new Int128(
                    left._upper - right._upper - borrow,
                    left._lower - right._lower);
            }
        }

        public static Int128 operator -(Int128 value)
        {
            unchecked
            {
                return new Int128(
                    ~value._upper + (value._lower == 0 ? 1UL : 0UL),
                    0UL - value._lower);
            }
        }

        public static Int128 operator ++(Int128 value) => value + One;
        public static Int128 operator --(Int128 value) => value - One;

        public static Int128 operator *(Int128 left, Int128 right) =>
            (Int128)((UInt128)left * (UInt128)right);

        private static UInt128 Magnitude(Int128 value) =>
            (UInt128)((value._upper >> 63) != 0 ? -value : value);

        public static Int128 operator /(Int128 left, Int128 right)
        {
            if (left == MinValue && right == -One)
                throw new global::System.OverflowException();

            UInt128 quotient = UInt128.DivRem(
                Magnitude(left), Magnitude(right), out _);
            Int128 result = (Int128)quotient;
            return ((left._upper ^ right._upper) >> 63) != 0 ? -result : result;
        }

        public static Int128 operator %(Int128 left, Int128 right)
        {
            // .NET 8 の実測: MinValue % -1 は 0 ではなく OverflowException
            if (left == MinValue && right == -One)
                throw new global::System.OverflowException();

            UInt128.DivRem(Magnitude(left), Magnitude(right), out UInt128 remainder);
            Int128 result = (Int128)remainder;
            return (left._upper >> 63) != 0 ? -result : result;
        }

        public static Int128 operator <<(Int128 value, int shift)
        {
            shift &= 127;
            if (shift == 0)
                return value;
            if (shift < 64)
            {
                return new Int128(
                    (value._upper << shift) | (value._lower >> (64 - shift)),
                    value._lower << shift);
            }
            return new Int128(value._lower << (shift - 64), 0);
        }

        public static Int128 operator >>(Int128 value, int shift)
        {
            unchecked
            {
                shift &= 127;
                if (shift == 0)
                    return value;
                long upper = (long)value._upper;
                if (shift < 64)
                {
                    return new Int128(
                        (ulong)(upper >> shift),
                        (value._lower >> shift) | (value._upper << (64 - shift)));
                }
                return new Int128(
                    upper < 0 ? ulong.MaxValue : 0UL,
                    (ulong)(upper >> (shift - 64)));
            }
        }

        public static bool operator ==(Int128 left, Int128 right) =>
            left._upper == right._upper && left._lower == right._lower;
        public static bool operator !=(Int128 left, Int128 right) => !(left == right);
        public static bool operator <(Int128 left, Int128 right) =>
            left.CompareTo(right) < 0;
        public static bool operator >(Int128 left, Int128 right) =>
            left.CompareTo(right) > 0;
        public static bool operator <=(Int128 left, Int128 right) =>
            left.CompareTo(right) <= 0;
        public static bool operator >=(Int128 left, Int128 right) =>
            left.CompareTo(right) >= 0;

        public bool Equals(Int128 other) => this == other;
        public override bool Equals(object? obj) => obj is Int128 other && Equals(other);
        public override int GetHashCode() =>
            (_lower ^ _upper).GetHashCode(); // System.HashCode はプロセスごとに種が変わる（決定性検査 C9）

        public int CompareTo(Int128 other)
        {
            int comparison = unchecked((long)_upper).CompareTo(
                unchecked((long)other._upper));
            return comparison != 0 ? comparison : _lower.CompareTo(other._lower);
        }

        public override string ToString()
        {
            string digits = Magnitude(this).ToString();
            return (_upper >> 63) == 0
                ? digits
                : global::System.Globalization.CultureInfo.CurrentCulture
                    .NumberFormat.NegativeSign + digits;
        }
    }
#nullable restore
}
#endif
