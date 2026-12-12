using System.Collections.Generic;
using System.Globalization;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using UnityEngine;

// 閉じた期の結果を新聞に渡す薄い層。世界の正本は GameRun、期の閉じ方は GameRun.CloseQuarter（稟議の決裁は Core の入口で行う）。
public static class CoreLoop
{
    public const int Player = 0;
    private const long BpsScale = 10_000L;
    private const long PersonsPerManWan = 10_000L;
    private const int LossWindowYears = 5;

    // 期首と期末の現金・加入者（旧い億・万人）、当期の CF の 3 区分（旧い億）、拒否された命令の件数。
    // 承認しなかったときの期末の加入者（万人）、設備に払った額と広告費の増えた分（旧い億）
    public sealed class Result
    {
        public Result(float cashBefore, float cashAfter, float subsBefore, float subsAfter,
            int rejected,
            float subsWithoutApproval, float capexPaid, float extraAd)
        {
            CashBefore = cashBefore;
            CashAfter = cashAfter;
            SubsBefore = subsBefore;
            SubsAfter = subsAfter;
            Rejected = rejected;
            SubsWithoutApproval = subsWithoutApproval;
            CapexPaid = capexPaid;
            ExtraAd = extraAd;
        }

        public float CashBefore { get; }
        public float CashAfter { get; }
        public float SubsBefore { get; }
        public float SubsAfter { get; }
        public int Rejected { get; }
        public float SubsWithoutApproval { get; }
        public float CapexPaid { get; }
        public float ExtraAd { get; }
    }

    // 閉じた期の結果が無いとき（開始の前・期中で前期が無い）の値。新聞の数字は 0 になる（「記録」は前期が無いと開かない）
    public static readonly Result Empty = new Result(0f, 0f, 0f, 0f, 0, 0f, 0f, 0f);

    // 直近に閉じた期の行
    private static string _lastLine;

    // 期中は前期の結果を返す。閉期は起こさない（閉期は GameRun.CloseQuarter のみ）。引数は呼び元の互換のため残す
    public static Result Run(IReadOnlyList<HqProposalView.ProposalOutcome> outcomes) => GameRun.LastResult ?? Empty;

    // 政権の名と 2 軸の強さ（elections-and-opinion.md §1 の表・添字は Regime）。率は Core が課している値を Core の口から読む（§3.5 の #1・#3・#13・USO は難易度の倍率込み）
    private static readonly string[] RegimeNames = { L.T("市場自由化政権"), L.T("社会民主政権"), L.T("産業政策政権") };
    private static readonly string[] RegimeTraits =
    {
        L.T("料金・普及への介入は弱く、競争への介入は中ほど。"),
        L.T("料金・普及への介入も、競争への介入も強い。"),
        L.T("料金・普及への介入は中ほど、競争への介入は弱い。"),
    };

    public static string RegimeNameOf(Regime r) => RegimeNames[(int)r];

    // 今の世論で投票したときの得票率（%・添字は Regime・小数 1 位）。選挙の tick の公開と同じ式（ElectionEngine.Poll・PL-5）。選挙の前の画面に出す見込み
    public static decimal[] PollPercentsOf(WorldState w)
    {
        var shares = new Fx[3];
        var weights = new Fx[3];
        Carrier.Core.Politics.ElectionEngine.Poll(w, Carrier.Core.Politics.PoliticsStep.Params, shares, weights);
        var pct = new decimal[3];
        for (var i = 0; i < 3; i++) pct[i] = System.Math.Round(shares[i].Raw * 100m / Fx.OneRaw, 1, System.MidpointRounding.AwayFromZero);
        return pct;
    }

    // 得票率は多い順に「名 xx.x%」を並べる。日本語は「政権」を落とす。short は情報の頁の 12px・460px に 3 つ入れるための短い名（新聞は箱が広いので長い名）
    private static string RegimeShortNameOf(Regime r) => r == Regime.LIB ? L.T("市場自由化") : r == Regime.SOC ? L.T("社会民主") : L.T("産業政策");

    public static string RegimeSharesText(decimal[] shares, bool shortNames = false)
    {
        var order = new List<Regime> { Regime.LIB, Regime.SOC, Regime.IND };
        order.Sort((a, b) => shares[(int)b].CompareTo(shares[(int)a]));
        return string.Join(L.Sep, order.ConvertAll(r => (shortNames ? RegimeShortNameOf(r) : L.IsJapanese ? RegimeNameOf(r).Replace("政権", string.Empty) : RegimeNameOf(r)) + " " + Units.Fixed(shares[(int)r], 1, 1) + "%"));
    }
    public static string RegimeTraitOf(Regime r) => RegimeTraits[(int)r];
    public static string UsoRateTextOf(Regime r, Difficulty d) => L.F("売上の {0}%", Units.Fixed(LawModule.ParamsFor(d).TauUso(r) / 100m, 1, 2));
    public static string TaxRateTextOf(Regime r) => EconParams.CorporateTaxNum(r).ToString(CultureInfo.InvariantCulture) + "%";
    public static string PriceCapTextOf(Regime r, Difficulty d)
    {
        var cap = LawModule.ParamsFor(d).PhiPrice(r);
        return cap == LawParams.NoPriceCap ? L.T("なし") : L.F("相場の{0}倍", Units.Fixed(cap / 10000m, 2, 2));
    }

    // 年度計画の読み出し。渡す世界は GameRun.ReadWorld（期が開いていれば World・閉じた後は PendingWorld）
    public static FiscalPlanView PlanOf(WorldState s) => s == null ? null : FiscalPlanView.Read(s);

    // 解職の議案の採決。渡す世界は GameRun.ReadWorld に対して行う（GameRun.ResolveDismissal から呼ぶ）
    public static DismissalResult ResolveDismissal(WorldState s) => GovernanceFlow.ResolveDismissal(s);

    // 開発用の口（debugdismiss）。Core の FiscalPlanFixtures を呼ぶだけで、Dismissed は直接立てない
    public static bool ForceDismissalMotion(WorldState s) => s != null && FiscalPlanFixtures.ForceDismissalMotion(s);

    // 終わりの道の値（期末の加入者は万人・現金は旧い億。CoreLoop の新聞の換算と同じ）
    public static float SubscribersManOf(WorldState s) => ToMan(PlayerSubscribers(s));

    // 画面に出す全社加入者数（万人）。州別の加入者は Core に無いため、州の画面でも全社値と明記して使う。
    public static string SubscribersManTextOf(WorldState s) => s == null ? "—" : SubscribersManOf(s).ToString("0.0", CultureInfo.InvariantCulture);

    // Godot の SnapshotBuilder と同じ WorldState.RatingArr の表記（見通しは Core に無いため付けない）。
    public static string RatingTextOf(WorldState s) => s == null ? "—" : s.RatingArr[Player].ToString();

    // 格付の算出根拠（FR-719）。記録した格付は T10 の時点の値なので、今の状態から引いた内訳は「今の数字なら」として分けて出す。
    // 強さの語は S&P 2012 の段（Excellent…Vulnerable／Minimal…Highly Leveraged）の訳。
    private static readonly string[] BusinessWords = { L.T("脆弱"), L.T("弱い"), L.T("普通"), L.T("良好"), L.T("強い"), L.T("卓越") };
    private static readonly string[] FinancialWords = { L.T("非常に重い"), L.T("かなり重い"), L.T("重い"), L.T("中程度"), L.T("軽い"), L.T("ごく軽い") };

    // 格付の内訳（情報の画面の目盛り）。デフォルト中・債務超過は表の外なので null（文の RatingBasisTextOf を出す）
    public static CreditRating.Breakdown? RatingBasisOf(WorldState s)
    {
        if (s == null || s.RatingArr[Player] == Rating.D) return null;
        var b = CreditRating.Explain(s, Player);
        return b.Insolvent ? null : b;
    }

    public static string BusinessWordOf(int level) => BusinessWords[level];

    public static string FinancialWordOf(CreditRating.Breakdown b) => !b.SponsorCapped ? FinancialWords[b.Financial] : L.F("{0}（上場前）", FinancialWords[b.Financial]);

    public static string RatingBasisTextOf(WorldState s)
    {
        if (s == null) return "—";
        if (s.RatingArr[Player] == Rating.D) return L.T("デフォルト中のため表の外");
        var b = CreditRating.Explain(s, Player);
        if (b.Insolvent) return L.T("債務超過のため表の外で CCC");
        // 地図・情報のシェアと同じ小数 1 桁の四捨五入（整数の切り捨てでは 33.9% が 33% に見えた）
        var share = BpsText(b.ShareBps);
        var margin = b.MarginBps.HasValue ? BpsText(b.MarginBps.Value).Replace("-", "−") : "—";
        return L.F("今の数字なら 事業 {0}（シェア {1}・利益率 {2}）× 財務 {3} → {4}", BusinessWords[b.Business], share, margin, (!b.SponsorCapped ? FinancialWords[b.Financial] : L.F("{0}（上場前）", FinancialWords[b.Financial])), b.Rating);
    }

    private static string BpsText(long bps) => System.Math.Round(bps / 100m, 1, System.MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    // Godot の SnapshotBuilder.LicenseFirstMilestone と同じ全国人口加重カバー率。bp は Godot の Fmt.BpAsPct と同じ小数 2 桁で出す。
    public static string NationalCoverageTextOf(WorldState s)
        => s == null ? "—" : (LicenseRules.NationalCoverageBp(s, Player) / 100m).ToString("0.00", CultureInfo.InvariantCulture) + "%";

    public static float CashOkuOf(WorldState s) => ToOku(s.Cash[Player].Raw);

    // 情報・統計の市場の表が読む値（タスク 20261105-53f7ad74）。集計は Concentration のまま、表示の字は InfoView が作る
    public static bool CompanyActiveOf(WorldState s, int company) => s.CompaniesArr[company].Active;

    // 市場×会社の presence。製品の規則から免許の条件だけを外したもの（SubscriberChoice.CoverageOnly と同じ閾値）
    public static bool CoverageMeetsOf(WorldState s, int company, int market)
        => Concentration.CoverageMeetsThreshold(s, company, market, new PresenceRule(PresenceRule.PresenceCovThresholdBp, true, false));

    public static long SubsInMarketOf(WorldState s, int company, int market) => Concentration.SubsInMarket(s, company, market);

    public static long MarketTotalSubsOf(WorldState s, int market) => Concentration.MarketTotalSubs(s, market);

    // 市場×会社の料金（3 区分の P を SubN で重みづけた平均・CU）。加入者が 0 のときは false
    public static bool TryWeightedPriceCuOf(WorldState s, int company, int market, out double cu)
    {
        double weighted = 0;
        long subs = 0;
        for (var seg = 0; seg < Dim.Segments; seg++)
        {
            var k = WorldState.IdxCMS(company, market, seg);
            weighted += (double)s.P[k].Raw * s.SubN[k];
            subs += s.SubN[k];
        }
        cu = subs > 0 ? weighted / subs : 0;
        return subs > 0;
    }

    // 年度計画の値の換算。Core の固定小数（Fx の生の値）は 1 を Fx.OneRaw として数える。営業利益の生の値（CU）は旧い億
    public static double FxValueOf(long raw) => raw / (double)Fx.OneRaw;

    public static float OkuOf(long cu) => ToOku(cu);

    // 解職の理由の数字（GS §1.3 の 3 経路）。画面と GameRunCheck（v）が同じ値を使う。並べるだけで、下回ったとは書かない
    // 経路 A の達成度は閉じた年度の柱（GameRun.ClosedYearPillarsOf）から出す。無いとき（開発用の強制議案・ギャラリー）は「—」
    public static string ReasonFigures(WorldState s, int reason, FiscalPillarView[] closedYearPillars)
    {
        if (s == null) return string.Empty;
        if (reason == AnnualReview.ReasonDistrust)
        {
            if (closedYearPillars == null) return L.T("達成度 —");
            var parts = new List<string>();
            foreach (FiscalPillarView pillar in closedYearPillars)
                parts.Add(AppHeader.PillarName(pillar.Id) + " " + (pillar.ForecastValid ? PercentOf(pillar.Achievement) + "%" : "—"));
            return L.F("達成度 {0}", string.Join(L.Sep, parts));
        }
        if (reason == AnnualReview.ReasonLoss)
        {
            var window = LossWindowOf(s);
            return L.F("直近3年度の営業利益 {0}・{1}・{2}／{3}年度の通算 {4}", OkuText(window.Latest), OkuText(window.Previous), OkuText(window.Oldest), window.Span, OkuText(window.Total));
        }
        if (reason == AnnualReview.ReasonCash)
            return L.F("使える現金 {0}／営業費用の0.75四半期分 {1}", OkuText(UsableCashOf(s)), OkuText(Cost075Cu(s)));
        return string.Empty;
    }

    // 画面に出す達成度（整数の %・切り捨て）。Core は a.Raw < 80 × Fx.OneRaw で未達を決めるので、同じ向きに切り捨てる（四捨五入すると 79.6% が 80% と出て、判定の「80 未満」と食い違う）
    public static int PercentOf(Fx achievement) => (int)(achievement.Raw / Fx.OneRaw);

    // 営業利益（back = 1 は直近の期）。経路 B の年度の値（OperatingYearCu）の元
    public static long OperatingIncomeCu(WorldState s, int back) => Sr.Read(s, Sr.C8_OperatingIncome, back);

    // 外に出す営業利益（報告の値・misconduct.md §10）。back 期前の報告の差は、直近 back 期の合計と back−1 期の合計の差で取る。
    // 今の年度より前の差は Core が年度替わりで消すので、取れない期は実績のまま（差 0）。経路 B の判定と理由の数字（LossWindowOf）は Core が実績で測るので、こちらを通さない
    public static long ReportedOperatingIncomeCu(WorldState s, int back) =>
        OperatingIncomeCu(s, back) + Misconduct.ReportedAdjustment(s, back).Ebitda - (back > 1 ? Misconduct.ReportedAdjustment(s, back - 1).Ebitda : 0);

    // 経路 B の窓: 直近 3 年度の営業損益（新しい順）と、直近 Span 年度の通算。Span は完了年度数と 5 の小さい方。
    // 根拠: docs/governance/goal-system.md §1.3（営業赤字の段落）。Core の AnnualReview.AnnualLoss と同じ窓（同じ年度を見る）
    public static (long Latest, long Previous, long Oldest, long Total, int Span) LossWindowOf(WorldState s)
    {
        var plan = PlanOf(s);
        var completed = plan != null && plan.LastClosedValid ? plan.LastClosedYearIndex : 0;
        var span = completed < LossWindowYears ? completed : LossWindowYears;
        long total = 0;
        for (var back = 0; back < span; back++) total += OperatingYearCu(s, back);
        return (OperatingYearCu(s, 0), OperatingYearCu(s, 1), OperatingYearCu(s, 2), total, span);
    }

    // 年度の営業損益（back = 0 は直近に閉じた年度）。4 四半期の和
    private static long OperatingYearCu(WorldState s, int back)
    {
        long total = 0;
        for (var b = 1; b <= 4; b++) total += OperatingIncomeCu(s, back * 4 + b);
        return total;
    }

    // 営業費用の 0.75 期分（直近 1 期の営業費用 × SafeCashQuarters4 / 4）。経路 C の元（AnnualReview の Below と同じ比べ方）
    public static long Cost075Cu(WorldState s) => Sr.Read(s, Sr.C6_OperatingExpense, 1) * FiscalPlanParams.SafeCashQuarters4 / 4;

    // 使用可能現金＝現金から稟議の確保額（Reservations の Cash）を引いた額（0 未満は 0）。Core の StarterTemplates.UsableCash と同じ式（あちらは internal）
    public static long UsableCashOf(WorldState s)
    {
        long reserved = 0;
        for (var i = 0; i < s.Governance.Reservations.Count; i++) reserved += s.Governance.Reservations[i].Cash.Raw;
        var usable = s.Cash[Player].Raw - reserved;
        return usable < 0 ? 0 : usable;
    }

    // 金額の字（単位つき・画面と同じ丸め）
    // 根拠: タスク 20261109-83c7a715（F8）。旧い億は Money.Show で直す（新聞と同じ換算）
    public static string OkuText(long cu) => L.F("{0}ドル", Money.ShowCu(cu));

    // 画面に出る金額を億ドルの数に（1 万ドルに丸めた値）。経路 C は画面の数で比べる
    public static double OkuPrintedOf(long cu) => (double)((decimal)Money.RoundShown(OkuOf(cu)) * Money.LegacyCuPerOku / Money.CuPerOku);

    // 閉じた期の世界（開いた期・閉じた後・命令を入れない世界・拒否の件数）から、新聞に出す値を作り、ログの 1 行を残す
    public static Result Summarize(WorldState opening, WorldState next, WorldState baseline, int rejected, string key)
    {
        var cashBeforeCu = opening.Cash[Player].Raw;
        var cashAfterCu = next.Cash[Player].Raw;
        var subsBefore = PlayerSubscribers(opening);
        var subsAfter = PlayerSubscribers(next);
        var subsBaseline = PlayerSubscribers(baseline);
        var cfOperating = next.CfAcc[CfIndex(CfSectionId.Operating)].Raw;
        var cfInvesting = next.CfAcc[CfIndex(CfSectionId.Investing)].Raw;
        var cfFinancing = next.CfAcc[CfIndex(CfSectionId.Financing)].Raw;
        var capexPaidCu = -cfInvesting;
        var extraAdCu = ExtraAdvertisingCu(opening, next);
        _lastLine = "[core-loop] key=" + key + " cash_before=" + cashBeforeCu + " cash_after=" + cashAfterCu
            + " subs_before=" + subsBefore + " subs_after=" + subsAfter
            + " cf_op=" + cfOperating + " cf_inv=" + cfInvesting + " cf_fin=" + cfFinancing
            + " rejected=" + rejected
            + " subs_baseline=" + subsBaseline + " capex_paid=" + capexPaidCu + " extra_ad=" + extraAdCu;
        Debug.Log(_lastLine);
        return new Result(ToOku(cashBeforeCu), ToOku(cashAfterCu), ToMan(subsBefore), ToMan(subsAfter),
            rejected,
            ToMan(subsBaseline), ToOku(capexPaidCu), ToOku(extraAdCu));
    }

    private static long PlayerSubscribers(WorldState s)
    {
        long total = 0;
        for (var m = 0; m < Dim.Markets; m++)
            for (var segment = 0; segment < Dim.Segments; segment++)
                total += s.SubN[WorldState.IdxCMS(Player, m, segment)];
        return total;
    }

    // 広告費率の変化の分（閉じた後の率と期首の率の差を、閉じた後の売上で換算する）
    private static long ExtraAdvertisingCu(WorldState opening, WorldState next)
    {
        var salesCu = -next.PlAcc[Player * Dim.PlItems + ChartOfAccounts.PlIndex(Account.P01_Revenue)].Raw;
        return AdvertisingCostCu(salesCu, next.AdBudget[Player].Raw) - AdvertisingCostCu(salesCu, opening.AdBudget[Player].Raw);
    }

    // BusinessEconomy の広告費と同じ式（売上 × 広告費率 ÷ 10000 の切り上げ）
    private static long AdvertisingCostCu(long salesCu, long rateBps) =>
        salesCu > 0 && rateBps > 0 ? Round.Ceil(new Carrier.Core.Model.Money(salesCu), rateBps, BpsScale).Raw : 0L;

    private static float ToOku(long cu) => Money.OkuLegacy(cu);

    private static float ToMan(long persons) => (float)(persons / (double)PersonsPerManWan);

    private static int CfIndex(int section) => Player * Dim.CfSections + section;
}
