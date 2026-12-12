using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Verification;

namespace Carrier.Tests
{
    /// <summary>
    /// M4 プール班の共通土台。**`M2Fixture.Create` の世界をそのまま使う**
    /// （貸借が釣り合っており、恒等式が `t = 0` から成立する）。
    ///
    /// **`VerifyMarketPool.EnforcePoolCapacity` は静的フィールドである。**
    /// ∴ 本担当のテストクラスはすべて `[Collection("M2")]`（並列無効）に閉じる。
    /// </summary>
    public static class M4PoolFixture
    {
        /// <summary>`docs/core/balance-sheet.md` §2.4 の `Pool_0`。`PoolParams.Default` と同値。</summary>
        public const long Pool0Raw = 360_000_000_000L;

        // NetIncome4 が純利益を入れるようになり、500% では申請が受理されない帯に入った。申請の受理と上場が両方通る 640〜680% の上の 800%（answer-ipo の I2）
        public const int DefaultUnlistedPoolPct = 800;

        /// <summary>
        /// `Pool_0` を `docs/core/balance-sheet.md` §2.4 の値に揃えた検証世界。
        ///
        /// **`#56 listed_since` と発行承認枠（`#50`／`#51`）を立てる理由**［重要］:
        /// `CapitalActions.QuoteBuyback`／`QuoteIssue` は
        /// `listed_since` が無いと `NotListed` で、発行承認枠が無いと `NoAuthorizedCapital` で**即座に拒否する。**
        /// 立てないまま長時間ループを回すと **`S`・`φ` が 1 度も動かず、
        /// 「違反 0 件」が「検査が何も見ていない」と区別できない**（空回り）。
        /// 発行承認枠は `g_max = 7%`（`docs/core/stock-market.md` §9.3）の範囲内に置く。
        /// </summary>
        public static WorldState Create(long seed = 4242)
        {
            WorldState s = M2Fixture.Create(seed);
            s.Pool = new Money(Pool0Raw);
            s.ListedSince = new TickIndex(0);
            s.AuthRemaining = s.S[0] * 7 / 100;          // g_max = 7%（32 §9.3）
            s.AuthExpiry = new TickIndex(10_000);
            return s;
        }

        public static WorldState UnlistedWorld(long seed = 4242, int poolPctOfPool0 = DefaultUnlistedPoolPct)
        {
            WorldState s = M2Fixture.Create(seed);
            s.Pool = new Money(PoolParams.Default.Pool0.Raw / 100 * poolPctOfPool0);
            s.ListedSince = null;
            Company c0 = s.CompaniesArr[0];
            c0.Listed = false;
            s.CompaniesArr[0] = c0;
            s.PHat[0] = Money.Zero;                       // 上場前は未定義（FR-704）
            s.FriendlyShares[0] = s.S[0];                 // IPO 前は全株が友好保有（32 §11.3.1）
            // 引受条件（直近 4 ティックの営業 CF が正）を満たす履歴を置く
            for (int back = 1; back <= 4; back++)
                Sr.Write(s, Sr.C9_OperatingCf, 5_000_000_000L);
            for (int back = 1; back <= 4; back++)
                Sr.Write(s, Sr.C7_Revenue, 45_000_000_000L);
            return s;
        }

        /// <summary>
        /// **IPO が実行できない理由を、判定の全条件を列挙して返す**（診断専用。**主張はしない**）。
        ///
        /// IPO の実行可否は**上下から挟まれた窓**である ——
        /// `IPO-2`（`n·P_IPO ≤ ω_IPO·Pool^K`）は**プールが厚いほど通りやすく**、
        /// `IPO-3c`（`p* ≤ 1.5·V̂^pub_0`）は**プールが厚いほど通りにくい**。
        /// ∴「プールを増やせば必ず実行できる」は**誤り**であり、テストが落ちたときに
        /// **どちらの端で外したのかが分からないと較正を延々と当てずっぽうで動かすことになる。**
        /// </summary>
        public static string WhyNotListed(WorldState s, long nIpo)
        {
            IpoPublicInputs x = IpoWiring.BuildInputs(s, 0, nIpo, PoolHistory.PoolK(s));
            Money vPub0 = IpoWiring.VHatPub0(s, 0);
            IpoDecision d = IpoExecution.Decide(
                s, 0, in x, s.Tick, vPub0, PoolPositionLimits.TotalAssets(s, 0),
                BusinessEconomy.Ocf4TickSum(s, 0).Raw > 0, IpoWiring.EMin(s),
                in CapitalParams.Default, in IpoParams.Default);
            Money omegaLiqCap = PoolEngine.MaxNetPurchase(s.Pool, PoolParams.Default);
            return $"Pool={s.Pool.Raw}（Pool_0 比 {s.Pool.Raw * 100 / Pool0Raw}%）Pool^K={x.PoolK.Raw}"
                 + $" | IPO-1 {d.Ipo1FloatBase} IPO-2 {d.Ipo2PoolCapacity} IPO-3a {d.Ipo3PoolPositive}"
                 + $" IPO-3b(下側係留) {d.Ipo3LowerAnchor} **IPO-3c(上側係留) {d.Ipo3UpperAnchor}**"
                 + $" 非ブラックアウト {d.NotBlackout} 引受可 {d.Underwritable}"
                 + $" | p_ref={d.Price.PRef.Raw} p*={d.Price.PStar.Raw} V̂^pub_0={vPub0.Raw}"
                 + $" 上側係留の閾値={vPub0.Raw * IpoParams.Default.UpperAnchorBps / 10_000}"
                 + $" | Gross={d.Gross.Raw} Rcv={d.Rcv.Raw} ω_IPO·Pool^K={d.Price.OmegaPoolK.Raw}"
                 + $" ω_liq 枠={omegaLiqCap.Raw}";
        }

        /// <summary>
        /// `PoolParams` を差し替えずに使える世界（`VerifyMarketPool` は `PoolParams.Default` を見るため、
        /// 検査と一致させるには `Pool_0` を既定値に揃える必要がある）。
        /// </summary>
        public static PoolParams P => PoolParams.Default;

        public static T WithEnforcement<T>(Func<T> body) => body();

        /// <summary>1 ティック進める（`M2Fixture.Step` と同一。名前だけ本担当側に置く）。</summary>
        public static (WorldState Next, VerifyResult Verify, TickCtx Ctx) Step(
            WorldState s, params ICommand[] commands) => M2Fixture.Step(s, commands);

        /// <summary>
        /// **記帳だけを行う素の ctx**（段を走らせない）。
        /// 仕訳単位の検査（`PL-7`・中立性）を、他段のノイズ無しで測るために使う。
        /// </summary>
        public static TickCtx BareCtx(WorldState s)
            => new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer() };

        /// <summary>
        /// `T15` の集計だけを走らせて残高を確定させ、`T18` の検査を評価する。
        /// **`T0` は呼ばないため、期首値は呼び出し側が入れる。**
        /// </summary>
        public static VerifyResult CloseAndVerify(TickCtx x)
        {
            Tick.T15_CloseStatements(x);
            return Verify.Run(x);
        }

        /// <summary>期首値を手で採取する（`T0` 相当。段を走らせない検査用）。</summary>
        public static void CaptureOpening(TickCtx x)
        {
            var s = x.S;
            x.OpeningCashTotal = Tick.CashTotal(s);
            x.OpeningPool = s.Pool;
            x.OpeningIndustryAssets = PoolEngine.TotalIndustryAssets(s);
            x.OpeningGdpiPpm = s.GdpiPpm;
            x.GdpiStepCount = 0;
            x.PoolHistAppendCount = 0;
            Money ret = Money.Zero;
            for (int c = 0; c < Dim.Companies; c++) ret += s.Retained[c];
            x.OpeningRetainedTotal = ret;
            for (int c = 0; c < Dim.Companies; c++)
            {
                x.PrevEverPositiveOcf[c] = s.EverPositiveOcf[c];
                x.PrevEverPositiveEbit[c] = s.EverPositiveEbit[c];
                x.PrevEverHeldLicense[c] = s.CompaniesArr[c].EverHeldLicense;
                x.OpeningCashByCompany[c] = s.Cash[c] + s.BidBondLocked[c];
                x.OpeningRetainedByCompany[c] = s.Retained[c];
            }
        }

        /// <summary>検査結果に指定 ID の違反が含まれるか。</summary>
        public static bool Has(VerifyResult r, string id)
        {
            for (int i = 0; i < r.Violations.Count; i++)
                if (r.Violations[i].Id == id) return true;
            return false;
        }

        /// <summary>恒等式 I-1〜I-6・I-2p・I-2c・I-4c が 1 本も落ちていないこと。</summary>
        public static readonly string[] IdentityIds =
        {
            "I-1", "I-2", "I-3", "I-4", "I-5", "I-6", "I-2c", "I-2p", "I-4c",
        };

        /// <summary>落ちている恒等式の ID を列挙する（測定用。空なら「全本数が閉じている」）。</summary>
        public static List<string> FailedIdentities(VerifyResult r)
        {
            var hits = new List<string>();
            for (int i = 0; i < IdentityIds.Length; i++)
                if (Has(r, IdentityIds[i])) hits.Add(IdentityIds[i]);
            return hits;
        }
    }
}
