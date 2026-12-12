using Carrier.Core.Ai;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// AI の義務（AiFunds.BaseNeeds・PL 裁定 answer-w3 の W3）: 市場ごとに マイルストーンの不足。局は償却で消えないので簿価の穴埋めは入らない（r6）。
    /// USO の最低水準まで建て増す項は置かない（置くと創業の世界で最大手だけが伸び、参入枠の閾値を超えた）
    /// </summary>
    public sealed class AiFundsTests
    {
        [Fact]
        public void UsoMarketBelowSixtyPercent_NeedIsOnlyMilestoneShortfall()
        {
            const long seed = 950301L;
            WorldState s = EstablishedStart.Create(seed, EstablishedStart.CenterSubscribers, new Money(EstablishedStart.CenterCashRaw), EstablishedStart.UsoCoverageLowBp);
            s.Regime = Regime.SOC;
            int c = NewGameWorld.InitialAiSlots(seed)[0];
            const int m = 4;   // SOC の USO 対象
            // m4 の設備を半分にして、被覆を 60% より下げる（予定も同じだけ減らす）
            for (int g = 0; g < Dim.Gens; g++)
            {
                int k = WorldState.IdxCMG(c, m, g);
                Money half = new Money(s.Equip[k].Raw / 2);
                DepreciationSchedule.Scale(s, k, half, s.Equip[k]);
                s.Equip[k] -= half;
                s.Stations[k] -= half;   // 局の物量（r6）
                s.Stations[k] = new Money(s.Stations[k].Raw / 2);
            }
            NetworkPhysics.RefreshCoverage(s);
            Assert.True(s.Cov[WorldState.IdxCM(c, m)].Raw * 10_000 < LawParams.UsoMinCoverageBp * Fx.OneRaw, "被覆が 60% を下回っていない");

            long milestone = 0;
            foreach (License lic in s.Licenses)
            {
                if (lic.Holder != new EntityId(c + 1) || lic.Status != LicenseStatus.Active || lic.Milestones is null) continue;
                Milestone? next = null;
                foreach (Milestone ms in lic.Milestones)
                    if (!ms.Met && (next is null || ms.Deadline.Value < next.Value.Deadline.Value)) next = ms;
                if (next is not null && next.Value.TargetCov.Raw > milestone) milestone = next.Value.TargetCov.Raw;
            }
            long have = 0;
            for (int g = 0; g < Dim.Gens; g++) have += s.Stations[WorldState.IdxCMG(c, m, g)].Raw;
            long shortfall = NetworkPhysics.RequiredEquipRawFor(milestone, m) - have;   // 開始の世界に発注は無い
            long expected = shortfall > 0 ? shortfall : 0;

            long usoBuild = NetworkPhysics.RequiredEquipRawFor(LicenseRules.BpToFx(LawParams.UsoMinCoverageBp).Raw, m) - have;
            Assert.True(shortfall < usoBuild, $"前提: マイルストーンの不足 {shortfall} が 60% までの建て増し {usoBuild} より小さい");

            var need = new long[Dim.Markets];
            AiFunds.BaseNeeds(s, c, need);
            Assert.Equal(expected, need[m]);
            Assert.True(need[m] < usoBuild, "USO の 60% まで建て増す額が入っている");
        }
    }
}
