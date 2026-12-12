using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class CreditRatingTests
    {
        // ── 財務の強さ（S&P 2012 Table 2）────────────────────────────────
        [Fact]
        public void Financial_NetCash_IsMinimal_EvenWithoutHistory()
            => Assert.Equal(5, CreditRating.FinancialStrength(new Money(-1), new Money(100), Money.Zero, false));

        [Theory]
        // 純有利子負債/(+E): 24.9%→Min, 25%→Mod, 44%→Int, 49%→Sig, 59%→Agg, 60%→HL（履歴なしは資本の比だけ）
        [InlineData(249, 751, 5)]
        [InlineData(250, 750, 4)]
        [InlineData(440, 560, 3)]
        [InlineData(490, 510, 2)]
        [InlineData(590, 410, 1)]
        [InlineData(600, 400, 0)]
        public void Financial_DebtToCapital_Bands(long d, long e, int expected)
            => Assert.Equal(expected, CreditRating.FinancialStrength(new Money(d), new Money(e), Money.Zero, false));

        [Theory]
        // 資本の比は Minimal（D=10・E=1000）に固定し、純有利子負債/EBITDA だけで段を動かす
        [InlineData(100, 5)]   // 0.1x
        [InlineData(6, 4)]     // 1.67x
        [InlineData(4, 3)]     // 2.5x
        [InlineData(3, 2)]     // 3.33x
        [InlineData(2, 0)]     // 5.0x（5 以上は Highly Leveraged）
        [InlineData(0, 0)]     // EBITDA ≤ 0
        public void Financial_DebtToEbitda_Bands_TakeTheWorse(long ebitda, int expected)
            => Assert.Equal(expected, CreditRating.FinancialStrength(new Money(10), new Money(1000), new Money(ebitda), true));

        // ── 事業の強さ ──────────────────────────────────────────────────
        [Theory]
        [InlineData(40, 100, 25, 100, 5)]   // シェア 40%(+2)・利益率 25%(+2) → Excellent
        [InlineData(25, 100, 15, 100, 3)]   // +1・+1 → Satisfactory
        [InlineData(25, 100, 0, 0, 2)]      // 売上なし（創業直後）は利益率 0 点 → Fair
        [InlineData(5, 100, -20, 100, 0)]   // −1・−2 → Vulnerable
        [InlineData(0, 0, 0, 0, 1)]         // 加入者も売上も無い → Weak
        public void Business_SharePlusMargin(long subs, long all, long ebit, long rev, int expected)
            => Assert.Equal(expected, CreditRating.BusinessStrength(subs, all, new Money(ebit), new Money(rev)));

        // ── 表（S&P 2012 Table 1）とノッチ・7 段 ─────────────────────────
        [Theory]
        [InlineData(5, 5, Rating.AAA)]   // Excellent × Minimal = AAA/AA+
        [InlineData(4, 5, Rating.AA)]    // Strong × Minimal = AA
        [InlineData(3, 5, Rating.A)]     // Satisfactory × Minimal = A-
        [InlineData(2, 5, Rating.BBB)]   // Fair × Minimal（空欄→BBB-）: 無借金でも BBB
        [InlineData(1, 5, Rating.BB)]    // Weak × Minimal（空欄→BB）
        [InlineData(0, 5, Rating.B)]     // Vulnerable × Minimal（空欄→B+）
        [InlineData(4, 1, Rating.BB)]    // Strong × Aggressive = BB
        [InlineData(3, 0, Rating.B)]     // Satisfactory × Highly Leveraged = B+
        public void Table_MatchesSandP2012(int biz, int fin, Rating expected)
            => Assert.Equal(expected, CreditRating.Discretize(CreditRating.Notch(biz, fin)));

        [Fact]
        public void Notch_IsTheTableValue_DividendsGiveNoNotch()
        {
            // Satisfactory × Modest = BBB+（7）。配当による 1 ノッチの加点は外した（realism-finance C2）。
            Assert.Equal(7, CreditRating.Notch(3, 4));
            Assert.Equal(Rating.BBB, CreditRating.Discretize(CreditRating.Notch(3, 4)));
        }

        [Fact]
        public void Discretize_FoldsNotchesIntoSevenLevels()
        {
            Rating[] expected = { Rating.AAA, Rating.AA, Rating.AA, Rating.AA, Rating.A, Rating.A, Rating.A,
                Rating.BBB, Rating.BBB, Rating.BBB, Rating.BB, Rating.BB, Rating.BB, Rating.B, Rating.B, Rating.B };
            for (int n = 0; n < expected.Length; n++) Assert.Equal(expected[n], CreditRating.Discretize(n));
        }

        // ── ClampRatioFloor（配当性向の実績。#40／#117 が使う）───────────────
        [Fact]
        public void ClampRatioFloor_DividendEqualsNi_IsOne()
        {
            Assert.Equal(Fx.One, CreditRating.ClampRatioFloor(new Money(500), new Money(500)));
        }

        [Fact]
        public void ClampRatioFloor_DividendExceedsNi_ClampsToOne()
        {
            Assert.Equal(Fx.One, CreditRating.ClampRatioFloor(new Money(900), new Money(300)));
        }

        [Fact]
        public void ClampRatioFloor_PartialPayout_MatchesIndependentFraction()
        {
            Fx expected = Fx.Div(Fx.One, Fx.FromInt(3), Rounding.Floor);
            Assert.Equal(expected, CreditRating.ClampRatioFloor(new Money(1), new Money(3)));
        }

        // ── Compute（WorldState 統合）────────────────────────────────────
        private static WorldState OneCompany(long debt, long cash, long equity)
        {
            WorldState s = WorldState.CreateMinimal(1);
            s.Debt[0] = new Money(debt);
            s.Cash[0] = new Money(cash);
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.E01_PaidInCapital))] = new Money(-equity);
            return s;
        }

        [Fact]
        public void Explain_Unlisted_IsHighlyLeveraged_UntilListed()
        {
            // 上場前は出資者の支配で財務を比率によらず Highly Leveraged に置き、上場すると比率の表に戻る（S&P FS-6・判断 20261120-5d30f4d8）。
            WorldState s = OneCompany(0, 5_000, 1_000);
            s.CompaniesArr[0].Listed = false;
            var pre = CreditRating.Explain(s, 0);
            Assert.True(pre.SponsorCapped);
            Assert.Equal(0, pre.Financial);
            s.CompaniesArr[0].Listed = true;
            var post = CreditRating.Explain(s, 0);
            Assert.False(post.SponsorCapped);
            Assert.Equal(CreditRating.StrengthMax, post.Financial);
            Assert.True((int)pre.Rating > (int)post.Rating);
        }

        [Fact]
        public void Compute_NoDebt_LossMaking_IsNotAaa()
        {
            // 無借金（財務 Minimal）でも、赤字で加入者の無い会社は事業が弱く AAA にならない。
            WorldState s = OneCompany(0, 0, 1_000);
            for (int k = 0; k < Dim.EbitMa4Len; k++) s.EbitMa4[k] = new Money(-100);
            s.PlAcc[ChartOfAccounts.PlIndex(Account.P01_Revenue)] = new Money(-100);   // 売上 100（借方正）
            Assert.Equal(Rating.B, CreditRating.Compute(s, 0));   // 利益率 −100%(−2)・シェア 0 点 → Vulnerable × Minimal
        }

        [Fact]
        public void Compute_TinyDebtWithLargeCash_HasNoCliff()
        {
            WorldState noDebt = OneCompany(0, 5_000, 1_000);
            WorldState tinyDebt = OneCompany(1, 5_000, 1_000);
            Assert.Equal(CreditRating.Compute(noDebt, 0), CreditRating.Compute(tinyDebt, 0));
        }

        [Fact]
        public void Compute_NegativeEquity_IsCcc()
        {
            WorldState s = OneCompany(1_000, 0, -1);
            Assert.Equal(Rating.CCC, CreditRating.Compute(s, 0));
        }

        [Fact]
        public void Explain_Breakdown_ReproducesTheRating()
        {
            // 内訳（FR-719 の UI）の強さから、表を引き直して同じ格付になる。
            WorldState loss = OneCompany(0, 0, 1_000);
            for (int k = 0; k < Dim.EbitMa4Len; k++) loss.EbitMa4[k] = new Money(-100);
            loss.PlAcc[ChartOfAccounts.PlIndex(Account.P01_Revenue)] = new Money(-100);
            var b = CreditRating.Explain(loss, 0);
            Assert.Equal(CreditRating.Compute(loss, 0), b.Rating);
            Assert.Equal(0, b.Business);
            Assert.Equal(CreditRating.StrengthMax, b.Financial);
            Assert.Equal(-10_000L, b.MarginBps);
            Assert.Equal(CreditRating.Discretize(CreditRating.Notch(b.Business, b.Financial)), b.Rating);

            var ccc = CreditRating.Explain(OneCompany(1_000, 0, -1), 0);
            Assert.True(ccc.Insolvent);
            Assert.Equal(Rating.CCC, ccc.Rating);
        }

        [Fact]
        public void Explain_Breakdown_ReproducesTheRating_OnPlayedWorlds()
        {
            // T10 で記録した格付は、その後の T15 で損益が動くため Tick 後の状態から引き直すと 3 シード 40 期で 13/120 食い違った。
            // 画面は記録した格付と「今の数字なら」の内訳を分けて出す。ここでは内訳から表を引き直して内訳自身の格付に戻ることを見る。
            int checkedTicks = 0;
            for (long seed = 1; seed <= 3; seed++)
            {
                WorldState s = EstablishedStart.CreateFromSeed(seed);
                for (int t = 0; t < 40; t++)
                {
                    s = Tick.Run(s, Array.Empty<ICommand>()).Next;
                    for (int c = 0; c < Dim.Companies; c++)
                    {
                        if (!s.CompaniesArr[c].Active) continue;
                        var b = CreditRating.Explain(s, c);
                        if (b.Insolvent) { Assert.Equal(Rating.CCC, b.Rating); continue; }
                        int notch = CreditRating.Notch(b.Business, b.Financial);
                        Assert.Equal(CreditRating.Discretize(notch), b.Rating);
                        checkedTicks++;
                    }
                }
            }
            Assert.True(checkedTicks > 0);
        }

        [Fact]
        public void DetectionPower_OldStubFormula_WouldHaveGivenADifferentRating_ThanTheRealFormula()
        {
            // 旧スタブ `s.Debt[c].Raw % 8` は 8 の倍数の負債で AAA を返していた。債務超過の会社で比べる。
            long debtRaw = 8 * 37;
            Assert.Equal(0, debtRaw % 8);
            WorldState s = OneCompany(debtRaw, 0, -1);
            Rating actual = CreditRating.Compute(s, 0);
            Assert.NotEqual(Rating.AAA, actual);
            Assert.Equal(Rating.CCC, actual);
        }

        // ── T10 段内順序（利息決済 → 格付更新）の直接検証 ─────────────────────
        // `docs/core/economy.md` §6.2 注記・§6.4(b) 注記 (0)（`60-restructure/24` 裁定 3）が定める順序:
        // 当ティックの利払いは「直近の格付更新で確定済みの状態値」（＝前ティックの格付）を使い、
        // 格付そのものの更新は利払い記帳の<u>後</u>に行う。旧スタブは逆順だった（判定記録 113）。
        [Fact]
        public void T10Funding_UsesThePreviouslyConfirmedRating_ForThisTicksInterest_ThenUpdatesRating()
        {
            WorldState s = WorldState.CreateMinimal(1);
            const int c = 0;
            s.Debt[c] = new Money(1_000_000_000);
            s.RatingArr[c] = Rating.AAA;   // 「直近の格付更新で確定済みの状態値」

            // 格付を再計算すると別の値（CCC）になるように仕込む——もし実装が「格付更新→利払い」の
            // 順（旧スタブと同じ誤った順序）だったら、この新しい格付が当ティックの利率に混入する。
            int e01Idx = WorldState.IdxCA(c, AccountInfo.Index(Account.E01_PaidInCapital));
            s.Accounts[e01Idx] = new Money(1);    // E = −1（債務超過）→ 表の外で CCC
            for (int k = 0; k < Dim.EbitMa4Len; k++) s.EbitMa4[c * Dim.EbitMa4Len + k] = Money.Zero;
            for (int k = 0; k < Dim.InterestMa4Len; k++) s.InterestMa4[c * Dim.InterestMa4Len + k] = new Money(1);
            Assert.Equal(Rating.CCC, CreditRating.Compute(s, c));   // 前提確認: 再計算すると CCC になる

            // 当ティックの利率は「更新前」の AAA から決まるはず（低スプレッド）。
            long expectedRateBps = MacroRates.Compute(s).BorrowRateBps(s, c);

            var ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            Tick.T10_Funding(ctx);

            // (1) 格付は本ティックのうちに CCC へ更新されている（次ティック以降の入力）。
            Assert.Equal(Rating.CCC, s.RatingArr[c]);

            // (2) しかし本ティックに記帳された利息は「更新前の AAA」の利率で計算されている。
            Money expectedInterest = Round.Ceil(s.Debt[c], expectedRateBps, 10_000 * EconParams.TicksPerYear);
            Money posted = Money.Zero;
            for (int i = 0; i < ctx.Buf.Count; i++)
            {
                ref readonly JournalEntry e = ref ctx.Buf.At(i);
                if (e.Account == Account.P11_InterestExpense && e.Company == new EntityId(c + 1))
                    posted += e.Amount;   // `EconomyLedger.PostCash` の相手方脚は `-cashDelta`。
            }
            Assert.Equal(expectedInterest, posted);
        }
    }
}
