#nullable enable
using System;
using System.Buffers.Binary;
using System.Globalization;
using Xunit;
using CI = Carrier.Compat.Check.Int128;
using CU = Carrier.Compat.Check.UInt128;
using NI = System.Int128;
using NU = System.UInt128;

namespace Carrier.Tests
{
    public sealed class Int128CompatTests
    {
        private static NI[] SignedBoundaries() => new NI[]
        {
            0, 1, -1, 2, -2, NI.MinValue, NI.MaxValue,
            NI.MinValue + 1, NI.MinValue + 2, NI.MaxValue - 1, NI.MaxValue - 2,
            long.MinValue, long.MaxValue, (NI)ulong.MaxValue,
            (NI)1 << 63, ((NI)1 << 63) - 1, ((NI)1 << 63) + 1,
            (NI)1 << 64, ((NI)1 << 64) - 1, ((NI)1 << 64) + 1,
            -((NI)1 << 64), -((NI)1 << 64) - 1, -((NI)1 << 64) + 1,
            (NI)1 << 126, ((NI)1 << 126) - 1, ((NI)1 << 126) + 1
        };

        private static NU[] UnsignedBoundaries() => new NU[]
        {
            0, 1, 2, NU.MaxValue, NU.MaxValue - 1, NU.MaxValue - 2,
            (NU)long.MaxValue, ulong.MaxValue,
            (NU)1 << 63, ((NU)1 << 63) - 1, ((NU)1 << 63) + 1,
            (NU)1 << 64, ((NU)1 << 64) - 1, ((NU)1 << 64) + 1,
            (NU)1 << 127, ((NU)1 << 127) - 1, ((NU)1 << 127) + 1
        };

        private static readonly int[] AdditionalShifts =
            { -1, -64, -127, -128, -129, int.MinValue, int.MaxValue, 256 };

        [Fact]
        public void Constants()
        {
            Assert.Equal(NI.Zero, ToNative(CI.Zero));
            Assert.Equal(NI.One, ToNative(CI.One));
            Assert.Equal(NI.MinValue, ToNative(CI.MinValue));
            Assert.Equal(NI.MaxValue, ToNative(CI.MaxValue));
            Assert.Equal(NU.Zero, ToNative(CU.Zero));
        }

        [Fact]
        public void SignedBoundaryPairs()
        {
            NI[] values = SignedBoundaries();
            foreach (NI a in values)
            {
                foreach (NI b in values)
                    CheckSignedPair(a, b, 0);
                CI x = ToCompat(a);
                for (int shift = 0; shift <= 200; ++shift)
                    CheckSignedShifts(a, x, shift);
                foreach (int shift in AdditionalShifts)
                    CheckSignedShifts(a, x, shift);
            }
        }

        [Fact]
        public void SignedRandomPairs()
        {
            Random random = new Random(20261009);
            for (int i = 0; i < 100_000; ++i)
                CheckSignedPair(NextSigned(random), NextSigned(random), random.Next(201));
        }

        [Fact]
        public void UnsignedBoundaryPairs()
        {
            NU[] values = UnsignedBoundaries();
            foreach (NU a in values)
            {
                foreach (NU b in values)
                    CheckUnsignedPair(a, b, 0);
                CU x = ToCompat(a);
                for (int shift = 0; shift <= 200; ++shift)
                    CheckUnsignedShift(a, x, shift);
                foreach (int shift in AdditionalShifts)
                    CheckUnsignedShift(a, x, shift);
            }
        }

        [Fact]
        public void UnsignedRandomPairs()
        {
            Random random = new Random(20261009);
            for (int i = 0; i < 20_000; ++i)
                CheckUnsignedPair(NextBits(random), NextBits(random), random.Next(201));
        }

        [Fact]
        public void DecimalFormattingUsesCurrentCulture()
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            CultureInfo custom = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            custom.NumberFormat.NegativeSign = "<minus>";
            try
            {
                foreach (CultureInfo culture in new[] { CultureInfo.InvariantCulture, custom })
                {
                    CultureInfo.CurrentCulture = culture;
                    foreach (NI value in SignedBoundaries())
                        Assert.Equal(value.ToString(), ToCompat(value).ToString());
                    foreach (NU value in UnsignedBoundaries())
                        Assert.Equal(value.ToString(), ToCompat(value).ToString());
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        private static void CheckSignedPair(NI a, NI b, int shift)
        {
            unchecked
            {
                CI x = ToCompat(a), y = ToCompat(b);
                Assert.Equal(a, ToNative(x));
                Assert.Equal(b, ToNative(y));
                Assert.Equal(a + b, ToNative(x + y));
                Assert.Equal(a - b, ToNative(x - y));
                Assert.Equal(a * b, ToNative(x * y));
                MatchSigned(() => a / b, () => x / y);
                MatchSigned(() => a % b, () => x % y);
                Assert.Equal(-a, ToNative(-x));
                Assert.Equal(a == b, x == y);
                Assert.Equal(a != b, x != y);
                Assert.Equal(a < b, x < y);
                Assert.Equal(a > b, x > y);
                Assert.Equal(a <= b, x <= y);
                Assert.Equal(a >= b, x >= y);
                CheckSignedShifts(a, x, shift);
                Assert.Equal((long)a, (long)x);
                Assert.Equal((int)a, (int)x);
                Assert.Equal((ulong)a, (ulong)x);
                Assert.Equal((NU)a, ToNative((CU)x));
                CheckImplicitConversions(a);
                Assert.Equal(a.ToString(), x.ToString());
                Assert.Equal(a.CompareTo(b), x.CompareTo(y));
                Assert.Equal(a.CompareTo(b), ((IComparable<CI>)x).CompareTo(y));
                Assert.Equal(a.Equals(b), x.Equals(y));
                Assert.Equal(a.Equals((object)b), x.Equals((object)y));
                Assert.Equal(a.Equals((object?)null), x.Equals((object?)null));
                Assert.Equal(a.Equals((object)0L), x.Equals((object)0L));
                // GetHashCode は照合しない: 本物は System.HashCode（プロセスごとに種が変わる）、互換型は決定的な式にしている
                Assert.True(x.Equals(x));
                Assert.True(x.Equals((object)x));
                Assert.Equal(a.Equals(b), ((IEquatable<CI>)x).Equals(y));
            }
        }

        private static void CheckUnsignedPair(NU a, NU b, int shift)
        {
            unchecked
            {
                CU x = ToCompat(a), y = ToCompat(b);
                Assert.Equal(a, ToNative(x));
                Assert.Equal(b, ToNative(y));
                Assert.Equal(a + b, ToNative(x + y));
                Assert.Equal(a * b, ToNative(x * y));
                Assert.Equal(a == b, x == y);
                Assert.Equal(a != b, x != y);
                CheckUnsignedShift(a, x, shift);
                Assert.Equal((ulong)a, (ulong)x);
                Assert.Equal((NU)(ulong)a, ToNative((CU)(ulong)a));
                Assert.Equal((NI)a, ToNative((CI)x));
                Assert.Equal(a.ToString(), x.ToString());
                Assert.Equal(a.Equals(b), x.Equals(y));
                Assert.Equal(a.Equals((object)b), x.Equals((object)y));
                Assert.Equal(a.Equals((object?)null), x.Equals((object?)null));
                Assert.Equal(a.Equals((object)0UL), x.Equals((object)0UL));
                // GetHashCode は照合しない（151 行と同じ理由）
                Assert.True(x.Equals(x));
                Assert.True(x.Equals((object)x));
            }
        }

        private static void CheckSignedShifts(NI value, CI compat, int shift)
        {
            Assert.Equal(unchecked(value << shift), ToNative(compat << shift));
            Assert.Equal(value >> shift, ToNative(compat >> shift));
        }

        private static void CheckUnsignedShift(NU value, CU compat, int shift) =>
            Assert.Equal(value >> shift, ToNative(compat >> shift));

        private static void CheckImplicitConversions(NI value)
        {
            unchecked
            {
                int i = (int)value; long l = (long)value;
                uint u = (uint)value; ulong ul = (ulong)value;
                short s = (short)value; byte b = (byte)value;
                Assert.Equal((NI)i, ToNative((CI)i));
                Assert.Equal((NI)l, ToNative((CI)l));
                Assert.Equal((NI)u, ToNative((CI)u));
                Assert.Equal((NI)ul, ToNative((CI)ul));
                Assert.Equal((NI)s, ToNative((CI)s));
                Assert.Equal((NI)b, ToNative((CI)b));
            }
        }

        private static void MatchSigned(Func<NI> expected, Func<CI> actual)
        {
            NI expectedValue = default;
            CI actualValue = default;
            Exception? expectedError = Record.Exception(() => { expectedValue = expected(); });
            Exception? actualError = Record.Exception(() => { actualValue = actual(); });
            // .NET 8 の実測: 本物は 0 除算の例外の種類が被除数によって変わる（DivideByZero／ArgumentOutOfRange／IndexOutOfRange）。
            // Core はこの種類で分岐しない（catch 無し）ので、互換型は 0 除算を一律 DivideByZeroException とし、両方が例外なら同一視する。
            bool zeroDivQuirk = expectedError is not null && actualError is DivideByZeroException;
            if (!zeroDivQuirk)
                Assert.True(expectedError?.GetType() == actualError?.GetType(), $"expected {expectedError?.GetType().Name} / actual {actualError?.GetType().Name}");
            if (expectedError is null)
                Assert.Equal(expectedValue, ToNative(actualValue));
        }

        private static CI ToCompat(NI value)
        {
            unchecked
            {
                ulong upper = (ulong)(value >> 64), lower = (ulong)value;
                return ((CI)upper << 64) + (CI)lower;
            }
        }

        private static NI ToNative(CI value)
        {
            unchecked
            {
                ulong upper = (ulong)(value >> 64), lower = (ulong)value;
                return ((NI)upper << 64) | (NI)lower;
            }
        }

        private static CU ToCompat(NU value)
        {
            unchecked
            {
                ulong upper = (ulong)(value >> 64), lower = (ulong)value;
                CU twoTo64 = (CU)ulong.MaxValue + (CU)1UL;
                return (CU)upper * twoTo64 + (CU)lower;
            }
        }

        private static NU ToNative(CU value)
        {
            ulong upper = (ulong)(value >> 64), lower = (ulong)value;
            return ((NU)upper << 64) | (NU)lower;
        }

        private static NU NextBits(Random random)
        {
            int length = random.Next(129);
            Span<byte> bytes = stackalloc byte[16];
            random.NextBytes(bytes);
            NU value = ((NU)BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(8)) << 64)
                | BinaryPrimitives.ReadUInt64LittleEndian(bytes);
            if (length == 0)
                return 0;
            if (length < 128)
                value &= ((NU)1 << length) - 1;
            return value | ((NU)1 << (length - 1));
        }

        private static NI NextSigned(Random random)
        {
            NI value = unchecked((NI)NextBits(random));
            return random.Next(2) == 0 ? value : unchecked(-value);
        }
    }
}
