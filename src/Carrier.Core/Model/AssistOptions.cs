namespace Carrier.Core.Model
{
    public static class AssistOptions
    {
        /// <summary>ビット1: What-if プランナー（E-4）を無効化する。</summary>
        public const int WhatIfDisabledBit = 1;

        /// <summary>ビット2: 感応度分析（E-6）を無効化する。</summary>
        public const int SensitivityDisabledBit = 2;

        /// <summary>What-if プランナー（E-4）が有効か。ビットが立っていなければ有効（既定 ON）。</summary>
        public static bool WhatIfEnabled(WorldState s) => (s.AssistFlags & WhatIfDisabledBit) == 0;

        /// <summary>感応度分析（E-6）が有効か。ビットが立っていなければ有効（既定 ON）。</summary>
        public static bool SensitivityEnabled(WorldState s) => (s.AssistFlags & SensitivityDisabledBit) == 0;
    }
}
