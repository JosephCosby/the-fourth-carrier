using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Law
{
    /// <summary>
    /// 規制・独禁・免許の段の入口（`docs/core/politics-law.md` §11.2 の第 6 段・第 8〜11 段）。
    /// 段の割付は `docs/core/detailed-design/40-01-simcore-accounting.md` §2.1 を正とする（T6 ＝ 規制手段・T8 ＝ 免許義務→制裁→裁定→審査）。
    ///
    /// **T8 内部の順序は `docs/core/politics-law.md` §11.2 の相対順序を保つ**:
    /// 免許義務判定 → 制裁ラダー → 重要規制裁定 → 独禁審査。
    /// </summary>
    public static class LawModule
    {
        /// <summary>既定のパラメータ（難易度別）。段の入口が毎回作らないよう 1 度だけ組む。</summary>
        private static readonly LawParams[] ByDifficulty =
        {
            LawParams.ForDifficulty(Difficulty.Standard),
            LawParams.ForDifficulty(Difficulty.Challenge),
            LawParams.ForDifficulty(Difficulty.Harsh),
        };

        public static LawParams ParamsFor(Difficulty d)
        {
            int i = (int)d;
            return ByDifficulty[i < 0 || i >= ByDifficulty.Length ? 0 : i];
        }

        /// <summary>
        /// **T6**（`docs/core/politics-law.md` §11.2 第 6 段）: 規制手段の適用 REG-1〜REG-9。
        /// 記帳は行わない —— REG-4 の維持費増分（`AccessRules.MaintenanceIncrement`。P-03）は `Tick.T6_Politics`、
        /// REG-9 の USO 拠出は `BusinessEconomy.OperatingCostsAndDepreciation` が記帳しており、
        /// 二重計上を避けるため本段は状態と事象のみを更新する（§12 F-16・F-19）。
        /// REG-4 の品質移転は `SubscriberChoice.Step` が `AccessRules.ApplyQualityTransfer` で適用する。
        /// </summary>
        public static void StepT6(WorldState s, LawParams p, EventBuffer ev)
        {
            PriceCapRules.Step(s, p, ev);     // REG-1・REG-2（規制対象セグメントの上限とその執行）
            AccessRules.Step(s, p, ev);       // REG-3・REG-4（全事業者・ヒステリシス・線形立ち上げ）
            UsoRules.Step(s, p, ev);          // REG-6〜REG-8（指定・最低水準・2 ティック継続）
        }

        public static void StepT8(WorldState s, LawParams p, LedgerBuffer buf, EventBuffer ev,
                                  long lRulingPpm = 0, long lMergerPpm = 0)
        {
            // 第 8 段: 免許の義務判定（LIC-3〜LIC-5）
            for (int i = 0; i < s.Licenses.Count; i++) LicenseRules.EvaluateMilestones(s, i, ev);

            // 第 9 段: 制裁ラダーの進行（REG-16・LIC-10）
            for (int i = 0; i < s.Licenses.Count; i++) SanctionLadder.Step(s, i, p, buf, ev);

            // 第 10 段: 重要規制裁定（REG-12〜REG-15）
            RulingEngine.OpenIfDue(s, p, ev);
            RulingEngine.ResolveDue(s, p, lRulingPpm, buf, ev);

            // 第 11 段: 独禁審査（AT-6・§6.4）
            ResolveDueMergers(s, p, lMergerPpm, buf, ev);
        }

        public static void ResolveDueMergers(WorldState s, LawParams p, long lMergerPpm,
                                             LedgerBuffer buf, EventBuffer ev)
        {
            for (int i = 0; i < s.MergerPending.Count; i++)
            {
                MergerCase mc = s.MergerPending[i];
                if (mc.State != MergerState.Filed) continue;
                var pair = new MergerPair(Antitrust.PlayerId(s), mc.Target);
                int horizon = Antitrust.ReviewTicks(
                    Antitrust.Classify(s, in pair, in PresenceRule.Default));   // 申請時のゾーンと σ_AT を固定しない（PL-9b (d)）DEFER(D-44)
                if (s.Tick.Value < mc.ApplyTick.Value + horizon) continue;
                Antitrust.Resolve(s, i, p, lMergerPpm, buf, ev);
            }
        }
    }
}
