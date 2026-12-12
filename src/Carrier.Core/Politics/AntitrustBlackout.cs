using Carrier.Core.Law;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    public static class AntitrustBlackout
    {
        public const int HalfWidth = 1;

        public static void Contribute(bool[] set, WorldState s)
        {
            if (set is null || set.Length < Dim.BlackoutLen) return;
            for (int i = 0; i < s.MergerPending.Count; i++)
            {
                MergerCase mc = s.MergerPending[i];
                if (mc.State != MergerState.Filed && mc.State != MergerState.UnderReview) continue;
                TickIndex resolveAt = Antitrust.ResolveTick(s, in mc, in PresenceRule.Default);
                Mark(set, resolveAt.Value);
            }
        }

        private static void Mark(bool[] set, int tick)
        {
            for (int d = -HalfWidth; d <= HalfWidth; d++)
                set[((tick + d) % Dim.BlackoutLen + Dim.BlackoutLen) % Dim.BlackoutLen] = true;   // OR 合成
        }
    }
}
