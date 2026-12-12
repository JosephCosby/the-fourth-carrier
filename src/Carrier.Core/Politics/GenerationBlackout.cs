using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    public static class GenerationBlackout
    {
        public const int HalfWidth = 1;

        /// <summary>
        /// 事象⑤（技術世代交代の告知）の寄与を `set` へ OR 合成する。
        /// `now` から `Dim.BlackoutLen`（20）ティック先読みし、`s.GenAnnTick[g]`
        /// （`g = 1..Dim.Gens-1`。`g = 0` は初代で告知が無い）と一致する絶対ティックを中心に
        /// ±h を塗る（`ElectionBlackout.Contribute` と同型の先読み。恒久汚染を防ぐ）。
        /// **未設定（0 以下）のエントリは対象外**（`NewGameWorld` の「0 のまま ＝ 未設定」規約）。
        /// </summary>
        public static void Contribute(bool[] set, WorldState s)
        {
            if (set is null || set.Length < Dim.BlackoutLen) return;
            for (int d = 0; d < Dim.BlackoutLen; d++)
            {
                int t = s.Tick.Value + d;
                for (int g = 1; g < Dim.Gens; g++)
                {
                    if (s.GenAnnTick[g].Value <= 0) continue;   // 未設定（0 のまま）
                    if (s.GenAnnTick[g].Value == t) Mark(set, t);
                }
            }
        }

        private static void Mark(bool[] set, int tick)
        {
            for (int d = -HalfWidth; d <= HalfWidth; d++)
                set[((tick + d) % Dim.BlackoutLen + Dim.BlackoutLen) % Dim.BlackoutLen] = true;   // OR 合成
        }
    }
}
