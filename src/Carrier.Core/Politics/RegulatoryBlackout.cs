using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    public static class RegulatoryBlackout
    {
        public const int HalfWidth = 1;

        /// <summary>
        /// 事象①（規制当局の裁定）の寄与を `set` へ OR 合成する。
        /// **現在 `s.RulingActive` に積まれている全案件**（判定ティックから確定ティックまでの
        /// 4 ティック間、常に高々 1 件・二重起票防止は `RulingEngine.OpenIfDue` が担う）の
        /// `SlotTick` を中心に ±h を塗る。
        /// </summary>
        public static void Contribute(bool[] set, WorldState s)
        {
            if (set is null || set.Length < Dim.BlackoutLen) return;
            for (int i = 0; i < s.RulingActive.Count; i++)
                if (!s.RulingActive[i].Resolved)   // 是正命令の期限待ちで残した確定済みの事案は塗らない（k94）
                    Mark(set, s.RulingActive[i].SlotTick.Value);
        }

        private static void Mark(bool[] set, int tick)
        {
            for (int d = -HalfWidth; d <= HalfWidth; d++)
                set[((tick + d) % Dim.BlackoutLen + Dim.BlackoutLen) % Dim.BlackoutLen] = true;   // OR 合成
        }
    }
}
