using System;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.Politics;

namespace Carrier.Core.Campaign
{
    public static class CampaignScore
    {
        private const int PlayerSlot = AuctionValuation.PlayerSlot;

        /// <summary>
        /// 達成速度（`docs/core/game-design.md` §12.3）＝ `1000 × (200 − 達成ティック) / 100`。達成前は 0。
        /// </summary>
        public static long AchievementSpeed(WorldState s)
        {
            if (!s.CampaignAchievedTick.HasValue) return 0;
            long tick = s.CampaignAchievedTick.Value.Value;
            long numerator = 1000 * (200 - tick);   // 200 期を超えると負。下限は仕様に無い DEFER(D-46)
            return DivRound.NarrowToInt64(
                DivRound.Div((System.Int128)numerator, (System.Int128)100, Rounding.Floor),
                "CampaignScore.AchievementSpeed");
        }

        public static Fx DifficultyMultiplier(WorldState s) => s.Difficulty switch
        {
            Difficulty.Challenge => PoliticsNumerics.Ratio(135, 100),
            Difficulty.Harsh => PoliticsNumerics.Ratio(180, 100),
            _ => PoliticsNumerics.Ratio(100, 100),
        };

        /// <summary>
        /// 事業規模（`docs/core/game-design.md` §12.3）＝ `全国シェア × カバレッジ加重品質指数 × 100`。
        /// 「カバレッジ加重品質指数」＝ `QualityIndex.NationalPopWeightedQuality`
        /// （`SR-B1n`。コード内コメントで「全国人口カバレッジ加重品質指数」と明記されている同一量）。
        /// </summary>
        public static long BusinessScale(WorldState s)
        {
            Fx share = AuctionValuation.NationalShare(s, PlayerSlot);
            Fx quality = QualityIndex.NationalPopWeightedQuality(s);
            Fx product = Fx.Mul(share, quality, Rounding.Floor);
            return EconParams.FxToBps(product);   // 「× 100」（`EconParams` の "Bps" は実は %pt 換算＝× 100）
        }

        /// <summary>
        /// 資本効率（`docs/core/game-design.md` §12.3）＝ `平均 ROIC_ma（達成後 40 ティックの移動平均）× 100`。
        /// `#84 score_acc.RoicMa40` は `CampaignJudgment.EvaluateAndRecord` が毎ティック導出して書く
        /// （達成前・未達成時は 0）。
        /// </summary>
        public static long CapitalEfficiency(WorldState s) => EconParams.FxToBps(s.ScoreAcc.RoicMa40);

        /// <summary>
        /// 資本蓄積の生の比率（自己資本 ÷ 経過ティック数）の材料（表示用）。経過ティック数 0 のときは
        /// 自己資本のみ返す（0 除算を避ける。ゲーム開始直後の表示上の便宜）。
        /// </summary>
        public static (Money Equity, long ElapsedTicks) CapitalAccumulationRaw(WorldState s)
            => (BusinessEconomy.Equity(s, PlayerSlot), s.Tick.Value);

        /// <summary>
        /// 資本蓄積（`docs/core/game-design.md` §12.3）＝ `自己資本 ÷ 経過ティック数` を基準額で正規化し × 100。
        /// 基準額は創業時払込資本 `E_0`（<see cref="NewGameWorld.InitialEquity"/>。標準難易度の値で固定。
        /// 難易度差は難易度係数が担う）。仕様は基準額の値を定めていないため、他の成分（事業規模・資本効率）と
        /// 同じ「× 100」の尺度に置く＝「1 ティックあたり自己資本が `E_0` の何 %か」。経過 0 ティックは 0。
        /// 切り捨て（スコアを過大にしない）。
        /// </summary>
        public static long CapitalAccumulation(WorldState s)
        {
            long ticks = s.Tick.Value;
            if (ticks <= 0) return 0;
            Int128 num = (Int128)BusinessEconomy.Equity(s, PlayerSlot).Raw * 100;
            Int128 den = (Int128)ticks * NewGameWorld.InitialEquity;
            return DivRound.NarrowToInt64(DivRound.Div(num, den, Rounding.Floor), "CampaignScore.CapitalAccumulation");
        }

        /// <summary>
        /// 減点（`docs/core/game-design.md` §12.3）＝ 制裁ラダー第 2 段以上 −50／回・免許剥奪 −200／枚・
        /// ロビイング発覚 −80／回。`#84 score_acc` の既存 3 カウンタで足りる（`SL-4` の「読み手が無い」
        /// 状態をここで解消する）。
        /// </summary>
        public static long Deductions(WorldState s)
            => -50L * s.ScoreAcc.SanctionGe2Count
             - 200L * s.ScoreAcc.LicenseRevokedCount
             - 80L * s.ScoreAcc.LobbyExposedCount;

        /// <summary>
        /// スコア合計（§12.3）＝ ( 達成速度 ＋ 事業規模 ＋ 資本効率 ＋ 資本蓄積 ) × 難易度係数 ＋ 減点。
        /// 成分の重みは表のとおり等しく 1。難易度係数は加点側だけに掛ける（減点は絶対額で定義されているため）。
        /// </summary>
        public static long Total(WorldState s)
        {
            long positive = AchievementSpeed(s) + BusinessScale(s) + CapitalEfficiency(s) + CapitalAccumulation(s);
            Fx scaled = Fx.Mul(Fx.FromInt(positive), DifficultyMultiplier(s), Rounding.Floor);
            return scaled.Raw / Fx.OneRaw + Deductions(s);
        }
    }
}
