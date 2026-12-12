using System;
using System.Collections.Generic;
using Carrier.Core.Campaign;
using Carrier.Core.Economy;
using Carrier.Core.Model;

namespace Carrier.Core.Achievements
{
    /// <summary>
    /// 実績 1 件分の静的メタデータ・実装状況（`docs/core/game-design.md` §13.2）。
    /// `Lessons.LessonInfo` と同型（`Carrier.Core.Lessons.Lessons` 参照）。
    /// </summary>
    public enum AchievementStatus
    {
        /// <summary>本発注（Phase C⑦）で条件式を実装した。</summary>
        Implemented = 0,
        PendingFr113 = 1,
        StoppedD31 = 2,
    }

    public readonly struct AchievementInfo
    {
        public readonly int Id;
        public readonly string ShortName;              // 例: "A-01"（判定記録・テスト出力用）
        public readonly string NameLocKey;
        public readonly string ConditionLocKey;
        public readonly AchievementStatus Status;
        /// <summary><see cref="AchievementStatus.StoppedD31"/> のときだけ有効。それ以外は null。</summary>
        public readonly string? StopReasonLocKey;

        public AchievementInfo(int id, string shortName, string nameLocKey, string conditionLocKey,
                                AchievementStatus status, string? stopReasonLocKey = null)
        {
            Id = id; ShortName = shortName; NameLocKey = nameLocKey; ConditionLocKey = conditionLocKey;
            Status = status; StopReasonLocKey = stopReasonLocKey;
        }
    }

    public static class Achievements
    {
        // ── 添字は `docs/core/game-design.md` §13.2 の ID（A-01 ＝ 0）と 1 対 1。出荷後は変更しない ─────
        public const int A01 = 0, A02 = 1, A03 = 2, A04 = 3, A05 = 4, A06 = 5, A07 = 6, A08 = 7,
            A09 = 8, A10 = 9, A11 = 10, A12 = 11, A13 = 12, A14 = 13, A15 = 14, A16 = 15, A17 = 16,
            A18 = 17, A19 = 18, A20 = 19, A21 = 20, A22 = 21;

        /// <summary>プレイヤー会社の実体 ID。単一プレイヤー・添字 0（`NewGameWorld.cs`）。</summary>
        private static readonly EntityId Player = new EntityId(1);

        // A-22「新参者」の参入社同定ロジック（`Active && EntryTick.Value > 0`。固定スロット廃止）は
        // `ShouldUnlock` の `A22` ケース直上のコメントに集約する。

        public const int A22MinCoexistTicks = A22StreakTargetTicks;

        /// <summary>
        /// A-22「全国シェア45%を維持する」の連続ティック数目標。`#111 NationalShareStreak`の
        /// 判定に使う——FR-113条件3と同じ12ティックに確定。
        /// `A22MinCoexistTicks`はこの値から導出する（上記参照）。
        /// </summary>
        public const int A22StreakTargetTicks = 12;

        public static readonly IReadOnlyList<AchievementInfo> Table = BuildTable();

        private static AchievementInfo[] BuildTable() => new[]
        {
            new AchievementInfo(A01, "A-01", "ach.a01.name", "ach.a01.cond", AchievementStatus.Implemented),
            new AchievementInfo(A02, "A-02", "ach.a02.name", "ach.a02.cond", AchievementStatus.Implemented),
            new AchievementInfo(A03, "A-03", "ach.a03.name", "ach.a03.cond", AchievementStatus.Implemented),
            new AchievementInfo(A04, "A-04", "ach.a04.name", "ach.a04.cond",
                AchievementStatus.StoppedD31, "ach.stop.a04"),
            new AchievementInfo(A05, "A-05", "ach.a05.name", "ach.a05.cond", AchievementStatus.Implemented),
            new AchievementInfo(A06, "A-06", "ach.a06.name", "ach.a06.cond", AchievementStatus.Implemented),
            new AchievementInfo(A07, "A-07", "ach.a07.name", "ach.a07.cond", AchievementStatus.Implemented),
            new AchievementInfo(A08, "A-08", "ach.a08.name", "ach.a08.cond", AchievementStatus.Implemented),
            new AchievementInfo(A09, "A-09", "ach.a09.name", "ach.a09.cond", AchievementStatus.Implemented),
            new AchievementInfo(A10, "A-10", "ach.a10.name", "ach.a10.cond", AchievementStatus.Implemented),
            new AchievementInfo(A11, "A-11", "ach.a11.name", "ach.a11.cond",
                AchievementStatus.StoppedD31, "ach.stop.a11"),
            // A-12 は凍結（54 点の 224: 免許が帯域単位でマーケットを持たず、仕様の「全 6 マーケット」を数えられない。遊びへの効きも小さい）
            new AchievementInfo(A12, "A-12", "ach.a12.name", "ach.a12.cond",
                AchievementStatus.StoppedD31, "ach.stop.a12"),
            new AchievementInfo(A13, "A-13", "ach.a13.name", "ach.a13.cond", AchievementStatus.Implemented),
            new AchievementInfo(A14, "A-14", "ach.a14.name", "ach.a14.cond", AchievementStatus.Implemented),
            new AchievementInfo(A15, "A-15", "ach.a15.name", "ach.a15.cond", AchievementStatus.Implemented),
            new AchievementInfo(A16, "A-16", "ach.a16.name", "ach.a16.cond", AchievementStatus.Implemented),
            new AchievementInfo(A17, "A-17", "ach.a17.name", "ach.a17.cond", AchievementStatus.Implemented),
            new AchievementInfo(A18, "A-18", "ach.a18.name", "ach.a18.cond", AchievementStatus.Implemented),
            new AchievementInfo(A19, "A-19", "ach.a19.name", "ach.a19.cond", AchievementStatus.Implemented),
            new AchievementInfo(A20, "A-20", "ach.a20.name", "ach.a20.cond", AchievementStatus.Implemented),
            new AchievementInfo(A21, "A-21", "ach.a21.name", "ach.a21.cond", AchievementStatus.Implemented),
            new AchievementInfo(A22, "A-22", "ach.a22.name", "ach.a22.cond", AchievementStatus.Implemented),
        };

        public static bool ShouldUnlock(WorldState s, int achievementIndex)
        {
            switch (achievementIndex)
            {
                case A01:
                {
                    // 初回免許＝プレイヤーが最初に保有した免許（`Licenses` は末尾追記のみ・
                    // `NewGameWorld` がゲーム開始時に 1 枚だけ付与する。判定記録 101 §2）。
                    for (int i = 0; i < s.Licenses.Count; i++)
                    {
                        License lic = s.Licenses[i];
                        if (lic.Holder != Player) continue;
                        if (lic.Milestones.Length == 0) return false;
                        Milestone m0 = lic.Milestones[0];
                        return m0.Met && s.Tick.Value <= m0.Deadline.Value;
                    }
                    return false;
                }
                case A02:
                {
                    long total = 0;
                    for (int m = 0; m < Dim.Markets; m++)
                        for (int seg = 0; seg < Dim.Segments; seg++)
                            total += s.SubN[WorldState.IdxCMS(0, m, seg)];
                    return total >= 1_000_000;
                }
                case A03:
                {
                    int len = Dim.EbitMa4Len;
                    int slot = ((s.Tick.Value - 1) % len + len) % len;
                    return s.EbitMa4[0 * len + slot] > Money.Zero;
                }
                case A05:
                    return s.CompaniesArr[0].Listed;
                case A06:
                {
                    for (int i = 0; i < s.TradeLog.Count; i++)
                    {
                        TradeRecord tr = s.TradeLog[i];
                        if (tr.Issuer != Player) continue;
                        if (tr.Kind == TradeKind.A3 || tr.Kind == TradeKind.A4) return true;
                    }
                    return false;
                }
                case A07:
                    return s.CreditStreak >= 8;
                case A08:
                {
                    int marketsServed = CampaignJudgment.Fr113Condition1Progress(s).MarketsServed;
                    return marketsServed >= 4;
                }
                case A09:
                {
                    for (int i = 0; i < s.MergerPending.Count; i++)
                        if (s.MergerPending[i].State == MergerState.Approved) return true;
                    return false;
                }
                case A10:
                {
                    for (int i = 0; i < s.MergerPending.Count; i++)
                    {
                        MergerCase mc = s.MergerPending[i];
                        if (mc.State == MergerState.Approved && mc.DivestBp is { Length: > 0 }) return true;
                    }
                    return false;
                }
                case A12:
                {
                    // `License` に `Market` は無く `Band` と `Gen` しか無い（`NewGameWorld.cs` の
                    // doc コメント）。§13.1 の許可変数「免許枚数」に対応する既存状態は帯域単位の
                    // 保有であり、`docs/core/game-design.md` §13.2 の「6 マーケット」という文言は `Dim.Bands == 6`
                    // と数が一致するための表記のゆれと読む（判定記録 101 §2 に回付）。
                    // 同一帯域を異なる世代（`Gen`）で複数回落札しうるため、単純な保有枚数ではなく
                    // **異なる帯域の数**を数える。
                    Span<bool> bandHeld = stackalloc bool[Dim.Bands];
                    for (int i = 0; i < s.Licenses.Count; i++)
                    {
                        License lic = s.Licenses[i];
                        if (lic.Holder == Player && lic.Status == LicenseStatus.Active) bandHeld[lic.Band] = true;
                    }
                    int distinct = 0;
                    for (int b = 0; b < Dim.Bands; b++) if (bandHeld[b]) distinct++;
                    return distinct >= Dim.Bands;
                }
                case A20:
                {
                    AuctionLossRecovery rec = s.AuctionLossRecovery;
                    if (!rec.LossTick.HasValue) return false;
                    if (s.Tick.Value - rec.LossTick.Value.Value > 8) return false;
                    return QualityIndex.NationalPopWeightedQuality(s) >= rec.QualityAtLoss;
                }
                case A13:
                    // 「キャンペーン達成条件を満たす」＝ FR-113 達成そのもの。
                    return s.CampaignAchievedTick.HasValue;
                case A14:
                    return s.CampaignAchievedTick.HasValue && s.Difficulty == Difficulty.Harsh;
                case A15:
                    // 「一度も制裁ラダー第 2 段（課徴金）に至らずに達成する」。
                    return s.CampaignAchievedTick.HasValue && s.ScoreAcc.SanctionGe2Count == 0;
                case A16:
                    // 「一度もロビイングを行わずに達成する」。`s.LobbyCampaigns` は追記のみで
                    // 除去されない（`LobbyEngine.WithinCumulativeCap` の前提。判定記録に grep 範囲）
                    // ため `Count` がそのまま「これまでに起票した総数」になる。
                    return s.CampaignAchievedTick.HasValue && s.LobbyCampaigns.Count == 0;
                case A17:
                    return s.LobbyCampaigns.Count >= 10 && s.ScoreAcc.LobbyExposedCount == 0;
                case A18:
                    // 「全 3 レジームを政権として経験したうえで達成する」——条件文に「達成する」があり
                    // FR-113 に紐付く。**発注書は本実績を「FR-113 非依存」と分類していたが、
                    // 条件文を再確認したところ誤りであったため訂正する**（A-11 の事実誤認訂正と同型。
                    // 判定記録参照）。「経験」自体（`#114`）の追跡は FR-113 非依存で毎ティック進むが、
                    // 解除の判定はキャンペーン達成後に限る。
                    return s.CampaignAchievedTick.HasValue
                        && s.RegimeExperienced[(int)Regime.LIB]
                        && s.RegimeExperienced[(int)Regime.SOC]
                        && s.RegimeExperienced[(int)Regime.IND];
                case A19:
                    // 「全 5 世代で、切替から 8 ティック以内に genmix ≥ 0.85 を達成する」——
                    // ここでの「達成する」は genmix 閾値到達を指し、キャンペーン達成とは無関係
                    // （FR-113 非依存。`#113` は `CampaignJudgment` が毎ティック進める）。
                    for (int g = 0; g < Dim.Gens; g++) if (!s.GenMixWindowAchieved[g]) return false;
                    return true;
                case A21:
                    // 「達成後 40 ティック継続する」。
                    return s.CampaignAchievedTick.HasValue
                        && s.Tick.Value - s.CampaignAchievedTick.Value.Value >= 40;
                case A22:
                {
                    int found = 0;
                    for (int c = 0; c < Dim.Companies; c++)
                    {
                        Company co = s.CompaniesArr[c];
                        if (!co.Active || co.EntryTick.Value <= 0) continue;
                        if (s.Tick.Value - co.EntryTick.Value < A22MinCoexistTicks) return false;
                        found++;
                    }
                    if (found < 2) return false;
                    return s.NationalShareStreak >= A22StreakTargetTicks;
                }
                default:
                    return false;   // 未実装・停止項目（A-04・A-11）
            }
        }

        /// <summary>
        /// **毎ティック 1 回、全 22 件を評価し、新たに真になったものだけ `MarkAchievement` する。**
        /// ティック進行の 1 か所からのみ呼ぶ（`Lessons` と異なり画面遅延評価ではない。本ファイル
        /// 冒頭の doc 参照）。既に解除済み（`#83[i] == true`）は再評価してもコストが小さいよう
        /// 先に弾く。**戻り値（新規解除の添字）は呼び手が通知に使わない**——`ILessonLog` の既読化が
        /// 一切通知しない先例に倣い、実績解除も通知は出さない（判定記録 101 §2.14）。それでも
        /// 戻り値そのものは残す——将来の消費者（例: 実績専用の演出）や単体テストが「何が新規解除
        /// されたか」を直接検証できるようにするため（呼び手が使わなくても構わない設計）。
        /// </summary>
        public static List<int>? CheckAll(WorldState s, Lessons.ILessonLog log)
        {
            List<int>? unlocked = null;
            for (int i = 0; i < Table.Count; i++)
            {
                if (Table[i].Status != AchievementStatus.Implemented) continue;
                if (s.Achievements[i]) continue;
                if (!ShouldUnlock(s, i)) continue;
                log.MarkAchievement(s, i);
                (unlocked ??= new List<int>()).Add(i);
            }
            return unlocked;
        }
    }
}
