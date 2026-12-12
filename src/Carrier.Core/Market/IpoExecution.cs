using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    /// <summary>IPO の実行条件の判定結果（32 §11.3.1）。**拒否理由を提示できる**（40-02 §4.4）。</summary>
    public struct IpoDecision
    {
        /// <summary>IPO-1: `n_IPO/(S + n_IPO) ≥ φ_min = 0.25`（§14.3 の基底ケース）。</summary>
        public bool Ipo1FloatBase;
        /// <summary>IPO-2: `n_IPO · P_IPO ≤ ω_IPO · Pool^K`（数量制約。FR-816・FR-890 ⑤）。</summary>
        public bool Ipo2PoolCapacity;
        /// <summary>IPO-3a: `Pool^K &gt; 0`。</summary>
        public bool Ipo3PoolPositive;
        /// <summary>IPO-3b: `0.5·V̂^pub_0 ≤ p*`（下側係留。投げ売りの防止）。</summary>
        public bool Ipo3LowerAnchor;
        /// <summary>IPO-3c: `p* ≤ 1.5·V̂^pub_0`（上側係留。R-2）。</summary>
        public bool Ipo3UpperAnchor;
        /// <summary>(D-2) ブラックアウト外であること（FR-890 ④）。</summary>
        public bool NotBlackout;
        /// <summary>引受条件（自己資本 ≥ `E_min` かつ直近 4 ティックの営業 CF が正。32 §11.4）。</summary>
        public bool Underwritable;
        /// <summary>算定結果。</summary>
        public IpoPriceQuote Price;
        /// <summary>調達総額 `Gross = n_IPO × P_IPO`。</summary>
        public Money Gross;
        /// <summary>実費 `Fee`（調達額の 2.0% ＋ 総資産の 0.05%。**切り上げ**）。</summary>
        public Money Fee;
        /// <summary>手取り `Rcv = Gross − Fee`。**現金として入るのは `Rcv` のみ**（検査点 V-I3）。</summary>
        public Money Rcv;

        /// <summary>**3 件すべて（＋ゲート）を満たすときのみ実行できる。**</summary>
        public bool Ok => Ipo1FloatBase && Ipo2PoolCapacity && Ipo3PoolPositive
                       && Ipo3LowerAnchor && Ipo3UpperAnchor && NotBlackout && Underwritable;
    }

    /// <summary>
    /// IPO の実行（32 §11.3.1・§11.4・40-02 §4）。
    ///
    /// ### 本機構が塞いでいる裏技
    /// - **IPO-1 は §14.3 の定理 2（上場廃止の到達不能性）の<u>基底ケース</u>である。**
    ///   `φ_0 = n_IPO/(S + n_IPO) ≥ 0.25` を機構的に強制しなければ、
    ///   **基底が未証明の帰納法**になり、上場廃止（`φ &lt; 0.25`）が到達可能になる（Blocker B-4）。
    ///   **`IPO-1` と `IPO-2` が同時に満たせない場合は実行不能とし、
    ///   募集規模を IPO-1 の下限未満に縮小して実行することを認めない**［確定］。
    /// - **IPO-2 はプールの有限性そのもの**である。`p*` はプールに律速され、
    ///   募集金額も `ω_IPO · Pool^K` に有界である。
    /// - **IPO-3 の上側係留**は、プールが厚い局面（`p* &gt; V̂^pub_0`）で
    ///   **払込が希薄化を上回り、価値がプールからプレイヤーへ移転する**経路を有界化する（R-2）。
    ///   `d_UW = 5%` より移転が正になるのは `p* &gt; 1.0526·V̂^pub_0` のときに限られ、
    ///   上側係留と併せて 1 株あたり最大 `0.425·V̂^pub_0`。**これは一度限りである**（IPO は 1 回。FR-718）。
    /// </summary>
    public static class IpoExecution
    {
        /// <summary>
        /// 実行条件の判定（**純関数。状態を一切変更しない**。40-02 §4.4「拒否は状態を一切変更しない」）。
        ///
        /// <paramref name="vPub0"/> は上場直後の公開ファンダメンタル指標 `V̂^pub_0`（32 §3.2）。
        /// **`V̂^pub` は公開量である**（§16 S-36: `V̂^pub`・`P̂`・`R_t`・`Pool^K_t` は `[NonDisclosure]` の対象外）。
        /// 非公開なのは理論値 `V̂` と調整項 `Ψ` であり、それらは本判定の入力に現れない。
        /// </summary>
        public static IpoDecision Decide(WorldState s, int company, in IpoPublicInputs x, TickIndex t,
                                         Money vPub0, Money totalAssets, bool ocf4Positive, Money eMin,
                                         in CapitalParams cp, in IpoParams p)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            var d = new IpoDecision();
            d.Price = IpoPricing.Quote(in x, in p);

            // (D-2) ブラックアウト（FR-890 ④。IPO は §8.4 の禁止対象）
            d.NotBlackout = !(TradingBlackout.IsBlackout(s, t)
                              && TradingBlackout.IsProhibitedDuringBlackout(CapitalOperation.Ipo));

            // IPO-1: n/(S+n) ≥ φ_min。**厳密な有理数比較**（固定小数点を判定に持ち込まない）
            d.Ipo1FloatBase = x.NIpo > 0
                && (Int128)x.NIpo * 10_000 >= (Int128)cp.PhiMinBps * ((Int128)x.S + x.NIpo);

            // IPO-2: n_IPO · P_IPO ≤ ω_IPO · Pool^K
            Int128 raise = (Int128)x.NIpo * d.Price.PIpo.Raw;
            d.Ipo2PoolCapacity = raise <= (Int128)d.Price.OmegaPoolK.Raw;

            // IPO-3: Pool^K > 0 かつ 0.5·V̂^pub_0 ≤ p* ≤ 1.5·V̂^pub_0
            d.Ipo3PoolPositive = x.PoolK.Raw > 0;
            Int128 pstar = d.Price.PStar.Raw;
            d.Ipo3LowerAnchor = pstar * 10_000 >= (Int128)p.LowerAnchorBps * vPub0.Raw;
            d.Ipo3UpperAnchor = pstar * 10_000 <= (Int128)p.UpperAnchorBps * vPub0.Raw;

            // 引受条件（32 §11.4）: 自己資本 ≥ E_min かつ 直近 4 ティックの営業 CF が正
            // **E_min の数値は 42（Phase 3）が持つ。** 本担当は判定の形だけを実装する。
            d.Underwritable = ocf4Positive && x.Equity >= eMin;

            d.Gross = new Money(DivRound.NarrowToInt64(raise, "IpoExecution.Gross"));
            // Fee = ⌈Gross × 2.0%⌉ ＋ ⌈総資産 × 0.05%⌉（**切り上げ**。費用は多く ＝ 不利側）
            d.Fee = new Money((long)DivRound.Div((Int128)d.Gross.Raw * p.FeeRateBps, (Int128)10_000, Rounding.Ceiling))
                  + new Money((long)DivRound.Div((Int128)totalAssets.Raw * p.FixedFeeBpsOfAssets, (Int128)10_000, Rounding.Ceiling));
            d.Rcv = d.Gross - d.Fee;
            if (d.Rcv.Raw < 0) d.Rcv = Money.Zero;
            return d;
        }

        /// <summary>
        /// **IPO-1 が要求する最小の `n_IPO`** ＝ `⌈(φ_min/(1−φ_min))·S⌉`
        /// （`φ_min = 0.25` のとき `0.333334·S`）。UI はこれと
        /// 「現在のプール平均残高で実行可能な最大の `n_IPO`」を並べて表示する（32 §11.3.1）。
        /// </summary>
        public static long MinPublicShares(long s, in CapitalParams cp)
        {
            if (s <= 0) return 0;
            // n·10000 ≥ φ·(S+n) ⟺ n·(10000 − φ) ≥ φ·S ⟺ n ≥ ⌈φ·S / (10000 − φ)⌉
            Int128 den = 10_000 - cp.PhiMinBps;
            if (den <= Int128.Zero) throw new InvalidOperationException("φ_min ≥ 100% では IPO-1 を満たせない");
            return (long)DivRound.Div((Int128)cp.PhiMinBps * s, den, Rounding.Ceiling);
        }

        public static bool Apply(WorldState s, LedgerBuffer buf, int company, in IpoPublicInputs x,
                                 in IpoDecision d, TickIndex t, Money vPub0, EventBuffer ev,
                                 PoolEngine.PoolBudget? budget = null)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (!d.Ok) return false;                       // 拒否は状態を一切変更しない
            if (s.ListedSince.HasValue) return false;      // IPO はキャンペーンに 1 回（FR-718）
            if (company < 0 || company >= Dim.Companies) return false;
            // **IPO を行えるのはプレイヤー会社だけである**（32 §5.7・FR-606）。
            // **これを落とすと `s.S[j] += n_IPO` で上場 AI 競合の発行済株式数が動き、
            // §4.5 の補題 1（＝ FR-833 の唯一の支柱）の前提が壊れる。**
            // `Decide` は `IpoPublicInputs.S` を読むため `s.S[company]` に触れず、途中で止まらない。
            // **`C-25` は現在 `T1` に接続していない（判定記録 67 §6）が、
            // 「到達可能になった瞬間に穴が開く」ことを防ぐため先に閉じる**（§7.2 の A9 と同じ規律）。
            if (!CapitalActions.IsPlayer(s, company)) return false;
            if (budget != null && budget.Remaining.Raw < d.Rcv.Raw) return false;
            budget?.Take(d.Rcv);

            var co = new EntityId(company + 1);
            int sec = CashPaths.Section(FsCode.F3, Account.E01_PaidInCapital);   // Financing

            Ledger.Ledger.Post(buf, new JournalEntry(co, Account.A01_Cash, d.Rcv, FsCode.F3), sec);
            Ledger.Ledger.Post(buf, new JournalEntry(co, Account.E01_PaidInCapital, -d.Gross, FsCode.F3), sec);
            // P-21 は非現金脚（fs = null）。42 §7.6 の F3 の脚は E-01・A-11 のみ。
            Ledger.Ledger.Post(buf, new JournalEntry(co, Account.P21_ShareIssuanceCost, d.Fee, null));
            Ledger.Ledger.Post(buf, new JournalEntry(EntityId.None, Account.A11_AiInvestorPoolCash, -d.Rcv, FsCode.F3), sec);

            // 状態遷移（40-02 §4.2）
            // **IPO 前は全株式が友好保有である**（32 §11.3.1。プレイヤーは単一の事業会社であり外部株主が無い）
            s.FriendlyShares[company] = s.S[company];
            s.S[company] += x.NIpo;
            s.CumAbsorb[company] = 0;                      // #45 A = 0。累積純吸収は上場時点を原点とする
            s.ListedSince = t;
            // 上場成立の観測可能性フック。ここに到達する時点で company は
            // 必ずプレイヤー会社である（上の `CapitalActions.IsPlayer` ガードを通過済み）。
            ev.Add(new IpoListed(co, t, x.NIpo, d.Price.PIpo));
            Company c = s.CompaniesArr[company];
            c.Listed = true;
            s.CompaniesArr[company] = c;

            // **上場後の初期参照価格は `P̂_0 = V̂^pub_0`**（32 §11.3。v1.1 で `p*` から変更）。
            // > 40-02 §4.2 は「#46 P̂ = 公開価格」と記すが、32 §11.3 が後発かつ理由づき
            // > （`p_ref` と `V̂^pub` の水準差がそのまま上場直後の乖離になり `δ_max` が恒常的に拘束する）
            // > で `V̂^pub_0` を定めている。**上位（32）を正とする。**→ 判定記録 67 §4 の欠陥 DF-10。
            s.PHat[company] = vPub0;

            // (A) の対象取引 A5（IPO・売り）。**IPO → W 以内の自社株買いの往復差益は全額没収**（§7.2 A5）
            TradingShortSwing.Record(s, t, TradeKind.A5, co, x.NIpo,
                TradingShortSwing.NetUnitPrice(d.Rcv, x.NIpo, isSell: true));
            return true;
        }
    }
}
