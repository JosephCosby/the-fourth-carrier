using Carrier.Core.Commands;
using Carrier.Core.Delegation;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// KI-041: 委任パラメータの読み出し先が項目間で分裂（項目 0/3/4 が死蔵値）の赤緑対。
    /// 各項目について「その項目の設定値（`s.DelegationParam[i]`／該当する場合は代替の
    /// 駆動値）を変えると、実際の委任判断（計画に含まれるか・計画される量）が変わる」ことを
    /// 5 項目（0・1・2・3・4）で確かめる。項目 5（`Delegation.SkippedItem`）は `DelegationParam`
    /// を持たず（コメント参照）既存の <c>DelegationTests</c> で別途検査済みのため対象外。
    /// </summary>
    public class Ki041DelegationParamTests
    {
        private const long Seed = 20260819;

        private static WorldState FreshWorld() => NewGameWorld.Create(Seed, Difficulty.Standard);

        /// <summary>項目 0（設備投資上限）: `DelegationParam[0]` を 0 にすると計画から外れる
        /// （旧実装は定数直読みのため常に計画に含まれていた＝死蔵値）。</summary>
        [Fact]
        public void Item0_CapexCap_ZeroParam_ExcludesPlaceCapex()
        {
            WorldState s = FreshWorld();
            s.Equip[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Money(1_000_000_000L);
            s.Stations[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Money(1_000_000_000L);   // 局の物量（r6）
            s.EquipAge[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Fx(DelegationDefaults.RenewalAgeTicks * Fx.OneRaw);   // 更新閾値（a_half）を満たす
            int a03 = WorldState.IdxCA(0, AccountInfo.Index(Account.A03_EquipmentCost));
            s.Accounts[a03] = s.Accounts[a03] + new Money(1_000_000_000L);
            s.DelegationOn[0] = true;
            s.DelegationParam[0] = Fx.Zero;

            Assert.DoesNotContain(Delegation.Plan(s), a => a.Item == 0);
        }

        /// <summary>項目 0: 既定 5% とは異なるカスタム比率を設定すると、その比率どおりの額が計画される。</summary>
        [Fact]
        public void Item0_CapexCap_CustomParam_ChangesPlannedAmount()
        {
            WorldState s = FreshWorld();
            s.Equip[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Money(1_000_000_000L);
            s.Stations[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Money(1_000_000_000L);   // 局の物量（r6）
            s.EquipAge[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Fx(DelegationDefaults.RenewalAgeTicks * Fx.OneRaw);   // 更新閾値（a_half）を満たす
            int a03 = WorldState.IdxCA(0, AccountInfo.Index(Account.A03_EquipmentCost));
            s.Accounts[a03] = s.Accounts[a03] + new Money(1_000_000_000L);
            s.DelegationOn[0] = true;
            Fx custom = Fx.Div(Fx.FromInt(20), Fx.FromInt(100), Rounding.Nearest);   // 既定 5% と異なる 20%
            s.DelegationParam[0] = custom;

            Money bookValue = BusinessEconomy.EquipmentBookValue(s, 0);
            Money expected = Round.Floor(bookValue, custom.Raw, Fx.OneRaw);
            Money buggyExpected = Round.Floor(bookValue, DelegationDefaults.CapexCapRatio.Raw, Fx.OneRaw);

            DelegationAction a0 = Assert.Single(Delegation.Plan(s), a => a.Item == 0);
            var cmd = Assert.IsType<PlaceCapex>(a0.Command);
            Assert.Equal(expected, cmd.Amount);
            Assert.NotEqual(buggyExpected, cmd.Amount);
        }

        /// <summary>項目 1（料金改定）: `s.Pi`（駆動値）を既定と異なる値にすると計画額が追随する。</summary>
        [Fact]
        public void Item1_PriceRenewal_PiChange_ChangesPlannedDelta()
        {
            WorldState s = FreshWorld();
            Assert.Equal(0, s.Tick.Value % 4);
            s.DelegationOn[1] = true;
            s.Pi = new Fx(Fx.OneRaw / 10);   // 既定と異なるインフレ率

            Money price0 = s.P[WorldState.IdxCMS(0, 0, 0)];
            Assert.True(price0.Raw > 0);
            Money expectedDelta = Round.Floor(price0, s.Pi.Raw, 400L * Fx.OneRaw);

            DelegationAction seg0 = Assert.Single(Delegation.Plan(s),
                a => a.Item == 1 && ((SetPlanPrice)a.Command).Market == 0 && ((SetPlanPrice)a.Command).Segment == 0);
            var cmd = (SetPlanPrice)seg0.Command;
            Assert.Equal(price0 + expectedDelta, cmd.Price);
        }

        /// <summary>項目 2（広告・販売費）: `DelegationParam[2]` を既定と異なる値にすると bp が追随する
        /// （壊れていなかった項目。回帰確認）。</summary>
        [Fact]
        public void Item2_AdBudget_CustomParam_ChangesPlannedBps()
        {
            WorldState s = FreshWorld();
            s.DelegationOn[2] = true;
            Fx custom = Fx.Div(Fx.FromInt(10), Fx.FromInt(100), Rounding.Nearest);   // 既定 4% と異なる 10% → 1000bp
            s.DelegationParam[2] = custom;

            DelegationAction a2 = Assert.Single(Delegation.Plan(s), a => a.Item == 2);
            var cmd = Assert.IsType<SetAdBudget>(a2.Command);
            Assert.Equal(1000L, cmd.RevenueBps);
        }

        /// <summary>項目 3（配当性向）: `DelegationParam[3]` を 0 にすると計画から外れる（旧実装は死蔵値）。</summary>
        [Fact]
        public void Item3_DividendPayout_ZeroParam_ExcludesDeclareDividend()
        {
            WorldState s = FreshWorld();
            s.Debt[0] = new Money(1_000_000L);
            SetNetIncome(s, 0, new Money(1_000_000_000L));
            s.DelegationOn[3] = true;
            s.DelegationParam[3] = Fx.Zero;

            Assert.DoesNotContain(Delegation.Plan(s), a => a.Item == 3);
        }

        /// <summary>項目 3: 既定 30% とは異なるカスタム性向を設定すると、その性向どおりの額が計画される。</summary>
        [Fact]
        public void Item3_DividendPayout_CustomParam_ChangesPlannedAmount()
        {
            WorldState s = FreshWorld();
            s.Debt[0] = new Money(1_000_000L);
            Money ni = new Money(1_000_000_000L);
            SetNetIncome(s, 0, ni);
            s.DelegationOn[3] = true;
            Fx custom = Fx.Div(Fx.FromInt(60), Fx.FromInt(100), Rounding.Nearest);   // 既定 30% と異なる 60%
            s.DelegationParam[3] = custom;

            Money expected = Round.Floor(ni, custom.Raw, Fx.OneRaw);
            Money buggyExpected = Round.Floor(ni, DelegationDefaults.DividendPayoutRatio.Raw, Fx.OneRaw);

            DelegationAction a3 = Assert.Single(Delegation.Plan(s), a => a.Item == 3);
            var cmd = Assert.IsType<DeclareDividend>(a3.Command);
            Assert.Equal(expected, cmd.Amount);
            Assert.NotEqual(buggyExpected, cmd.Amount);
        }

        /// <summary>項目 4（国債への振替）: `DelegationParam[4]` を 0 にすると計画から外れる（旧実装は死蔵値）。</summary>
        [Fact]
        public void Item4_GovBondTransfer_ZeroParam_ExcludesTradeGovBond()
        {
            WorldState s = FreshWorld();
            s.Cash[0] = new Money(1_000_000_000L);
            s.DelegationOn[4] = true;
            s.DelegationParam[4] = Fx.Zero;

            Assert.DoesNotContain(Delegation.Plan(s), a => a.Item == 4);
        }

        /// <summary>項目 4: 既定 50% とは異なるカスタム振替率を設定すると、その率どおりの額が計画される。</summary>
        [Fact]
        public void Item4_GovBondTransfer_CustomParam_ChangesPlannedAmount()
        {
            WorldState s = FreshWorld();
            s.Cash[0] = new Money(1_000_000_000L);
            s.DelegationOn[4] = true;
            Fx custom = Fx.Div(Fx.FromInt(80), Fx.FromInt(100), Rounding.Nearest);   // 既定 50% と異なる 80%
            s.DelegationParam[4] = custom;

            Money expected = Round.Floor(s.Cash[0], custom.Raw, Fx.OneRaw);
            Money buggyExpected = Round.Floor(s.Cash[0], DelegationDefaults.GovBondTransferRatio.Raw, Fx.OneRaw);

            DelegationAction a4 = Assert.Single(Delegation.Plan(s), a => a.Item == 4);
            var cmd = Assert.IsType<TradeGovBond>(a4.Command);
            Assert.Equal(expected, cmd.Amount);
            Assert.NotEqual(buggyExpected, cmd.Amount);
        }

        /// <summary>会社 c の `pl_acc` に「当期純利益 ＝ ni」だけを直接立てる（`AiDividendTests` と同じ規約）。</summary>
        private static void SetNetIncome(WorldState s, int c, Money ni)
        {
            int idx = c * Dim.PlItems + ChartOfAccounts.PlIndex(Account.P01_Revenue);
            s.PlAcc[idx] = new Money(-ni.Raw);
        }
    }
}
