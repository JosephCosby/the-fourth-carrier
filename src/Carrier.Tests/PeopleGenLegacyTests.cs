using Carrier.Core.Model;
using Carrier.Core.People;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// 能力・専門性・性格（項目 0〜16）が人のシード生成の追加（項目 17 以降）で動かないことを、
    /// 617724f6 時点の PeopleGen の出力から取った固定の期待値で確かめる。
    /// 対象は 200 シード × 役員席 7（GovernanceBootstrap の引数）＋ 名簿の席 20（鍵 101〜120・部署 = 鍵 % 6・課長）。
    /// </summary>
    public class PeopleGenLegacyTests
    {
        private const ulong ExpectedChecksum = 12240785119574624872UL;

        [Fact]
        public void Items0To16_Match617724f6_200Seeds_27Seats()
        {
            ulong h = 14695981039346656037UL;
            int n = 0;
            for (int seed = 1; seed <= 200; seed++)
            {
                for (int key = 1; key <= 7; key++)
                {
                    DepartmentKind home = key <= 6 ? (DepartmentKind)(key - 1) : DepartmentKind.StrategyLegal;
                    OfficerRank rank = key <= 6 ? OfficerRank.Director : OfficerRank.ExecutiveOfficer;
                    h = Mix(h, seed, key, home, rank); n++;
                }
                for (int key = 101; key <= 120; key++)
                {
                    h = Mix(h, seed, key, (DepartmentKind)(key % 6), OfficerRank.SectionChief); n++;
                }
            }
            Assert.Equal(5400, n);
            Assert.True(ExpectedChecksum == h, "checksum actual=" + h + "UL");
        }

        private static ulong Mix(ulong h, int seed, int key, DepartmentKind home, OfficerRank rank)
        {
            PersonSpec p = PeopleGen.Person(seed, key, home, rank);
            int[] v =
            {
                PeopleGen.GeneratedAbility(seed, key, 0), PeopleGen.GeneratedAbility(seed, key, 1), PeopleGen.GeneratedAbility(seed, key, 2), PeopleGen.GeneratedAbility(seed, key, 3), PeopleGen.GeneratedAbility(seed, key, 4),
                p.SalesExpertise, p.NetworkExpertise, p.CustomerCareExpertise, p.HumanResourcesExpertise, p.FinanceExpertise, p.StrategyLegalExpertise,
                p.Boldness, p.Optimism, p.Empathy, p.Caution, p.Loyalty, p.Ambition,
            };
            foreach (int x in v) h = (h ^ (ulong)(uint)x) * 1099511628211UL;
            return h;
        }
    }
}
