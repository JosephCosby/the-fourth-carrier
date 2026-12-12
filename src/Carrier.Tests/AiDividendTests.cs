using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Market;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class AiDividendTests
    {
        private const long Seed = 20260826;
        private static readonly int AiCompany = NewGameWorld.InitialAiSlots(Seed)[0];   // 選抜 AI（上場）の代表

        private static WorldState FreshWorld() => NewGameWorld.Create(Seed, Difficulty.Standard);

        /// <summary>会社 c の `pl_acc` に「当期純利益 ＝ ni」だけを直接立てる（`P01_Revenue` 1 本。
        /// 貸方科目のため借方正の内部表現では負値。`ChartOfAccounts.NetIncome` の符号規約どおり）。</summary>
        private static void SetNetIncome(WorldState s, int c, Money ni)
        {
            int idx = c * Dim.PlItems + ChartOfAccounts.PlIndex(Account.P01_Revenue);
            s.PlAcc[idx] = new Money(-ni.Raw);
        }

        // AI は配当を義務・網の維持・競りの留保の後の残りから払う（AiFunds.FreeForDividend・answer-cash2 の W1 の 3）。
        // 配当の式だけを見る試験では、残りが配当額を超えるだけの現金を持たせる
        private static void GiveSpareCash(WorldState s) => s.Cash[AiCompany] += new Money(1_000_000_000_000L);

        private static TickCtx NewCtx(WorldState s) => new TickCtx
        {
            S = s,
            Buf = new LedgerBuffer(),
            Ev = new EventBuffer(),
        };

        /// <summary>正本の式を独立に再実装した期待値オラクル（本番コードを 1 つも呼ばない）。配当 ＝ floor(NI × 12%)、株価と r_e は読まない。</summary>
        private static (Fx ratio, Money amount, bool clamped) Expected(
            long reBps, Money ni, Money price, long shares)
        {
            if (ni.Raw <= 0) return (Fx.Zero, Money.Zero, false);
            var ratio = new Fx((Fx.OneRaw * 12 + 50) / 100);   // 12% を四捨五入で Q32 に
            return (ratio, Fx.MulToMoney(ni, ratio, Rounding.Floor), false);
        }

        [Fact]
        public void Apply_PaysTwelvePercentOfNetIncome_WhenUnclamped()
        {
            WorldState s = FreshWorld();
            long reBps = MacroRates.Compute(s).ReBps;   // 既存・本発注が触れていない値をそのまま使う
            Assert.True(reBps > 200, "本テストは r_e > 2.00% を前提とする（既定シードで成立確認済み）");

            var price = new Money(10_000);
            const long shares = 10_000_000;
            var ni = new Money(1_000_000_000);   // 十分大きくして払出比率が 100% に張り付かないようにする

            s.PHat[AiCompany] = price;
            s.Hold[AiCompany] = 0;               // A=0 ⇒ P_t = P̂_t（インパクト無し。手計算を単純化）
            s.S[AiCompany] = shares;
            SetNetIncome(s, AiCompany, ni);
            GiveSpareCash(s);

            (Fx expRatio, Money expAmount, bool expClamped) = Expected(reBps, ni, price, shares);
            Assert.False(expClamped, "本ケースはクランプが起きない設計値であること（前提の再確認）");
            Assert.True(expAmount.Raw > 0);

            TickCtx ctx = NewCtx(s);
            AiDividendReaction.Apply(ctx);

            Assert.Equal(expAmount, ctx.DividendsByCompany[AiCompany]);
            Assert.Equal(expAmount, ctx.DividendsThisTick);
            var ev = Assert.Single(ctx.Ev.Items);
            var declared = Assert.IsType<AiDividendDeclared>(ev);
            Assert.Equal(new EntityId(AiCompany + 1), declared.Company);
            Assert.Equal(expAmount, declared.Amount);
            Assert.Equal(expRatio, declared.PayoutRatio);
            Assert.False(declared.Clamped);

            // 記帳側（S4。`EconomyLedger.PostCash` が A-01・E-02 の対脚 2 本を立てる）も確認する。
            Assert.Equal(2, ctx.Buf.Count);
            ref readonly JournalEntry cashLeg = ref ctx.Buf.At(0);
            ref readonly JournalEntry retainedLeg = ref ctx.Buf.At(1);
            Assert.Equal(Account.A01_Cash, cashLeg.Account);
            Assert.Equal(new Money(-expAmount.Raw), cashLeg.Amount);
            Assert.Equal(Account.E02_RetainedEarnings, retainedLeg.Account);
            Assert.Equal(new Money(expAmount.Raw), retainedLeg.Amount);
        }

        [Fact]
        public void Apply_PaysNothing_WhenNetIncomeIsNotPositive()
        {
            WorldState s = FreshWorld();
            s.PHat[AiCompany] = new Money(10_000);
            s.Hold[AiCompany] = 0;
            s.S[AiCompany] = 10_000_000;
            SetNetIncome(s, AiCompany, Money.Zero);

            TickCtx ctx = NewCtx(s);
            AiDividendReaction.Apply(ctx);

            Assert.Equal(Money.Zero, ctx.DividendsByCompany[AiCompany]);
            Assert.Empty(ctx.Ev.Items);
            Assert.Equal(0, ctx.Buf.Count);
        }

        [Fact]
        public void Apply_SkipsNonListedAi_EvenIfNetIncomeAndPriceArePresent()
        {
            WorldState s = FreshWorld();
            int[] selected = NewGameWorld.InitialAiSlots(Seed);
            int nonListedAi = Enumerable.Range(1, 5).First(c => !selected.Contains(c));   // 非選抜 AI スロット
            Assert.False(s.CompaniesArr[nonListedAi].Listed);
            Assert.Equal(0, s.S[nonListedAi]);

            // 非上場のはずの会社に無理やり価格・NI を与えても、Listed=false である限り対象外である。
            SetNetIncome(s, nonListedAi, new Money(1_000_000_000));
            s.PHat[nonListedAi] = new Money(10_000);

            TickCtx ctx = NewCtx(s);
            AiDividendReaction.Apply(ctx);

            Assert.Equal(Money.Zero, ctx.DividendsByCompany[nonListedAi]);
        }

        // 配当は株価を読まない（株価の水準で AI の現金が動かない・タスク 20261121-0b41ff6f）
        [Fact]
        public void Apply_PaysTheSameAmount_WhateverTheSharePrice()
        {
            Money Pay(long priceRaw)
            {
                WorldState s = FreshWorld();
                s.PHat[AiCompany] = new Money(priceRaw);
                s.Hold[AiCompany] = 0;
                s.S[AiCompany] = 10_000_000;
                SetNetIncome(s, AiCompany, new Money(1_000_000_000));
                GiveSpareCash(s);
                TickCtx ctx = NewCtx(s);
                AiDividendReaction.Apply(ctx);
                return ctx.DividendsByCompany[AiCompany];
            }
            Assert.Equal(Expected(0, new Money(1_000_000_000), Money.Zero, 0).amount.Raw, Pay(100).Raw);   // 12% は Q32 で割り切れず丸めがずれうる
            Assert.Equal(Pay(100).Raw, Pay(1_000_000).Raw);
        }

        // 残り（現金 − WC_min − 未払い − 義務＋維持 − 競りの留保）が配当額より小さければ、残りだけ払う
        [Fact]
        public void Apply_PaysOnlyTheFreeCash_WhenItIsBelowTheDividend()
        {
            WorldState s = FreshWorld();
            var price = new Money(10_000);
            const long shares = 10_000_000;
            var ni = new Money(1_000_000_000);
            s.PHat[AiCompany] = price;
            s.Hold[AiCompany] = 0;
            s.S[AiCompany] = shares;
            SetNetIncome(s, AiCompany, ni);
            var (_, cap, _) = Expected(MacroRates.Compute(s).ReBps, ni, price, shares);
            s.Cash[AiCompany] += new Money(1_000_000_000_000L);
            Money spare = Carrier.Core.Ai.AiFunds.FreeForDividend(s, AiCompany);
            s.Cash[AiCompany] -= spare - new Money(cap.Raw / 3);   // 残りを上限の 1/3 にする
            Money free = Carrier.Core.Ai.AiFunds.FreeForDividend(s, AiCompany);
            Assert.True(free.Raw > 0 && free < cap, $"free={free.Raw} cap={cap.Raw}");

            TickCtx ctx = NewCtx(s);
            AiDividendReaction.Apply(ctx);

            Assert.Equal(free, ctx.DividendsByCompany[AiCompany]);
            Assert.True(Assert.IsType<AiDividendDeclared>(Assert.Single(ctx.Ev.Items)).Clamped);
        }

        /// <summary>
        /// **E2E（発注書 §7 受入基準 3）**: `Tick.Run` を実際に複数ティック回し、上場 AI が自然発生させた
        /// 利益から `AiDividendReaction` が本物のパイプライン経由で配当を書くことを確認する。
        /// 発火した金額は、発火ティック時点の実状態（`s.PlAcc`・`s.PHat`・`s.Hold`・`s.S`・`r_e`）を
        /// 読み直して本ファイルのオラクルで独立に再計算した値と一致することも確認する。
        /// </summary>
        [Fact]
        public void TickRun_PaysAiDividend_EndToEnd_WhenAListedAiTurnsAProfit()
        {
            WorldState s = FreshWorld();
            bool everPaid = false;

            for (int t = 0; t < 40 && !everPaid; t++)
            {
                // 直前状態（今ティックの T15 未到達）を使い、発火するかどうかをオラクルで先読みする。
                long reBps = MacroRates.Compute(s).ReBps;
                var pl = new ReadOnlySpan<Money>(s.PlAcc, AiCompany * Dim.PlItems, Dim.PlItems);
                Money ni = ChartOfAccounts.NetIncome(pl);
                Money price = s.S[AiCompany] > 0
                    ? ImpactFunction.MarketPrice(s.PHat[AiCompany], s.S[AiCompany], s.Hold[AiCompany], PriceParams.Lambda)
                    : Money.Zero;
                (Fx expRatio, Money expAmount, bool expClamped) =
                    Expected(reBps, ni, price, s.S[AiCompany]);
                // 払うのは上限と残り（AiFunds.FreeForDividend。T1b は T1a の後だが、命令なしなら現金・発注・予定は期首のまま）の小さい方
                Money free = Carrier.Core.Ai.AiFunds.FreeForDividend(s, AiCompany);
                if (expAmount > free) { expAmount = free; expClamped = true; }

                TickResult r = Tick.Run(s, Array.Empty<ICommand>());
                s = r.Next;

                if (expAmount.Raw > 0)
                {
                    everPaid = true;
                    var declared = Assert.IsType<AiDividendDeclared>(
                        Assert.Single(r.Events, e => e is AiDividendDeclared d && d.Company.Value == AiCompany + 1));
                    Assert.Equal(expAmount, declared.Amount);
                    Assert.Equal(expRatio, declared.PayoutRatio);
                    Assert.Equal(expClamped, declared.Clamped);
                }
            }

            Assert.True(everPaid, "40 ティック以内に上場 AI が一度も配当を出さなかった（標準難易度・既定シード）");
        }
    }
}
