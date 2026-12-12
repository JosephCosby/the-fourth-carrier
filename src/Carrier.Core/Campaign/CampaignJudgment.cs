using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Campaign
{
    public static class CampaignJudgment
    {
        private const int PlayerSlot = AuctionValuation.PlayerSlot;

        /// <summary>プレイヤー会社の実体 ID（`Achievements.Player` と同一の会社 ID。`NewGameWorld.cs`）。</summary>
        private static readonly EntityId Player = new EntityId(1);

        /// <summary>A-22 の連続（`#111`）の閾値 ＝ 45%（`docs/core/game-design.md` §12.1 の替える前の条件。FR-113 は首位の連続 `#151` に替えた）。</summary>
        private static readonly Fx ShareThreshold45 = PoliticsNumerics.Ratio(45, 100);

        /// <summary>A-19「技術史」の genmix 閾値 ＝ 0.85（`docs/core/game-design.md` §13.2）。</summary>
        private static readonly Fx GenMixThreshold85 = PoliticsNumerics.Ratio(85, 100);

        /// <summary>A-19 のウィンドウ長 ＝ 8 ティック（`docs/core/game-design.md` §13.2「切替から 8 ティック以内」）。</summary>
        private const int GenMixWindowLen = 8;

        /// <summary>FR-113 条件 3: 首位を続けるティック数 ＝ 12（`docs/core/game-design.md` §12.1）。</summary>
        public const int LeadStreakTargetTicks = 12;

        private const long StageGrowthSubsThreshold = 5_000_000;

        /// <summary>
        /// M-C（`Growth`→`National`）到達条件の商用提供マーケット数閾値＝4
        /// （`docs/core/game-design.md` §1.3 S3・§10.3。「上場済み ∧ 免許を保有し商用提供しているマーケット数 ≥ 4」）。
        /// </summary>
        private const int StageNationalMinMarkets = 4;

        /// <summary>
        /// **本体**。`T17_HistoryRing` の末尾から 1 ティックにつき 1 回呼ぶ。
        /// </summary>
        public static void EvaluateAndRecord(TickCtx x)
        {
            WorldState s = x.S;

            UpdateNationalShareStreak(s);
            UpdateShareLeadStreak(s);
            EvaluateFr113(x);
            UpdateRoicPostAchieveAccumulator(x);
            UpdateGenMixWindowFlags(s);
            UpdateRegimeExperienced(s);
            AdvanceStage(x);
        }

        private static void AdvanceStage(TickCtx x)
        {
            WorldState s = x.S;

            if (s.Stage == Stage.Founding)
            {
                if (AuctionValuation.Subscribers(s, PlayerSlot) >= StageGrowthSubsThreshold)
                {
                    s.Stage = Stage.Growth;
                    x.Ev.Add(new StageAdvancedToGrowth(s.Tick));
                }
            }
            else if (s.Stage == Stage.Growth)
            {
                if (Fr113Condition2Listed(s) && CommercialMarketsServed(s) >= StageNationalMinMarkets)
                {
                    s.Stage = Stage.National;
                    x.Ev.Add(new StageAdvancedToNational(s.Tick));
                }
            }
        }

        /// <summary>
        /// M-C入口条件の主語「免許を保有し商用提供しているマーケット数」（`docs/core/game-design.md` §1.3 S3）。
        /// `Concentration.IsPresent`（`docs/core/economy.md`§4.3 presence 述語＝免許保有∧カバレッジ閾値）を
        /// プレイヤーについて全マーケットへ適用し数える。
        /// </summary>
        private static int CommercialMarketsServed(WorldState s)
        {
            int n = 0;
            for (int m = 0; m < Dim.Markets; m++)
                if (Concentration.IsPresent(s, PlayerSlot, m, in PresenceRule.Default)) n++;
            return n;
        }

        /// <summary>A-22 用の連続カウンタ（`#111`）。45% 未満に落ちれば 0 に戻る。</summary>
        private static void UpdateNationalShareStreak(WorldState s)
        {
            Fx share = AuctionValuation.NationalShare(s, PlayerSlot);
            if (share >= ShareThreshold45) s.NationalShareStreak++;
            else s.NationalShareStreak = 0;
        }

        /// <summary>
        /// FR-113 条件 3 の連続カウンタ（`#151`）。自社の全国加入者数が稼働中の AI 全社のどれよりも多い（同率は首位でない）なら +1、でなければ 0。
        /// 加入者数どうしで比べる（シェアは同じ分母なので順序が同じで、丸めの同率を作らない）。
        /// </summary>
        private static void UpdateShareLeadStreak(WorldState s)
        {
            if (IsShareLeader(s)) s.ShareLeadStreak++;
            else s.ShareLeadStreak = 0;
        }

        public static bool IsShareLeader(WorldState s)
        {
            long mine = AuctionValuation.Subscribers(s, PlayerSlot);
            if (mine <= 0) return false;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (c == PlayerSlot || !s.CompaniesArr[c].Active) continue;
                if (AuctionValuation.Subscribers(s, c) >= mine) return false;
            }
            return true;
        }

        public static (int BandsHeld, int MarketsServed) Fr113Condition1Progress(WorldState s)
        {
            System.Span<bool> bandHeld = stackalloc bool[Dim.Bands];
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder == Player && lic.Status == LicenseStatus.Active) bandHeld[lic.Band] = true;
            }
            int distinctBands = 0;
            for (int b = 0; b < Dim.Bands; b++) if (bandHeld[b]) distinctBands++;

            int marketsServed = CommercialMarketsServed(s);
            return (distinctBands, marketsServed);
        }

        /// <summary>条件 2（`docs/core/game-design.md` §12.1）: 上場を維持している。恒真条件（A-05 と同じ既存状態）。`public`。</summary>
        public static bool Fr113Condition2Listed(WorldState s) => s.CompaniesArr[PlayerSlot].Listed;

        /// <summary>条件 3（`docs/core/game-design.md` §12.1）の進捗: 全国シェアの首位の連続ティック数（目標 LeadStreakTargetTicks）。`public`。</summary>
        public static int Fr113Condition3StreakTicks(WorldState s) => s.ShareLeadStreak;

        /// <summary>
        /// 条件 2・3 が**同時に真になった最初のティック**で（条件 1 は凍結） `#7`・`#84.AchievedTick` を同時に書き、
        /// 非モーダル通知イベントを発行する。既に達成済みなら何もしない（一方向）。
        /// </summary>
        private static void EvaluateFr113(TickCtx x)
        {
            WorldState s = x.S;
            if (s.CampaignAchievedTick.HasValue) return;   // 既に達成済み（endless。§12.2）

            // 条件 1（全 6 市場の免許）は凍結で判定しない（goal-system.md §1.1・game-design.md §12.1 の表）
            if (!Fr113Condition2Listed(s)) return;
            if (Fr113Condition3StreakTicks(s) < LeadStreakTargetTicks) return;

            // 条件 2・3 が同時に真——検出点はここ 1 箇所。ドリフト防止のため同一ブロックで書く。
            s.CampaignAchievedTick = s.Tick;
            s.ScoreAcc.AchievedTick = s.Tick;
            x.Ev.Add(new CampaignAchieved(s.Tick));
        }

        /// <summary>
        /// キャンペーンスコア「資本効率」成分（`docs/core/game-design.md` §12.3）用。達成後 40 ティックの
        /// ROIC 生標本を `#112` へ書き、その場で移動平均を導出して `#84.RoicMa40` へ書く
        /// （`hist_head` と同じ規律: 値は導出式からのみ書く。二重管理を作らない）。
        /// `IC_{t-1}` は `IC_t` で代用する（`PriceFormation.cs` の唯一の `RoicBps` 呼び出し箇所
        /// が同じ近似を採用している既存の先例。判定記録参照）。
        /// </summary>
        private static void UpdateRoicPostAchieveAccumulator(TickCtx x)
        {
            WorldState s = x.S;
            if (!s.CampaignAchievedTick.HasValue) return;

            long idx = s.Tick.Value - s.CampaignAchievedTick.Value.Value;
            if (idx < 0 || idx >= Dim.RoicPostAchieveLen) return;

            Money ic = Roic.InvestedCapital(s, PlayerSlot);
            Money nopat = Roic.Nopat(x.OperatingIncomeByCompany[PlayerSlot], s.Regime);
            long bps = Roic.RoicBps(nopat, ic, ic);
            s.RoicPostAchieveBps[idx] = bps;

            int n = (int)idx + 1;
            System.Int128 sum = System.Int128.Zero;
            for (int k = 0; k < n; k++) sum += s.RoicPostAchieveBps[k];
            long avgBps = DivRound.NarrowToInt64(
                DivRound.Div(sum, (System.Int128)n, Rounding.Floor), "CampaignJudgment.RoicMa40");
            s.ScoreAcc.RoicMa40 = PoliticsNumerics.Ratio(avgBps, 10_000);
        }

        /// <summary>
        /// A-19「技術史」用。世代 `g` への切替（`#24 gen_sw_tick[g]`）から 8 ティック以内に
        /// 自社全体（マーケット横断）の genmix が 0.85 以上へ到達したことがあれば `#113[g]` を立てる。
        /// 初代（`g = 0`）は `#24[0] == 0`（未設定）であるため、ゲーム開始からの 8 ティック窓とする。
        /// </summary>
        private static void UpdateGenMixWindowFlags(WorldState s)
        {
            for (int g = 0; g < Dim.Gens; g++)
            {
                if (s.GenMixWindowAchieved[g]) continue;

                long windowStart;
                if (g == 0) windowStart = 0;
                else
                {
                    if (s.GenSwTick[g].Value <= 0) continue;   // まだ切替していない
                    windowStart = s.GenSwTick[g].Value;
                }
                if (s.Tick.Value < windowStart || s.Tick.Value > windowStart + GenMixWindowLen) continue;

                if (CompanyWideGenMix(s, PlayerSlot) >= GenMixThreshold85) s.GenMixWindowAchieved[g] = true;
            }
        }

        /// <summary>
        /// 自社全体（マーケット横断）の genmix。`QualityIndex.GenMix(s, c, m)` と同一の式を、
        /// マーケット単位に固定せず全マーケットの設備を合算して評価する（A-19 の条件式に
        /// マーケットの指定が無いため。判定記録に設計判断として明記）。
        /// </summary>
        private static Fx CompanyWideGenMix(WorldState s, int c)
        {
            int cur = s.CurrentGen;
            if (cur < 0 || cur >= Dim.Gens) return Fx.Zero;
            long perfCur = s.GenPerf[cur].Raw;
            if (perfCur <= 0) return Fx.Zero;

            System.Int128 acc = System.Int128.Zero, wSum = System.Int128.Zero;
            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Gens; g++)
            {
                long e = s.Stations[WorldState.IdxCMG(c, m, g)].Raw;
                if (e <= 0) continue;
                long pg = s.GenPerf[g].Raw;
                if (pg <= 0) continue;
                System.Int128 w = (System.Int128)e * pg;
                System.Int128 r = DivRound.Div((System.Int128)pg * Fx.OneRaw, (System.Int128)perfCur, Rounding.Floor);
                wSum += w;
                acc += w * r;
            }
            if (wSum == System.Int128.Zero) return Fx.Zero;

            System.Int128 q = DivRound.Div(acc, wSum, Rounding.Floor);
            if (q <= System.Int128.Zero) return Fx.Zero;
            if (q >= (System.Int128)Fx.OneRaw) return Fx.One;
            return new Fx((long)q);
        }

        /// <summary>A-18「逆風の中で」用。現在レジームを経験マスク（`#114`）へ記録する（単調）。</summary>
        private static void UpdateRegimeExperienced(WorldState s) => s.RegimeExperienced[(int)s.Regime] = true;
    }
}
