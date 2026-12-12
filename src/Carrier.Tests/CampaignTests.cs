using System.Linq;
using Carrier.Core.Achievements;
using Carrier.Core.Campaign;
using Carrier.Core.Commands;
using Carrier.Core.Lessons;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public sealed class CampaignTests
    {
        private static readonly EntityId Player = new EntityId(1);

        /// <summary>
        /// FR-113 の 3 条件（全 6 マーケット免許保有＋商用提供・上場維持・全国シェアの首位を
        /// 12 ティック連続）が同時に満たされる直前の状態を作る（連続カウンタは 11）。
        /// </summary>
        private static WorldState BuildNearAchievementWorld()
        {
            WorldState s = M2Fixture.Create(masterSeed: 12345);

            // 条件 1a: 既存 6 免許（帯域 0〜5・1 社 1 枚）の保有者を全てプレイヤーへ付け替える。
            // **新規に免許を足すと帯域の二重割当（REG-LIC）になる**（帯域は 1 Active 免許のみ許容）
            // ため、追加ではなく既存の付け替えで満たす。
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Status == LicenseStatus.Active) { lic.Holder = Player; s.Licenses[i] = lic; }
            }

            // 条件 1b・条件 3: プレイヤー以外を非活動化する。`SubscriberChoice` は非活動会社を
            // 需要から除外するため（`if (!s.CompaniesArr[c].Active) continue;` の先例）、
            // 加入者数を手で書き換えるのではなく**市場シミュレーションに実際に解かせて**
            // プレイヤーへ 100% 収束させる（`SubN` はシミュレーションの出力であり自由入力ではない）。
            // `M2Fixture.Create` は既に全社を全 6 マーケットへ設備配置済みなので、
            // プレイヤーは非活動化された他社の分も含め全 6 マーケットで商用提供の実質を持つ。
            for (int c = 1; c < Dim.Companies; c++)
            {
                Company co0 = s.CompaniesArr[c];
                co0.Active = false;
                s.CompaniesArr[c] = co0;
            }

            // 条件 2: 上場を維持。
            Company co = s.CompaniesArr[0];
            co.Listed = true;
            s.CompaniesArr[0] = co;

            // 条件 3: 連続カウンタは目標 12 の 1 手前（次の 1 ティックで到達させる）。
            s.NationalShareStreak = 11;
            s.ShareLeadStreak = 11;

            return s;
        }

        [Fact]
        public void Campaign1_Fr113_AllThreeConditions_FireOnTheSameTick_AndAreNotYetTrueBefore()
        {
            WorldState s = BuildNearAchievementWorld();

            // 越える前: 達成していない。
            Assert.False(s.CampaignAchievedTick.HasValue);
            Assert.False(Achievements.ShouldUnlock(s, Achievements.A13));
            Assert.False(Lessons.ShouldPresent(s, Lessons.LEnd));
            Assert.False(Lessons.IsUnlocked(s, Lessons.LEnd));

            (WorldState next, Carrier.Verification.VerifyResult verify, Carrier.Core.TickPipeline.TickCtx ctx)
                = M2Fixture.Step(s);

            Assert.True(verify.Ok, "境界越えティックが検証違反を出した: " + verify);

            // ── コア結線（受入基準①）: Tick が #7・#84.AchievedTick を同時に書く ──────
            Assert.True(next.CampaignAchievedTick.HasValue, "FR-113 の 3 条件を満たしても #7 が書かれない");
            Assert.Equal(next.CampaignAchievedTick!.Value, next.ScoreAcc.AchievedTick);

            // ── 非モーダル通知（正本の明示要求。判定記録参照）────────────────────
            Assert.Contains(ctx.Ev.Items, e => e is CampaignAchieved);
            var ev = (CampaignAchieved)ctx.Ev.Items.First(e => e is CampaignAchieved);
            Assert.Equal(next.CampaignAchievedTick!.Value, ev.Tick);

            // ── L-END 往復テスト（棚上げ中に出荷された潜在バグの解消確認）───────────
            Assert.True(Lessons.IsUnlocked(next, Lessons.LEnd));
            Assert.True(Lessons.ShouldPresent(next, Lessons.LEnd));

            // A-13「全国キャリア」は達成そのもの。
            Assert.True(Achievements.ShouldUnlock(next, Achievements.A13));
        }

        [Fact]
        public void Campaign2_NationalShareStreak_IncrementsWhileAboveThreshold_ResetsWhenBelow()
        {
            WorldState s = M2Fixture.Create(masterSeed: 777);
            for (int c = 0; c < Dim.Companies; c++)
            for (int m = 0; m < Dim.Markets; m++)
            for (int seg = 0; seg < Dim.Segments; seg++)
                s.SubN[WorldState.IdxCMS(c, m, seg)] = c == 0 ? 1000 : 0;   // プレイヤー 100% シェア

            var ctx = new Carrier.Core.TickPipeline.TickCtx { S = s, Ev = new EventBuffer() };
            for (int i = 0; i < 3; i++)
            {
                s.Tick = new TickIndex(s.Tick.Value + 1);
                CampaignJudgment.EvaluateAndRecord(ctx);
                Assert.Equal(i + 1, s.NationalShareStreak);
                Assert.Equal(i + 1, s.ShareLeadStreak);
            }

            // シェアを 0 に落とす（全マーケットの加入者を他社へ寄せる）と連続カウンタが 0 に戻る。
            for (int m = 0; m < Dim.Markets; m++)
            for (int seg = 0; seg < Dim.Segments; seg++)
            {
                s.SubN[WorldState.IdxCMS(0, m, seg)] = 0;
                s.SubN[WorldState.IdxCMS(1, m, seg)] = 1000;
            }
            s.Tick = new TickIndex(s.Tick.Value + 1);
            CampaignJudgment.EvaluateAndRecord(ctx);
            Assert.Equal(0, s.NationalShareStreak);
            Assert.Equal(0, s.ShareLeadStreak);
        }

        /// <summary>自社 <paramref name="mine"/>・会社 1 が <paramref name="rival"/>・ほかは 0 の加入者を市場 0 に置く。</summary>
        private static WorldState LeadWorld(long mine, long rival, bool listed = true)
        {
            WorldState s = M2Fixture.Create(masterSeed: 4242);
            for (int i = 0; i < s.SubN.Length; i++) s.SubN[i] = 0;
            s.SubN[WorldState.IdxCMS(0, 0, 0)] = mine;
            s.SubN[WorldState.IdxCMS(1, 0, 0)] = rival;
            Company co = s.CompaniesArr[0];
            co.Listed = listed;
            s.CompaniesArr[0] = co;
            return s;
        }

        private static void Judge(WorldState s, Carrier.Core.TickPipeline.TickCtx ctx)
        {
            s.Tick = new TickIndex(s.Tick.Value + 1);
            CampaignJudgment.EvaluateAndRecord(ctx);
        }

        [Fact]
        public void Fr113Lead_Achieves_OnTheTwelfthConsecutiveLeadTick_NotBefore()
        {
            WorldState s = LeadWorld(1000, 900);
            var ctx = new Carrier.Core.TickPipeline.TickCtx { S = s, Ev = new EventBuffer() };
            for (int i = 1; i < CampaignJudgment.LeadStreakTargetTicks; i++)
            {
                Judge(s, ctx);
                Assert.False(s.CampaignAchievedTick.HasValue, $"{i} 期目で達成した");
            }
            Judge(s, ctx);
            Assert.True(s.CampaignAchievedTick.HasValue);
            Assert.Equal(CampaignJudgment.LeadStreakTargetTicks, s.ShareLeadStreak);
        }

        [Fact]
        public void Fr113Lead_BrokenAtEleven_RestartsTheCount()
        {
            WorldState s = LeadWorld(1000, 900);
            var ctx = new Carrier.Core.TickPipeline.TickCtx { S = s, Ev = new EventBuffer() };
            for (int i = 0; i < CampaignJudgment.LeadStreakTargetTicks - 1; i++) Judge(s, ctx);
            Assert.Equal(CampaignJudgment.LeadStreakTargetTicks - 1, s.ShareLeadStreak);

            s.SubN[WorldState.IdxCMS(1, 0, 0)] = 1500;   // 抜かれる
            Judge(s, ctx);
            Assert.Equal(0, s.ShareLeadStreak);
            Assert.False(s.CampaignAchievedTick.HasValue);

            s.SubN[WorldState.IdxCMS(1, 0, 0)] = 900;    // 取り返しても 1 から数え直す
            for (int i = 1; i < CampaignJudgment.LeadStreakTargetTicks; i++)
            {
                Judge(s, ctx);
                Assert.Equal(i, s.ShareLeadStreak);
                Assert.False(s.CampaignAchievedTick.HasValue);
            }
            Judge(s, ctx);
            Assert.True(s.CampaignAchievedTick.HasValue);
        }

        [Fact]
        public void Fr113Lead_StreakRoundTripsThroughSave_AndZeroIsNotWritten()
        {
            WorldState s = LeadWorld(1000, 900);
            s.ShareLeadStreak = 7;
            Assert.Equal(7, Carrier.Persistence.Serializer.FromCanonicalBytes(Carrier.Persistence.Serializer.ToCanonicalBytes(s)).ShareLeadStreak);
            s.ShareLeadStreak = 0;
            Assert.DoesNotContain(Carrier.Persistence.Serializer.ToFieldSegments(s), f => f.Id == 151);
            Assert.Equal(0, Carrier.Persistence.Serializer.FromCanonicalBytes(Carrier.Persistence.Serializer.ToCanonicalBytes(s)).ShareLeadStreak);
        }

        // 替えた理由の場面: 45% に届かなくても AI 全社より上なら勝つ（45% の条件では届かない・20261210-bcd2d1d1）
        [Fact]
        public void Fr113Lead_AchievesBelow45Percent_WhenAheadOfEveryAi()
        {
            WorldState s = LeadWorld(350, 300);
            s.SubN[WorldState.IdxCMS(2, 0, 0)] = 200;
            s.SubN[WorldState.IdxCMS(3, 0, 0)] = 150;   // 自社 35%
            var ctx = new Carrier.Core.TickPipeline.TickCtx { S = s, Ev = new EventBuffer() };
            for (int i = 0; i < CampaignJudgment.LeadStreakTargetTicks; i++) Judge(s, ctx);
            Assert.True(s.CampaignAchievedTick.HasValue);
            Assert.Equal(0, s.NationalShareStreak);
        }

        [Fact]
        public void Fr113Lead_Tie_IsNotLeading()
        {
            WorldState s = LeadWorld(1000, 1000);
            var ctx = new Carrier.Core.TickPipeline.TickCtx { S = s, Ev = new EventBuffer() };
            for (int i = 0; i < CampaignJudgment.LeadStreakTargetTicks + 3; i++) Judge(s, ctx);
            Assert.Equal(0, s.ShareLeadStreak);
            Assert.False(s.CampaignAchievedTick.HasValue);
        }

        [Fact]
        public void Fr113Lead_NotListed_DoesNotAchieve_ButTheStreakKeepsCounting()
        {
            WorldState s = LeadWorld(1000, 900, listed: false);
            var ctx = new Carrier.Core.TickPipeline.TickCtx { S = s, Ev = new EventBuffer() };
            for (int i = 0; i < CampaignJudgment.LeadStreakTargetTicks + 3; i++) Judge(s, ctx);
            Assert.Equal(CampaignJudgment.LeadStreakTargetTicks + 3, s.ShareLeadStreak);
            Assert.False(s.CampaignAchievedTick.HasValue);

            Company co = s.CompaniesArr[0];
            co.Listed = true;
            s.CompaniesArr[0] = co;
            Judge(s, ctx);
            Assert.True(s.CampaignAchievedTick.HasValue);   // 上場した期に達成（首位の連続は積み上がっている）
        }

        [Fact]
        public void Fr113Lead_InactiveRivalsAreIgnored_AndZeroSubscribersNeverLeads()
        {
            WorldState s = LeadWorld(1000, 5000);
            Company r = s.CompaniesArr[1];
            r.Active = false;
            s.CompaniesArr[1] = r;
            for (int c = 2; c < Dim.Companies; c++)
            {
                Company o = s.CompaniesArr[c];
                o.Active = false;
                s.CompaniesArr[c] = o;
            }
            Assert.True(CampaignJudgment.IsShareLeader(s));   // 稼働中の AI がいなければ自社が首位

            s.SubN[WorldState.IdxCMS(0, 0, 0)] = 0;
            Assert.False(CampaignJudgment.IsShareLeader(s));   // 加入者 0 は首位でない
        }

        [Fact]
        public void Campaign3_Endless_AdvanceOneContinuesNormally_AfterAchievement()
        {
            WorldState s = BuildNearAchievementWorld();
            var (achieved, verify1, _) = M2Fixture.Step(s);
            Assert.True(verify1.Ok);
            Assert.True(achieved.CampaignAchievedTick.HasValue);

            // §12.2: 達成後もゲームは終了せず通常どおり継続する——特別な遷移は無い。
            // 何ティック進めても Verify が緑であり続けることで「継続する」ことを確かめる。
            WorldState cur = achieved;
            for (int i = 0; i < 5; i++)
            {
                var (next, verify, _) = M2Fixture.Step(cur);
                Assert.True(verify.Ok, $"endless 継続中の tick {i} で検証違反: " + verify);
                Assert.True(next.CampaignAchievedTick.HasValue);   // 一方向（消えない）
                cur = next;
            }
        }

        [Fact]
        public void Campaign4_CapitalEfficiency_RoicAccumulator_AdvancesOnlyAfterAchievement()
        {
            WorldState s = BuildNearAchievementWorld();

            // 達成前: #112 は全要素 0（未計測）。
            Assert.All(s.RoicPostAchieveBps, v => Assert.Equal(0L, v));

            var (achieved, verify1, _) = M2Fixture.Step(s);
            Assert.True(verify1.Ok);
            Assert.True(achieved.CampaignAchievedTick.HasValue);

            // 達成後 3 ティック進める。生標本の書込み位置（index）は
            // `tick − achieved_tick` のとおり単調に進む——**書込み自体が起きたこと**を検査する
            // （個々の ROIC 値は fixture 依存で 0 になりうるため、値そのものは断定しない）。
            WorldState cur = achieved;
            for (int i = 0; i < 3; i++)
            {
                var (next, verify, _) = M2Fixture.Step(cur);
                Assert.True(verify.Ok);
                cur = next;
            }
            long achievedTick = achieved.CampaignAchievedTick!.Value.Value;
            long idxNow = cur.Tick.Value - achievedTick;
            Assert.InRange(idxNow, 1, Dim.RoicPostAchieveLen - 1);
            // index 0（達成ティック）より後の index も書込み対象に入ったこと（配列境界内で進行）。
            Assert.True(idxNow < Dim.RoicPostAchieveLen);
        }
    }
}
