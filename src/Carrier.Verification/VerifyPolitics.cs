using System;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Verification
{
    public static class VerifyPolitics
    {
        /// <summary>`N` ＝ 6（`contracts/calendar-and-phases` §1.3 の確定較正 W=3・K=4・B=3・L=2・N=6）。</summary>
        public const int FreeRunRequired = 6;

        /// <summary>オークション準備ウィンドウの自由区間 [11, 17]（＝ 10 − B ＝ 7 ティック。余裕 1）。</summary>
        public const int WindowLo = 11, WindowHi = 17;

        public const int HalfWidth = 1;

        public static void Run(TickCtx x, VerifyResult r)
        {
            WorldState s = x.S;
            if (s.BlackoutSet is null || s.BlackoutSet.Length != Dim.BlackoutLen)
            {
                r.Add("FR-847", $"blackout_set の長さが {s.BlackoutSet?.Length ?? -1}（{Dim.BlackoutLen} でなければならない）");
                return;
            }

            Span<bool> exempt = stackalloc bool[Dim.BlackoutLen];
            MarkPlayerInitiatedReviewPhases(s, exempt);

            // ── FR-847: 準備ウィンドウは、プレイヤー起点の事象②以外で塞がれてはならない ──
            //    **最終形の `#74 blackout_set` に対して見る** —— 誰が何個の事象を足しても効く。
            for (int ph = WindowLo; ph <= WindowHi; ph++)
            {
                if (!s.BlackoutSet[ph] || exempt[ph]) continue;
                r.Add("FR-847",
                    $"t={s.Tick.Value}: phase {ph} が塞がれている。"
                    + $"準備ウィンドウ [{WindowLo}, {WindowHi}] は事象①③④⑤で塞いではならない"
                    + "（contracts/blackout-window §1.3・32 §8.5 K5）");
            }

            // ── FR-848: 周期内に連続 N ティック以上の自由区間が残る ──
            int free = LongestFreeRunCircular(s.BlackoutSet, exempt);
            if (free < FreeRunRequired)
                r.Add("FR-848",
                    $"t={s.Tick.Value}: 周期内の最長連続自由区間が {free} ティック（N ＝ {FreeRunRequired} 以上が要る）");
        }

        private static void MarkPlayerInitiatedReviewPhases(WorldState s, Span<bool> exempt)
        {
            int lo = LawParams.TReviewSafeHarbor <= LawParams.TReview
                   ? LawParams.TReviewSafeHarbor : LawParams.TReview;
            int hi = LawParams.TReviewSafeHarbor <= LawParams.TReview
                   ? LawParams.TReview : LawParams.TReviewSafeHarbor;

            for (int i = 0; i < s.MergerPending.Count; i++)
            {
                MergerCase mc = s.MergerPending[i];
                if (mc.State != MergerState.Filed && mc.State != MergerState.UnderReview) continue;
                for (int k = lo; k <= hi; k++) MarkWindow(exempt, mc.ApplyTick.Value + k);
            }
        }

        private static void MarkWindow(Span<bool> set, int centerTick)
        {
            for (int d = -HalfWidth; d <= HalfWidth; d++)
            {
                int ph = ((centerTick + d) % Dim.BlackoutLen + Dim.BlackoutLen) % Dim.BlackoutLen;
                set[ph] = true;
            }
        }

        public static int LongestFreeRunCircular(bool[] set, ReadOnlySpan<bool> exempt)
        {
            bool anyBlocked = false;
            for (int i = 0; i < Dim.BlackoutLen; i++)
                if (set[i] && !exempt[i]) { anyBlocked = true; break; }
            if (!anyBlocked) return Dim.BlackoutLen;

            int best = 0, cur = 0;
            for (int k = 0; k < 2 * Dim.BlackoutLen; k++)
            {
                int ph = k % Dim.BlackoutLen;
                if (set[ph] && !exempt[ph]) cur = 0;
                else { cur++; if (cur > best) best = cur; }
            }
            return best > Dim.BlackoutLen ? Dim.BlackoutLen : best;
        }

        /// <summary>`exempt` を持たない呼び出し向けの多重定義（陽性対照・単体検査が使う）。</summary>
        public static int LongestFreeRunCircular(bool[] set)
            => LongestFreeRunCircular(set, stackalloc bool[Dim.BlackoutLen]);

        /// <summary>準備ウィンドウ [11, 17] 内の最長連続自由区間長。</summary>
        public static int LongestFreeRunInPreparationWindow(bool[] set)
        {
            int best = 0, cur = 0;
            for (int ph = WindowLo; ph <= WindowHi; ph++)
            {
                if (set[ph]) cur = 0;
                else { cur++; if (cur > best) best = cur; }
            }
            return best;
        }
    }
}
