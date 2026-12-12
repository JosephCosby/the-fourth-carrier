using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    /// <summary>
    /// ROIC 帯（要件の 8〜15%・requirements.md CM-2／FR-836。設計の計算値は 12M で 14.31%）と C-EMP（全国期 4,500〜20,000 人）の出荷条件の試験（economy.md §4.6・§7.2・V7-a。PL 裁定 answer-v7 の J1・J2）。
    /// 測定台: M2Fixture のプレイヤーを加入者 n・基準 ARPU・設計の k_r(n) の投下資本（設備 (1−ψ)・免許簿価 ψ）に置き直し、需要を n に合わせて作り直す。
    /// ROIC＝4×四半期 NOPAT÷期首期末平均投下資本（Roic.RoicBps）。期の位相をずらした 4 本の 1 ティックの平均。
    /// 免許償却（P-07）は Core が簿価÷残存ティックで計上する。測定台はプレイヤーの免許を残り T_lic（40 ティック）に置き（設計の k_r/10 は設備・免許の償却の和・balance-sheet.md §8.3）、
    /// 年次免許料を売上の 3.0% 相当にする（4 位相の平均。PL 裁定 answer-margin の L2）。
    /// </summary>
    [Collection("M2")]
    public sealed class RoicBandTests
    {
        private const long PsiPct = M2Fixture.PsiLicensePct;
        private const int LicenseLifeTicks = 40;
        private readonly ITestOutputHelper _out;
        public RoicBandTests(ITestOutputHelper output) { _out = output; }

        // 設計の資本集約度 k_r(n)（economy.md §7.2・n は百万人）
        internal static double DesignKr(double nMn) => Math.Min(4.0, Math.Max(1.5, 1.50 + 2.40 * (1.0 / nMn - 1.0 / 12.0)));

        internal static WorldState Make(long n, int tickBefore, out Money licenseBook)
        {
            WorldState s = M2Fixture.Create(43);
            s.Tick = new TickIndex(tickBefore);
            long per = n / (Dim.Markets * Dim.Segments);
            long rem = n - per * (Dim.Markets * Dim.Segments);
            for (int m = 0; m < Dim.Markets; m++)
            for (int seg = 0; seg < Dim.Segments; seg++)
            {
                int k = WorldState.IdxCMS(0, m, seg);
                s.SubN[k] = per + (m == 0 && seg == 0 ? rem : 0);
                s.P[k] = new Money(EconParams.ArpuBase);
            }
            // 需要を各セルの加入者の和にする（未加入の残りから流れ込まない・加入者を n に固定する）
            for (int m = 0; m < Dim.Markets; m++)
            for (int seg = 0; seg < Dim.Segments; seg++)
            {
                long total = 0;
                for (int c = 0; c < Dim.Companies; c++) total += s.SubN[WorldState.IdxCMS(c, m, seg)];
                s.N[WorldState.IdxMS(m, seg)] = total;
            }

            long cellsTotal = 0;
            for (int m = 0; m < Dim.Markets; m++) cellsTotal += NetworkPhysics.RequiredCells(m);
            long annualRevenue = n * EconParams.ArpuBase * EconParams.TicksPerYear;
            long ic = (long)(annualRevenue * DesignKr(n / 1e6));
            long equipIc = ic * (100 - PsiPct) / 100;
            licenseBook = new Money(ic - equipIc);
            long placed = 0;
            Money equipCost = Money.Zero;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long share = equipIc / cellsTotal * NetworkPhysics.RequiredCells(m);
                if (m == Dim.Markets - 1) share = equipIc - placed;
                placed += share;
                long perCell = share / Dim.Gens;
                for (int g = 0; g < Dim.Gens; g++)
                {
                    int k = WorldState.IdxCMG(0, m, g);
                    long v = g == Dim.Gens - 1 ? share - perCell * (Dim.Gens - 1) : perCell;
                    s.EquipCost[k] = new Money(v);
                    s.Equip[k] = new Money(v);
                    s.Stations[k] = new Money(v);   // 局の物量（r6）
                    s.EquipAge[k] = Fx.Zero;
                    equipCost += new Money(v);
                }
            }
            NetworkPhysics.RefreshCoverage(s);
            Money cash = new Money(equipCost.Raw / 10);
            Money debt = new Money(equipCost.Raw / 4);
            s.Cash[0] = cash; s.Debt[0] = debt; s.Undrawn[0] = new Money(equipCost.Raw / 10);
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A01_Cash))] = cash;
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A03_EquipmentCost))] = equipCost;
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A05_LicenseIntangible))] = licenseBook;
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.L01_InterestBearingDebt))] = -debt;
            Money paid = cash + equipCost + licenseBook - debt;
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.E01_PaidInCapital))] = -paid;
            s.EquityPaid[0] = paid;
            // 置き直した設備を新品として 40 期に配る（M2Fixture が配った元の設備の予定は捨てる）
            DepreciationSchedule.Reset(s, 0);
            for (int q = 0; q < Dim.Markets * Dim.Gens; q++) DepreciationSchedule.Add(s, q, s.Equip[q]);
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder.Value != 1) continue;
                lic.Expiry = new TickIndex(tickBefore + LicenseLifeTicks);
                lic.BookCost = licenseBook;   // 免許ごとの簿価も勘定と同じに置く
                lic.BookAmort = Money.Zero;
                // 年次免許料は売上の 3.0%（USO と合わせ設計の 324 CU/人・期。PL 裁定 answer-margin の L2）: 4 期分の料額 0.02×V_pub＝1 期売上×0.12 ⇒ V_pub＝1 期売上×6。
                // 付与を t=−1 に置き、4 位相（t=0〜3）のうち t=3 の 1 回だけ免許料が乗る（4 期の平均で売上の 3.0%）
                lic.VPubFrozen = new Money(n * EconParams.ArpuBase * 6);
                lic.GrantedTick = new TickIndex(-1);
                s.Licenses[i] = lic;
            }
            return s;
        }

        /// <summary>加入者 n の ROIC（bps・4 位相の平均）と、ティック後の加入者の n に対する比（‰）</summary>
        internal static (long RoicBps, long SubsPermille, long MarginBp) Measure(long n)
        {
            long sum = 0, subs = 0, margin = 0;
            for (int j = 0; j < 4; j++)
            {
                WorldState s0 = Make(n, j, out _);
                Money icPrev = Roic.InvestedCapital(s0, 0);
                var ctx = new TickCtx { S = s0.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = Array.Empty<ICommand>() };
                Tick.RunOn(ctx);
                Money ic = Roic.InvestedCapital(ctx.S, 0);
                Money nopat = Roic.Nopat(ctx.OperatingIncomeByCompany[0], ctx.S.Regime);
                sum += Roic.RoicBps(nopat, ic, icPrev);
                subs += BusinessEconomy.SubscriberTotal(ctx.S, 0) * 1000 / n;
                margin += ctx.OperatingIncomeByCompany[0].Raw * 10000 / Math.Max(1, ctx.RevenueThisTick[0].Raw);
            }
            return (sum / 4, subs / 4, margin / 4);
        }

        // 標準条件の 4.55M〜12M は 8.00〜14.31% の帯の内側（端点は設計の約 8.01%・14.31%）。帯は緩めない（PL 裁定 answer-v7 の J1・J2）
        [Theory]
        [InlineData(4.55)]
        [InlineData(5.0)]
        [InlineData(6.0)]
        [InlineData(8.0)]
        [InlineData(10.8)]
        [InlineData(12.0)]
        public void Roic_StandardConditions_IsInBand(double nMn)
        {
            var r = Measure((long)(nMn * 1e6));
            _out.WriteLine($"{nMn}M ROIC {r.RoicBps / 100.0:F2}% EBIT マージン {r.MarginBp / 100.0:F2}% 加入者のずれ {r.SubsPermille}‰");
            Assert.InRange(r.SubsPermille, 950, 1050);
            Assert.InRange(r.RoicBps, 800, 1500);
        }

        // C-EMP: 全国キャリア期（10.8M 以上）の従業員数は 4,500〜20,000 人（labor-and-ai-exit.md の一次制約）。全国期の前（8M）には当てない
        [Theory]
        [InlineData(10.8)]
        [InlineData(12.0)]
        [InlineData(16.0)]
        [InlineData(20.0)]
        public void Employees_NationalStage_AreWithinCEmp(double nMn)
        {
            WorldState s = Make((long)(nMn * 1e6), 0, out _);
            long e = LaborModel.ComputeEmployeesPlayer(s);
            _out.WriteLine($"{nMn}M 従業員 {e}");
            Assert.InRange(e, 4_500L, 20_000L);
        }
    }
}