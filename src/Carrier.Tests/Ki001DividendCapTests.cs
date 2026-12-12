using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>KI-001: プレイヤー配当（`DeclareDividend`）に INV-E1 の上限（`AiDividendReaction`
    /// と同一の式）が未適用だった（AI 側は適用済みで非対称）。是正後は同一の価格・株数・NI を
    /// 持つプレイヤーと AI が、INV-E1 の上限（同じ価格・株数・NI の会社の上限の額）へ減額されることを固定する。</summary>
    public class Ki001DividendCapTests
    {
        private const long Seed = 20260826;
        private static readonly int AiCompany = NewGameWorld.InitialAiSlots(Seed)[0];

        private static WorldState FreshWorld() => DividendTestWorld.WithSurplus(NewGameWorld.Create(Seed, Difficulty.Standard));

        /// <summary>会社 c の `pl_acc` に「当期純利益 ＝ ni」だけを直接立てる（`AiDividendTests` と同型）。</summary>
        private static void SetNetIncome(WorldState s, int c, Money ni)
        {
            int idx = c * Dim.PlItems + ChartOfAccounts.PlIndex(Account.P01_Revenue);
            s.PlAcc[idx] = new Money(-ni.Raw);
        }

        [Fact]
        public void PlayerDividend_IsCappedToTheSameAmountAsAi_WhenDeclaredAmountExceedsInvE1()
        {
            WorldState s = FreshWorld();
            var price = new Money(10_000);
            const long shares = 10_000_000;
            var ni = new Money(1_000_000_000);

            // プレイヤー（c=0）を上場させ、AI（AiCompany）と同一の価格・株数・NI に揃える。
            s.PHat[0] = price; s.Hold[0] = 0; s.S[0] = shares;
            Company player = s.CompaniesArr[0];
            player.Listed = true;
            s.CompaniesArr[0] = player;
            SetNetIncome(s, 0, ni);

            s.PHat[AiCompany] = price; s.Hold[AiCompany] = 0; s.S[AiCompany] = shares;
            SetNetIncome(s, AiCompany, ni);
            // AI は配当を残りから払う（AiFunds.FreeForDividend）。上限の式どうしを比べるため、残りが上限を超えるだけの現金を持たせる
            s.Cash[AiCompany] += new Money(1_000_000_000_000L);

            var ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            var huge = new Money(999_999_999_999L);
            ctx.Commands = new List<ICommand> { new DeclareDividend(new EntityId(1), huge) };

            Tick.T1a_ApplyCommands(ctx);
            Tick.T1b_AiDividendReaction(ctx);

            Assert.True(ctx.DividendsByCompany[0].Raw > 0, "プレイヤー配当が全額 0 になった（上限計算の前提が崩れている）");
            Assert.True(ctx.DividendsByCompany[0].Raw < huge.Raw, "INV-E1 上限で減額されていない（是正前は申告額がそのまま通る）");
            // プレイヤーは INV-E1 の上限まで減額される（AI は株価を読まず利益の 12% を払う・AiDividendReaction.PayoutRatioBps）
            Assert.Equal(BusinessEconomy.DividendCapInvE1(s, AiCompany), ctx.DividendsByCompany[0]);
        }

        [Fact]
        public void PlayerDividend_PassesThroughUncapped_WhenNotYetListed()
        {
            WorldState s = FreshWorld();
            // c=0 は既定で未上場（`NewGameWorld.Create` は選抜 AI のみ Listed=true）。
            Assert.False(s.CompaniesArr[0].Listed);

            var ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            var amount = new Money(1_000_000L);
            ctx.Commands = new List<ICommand> { new DeclareDividend(new EntityId(1), amount) };

            Tick.T1a_ApplyCommands(ctx);

            Assert.Equal(amount.Raw, ctx.DividendsByCompany[0].Raw);
        }
    }
}
