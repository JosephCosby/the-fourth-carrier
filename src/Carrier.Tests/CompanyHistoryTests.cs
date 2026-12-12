using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// 会社別の直近 4 ティックの営業 CF・投資 CF（#129・#130）と直近 9 ティックの加入者数（#131）（PL 裁定 answer-pbr の T1・answer-pbr2 の U2）。
    /// AI の設備の発注上限は 0 を返していて、累積の営業 CF が一度正になった後は AI が投資できなかった
    /// </summary>
    public sealed class CompanyHistoryTests
    {
        private static TickResult Step(WorldState s) => Tick.Run(s, Array.Empty<ICommand>(), null);

        // 窓: 毎ティックの CF をそのティックの添字に入れ、直近 4 ティックの和が発注上限の入力になる
        [Fact]
        public void OcfWindow_HoldsTheLastFourTicks_AndFeedsTheAiCapexCap()
        {
            WorldState s = NewGameWorld.Create(777L, Difficulty.Standard);
            var ocf = new long[Dim.Companies, 200];
            for (int t = 0; t < 60; t++)
            {
                s = Step(s).Next;
                int tick = s.Tick.Value - 1;   // 今終わったティック
                for (int c = 0; c < Dim.Companies; c++)
                    ocf[c, tick] = s.CfAcc[c * Dim.CfSections + CfSectionId.Operating].Raw;
            }
            int last = s.Tick.Value - 1;
            for (int c = 1; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                long expected = 0;
                for (int k = 0; k < 4; k++) expected += ocf[c, last - k];
                Assert.Equal(expected, BusinessEconomy.Ocf4TickSum(s, c).Raw);
                if (s.EverPositiveOcf[c])
                    Assert.Equal(expected * EconParams.CapexCapMultiple, Tick.CapexCap(s, s.CompaniesArr[c].Id).Raw);
            }
        }

        // 通常の発注への復帰: 累積の営業 CF が正になった後も、AI が設備を発注する
        [Fact]
        public void Ai_KeepsOrderingEquipment_AfterItsCumulativeOcfTurnsPositive()
        {
            WorldState s = NewGameWorld.Create(777L, Difficulty.Standard);
            int ordersAfterPositive = 0;
            for (int t = 0; t < 120; t++)
            {
                bool[] positiveBefore = (bool[])s.EverPositiveOcf.Clone();
                TickResult r = Step(s);
                ordersAfterPositive += r.Events.OfType<AiEquipmentInvestmentOrdered>().Count(e => positiveBefore[e.Company.Value - 1]);
                s = r.Next;
            }
            Assert.True(ordersAfterPositive > 0, "累積の営業 CF が正になった AI が 120 ティックで 1 度も発注していない");
        }

        // 保存・再開: 途中で保存して読み直しても、続きの状態が保存しなかった run と一致する（Legacy の世界でも #129〜131 を書く）
        [Theory]
        [InlineData(GovernanceMode.Legacy)]
        [InlineData(GovernanceMode.Ringi)]
        public void SaveAndReload_MidRun_ContinuesIdentically(GovernanceMode mode)
        {
            WorldState s = NewGameWorld.Create(777L, Difficulty.Standard);
            if (mode == GovernanceMode.Legacy) s.GovernanceMode = GovernanceMode.Legacy;
            for (int t = 0; t < 30; t++) s = Step(s).Next;
            var decoded = Carrier.Persistence.SaveFile.Decode(Carrier.Persistence.SaveFile.Encode(s));
            Assert.NotNull(decoded.State);
            WorldState a = s, b = decoded.State!;
            Assert.Equal(a.OcfMa4.Select(x => x.Raw), b.OcfMa4.Select(x => x.Raw));
            Assert.Equal(a.SubsHist9, b.SubsHist9);
            for (int t = 0; t < 10; t++) { a = Step(a).Next; b = Step(b).Next; }
            Assert.Equal(Carrier.Persistence.Serializer.ToCanonicalBytes(a), Carrier.Persistence.Serializer.ToCanonicalBytes(b));
        }

        // 会社枠の再利用: 退出した会社の CF・加入者の履歴を新しい会社へ持ち越さない
        [Fact]
        public void ReusedCompanySlot_StartsWithEmptyHistories()
        {
            WorldState s = NewGameWorld.Create(777L, Difficulty.Standard);
            for (int t = 0; t < 12; t++) s = Step(s).Next;
            int slot = Enumerable.Range(1, Dim.Companies - 1).First(c => s.CompaniesArr[c].Active);
            Assert.Contains(Enumerable.Range(0, Dim.SubsHistLen), k => s.SubsHist9[slot * Dim.SubsHistLen + k] != 0);
            AuctionAnnounce.ResetCompanySlotArrays(s, slot);
            for (int k = 0; k < Dim.EbitMa4Len; k++)
            {
                Assert.Equal(0, s.OcfMa4[slot * Dim.EbitMa4Len + k].Raw);
                Assert.Equal(0, s.IcfMa4[slot * Dim.EbitMa4Len + k].Raw);
            }
            for (int k = 0; k < Dim.SubsHistLen; k++) Assert.Equal(0, s.SubsHist9[slot * Dim.SubsHistLen + k]);
        }
    }
}
