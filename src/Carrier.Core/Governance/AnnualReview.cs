using System;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 年度計画の判定・取締役の信任・解職議案の発議（docs/core/fiscal-plan.md）。
    /// Step は GovernanceFlow.RunQuarter の末尾で 1 四半期に 1 回だけ呼ぶ。履歴 Sr は「back = 1 が今閉じた四半期」で読む。
    /// </summary>
    public static class AnnualReview
    {
        public const int VerdictAchieved = 0, VerdictMarginal = 1, VerdictMiss = 2;
        // 発議の理由。A 年度計画の連続未達×不信・B 営業赤字（年度の積み重ね）・C 使用可能現金が営業費用の 0.75 期分未満・D 裏の手の重大な発覚（Misconduct が出す。票は A と同じ数え方）。
        public const int ReasonNone = 0, ReasonDistrust = 1, ReasonLoss = 2, ReasonCash = 3, ReasonScandal = 4;
        private const int Player = 0;

        public static void EnsureInitialized(WorldState s)
        {
            FiscalPlanState f = s.FiscalPlan;
            if (f.PlanInitialized) return;
            f.PlanInitialized = true;
            f.PlanYearIndex = 0;
            f.PlanQuarter = 0;
            // 始まりの前の 4 期の償却は残っていないので、直近の期の償却を 4 期分として慣らしの年の基準に使う
            for (int k = 0; k < 4; k++) f.DaQuarter[k] = DepreciationOf(s);
            var x = new long[FiscalPlanState.PillarSlots];
            var valid = new bool[FiscalPlanState.PillarSlots];
            Measure(s, 4, x, valid);
            SetPlan(f, s, x, training: true);
            for (int d = 0; d < FiscalPlanState.Directors; d++)
            {
                long jitter = Carrier.Core.Rng.Rng.DrawBelow((ulong)s.MasterSeed, Carrier.Core.Rng.StreamId.WorldGen, d, 0, 0,
                    FiscalPlanParams.TrustPurposeId, FiscalPlanParams.TrustInitJitterBound) - FiscalPlanParams.TrustInitJitter;
                f.DirectorTrust[d] = Fx.FromInt(FiscalPlanParams.InitialTrust(d) + jitter);
            }

            f.ListedBonusGiven = s.CompaniesArr[Player].Listed;
            RefreshStage(f);
        }

        public static void Step(WorldState next)
        {
            FiscalPlanState f = next.FiscalPlan;
            if (!f.PlanInitialized) EnsureInitialized(next);
            if (f.Dismissed || f.MotionPending) return;
            int y = f.PlanYearIndex, q = f.PlanQuarter;
            bool training = y == 0;
            ShowcaseTermState? showcase = next.ShowcaseTerm;
            FiscalPillarView[]? midterm = showcase?.MidtermPillars;
            bool finalYear = midterm == null || f.PlanCycleYear == FixedBaseYears;
            f.LastClosedPlanYearIndex = y;
            f.LastClosedPlanQuarter = q;
            f.LastMotionValid = false;
            f.DaQuarter[q] = DepreciationOf(next);

            long inc1 = Sr.Read(next, Sr.C8_OperatingIncome, 1);
            if (midterm != null)
            {
                // 中計は最終年度の値で測る（実在の中計の形・判断 20261123-027be342）。X は今の年度の累計で、年度の初めに 0 に戻す
                if (q == 0)
                    for (int i = 0; i < midterm.Length; i++) midterm[i].X = 0;
                midterm[0].X += Sr.Read(next, Sr.C7_Revenue, 1) + (next.Misconduct?.ReportedRevenueDelta[q] ?? 0);
                midterm[1].X += inc1 + f.DaQuarter[q] + (next.Misconduct?.ReportedEbitdaDelta[q] ?? 0);
            }
            long cost1 = Sr.Read(next, Sr.C6_OperatingExpense, 1);
            long usable = StarterTemplates.UsableCash(next);
            // 創業から始めた会社の立ち上げ期は、網を建てる間の赤字を減点・警告・経路 B の理由にしない（FoundingStart.LaunchGraceYears の根拠）。現金の不足は今のまま見る
            bool grace = Economy.FoundingStart.ClosedQuarterInLaunchGrace(next);
            bool loss1 = inc1 < 0 && !grace;
            bool annualLoss = false;
            bool cashLow075 = Below(usable, cost1, FiscalPlanParams.SafeCashQuarters4);
            bool cashLow1 = Below(usable, cost1, FiscalPlanParams.WarnCashQuarters4);

            int delta = (loss1 ? FiscalPlanParams.QuarterLoss : 0) + (cashLow075 ? FiscalPlanParams.QuarterCashLow : 0);
            if (next.CompaniesArr[Player].Listed && !f.ListedBonusGiven)
            {
                delta += FiscalPlanParams.ListedBonus;
                f.ListedBonusGiven = true;
            }

            var x = new long[FiscalPlanState.PillarSlots];
            var valid = new bool[FiscalPlanState.PillarSlots];
            int verdict = -1;
            bool resetBase = false;
            if (q == 3)
            {
                Measure(next, 4, x, valid);
                bool allAchieved = true, anyMiss = false;
                int missCount = 0, achievedCount = 0;
                bool roeMissed = false;
                int judged = 0;
                for (int i = 0; finalYear && i < f.PillarCount; i++)
                {
                    if (midterm == null && !valid[i]) continue;
                    judged++;
                    Fx a = midterm == null
                        ? Achievement(f.PlanPillarId[i], x[i], f.PlanB[i], f.PlanT[i])
                        : Achievement(midterm[i].Id, midterm[i].X, midterm[i].B, midterm[i].T);
                    if (midterm != null)
                    {
                        midterm[i].Achievement = a;
                        midterm[i].ForecastValid = true;
                    }
                    // 法定の義務の負担を外因に数える（長い世界の EBITDA の柱・goal-system.md §1.2）
                    if (midterm == null && a.Raw < PercentRaw(FiscalPlanParams.MissBelow) && DutyExcused(next, f.PlanPillarId[i], x[i], f.PlanT[i])) a = new Fx(PercentRaw(FiscalPlanParams.MissBelow));
                    if (a.Raw < PercentRaw(FiscalPlanParams.AchievedAt)) allAchieved = false; else achievedCount++;
                    if (a.Raw < PercentRaw(FiscalPlanParams.MissBelow))
                    {
                        anyMiss = true;
                        missCount++;
                        if (f.PlanPillarId[i] == FiscalPlanParams.PillarRoe) roeMissed = true;
                    }
                }

                // 測れない柱（稼働中の全社の加入者が 0 以下など）は判定から外す。全部測れなければ判定なし（連続未達・信任の年度の差分を動かさない）。
                if (judged > 0)
                {
                    if (midterm != null) showcase!.LastMidtermPillars = midterm;
                    // 長い世界（通常版）の柱 3 本: 1 本だけが 80 未満で、残り 2 本が 100 以上、または未達の 1 本が ROE（残り 2 本は 80 以上）で、安全条件を保った年はぎりぎり（goal-system.md §1.2・k12）
                    if (anyMiss && !cashLow075 && midterm == null && LongWorld(next) && judged == 3 && missCount == 1 && (achievedCount == 2 || roeMissed)) anyMiss = false;
                    // 柱の未達（安全条件だけの未達を除く）の次の年度は b を実績で取り直す（慣らしの年を除く・goal-system.md §1.2・k12）
                    resetBase = anyMiss && !training && midterm == null && LongWorld(next);
                    verdict = anyMiss || cashLow075 ? VerdictMiss : allAchieved ? VerdictAchieved : VerdictMarginal;
                    if (next.Misconduct != null)
                        Misconduct.NoteYear(next, y, verdict, verdict == VerdictAchieved ? TrueVerdict(next, f, midterm, finalYear, cashLow075) : verdict, training, midterm == null && !training, f.MissStreak);
                    // 年度の信任の差分は柱の達成度だけから決める。安全条件の違反だけで未達になった年（柱は全部達成）は 0（四半期の減点が既に入る）。
                    // 慣らしの年の未達では下げない（7年度の未達で 2 人が解職の賛成の線に乗ったまま 8年度に入った・判断 20261205-9e72ba8d の 2）。達成・ぎりぎり・四半期の減点・懸念の知らせは今のまま
                    if (!(cashLow075 && allAchieved))
                        delta += anyMiss ? (training ? 0 : FiscalPlanParams.YearMiss) : allAchieved ? FiscalPlanParams.YearAchieved : FiscalPlanParams.YearMarginal;
                }
            }

            Fx max = Fx.FromInt(100);
            for (int d = 0; d < FiscalPlanState.Directors; d++)
            {
                Fx v = f.DirectorTrust[d] + Fx.Mul(Fx.FromInt(delta), FiscalPlanParams.SensitivityOf(d), Rounding.Nearest);
                f.DirectorTrust[d] = v < Fx.Zero ? Fx.Zero : v > max ? max : v;
            }

            int distrust = CountAtMost(f, FiscalPlanParams.TrustDistrust);
            int reason = ReasonNone;
            if (q == 3)
            {
                f.LastVerdict = verdict;
                // 中計の途中の年度末は、閉じた年度の値から最終年度の見込みを取り直して懸念を残す（Opus のレビュー P3-B）
                f.ConcernForecast = midterm != null && !finalYear && MidtermConcern(midterm, f.PlanCycleYear, QuartersPerYear);
                // 1 年目（慣らしの年）も判定はして JudgedYears に数える（結果を見せる）が、未達は勝ち負けの入力の MissedYears に数えない。
                // 7年度は決裁と関係なく未達になり誰も勝てなかった（判断 20261205-6efa2912 の A）。連続未達と予告も 1 年目を外す（判断 20261118-77c7ec16 の A）
                if (verdict >= 0 && midterm == null)
                {
                    f.JudgedYears++;
                    if (verdict == VerdictMiss && !training) f.MissedYears++;
                }
                if (!training && verdict >= 0)
                {
                    bool hadNotice = f.NoticeLevel >= 2;
                    if (verdict == VerdictAchieved)
                    {
                        f.MissStreak = 0;
                        f.NoticeLevel = 0;
                        f.NoticeYearIndex = -1;
                    }
                    else if (verdict == VerdictMiss)
                    {
                        // 予告も議案も、その年度が未達のときだけ（ぎりぎりの年は数えず出さない・goal-system.md §1.3 の人の答え・fiscal-plan.md）
                        if (f.MissStreak < 2) f.MissStreak++;
                        if (f.MissStreak >= 1 && !hadNotice && distrust >= FiscalPlanParams.NoticeAnyDirectors)
                        {
                            f.NoticeLevel = 2;
                            f.NoticeYearIndex = y;
                        }
                        else if (f.MissStreak >= 2 && hadNotice && distrust >= FiscalPlanParams.MotionAMajority)
                        {
                            reason = ReasonDistrust;
                        }
                    }
                    else if (hadNotice)
                    {
                        // 予告中の年度がぎりぎりなら予告を解き、連続未達は残す（予告は次の年度末の判定まで・goal-system.md §1.3）
                        f.NoticeLevel = 0;
                        f.NoticeYearIndex = -1;
                    }

                    if (f.NoticeLevel == 3) f.NoticeLevel = 2;
                }
            }
            else if (q == 0)
            {
                f.ConcernForecast = midterm != null && MidtermConcern(midterm, f.PlanCycleYear, 1);
            }
            else
            {
                bool concern = false;
                if (midterm == null)
                {
                    Measure(next, q + 1, x, valid);
                    for (int i = 0; i < f.PillarCount; i++)
                        if (valid[i] && Achievement(f.PlanPillarId[i], x[i], f.PlanB[i], f.PlanT[i]).Raw < PercentRaw(FiscalPlanParams.MissBelow)) concern = true;
                }
                else
                {
                    foreach (FiscalPillarView pillar in midterm)
                        if (ForecastMidterm(pillar, f.PlanCycleYear, q + 1).Achievement.Raw < PercentRaw(FiscalPlanParams.MissBelow)) concern = true;
                }
                f.ConcernForecast = concern;
                if (!training && finalYear && q == 2 && f.NoticeLevel == 2 && concern) f.NoticeLevel = 3;
            }

            // 経路 B は年度末（q==3）に、完了年度の営業損益（4 四半期の和）で判定する。四半期の警告は前提にしないが、
            // 前の年度末に取り直した予告（LossConcern）が残っていることが要る（予告なしには議案を出さない）。判定のあとで予告を取り直す。
            // 経路 C（現金）は従来どおり毎四半期・警告が前の四半期から立っていることが要る。
            // 経路 B の窓は立ち上げ期の後の年度だけ（立ち上げ期の赤字が明けた直後の窓に入り、黒字に転じても議案が出た・20261208-0bdcbdf0 のレビュー P2-2）
            int lossYears = Economy.FoundingStart.YearsAfterGrace(next, y);
            if (q == 3 && lossYears >= PathBMinYears && !grace) annualLoss = f.LossConcern && AnnualLoss(next, lossYears);
            if (q == 3) f.LossConcern = !grace && LossForecast(next, lossYears);
            if (!training && reason == ReasonNone)
            {
                if (f.FundWarnActive && cashLow075 && f.CooldownC == 0) reason = ReasonCash;
                else if (annualLoss && f.CooldownB == 0) reason = ReasonLoss;
            }

            f.FundWarnActive = loss1 || cashLow1;
            if (reason != ReasonNone) IssueMotion(f, reason);
            if (f.CooldownB > 0) f.CooldownB--;
            if (f.CooldownC > 0) f.CooldownC--;

            if (q == 3)
            {
                f.PlanYearIndex = y + 1;
                f.PlanQuarter = 0;
                SetPlan(f, next, x, training: false, resetBase);
            }
            else
            {
                f.PlanQuarter = q + 1;
            }

            RefreshStage(f);
        }

        internal const int FixedBaseYears = 3;
        internal const int QuartersPerYear = 4;
        private const int PathBMinYears = 3;
        private const int PathBWindowYears = 5;

        // 経路 B の根拠: new-entrant-carriers.md §4（3 期連続赤字、または過去 5 期の通算がマイナス）。「期」はゲームの年度に当てた。
        // 完了年度 n 個（n ≥ 3）のうち、直近 3 年度の営業損益がすべて負、または直近 min(5, n) 年度の和が負。
        private static bool AnnualLoss(WorldState s, int n)
        {
            int span = n < PathBWindowYears ? n : PathBWindowYears;
            long total = 0;
            bool lastThreeAllLoss = true;
            for (int k = 0; k < span; k++)
            {
                long yearIncome = 0;
                for (int b = 1; b <= 4; b++) yearIncome += Sr.Read(s, Sr.C8_OperatingIncome, k * 4 + b);
                total += yearIncome;
                if (k < PathBMinYears && yearIncome >= 0) lastThreeAllLoss = false;
            }

            return lastThreeAllLoss || total < 0;
        }

        private static long YearIncome(WorldState s, int yearsBack)
        {
            long t = 0;
            for (int b = 1; b <= 4; b++) t += Sr.Read(s, Sr.C8_OperatingIncome, yearsBack * 4 + b);
            return t;
        }

        // 経路 B の予告: 次の年度末に、次の年度が赤字なら AnnualLoss が成り立つ状態か。完了年度 n（現在の年度を含む）が 2 以上のとき、
        // (a) 直近 2 年度がともに赤字、または (b) 次の窓（min(5, n+1) 年度）に残る直近 min(5, n+1)−1 年度の和が 0 以下。
        private static bool LossForecast(WorldState s, int n)
        {
            if (n < PathBMinYears - 1) return false;
            if (YearIncome(s, 0) < 0 && YearIncome(s, 1) < 0) return true;
            int span = (n + 1 < PathBWindowYears ? n + 1 : PathBWindowYears) - 1;
            long sum = 0;
            for (int k = 0; k < span; k++) sum += YearIncome(s, k);
            return sum <= 0;
        }

        public static void IssueMotion(FiscalPlanState f, int reason)
        {
            int yes = CountAtMost(f, FiscalPlanParams.TrustAgainst);
            f.MotionPending = true;
            f.MotionReason = reason;
            f.MotionYes = yes;
            f.MotionNo = FiscalPlanState.Directors - yes;
            f.MotionIssuedCount++;
            RefreshStage(f);
        }

        public static void RefreshStage(FiscalPlanState f)
        {
            f.DismissalStage = f.MotionPending ? 4
                : f.NoticeLevel >= 2 ? f.NoticeLevel
                : f.ConcernForecast || f.FundWarnActive || f.LossConcern ? 1
                : 0;
        }

        public static int CountAtMost(FiscalPlanState f, int threshold)
        {
            Fx limit = Fx.FromInt(threshold);
            int n = 0;
            for (int d = 0; d < FiscalPlanState.Directors; d++)
                if (f.DirectorTrust[d] <= limit) n++;
            return n;
        }

        // 達成度 = clip(0, 120, 100 × (x − b) ÷ (t − b))。Fx の百分率で返す。
        public static Fx Achievement(int pillar, long x, long b, long t)
        {
            Int128 den = (Int128)t - (Int128)b;
            Int128 q;
            if (den <= Int128.Zero)
            {
                // 保つ目標（慣らしの年の売上・ROE の上限）: 目標ちょうどで 100、その柱の標準改善幅 1 年分足りないと 0
                long keep = pillar == FiscalPlanParams.PillarRoe ? FiscalPlanParams.RoeStdRaw : (t < 0 ? -t : t) * FiscalPlanParams.RevenueStdOfBPercent / 100;
                if (keep <= 0) keep = 1;
                Int128 hundred = (Int128)100 * (Int128)Fx.OneRaw;
                q = hundred + DivRound.Div(((Int128)x - (Int128)t) * hundred, (Int128)keep, Rounding.Floor);
            }
            else
            {
                Int128 num = ((Int128)x - (Int128)b) * (Int128)100 * (Int128)Fx.OneRaw;
                q = DivRound.Div(num, den, Rounding.Floor);
            }
            Int128 cap = (Int128)PercentRaw(FiscalPlanParams.AchievementCap);
            if (q < Int128.Zero) q = Int128.Zero;
            if (q > cap) q = cap;
            return new Fx((long)q);
        }

        public static long PercentRaw(int percent) => (long)percent * Fx.OneRaw;

        // 柱ごとの「今の x」。n は今年度に経過した四半期数（1〜4）。売上と EBITDA は今年度の和を × 4 ÷ n で年換算し、ROE は直近 4 期の純利益 ÷ 自己資本（pt）。
        // 測れない柱は valid=false・x=0（ROE は自己資本が 0 以下のとき）。
        public static void Measure(WorldState s, int n, long[] x, bool[] valid, bool reported = true)
        {
            long revenue = 0, ebitda = 0;
            if (reported)
            {
                // 年度計画の判定は会社が外に出す報告の値で測る（A1 の報告の差・misconduct.md §10）
                revenue += Misconduct.ReportedDelta(s, n, 0);
                ebitda += Misconduct.ReportedDelta(s, n, 1);
            }
            for (int k = 1; k <= n; k++)
            {
                revenue += Sr.Read(s, Sr.C7_Revenue, k);
                ebitda += Sr.Read(s, Sr.C8_OperatingIncome, k);
            }
            for (int q = 0; q < n; q++) ebitda += s.FiscalPlan.DaQuarter[q];

            valid[0] = true;
            x[0] = Annualize(revenue, n, "AnnualReview.Revenue");
            valid[1] = true;
            x[1] = Annualize(ebitda, n, "AnnualReview.Ebitda");
            long equity = BusinessEconomy.Equity(s, Player).Raw;
            valid[2] = equity > 0;
            x[2] = equity > 0
                ? DivRound.NarrowToInt64(DivRound.Div((Int128)IpoWiring.NetIncome4Of(s, Player).Raw * 100 * Fx.OneRaw, (Int128)equity, Rounding.Floor), "AnnualReview.Roe")
                : 0;
        }

        // 報告の差を除いた本当の値での年度末の判定（達成・ぎりぎり・未達。年度末の判定が達成のとき、差のおかげかを見る）。通常の判定と同じ決まり
        private static int TrueVerdict(WorldState s, FiscalPlanState f, FiscalPillarView[]? midterm, bool finalYear, bool cashLow075)
        {
            var x = new long[FiscalPlanState.PillarSlots];
            var valid = new bool[FiscalPlanState.PillarSlots];
            Measure(s, QuartersPerYear, x, valid, false);
            bool allAchieved = true, anyMiss = false;
            for (int i = 0; finalYear && i < f.PillarCount; i++)
            {
                if (midterm == null && !valid[i]) continue;
                Fx a = midterm == null
                    ? Achievement(f.PlanPillarId[i], x[i], f.PlanB[i], f.PlanT[i])
                    : Achievement(midterm[i].Id, midterm[i].X - Misconduct.ReportedDelta(s, QuartersPerYear, i), midterm[i].B, midterm[i].T);
                if (a.Raw < PercentRaw(FiscalPlanParams.AchievedAt)) allAchieved = false;
                if (a.Raw < PercentRaw(FiscalPlanParams.MissBelow)) anyMiss = true;
            }
            return anyMiss || cashLow075 ? VerdictMiss : allAchieved ? VerdictAchieved : VerdictMarginal;
        }

        private static long Annualize(long sum, int n, string what)
            => DivRound.NarrowToInt64(DivRound.Div((Int128)sum * 4, (Int128)n, Rounding.Floor), what);

        private static bool MidtermConcern(FiscalPillarView[] midterm, int cycleYear, int quarters)
        {
            foreach (FiscalPillarView pillar in midterm)
                if (ForecastMidterm(pillar, cycleYear, quarters).Achievement.Raw < PercentRaw(FiscalPlanParams.MissBelow)) return true;
            return false;
        }

        // 最終年度の見込み = 今の年度の値の年換算（X × 4 ÷ 経過した四半期）＋ 残りの年度 × 1 年あたりの伸び（(T − B) ÷ 3）。
        // 中計の年度ごとの計画値（B ＋ 伸び × 年度）と今の年度の年換算を比べるのと同じ向き。cycleYear は中計の何年目か（1〜3）
        internal static FiscalPillarView ForecastMidterm(FiscalPillarView pillar, int cycleYear, int quarters)
        {
            pillar.ForecastValid = quarters > 0;
            if (quarters > 0)
            {
                int remaining = FixedBaseYears - (cycleYear < 1 ? 1 : cycleYear > FixedBaseYears ? FixedBaseYears : cycleYear);
                long annual = Annualize(pillar.X, quarters, "AnnualReview.MidtermForecast");
                long rest = DivRound.NarrowToInt64(
                    DivRound.Div((Int128)(pillar.T - pillar.B) * remaining, (Int128)FixedBaseYears, Rounding.Floor),
                    "AnnualReview.MidtermForecastRest");
                long forecast = annual + rest;
                pillar.X = forecast;
                pillar.Achievement = Achievement(pillar.Id, forecast, pillar.B, pillar.T);
            }
            else pillar.X = pillar.B;
            return pillar;
        }

        // その期の償却（設備の減価償却 P06＋免許の償却 P07）。PlAcc は直近の期の損益で、費用は借方の正
        public static long DepreciationOf(WorldState s)
        {
            int pl = Player * Dim.PlItems;
            return (s.PlAcc[pl + ChartOfAccounts.PlIndex(Account.P06_DepreciationEquipment)]
                  + s.PlAcc[pl + ChartOfAccounts.PlIndex(Account.P07_AmortizationLicense)]).Raw;
        }

        // 長い世界（通常版）の決まり（ぎりぎりの拡張・未達の翌年度の b の取り直し）を使う世界か
        private static bool LongWorld(WorldState s) => !s.ShowcaseTermEnabled && s.FoundedTick >= 0;

        // 基準 b は計画の時点で固定する: 3 年度ごと（長い世界は柱が未達だった年度の次も）に b0 を測り直し、t = b0 + k × 標準幅（k は周期内の年度 1〜3）。慣らしの年は固定の外で、売上 1 本の保つ目標（t = b）。
        // 根拠: target-ratcheting.md（毎年の基準の改定＝ラチェットの弊害）。限界は rationale.md。
        private static void SetPlan(FiscalPlanState f, WorldState s, long[] x, bool training, bool resetBase = false)
        {
            bool listed = s.CompaniesArr[Player].Listed;
            bool midterm = s.ShowcaseTermEnabled && f.PlanYearIndex >= ShortTerm.ShowcaseCheckpointPeriods / QuartersPerYear;
            f.PillarCount = training ? FiscalPlanParams.TrainingPillars : listed && !midterm ? 3 : 2;
            bool newCycle = false;
            if (!training)
            {
                newCycle = f.PlanCycleYear == 0 || f.PlanCycleYear >= FixedBaseYears || resetBase;
                f.PlanCycleYear = newCycle ? 1 : f.PlanCycleYear + 1;
            }

            for (int i = 0; i < FiscalPlanState.PillarSlots; i++)
            {
                if (i >= f.PillarCount)
                {
                    f.PlanPillarId[i] = 0;
                    f.PlanB[i] = 0;
                    f.PlanT[i] = 0;
                    continue;
                }

                f.PlanPillarId[i] = i + 1;
                if (training)
                {
                    f.PlanB[i] = x[i];
                    f.PlanT[i] = x[i];
                    continue;
                }

                bool rebased = newCycle || f.PlanFixedBase[i] == 0;
                if (rebased) f.PlanFixedBase[i] = x[i];
                f.PlanB[i] = f.PlanFixedBase[i];
                // 周期の 1 年目は標準幅の半分（8年度の +20%・+15% は考えて遊んでも 3 局中 0〜1 局しか届かなかった・判断 20261205-9e72ba8d の 3）。2・3 年目は 2・3 倍のまま
                long step = StandardStep(s, i + 1, f.PlanFixedBase[i]);
                // 長い世界は周期の中で幅を広げない（シェアを落とすほど翌年の目標が上がるのを止める・fiscal-plan.md）。保存の型を変えないため前の年の t から周期の初めの幅を逆算する（1 年目の t は半分の切り捨てなので +1）
                long prev = f.PlanT[i] - f.PlanFixedBase[i];
                if (!s.ShowcaseTermEnabled && !rebased && i + 1 != FiscalPlanParams.PillarRoe && prev > 0)
                {
                    long cap = f.PlanCycleYear == 2 ? 2 * prev + 1 : prev / (f.PlanCycleYear - 1);
                    if (step > cap) step = cap;
                }
                f.PlanT[i] = CapTarget(i + 1, f.PlanFixedBase[i] + (f.PlanCycleYear == 1 ? step / 2 : f.PlanCycleYear * step));
            }

            if (midterm && newCycle)
            {
                // 中計の目標は開始時に最終年度の値で決め、途中の年度では改定しない（基準は開始時の 1 年の値・目標は基準 ＋ 標準幅 × 3）
                var pillars = new FiscalPillarView[f.PillarCount];
                for (int i = 0; i < f.PillarCount; i++)
                {
                    int pillar = f.PlanPillarId[i];
                    long baseline = f.PlanB[i];
                    pillars[i] = new FiscalPillarView
                    {
                        Id = pillar,
                        B = baseline,
                        T = baseline + FixedBaseYears * StandardStep(s, pillar, f.PlanB[i]),
                    };
                }
                s.ShowcaseTerm!.MidtermPillars = pillars;
            }
        }

        // ROE の目標は上限を超えない。基準が上限以上の年は「上限を保つ」目標になり、t ≤ b になる（Achievement の保つ目標の式）。
        private static long CapTarget(int pillar, long t)
            => pillar == FiscalPlanParams.PillarRoe && t > FiscalPlanParams.RoeTargetCapRaw ? FiscalPlanParams.RoeTargetCapRaw : t;

        public static long StandardStep(WorldState s, int pillar, long b)
        {
            long full;
            long absB = b < 0 ? -b : b;
            if (pillar == FiscalPlanParams.PillarRevenue) full = absB * MatureRateBp(s, FiscalPlanParams.RevenueStdOfBPercent) / 10_000;
            else if (pillar == FiscalPlanParams.PillarRoe) full = FiscalPlanParams.RoeStdRaw;
            else
            {
                long cost4 = 0;
                for (int k = 1; k <= 4; k++) cost4 += Sr.Read(s, Sr.C6_OperatingExpense, k);
                long byB = absB * MatureRateBp(s, FiscalPlanParams.EbitdaStdOfBPercent) / 10_000;
                long byCost = cost4 * FiscalPlanParams.EbitdaStdOfCostPercent / 100;
                full = byB > byCost ? byB : byCost;
            }

            return full > 0 ? full : 1;
        }

        // 長い世界の EBITDA の柱の外因 E（goal-system.md §1.2）: 指定の地域で義務者の地域の粗利の負（売上−単位運用コスト×加入者）の今期の和×4 が、目標との差の 80% 以上か
        public static bool DutyExcused(WorldState s, int pillar, long x, long t)
        {
            if (s.ShowcaseTermEnabled || s.FoundedTick < 0 || pillar != FiscalPlanParams.PillarEbitda || x >= t) return false;
            long n = Economy.BusinessEconomy.SubscriberTotal(s, 0);
            if (n <= 0) return false;
            long unit = Economy.BusinessEconomy.UnitOperatingCostTotal(s, 0).Raw / n;
            System.Span<bool> uso = stackalloc bool[Dim.Markets];
            Law.UsoRules.Designate(s, Law.LawModule.ParamsFor(s.Difficulty), uso);
            long burden = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                if (!uso[m] || StarterTemplates.UsoEntryBlocked(s, m)) continue;
                long rev = 0, subs = 0;
                for (int g = 0; g < Dim.Segments; g++) { int k = WorldState.IdxCMS(0, m, g); rev += s.SubN[k] * s.P[k].Raw; subs += s.SubN[k]; }
                long margin = rev - subs * unit;
                if (margin < 0) burden -= margin;
            }
            return (Int128)burden * 4 * 100 >= (Int128)(t - x) * FiscalPlanParams.DutyExcuseE;
        }

        // b に掛ける率（bp）。長い世界は全国シェアで下げ、MatureStdBp を下回らない（短縮モードは 16 期の測りで決めた率のまま）
        private static long MatureRateBp(WorldState s, int percent)
        {
            long full = percent * 100L;
            if (s.ShowcaseTermEnabled) return full;
            long share = Law.Concentration.NationalShareBp(s, 0);
            long rate = share >= FiscalPlanParams.MatureShareBp ? 0 : full * (FiscalPlanParams.MatureShareBp - share) / FiscalPlanParams.MatureShareBp;
            return rate > FiscalPlanParams.MatureStdBp ? rate : FiscalPlanParams.MatureStdBp;
        }

        // 使用可能現金が営業費用の quarters4/4 期分を割るか。
        private static bool Below(long usable, long cost, int quarters4) => usable * 4 < cost * quarters4;
    }
}
