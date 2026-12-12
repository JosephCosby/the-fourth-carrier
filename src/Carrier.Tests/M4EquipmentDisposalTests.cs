using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    public class M4EquipmentDisposalTests
    {
        private const int PlayerC = 0;

        private static (WorldState S, int K, Money CellBook) Setup(long seed = 4242)
        {
            WorldState s = M2Fixture.Create(seed);
            int k = WorldState.IdxCMG(PlayerC, 0, s.CurrentGen);   // gen = CurrentGen ⇒ φ_gen = 1.00
            Money cellBook = s.Equip[k];
            Assert.True(cellBook.Raw > 0, "前提の再確認: フィクスチャがそのセルに正の簿価を持つこと");
            Assert.Equal(cellBook, s.EquipCost[k]);   // 前提の再確認: 初期状態は簿価=取得原価
            return (s, k, cellBook);
        }

        [Fact]
        public void OverstatedBookValue_ProceedsBoundedByHeldBookFairValue_NotByPoolBudget()
        {
            (WorldState s, int k, Money cellBook) = Setup();
            var buf = new LedgerBuffer();
            // 枠を潤沢にし（cellBook よりはるかに大きい）、「対価が枠まで膨らむか」だけを測る。
            var budget = PoolEngine.PoolBudget.ForTick(
                new Money(cellBook.Raw * 1_000_000L), PoolParams.Default);
            Money bookValueHuge = new Money(cellBook.Raw * 1000);   // 保有簿価と無関係な過大値
            Money fair = BusinessEconomy.UsedEquipmentValue(s, PlayerC, 0, s.CurrentGen, cellBook);   // φ_age・φ_util 込み

            Money proceeds = BusinessEconomy.ApplySellEquipmentToPool(s, buf, PlayerC, 0, s.CurrentGen, bookValueHuge, budget);

            Assert.Equal(fair, proceeds);   // 保有簿価の中古対価。PoolBudget（1000万倍）には張り付かない
            Assert.True(proceeds.Raw < budget.Cap.Raw,
                $"対価 {proceeds.Raw} が PoolBudget の枠 {budget.Cap.Raw} まで膨らんだ（BL-95-15 の再発）");
            Assert.Equal(Money.Zero, s.Equip[k]);   // 保有簿価は全額（cellBook 分）除却される
        }

        [Fact]
        public void PartialSettlement_ScalesDownRemovedBook_UnsettledPortionRemainsHeld()
        {
            (WorldState s, int k, Money cellBook) = Setup();
            var buf = new LedgerBuffer();
            var budget = PoolEngine.PoolBudget.ForTick(
                new Money(cellBook.Raw), PoolParams.Default);   // Cap = floor(cellBook·30%) < cellBook
            Money capacity = budget.Remaining;
            Assert.True(capacity.Raw > 0 && capacity.Raw < cellBook.Raw,
                "前提の再確認: 残枠が保有簿価より小さく、かつ 0 より大きいこと（部分約定が起きる設定）");

            Money proceeds = BusinessEconomy.ApplySellEquipmentToPool(s, buf, PlayerC, 0, s.CurrentGen, cellBook, budget);

            Assert.Equal(capacity, proceeds);                              // (a) 対価＝残枠
            Money removed = cellBook - s.Equip[k];
            Assert.True(removed.Raw >= capacity.Raw && removed.Raw <= cellBook.Raw);   // (b) 除却簿価は残枠以上（φ_util < 1 なので簿価の方が大きい。切り上げ）
            Assert.True(s.Equip[k].Raw > 0,
                "未約定分が保有に残っていない（旧実装は全簿価を除却し、31§8.1 L1392 の部分約定規定に反していた）");
            Assert.Equal(cellBook - removed, s.Equip[k]);                  // (c) 残存簿価 ＝ 保有簿価 − 除却簿価
        }

        [Fact]
        public void OrdinarySale_WithinHoldingsAndAmpleCapacity_Unchanged()
        {
            (WorldState s, int k, Money cellBook) = Setup();
            var buf = new LedgerBuffer();
            var budget = PoolEngine.PoolBudget.ForTick(
                new Money(cellBook.Raw * 1_000_000L), PoolParams.Default);
            Money half = new Money(cellBook.Raw / 2);
            Money fair = BusinessEconomy.UsedEquipmentValue(s, PlayerC, 0, s.CurrentGen, half);   // φ_age・φ_util 込み

            Money proceeds = BusinessEconomy.ApplySellEquipmentToPool(s, buf, PlayerC, 0, s.CurrentGen, half, budget);

            Assert.Equal(fair, proceeds);
            Assert.Equal(cellBook - half, s.Equip[k]);
            Assert.Equal(cellBook - half, s.EquipCost[k]);   // cellCost == cellBook の初期比なので同額減少
        }

        /// <summary>
        /// **会計側の副作用（比例除却）が過大請求時も壊れないこと**: 取得原価・償却累計の按分は
        /// 「実際に除却した簿価 `book`」を基準にする——`bookValue` の過大請求はここにも影響しない。
        /// </summary>
        [Fact]
        public void OverstatedBookValue_CostAndAccumDepStayWithinCellBounds()
        {
            (WorldState s, int k, Money cellBook) = Setup();
            Money cellCost = s.EquipCost[k];
            var buf = new LedgerBuffer();
            var budget = PoolEngine.PoolBudget.ForTick(
                new Money(cellBook.Raw * 1_000_000L), PoolParams.Default);
            Money bookValueHuge = new Money(cellBook.Raw * 1000);

            BusinessEconomy.ApplySellEquipmentToPool(s, buf, PlayerC, 0, s.CurrentGen, bookValueHuge, budget);

            // cellCost == cellBook（フィクスチャの初期比）なので全額除却時は cost == book == cellBook
            Assert.Equal(Money.Zero, s.EquipCost[k]);
            Assert.True(s.EquipCost[k].Raw >= 0, "取得原価が負にならないこと");
        }
    }
}
