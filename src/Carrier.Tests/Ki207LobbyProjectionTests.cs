using System;
using Carrier.Core.Commands;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.Projection;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class Ki207LobbyProjectionTests
    {
        private static WorldState FixtureWithCampaign(Money budget, int duration, Money spent)
        {
            WorldState s = ProjectionGateTests.BuildFidelityFixture();
            s.LobbyCampaigns.Add(new LobbyCampaign
            {
                Id = new EntityId(9_000_001),
                SubjectKind = LobbyEngine.KindLicenseRenewal,
                SubjectKey0 = 0,
                SubjectKey1 = 0,
                Budget = budget,
                Duration = duration,
                Spent = spent,
                PSuccess = Fx.Zero,
                Exposed = false,
            });
            return s;
        }

        /// <summary>
        /// **本丸**: 期間途中（完了しない）のキャンペーンで、投影の現金が実 `Tick.Run` と一致する。
        /// Budget=4000・Duration=4・Spent=1000 → `step=floor(4000/4)=1000`・`k=1`・
        /// `k&lt;Duration-1` ∴ `Installment=step=1000`（残余分岐ではない通常経路）。
        /// </summary>
        [Fact]
        public void MidCampaignInstallment_ProjectedCashMatchesRealTick()
        {
            WorldState s = FixtureWithCampaign(new Money(4000), 4, new Money(1000));
            int player = IpoWiring.PlayerSlotOf(s);

            LobbyCampaign c = s.LobbyCampaigns[0];
            Money expectedInstallment = LobbyEngine.Installment(in c);
            // 非退化性: 支出が実際に発生すること（ゼロなら「直っていなくても緑」になる）。
            Assert.Equal(new Money(1000), expectedInstallment);
            Assert.False(LobbyEngine.IsFinished(c), "前提が崩れている: このティックで完了してはいけない");

            TickResult real = Tick.Run(s, Array.Empty<ICommand>());
            ProjectionResult projected = Projection.Project(s, Array.Empty<ICommand>(), 1);

            // 本丸: 実 Tick と投影の現金が一致する（S9 支出が両方に等しく乗っていること）。
            Assert.Equal(real.Next.Cash[player].Raw, projected.States[0].Cash[player].Raw);

            // Cash が「たまたま一致」ではないことの裏付け: Spent の書き戻しも一致する
            // （S9 を素通しにしただけでは Spent が更新されず、複数ティックで壊れる形の見逃しを拾う）。
            Assert.Equal(real.Next.LobbyCampaigns[0].Spent.Raw, projected.States[0].LobbyCampaigns[0].Spent.Raw);
            Assert.Equal(c.Spent.Raw + expectedInstallment.Raw, projected.States[0].LobbyCampaigns[0].Spent.Raw);
        }

        /// <summary>
        /// **境界**: 残余を最終ティックへ全額寄せる分岐（`LobbyEngine.Installment` の
        /// `k == Duration-1` 分岐）でキャンペーンが完了する場合も一致する。
        /// Budget=1001・Duration=2・Spent=500 → `step=floor(1001/2)=500`・`k=1=Duration-1` ∴
        /// `Installment=Budget-Spent=501`（割り切れない残余の丸め誤りを最も拾いやすい形）。
        /// 出荷既定（`LobbyCalibrated=false`）では実 Tick 側の決着は `DiscardUncalibrated`
        /// （現金効果なし）に落ちるため、S9 支出だけで一致するはずである。
        /// </summary>
        [Fact]
        public void FinalInstallmentWithRemainder_CompletesCampaign_ProjectedCashMatchesRealTick()
        {
            WorldState s = FixtureWithCampaign(new Money(1001), 2, new Money(500));
            int player = IpoWiring.PlayerSlotOf(s);

            LobbyCampaign c = s.LobbyCampaigns[0];
            Money expectedInstallment = LobbyEngine.Installment(in c);
            Assert.Equal(new Money(501), expectedInstallment);
            Assert.True(LobbyEngine.IsFinished(new LobbyCampaign
            {
                Budget = c.Budget,
                Spent = c.Spent + expectedInstallment,
            }), "前提が崩れている: このティックで完了するはずだった");

            TickResult real = Tick.Run(s, Array.Empty<ICommand>());
            ProjectionResult projected = Projection.Project(s, Array.Empty<ICommand>(), 1);

            Assert.Equal(real.Next.Cash[player].Raw, projected.States[0].Cash[player].Raw);
        }

        /// <summary>
        /// **ゲート3相当（`ProjectionGateTests.Gate3_Project_DoesNotMutateInput` と同型）を
        /// ロビイングキャンペーンが存在する状態で再確認する。** `Gate3` 自体は Fixture が
        /// 無借金・キャンペーン無しの新規ゲームで走るため、`S9_LobbySpend` が `ctx.S.LobbyCampaigns[i]`
        /// へ書き戻す経路（`WorldState.Clone()` が `LobbyCampaigns` を新しい `List&lt;LobbyCampaign&gt;`
        /// として複製しているか）を一度も通らない。ここで明示的に再確認する。
        /// </summary>
        [Fact]
        public void Project_WithLobbyCampaign_DoesNotMutateInput()
        {
            WorldState s = FixtureWithCampaign(new Money(4000), 4, new Money(1000));
            byte[] before = Carrier.Persistence.Serializer.ToCanonicalBytes(s);

            _ = Projection.Project(s, Array.Empty<ICommand>(), 1);

            byte[] after = Carrier.Persistence.Serializer.ToCanonicalBytes(s);
            Assert.Equal(before, after);
        }

        /// <summary>
        /// `KnownFidelityGaps` の記述が更新されていること:
        /// 「S9 lobbying spend not projected」は消え、決着（resolution）が未投影である旨は残る。
        /// </summary>
        [Fact]
        public void KnownFidelityGaps_S9SpendGapRemoved_ResolutionGapStillDocumented()
        {
            Assert.DoesNotContain("S9 lobbying spend not projected", Projection.KnownFidelityGaps,
                StringComparison.Ordinal);
            Assert.Contains("resolution", Projection.KnownFidelityGaps, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("KI-207", Projection.KnownFidelityGaps, StringComparison.Ordinal);
        }
    }
}
