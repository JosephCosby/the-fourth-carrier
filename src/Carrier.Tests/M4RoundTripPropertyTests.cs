using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// **`32` §9.5.4 の 4 次元プロパティテスト**（FR-871 の受入基準・引き渡し #19）。
    ///
    /// | 軸 | 内容 | 走査範囲 |
    /// |---|---|---|
    /// | ① | 増資量 `m` | `[0, g_max·S] = [0, 0.07·S]` を 20 分割 |
    /// | ② | 買戻量 `n` | `[0, 0.02·S]`（4 ティック上限）を 10 分割 |
    /// | ③ | **2 脚の間の外生的な価格変化率** | `± ( e^{3σ_ε·√H} − 1 )`（**その走査点の `H` に連動**） |
    /// | ④ | 脚間隔 `H` | `[1, 40]` ティックを全走査 |
    ///
    /// **③ は「外生的」＝ ファンダメンタル由来の変動のみ**であり、
    /// **プレイヤー自身の発注によるインパクトに起因する変動を含まない**（FR-871 の定義）。
    /// ∴ ハーネスは **`P̂` を直接設定し、`A` によるインパクトは通常どおり計算させる**
    /// （`32` §9.5.4 の実装指定そのもの）。
    ///
    /// | 領域 | 判定 | 本ファイル |
    /// |---|---|---|
    /// | ③ = 0 | 往復後の（現金, 友好保有比率）の組が往復前より**改善しない** | `Axis3Zero_*` |
    /// | ④ ≤ W かつ ③ ≠ 0 | 差益が**全額没収**される | `WithinW_*` |
    /// | ④ &gt; W | 利得が §13.2 の定量化上限**以下** | **未実装。§13.2 の数値待ち**（判定記録 67 §4 DF-14） |
    /// </summary>
    public class M4RoundTripPropertyTests
    {
        private static readonly TradingParams TP = TradingParams.Default;
        private static readonly CapitalParams CP = CapitalParams.Default;

        private const long S0 = 1_000_000;
        private const long F0 = 400_000;
        private const long BasePrice = 4_000;

        /// <summary>
        /// 軸 ③ の走査幅 `e^{3σ_ε√H} − 1` を bps で返す。
        /// **`H` に連動させる** —— `W` に係留した固定幅では第 3 層が支配する領域を体系的に過小評価する
        /// （`32` §9.5.4 の理由づけ）。
        /// </summary>
        // H 期の乱数の動きの上側 3σ（3σ_ε·√H。株価は P̂ = V̂^pub·e^m で m が ε の足し上げ・stock-market.md §3.3）。√ は試験の側だけで使う
        private static Fx ShockLog(int h)
            => PriceMath.Ratio((long)Math.Round(3.0 * PriceParams.SigmaEpsNum * Math.Sqrt(h)), PriceParams.SigmaEpsDen);

        private static long ShockBps(int h)
        {
            Fx x = ShockLog(h);   // 3σ_ε·√H
            Fx em1OverX = PriceMath.ExpM1OverX(x);                                   // (e^x − 1)/x
            Fx em1 = Fx.Mul(x, em1OverX, Rounding.Nearest);                          // e^x − 1
            return (long)DivRound.Div((Int128)em1.Raw * 10_000, (Int128)Fx.OneRaw, Rounding.Nearest);
        }

        /// <summary>
        /// 1 走査点。増資 `m`（`t = D_auth`）→ 外生ショック → 自社株買い `n`（`t = D_auth + H`）。
        /// 返すのは（会社の正味現金増減, 没収額, 往復後の `S`）。
        /// </summary>
        private readonly struct Sweep
        {
            public readonly Money Net; public readonly Money Forfeit; public readonly long SharesAfter;
            public readonly long MExec; public readonly long NExec; public readonly long SellUnit; public readonly long BuyUnit;
            public Sweep(Money net, Money forfeit, long sharesAfter, long mExec, long nExec, long sellUnit, long buyUnit)
            { Net = net; Forfeit = forfeit; SharesAfter = sharesAfter; MExec = mExec; NExec = nExec; SellUnit = sellUnit; BuyUnit = buyUnit; }

            /// <summary>
            /// **`W` 以内の反対売買から実現した差益**（`32` §7.3 が「全額が没収される」と保証する量）。
            /// 突き合わされる数量は 2 脚の小さい方であり、単価差が正のときにのみ差益になる（FR-829）。
            /// </summary>
            public long RealizedRoundTripGain
            {
                get
                {
                    long q = MExec < NExec ? MExec : NExec;
                    long spread = SellUnit - BuyUnit;
                    return (q > 0 && spread > 0) ? q * spread : 0;
                }
            }
        }

        private static Sweep Point(long m, long n, int h, long shockBps)
        {
            var s = M4TradingFixture.Listed();
            s.S[0] = S0;
            s.FriendlyShares[0] = F0;
            var buf = new LedgerBuffer();
            EntityId co = M4TradingFixture.Id(s, 0);
            M4TradingFixture.GrantAuth(s, CapitalAuthorization.MaxResolutionShares(S0, in CP),
                                       new TickIndex(0), in CP);

            s.PHat[0] = new Money(BasePrice);
            M4TradingFixture.FillPriceHist(s, 0, BasePrice, 0, TP.K);
            long mExec = 0, sellUnit = 0;
            if (m > 0)
            {
                var iq = CapitalActions.QuoteIssue(s, 0, m, new TickIndex(CP.DAuth), s.PHat[0],
                                                   in TP, in CP, CapitalActions.ConvexWalk);
                if (iq.Reason == CapitalRejectReason.None)
                {
                    CapitalActions.ApplyIssue(s, buf, 0, in iq, new TickIndex(CP.DAuth));
                    mExec = iq.Shares;
                    sellUnit = TradingShortSwing.NetUnitPrice(iq.Rcv, iq.Shares, isSell: true).Raw;
                }
            }

            // 軸 ③: **`P̂` を直接設定する**（外生的な水準変化。自己インパクトは含めない）
            long shocked = (long)DivRound.Div((Int128)BasePrice * (10_000 + shockBps), (Int128)10_000, Rounding.Floor);
            if (shocked < 1) shocked = 1;
            s.PHat[0] = new Money(shocked);
            M4TradingFixture.FillPriceHist(s, 0, shocked, 0, TP.K);

            int t2 = CP.DAuth + h;
            long nExec = 0, buyUnit = 0;
            if (n > 0)
            {
                var bq = CapitalActions.QuoteBuyback(s, 0, n, new TickIndex(t2), s.PHat[0],
                                                     in TP, in CP, CapitalActions.ConvexWalk);
                if (bq.Reason == CapitalRejectReason.None)
                {
                    CapitalActions.ApplyBuyback(s, buf, 0, in bq, new TickIndex(t2), in CP);
                    nExec = bq.Shares;
                    buyUnit = TradingShortSwing.NetUnitPrice(bq.Pay, bq.Shares, isSell: false).Raw;
                }
            }

            Money forfeit = TradingShortSwing.SettleTick(s, buf, co, new TickIndex(t2), in TP);
            return new Sweep(M4TradingFixture.CompanyCashDelta(buf, co), forfeit, s.S[0],
                             mExec, nExec, sellUnit, buyUnit);
        }

        /// <summary>
        /// **領域 ③ = 0**: 2 脚の間で株価水準が変化していなければ、往復後の
        /// **（現金, 友好保有比率）の組は往復前より改善しない**（`32` §9.5.4 の判定表・第 1 層）。
        ///
        /// 「組が改善する」＝ **両座標とも悪化せず、少なくとも一方が厳密に良くなる**（パレート改善）。
        /// `f = F^s/S` は `F^s` 不変ゆえ `S` のみに依存し、`m − n &lt; 0` のとき改善する。
        ///
        /// 走査点数 ＝ 21（`m`）× 11（`n`）× 40（`H`）＝ **9,240**。
        /// </summary>
        [Fact]
        public void Axis3Zero_RoundTripDoesNotParetoImprove_FullSweep()
        {
            long mMax = CapitalAuthorization.MaxResolutionShares(S0, in CP);   // 0.07·S
            long nMax = CapitalActions.BuybackCapShares(S0, in CP);            // 0.02·S
            int points = 0;
            for (int i = 0; i <= 20; i++)
            {
                long m = mMax * i / 20;
                for (int j = 0; j <= 10; j++)
                {
                    long n = nMax * j / 10;
                    for (int h = 1; h <= 40; h++)
                    {
                        var p = Point(m, n, h, shockBps: 0);
                        points++;
                        long deltaS = p.SharesAfter - S0;                       // ＝ 実行された m − n
                        bool cashBetter = p.Net.Raw > 0;
                        bool cashNotWorse = p.Net.Raw >= 0;
                        bool fBetter = deltaS < 0;                              // S が減れば f は上がる
                        bool fNotWorse = deltaS <= 0;
                        Assert.False((cashBetter && fNotWorse) || (cashNotWorse && fBetter),
                            $"m={m} n={n} H={h}: 往復が（現金 {p.Net.Raw}, ΔS {deltaS}）で改善した");
                        Assert.Equal(0, p.Forfeit.Raw);                         // 差益が無いので没収も無い
                    }
                }
            }
            Assert.Equal(21 * 11 * 40, points);
        }

        /// <summary>
        /// **領域 ④ ≤ W かつ ③ ≠ 0**: 差益は**全額没収**される（`32` §9.5.2 第 2 層）。
        ///
        /// ### 判定の形［重要］
        /// 「往復後の現金 ≤ 0」ではない —— **`m &gt; n` の走査点では増資が純粋な資金調達として
        /// 現金を増やすのが正常**であり、それは往復差益ではない。
        /// **条文が保証するのは「`W` 以内の反対売買から<u>実現した差益</u>が全額没収される」ことである。**
        /// ∴ 判定は **`没収額 ≥ min(m, n) × (u_s − u_b)^+`** —— これが §7.3 の保証そのものである。
        ///
        /// - ③ &lt; 0（脚の間で下落）: 高く売って安く買い戻す ＝ 差益 → **全額没収。**
        /// - ③ &gt; 0（脚の間で上昇）: 安く売って高く買い戻す ＝ 差損 → **補填されない**（FR-829）。
        /// - 片脚のみ（`m = 0` または `n = 0`）: 反対売買が無いので**没収も無い。**
        ///
        /// 走査点数 ＝ 21 × 11 × 3（`H`）× 2（③ の符号）＝ **1,386**。
        /// </summary>
        [Fact]
        public void WithinW_RealizedRoundTripGainIsFullyDisgorged_FullSweep()
        {
            long mMax = CapitalAuthorization.MaxResolutionShares(S0, in CP);
            long nMax = CapitalActions.BuybackCapShares(S0, in CP);
            int points = 0, gainful = 0;
            for (int i = 0; i <= 20; i++)
            {
                long m = mMax * i / 20;
                for (int j = 0; j <= 10; j++)
                {
                    long n = nMax * j / 10;
                    for (int h = 1; h <= TP.W; h++)
                    {
                        long shock = ShockBps(h);
                        foreach (long sgn in new long[] { -1, +1 })
                        {
                            var p = Point(m, n, h, shockBps: sgn * shock);
                            points++;
                            long realized = p.RealizedRoundTripGain;
                            if (realized > 0) gainful++;
                            // ① 実現差益は全額（以上）没収される
                            Assert.True(p.Forfeit.Raw >= realized,
                                $"m={m} n={n} H={h} shock={sgn * shock}bps: "
                              + $"没収 {p.Forfeit.Raw} < 実現差益 {realized}");
                            // ② 片脚のみ・差損では没収しない（FR-829 の片側性）
                            if (p.MExec == 0 || p.NExec == 0) Assert.Equal(0, p.Forfeit.Raw);
                            Assert.True(p.Forfeit.Raw >= 0);
                        }
                    }
                }
            }
            Assert.Equal(21 * 11 * 3 * 2, points);
            // 値動きが実在の幅（3σ_ε√H）だと W 以内でも差益の出る点がある。それが全部没収されることを ① で見た（空振りでない）
            Assert.True(gainful > 0, "差益の出る点が無い（没収の経路を通っていない）");
        }

        /// <summary>
        /// **(A) の没収経路を範囲の外まで走らせる走査**。
        ///
        /// ③ を **FR-871 の走査範囲の外側**（±50%）まで広げる。
        /// これは仕様の受入基準ではなく、**「差益が実在する局面で没収が実際に全額を取る」ことの確認**である。
        /// **±50% は 1 期の乱数（±3σ_ε ≈ ±29%）を超え本来 1 ティックでは起こらない**が、
        /// **機構が「起きたときに効く」ことは独立に確かめておく必要がある。**
        /// </summary>
        [Fact]
        public void WithinW_ForfeitureTakesTheWholeGain_WhenAGainActuallyExists()
        {
            long mMax = CapitalAuthorization.MaxResolutionShares(S0, in CP);
            long nMax = CapitalActions.BuybackCapShares(S0, in CP);
            int gainful = 0;
            for (int i = 1; i <= 20; i += 2)
            {
                long m = mMax * i / 20;
                for (int j = 1; j <= 10; j += 2)
                {
                    long n = nMax * j / 10;
                    for (int h = 1; h <= TP.W; h++)
                        foreach (long shock in new long[] { -5_000, -2_000, +5_000 })
                        {
                            var p = Point(m, n, h, shock);
                            long realized = p.RealizedRoundTripGain;
                            if (realized > 0) gainful++;
                            Assert.True(p.Forfeit.Raw >= realized,
                                $"m={m} n={n} H={h} shock={shock}bps: 没収 {p.Forfeit.Raw} < 実現差益 {realized}");
                        }
                }
            }
            Assert.True(gainful > 0, "差益が実在する走査点があること（没収経路が実際に通っていること）");
        }

        /// <summary>
        /// **DF-12 の丸め方向が「差益の無い往復」で幻の没収を作らないこと。**
        ///
        /// 売り単価を切り上げ・買い単価を切り捨てる規約は、**1 株あたりのスプレッドが 1 CU 未満**の
        /// 低価格帯では `u_s > u_b` を人為的に作りうる。`P̂ = 4,000` では片道スプレッド ≈ 96 CU/株
        /// なので届かないが、**低価格帯を明示的に掃いて確認する。**
        /// </summary>
        [Fact]
        public void Df12_RoundingDirection_DoesNotFabricateForfeitAtLowPriceScale()
        {
            int executed = 0;
            foreach (long price in new long[] { 3, 7, 12, 30, 97, 250 })
                for (long qty = 997; qty <= 1_003; qty++)
                {
                    var s = M4TradingFixture.Listed();
                    var buf = new LedgerBuffer();
                    EntityId co = M4TradingFixture.Id(s, 0);
                    M4TradingFixture.GrantAuth(s, 70_000, new TickIndex(0), in CP);
                    s.PHat[0] = new Money(price);
                    M4TradingFixture.FillPriceHist(s, 0, price, 0, TP.K);

                    var iq = CapitalActions.QuoteIssue(s, 0, qty, new TickIndex(CP.DAuth), s.PHat[0],
                                                       in TP, in CP, CapitalActions.ConvexWalk);
                    if (iq.Reason != CapitalRejectReason.None) continue;
                    CapitalActions.ApplyIssue(s, buf, 0, in iq, new TickIndex(CP.DAuth));
                    var bq = CapitalActions.QuoteBuyback(s, 0, qty, new TickIndex(CP.DAuth + 1), s.PHat[0],
                                                         in TP, in CP, CapitalActions.ConvexWalk);
                    if (bq.Reason != CapitalRejectReason.None) continue;
                    CapitalActions.ApplyBuyback(s, buf, 0, in bq, new TickIndex(CP.DAuth + 1), in CP);

                    Money forfeit = TradingShortSwing.SettleTick(s, buf, co, new TickIndex(CP.DAuth + 1), in TP);
                    Money net = M4TradingFixture.CompanyCashDelta(buf, co);
                    // 価格不変の往復は損失であり（第 1 層）、没収は 0 でなければならない
                    Assert.True(net.Raw <= 0, $"price={price} qty={qty}: 正味 {net.Raw} > 0");
                    Assert.Equal(0, forfeit.Raw);
                    executed++;
                }
            // **空振りで緑にならないこと**（両脚が実際に約定した走査点が存在すること）
            Assert.True(executed > 0, "低価格帯で 1 点も約定しておらず、検査が空振りしている");
        }

        /// <summary>
        /// **AI 競合を対象とした資本政策は受理されない**（`32` §5.7・FR-606）。
        ///
        /// **`#50`〜`#52`・`#56` は会社次元を持たないスカラ**であるため、
        /// 会社を検査しないと「プレイヤーが上場済み・枠が発効中」という全体状態のまま
        /// AI 競合向けの増資が受理され、**`S_j = 0` の会社で価格インパクト評価が例外を投げてティックが落ちる。**
        /// **陽性対照**として、ガードを迂回した経路が実際に例外になることを示す。
        /// </summary>
        [Fact]
        public void AiCompany_CapitalActions_AreRejected_NotThrown()
        {
            var s = M4TradingFixture.Listed();
            M4TradingFixture.GrantAuth(s, 70_000, new TickIndex(0), in CP);
            for (int c = 1; c < Dim.Companies; c++)
            {
                var iq = CapitalActions.QuoteIssue(s, c, 1_000, new TickIndex(CP.DAuth), new Money(1_000),
                                                   in TP, in CP, CapitalActions.ConvexWalk);
                Assert.Equal(CapitalRejectReason.NotPlayerCompany, iq.Reason);
                var bq = CapitalActions.QuoteBuyback(s, c, 1_000, new TickIndex(CP.DAuth), new Money(1_000),
                                                     in TP, in CP, CapitalActions.ConvexWalk);
                Assert.Equal(CapitalRejectReason.NotPlayerCompany, bq.Reason);
                Assert.Equal(AuthRejectReason.NotPlayerCompany,
                    CapitalAuthorization.CanPropose(s, c, 1_000, new TickIndex(0), in CP));
            }

            // **IPO も同じ規律で閉じる。** `Decide` は `IpoPublicInputs.S` を読むため
            // `s.S[j] = 0` でも止まらず、`Apply` が上場 AI 競合の `S_j` を動かしてしまう。
            var u = M4TradingFixture.Unlisted();
            var buf = new LedgerBuffer();
            var x = M4TradingFixture.IpoInputs();
            var d = IpoExecution.Decide(u, 1, in x, new TickIndex(0), new Money(2_000),
                                        new Money(1_000_000_000), true, Money.Zero,
                                        in CP, in IpoParams.Default);
            Assert.True(d.Ok, "判定そのものは通る（∴ Apply 側で閉じる必要がある）");
            Assert.False(IpoExecution.Apply(u, buf, 1, in x, in d, new TickIndex(0), new Money(2_000), new EventBuffer()));
            Assert.Equal(0, u.S[1]);                       // AI 競合の S_j は動かない
            Assert.False(u.ListedSince.HasValue);
            Assert.Equal(0, buf.Count);
            // プレイヤーなら通る（対照）
            Assert.True(IpoExecution.Apply(u, buf, 0, in x, in d, new TickIndex(0), new Money(2_000), new EventBuffer()));

            // 陽性対照: ガードが無ければ `S_j = 0` の会社で価格インパクトが例外になる
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                CapitalActions.ConvexWalk(new Money(1_000), s.S[3], 0, 1_000));
        }
    }
}
