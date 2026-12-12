using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// **M4 資本政策取引をティックパイプライン（`T0`〜`T18`）越しに動かす検査。**
    ///
    /// 単体検査は `Quote*`／`Apply*` を直接呼ぶが、**段の配置の誤りはそこでは落ちない。**
    /// - `T13` の (A) 確定が `T15` より後にあれば、没収が当ティックの残高に反映されない。
    /// - 取得量上限の窓を空ける位置を誤れば、**`t` を跨いだときだけ**上限が緩む。
    /// - `A-11` の脚の欠落は `T15` の集計を通って初めてプール残高に現れる。
    ///
    /// **会計的に整合した世界（`M2Fixture`）の上で回し、全ティックで恒等式と常設検査を確認する。**
    /// </summary>
    public class M4PipelineTests
    {
        private static readonly CapitalParams CP = CapitalParams.Default;

        /// <summary>M2 の整合した世界に、上場済みの株式市場状態を載せる。</summary>
        private static WorldState ListedWorld(long seed = 4)
        {
            var s = M2Fixture.Create(seed);
            s.S[0] = 1_000_000;
            s.FriendlyShares[0] = 400_000;
            s.ListedSince = new TickIndex(0);
            s.PHat[0] = new Money(1_000);
            Company c = s.CompaniesArr[0];
            c.Listed = true;
            s.CompaniesArr[0] = c;
            M4TradingFixture.FillPriceHist(s, 0, 1_000, 0, 4);
            return s;
        }

        private static EntityId Player => new EntityId(1);

        /// <summary>発行承認枠の付議（C-13）→ `D_auth` 後に増資（C-09）が通る、をパイプラインで。</summary>
        [Fact]
        public void Pipeline_ProposeThenIssue_AfterLeadTime()
        {
            var s = ListedWorld();
            long s0 = s.S[0];

            var r1 = M2Fixture.Step(s, new ProposeAuthorizedCapital(Player, 50_000));
            Assert.True(r1.Verify.Ok, r1.Verify.ToString());
            Assert.Equal(50_000, r1.Next.AuthRemaining);

            // 発効前は 1 株も出ない
            var r2 = M2Fixture.Step(r1.Next, new IssueEquity(Player, 10_000));
            Assert.True(r2.Verify.Ok, r2.Verify.ToString());
            Assert.Equal(s0, r2.Next.S[0]);

            // 付議 + D_auth で発効する
            var r3 = M2Fixture.Step(r2.Next, new IssueEquity(Player, 10_000));
            Assert.True(r3.Verify.Ok, r3.Verify.ToString());
            Assert.Equal(s0 + 10_000, r3.Next.S[0]);
            Assert.Equal(40_000, r3.Next.AuthRemaining);
            Assert.Equal(400_000, r3.Next.FriendlyShares[0]);   // F^s は不変（希薄化）

            // **払込はプールから出る（`F3` の `A-11` 脚）。**
            // プール残高そのものは T13 の定期補充（`Pool/200`）に支配されるため、
            // **残高の増減ではなく当ティックの `F3` の脚で見る**（＝ 経路を直接測る）。
            Money poolLeg = Money.Zero, companyCash = Money.Zero;
            for (int i = 0; i < r3.Next.FsLedgerTick.Count; i++)
            {
                JournalEntry e = r3.Next.FsLedgerTick[i];
                if (e.Fs != FsCode.F3) continue;
                if (e.Account == Account.A11_AiInvestorPoolCash) poolLeg += e.Amount;
                else if (e.Account == Account.A01_Cash) companyCash += e.Amount;
            }
            Assert.True(companyCash.Raw > 0, "会社の現金が増えていない");
            Assert.Equal(-companyCash.Raw, poolLeg.Raw);        // 同額・逆符号（プールの有限性）
        }

        /// <summary>自社株買い（C-10）が即時消却され、プールへ現金が渡ることをパイプラインで。</summary>
        [Fact]
        public void Pipeline_Buyback_CancelsShares_AndPaysThePool()
        {
            var s = ListedWorld();
            long s0 = s.S[0];
            Money pool0 = s.Pool;

            var r = M2Fixture.Step(s, new BuybackShares(Player, 10_000));
            Assert.True(r.Verify.Ok, r.Verify.ToString());
            Assert.Equal(s0 - 10_000, r.Next.S[0]);
            Assert.True(r.Next.Pool > pool0, "自社株買いの支払はプールへ入る（S5 の A-11 脚）");
            Assert.True(CapitalActions.FloatRatioOk(r.Next.S[0], r.Next.FriendlyShares[0], in CP));
        }

        /// <summary>
        /// **裏技（往復）をパイプライン越しに実行し、(A) の没収が `T15` の残高に載ることを見る。**
        /// 高値で増資 → 次ティックに安値で自社株買い → `P-17` が立ち、現金が減る。
        /// </summary>
        [Fact]
        public void Pipeline_RoundTripWithinW_IsDisgorgedAndPostedToP17()
        {
            var s = ListedWorld();
            s.PHat[0] = new Money(4_000);
            M4TradingFixture.FillPriceHist(s, 0, 4_000, 0, 4);

            var r1 = M2Fixture.Step(s, new ProposeAuthorizedCapital(Player, 50_000));
            var r2 = M2Fixture.Step(r1.Next);
            var w = r2.Next;
            w.PHat[0] = new Money(4_000);
            M4TradingFixture.FillPriceHist(w, 0, 4_000, 0, 4);

            var r3 = M2Fixture.Step(w, new IssueEquity(Player, 20_000));    // 高値で売る
            Assert.True(r3.Verify.Ok, r3.Verify.ToString());
            var w2 = r3.Next;
            w2.PHat[0] = new Money(1_000);                                   // 水準が下がる
            M4TradingFixture.FillPriceHist(w2, 0, 1_000, 0, 4);

            var r4 = M2Fixture.Step(w2, new BuybackShares(Player, 20_000));  // 安値で買い戻す
            Assert.True(r4.Verify.Ok, r4.Verify.ToString());

            int iP17 = AccountInfo.Index(Account.P17_ShortSwingDisgorgement);
            Money forfeit = Money.Zero;
            for (int i = 0; i < r4.Next.FsLedgerTick.Count; i++)
            {
                JournalEntry e = r4.Next.FsLedgerTick[i];
                if (e.Account == Account.P17_ShortSwingDisgorgement)
                {
                    forfeit += e.Amount;
                    Assert.Equal(FsCode.S7, e.Fs);      // **S11 ではない**（プールへ逆流させない）
                }
            }
            Assert.True(forfeit.Raw > 0, "W 以内の往復差益が没収されていない");
            // 没収額はプールへ入らない（S7 は A-11 の脚を持たない）
            for (int i = 0; i < r4.Next.FsLedgerTick.Count; i++)
                Assert.False(r4.Next.FsLedgerTick[i].Account == Account.A11_AiInvestorPoolCash
                             && r4.Next.FsLedgerTick[i].Fs == FsCode.S7);
        }

        /// <summary>
        /// **25 ティック連続で上限いっぱいの自社株買いを試み、全ティックで恒等式と常設検査を通す。**
        /// 取得量上限の窓・`trade_log` の切り詰め・`φ` ガードはいずれも `t` に依存して壊れるため、
        /// **掃引して初めて意味のある検査になる。**
        /// </summary>
        [Fact]
        public void Pipeline_25TickSweep_AllInvariantsHoldEveryTick()
        {
            var s = ListedWorld(seed: 11);
            long totalBought = 0;
            for (int t = 0; t < 25; t++)
            {
                long before = s.S[0];
                var r = M2Fixture.Step(s, new BuybackShares(Player, 1_000_000));
                Assert.True(r.Verify.Ok, $"t={t}: " + r.Verify);
                totalBought += before - r.Next.S[0];

                // 窓の合計は常に上限以下（`S_t` は執行時点の値。窓内の消却分を戻して測る）
                long used = CapitalActions.BuybackRecentSum(r.Next, in CP);
                Assert.True(used <= CapitalActions.BuybackCapShares(r.Next.S[0] + used, in CP), $"t={t}");
                // 流通比率は常に 35% 以上（定理 2）
                Assert.True(CapitalActions.FloatRatioOk(r.Next.S[0], r.Next.FriendlyShares[0], in CP), $"t={t}");
                s = r.Next;
            }
            Assert.True(totalBought > 0, "対照実験として実際に買い戻せていること");
            // 25 ティックで 0.02·S/4 ティック ＝ 0.5%/ティックのレートを大きく超えていないこと
            Assert.True(totalBought < 1_000_000 * 20 / 100, $"25 ティックで {totalBought} 株（レート律速が効いていない）");
        }

        /// <summary>
        /// **AI 競合を対象とした資本政策コマンドがティックを落とさない**（`32` §5.7・FR-606）。
        ///
        /// `#50`〜`#52`・`#56` は**会社次元を持たないスカラ**であるため、会社を検査しないと
        /// 「プレイヤーが上場済み・枠が発効中」という全体状態のまま AI 競合向けの増資が受理され、
        /// **`S_j = 0` の会社で価格インパクト評価が例外を投げて `T1` ごとティックが落ちる。**
        /// **`T0`／`T1` に例外の捕捉は無い**ため、これはクラッシュに直結する。
        /// </summary>
        [Fact]
        public void Pipeline_CapitalCommandsForAiCompany_AreRejectedWithoutCrashing()
        {
            var s = ListedWorld(seed: 31);
            var r0 = M2Fixture.Step(s, new ProposeAuthorizedCapital(Player, 50_000));
            var r1 = M2Fixture.Step(r0.Next);
            var w = r1.Next;                                   // 枠が発効している状態
            Assert.Equal(AuthState.Effective, CapitalAuthorization.StateAt(w, w.Tick, in CP));

            for (int c = 1; c < Dim.Companies; c++)
            {
                var ai = new EntityId(c + 1);
                long playerBefore = w.S[0];
                long aiBefore = w.S[c];
                long frameBefore = w.AuthRemaining;
                // **例外を投げずに拒否されること**が本検査の主眼（T0／T1 に捕捉は無い）
                var r = M2Fixture.Step(w, new IssueEquity(ai, 10_000), new BuybackShares(ai, 10_000));
                Assert.True(r.Verify.Ok, r.Verify.ToString());
                Assert.Equal(playerBefore, r.Next.S[0]);       // プレイヤーの株式数は動かない
                Assert.Equal(aiBefore, r.Next.S[c]);           // AI 競合の S_j は不変（補題 1 の前提）
                Assert.Equal(frameBefore, r.Next.AuthRemaining); // 枠も消費されない
            }
        }

        /// <summary>ブラックアウト中は資本政策コマンドがパイプラインでも通らない。`t` を掃引する。</summary>
        [Fact]
        public void Pipeline_BlackoutRejectsCapitalCommands_SweptOverT()
        {
            for (int te = 0; te < 20; te += 3)
            {
                var s = ListedWorld(seed: 20 + te);
                M4TradingFixture.PlaceBlackout(s, te);
                s.Tick = new TickIndex(te);
                s.Phase = new Phase(te % 20);
                long s0 = s.S[0];

                var r = M2Fixture.Step(s, new BuybackShares(Player, 10_000));
                Assert.True(r.Verify.Ok, r.Verify.ToString());
                Assert.Equal(s0, r.Next.S[0]);      // ブラックアウト中は 1 株も動かない
            }
        }
    }
}
