using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// 開始の設備は免許のある世代 0 だけ（FR-205・FR-208）、REG-7 の品質ティア 2 は「持っている最良の世代 ≥ 現行世代 − 2」（PL 裁定 answer-w3 の W5）。
    /// 5 世代に均等に置いていた頃は、世代交代が来ても genmix が 1 に張り付き、上の世代が尽きる t40 に全社の品質ティアが切れた
    /// </summary>
    public sealed class EstablishedStartGenerationTests
    {
        [Fact]
        public void OpeningEquipment_IsGenerationZeroOnly_ForPlayerAndSelectedAi()
        {
            for (long seed = 1; seed <= 20; seed++)
            {
                WorldState s = EstablishedStart.CreateFromSeed(seed);
                int[] ids = { 0, NewGameWorld.InitialAiSlots(seed)[0], NewGameWorld.InitialAiSlots(seed)[1], NewGameWorld.InitialAiSlots(seed)[2] };
                foreach (int c in ids)
                for (int m = 0; m < Dim.Markets; m++)
                {
                    Assert.True(s.Equip[WorldState.IdxCMG(c, m, 0)].Raw > 0, $"seed {seed} c{c} m{m} 世代 0");
                    for (int g = 1; g < Dim.Gens; g++)
                        Assert.Equal(0, s.Equip[WorldState.IdxCMG(c, m, g)].Raw);
                }
            }
        }

        // 世代交代が来ると、世代 0 だけの自社の genmix が 1 から下がる（FR-204 が働く）
        [Fact]
        public void PlayerGenMix_FallsBelowOne_WhenTheGenerationAdvances()
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            Assert.Equal(0, s.CurrentGen);
            Assert.Equal(Fx.One, QualityIndex.GenMix(s, 0, 0));
            s.CurrentGen = 1;
            Assert.True(QualityIndex.GenMix(s, 0, 0) < Fx.One, $"genmix {QualityIndex.GenMix(s, 0, 0).Raw}");
        }

        // 現行世代 2 までは世代 0 だけで品質の条件を満たし、現行世代 3 では、世代 1 以上の有効な免許を持つときだけ違反になる
        // （持たない事業者は新しい世代の局を建てる手が無いので品質の条項を課さない・regulation.md REG-7）
        [Fact]
        public void UsoQuality_GenerationZeroOnly_HoldsUpToCurrentTwo_BreachesAtThreeOnlyWithANewerLicense()
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            const int m = 4;
            Assert.True(s.Cov[WorldState.IdxCM(0, m)].Raw * 10_000 >= LawParams.UsoMinCoverageBp * Fx.OneRaw);
            Assert.Equal(0, UsoRules.QualityTier(s, 0, m));
            for (int cur = 0; cur <= 2; cur++)
            {
                s.CurrentGen = cur;
                Assert.True(UsoRules.MeetsMinimum(s, 0, m, UsoRules.QualityTier(s, 0, m)), $"現行世代 {cur}");
            }
            s.CurrentGen = 3;
            Assert.False(UsoRules.CanDeployRequiredGeneration(s, 0), "前提: 自社は世代 1 以上の免許を持たない");
            Assert.True(UsoRules.MeetsMinimum(s, 0, m, UsoRules.QualityTier(s, 0, m)), "世代 1 以上の免許が無ければ品質の条項は課さない");
            s.Licenses.Add(new License { Id = EntityIdAllocator.Next(ref s.NextEntityId), Band = 1, Gen = 1, Holder = new EntityId(1), Status = LicenseStatus.Active, Expiry = new TickIndex(s.Tick.Value + 40) });
            Assert.True(UsoRules.CanDeployRequiredGeneration(s, 0));
            Assert.False(UsoRules.MeetsMinimum(s, 0, m, UsoRules.QualityTier(s, 0, m)), "世代 1 の免許があるのに世代 0 の局だけなら違反");
        }
    }
}
