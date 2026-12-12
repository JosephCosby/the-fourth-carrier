using System;
using System.Collections.Generic;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public class M4MergerTests
    {
        private static readonly TradingParams TP = TradingParams.Default;

        /// <summary>I-1 を保ったまま現金を増やす（借方 `A-01`／貸方 `E-01`）。</summary>
        private static void GiveCash(WorldState s, int slot, long amount)
        {
            s.Cash[slot] += new Money(amount);
            s.Accounts[WorldState.IdxCA(slot, AccountInfo.Index(Account.A01_Cash))] += new Money(amount);
            s.Accounts[WorldState.IdxCA(slot, AccountInfo.Index(Account.E01_PaidInCapital))] -= new Money(amount);
        }

        // ══ §10.2 対価と決定性 ═════════════════════════════════════════════

        /// <summary>
        /// **V-A1**: 同一状態から 2 回呼んで同値（決定性）。
        /// 併せて **`V̂` が決済価格の算出経路に一切現れないこと**（FR-825・§10.1）と
        /// **乱数を引かないこと**（FR-822）を IL で確かめる。
        /// </summary>
        [Fact]
        public void VA1_Consideration_IsDeterministic_AndUsesNeitherRngNorVHat()
        {
            WorldState s = M4PoolFixture.Create();
            MergerSnapshot a = MergerSettlement.Capture(s, 0, 1, 0, in TP);
            MergerSnapshot b = MergerSettlement.Capture(s, 0, 1, 0, in TP);
            Assert.Equal(MergerSettlement.Consideration(a).Raw, MergerSettlement.Consideration(b).Raw);
            Assert.Equal(MergerSettlement.Consideration(a).Raw, MergerSettlement.Consideration(a).Raw);

            string core = typeof(WorldState).Assembly.Location;
            var called = M4Il.CalledMembers(core, "Carrier.Core.Market.MergerSettlement");
            Assert.NotEmpty(called);                                   // 走査が機能していること
            Assert.DoesNotContain("Carrier.Core.Rng.Rng::Draw", called);
            // FR-825: 理論値 V̂ は決済価格の算出経路に現れない（§10.1・V6 のコード検査対象）
            for (int i = 0; i < called.Count; i++)
                Assert.False(called[i].EndsWith("::VHatPub", StringComparison.Ordinal),
                    "決済が V̂ を参照している（FR-825・32 §10.1 の二重価格の禁止）: " + called[i]);
        }

        /// <summary>
        /// **FR-882**: `π` は**取得済み持分に応じて縮小しない定数**である。
        /// 縮小させると「市場で買い集めてから M&amp;A」経路が安くなり FR-883 が破れる（次のテストが示す）。
        /// </summary>
        [Fact]
        public void FR882_Premium_IsConstant_InAcquiredStake()
        {
            for (long theta = 0; theta <= 2_500; theta += 25)
                Assert.Equal(2_500, MergerSettlement.PremiumBp(theta));
        }

        // ══ §10.3 経路単調性 ═══════════════════════════════════════════════

        /// <summary>
        /// **FR-883**: `θ ∈ [0, θ_max]` の全域で `dT/dθ ≥ 0`。
        /// **束縛的なのは `θ = θ_max`**（右辺は `θ` について増加）。採用値の余裕は 31.25%。
        /// </summary>
        [Fact]
        public void FR883_PathMonotonicity_HoldsOverFullThetaSweep()
        {
            int probes = 0;
            for (long theta = 0; theta <= PoolParams.ThetaMaxBp; theta++)
            {
                Assert.True(MergerSettlement.PathMonotonicityHoldsAt(theta), $"θ = {theta} bp で単調性が破れた");
                probes++;
            }
            Assert.Equal(2_501, probes);

            Assert.Equal(2_667, MergerSettlement.RequiredLambdaBp(PoolParams.ThetaMaxBp));
            Assert.True(PoolParams.LambdaBp >= MergerSettlement.RequiredLambdaBp(PoolParams.ThetaMaxBp));
            Assert.Equal(3_125, MergerSettlement.PathMonotonicityMarginBp());     // 31.25%
        }

        /// <summary>
        /// **受入基準（§10.3）の直接掃引**: 「市場で `θ` まで買い集めてから残りを M&amp;A」の
        /// **総額 `T(θ)` が単調非減少**であること。**上場している全社**について見る
        /// （v1.1 の訂正どおり「上場 AI 競合 3 社」と固定しない）。
        /// </summary>
        [Fact]
        public void FR883_TotalCost_IsNonDecreasing_ForEveryListedCompany()
        {
            WorldState s = M4PoolFixture.Create();
            int listed = 0;
            for (int j = 1; j < Dim.Companies; j++)
            {
                if (!s.CompaniesArr[j].Listed || !s.CompaniesArr[j].Active) continue;
                listed++;
                long S = s.S[j];
                Money pHat = s.PHat[j];
                long prev = long.MinValue;
                for (long theta = 0; theta <= PoolParams.ThetaMaxBp; theta += 25)
                {
                    long total = TotalAcquisitionCost(pHat, S, theta);
                    Assert.True(total >= prev,
                        $"company={j} θ={theta} bp: T(θ) = {total} < 直前 {prev}（FR-883 の経路単調性）");
                    prev = total;
                }
            }
            Assert.True(listed > 0, "上場社を 1 社も掃引していない");
        }

        private static long TotalAcquisitionCost(Money pHat, long S, long thetaBp, long premiumBp = 2_500)
        {
            long q = (long)((Int128)S * thetaBp / 10_000);
            Money delta = ImpactFunction.CashDelta(pHat, S, 0, q, PriceParams.Lambda);
            long marketCost = -delta.Raw;                       // 買いの支払額（正）
            Money after = ImpactFunction.MarketPrice(pHat, S, q, PriceParams.Lambda);
            Int128 mna = (Int128)(S - q) * after.Raw * (10_000 + premiumBp) / 10_000;
            return marketCost + (long)mna;
        }

        /// <summary>
        /// ★**陽性対照**★ **`π` を取得済み持分に応じて縮小させると経路単調性が破れる**（FR-882 の存在理由）。
        /// **同一テスト内で 2 通りを測る** —— 定数 `π` では単調・縮小 `π` では減少区間が出る。
        /// </summary>
        [Fact]
        public void PositiveControl_ShrinkingPremium_BreaksPathMonotonicity()
        {
            WorldState s = M4PoolFixture.Create();
            const int j = 1;
            long S = s.S[j];
            Money pHat = s.PHat[j];

            // (a) 定数 π —— 単調
            long prev = long.MinValue;
            for (long theta = 0; theta <= PoolParams.ThetaMaxBp; theta += 25)
            {
                long t = TotalAcquisitionCost(pHat, S, theta);
                Assert.True(t >= prev);
                prev = t;
            }

            // (b) 縮小 π（π' = π·(1 − θ)）—— 減少区間が生じる
            int decreases = 0;
            prev = long.MinValue;
            for (long theta = 0; theta <= PoolParams.ThetaMaxBp; theta += 25)
            {
                long shrunk = 2_500 * (10_000 - theta) / 10_000;
                long t = TotalAcquisitionCost(pHat, S, theta, shrunk);
                if (prev != long.MinValue && t < prev) decreases++;
                prev = t;
            }
            Assert.True(decreases > 0,
                "陽性対照が検出されなかった —— 縮小プレミアムでも単調なら掃引が機能していない");
        }

        /// <summary>★**陽性対照**★ `λ` が §10.3 の下限を割ると単調性が破れる。</summary>
        [Fact]
        public void PositiveControl_LambdaBelowRequired_BreaksMonotonicityCondition()
        {
            long required = MergerSettlement.RequiredLambdaBp(PoolParams.ThetaMaxBp);
            long bad = required - 1;
            // (1+π)·λ·(1−θ_max) ≥ π·Bp·Bp を λ = bad で評価すると破れる
            Int128 lhs = (Int128)(PoolParams.Bp + PoolParams.PiPremiumBp) * bad
                       * (PoolParams.Bp - PoolParams.ThetaMaxBp);
            Int128 rhs = (Int128)PoolParams.PiPremiumBp * PoolParams.Bp * PoolParams.Bp;
            Assert.True(lhs < rhs, "陽性対照が機能していない —— λ を下限未満にしても条件が成立している");
            // 採用値では成立する
            Assert.True(MergerSettlement.PathMonotonicityHoldsAt(PoolParams.ThetaMaxBp));
        }

        // ══ §10.2.1／40-02 §5.2 同一ティック評価 ═══════════════════════════

        /// <summary>
        /// **V-A2**: `C` と `NA` は**同一スナップショット**から算出される。
        /// スナップショット採取後に状態を動かしても両者は変わらない ——
        /// **型の上で `WorldState` を読む口が無いため、構成上そうなる。**
        ///
        /// ★**陽性対照**★ 同一テスト内で「`WorldState` を読み直す誤実装」を再現し、
        /// **それは実際に差分を生む**ことを示す（＝ 検査が意味を持つことの証明）。
        /// </summary>
        [Fact]
        public void VA2_SnapshotIsAtomic_AndPositiveControlShowsDriftWhenStateIsReRead()
        {
            WorldState s = M4PoolFixture.Create();
            MergerSnapshot snap = MergerSettlement.Capture(s, 0, 1, 0, in TP);

            Money c0 = MergerSettlement.Consideration(snap);
            Money na0 = MergerSettlement.NetAssets(snap);

            // 採取後に被取得社の簿価と価格を動かす（＝ 評価時点をずらす攻撃）
            int equip = AccountInfo.Index(Account.A03_EquipmentCost);
            int paid = AccountInfo.Index(Account.E01_PaidInCapital);
            var bump = new Money(9_000_000_000L);
            s.Accounts[WorldState.IdxCA(1, equip)] += bump;
            s.Accounts[WorldState.IdxCA(1, paid)] -= bump;
            s.PHat[1] = new Money(s.PHat[1].Raw * 3);

            // スナップショット由来の値は動かない
            Assert.Equal(c0.Raw, MergerSettlement.Consideration(snap).Raw);
            Assert.Equal(na0.Raw, MergerSettlement.NetAssets(snap).Raw);

            // ★陽性対照★ 状態を読み直す実装なら差分が採取できてしまう
            MergerSnapshot reread = MergerSettlement.Capture(s, 0, 1, 0, in TP);
            Assert.NotEqual(na0.Raw, MergerSettlement.NetAssets(reread).Raw);
            Assert.NotEqual(c0.Raw, MergerSettlement.Consideration(reread).Raw);
            // 差分の向き: 価格だけ上げれば C が増え、簿価だけ上げれば NA が増える ＝ 双方向に採取可能
            Assert.True(MergerSettlement.NetAssets(reread).Raw > na0.Raw);
        }

        // ══ 40-02 §5.1 V-A1b —— `A-11` の脚（本担当の中心的測定）═════════════

        /// <summary>
        /// **`A-11` の脚を落としても恒等式は 1 本も落ちない。落ちるのは中立性検査（`FS-3`）と `PL-7` だけ。**
        ///
        /// **同一テスト内で 2 通りを測る**（M2 が `F4-b` で示したのと同型）——
        /// (a) 脚あり: 恒等式も中立性も全通過、
        /// (b) 脚なし: **恒等式は全通過のまま**、`FS-3`／`PL-7` だけが落ちる。
        /// **∴「恒等式が閉じている」ことを `A-11` の脚の存在の証拠に使ってはならない。**
        /// </summary>
        [Fact]
        public void VA1b_OmittingPoolLeg_KeepsAllIdentitiesClosed_ButBreaksNeutralityOnly()
        {
            var consideration = new Money(1_331_000_000L);

            // (a) 正しい形 —— A-01 −C（S10）／A-11 +C（S10）／A-12 +C（非現金）
            {
                TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
                M4PoolFixture.CaptureOpening(x);
                MergerSettlement.PostConsideration(x.Buf, new EntityId(1), consideration);
                MergerSettlement.PostGoodwill(x.Buf, new EntityId(1), consideration);
                VerifyResult r = M4PoolFixture.CloseAndVerify(x);
                Assert.Empty(M4PoolFixture.FailedIdentities(r));
                Assert.False(M4PoolFixture.Has(r, "FS-3"));
                Assert.False(M4PoolFixture.Has(r, "PL-7"));
            }

            // (b) A-11 の脚を落とした形
            {
                TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
                M4PoolFixture.CaptureOpening(x);
                Ledger.Post(x.Buf,
                    new JournalEntry(new EntityId(1), Account.A01_Cash, -consideration, FsCode.S10),
                    CfSectionId.Investing);
                MergerSettlement.PostGoodwill(x.Buf, new EntityId(1), consideration);
                VerifyResult r = M4PoolFixture.CloseAndVerify(x);

                // ① 恒等式は 1 本も落ちない
                List<string> broken = M4PoolFixture.FailedIdentities(r);
                Assert.True(broken.Count == 0, "恒等式が落ちた（測定の前提が崩れた）: " + string.Join(", ", broken));
                // ② 落ちるのは中立性と仕訳単位の存在検査だけ
                Assert.True(M4PoolFixture.Has(r, "FS-3"), "FS-3 が発報しない —— 中立性検査が機能していない");
                Assert.True(M4PoolFixture.Has(r, "PL-7"), "PL-7 が発報しない —— V-A1b の測点が機能していない");
            }
        }

        // ══ 40-02 §5.3 のれん・V-A5 ════════════════════════════════════════

        /// <summary>
        /// **V-A5**: `I-1` が M&amp;A 決済ティックで**厳密に閉じる**（正・負ののれんの両ケース）。
        /// **V-A4**: 取得ティックの `P-22` が 0（取得だけで損益は動かない ＝ `V̂` も格付も跳ねない）。
        /// </summary>
        [Fact]
        public void VA5_Settlement_ClosesI1_ForBothGoodwillSigns()
        {
            // ── 負ののれん（NA > C）: fixture の素の規模でそうなる ──
            {
                WorldState s = M4PoolFixture.Create();
                TickCtx x = M4PoolFixture.BareCtx(s);
                M4PoolFixture.CaptureOpening(x);
                MergerSnapshot snap = MergerSettlement.Capture(x.S, 0, 1, 0, in TP);
                MergerSettleResult res = MergerSettlement.Settle(x.S, snap, x.Buf);

                Assert.True(res.Accepted, $"決済が拒否された: {res.Rejection}");
                Assert.True(res.NegativeGoodwill.Raw > 0, "負ののれんのケースになっていない");
                Assert.Equal(0, res.Goodwill.Raw);

                VerifyResult r = M4PoolFixture.CloseAndVerify(x);
                Assert.Empty(M4PoolFixture.FailedIdentities(r));
                Assert.True(M4PoolFixture.Has(r, "PL-7") == false);
                // V-A4: 取得ティックに P-22 は動かない
                Assert.Equal(0, x.S.Accounts[WorldState.IdxCA(0,
                    AccountInfo.Index(Account.P22_GoodwillAmortization))].Raw);
                // 被取得社は退出し、勘定が残らない（I-1 が閉じている ＝ 全額 0）
                Money trial = Money.Zero;
                for (int a = 0; a < Dim.Accounts; a++) trial += x.S.Accounts[WorldState.IdxCA(1, a)];
                Assert.Equal(0, trial.Raw);
                Assert.False(x.S.CompaniesArr[1].Listed);
            }

            // ── 正ののれん（C > NA）: 価格を上げ、買収側に現金を積む ──
            {
                WorldState s = M4PoolFixture.Create();
                s.PHat[1] = new Money(100_000);
                GiveCash(s, 0, 500_000_000_000L);
                TickCtx x = M4PoolFixture.BareCtx(s);
                M4PoolFixture.CaptureOpening(x);
                MergerSnapshot snap = MergerSettlement.Capture(x.S, 0, 1, 0, in TP);
                MergerSettleResult res = MergerSettlement.Settle(x.S, snap, x.Buf);

                Assert.True(res.Accepted, $"決済が拒否された: {res.Rejection}");
                Assert.True(res.Goodwill.Raw > 0, "正ののれんのケースになっていない");
                Assert.Equal(0, res.NegativeGoodwill.Raw);
                Assert.Equal(res.Consideration.Raw - res.NetAssets.Raw, res.Goodwill.Raw);

                VerifyResult r = M4PoolFixture.CloseAndVerify(x);
                Assert.Empty(M4PoolFixture.FailedIdentities(r));
                // 対価はプールへ入る（S10 は A-11 を増やす。§12.1・31 §8.1）
                Assert.Equal(x.OpeningPool.Raw + res.Consideration.Raw, x.S.Pool.Raw);
            }
        }

        /// <summary>
        /// **`ω_liq` は M&amp;A 対価に掛からない** —— 対価はプールが**受け取る**側だからである。
        /// 掛けてしまうと「M&amp;A が枠を食って増資・IPO が実行不能になる」偽の制約が生まれる。
        /// </summary>
        [Fact]
        public void MergerConsideration_DoesNotConsumePoolCapacity()
        {
            WorldState s = M4PoolFixture.Create();
            s.PHat[1] = new Money(100_000);
            GiveCash(s, 0, 500_000_000_000L);
            TickCtx x = M4PoolFixture.BareCtx(s);
            M4PoolFixture.CaptureOpening(x);
            MergerSnapshot snap = MergerSettlement.Capture(x.S, 0, 1, 0, in TP);
            MergerSettleResult res = MergerSettlement.Settle(x.S, snap, x.Buf);
            Assert.True(res.Accepted);

            VerifyResult r = M4PoolFixture.WithEnforcement(() => M4PoolFixture.CloseAndVerify(x));
            Assert.False(M4PoolFixture.Has(r, "PL-1"), "M&A 対価が ω_liq の枠を消費している");
            Assert.False(M4PoolFixture.Has(r, "PL-3"));
            // 対価は「プールの純購入」ではない（A-11 は増えている）
            Assert.Equal(0, PoolEngine.NetPoolPurchase(x.S.FsLedgerTick).Raw);
        }

        // ══ 40-02 §5.4 按分除却 ════════════════════════════════════════════

        /// <summary>
        /// **V-A6**: **譲渡順序を変えても各事業に配賦されるのれんが同一**であること。
        /// これが「受入時 `NA` 持分に固定」の実装が効いていることの証拠である。
        ///
        /// ★**陽性対照**★ **譲渡時の時価で按分すると順序依存が生じる**
        /// （＝ どの資産を先に譲渡するかでのれん残高を操作できる。§8.6.3 が塞いだ経路）。
        /// </summary>
        [Fact]
        public void VA6_GoodwillWriteOff_IsOrderIndependent_ByAcquisitionTimeNaShare()
        {
            var carrying = new Money(10_000_000);
            var totalNa = new Money(100_000_000);
            long[] unitNa = { 40_000_000, 35_000_000, 25_000_000 };

            // (a) 受入時 NA 持分で按分 —— 順序を変えても各事業の除却額は同じ
            long[] orderA = { 0, 1, 2 }, orderB = { 2, 0, 1 };
            long[] resA = new long[3], resB = new long[3];
            for (int i = 0; i < 3; i++)
                resA[orderA[i]] = MergerSettlement.GoodwillWriteOff(
                    carrying, new Money(unitNa[orderA[i]]), totalNa).Raw;
            for (int i = 0; i < 3; i++)
                resB[orderB[i]] = MergerSettlement.GoodwillWriteOff(
                    carrying, new Money(unitNa[orderB[i]]), totalNa).Raw;
            for (int i = 0; i < 3; i++) Assert.Equal(resA[i], resB[i]);

            // (b) ★陽性対照★ **譲渡<u>時点</u>の時価**で按分すると順序依存になる。
            //     §8.6.3 が塞いだのはまさにこの経路 ——
            //     時価は譲渡と譲渡の間に動く（減価償却・市況）ため、
            //     **どの資産を先に譲渡するかでのれん残高を操作できる。**
            //     ここでは「1 件譲渡するごとに残る事業の時価が 10% 減価する」局面を模す。
            long[] badA = BadProrationByCurrentFairValue(carrying.Raw, new long[] { 40_000_000, 35_000_000, 25_000_000 }, orderA);
            long[] badB = BadProrationByCurrentFairValue(carrying.Raw, new long[] { 40_000_000, 35_000_000, 25_000_000 }, orderB);
            bool differs = false;
            for (int i = 0; i < 3; i++) if (badA[i] != badB[i]) differs = true;
            Assert.True(differs, "陽性対照が検出されなかった —— 順序依存の按分でも同値なら検査が無意味");
        }

        private static long[] BadProrationByCurrentFairValue(long carrying, long[] fair, long[] order)
        {
            var cur = (long[])fair.Clone();
            long[] keepRate = { 90, 85, 80 };            // 事業ごとに異なる残存率
            var outp = new long[fair.Length];
            long remain = carrying;
            for (int i = 0; i < order.Length; i++)
            {
                int k = (int)order[i];
                long denom = 0;
                for (int j = 0; j < cur.Length; j++) denom += cur[j];
                outp[k] = denom > 0 ? remain * cur[k] / denom : 0;
                remain -= outp[k];
                cur[k] = 0;
                for (int j = 0; j < cur.Length; j++) cur[j] = cur[j] * keepRate[j] / 100;
            }
            return outp;
        }

        /// <summary>境界: `NA` 持分が 0 または負なら按分せず全額を残す（保守側。§8.6.3）。</summary>
        [Fact]
        public void GoodwillWriteOff_DegenerateShares_KeepAllGoodwill()
        {
            var carrying = new Money(10_000_000);
            Assert.Equal(0, MergerSettlement.GoodwillWriteOff(carrying, Money.Zero, new Money(100)).Raw);
            Assert.Equal(0, MergerSettlement.GoodwillWriteOff(carrying, new Money(50), Money.Zero).Raw);
            Assert.Equal(0, MergerSettlement.GoodwillWriteOff(carrying, new Money(-5), new Money(100)).Raw);
            // 全部門を譲渡すれば全額除却
            Assert.Equal(carrying.Raw,
                MergerSettlement.GoodwillWriteOff(carrying, new Money(100), new Money(100)).Raw);
        }

        [Fact]
        public void AT13_MergerAndPoolModules_NeverRouteRemedyThroughThePool()
        {
            string core = typeof(WorldState).Assembly.Location;
            string[] mine =
            {
                "Carrier.Core.Market.MergerSettlement",
                "Carrier.Core.Market.PoolEngine",
                "Carrier.Core.Market.PoolPositionLimits",
                "Carrier.Core.Market.DelistingGuard",
            };
            int scanned = 0;
            for (int i = 0; i < mine.Length; i++)
            {
                var called = M4Il.CalledMembers(core, mine[i]);
                Assert.NotEmpty(called);                    // 走査が機能していること
                Assert.DoesNotContain(
                    "Carrier.Core.Economy.EconomyLedger::PostAssetSaleToPool", called);
                scanned++;
            }
            Assert.Equal(mine.Length, scanned);

            // M3 側の担保が生きていること（`RemedyPlanner` は F4-b のみを呼ぶ）
            var remedy = M4Il.CalledMembers(core, "Carrier.Core.Law.RemedyPlanner");
            Assert.NotEmpty(remedy);
            Assert.DoesNotContain("Carrier.Core.Economy.EconomyLedger::PostAssetSaleToPool", remedy);
            Assert.Contains("Carrier.Core.Economy.EconomyLedger::PostAssetSaleToPeer", remedy);
        }

        [Fact]
        public void FR507_RemedyValue_UsesSameFunctionAsAcquisitionValuation()
        {
            WorldState s = M4PoolFixture.Create();
            long[] books = { 1, 1_000, 999_983, 64_080_000_000L };
            int probes = 0;
            for (int g = 0; g < Dim.Gens; g++)
            for (int i = 0; i < books.Length; i++)
            {
                var bv = new Money(books[i]);
                Assert.Equal(BusinessEconomy.UsedEquipmentValue(s, bv, g).Raw,
                             MergerSettlement.RemedyDivestitureValue(s, bv, g).Raw);
                probes++;
            }
            Assert.True(probes > 0, "掃引が空");
        }

        // ══ 40-02 §5.5 AT-17b ══════════════════════════════════════════════

        /// <summary>**V-A8**: 20 ティック境界（`t+19` は拒否・`t+20` は受理）。</summary>
        [Fact]
        public void VA8_AT17b_TwentyTickBoundary()
        {
            WorldState s = M4PoolFixture.Create();
            s.MergerPending.Add(new MergerCase
            {
                Id = new EntityId(9_001),
                Target = s.CompaniesArr[1].Id,
                ApplyTick = new TickIndex(0),
                State = MergerState.UnderReview,
            });

            Assert.True(Antitrust.HasFilingInEpoch(s, new TickIndex(0)));
            Assert.True(Antitrust.HasFilingInEpoch(s, new TickIndex(19)));    // 同一エポック → 拒否
            Assert.False(Antitrust.HasFilingInEpoch(s, new TickIndex(20)));   // 次エポック → 受理
        }

        [Fact]
        public void D_M4_6_TargetWithRestrictedCash_IsRejected_NotInvented()
        {
            WorldState s = M4PoolFixture.Create();
            s.Accounts[WorldState.IdxCA(1, AccountInfo.Index(Account.A02_RestrictedCashBidBond))] =
                new Money(1_000_000);
            MergerSnapshot snap = MergerSettlement.Capture(s, 0, 1, 0, in TP);
            Assert.Equal(MergerSettleRejection.TargetHasRestrictedCash,
                         MergerSettlement.CanSettle(s, snap));
        }

        /// <summary>対価を支払えないなら決済しない（§5.2 カウンターパーティの実在要求の裏返し）。</summary>
        [Fact]
        public void InsufficientCash_IsRejected()
        {
            WorldState s = M4PoolFixture.Create();
            s.PHat[1] = new Money(10_000_000);
            MergerSnapshot snap = MergerSettlement.Capture(s, 0, 1, 0, in TP);
            Assert.Equal(MergerSettleRejection.InsufficientCash, MergerSettlement.CanSettle(s, snap));
        }

        /// <summary>
        /// §14.2 E4・L5: 処分待ちは流通株に数えないので、買収先が持つ自社株を取り込むと φ が下がる。
        /// 最悪の場合（全部を処分待ち）で φ_min を割る M&amp;A は対価を払う前に断る。割らない量なら通す。
        /// </summary>
        [Fact]
        public void L5_AcquiredSelfShares_ThatBreakTheFloatGuard_AreRejectedBeforePayment()
        {
            WorldState s = M4PoolFixture.Create();
            s.Cash[0] = new Money(long.MaxValue / 8);
            long sh = s.S[0], fs = s.FriendlyShares[0];
            long room = sh - fs - (PoolParams.PhiMinBp * sh + PoolParams.Bp - 1) / PoolParams.Bp;
            Assert.True(room > 0, "取り込める余地が無い —— 検査が空回り");

            MergerSnapshot over = MergerSettlement.Capture(s, 0, 1, room + 1, in TP);
            Assert.Equal(MergerSettleRejection.FloatGuard, MergerSettlement.CanSettle(s, over));

            MergerSnapshot fit = MergerSettlement.Capture(s, 0, 1, room, in TP);
            Assert.Equal(MergerSettleRejection.None, MergerSettlement.CanSettle(s, fit));
        }
    }
}
