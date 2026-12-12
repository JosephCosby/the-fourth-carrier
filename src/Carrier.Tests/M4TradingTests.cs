using System;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// M4 機構検査 —— (A) ショートスイング（`32` §7）。
    /// **照合方式は「最高売却単価 × 最安購入単価」（価格順）であり FIFO ではない**（§7.3。欠陥 DF-2）。
    /// </summary>
    public class M4ShortSwingTests
    {
        private static readonly TradingParams P = TradingParams.Default;

        [Fact]
        public void A_SpecCounterExample_Forfeits1100()
        {
            var s = M4TradingFixture.Listed();
            EntityId issuer = M4TradingFixture.Id(s, 1);
            Money total = Money.Zero;

            M4TradingFixture.Rec(s, 0, TradeKind.A1, issuer, 100, 100);
            total += TradingShortSwing.Match(s, new TickIndex(0), in P, apply: true);
            M4TradingFixture.Rec(s, 1, TradeKind.A2, issuer, 100, 99);
            total += TradingShortSwing.Match(s, new TickIndex(1), in P, apply: true);
            M4TradingFixture.Rec(s, 2, TradeKind.A2, issuer, 100, 50);
            total += TradingShortSwing.Match(s, new TickIndex(2), in P, apply: true);
            M4TradingFixture.Rec(s, 3, TradeKind.A1, issuer, 100, 60);
            total += TradingShortSwing.Match(s, new TickIndex(3), in P, apply: true);

            Assert.Equal(1_100, total.Raw);
        }

        /// <summary>
        /// **価格順と FIFO を弁別する事例。**
        /// 売 100@100(t0)・売 100@80(t1) ／ 買 100@90(t0)・買 100@70(t1)（すべて `W` 以内）。
        /// - **価格順**（`32` §7.3）: 売 100 × 買 70 → 3,000。売 80 に対しては残る買が 90 のみで `u_s ≤ u_b` → 打ち切り。**合計 3,000。**
        /// - FIFO（`40-02` §3.4 の記述）: 売 100 × 買 90 ＝ 1,000、売 80 × 買 70 ＝ 1,000。**合計 2,000。**
        ///
        /// **∴ 本テストは条文の照合方式そのものを固定する。**
        /// なお没収額が実現差益（2,000）を上回るのは Rule 16(b) の設計どおりであり
        /// （`32` §7.3 が保証するのは「**手元に残る差益が 0**」であって等号ではない）、
        /// **片側性（FR-829）は「差損で現金が増えない」ことを指す。**
        /// </summary>
        [Fact]
        public void A_PriceOrderPairing_NotFifo()
        {
            var s = M4TradingFixture.Listed();
            EntityId issuer = M4TradingFixture.Id(s, 1);
            M4TradingFixture.Rec(s, 0, TradeKind.A1, issuer, 100, 100);
            M4TradingFixture.Rec(s, 1, TradeKind.A1, issuer, 100, 80);
            M4TradingFixture.Rec(s, 0, TradeKind.A2, issuer, 100, 90);
            M4TradingFixture.Rec(s, 1, TradeKind.A2, issuer, 100, 70);

            Money f = TradingShortSwing.Match(s, new TickIndex(1), in P, apply: false);
            Assert.Equal(3_000, f.Raw);      // FIFO なら 2,000 になる
        }

        /// <summary>FR-829 の非対称性: `u_s ≤ u_b` の組は突き合わせない。**損失は補填されない。**</summary>
        [Fact]
        public void A_Asymmetry_LossIsNotCompensated()
        {
            var s = M4TradingFixture.Listed();
            EntityId issuer = M4TradingFixture.Id(s, 1);
            M4TradingFixture.Rec(s, 0, TradeKind.A2, issuer, 100, 200);   // 高く買って
            M4TradingFixture.Rec(s, 1, TradeKind.A1, issuer, 100, 100);   // 安く売る（＝ 損失）
            Money f = TradingShortSwing.Match(s, new TickIndex(1), in P, apply: false);
            Assert.Equal(0, f.Raw);
            Assert.True(f.Raw >= 0, "没収額は常に非負（検査点 V-C8）");
        }

        /// <summary>
        /// **窓の境界を `t` を掃引して固定する**（検査点 V-C7）。
        /// `|t_s − t_b| = W` は突合し、`= W+1` は突合しない。
        /// **単一の `t` では位相依存の欠陥を落とせない**ため 0..40 を掃く。
        /// </summary>
        [Fact]
        public void A_WindowBoundary_W_And_WPlus1_SweptOverT()
        {
            for (int t0 = 0; t0 <= 40; t0++)
            {
                var a = M4TradingFixture.Listed(tick: t0);
                EntityId iss = M4TradingFixture.Id(a, 1);
                M4TradingFixture.Rec(a, t0, TradeKind.A2, iss, 100, 50);
                M4TradingFixture.Rec(a, t0 + P.W, TradeKind.A1, iss, 100, 60);
                Assert.Equal(1_000, TradingShortSwing.Match(a, new TickIndex(t0 + P.W), in P, apply: false).Raw);

                var b = M4TradingFixture.Listed(tick: t0);
                EntityId iss2 = M4TradingFixture.Id(b, 1);
                M4TradingFixture.Rec(b, t0, TradeKind.A2, iss2, 100, 50);
                M4TradingFixture.Rec(b, t0 + P.W + 1, TradeKind.A1, iss2, 100, 60);
                Assert.Equal(0, TradingShortSwing.Match(b, new TickIndex(t0 + P.W + 1), in P, apply: false).Raw);
            }
        }

        /// <summary>**二重没収の防止**: 確定した突合は再突合しない（`32` §7.3）。</summary>
        [Fact]
        public void A_SettledPairs_AreNotRematched()
        {
            var s = M4TradingFixture.Listed();
            EntityId issuer = M4TradingFixture.Id(s, 1);
            M4TradingFixture.Rec(s, 0, TradeKind.A2, issuer, 100, 50);
            M4TradingFixture.Rec(s, 1, TradeKind.A1, issuer, 100, 60);
            Assert.Equal(1_000, TradingShortSwing.Match(s, new TickIndex(1), in P, apply: true).Raw);
            Assert.Equal(0, TradingShortSwing.Match(s, new TickIndex(1), in P, apply: true).Raw);
            Assert.Empty(s.TradeLog);   // 残数量 0 は除去される
        }

        /// <summary>銘柄をまたいで突合しない（`32` §7.3「銘柄 c ごとの取引記録」）。</summary>
        [Fact]
        public void A_DoesNotMatchAcrossIssuers()
        {
            var s = M4TradingFixture.Listed();
            M4TradingFixture.Rec(s, 0, TradeKind.A2, M4TradingFixture.Id(s, 1), 100, 50);
            M4TradingFixture.Rec(s, 1, TradeKind.A1, M4TradingFixture.Id(s, 2), 100, 60);
            Assert.Equal(0, TradingShortSwing.Match(s, new TickIndex(1), in P, apply: false).Raw);
        }

        /// <summary>
        /// **没収は `S7`・`P-17` で記帳される**（`40-02` §3.4 v1.3.3）。
        /// **`A-11` の脚を持たない** —— 持つと没収額がプールへ逆流し (A) の目的が壊れる。
        /// </summary>
        [Fact]
        public void A_Forfeit_IsPostedAsS7_P17_WithoutPoolLeg()
        {
            var s = M4TradingFixture.Listed();
            var buf = new LedgerBuffer();
            EntityId co = M4TradingFixture.Id(s, 0);
            EntityId issuer = M4TradingFixture.Id(s, 1);
            M4TradingFixture.Rec(s, 0, TradeKind.A2, issuer, 100, 50);
            M4TradingFixture.Rec(s, 1, TradeKind.A1, issuer, 100, 60);

            Money f = TradingShortSwing.SettleTick(s, buf, co, new TickIndex(1), in P);
            Assert.Equal(1_000, f.Raw);
            Assert.Equal(1_000, M4TradingFixture.Sum(buf, Account.P17_ShortSwingDisgorgement).Raw);
            Assert.Equal(-1_000, M4TradingFixture.Sum(buf, Account.A01_Cash).Raw);
            Assert.Equal(0, M4TradingFixture.Sum(buf, Account.A11_AiInvestorPoolCash).Raw);
            Assert.Equal(0, M4TradingFixture.TrialBalance(buf).Raw);
            for (int i = 0; i < buf.Count; i++) Assert.Equal(FsCode.S7, buf.At(i).Fs);
        }

        /// <summary>
        /// `32` §7.2 の対象取引は **A1〜A9 の 9 件**（A10 は「該当なし」）。
        /// **A9（M&amp;A に伴う自社株の取得）を落とすと (A) を迂回できる**ため、
        /// 列挙が 9 件であることと A9 が「買い」であることを固定する（欠陥 DF-3）。
        /// </summary>
        [Fact]
        public void A_CoveredTradeKinds_AreNine_IncludingA9()
        {
            var kinds = (TradeKind[])Enum.GetValues(typeof(TradeKind));
            Assert.Equal(TradingShortSwing.CoveredTradeKindCount, kinds.Length);
            Assert.Contains(TradeKind.A9, kinds);
            Assert.True(TradingShortSwing.IsBuy(TradeKind.A9));
            Assert.True(TradingShortSwing.IsBuy(TradeKind.A8));
            Assert.True(TradingShortSwing.IsSell(TradeKind.A5));   // IPO は売り
            Assert.True(TradingShortSwing.IsSell(TradeKind.A6));   // 強制売出しも対象（§7.4）
            foreach (TradeKind k in kinds) Assert.True(TradingShortSwing.IsSell(k) != TradingShortSwing.IsBuy(k));
        }

        /// <summary>`32` §5.6.1 ⑤: 倒産した発行体の未確定レッグは全件破棄する。</summary>
        [Fact]
        public void A_BankruptIssuer_LegsAreDiscarded()
        {
            var s = M4TradingFixture.Listed();
            EntityId dead = M4TradingFixture.Id(s, 1);
            M4TradingFixture.Rec(s, 0, TradeKind.A2, dead, 100, 50);
            M4TradingFixture.Rec(s, 0, TradeKind.A2, M4TradingFixture.Id(s, 2), 100, 50);
            TradingShortSwing.DiscardIssuer(s, dead);
            Assert.Single(s.TradeLog);
            Assert.Equal(M4TradingFixture.Id(s, 2), s.TradeLog[0].Issuer);
        }

        /// <summary>`trade_log` は直近 `W+1` ティック分に保たれる（検査点 V-C9）。</summary>
        [Fact]
        public void A_TradeLog_IsTrimmedToWindow()
        {
            var s = M4TradingFixture.Listed();
            EntityId issuer = M4TradingFixture.Id(s, 1);
            for (int t = 0; t <= 10; t++) M4TradingFixture.Rec(s, t, TradeKind.A2, issuer, 10, 50);
            TradingShortSwing.Trim(s, new TickIndex(10), in P);
            Assert.Equal(P.W + 1, s.TradeLog.Count);
            for (int i = 0; i < s.TradeLog.Count; i++) Assert.True(s.TradeLog[i].Tick.Value >= 10 - P.W);
        }
    }

    /// <summary>
    /// M4 機構検査 —— (D) 基準価格・(D-2) ブラックアウト（`32` §8）。
    /// </summary>
    public class M4BlackoutTests
    {
        private static readonly TradingParams P = TradingParams.Default;
        private static readonly CapitalParams C = CapitalParams.Default;

        /// <summary>
        /// **`#74 blackout_set` の添字は位相である。**
        /// ∴ **同じ `t` の判定は `s.Tick`（＝ 現在時刻）に依存してはならない。**
        ///
        /// > **M1〜M3 ではここが「現在時刻からの相対位置」になっており、
        /// > `t ≡ 0 (mod 20)` では一致してしまうため 3 世代のあいだ誰も落とせなかった。**
        /// > 本テストは `s.Tick` を 0..19、判定対象 `t` を 0..99 で**二重に掃引する。**
        /// </summary>
        [Fact]
        public void Blackout_IndexIsPhase_NotRelativeToNow()
        {
            for (int now = 0; now < 20; now++)
            {
                var s = M4TradingFixture.Listed(tick: now);
                M4TradingFixture.PlaceBlackout(s, te: 25);         // phase 5 → phases 4,5,6
                for (int t = 0; t < 100; t++)
                {
                    int phase = ((t % 20) + 20) % 20;
                    bool expected = phase == 4 || phase == 5 || phase == 6;
                    Assert.Equal(expected, TradingBlackout.IsBlackout(s, new TickIndex(t)));
                }
            }
        }

        /// <summary>
        /// **陽性対照（検出手法そのものの検査）**: 「相対位置で引く」実装は
        /// **`now = 0` では正しい答えを返す。** ∴ 単一ティック検査では区別できない。
        /// 本テストは「区別できない `now` が存在すること」と「掃引すれば区別できること」を示す。
        /// </summary>
        [Fact]
        public void PositiveControl_RelativeIndex_LooksCorrectAtNowZero()
        {
            var s = M4TradingFixture.Listed(tick: 0);
            M4TradingFixture.PlaceBlackout(s, te: 25);

            bool NaiveRelative(WorldState w, int t)
                => w.BlackoutSet[(((t - w.Tick.Value) % 20) + 20) % 20];

            // now = 0: 相対位置と位相が一致するため**全 t で同じ答え**になる（＝ 検出できない）
            for (int t = 0; t < 100; t++)
                Assert.Equal(TradingBlackout.IsBlackout(s, new TickIndex(t)), NaiveRelative(s, t));

            // now ≠ 0: 食い違う t が存在する（＝ 掃引すれば検出できる）
            var s7 = M4TradingFixture.Listed(tick: 7);
            M4TradingFixture.PlaceBlackout(s7, te: 25);
            bool anyDiff = false;
            for (int t = 0; t < 100 && !anyDiff; t++)
                if (TradingBlackout.IsBlackout(s7, new TickIndex(t)) != NaiveRelative(s7, t)) anyDiff = true;
            Assert.True(anyDiff, "相対位置実装は now ≠ 0 で必ず食い違う（掃引が必要な理由）");
        }

        /// <summary>ブラックアウト区間の形 `[t_e−1, t_e+1]`（`L_bo = 3`・奇数・対称）。</summary>
        [Fact]
        public void Blackout_WindowShape_IsSymmetricOddLength()
        {
            var set = TradingBlackout.BuildUnion(new[] { new TickIndex(9) }, P.LBo);
            for (int p = 0; p < 20; p++)
                Assert.Equal(p == 8 || p == 9 || p == 10, set[p]);
            Assert.Throws<ArgumentOutOfRangeException>(() => TradingBlackout.BuildUnion(new[] { new TickIndex(9) }, 4));
        }

        /// <summary>
        /// **禁止対象は資本政策取引のみ**（`32` §8.4 の閉じた列挙）。
        /// **上場 AI 競合株の市場売買は禁止されない**（欠陥 DF-1: `40-02` V-C11 は誤り）。
        /// </summary>
        [Fact]
        public void Blackout_ProhibitedOperations_AreTheClosedList()
        {
            Assert.True(TradingBlackout.IsProhibitedDuringBlackout(CapitalOperation.IssueEquity));
            Assert.True(TradingBlackout.IsProhibitedDuringBlackout(CapitalOperation.Ipo));
            Assert.True(TradingBlackout.IsProhibitedDuringBlackout(CapitalOperation.Buyback));
            Assert.True(TradingBlackout.IsProhibitedDuringBlackout(CapitalOperation.MergerInitiation));
            Assert.True(TradingBlackout.IsProhibitedDuringBlackout(CapitalOperation.AuthorizedCapitalResolution));
            // 32 §8.4「禁止されない操作」
            Assert.False(TradingBlackout.IsProhibitedDuringBlackout(CapitalOperation.MarketTradeAiShares));
            Assert.False(TradingBlackout.IsProhibitedDuringBlackout(CapitalOperation.SecondaryDisposal));
        }

        /// <summary>`BlackoutReason` は `32` §8.4 の事由表と 1 対 1（検査点 V-C10）。</summary>
        [Fact]
        public void VC10_BlackoutReason_HasExactlyFiveMembers()
        {
            Assert.Equal(TradingBlackout.ReasonCount, Enum.GetValues(typeof(BlackoutReason)).Length);
            Assert.Equal(5, TradingBlackout.ReasonCount);
        }

        /// <summary>
        /// `32` §8.5.3 の最悪ケース: 条件付きスロットが全発生しても
        /// 準備ウィンドウ [11,18] に**連続 7 ティック**のフリー区間が残る（`N = 6` に対し余裕 1）。
        /// </summary>
        [Fact]
        public void Blackout_WorstCaseUnion_LeavesSevenFreeTicks()
        {
            var events = new[] { new TickIndex(0), new TickIndex(4), new TickIndex(6),
                                 new TickIndex(9), new TickIndex(19) };
            var union = TradingBlackout.BuildUnion(events, P.LBo);
            Assert.Equal(7, TradingBlackout.LongestFreeRun(union));
            Assert.True(7 >= P.K + C.DAuth, "N = K + D_auth = 6");
        }

        /// <summary>
        /// **陽性対照**: `L_bo = 5` を採ると `10 − L_bo = 5 &lt; N = 6` となり成立しない
        /// （C-CAL 帰結 1。∴ `L_bo = 3` は強制である）。
        /// </summary>
        [Fact]
        public void PositiveControl_LBo5_BreaksFreeRunRequirement()
        {
            var events = new[] { new TickIndex(0), new TickIndex(4), new TickIndex(6),
                                 new TickIndex(9), new TickIndex(19) };
            int free5 = TradingBlackout.LongestFreeRun(TradingBlackout.BuildUnion(events, 5));
            Assert.Equal(5, free5);
            Assert.True(free5 < P.K + C.DAuth, "L_bo = 5 では資本政策が恒常的に不能になる");
        }

        /// <summary>`32` §8.5.6 の静的検査 ④⑤。</summary>
        [Fact]
        public void Blackout_StaticConstraints_Hold()
        {
            Assert.True(TradingBlackout.StaticConstraintsHold(in P, out string d1), d1);
            Assert.True(TradingBlackout.FreeRunRequirementHolds(in P, in C, 6, out string d2), d2);
            var bad = P.WithK(2);
            Assert.False(TradingBlackout.StaticConstraintsHold(in bad, out _));
        }

        /// <summary>(D) の不利側適用（`32` §8.2）: 出す側は `min`、取得側は `max`。</summary>
        [Fact]
        public void D_AdverseBase_UsesMinForIssue_MaxForAcquire()
        {
            var s = M4TradingFixture.Listed();
            // R_t を P̂ より高くする（履歴を高値で埋める）
            M4TradingFixture.FillPriceHist(s, 0, price: 2_000, vol: 0, count: 4);
            Money pHat = new Money(1_000);
            Money issue = TradingReferencePrice.AdverseBase(s, 0, pHat, CapitalSide.Issue, in P);
            Money acquire = TradingReferencePrice.AdverseBase(s, 0, pHat, CapitalSide.Acquire, in P);
            Assert.Equal(1_000, issue.Raw);      // min(R=2000, P=1000)
            Assert.Equal(2_000, acquire.Raw);    // max(R=2000, P=1000)
            Assert.True(acquire.Raw >= issue.Raw, "不利側適用により取得側 ≥ 出す側");
        }

        /// <summary>
        /// `v_min` が**単一ティックによる VWAP 支配**を抑える（`32` §8.1）。
        /// 陽性対照は `M4ExploitTests` 側。
        /// </summary>
        [Fact]
        public void D_VMin_BoundsSingleTickWeight()
        {
            // S = 1,000,000 ⇒ v_min = 0.10% = 1,000 株。出来高 2,000 株のティックの重みは
            //   2000 / (2000 + (K−1)·1000) = 40%
            long share = TradingReferencePrice.SingleTickWeightShareBps(vs: 2_000, sharesOutstanding: 1_000_000, p: in P);
            Assert.Equal(4_000, share);
            // 出来高が大きくても 1 ティックの重みは 1 に**漸近するだけ**であり、
            // 他の K−1 ティックの重み（v_min）が構造的に残る。
            long big = TradingReferencePrice.SingleTickWeightShareBps(vs: 1_000_000, sharesOutstanding: 1_000_000, p: in P);
            Assert.True(big > 9_000 && big <= 10_000);
        }
    }
}
