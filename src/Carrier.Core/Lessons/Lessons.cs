using System;
using System.Collections.Generic;
using Carrier.Core.Model;

namespace Carrier.Core.Lessons
{
    /// <summary>
    /// レッスンの開放段階（`docs/core/game-design.md` §10.3）。**`Model.Stage`（M-A/M-B/M-C の 3 値）とは別の型**——
    /// `Stage` には「達成後（endless。M-D）」に対応する値が無いため、L-END（1 件）を表現できない。
    /// 画面のフィルタ・錠前表示はこちらを使う。
    /// </summary>
    public enum LessonMilestone { MA = 0, MB = 1, MC = 2, MD = 3 }

    public readonly struct LessonInfo
    {
        public readonly int Id;
        public readonly string ShortName;          // 例: "L-NET"（判定記録・テスト出力用。Loc キーではない）
        public readonly string CategoryLocKey;     // 系統名（日英）
        public readonly string? HowLocKey;         // How カード（L-DEL-2 のみ無し＝null。`docs/core/game-design.md` §10.2「（How なし）」）
        public readonly string WhyLocKey;          // Why カード
        public readonly LessonMilestone Milestone;

        public LessonInfo(int id, string shortName, string categoryLocKey, string? howLocKey,
                           string whyLocKey, LessonMilestone milestone)
        {
            Id = id; ShortName = shortName; CategoryLocKey = categoryLocKey;
            HowLocKey = howLocKey; WhyLocKey = whyLocKey; Milestone = milestone;
        }
    }

    public static class Lessons
    {
        // ── 判定記録 99 §2.10: この添字順は §10.2 の行順であり、出荷後は変更しない ──────
        public const int LNet = 0, LPrice = 1, LFin = 2, LLic = 3, LEvt = 4, LDel = 5, LDel2 = 6,
            LAuc = 7, LEle = 8, LReg = 9, LIpo = 10, LEq = 11, LCap = 12, LBo = 13, LGb = 14,
            LLob = 15, LMa = 16, LAt = 17, LAcc = 18, LGen = 19, LEnd = 20;

        public static readonly IReadOnlyList<LessonInfo> Table = BuildTable();

        private static LessonInfo[] BuildTable() => new[]
        {
            new LessonInfo(LNet,   "L-NET",   "lesson.lnet.category",   "lesson.lnet.how",   "lesson.lnet.why",   LessonMilestone.MA),
            new LessonInfo(LPrice, "L-PRICE", "lesson.lprice.category", "lesson.lprice.how", "lesson.lprice.why", LessonMilestone.MA),
            new LessonInfo(LFin,   "L-FIN",   "lesson.lfin.category",   "lesson.lfin.how",   "lesson.lfin.why",   LessonMilestone.MA),
            new LessonInfo(LLic,   "L-LIC",   "lesson.llic.category",   "lesson.llic.how",   "lesson.llic.why",   LessonMilestone.MA),
            new LessonInfo(LEvt,   "L-EVT",   "lesson.levt.category",   "lesson.levt.how",   "lesson.levt.why",   LessonMilestone.MA),
            new LessonInfo(LDel,   "L-DEL",   "lesson.ldel.category",   "lesson.ldel.how",   "lesson.ldel.why",   LessonMilestone.MA),
            new LessonInfo(LDel2,  "L-DEL-2", "lesson.ldel2.category",  null,                "lesson.ldel2.why",  LessonMilestone.MA),
            new LessonInfo(LAuc,   "L-AUC",   "lesson.lauc.category",   "lesson.lauc.how",   "lesson.lauc.why",   LessonMilestone.MA),
            new LessonInfo(LEle,   "L-ELE",   "lesson.lele.category",   "lesson.lele.how",   "lesson.lele.why",   LessonMilestone.MA),
            new LessonInfo(LReg,   "L-REG",   "lesson.lreg.category",   "lesson.lreg.how",   "lesson.lreg.why",   LessonMilestone.MA),
            new LessonInfo(LIpo,   "L-IPO",   "lesson.lipo.category",   "lesson.lipo.how",   "lesson.lipo.why",   LessonMilestone.MB),
            new LessonInfo(LEq,    "L-EQ",    "lesson.leq.category",    "lesson.leq.how",    "lesson.leq.why",    LessonMilestone.MB),
            new LessonInfo(LCap,   "L-CAP",   "lesson.lcap.category",   "lesson.lcap.how",   "lesson.lcap.why",   LessonMilestone.MB),
            new LessonInfo(LBo,    "L-BO",    "lesson.lbo.category",    "lesson.lbo.how",    "lesson.lbo.why",    LessonMilestone.MB),
            new LessonInfo(LGb,    "L-GB",    "lesson.lgb.category",    "lesson.lgb.how",    "lesson.lgb.why",    LessonMilestone.MB),
            new LessonInfo(LLob,   "L-LOB",   "lesson.llob.category",   "lesson.llob.how",   "lesson.llob.why",   LessonMilestone.MB),
            new LessonInfo(LMa,    "L-MA",    "lesson.lma.category",    "lesson.lma.how",    "lesson.lma.why",    LessonMilestone.MC),
            new LessonInfo(LAt,    "L-AT",    "lesson.lat.category",    "lesson.lat.how",    "lesson.lat.why",    LessonMilestone.MC),
            new LessonInfo(LAcc,   "L-ACC",   "lesson.lacc.category",   "lesson.lacc.how",   "lesson.lacc.why",   LessonMilestone.MC),
            new LessonInfo(LGen,   "L-GEN",   "lesson.lgen.category",   "lesson.lgen.how",   "lesson.lgen.why",   LessonMilestone.MA),
            new LessonInfo(LEnd,   "L-END",   "lesson.lend.category",   "lesson.lend.how",   "lesson.lend.why",   LessonMilestone.MD),
        };

        /// <summary>
        /// **段階の錠前**（C-11 表示）。トリガ（<see cref="ShouldPresent"/>）とは
        /// 別物——こちらは「そもそも一覧の中で触れるか」、トリガは「いま提示すべきか」。
        /// </summary>
        public static bool IsUnlocked(WorldState s, int lessonIndex) => Table[lessonIndex].Milestone switch
        {
            LessonMilestone.MA => true,
            LessonMilestone.MB => (int)s.Stage >= (int)Stage.Growth,
            LessonMilestone.MC => (int)s.Stage >= (int)Stage.National,
            LessonMilestone.MD => s.CampaignAchievedTick.HasValue,
            _ => throw new ArgumentOutOfRangeException(nameof(lessonIndex)),
        };

        public static bool ShouldPresent(WorldState s, int lessonIndex, bool lDelWhyOpened = false)
        {
            switch (lessonIndex)
            {
                case LNet: case LLic: case LPrice: case LFin:
                    // t=0／t=1 が「最初に意味を持つ時点」。以後ずっと成立（水準化。本ファイル冒頭の doc）。
                    return true;
                case LEvt:
                    return s.MinorEventLog.Count > 0;
                case LDel:
                    return s.Tick.Value >= 3;
                case LDel2:
                    return lDelWhyOpened;
                case LAuc:
                    // 初回オークション告知が「一度でも成立したか」。`ActiveLots` は決済後に空へ戻るため、
                    // `AuctionIndex > 0`（初回が決済まで進んだ）を併せて水準化する。
                    return s.ActiveLots.Count > 0 || s.AuctionIndex > 0;
                case LEle:
                    // 初回選挙（絶対ティック）の 4 ティック前。`PoliticsStep.Params` は実行時に使う
                    // 実体そのもの（`PoliticsParams.Default()` の複製ではない）。
                    return !s.ShowcaseTermEnabled && s.Tick.Value >= Politics.PoliticsStep.Params.FirstElectionTick - 4;
                case LReg:
                    return s.MinorEventLog.Exists(e => e.Kind == MinorEventKind.RegulatoryInquiry);
                case LIpo: case LEq: case LCap: case LBo: case LGb: case LLob:
                    return (int)s.Stage >= (int)Stage.Growth;
                case LMa: case LAt: case LAcc:
                    return (int)s.Stage >= (int)Stage.National;
                case LGen:
                    // 初代（添字 0）には告知が無い（`NewGameWorld.InitGenerationSchedule` の doc コメント）。
                    // 添字 1 が「最初の世代交代」の告知ティック。
                    return !s.ShowcaseTermEnabled && s.Tick.Value >= s.GenAnnTick[1].Value;
                case LEnd:
                    return s.CampaignAchievedTick.HasValue;
                default:
                    throw new ArgumentOutOfRangeException(nameof(lessonIndex));
            }
        }
    }
}
