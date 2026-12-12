using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// 設備の償却予定の輪（DepreciationSchedule・セル ＝ 会社×市場×世代。PL 裁定 answer-genmix の A・answer-w3 の W2）。
    /// 着地した原価ごとにそのセルで 40 期の定額。会社で 1 本の予定を取得原価の比で配っていた頃は、尽きたセルに当たる分が m0 から順に載った
    /// </summary>
    public sealed class DepreciationScheduleTests
    {
        private static int Cell(int c, int m, int g) => WorldState.IdxCMG(c, m, g);

        [Fact]
        public void OneAddition_DepreciatesExactlyOverFortyTicks_ThenZero()
        {
            WorldState s = WorldState.CreateMinimal(1);
            DepreciationSchedule.Reset(s, 1);
            DepreciationSchedule.Add(s, Cell(1, 2, 1), new Money(1_000_003));
            Span<long> due = stackalloc long[Dim.Markets * Dim.Gens];
            long sum = 0;
            for (int t = 0; t < 40; t++)
            {
                s.Tick = new TickIndex(t);
                long v = DepreciationSchedule.Take(s, 1, due).Raw;
                Assert.True(v > 0);
                Assert.Equal(v, due[2 * Dim.Gens + 1]);
                sum += v;
            }
            Assert.Equal(1_000_003, sum);
            s.Tick = new TickIndex(40);
            Assert.Equal(0, DepreciationSchedule.Take(s, 1, due).Raw);
        }

        // 償却の済んだ設備ばかりの会社に新しい設備を入れても、新しい設備は 1 期に原価の 1/40 前後しか減らない
        [Fact]
        public void NewEquipment_OnAFullyDepreciatedCompany_LastsFortyTicks()
        {
            WorldState s = NewGameWorld.Create(777L, Difficulty.Standard);
            const int c = 1;
            int iCost = AccountInfo.Index(Account.A03_EquipmentCost), iAcc = AccountInfo.Index(Account.A04_EquipmentAccumDep);
            // 償却済みにする（累計 ＝ 原価・予定は空・物理の簿価は 0）
            Money cost = s.Accounts[WorldState.IdxCA(c, iCost)];
            Money oldAccum = s.Accounts[WorldState.IdxCA(c, iAcc)];
            s.Accounts[WorldState.IdxCA(c, iAcc)] = -cost;
            s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E02_RetainedEarnings))] -= (-cost) - oldAccum;   // 貸借を保つ
            for (int k = 0; k < s.Equip.Length; k++) if (k / (Dim.Markets * Dim.Gens) == c) s.Equip[k] = Money.Zero;
            DepreciationSchedule.Reset(s, c);
            // 新しい設備 4,000 億を、この期から 40 期に配る（着地と同じ扱い）
            var add = new Money(400_000_000_000L);
            s.Accounts[WorldState.IdxCA(c, iCost)] += add;
            s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E01_PaidInCapital))] -= add;   // 増資で入れた設備（現金は動かさない・貸借を保つ）
            s.EquityPaid[c] += add;
            s.EquipCost[Cell(c, 0, 0)] += add;
            s.Equip[Cell(c, 0, 0)] = add;
            s.Stations[Cell(c, 0, 0)] = add;   // 局の物量（r6）
            DepreciationSchedule.Add(s, Cell(c, 0, 0), add);

            for (int t = 0; t < 10; t++)
            {
                var ctx = new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = Array.Empty<ICommand>() };
                Tick.RunOn(ctx);
                long dep = 0;   // その期の償却費（P-06 の記帳。累計 A-04 は償却し終わった設備の除却でも動くので使わない）
                for (int i = 0; i < ctx.Buf.Count; i++)
                {
                    JournalEntry e = ctx.Buf.At(i);
                    if (e.Company.Value == c + 1 && e.Account == Account.P06_DepreciationEquipment) dep += e.Amount.Raw;
                }
                s = ctx.S;
                Assert.True(dep >= add.Raw / 40 / 2 && dep <= add.Raw / 40 * 2, $"t={t} dep={dep} A03={s.Accounts[WorldState.IdxCA(c, iCost)].Raw} A04={s.Accounts[WorldState.IdxCA(c, iAcc)].Raw} pending={DepreciationSchedule.Pending(s, c)} active={s.CompaniesArr[c].Active} tick={s.Tick.Value}");   // 1 期の償却は新しい原価の 1/40 前後（AI が足した発注の分も入りうる）
            }
        }

        // 尽きたセル（原価は残り簿価 0）を持つ会社でも、ほかのセルはそれぞれ自分の予定どおりに減る（原価の比で配って尽きたセルの分を m0 に載せない）
        [Fact]
        public void ExhaustedCell_DoesNotShiftItsShareOntoOtherCells()
        {
            WorldState s = NewGameWorld.Create(777L, Difficulty.Standard);
            const int c = 1;
            int iCost = AccountInfo.Index(Account.A03_EquipmentCost), iAcc = AccountInfo.Index(Account.A04_EquipmentAccumDep);
            int a = Cell(c, 0, 0), b = Cell(c, 3, 0), x = Cell(c, 5, 4);
            for (int q = 0; q < Dim.Markets * Dim.Gens; q++) { s.Equip[c * Dim.Markets * Dim.Gens + q] = Money.Zero; s.EquipCost[c * Dim.Markets * Dim.Gens + q] = Money.Zero; }
            DepreciationSchedule.Reset(s, c);
            s.EquipCost[a] = s.Equip[a] = new Money(4_000_000_000L);
            s.EquipCost[b] = s.Equip[b] = new Money(8_000_000_000L);
            s.EquipCost[x] = new Money(8_000_000_000L);   // 償却し終わったセル
            DepreciationSchedule.Add(s, a, s.Equip[a]);
            DepreciationSchedule.Add(s, b, s.Equip[b]);
            Money oldCost = s.Accounts[WorldState.IdxCA(c, iCost)], oldAcc = s.Accounts[WorldState.IdxCA(c, iAcc)];
            s.Accounts[WorldState.IdxCA(c, iCost)] = new Money(20_000_000_000L);
            s.Accounts[WorldState.IdxCA(c, iAcc)] = new Money(-8_000_000_000L);
            s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E02_RetainedEarnings))] -= (new Money(20_000_000_000L) - oldCost) + (new Money(-8_000_000_000L) - oldAcc);   // 貸借を保つ

            var revenue = new Money[Dim.Companies];
            for (int t = 0; t < 40; t++)
            {
                s.Tick = new TickIndex(t);
                Money ea = s.Equip[a], eb = s.Equip[b];
                Depreciate(s, revenue);
                Assert.Equal(100_000_000L, ea.Raw - s.Equip[a].Raw);
                Assert.Equal(200_000_000L, eb.Raw - s.Equip[b].Raw);
                Assert.Equal(0, s.Equip[x].Raw);
            }
            Assert.Equal(0, s.Equip[a].Raw);
            Assert.Equal(0, s.Equip[b].Raw);
        }

        // 会社の当期の償却（P-06）は全セルの当期の予定の和で、設備の簿価の減りも同じ額
        [Fact]
        public void CompanyDepreciation_EqualsSumOfCellSchedules()
        {
            WorldState s = NewGameWorld.Create(777L, Difficulty.Standard);
            var revenue = new Money[Dim.Companies];
            for (int t = 0; t < 3; t++)
            {
                s.Tick = new TickIndex(t);
                var expected = new long[Dim.Companies];
                var bookBefore = new long[Dim.Companies];
                for (int c = 0; c < Dim.Companies; c++)
                {
                    expected[c] = DepreciationSchedule.CompanyDue(s, c).Raw;
                    for (int q = 0; q < Dim.Markets * Dim.Gens; q++) bookBefore[c] += s.Equip[c * Dim.Markets * Dim.Gens + q].Raw;
                }
                var buf = new LedgerBuffer();
                BusinessEconomy.OperatingCostsAndDepreciation(s, buf, revenue);
                var dep = new long[Dim.Companies];
                for (int i = 0; i < buf.Count; i++)
                {
                    JournalEntry e = buf.At(i);
                    if (e.Account == Account.P06_DepreciationEquipment) dep[e.Company.Value - 1] += e.Amount.Raw;
                    if (e.Account == Account.A04_EquipmentAccumDep) s.Accounts[WorldState.IdxCA(e.Company.Value - 1, AccountInfo.Index(Account.A04_EquipmentAccumDep))] += e.Amount;
                }
                int withEquip = 0;
                for (int c = 0; c < Dim.Companies; c++)
                {
                    if (!s.CompaniesArr[c].Active) continue;
                    if (expected[c] > 0) withEquip++;
                    long bookAfter = 0;
                    for (int q = 0; q < Dim.Markets * Dim.Gens; q++) bookAfter += s.Equip[c * Dim.Markets * Dim.Gens + q].Raw;
                    Assert.Equal(expected[c], dep[c]);
                    Assert.Equal(expected[c], bookBefore[c] - bookAfter);
                }
                Assert.True(withEquip >= 2, $"設備を持つ会社 {withEquip}");
            }
        }

        // 売却・是正の分割・合併の後も、各セルの簿価 ≥ 0 で、予定の残りの和 ＝ 簿価
        [Fact]
        public void AfterSaleRemedyAndMerger_PendingEqualsBookPerCell()
        {
            WorldState s = NewGameWorld.Create(777L, Difficulty.Standard);
            var revenue = new Money[Dim.Companies];
            for (int t = 0; t < 7; t++) { s.Tick = new TickIndex(t); Depreciate(s, revenue); }
            AssertPendingEqualsBook(s, "償却 7 期");

            // 売却（市場 0・世代 0 の簿価の 1/3）
            int seller = -1;
            for (int c = 0; c < Dim.Companies && seller < 0; c++)
                if (s.CompaniesArr[c].Active && s.Equip[Cell(c, 0, 0)].Raw > 0) seller = c;
            Assert.True(seller >= 0);
            Money proceeds = BusinessEconomy.ApplySellEquipmentToPool(s, new LedgerBuffer(), seller, 0, 0, new Money(s.Equip[Cell(seller, 0, 0)].Raw / 3));
            Assert.True(proceeds.Raw > 0);
            AssertPendingEqualsBook(s, "売却");

            // 是正の分割と同じ手（簿価の 37.21% を切り出す）
            int k = Cell(seller, 1, 0);
            if (s.Equip[k].Raw <= 0) k = Cell(seller, 0, 0);
            Money b0 = Round.Floor(s.Equip[k], 3721, 10_000);
            DepreciationSchedule.Scale(s, k, b0, s.Equip[k]);
            s.Equip[k] -= b0;
            s.Stations[k] -= b0;   // 局の物量（r6）
            AssertPendingEqualsBook(s, "是正の分割");

            // 合併（セルごとに足す）
            int other = -1;
            for (int c = 0; c < Dim.Companies && other < 0; c++)
                if (c != seller && s.CompaniesArr[c].Active) other = c;
            DepreciationSchedule.MergeInto(s, other, seller);
            for (int q = 0; q < Dim.Markets * Dim.Gens; q++)
            {
                s.Equip[seller * Dim.Markets * Dim.Gens + q] += s.Equip[other * Dim.Markets * Dim.Gens + q];
                s.Stations[seller * Dim.Markets * Dim.Gens + q] += s.Stations[other * Dim.Markets * Dim.Gens + q];   // 局の物量（r6）
                s.Equip[other * Dim.Markets * Dim.Gens + q] = Money.Zero;
                s.Stations[other * Dim.Markets * Dim.Gens + q] = Money.Zero;   // 局の物量（r6）
            }
            AssertPendingEqualsBook(s, "合併");
        }

        // T9 の記帳を、T15 を通さずに勘定の A-04 へ当てる（次の期の「予定外の残り」を正しく出すため）
        private static void Depreciate(WorldState s, Money[] revenue)
        {
            var buf = new LedgerBuffer();
            BusinessEconomy.OperatingCostsAndDepreciation(s, buf, revenue);
            int iAcc = AccountInfo.Index(Account.A04_EquipmentAccumDep);
            for (int i = 0; i < buf.Count; i++)
            {
                JournalEntry e = buf.At(i);
                if (e.Account == Account.A04_EquipmentAccumDep) s.Accounts[WorldState.IdxCA(e.Company.Value - 1, iAcc)] += e.Amount;
            }
        }

        private static void AssertPendingEqualsBook(WorldState s, string when)
        {
            for (int c = 0; c < Dim.Companies; c++)
            for (int q = 0; q < Dim.Markets * Dim.Gens; q++)
            {
                int cell = c * Dim.Markets * Dim.Gens + q;
                Assert.True(s.Equip[cell].Raw >= 0, $"{when} cell={cell} book={s.Equip[cell].Raw}");
                Assert.True(DepreciationSchedule.PendingCell(s, cell) == s.Equip[cell].Raw, $"{when} cell={cell} pending={DepreciationSchedule.PendingCell(s, cell)} book={s.Equip[cell].Raw}");
            }
        }
    }
}
