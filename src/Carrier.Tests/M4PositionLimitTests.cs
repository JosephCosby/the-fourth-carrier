using System;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// **建玉上限**（`docs/core/stock-market.md` §5.1・FR-832）。
    ///
    /// ```
    /// (i)  株式保有総額（自社株を除く。時価評価） ≤ X · 総資産 ,  X = 3%
    /// (ii) 発行体別: 保有株数 ≤ θ_max · S_j ,                   θ_max = 25%
    /// ```
    ///
    /// **執行の形が要件である** —— 上限超過は**部分約定ではなく全量拒否**。
    /// **プール（§5.3）と真逆の semantics** であり、隣接する 2 機構を取り違えやすい。
    /// 本ファイルはその取り違えを狙って検査する。
    /// </summary>
    [Collection("M2")]
    public class M4PositionLimitTests
    {
        private static Money[] FlatPrices(long unit)
        {
            var p = new Money[Dim.Companies];
            for (int i = 0; i < Dim.Companies; i++) p[i] = new Money(unit);
            return p;
        }

        // ══ (ii) 発行体別上限 ═══════════════════════════════════════════════

        /// <summary>
        /// **全量拒否**（§5.1）: 上限ちょうどは受理・1 株超過は**全量**拒否。
        /// 併せて `MaxSharesByIssuerCap`（FR-823 の発注前表示）が
        /// **受理される最大数量とちょうど一致する**ことを見る ——
        /// 一致していなければ「拒否されるが最大値も分からない」という罰則的な UI になる。
        /// </summary>
        [Fact]
        public void IssuerCap_WholeOrderRejection_AndMaxQtyMatchesLargestAccepted()
        {
            WorldState s = M4PoolFixture.Create();
            Money[] price = FlatPrices(10_000);
            const int issuer = 3;
            s.Hold[issuer] = 0;
            long S = s.S[issuer];
            long cap = PoolPositionLimits.IssuerCapShares(S);
            Assert.Equal(S * 25 / 100, cap);

            // 上限ちょうど → 受理
            Assert.Equal(PositionLimitVerdict.Ok,
                PoolPositionLimits.CheckBuyOrder(s, 0, issuer, cap, price, new Money(-1)));
            // 1 株超過 → 全量拒否（「cap まで部分約定」ではない）
            Assert.Equal(PositionLimitVerdict.ExceedsIssuerCap,
                PoolPositionLimits.CheckBuyOrder(s, 0, issuer, cap + 1, price, new Money(-1)));

            // 発注前表示が受理最大値と一致する
            long shown = PoolPositionLimits.MaxSharesByIssuerCap(S, s.Hold[issuer]);
            Assert.Equal(cap, shown);
            Assert.Equal(PositionLimitVerdict.Ok,
                PoolPositionLimits.CheckBuyOrder(s, 0, issuer, shown, price, new Money(-1)));
            Assert.NotEqual(PositionLimitVerdict.Ok,
                PoolPositionLimits.CheckBuyOrder(s, 0, issuer, shown + 1, price, new Money(-1)));

            // 既に保有がある局面でも残枠がちょうど出る
            s.Hold[issuer] = cap / 3;
            Assert.Equal(cap - cap / 3, PoolPositionLimits.MaxSharesByIssuerCap(S, s.Hold[issuer]));
        }

        /// <summary>
        /// ★**陽性対照**★ **部分約定を認めると「残余数量の二分探索」の動機が生じる**（§5.1 の忌避理由）。
        ///
        /// **同一テスト内で 2 通りを測る** ——
        /// (a) 部分約定版: 未知の上限を**二分探索で `O(log n)` 回の試行**で特定できる、
        /// (b) 全量拒否版: 試行から得られる情報は「超えたか否か」だけであり、
        ///     **発注前表示（`MaxSharesByIssuerCap`）が公開されているため探索する意味が無い。**
        /// </summary>
        [Fact]
        public void PositiveControl_PartialFill_EnablesBinarySearchForResidualCapacity()
        {
            const long S = 1_000_000;
            long trueCap = PoolPositionLimits.IssuerCapShares(S);

            // (a) 部分約定版 —— 「約定した数量」が上限そのものを漏らす
            long PartialFill(long q) => q <= trueCap ? q : trueCap;
            int probesPartial = 0;
            long lo = 0, hi = S;
            while (lo < hi)
            {
                long mid = lo + (hi - lo + 1) / 2;
                probesPartial++;
                if (PartialFill(mid) == mid) lo = mid; else hi = mid - 1;
            }
            Assert.Equal(trueCap, lo);
            Assert.True(probesPartial <= 20, $"二分探索が {probesPartial} 回 —— O(log n) で当たっている");

            // (b) 全量拒否版 —— 探索は不要（上限が発注前に公開されている。FR-823）
            long published = PoolPositionLimits.MaxSharesByIssuerCap(S, 0);
            Assert.Equal(trueCap, published);
            // 1 回の問い合わせで確定する ＝ 探索という行為に利得が無い
            Assert.Equal(PositionLimitVerdict.Ok,
                PoolPositionLimits.Check(S, published, new Money(long.MaxValue / 4), Money.Zero));
            Assert.Equal(PositionLimitVerdict.ExceedsIssuerCap,
                PoolPositionLimits.Check(S, published + 1, new Money(long.MaxValue / 4), Money.Zero));
        }

        /// <summary>
        /// **§4.2.1 (1)**: `θ_max` は価格インパクト関数 `Φ` の指数部の有界性の**唯一の根拠**である。
        /// `|λ·A/S| ≤ 0.35 × 0.25 = 0.0875` を掃引で確かめる ——
        /// **(ii) が破れると `Φ` の定義域の保証も同時に失われる。**
        /// </summary>
        [Fact]
        public void ThetaMax_BoundsImpactExponent_Within0p0875()
        {
            long bound = 875L * Fx.OneRaw / 10_000;      // 0.0875 を Fx raw で
            long[] shares = { 1_000, 1_000_003, 20_000_000, 999_999_937 };
            int probes = 0;
            for (int i = 0; i < shares.Length; i++)
            {
                long S = shares[i];
                long cap = PoolPositionLimits.IssuerCapShares(S);
                for (long a = -cap; a <= cap; a += (cap / 7) + 1)
                {
                    Fx arg = ImpactFunction.ExponentArg(PriceParams.Lambda, a, S);
                    long abs = arg.Raw < 0 ? -arg.Raw : arg.Raw;
                    Assert.True(abs <= bound + 2, $"S={S} A={a}: |λA/S| = {abs} > {bound}");
                    Assert.True(ImpactFunction.InDomain(PriceParams.Lambda, a, S));
                    probes++;
                }
            }
            Assert.True(probes > 0, "掃引が空 —— 検査が何も見ていない");
        }

        // ══ (i) 保有総額上限 ════════════════════════════════════════════════

        /// <summary>
        /// (i) の分子は**株式のみ**である。
        /// **国債（`A-07`）は含めない**（`docs/core/economy.md` §16 疑義 E-3 の決着。FR-886 が価格変動を除いている）。
        /// **自社株も含めない**（§5.1 の字義）。
        /// </summary>
        [Fact]
        public void PortfolioCap_Numerator_ExcludesGovBondAndOwnShares()
        {
            WorldState s = M4PoolFixture.Create();
            Money[] price = FlatPrices(10_000);

            for (int j = 0; j < Dim.Companies; j++) s.Hold[j] = 0;
            s.Hold[0] = 5_000;          // 自社株（本来 FR-869 で発生しないが、構成上の除外を見る）
            s.Hold[2] = 1_000;

            Money v = PoolPositionLimits.HoldingsMarketValue(s, price, 0);
            Assert.Equal(1_000L * 10_000, v.Raw);        // 自社スロットは入らない

            // 国債を積んでも分子は動かない（分母 ＝ 総資産だけが増える）
            Money before = v;
            int gb = AccountInfo.Index(Account.A07_GovBond);
            Money taBefore = PoolPositionLimits.TotalAssets(s, 0);
            s.Accounts[WorldState.IdxCA(0, gb)] += new Money(50_000_000_000L);
            Assert.Equal(before.Raw, PoolPositionLimits.HoldingsMarketValue(s, price, 0).Raw);
            Assert.True(PoolPositionLimits.TotalAssets(s, 0).Raw > taBefore.Raw);
        }

        /// <summary>(i) の境界: `X · 総資産` ちょうどは受理・1 CU 超過は全量拒否。</summary>
        [Fact]
        public void PortfolioCap_Boundary_WholeOrderRejection()
        {
            var ta = new Money(1_000_000_000L);
            Money cap = PoolPositionLimits.PortfolioCap(ta);
            Assert.Equal(ta.Raw * 3 / 100, cap.Raw);

            Assert.Equal(PositionLimitVerdict.Ok,
                PoolPositionLimits.Check(1_000_000, 0, ta, cap));
            Assert.Equal(PositionLimitVerdict.ExceedsPortfolioCap,
                PoolPositionLimits.Check(1_000_000, 0, ta, new Money(cap.Raw + 1)));

            // 発注前表示（FR-823）: 単価 1,000 CU なら残枠 ÷ 単価（切り捨て）
            long q = PoolPositionLimits.MaxSharesByPortfolioCap(ta, Money.Zero, new Money(1_000));
            Assert.Equal(cap.Raw / 1_000, q);
            Assert.Equal(PositionLimitVerdict.Ok,
                PoolPositionLimits.Check(1_000_000, 0, ta, new Money(q * 1_000)));
        }

        /// <summary>
        /// **コベナンツ上限との併存**（§5.1）: `θ_cov · E` と (i) は併存し、**厳しい方が拘束する。**
        /// 有利子負債の有無にかかわらず (i) は常時適用される。
        /// </summary>
        [Fact]
        public void CovenantLayer_TighterOfTheTwoBinds()
        {
            var ta = new Money(1_000_000_000L);
            Money x = PoolPositionLimits.PortfolioCap(ta);          // 1.5e8

            // コベナンツの方が厳しい
            var tightCovenant = new Money(x.Raw / 2);
            Assert.Equal(PositionLimitVerdict.ExceedsCovenantCap,
                PoolPositionLimits.Check(1_000_000, 0, ta, new Money(tightCovenant.Raw + 1), tightCovenant));
            Assert.Equal(PositionLimitVerdict.Ok,
                PoolPositionLimits.Check(1_000_000, 0, ta, tightCovenant, tightCovenant));

            // (i) の方が厳しい
            var looseCovenant = new Money(x.Raw * 2);
            Assert.Equal(PositionLimitVerdict.ExceedsPortfolioCap,
                PoolPositionLimits.Check(1_000_000, 0, ta, new Money(x.Raw + 1), looseCovenant));

            // 負値 ＝ コベナンツ層を評価しない（無借金局面）
            Assert.Equal(PositionLimitVerdict.Ok,
                PoolPositionLimits.Check(1_000_000, 0, ta, x, new Money(-1)));
        }

        /// <summary>
        /// **プールと建玉上限は執行の意味が真逆である**ことの明示的な対比検査。
        /// 同じ「超過する要求」に対し、プールは**部分約定**・建玉上限は**全量拒否**を返す。
        /// </summary>
        [Fact]
        public void Pool_PartialFill_Versus_PositionLimit_WholeRejection()
        {
            // プール: 超過分は切り下げて約定する
            var b = PoolEngine.PoolBudget.ForTick(new Money(1_000_000), M4PoolFixture.P);
            Money filled = b.Take(new Money(999_999_999));
            Assert.True(filled.Raw > 0 && filled.Raw < 999_999_999);
            Assert.Equal(b.Cap.Raw, filled.Raw);

            // 建玉上限: 超過なら 0 株（切り下げた数量を返さない）
            WorldState s = M4PoolFixture.Create();
            Money[] price = FlatPrices(10_000);
            long cap = PoolPositionLimits.IssuerCapShares(s.S[3]);
            PositionLimitVerdict v = PoolPositionLimits.CheckBuyOrder(s, 0, 3, cap + 1, price, new Money(-1));
            Assert.NotEqual(PositionLimitVerdict.Ok, v);
            // 「上限ちょうどまで通す」API が存在しないこと（型の上で切り下げ数量を返さない）
            Assert.IsType<PositionLimitVerdict>(v);
        }
    }
}
