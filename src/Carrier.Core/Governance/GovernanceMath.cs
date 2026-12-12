namespace Carrier.Core.Governance
{
    internal static class GovernanceMath
    {
        internal static int Max(int left, int right) { return left > right ? left : right; }
        internal static long Max(long left, long right) { return left > right ? left : right; }
        internal static int Min(int left, int right) { return left < right ? left : right; }
        internal static long Min(long left, long right) { return left < right ? left : right; }
        internal static int Abs(int value) { return value < 0 ? -value : value; }
        internal static long Abs(long value) { return value < 0 ? -value : value; }
    }
}
