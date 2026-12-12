using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    public class CashPathsSumByCodeTests
    {
        private static WorldState NewWorld() => WorldState.CreateMinimal(20260902);

        [Fact]
        public void EmptyLedger_ReturnsAllZero()
        {
            WorldState s = NewWorld();
            EntityId player = s.CompaniesArr[0].Id;

            Money[] sums = CashPaths.SumByCode(s, player);

            Assert.Equal(CashPaths.All.Length, sums.Length);
            foreach (Money m in sums) Assert.Equal(0, m.Raw);
        }

        [Fact]
        public void MixedTick_SumsEachFsCodeFromTheCashLeg_IgnoringTheContraLeg()
        {
            WorldState s = NewWorld();
            EntityId player = s.CompaniesArr[0].Id;

            // F1（料金収入）: 現金側 +1,000、相手側（P-01）−1,000 の同経路ペア
            s.FsLedgerTick.Add(new JournalEntry(player, Account.A01_Cash, new Money(1_000), FsCode.F1));
            s.FsLedgerTick.Add(new JournalEntry(player, Account.P01_Revenue, new Money(-1_000), FsCode.F1));
            // F1 をもう 1 件（同一ティックで複数仕訳が同じ経路に立つケース）
            s.FsLedgerTick.Add(new JournalEntry(player, Account.A01_Cash, new Money(500), FsCode.F1));
            s.FsLedgerTick.Add(new JournalEntry(player, Account.P01_Revenue, new Money(-500), FsCode.F1));
            // S2（営業費用）: 現金側 −300、相手側（P-02）+300
            s.FsLedgerTick.Add(new JournalEntry(player, Account.A01_Cash, new Money(-300), FsCode.S2));
            s.FsLedgerTick.Add(new JournalEntry(player, Account.P02_Personnel, new Money(300), FsCode.S2));

            Money[] sums = CashPaths.SumByCode(s, player);

            // 現金側の脚だけを合算する ⇒ 相手側（非現金）を足し込んで 0 に潰れていないこと
            Assert.Equal(1_500, sums[CashPaths.Index(FsCode.F1)].Raw);
            Assert.Equal(-300, sums[CashPaths.Index(FsCode.S2)].Raw);
            // 発火しなかった経路はゼロのまま
            Assert.Equal(0, sums[CashPaths.Index(FsCode.F2)].Raw);
            Assert.Equal(0, sums[CashPaths.Index(FsCode.S1)].Raw);
        }

        [Fact]
        public void NonPlayerEntries_AreExcluded()
        {
            WorldState s = NewWorld();
            EntityId player = s.CompaniesArr[0].Id;
            EntityId rival = s.CompaniesArr[1].Id;
            Assert.NotEqual(player, rival);

            s.FsLedgerTick.Add(new JournalEntry(player, Account.A01_Cash, new Money(700), FsCode.F1));
            s.FsLedgerTick.Add(new JournalEntry(player, Account.P01_Revenue, new Money(-700), FsCode.F1));
            // AI 競合の同経路仕訳（合算に混ざってはならない）
            s.FsLedgerTick.Add(new JournalEntry(rival, Account.A01_Cash, new Money(9_999), FsCode.F1));
            s.FsLedgerTick.Add(new JournalEntry(rival, Account.P01_Revenue, new Money(-9_999), FsCode.F1));

            Money[] sums = CashPaths.SumByCode(s, player);

            Assert.Equal(700, sums[CashPaths.Index(FsCode.F1)].Raw);
        }

        [Fact]
        public void Xfer_IsExcludedFromTheSum_AndItsSlotStaysZero()
        {
            WorldState s = NewWorld();
            EntityId player = s.CompaniesArr[0].Id;

            // A-01 ↔ A-02 の内部振替の**現金側の片脚だけ**を積む（意図的に不均衡）。
            // 両脚とも現金勘定（A-01・A-02）のため、両方積んだ均衡ペアでは
            // XFER を素通りさせるバグでも +2,000 と −2,000 が打ち消し合って
            // 「全区分ゼロ」を偽陽性で通してしまう——片脚のみにして、
            // 「XFER を無視できているか」を実際に判別できる形にする。
            s.FsLedgerTick.Add(new JournalEntry(player, Account.A01_Cash, new Money(-2_000), FsCode.XFER));

            Money[] sums = CashPaths.SumByCode(s, player);

            foreach (Money m in sums) Assert.Equal(0, m.Raw);
            Assert.Equal(0, sums[CashPaths.Index(FsCode.XFER)].Raw);
        }

        [Fact]
        public void NullFsOnACashEntry_IsIgnored_WithoutThrowing()
        {
            WorldState s = NewWorld();
            EntityId player = s.CompaniesArr[0].Id;

            // 通常の記帳経路（`Ledger.Post`）では現金勘定に Fs is null は作れない（拒否される）が、
            // 直接 FsLedgerTick へ積めば再現できる縁の値——防御的に無視できることを確認する。
            s.FsLedgerTick.Add(new JournalEntry(player, Account.A01_Cash, new Money(1_234), null));
            // 非現金勘定の Fs is null（減価償却等）は正規の経路でも起こる——これも無視される
            s.FsLedgerTick.Add(new JournalEntry(player, Account.P06_DepreciationEquipment, new Money(-1_234), null));

            Money[] sums = CashPaths.SumByCode(s, player);

            foreach (Money m in sums) Assert.Equal(0, m.Raw);
        }

        [Fact]
        public void ReturnedArray_IsAlignedWithCashPathsAll_InLengthAndOrder()
        {
            WorldState s = NewWorld();
            EntityId player = s.CompaniesArr[0].Id;

            Money[] sums = CashPaths.SumByCode(s, player);

            Assert.Equal(19, CashPaths.All.Length);
            Assert.Equal(CashPaths.All.Length, sums.Length);
            for (int i = 0; i < CashPaths.All.Length; i++)
                Assert.Equal(i, CashPaths.Index(CashPaths.All[i]));
        }
    }
}
