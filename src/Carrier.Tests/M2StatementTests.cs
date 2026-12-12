using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public class M2StatementTests
    {
        private const int Ticks = 200;
        private const bool MEASURE = false;

        /// <summary>本業 11 経路が同時に発火する複合取引のコマンド列。</summary>
        private static ICommand[] CompoundCommands(int tick)
        {
            var player = new EntityId(1);
            return new ICommand[]
            {
                new DrawOrRepayLoan(player, new Money(1_000_000_000), tick % 2 == 1),  // F2 / S3
                new TradeGovBond(player, tick % 4 != 3, new Money(500_000_000)),        // S11 / F6
                new DeclareDividend(player, new Money(200_000_000)),                     // S4
                new PlaceCapex(player, tick % Dim.Markets, 2, new Money(2_000_000_000)), // S1
                new SellEquipment(player, 0, 1, new Money(1_000_000_000)),               // F4-a
            };
        }

        // ══ FR-721 —— 三表の相互整合 ═══════════════════════════════════════

        /// <summary>
        /// **FR-721**: NFR-012 の会計恒等式 5 本が**全ティック**で成立する（許容誤差ゼロ）。
        /// 200 ティック × 複合取引。
        /// </summary>
        [Fact]
        public void Fr721_FiveAccountingIdentities_HoldForEveryOneOf200Ticks()
        {
            WorldState s = M2Fixture.Create(20260818);
            for (int t = 0; t < Ticks; t++)
            {
                var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(t));
                Assert.True(verify.Ok, $"t={t} 恒等式違反:\n{verify}");
                s = next;
            }
            Assert.Equal(Ticks, s.Tick.Value);
        }

        /// <summary>
        /// **FR-721（CF ⇄ B/S）**: **会社ごとに** 期首現金 ＋ CF 三区分 ＝ 期末現金。
        /// **I-2／I-3 は全社合計しか見ないため、この検査でしか社をまたぐ誤帰属を捕まえられない。**
        /// </summary>
        [Fact]
        public void Fr721_PerCompany_CashFlowStatement_ReconcilesWithBalanceSheet_EveryTick()
        {
            WorldState s = M2Fixture.Create(11);
            for (int t = 0; t < Ticks; t++)
            {
                var opening = new Money[Dim.Companies];
                for (int c = 0; c < Dim.Companies; c++) opening[c] = s.Cash[c] + s.BidBondLocked[c];
                Money openingPool = s.Pool;

                var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(t));
                Assert.True(verify.Ok, $"t={t}:\n{verify}");

                for (int c = 0; c < Dim.Companies; c++)
                {
                    Money cf = Money.Zero;
                    for (int k = 0; k < Dim.CfSections; k++) cf += next.CfAcc[c * Dim.CfSections + k];
                    Money closing = next.Cash[c] + next.BidBondLocked[c];
                    Assert.Equal(closing.Raw, (opening[c] + cf).Raw);
                }
                Money poolCf = Money.Zero;
                for (int k = 0; k < Dim.CfSections; k++) poolCf += ctx.PoolCf[k];
                Assert.Equal(next.Pool.Raw, (openingPool + poolCf).Raw);
                s = next;
            }
        }

        /// <summary>
        /// **FR-721（P/L ⇄ B/S）**: **会社ごとに** 当期純利益 ＝ 利益剰余金の増減 ＋ 配当（I-4）。
        /// </summary>
        [Fact]
        public void Fr721_PerCompany_NetIncome_EqualsRetainedEarningsDeltaPlusDividends_EveryTick()
        {
            WorldState s = M2Fixture.Create(12);
            bool sawDividend = false, sawProfit = false;
            for (int t = 0; t < Ticks; t++)
            {
                var openingRetained = new Money[Dim.Companies];
                for (int c = 0; c < Dim.Companies; c++) openingRetained[c] = s.Retained[c];

                var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(t));
                Assert.True(verify.Ok, $"t={t}:\n{verify}");

                for (int c = 0; c < Dim.Companies; c++)
                {
                    Money delta = next.Retained[c] - openingRetained[c];
                    Money ni = ctx.NetIncomeByCompany[c];
                    Money div = ctx.DividendsByCompany[c];
                    // KI-1322: I-4c（Verify.cs）と同じ式。EquityWriteOff 項が抜けていた。
                    Money writeOff = ctx.EquityWriteOffByCompany[c];
                    Assert.Equal(ni.Raw, (delta + div + writeOff).Raw);
                    if (div.Raw > 0) sawDividend = true;
                    if (ni.Raw > 0) sawProfit = true;
                }
                s = next;
            }
            Assert.True(sawDividend, "配当が 1 度も発生していない —— I-4 の検査が空振りしている");
            Assert.True(sawProfit, "利益が 1 度も出ていない —— I-4 の検査が退化している");
        }

        /// <summary>
        /// **FR-721（B/S）**: 資産 ＝ 負債 ＋ 純資産 を**区分ごとの集計**で確かめる。
        /// I-1 は「試算表合計 ＝ 0」であり、**科目の区分割り当てが誤っていても通る**。
        /// 本検査は 42 §7.2〜§7.5 の区分を使って独立に組む。
        /// </summary>
        [Fact]
        public void Fr721_BalanceSheet_AssetsEqualLiabilitiesPlusEquity_ByAccountClass()
        {
            WorldState s = M2Fixture.Create(13);
            for (int t = 0; t < 60; t++)
            {
                var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(t));
                Assert.True(verify.Ok, $"t={t}:\n{verify}");

                for (int c = 0; c < Dim.Companies; c++)
                {
                    Money assets = Money.Zero, liabilities = Money.Zero, equity = Money.Zero, pl = Money.Zero;
                    for (int a = 0; a < Dim.Accounts; a++)
                    {
                        Account acct = AccountInfo.All[a];
                        Money bal = next.Accounts[WorldState.IdxCA(c, a)];
                        if (acct == Account.A11_AiInvestorPoolCash) { Assert.Equal(0, bal.Raw); continue; }
                        if (ChartOfAccounts.IsAsset(acct)) assets += bal;
                        else if (ChartOfAccounts.IsLiability(acct)) liabilities += -bal;
                        else if (ChartOfAccounts.IsEquity(acct)) equity += -bal;
                        else if (ChartOfAccounts.IsPl(acct)) pl += bal;
                    }
                    Assert.Equal(0, pl.Raw);                                   // 決算振替後の P 勘定は 0
                    Assert.Equal(assets.Raw, (liabilities + equity).Raw);      // 資産 ＝ 負債 ＋ 純資産
                }
                s = next;
            }
        }

        // ══ FR-722 —— 複合取引 ═══════════════════════════════════════════

        /// <summary>
        /// **FR-722**: **1 ティックのうちに** 本業 11 経路と非現金仕訳（減価償却）が同時に発生しても
        /// 三表が整合する。**その単一ティックで実際に何経路が発火したかを数える。**
        /// </summary>
        [Fact]
        public void Fr722_CompoundTransaction_InASingleTick_AllStatementsReconcile()
        {
            // 国債を保有した状態を作る（F6 の受取利息を同一ティックで発火させるため）
            WorldState s = M2Fixture.Create(22);
            for (int t = 0; t < 3; t++)
            {
                var (n, v, _) = M2Fixture.Step(s,
                    new TradeGovBond(new EntityId(1), true, new Money(5_000_000_000)));
                Assert.True(v.Ok, v.ToString());
                s = n;
            }

            var (next, verify, ctx) = M2Fixture.Step(s,
                new DrawOrRepayLoan(new EntityId(1), new Money(3_000_000_000), false),   // F2
                new TradeGovBond(new EntityId(1), true, new Money(1_000_000_000)),        // S11
                new TradeGovBond(new EntityId(1), false, new Money(400_000_000)),         // F6（途中売却）
                new DeclareDividend(new EntityId(1), new Money(500_000_000)),             // S4
                new PlaceCapex(new EntityId(1), 0, 2, new Money(4_000_000_000)),          // S1
                new SellEquipment(new EntityId(1), 1, 1, new Money(2_000_000_000)));      // F4-a
            Assert.True(verify.Ok, "複合取引:\n" + verify);

            // この 1 ティックで発火した経路を数える
            var seen = new bool[CashPaths.All.Length];
            M2Fixture.CollectPaths(next, seen);
            var fired = new List<string>();
            for (int i = 0; i < CashPaths.BusinessPaths.Length; i++)
            {
                FsCode fs = CashPaths.BusinessPaths[i];
                if (seen[CashPaths.Index(fs)]) fired.Add(fs.ToString());
            }
            Assert.Equal(11, fired.Count);   // **単一ティックで本業 11 経路すべて**

            // 非現金仕訳（減価償却 P-06 / A-04）が同じティックに存在する
            bool nonCash = false;
            for (int i = 0; i < next.FsLedgerTick.Count; i++)
                if (next.FsLedgerTick[i].Account == Account.P06_DepreciationEquipment
                    && next.FsLedgerTick[i].Fs is null) nonCash = true;
            Assert.True(nonCash, "同一ティックに非現金仕訳（減価償却）が無い");
        }

        /// <summary>
        /// 42 §7.5.1 が**機械的検査**として要求するもの:
        /// P-01〜P-23 の全 23 損益科目が P-08 と P-20 の分解のいずれかに**ちょうど 1 回**現れる
        /// （二重控除・脱落が無い）。
        /// </summary>
        [Fact]
        public void Fr722_PlDecomposition_CoversEveryAccountExactlyOnce()
        {
            Assert.True(ChartOfAccounts.PlDecompositionCoversEachExactlyOnce(out string detail), detail);
            Assert.Equal(10, ChartOfAccounts.P08Members.Length);
            Assert.Equal(11, ChartOfAccounts.P20OutsideP08Members.Length);
            // 10 ＋ 11 ＋ 計算値 2（P-08・P-20）＝ 23
            Assert.Equal(Dim.PlItems, ChartOfAccounts.P08Members.Length
                                    + ChartOfAccounts.P20OutsideP08Members.Length + 2);
        }

        /// <summary>
        /// **P-08 の算式**（42 §7.5.1 が正本）:
        /// `P-08 = P-01 − (P-02..P-07) − P-18 − P-23 − P-22`。
        /// **年次免許料・USO 拠出・のれん償却は<u>内側</u>**（外側に置くと ROIC が 1.0〜1.9%pt 嵩上げされる）。
        /// </summary>
        [Fact]
        public void Fr722_OperatingIncome_MatchesTheChartOfAccountsFormulaLiterally()
        {
            WorldState s = M2Fixture.Create(23);
            var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(0));
            Assert.True(verify.Ok, verify.ToString());

            for (int c = 0; c < Dim.Companies; c++)
            {
                int b = c * Dim.PlItems;
                Money A(Account a) => next.PlAcc[b + ChartOfAccounts.PlIndex(a)];
                // 借方正 ⇒ 収益は負・費用は正
                Money expected = -A(Account.P01_Revenue)
                    - (A(Account.P02_Personnel) + A(Account.P03_EquipmentMaintenance)
                     + A(Account.P04_SellingAdvertising) + A(Account.P05_OtherOperating)
                     + A(Account.P06_DepreciationEquipment) + A(Account.P07_AmortizationLicense))
                    - A(Account.P18_LicenseAnnualFee)
                    - A(Account.P23_UsoFundContribution)
                    - A(Account.P22_GoodwillAmortization);
                Assert.Equal(expected.Raw, ctx.OperatingIncomeByCompany[c].Raw);
            }
            Assert.True(ctx.OperatingIncomeByCompany[0].Raw != 0, "営業利益が 0 —— 検査が空振りしている");
        }

        /// <summary>
        /// **P-20 の算式**: `P-20 = P-08 + P-09 + P-10 − P-11 ± P-12 − P-13 − P-14
        /// − P-15 − P-16 − P-17 − P-19 − P-21`。**P-18・P-22・P-23 はここでは引かない**（二重控除の防止）。
        /// </summary>
        [Fact]
        public void Fr722_NetIncome_EqualsOperatingIncomePlusNonOperating_NoDoubleDeduction()
        {
            WorldState s = M2Fixture.Create(24);
            var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(1));
            Assert.True(verify.Ok, verify.ToString());

            for (int c = 0; c < Dim.Companies; c++)
            {
                int b = c * Dim.PlItems;
                Money outside = Money.Zero;
                for (int i = 0; i < ChartOfAccounts.P20OutsideP08Members.Length; i++)
                    outside += next.PlAcc[b + ChartOfAccounts.PlIndex(ChartOfAccounts.P20OutsideP08Members[i])];
                Money expected = ctx.OperatingIncomeByCompany[c] - outside;
                Assert.Equal(expected.Raw, ctx.NetIncomeByCompany[c].Raw);
            }
        }

        // ══ M1 に潜んでいた欠陥が塞がっていること ═════════════════════════

        /// <summary>
        /// #30 `pl_acc` が当ティックの仕訳で埋まる。
        /// **M1 は毎ティック 0 に潰しており、四半期 P/L が 1 度も作れなかった。**
        /// </summary>
        [Fact]
        public void PlAcc_IsPopulated_AndMatchesTheTickJournal()
        {
            WorldState s = M2Fixture.Create(31);
            var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(0));
            Assert.True(verify.Ok, verify.ToString());

            var expected = new Money[Dim.Companies * Dim.PlItems];
            BusinessEconomy.AccumulatePl(ctx.Buf, expected);
            for (int i = 0; i < expected.Length; i++)
                Assert.Equal(expected[i].Raw, next.PlAcc[i].Raw);

            bool any = false;
            for (int p = 0; p < Dim.PlItems; p++) if (next.PlAcc[p].Raw != 0) any = true;
            Assert.True(any, "pl_acc がすべて 0 —— M1 の欠陥が残っている");
        }

        /// <summary>
        /// #94 `cum_ebit` が営業利益を積む。**M1 は決算振替で 0 にした後の P 勘定を読んでおり
        /// 常に 0 だった** —— そのため #93 `ever_positive_ebit` が永久に立たず、
        /// `D_max^B`（ICR コベナンツ）が一度も効かなかった。
        /// </summary>
        [Fact]
        public void CumEbit_AccumulatesOperatingIncome_AndEverPositiveEbitEventuallyFlips()
        {
            WorldState s = M2Fixture.Create(32);
            for (int t = 0; t < 8; t++)
            {
                var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(t));
                Assert.True(verify.Ok, $"t={t}:\n{verify}");
                s = next;
            }
            Assert.True(s.CumEbit[0].Raw != 0, "cum_ebit が 0 のまま（M1 の欠陥）");
            Assert.True(s.EverPositiveEbit[0], "ever_positive_ebit が立たない（D_max^B が永久に不適用になる）");
            Assert.True(s.CumOcf[0].Raw != 0, "cum_ocf が 0 のまま");
            Assert.True(s.EverPositiveOcf[0], "ever_positive_ocf が立たない");
        }

        /// <summary>
        /// #38 `ebit_ma4` は**当ティックの EBIT** のリングである（累積値ではない）。
        /// M1 は `cum_ebit` を書き込んでいたため、`D_max^B` の分子が単調増加していた。
        /// </summary>
        [Fact]
        public void EbitMa4_HoldsPerTickEbit_NotTheCumulativeValue()
        {
            WorldState s = M2Fixture.Create(33);
            for (int t = 0; t < 6; t++)
            {
                var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(t));
                Assert.True(verify.Ok, $"t={t}:\n{verify}");
                int slot = t % Dim.EbitMa4Len;
                Assert.Equal(ctx.OperatingIncomeByCompany[0].Raw, next.EbitMa4[0 * Dim.EbitMa4Len + slot].Raw);
                s = next;
            }
            Money ma4 = BusinessEconomy.EbitMa4Sum(s, 0);
            Assert.True(Money.Abs(ma4) < Money.Abs(s.CumEbit[0]) || s.CumEbit[0].Raw == 0,
                "ebit_ma4 の合計が累積 EBIT と同水準 —— 累積値が書かれている疑い");
        }

        /// <summary>
        /// `SR-C9`（営業 CF）が履歴リングへ書かれ、`Ocf4TickSum` がそこから読む（40-01 §3.3）。
        /// **M1 は #38 `ebit_ma4` を返しており、設備発注上限の基数が EBIT になっていた。**
        /// </summary>
        [Fact]
        public void SrC9_IsWritten_AndOcf4TickSumReadsTheLastFourTicks()
        {
            WorldState s = M2Fixture.Create(34);
            var ocf = new List<long>();
            for (int t = 0; t < 8; t++)
            {
                var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(t));
                Assert.True(verify.Ok, $"t={t}:\n{verify}");
                ocf.Add(next.CfAcc[0 * Dim.CfSections + CfSectionId.Operating].Raw);
                s = next;
            }
            long expected = 0;
            for (int k = 1; k <= 4; k++) expected += ocf[ocf.Count - k];
            Assert.Equal(expected, Tick.Ocf4TickSum(s, 0).Raw);
            Assert.Equal(expected * EconParams.CapexCapMultiple, Tick.CapexCap(s, new EntityId(1)).Raw);
        }

        /// <summary>
        /// **41 §10 #6 の宿題**: `hist_head` の方式を M2 で選ぶ。**選択 ＝ 導出方式**（`tick mod 20`）。
        /// #86 はフィールドとして保持するが、値は導出式からのみ書く（二重管理を作らない）。
        /// </summary>
        [Fact]
        public void HistHead_IsDerivedFromTick_NotIndependentlyMaintained()
        {
            WorldState s = M2Fixture.Create(35);
            for (int t = 0; t < 45; t++)
            {
                var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(t));
                Assert.True(verify.Ok, $"t={t}:\n{verify}");
                Assert.Equal(t % Dim.RingLen, next.HistHead);
                s = next;
            }
        }

        /// <summary>
        /// **41 §10 #7 の宿題**: 勘定科目一覧を 42 §7 から受領する。
        /// 資産 13 ＋ 負債 4 ＋ 純資産 3 ＋ 損益 23 ＝ **43 科目**（うち計算値 2）。
        /// </summary>
        [Fact]
        public void ChartOfAccounts_Is43_WithTheClassCountsOf42Section76()
        {
            int asset = 0, liab = 0, eq = 0, pl = 0;
            for (int i = 0; i < AccountInfo.All.Length; i++)
            {
                Account a = AccountInfo.All[i];
                if (ChartOfAccounts.IsAsset(a)) asset++;
                else if (ChartOfAccounts.IsLiability(a)) liab++;
                else if (ChartOfAccounts.IsEquity(a)) eq++;
                else if (ChartOfAccounts.IsPl(a)) pl++;
            }
            Assert.Equal(13, asset);
            Assert.Equal(4, liab);
            Assert.Equal(3, eq);
            Assert.Equal(23, pl);
            Assert.Equal(43, asset + liab + eq + pl);
            Assert.Equal(43, AccountInfo.Count);
        }

        /// <summary>
        /// **42 §7.7［本節が正本］**: `WC_min` の基数 ＝ `P-02 + P-03 + P-04 + P-05 + P-18 + P-23`。
        /// **非現金（P-06・P-07・P-22）を含めず、現金支出性のある営業費用（P-18・P-23）を落とさない。**
        /// `SR-C6` の科目集合はこれと同一である（contracts/ui-readable-state §6.2b）。
        /// </summary>
        [Fact]
        public void WcMinBase_MatchesDoc42Section77_AndEqualsSrC6()
        {
            Assert.Equal(6, ChartOfAccounts.WcMinBaseMembers.Length);
            Assert.Same(ChartOfAccounts.WcMinBaseMembers, ChartOfAccounts.SrC6Members);
            var expect = new[]
            {
                Account.P02_Personnel, Account.P03_EquipmentMaintenance,
                Account.P04_SellingAdvertising, Account.P05_OtherOperating,
                Account.P18_LicenseAnnualFee, Account.P23_UsoFundContribution,
            };
            Assert.Equal(expect, ChartOfAccounts.WcMinBaseMembers);

            WorldState s = M2Fixture.Create(36);
            var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(0));
            Assert.True(verify.Ok, verify.ToString());
            var pl0 = new ReadOnlySpan<Money>(next.PlAcc, 0, Dim.PlItems);
            Assert.Equal(ChartOfAccounts.WcMinBase(pl0).Raw, Sr.Read(next, Sr.C6_OperatingExpense, 1));
        }

        // ══ FR-711 —— 本業 ROIC の測定 ════════════════════════════════════

        /// <summary>
        /// **FR-711 の受入基準**: 金融資産（国債・AI 競合株）を大量保有しても**投下資本が増えない**こと。
        /// 除かなければ分母が膨らんで ROIC が下がり、序列制約が自動的に満たされる抜け穴になる。
        /// </summary>
        [Fact]
        public void Fr711_HoldingFinancialAssets_DoesNotIncreaseInvestedCapital()
        {
            WorldState s = M2Fixture.Create(41);
            var (baseline, v0, _) = M2Fixture.Step(s);
            Assert.True(v0.Ok, v0.ToString());
            Money icBefore = Roic.InvestedCapital(baseline, 0);

            // 国債を大量に買う（現金 → 金融資産への振替。S11）
            WorldState t = baseline;
            for (int k = 0; k < 5; k++)
            {
                var (n, v, _) = M2Fixture.Step(t, new TradeGovBond(new EntityId(1), true, new Money(2_000_000_000)));
                Assert.True(v.Ok, v.ToString());
                t = n;
            }
            Assert.True(Roic.FinancialAssets(t, 0).Raw >= 10_000_000_000L, "国債が積み上がっていない");

            // 同じティック数だけ何もしない対照
            WorldState u = baseline;
            for (int k = 0; k < 5; k++)
            {
                var (n, v, _) = M2Fixture.Step(u);
                Assert.True(v.Ok, v.ToString());
                u = n;
            }

            // **金融資産の保有は投下資本を増やさない**（差は営業由来のぶんだけ）
            Money icWithBonds = Roic.InvestedCapital(t, 0);
            Money icWithout = Roic.InvestedCapital(u, 0);
            Assert.True(icWithBonds <= icWithout,
                $"金融資産の保有で投下資本が増えた（{icWithBonds.Raw} > {icWithout.Raw}）");
        }

        /// <summary>周波数免許・のれんは「金融資産」ではないため投下資本から除かれない（DM-3・42 §8.3・§8.11.1）。</summary>
        [Fact]
        public void Fr711_LicenseAndGoodwill_AreNotTreatedAsFinancialAssets()
        {
            WorldState s = M2Fixture.Create(42);
            int iLic = AccountInfo.Index(Account.A05_LicenseIntangible);
            int iGw = AccountInfo.Index(Account.A12_Goodwill);
            Money before = Roic.InvestedCapital(s, 0);
            Money finBefore = Roic.FinancialAssets(s, 0);

            s.Accounts[WorldState.IdxCA(0, iLic)] += new Money(1_000_000_000);
            s.Accounts[WorldState.IdxCA(0, iGw)] += new Money(500_000_000);
            // 貸方は払込資本（貸借を保つ）
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.E01_PaidInCapital))] -= new Money(1_500_000_000);

            Assert.Equal(finBefore.Raw, Roic.FinancialAssets(s, 0).Raw);          // 金融資産は増えていない
            Assert.Equal(before.Raw + 1_500_000_000, Roic.InvestedCapital(s, 0).Raw);  // 投下資本には算入される
        }

        /// <summary>ROIC の移動平均は N_ma = 8 ティック［確定］（31 §7.1）。</summary>
        [Fact]
        public void Fr711_RoicMovingAverage_UsesEightTicks()
        {
            Assert.Equal(8, EconParams.RoicMaTicks);
            var series = new long[] { 800, 900, 1000, 1100, 1200, 1300, 1400, 1500, 9999, 9999 };
            // 直近 8 本のみ（末尾 2 本は無視される）
            Assert.Equal((800 + 900 + 1000 + 1100 + 1200 + 1300 + 1400 + 1500) / 8,
                         Roic.MovingAverageBps(series));
        }

        [Fact]
        public void Fr711_RoicIsMeasurable_WithNopatAndAveragedInvestedCapital()
        {
            WorldState s = M2Fixture.Create(43);
            Money icPrev = Roic.InvestedCapital(s, 0);
            var samples = new List<long>();
            for (int t = 0; t < 8; t++)
            {
                var (next, verify, ctx) = M2Fixture.Step(s);
                Assert.True(verify.Ok, $"t={t}:\n{verify}");
                Money nopat = Roic.Nopat(ctx.OperatingIncomeByCompany[0], next.Regime);
                Money icNow = Roic.InvestedCapital(next, 0);
                samples.Add(Roic.RoicBps(nopat, icNow, icPrev));
                icPrev = icNow;
                s = next;
            }
            long ma = Roic.MovingAverageBps(samples.ToArray());
            Assert.True(ma > 0, $"ROIC_ma = {ma} bps（正でなければ測定が働いていない）");
            Assert.True(ma < 10000, $"ROIC_ma = {ma} bps（100% 超は測定の誤り）");
            Assert.True(!MEASURE, $"MEASURE ROIC_ma={ma}bps samples={string.Join(",", samples)} IC={Roic.InvestedCapital(s,0).Raw}");
        }

        // ══ 序列制約（FR-709）══════════════════════════════════════════════

        /// <summary>`r_f < r_e`・`r_f < r_b` が全ティックで成立する（FR-709。31 §3.5(1)）。</summary>
        [Fact]
        public void Fr709_RateOrdering_HoldsForEveryTick()
        {
            WorldState s = M2Fixture.Create(51);
            for (int t = 0; t < Ticks; t++)
            {
                var (next, verify, ctx) = M2Fixture.Step(s, CompoundCommands(t));
                Assert.True(verify.Ok, $"t={t}:\n{verify}");
                var rates = MacroRates.Compute(next);
                Assert.InRange(rates.RfBps, EconParams.RfMinBps, EconParams.RfMaxBps);
                Assert.InRange(rates.ErpBps, EconParams.ErpMinBps, EconParams.ErpMaxBps);
                Assert.True(rates.RfBps < rates.ReBps);
                for (int c = 0; c < Dim.Companies; c++)
                    Assert.True(rates.RfBps < rates.BorrowRateBps(next, c));
                s = next;
            }
        }

        /// <summary>景気ギャップ `c_t` が ±4.00%pt のクランプ内に留まる（31 §3.2。V2 の全ティック検査）。</summary>
        [Fact]
        public void Macro_BusinessCycleGap_StaysWithinTheClamp()
        {
            WorldState s = M2Fixture.Create(52);
            for (int t = 0; t < Ticks; t++)
            {
                var (next, verify, ctx) = M2Fixture.Step(s);
                Assert.True(verify.Ok, $"t={t}:\n{verify}");
                long cBps = EconParams.FxToBps(next.C);
                Assert.InRange(cBps, -EconParams.CClampBps, EconParams.CClampBps);
                Assert.InRange(EconParams.FxToBps(next.Pi), EconParams.PiMinBps, EconParams.PiMaxBps);
                Assert.InRange(EconParams.FxToBps(next.Z), -EconParams.ZClampBps, EconParams.ZClampBps);
                s = next;
            }
        }

        // ══ 決定論（M1 の不変条件が維持されていること）═════════════════════

        /// <summary>同一シード・同一コマンドで 200 ティックの状態が完全に一致する（P-4 の維持）。</summary>
        [Fact]
        public void Determinism_SameSeedAndCommands_ProduceIdenticalState()
        {
            WorldState a = M2Fixture.Create(99);
            WorldState b = M2Fixture.Create(99);
            for (int t = 0; t < Ticks; t++)
            {
                var (na, va, _) = M2Fixture.Step(a, CompoundCommands(t));
                var (nb, vb, _) = M2Fixture.Step(b, CompoundCommands(t));
                Assert.True(va.Ok && vb.Ok);
                a = na; b = nb;
            }
            for (int i = 0; i < a.Accounts.Length; i++) Assert.Equal(a.Accounts[i].Raw, b.Accounts[i].Raw);
            for (int c = 0; c < Dim.Companies; c++)
            {
                Assert.Equal(a.Cash[c].Raw, b.Cash[c].Raw);
                Assert.Equal(a.Retained[c].Raw, b.Retained[c].Raw);
                Assert.Equal(a.CumOcf[c].Raw, b.CumOcf[c].Raw);
                Assert.Equal(a.CumEbit[c].Raw, b.CumEbit[c].Raw);
            }
            Assert.Equal(a.Pool.Raw, b.Pool.Raw);
            for (int i = 0; i < a.Hist.Length; i++) Assert.Equal(a.Hist[i], b.Hist[i]);
        }

        [Fact]
        public void D2_57_M2Fixture_ExercisesTheAreaDifference_AfterPT12()
        {
            WorldState s = M2Fixture.Create(4242);
            s = Tick.Run(s, Array.Empty<ICommand>()).Next;      // `T5` を 1 回通して `cov` を立てる

            for (int c = 0; c < Dim.Companies; c++)
            {
                var bp = new long[Dim.Markets];
                for (int m = 0; m < Dim.Markets; m++)
                    bp[m] = Carrier.Core.Law.DeploymentHalt.CoverageBpIn(s, c, m);

                for (int m = 0; m < Dim.Markets; m++)
                {
                    // ① 飽和していない —— 飽和したマーケットは `area_m` の差を通さない
                    Assert.True(bp[m] < 10_000,
                        $"c={c} m={m} が飽和している（{bp[m]} bp）"
                        + " —— `min(1, ·)` に当たったマーケットは `area_m` に無感である（`M2Fixture` の分配を疑う）");
                    // ② presence 閾値（`cov ≥ 5%`）を満たす —— 割ると `share = 0` で加入者経路が死ぬ
                    Assert.True(bp[m] >= 500,
                        $"c={c} m={m} の被覆が {bp[m]} bp —— presence 閾値 500 bp を割っている");
                    // ③ `必要セル数` 比の分配 ∴ 6 マーケットが等しい（分配が崩れたら落ちる）
                    Assert.True(bp[m] == bp[0] || bp[m] == bp[0] - 1 || bp[m] == bp[0] + 1,
                        $"c={c} m={m} の被覆 {bp[m]} bp が m=0 の {bp[0]} bp と揃わない"
                        + " —— `M2Fixture` の設備分配が `必要セル数(m)` 比でなくなった");
                }
            }
        }
    }
}
