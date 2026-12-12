using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>REV-044 是正の固定: KI-1324（上限ゼロは Rejection）・KI-1325（上限は会社×ティック・
    /// 非自社は拒否）・KI-1326（AI 初期自己資本比率 50%）・KI-1327（現金超過は InsufficientCash）。</summary>
    public class Ki1324Ki1325Ki1326Ki1327Tests
    {
        private const long Seed = 20260826;
        private static readonly int AiCompany = NewGameWorld.InitialAiSlots(Seed)[0];

        private static WorldState FreshWorld() => DividendTestWorld.WithSurplus(NewGameWorld.Create(Seed, Difficulty.Standard));

        private static void SetNetIncome(WorldState s, int c, Money ni)
        {
            int idx = c * Dim.PlItems + ChartOfAccounts.PlIndex(Account.P01_Revenue);
            s.PlAcc[idx] = new Money(-ni.Raw);
        }

        private static TickCtx NewCtx(WorldState s, params ICommand[] cmds) =>
            new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = cmds };

        // ══ KI-1324: 上限でゼロまで減額される declared 額は Rejection で明示 ══

        [Fact]
        public void ZeroCap_IsRejectedWithDividendCapZero_NotSilentlyDropped()
        {
            WorldState s = FreshWorld();
            Company player = s.CompaniesArr[0];
            player.Listed = true;
            s.CompaniesArr[0] = player;
            s.PHat[0] = new Money(10_000);
            s.S[0] = 10_000_000;
            // 直近ティック純利益を非正にする ⇒ DividendCapInvE1 は Money.Zero
            SetNetIncome(s, 0, Money.Zero);

            var ctx = NewCtx(s, new DeclareDividend(new EntityId(1), new Money(1_000_000)));
            Tick.T1a_ApplyCommands(ctx);

            Assert.Equal(Money.Zero, ctx.DividendsByCompany[0]);
            Assert.Single(ctx.Rejected);
            Assert.Equal(ReasonCode.DividendCapZero, ctx.Rejected[0].Reason);
            Assert.Equal(0, ctx.Buf.Count);
        }

        // ══ KI-1325a: 上限は会社×ティック（同一ティックの複数 C-06 が合算で超過しない） ══

        [Fact]
        public void TwoDeclaresInOneTick_TogetherDoNotExceedInvE1Cap()
        {
            WorldState s = FreshWorld();
            Company player = s.CompaniesArr[0];
            player.Listed = true;
            s.CompaniesArr[0] = player;
            var price = new Money(10_000);
            const long shares = 10_000_000;
            s.PHat[0] = price; s.S[0] = shares;
            var ni = new Money(1_000_000_000);
            SetNetIncome(s, 0, ni);

            Money? cap = BusinessEconomy.DividendCapInvE1(s, 0);
            Assert.True(cap.HasValue && cap.Value.Raw > 0, "前提: 上限が正の値で定義できること");
            var half = new Money(cap.Value.Raw / 2 + 1); // 2 回で合計が上限を超える額

            var ctx = NewCtx(s,
                new DeclareDividend(new EntityId(1), half),
                new DeclareDividend(new EntityId(1), half));
            Tick.T1a_ApplyCommands(ctx);

            Assert.True(ctx.DividendsByCompany[0].Raw <= cap.Value.Raw,
                $"会社×ティック合計が上限を超えた: {ctx.DividendsByCompany[0].Raw} > {cap.Value.Raw}");
        }

        // ══ KI-1325b: AI 会社を名指す C-06 は拒否（player-only） ══

        [Fact]
        public void DeclareDividend_NamingAiCompany_IsRejectedNotPlayerCompany()
        {
            WorldState s = FreshWorld();
            var aiId = new EntityId(AiCompany + 1);
            Assert.True(s.Cash[AiCompany].Raw > 0, "前提: AI 会社は現金を持つ");

            var ctx = NewCtx(s, new DeclareDividend(aiId, new Money(1_000_000)));
            Tick.T1a_ApplyCommands(ctx);

            Assert.Equal(Money.Zero, ctx.DividendsByCompany[AiCompany]);
            Assert.Single(ctx.Rejected);
            Assert.Equal(ReasonCode.NotPlayerCompany, ctx.Rejected[0].Reason);
            Assert.Equal(0, ctx.Buf.Count);
        }

        // ══ KI-1326: AI 初期自己資本比率は 50%（A-05 込み） ══

        [Fact]
        public void AiGenesis_EquityRatio_Is50Percent_IncludingLicenseAsset()
        {
            WorldState s = FreshWorld();
            int[] aiSlots = NewGameWorld.InitialAiSlots(Seed);
            foreach (int c in aiSlots)
            {
                Money debt = s.Debt[c];
                Money equity = s.EquityPaid[c] + s.Retained[c];
                Money totalAssets = debt + equity; // I-1: 資産 = 負債 + 純資産
                Assert.True(totalAssets.Raw > 0, $"company={c} 総資産が 0");
                // debt / totalAssets == 50%（切り捨て起因の ±1 を許容）
                long ratioBpsTimes100 = debt.Raw * 10_000 / totalAssets.Raw;
                Assert.InRange(ratioBpsTimes100, 4_999, 5_001);
            }
        }

        // ══ KI-1327: 現金を超える配当は InsufficientCash で拒否（未上場も含む） ══

        [Fact]
        public void UnlistedPlayer_DividendExceedingCash_IsRejectedInsufficientCash()
        {
            WorldState s = FreshWorld();
            Assert.False(s.CompaniesArr[0].Listed, "前提: c=0 は既定で未上場");
            // 分配可能額を現金より大きくし、現金の検査だけを見る（払込資本を全額利益剰余金へ）
            int iPaid = WorldState.IdxCA(0, AccountInfo.Index(Account.E01_PaidInCapital));
            int iRet = WorldState.IdxCA(0, AccountInfo.Index(Account.E02_RetainedEarnings));
            s.Accounts[iRet] += s.Accounts[iPaid];
            s.Accounts[iPaid] = Money.Zero;
            // 現金の半分を設備に置き換え、純資産を保ったまま現金を分配可能額より小さくする
            Money moved = new Money(s.Cash[0].Raw / 2);
            s.Cash[0] -= moved;
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A01_Cash))] -= moved;
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A03_EquipmentCost))] += moved;
            Money cash = s.Cash[0];
            Assert.True(BusinessEconomy.DistributableAmount(s, 0) > cash, "前提: 分配可能額 > 現金");
            var over = new Money(cash.Raw + 1);

            var ctx = NewCtx(s, new DeclareDividend(new EntityId(1), over));
            Tick.T1a_ApplyCommands(ctx);

            Assert.Equal(Money.Zero, ctx.DividendsByCompany[0]);
            Assert.Single(ctx.Rejected);
            Assert.Equal(ReasonCode.InsufficientCash, ctx.Rejected[0].Reason);
            Assert.Equal(0, ctx.Buf.Count);
        }

        [Fact]
        public void UnlistedPlayer_DividendWithinCash_StillPassesThroughUncapped()
        {
            WorldState s = FreshWorld();
            Assert.False(s.CompaniesArr[0].Listed);
            var amount = new Money(1_000_000L);
            Assert.True(amount.Raw <= s.Cash[0].Raw);

            var ctx = NewCtx(s, new DeclareDividend(new EntityId(1), amount));
            Tick.T1a_ApplyCommands(ctx);

            Assert.Equal(amount.Raw, ctx.DividendsByCompany[0].Raw);
            Assert.Empty(ctx.Rejected);
        }
    }
}
