using System;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.Economy
{
    public static class BusinessEconomy
    {
        /// <summary>自社の倒産（economy.md §6.1「自社の倒産」）: 借入枠を全部使っても現金が負の期が続いた数が倒産の期数に届いた</summary>
        public static bool PlayerBankrupt(WorldState s) => s.NegStreak[0] >= TickPipeline.Tick.BankruptcyStreak;

        /// <summary>自社の倒産の予告（尽きた 1 期目。次の期も尽きたままなら倒産）</summary>
        public static bool PlayerBankruptcyWarned(WorldState s) => s.NegStreak[0] > 0 && s.NegStreak[0] < TickPipeline.Tick.BankruptcyStreak;

        // ── 較正定数のうち 42 §1.10（第 2 波の較正結果。本節が正本）から受領したもの ──
        /// <summary>`c_base` ＝ 5,346 CU／加入者／ティック（42 §1.10 #1）。</summary>
        public const long CBase = 5_346;
        /// <summary>`n_ref` ＝ 2,000,000 人（42 §1.7 #105）［確定］。</summary>
        public const long NRef = 2_000_000;
        /// <summary>
        /// `σ_lab` ＝ 0.283。人件費は単位運用コストの**内数**（31 §8.1 裁定 1）。42 §1.10 #4 の 0.4146 では人件費が売上の 22%・1 人あたり契約 約 1,050 で、
        /// 実在（DT 調整後 15.6%・T-Mobile US 11.1%・移動体専業の契約/人 1,900〜2,300・research/cost-calibration/laborarpu.md）より重かった。
        /// 売上の約 15%・契約/人 約 1,550 に下げ、差は P-05 に残る（r4・c116bda7）
        /// </summary>
        public const long SigmaLabNum = 2830, SigmaLabDen = 10_000;
        /// <summary>広告費の既定（42 §1.10: 360 CU／加入者 ÷ ARPU 9,000 ＝ 4.00%）。#16 `ad_budget` の初期値。</summary>
        public const long AdBudgetDefaultBps = 400;

        public static void Macro(WorldState s)
        {
            Fx eps = StandardNormal(s, StreamId.Macro, 0);
            Fx etaPi = StandardNormal(s, StreamId.Macro, 1);
            Fx zetaZ = StandardNormal(s, StreamId.Macro, 2);

            // c_t − c̄ = ρ1·(c_{t−1} − c̄) + ρ2·(c_{t−2} − c̄) + σ_c·ε_t 、 clamp ±4.00
            long cBarBps = DifficultyParams.CBarBps(s.Difficulty);
            long cPrevDevBps = EconParams.FxToBps(s.C) - cBarBps;
            long cPrev2DevBps = EconParams.FxToBps(s.CPrev) - cBarBps;
            long cDevBps = MacroRates.MulDiv(cPrevDevBps, EconParams.Rho1Num, EconParams.Rho1Den)
                         + MacroRates.MulDiv(cPrev2DevBps, EconParams.Rho2Num, EconParams.Rho2Den)
                         + MacroRates.MulDiv(EconParams.FxToBps(eps), EconParams.SigmaCNum, EconParams.SigmaCDen);
            long cBps = EconParams.Clamp(cDevBps + cBarBps, -EconParams.CClampBps, EconParams.CClampBps);

            // π_t = clamp( π* + φ_π·c_t + σ_π·η_t , 0.00 , 6.00 )
            long piBps = EconParams.PiTargetBps
                       + MacroRates.MulDiv(cBps, EconParams.PhiPiNum, EconParams.PhiPiDen)
                       + MacroRates.MulDiv(EconParams.FxToBps(etaPi), 30, 100);   // σ_π = 0.30
            piBps = EconParams.Clamp(piBps, EconParams.PiMinBps, EconParams.PiMaxBps);

            // z_t = ψ_z·z_{t−1} + σ_z·ζ_t 、 clamp ±1.00
            long zBps = MacroRates.MulDiv(EconParams.FxToBps(s.Z), EconParams.PsiZNum, EconParams.PsiZDen)
                      + MacroRates.MulDiv(EconParams.FxToBps(zetaZ), 15, 100);    // σ_z = 0.15
            zBps = EconParams.Clamp(zBps, -EconParams.ZClampBps, EconParams.ZClampBps);

            s.CPrev = s.C;
            s.C = EconParams.BpsToFx(cBps);
            s.Pi = EconParams.BpsToFx(piBps);
            s.Z = EconParams.BpsToFx(zBps);
        }

        /// <summary>
        /// `N(0,1)` の近似（一様 12 個の和 − 6・Irwin-Hall。`|z| ≤ 6`）。economy.md §3.2 の `ε_t ~ N(0,1)`。
        /// 一様 `[−1,+1)` のままだと標準偏差 0.577 で景気の振れが仕様の約 58% になっていた。
        /// `variable` は ε・η・ζ の別、和の各項は位置由来の drawIndex（C9）。`PriceFormation.Xi` と同じ方式。
        /// </summary>
        private static Fx StandardNormal(WorldState s, StreamId stream, int variable)
        {
            const int N = 12;
            long acc = 0;
            for (int i = 0; i < N; i++)
            {
                ulong u = Rng.Rng.Draw((ulong)s.MasterSeed, stream, s.Tick.Value, variable, 0, 0, i);
                acc += Rng.Rng.ToUnitFx(u).Raw;                  // [0,1)
            }
            return new Fx(checked(acc - 6 * Fx.OneRaw));
        }

        // ══ T4 —— F1 料金収入 ═════════════════════════════════════════════
        /// <summary>
        /// `Σ_{m,g} n_{j,m,g,t} · p_{j,m,g,t}`（31 §8.1 F1）。丸め #1（切り捨て・収入）。
        /// 社ごとに 1 回だけ記帳する（126 セルごとに Post すると LedgerBuffer が溢れる）。
        /// </summary>
        public static void Revenue(WorldState s, LedgerBuffer buf, Money[] revenueOut)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                revenueOut[c] = Money.Zero;
                if (!s.CompaniesArr[c].Active) continue;
                Money rev = Money.Zero;
                for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    int k = WorldState.IdxCMS(c, m, seg);
                    long n = s.SubN[k];
                    if (n <= 0) continue;
                    rev += new Money(n) * s.P[k].Raw;   // 31 §2.1 #1（切り捨て。整数積のため剰余なし）
                }
                revenueOut[c] = rev;
                if (rev.Raw == 0) continue;
                EconomyLedger.PostCash(buf, new EntityId(c + 1), Account.P01_Revenue, rev, FsCode.F1);
            }
        }

        // ══ T7 —— S2 人件費 ═══════════════════════════════════════════════
        /// <summary>
        /// 人件費（P-02。S2）。**単位運用コストの内数**であり別途加算しない（31 §8.1 裁定 1）。
        /// `人件費 = ⌊ 単位運用コスト総額 × σ_lab ⌋`、残りが P-05 に回る（総和保存）。
        /// 賃金指数 `r`（#72）の影響は乗率として掛ける。
        /// </summary>
        public static Money Personnel(WorldState s, int c)
        {
            Money unitTotal = UnitOperatingCostTotal(s, c);
            // 31 §2.1 #4（切り上げ・費用）はコスト総額側で適用済み。内数の分割は総和保存のため切り捨て。
            return Round.Floor(unitTotal, SigmaLabNum, SigmaLabDen);
        }

        /// <summary>`η` ＝ 0.1143（31 §4.6。42 §1.10）。</summary>
        public const long EtaNum = 1143, EtaDen = 10_000;
        /// <summary>`c_floor = 0.55·c_base`（31 §4.6）。係数 `(n/n_ref)^{−η}` の下限。</summary>
        public const long CFloorNum = 55, CFloorDen = 100;

        private static readonly Int128 LnNRef48 = Market.PriceMath.LnRaw48(NRef, 0);

        /// <summary>
        /// 規模の経済の係数 `max( (n/n_ref)^{−η}, 0.55 )`（Q32.48。n &gt; 0）。
        /// `x^y = Exp(y·Ln x)`（40-01 §7.3）。`PriceMath` の Int128 級数のみを使い、浮動小数点を用いない（C9）。
        /// 設計書に係数の上限は無いので `n &lt; n_ref` では 1 を超える（最大でも η·ln(n_ref) ＝ 約 1.66 で `Exp` の定義域内）。
        /// </summary>
        public static Int128 ScaleFactor48(long n)
        {
            Int128 lnRatio = Market.PriceMath.LnRaw48(n, 0) - LnNRef48;       // ln(n/n_ref)
            Int128 x = DivRound.Div(-lnRatio * EtaNum, (Int128)EtaDen, Rounding.Nearest);
            Int128 f = Market.PriceMath.ExpInner48(x);
            Int128 floor = DivRound.Div(Market.PriceMath.One48 * CFloorNum, (Int128)CFloorDen, Rounding.Nearest);
            return f < floor ? floor : f;
        }

        /// <summary>
        /// 単位運用コスト総額 ＝ `c_base·(n/n_ref)^{−η} × n`（下限 `c_floor`。31 §4.6）。丸め #4（切り上げ・費用）。
        /// 係数は `ScaleFactor48`。丸めは最後の 1 回だけ（40-01 A-2）。
        /// </summary>
        public static Money UnitOperatingCostTotal(WorldState s, int c)
        {
            long n = SubscriberTotal(s, c);
            if (n <= 0) return Money.Zero;
            Int128 prod = (Int128)n * CBase * ScaleFactor48(n) * CostIndexPpm(s);   // Q32.48 の CU × ppm
            return new Money(DivRound.NarrowToInt64(
                DivRound.Div(prod, Market.PriceMath.One48 * Politics.OpinionModel.GdpiScalePpm, Rounding.Ceiling), "UnitOperatingCostTotal")); // 31 §2.1 #4（切り上げ・費用）
        }

        /// <summary>
        /// 運用費の物価の指数（ppm）＝ GDPI。相場 `p_ref = ARPU_base × GDPI`（§4.3）と同じ物差しで費用も動かし、
        /// 名目の値上がりだけで利幅が開かないようにする（r4・economy.md §4.6）。未設定（0 以下）は 1.0
        /// </summary>
        public static long CostIndexPpm(WorldState s)
            => s.GdpiPpm > 0 ? s.GdpiPpm : Politics.OpinionModel.GdpiScalePpm;

        /// <summary>物価に連動させた `c_base`（CU／加入者／ティック・切り上げ）。規模の係数は掛けない</summary>
        public static Money IndexedCBase(WorldState s)
            => new Money(DivRound.NarrowToInt64(DivRound.Div((Int128)CBase * CostIndexPpm(s),
                (Int128)Politics.OpinionModel.GdpiScalePpm, Rounding.Ceiling), "IndexedCBase"));

        /// <summary>
        /// 会社 c の 1 加入者あたり可変費用を賄う最低価格 `ceil(c_base·係数(n) / (1 − τ_USO − AdBudget/10000))`
        /// （連続量として定義。P04・P23 の会社全体での切り上げ記帳は含めない）。
        /// 分母が 0 以下（AdBudget が約 9,940bp 以上）では定義できず false。
        /// </summary>
        public static bool TryVariableCostFloor(WorldState s, int c, out Money floor)
        {
            long den = Law.Scale.Bp - UsoRateBp(s) - s.AdBudget[c].Raw;
            if (den <= 0) { floor = Money.Zero; return false; }
            // 規模の経済（31 §4.6）: 単位コストは現在の加入者数 n での c_base·係数。加入者 0 は係数 1（基準）。
            long n = SubscriberTotal(s, c);
            Int128 f = n > 0 ? ScaleFactor48(n) : Market.PriceMath.One48;
            Int128 num = (Int128)CBase * f * Law.Scale.Bp * CostIndexPpm(s);
            floor = new Money(DivRound.NarrowToInt64(
                DivRound.Div(num, Market.PriceMath.One48 * den * Politics.OpinionModel.GdpiScalePpm, Rounding.Ceiling), "TryVariableCostFloor"));
            if (Law.ForcedRoaming.IsRoaming(s, c))   // LIC-10c のローミング料も 1 加入者あたりの可変費用
                floor += Round.Ceil(Law.ForcedRoaming.FeePerSubscriber(s), Law.Scale.Bp, den);
            return true;
        }

        /// <summary>
        /// AI の値下げの床 ＝ 可変費用の床 ＋ 当期の固定の出費（設備の償却予定の当期分＋借入の約定返済の当期分＋当期の利息）÷ 加入者数（切り上げ）。
        /// 可変費用の床だけでは、自社が 35% を持つ間に AI が値を下げ続け、固定費を賄えず退出した（PL 裁定 answer-w14 の不足 1）。
        /// 値上げはさせない（呼び手が min(旧価格, 床) で使う）。T9・T10 が当期の枠を空ける前に読む
        /// </summary>
        public static bool TryAiPriceFloor(WorldState s, int c, out Money floor)
        {
            if (!TryVariableCostFloor(s, c, out floor)) return false;
            long n = SubscriberTotal(s, c);
            if (n <= 0) return true;
            long fixedRaw = DepreciationSchedule.CompanyDue(s, c).Raw
                          + s.DebtSchedule[c * Dim.DebtScheduleLen + (s.Tick.Value % Dim.DebtScheduleLen)].Raw;
            // 利息も約定返済と同じ契約の出費（T10 の利払いと同じ式。抜くと床の値段でも毎期その分だけ現金が減った・answer-w3 の W4）
            if (s.Debt[c].Raw > 0) fixedRaw += Round.Ceil(s.Debt[c], MacroRates.Compute(s).BorrowRateBps(s, c), 10_000 * EconParams.TicksPerYear).Raw;
            if (fixedRaw > 0) floor += new Money(DivRound.NarrowToInt64(DivRound.Div((Int128)fixedRaw, n, Rounding.Ceiling), "TryAiPriceFloor"));
            return true;
        }

        /// <summary>
        /// REG-9 の USO 基金拠出率 τ_USO（bp）。政権（LIB 0／SOC 1.2%／IND 0.6%）× 難易度乗数（×1.00／×1.25／×1.55）。
        /// 政権の移行中（PL-9 の 4 ティック線形移行）は旧政権を保持する状態が無い（D-M3P-3）ため、
        /// 選挙の確定ティックから新政権の率を適用する。
        /// </summary>
        public static long UsoRateBp(WorldState s)
            => Law.LawModule.ParamsFor(s.Difficulty).TauUso(s.Regime);

        /// <summary>P-23 USO 基金拠出 ＝ 売上高 × τ_USO（丸め: 切り上げ・費用）。</summary>
        public static Money UsoContribution(WorldState s, Money revenue)
            => Round.Ceil(revenue, UsoRateBp(s), Law.Scale.Bp);

        public static long SubscriberTotal(WorldState s, int c)
        {
            long n = 0;
            for (int m = 0; m < Dim.Markets; m++)
            for (int seg = 0; seg < Dim.Segments; seg++)
                n += s.SubN[WorldState.IdxCMS(c, m, seg)];
            return n;
        }

        // ══ T9 —— S2 その他の営業費用・S7 USO 拠出・非現金の減価償却 ══════════
        /// <summary>設備の帳簿価額 ＝ A-03 ＋ A-04（A-04 は貸方科目なので借方正では負）。</summary>
        /// <summary>会社 c の局の物量（全市場・全世代の Stations の和）。維持費 P-03 の基数（r4）。</summary>
        public static Money StationsTotal(WorldState s, int c)
        {
            long sum = 0;
            for (int m = 0; m < Dim.Markets; m++) sum += StationsInMarket(s, c, m).Raw;
            return new Money(sum);
        }

        /// <summary>会社 c の市場 m の局の物量（全世代の和）。</summary>
        public static Money StationsInMarket(WorldState s, int c, int m)
        {
            long sum = 0;
            for (int g = 0; g < Dim.Gens; g++) sum += s.Stations[WorldState.IdxCMG(c, m, g)].Raw;
            return new Money(sum);
        }

        public static Money EquipmentBookValue(WorldState s, int c)
            => s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A03_EquipmentCost))]
             + s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A04_EquipmentAccumDep))];

        /// <summary>固定資産簿価 ＝ (A-03 − A-04) ＋ (A-05 − A-06)。のれんは担保に算入しない（40-01 §3.3）。</summary>
        public static Money FixedAssets(WorldState s, int c)
            => EquipmentBookValue(s, c)
             + s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A05_LicenseIntangible))]
             + s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A06_LicenseAccumAmort))];

        /// <summary>自己資本 ＝ 純資産区分（E-01 ＋ E-02 ＋ E-03）。借方正では負で立つため符号を反転する。</summary>
        public static Money Equity(WorldState s, int c)
            => -(s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E01_PaidInCapital))]
               + s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E02_RetainedEarnings))]
               + s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E03_TreasuryStockPendingDisposal))]);

        /// <summary>
        /// 維持費（P-03。S2）・広告費（P-04。S2）・その他営業費用（P-05。S2）・
        /// USO 基金拠出（P-23。**S7**）・減価償却（P-06 / A-04。非現金）を記帳する。
        /// </summary>
        public static void OperatingCostsAndDepreciation(
            WorldState s, LedgerBuffer buf, ReadOnlySpan<Money> revenueThisTick)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                var co = new EntityId(c + 1);

                // ① 維持費 P-03（S2）: 局の物量 × m_maint（r4）。31 §2.1 #6（切り上げ・費用）
                Money bv = StationsTotal(s, c);
                Money maint = Money.Zero;
                if (bv.Raw > 0)
                    maint = Round.Ceil(bv, EconParams.MaintStationNum, EconParams.MaintDen);
                // 売って借り戻した設備の賃料は単位運用コストの外（③の内数の残りから引かない）。決算書は維持費の行に含める
                Money p03 = maint + s.LeaseRent[c];
                if (p03.Raw > 0)
                    EconomyLedger.PostCash(buf, co, Account.P03_EquipmentMaintenance, -p03, FsCode.S2);

                // ② 広告費 P-04（S2）: 売上高 × ad_budget[bps]。#4 と同じ向き（切り上げ・費用）
                Money rev = revenueThisTick[c];
                long adBps = s.AdBudget[c].Raw;
                if (adBps > 0 && rev.Raw > 0)
                {
                    Money ad = Round.Ceil(rev, adBps, 10_000);
                    if (ad.Raw > 0)
                        EconomyLedger.PostCash(buf, co, Account.P04_SellingAdvertising, -ad, FsCode.S2);
                }

                // ③ その他営業費用 P-05（S2）: 単位運用コスト総額 − 人件費 − 維持費（内数の残り。総和保存）。
                //    維持費 P-03 は単位運用コストの内数（PL 裁定 answer-margin の L1。c_base の較正式 economy.md §4.6 裁定 4 は P-03 を別に数えていない）。
                //    残りが負になっても 0 に丸めない（丸めると単位運用コストの合計が設計からずれる）
                Money unitTotal = UnitOperatingCostTotal(s, c);
                Money other = unitTotal - Personnel(s, c) - maint;
                other += Law.ForcedRoaming.Fee(s, c);   // LIC-10c のローミング料（相手への現金にはしない・REG-5 と同じ）
                if (other.Raw != 0)
                    EconomyLedger.PostCash(buf, co, Account.P05_OtherOperating, -other, FsCode.S2);

                if (rev.Raw > 0)
                {
                    Money uso = UsoContribution(s, rev);
                    if (uso.Raw > 0)
                        EconomyLedger.PostCash(buf, co, Account.P23_UsoFundContribution, -uso, FsCode.S7);
                }

                // ⑤ 減価償却 P-06 / A-04（非現金。fs_code = null）
                //    31 §2.1 #5: 取得原価 / L_dep・各期切り捨て・残余は最終期。着地した原価ごとに 40 期へ配った予定の輪（DepreciationSchedule）から取る。
                //    予定に載っていない残り（試験台が勘定だけを置いた分など）は、その残り ÷ L_dep を足す
                Money cost = s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A03_EquipmentCost))];
                Money accum = -s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A04_EquipmentAccumDep))];
                Span<long> due = stackalloc long[Dim.Markets * Dim.Gens];
                Money scheduled = DepreciationSchedule.Take(s, c, due);
                if (cost.Raw > 0 && accum < cost)
                {
                    Money remaining = cost - accum;
                    Money dep = scheduled;
                    long unscheduled = remaining.Raw - scheduled.Raw - DepreciationSchedule.Pending(s, c);
                    if (unscheduled > 0) dep += Round.Floor(new Money(unscheduled), 1, TickPipeline.GameConstants.LDep);
                    if (dep > remaining) dep = remaining;    // 残余は最終期へ
                    if (dep.Raw > 0)
                    {
                        EconomyLedger.PostNonCash(buf, co,
                            Account.P06_DepreciationEquipment, Account.A04_EquipmentAccumDep, dep);
                        ApplyPhysicalDepreciation(s, c, dep, due);
                    }
                }

                // ⑥ 免許償却 P-07 / A-06（非現金。balance-sheet.md §8.1 ②・DM-3）: 免許ごとに 純簿価 ÷ 残存ティック・各期切り捨て。
                //    残存 1 の期に残り全額を償却するので、満了の時には簿価 0（answer-redo の S3）。
                //    免許に割り当たっていない会社の簿価（残り）は、保有中の免許の平均残存ティックで割る
                Money licBook = Law.LicenseBooks.CompanyNet(s, c, buf);   // 同じ期の落札代金・除却を含める（残高が動くのは T15）
                {
                    Money amort = Money.Zero, allocated = Money.Zero;
                    for (int i = 0; i < s.Licenses.Count; i++)
                    {
                        License lic = s.Licenses[i];
                        if (lic.Holder.Value != co.Value || lic.Status != LicenseStatus.Active) continue;
                        Money net = Law.LicenseBooks.Net(in lic);
                        if (net.Raw <= 0) continue;
                        allocated += net;
                        Money a = Round.Floor(net, 1, AtLeastOne(lic.Expiry.Value - s.Tick.Value));
                        if (a.Raw <= 0) continue;
                        lic.BookAmort += a;
                        s.Licenses[i] = lic;
                        amort += a;
                    }
                    Money rest = licBook - allocated;
                    if (rest.Raw > 0) amort += Round.Floor(rest, 1, LicenseRemainingTicks(s, co));
                    if (amort.Raw > 0)
                        EconomyLedger.PostNonCash(buf, co, Account.P07_AmortizationLicense, Account.A06_LicenseAccumAmort, amort);
                }
            }
        }

        // Core は System.Math を使わない（C9）
        private static long AtLeastOne(long v) => v < 1 ? 1 : v;

        /// <summary>会社が保有中（Active）の免許の残存ティックの平均（切り上げ・1 以上）。保有中の免許が無ければ 1</summary>
        internal static long LicenseRemainingTicks(WorldState s, EntityId co)
        {
            long sum = 0, n = 0;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder.Value != co.Value || lic.Status != LicenseStatus.Active) continue;
                sum += AtLeastOne(lic.Expiry.Value - s.Tick.Value);
                n++;
            }
            return n == 0 ? 1 : AtLeastOne((sum + n - 1) / n);
        }

        /// <summary>
        /// 会社の当期の償却 dep を設備の簿価（セル）から減らす。① 各セルの当期の予定 due をそのセルから（answer-w3 の W2）
        /// ② 予定に載っていない残りを簿価の比で ③ 端数を添字の若い順に。
        /// </summary>
        internal static void ApplyPhysicalDepreciation(WorldState s, int c, Money dep, ReadOnlySpan<long> due)
        {
            long left = dep.Raw;
            if (left <= 0) return;

            long bookTotal = 0;
            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Gens; g++)
                bookTotal += s.Equip[WorldState.IdxCMG(c, m, g)].Raw;
            if (bookTotal <= 0) return;
            if (left > bookTotal) left = bookTotal;       // 番人（同期が破れたときも負にしない）

            // ① セルの予定をそのセルから
            for (int m = 0; m < Dim.Markets && left > 0; m++)
            for (int g = 0; g < Dim.Gens && left > 0; g++)
            {
                int k = WorldState.IdxCMG(c, m, g);
                long share = due[m * Dim.Gens + g];
                if (share > s.Equip[k].Raw) share = s.Equip[k].Raw;
                if (share > left) share = left;
                if (share <= 0) continue;
                s.Equip[k] = new Money(s.Equip[k].Raw - share);
                left -= share;
            }

            // ② 予定外の残りを簿価の比で按分（切り捨て）
            long target = left;
            bookTotal = 0;
            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Gens; g++)
                bookTotal += s.Equip[WorldState.IdxCMG(c, m, g)].Raw;
            if (target > 0 && bookTotal > 0)
                for (int m = 0; m < Dim.Markets && left > 0; m++)
                for (int g = 0; g < Dim.Gens && left > 0; g++)
                {
                    int k = WorldState.IdxCMG(c, m, g);
                    long share = DivRound.NarrowToInt64(
                        DivRound.Div((Int128)target * s.Equip[k].Raw, (Int128)bookTotal, Rounding.Floor),
                        "ApplyPhysicalDepreciation");
                    if (share > s.Equip[k].Raw) share = s.Equip[k].Raw;
                    if (share > left) share = left;
                    if (share <= 0) continue;
                    s.Equip[k] = new Money(s.Equip[k].Raw - share);
                    left -= share;
                }

            // ② 端数を添字昇順に載せる（総和保存。**決定的**）
            for (int m = 0; m < Dim.Markets && left > 0; m++)
            for (int g = 0; g < Dim.Gens && left > 0; g++)
            {
                int k = WorldState.IdxCMG(c, m, g);
                long room = s.Equip[k].Raw;
                if (room <= 0) continue;
                long take = room < left ? room : left;
                s.Equip[k] = new Money(room - take);
                left -= take;
            }
        }

        internal static Money CompanyEquipCost(WorldState s, int c)
        {
            long sum = 0;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Gens; g++) sum += s.EquipCost[WorldState.IdxCMG(c, m, g)].Raw;
            return new Money(sum);
        }

        public static Money AvailableBorrowing(WorldState s, int c, MacroRates rates)
        {
            if (s.RatingArr[c] == Rating.D) return Money.Zero;   // デフォルトの後は新しく借りられない（r9）
            Money a = Equity(s, c) * EconParams.DebtToEquityMultiple;                      // D_max^A
            Money col = Round.Floor(FixedAssets(s, c),
                                    EconParams.CollateralNum, EconParams.CollateralDen);   // D_max^C 丸め #10
            Money bc = col;                                                                // min(D_max^B, D_max^C)。B 未適用なら C のみ
            if (s.EverPositiveEbit[c])
            {
                // D_max^B = EBIT_ma4 / (ICR_min · r_b)。r_b は年率 bps。
                long rb = rates.BorrowRateBps(s, c);
                Money ebitMa4 = EbitMa4Sum(s, c);
                // 累積 EBIT が一度正になった後は恒久に適用し、EBIT_ma4 ≤ 0 なら B = 0（economy.md §7.1 (2)・M-9。
                // 赤字化で B を min から外して枠を広げる経路を閉じる）
                if (ebitMa4.Raw <= 0) bc = Money.Zero;
                else if (rb > 0)
                    // EBIT_ma4 は 4 ティック合計（＝年額）。年額 / (ICR_min · r_b) を bps で解く。
                    bc = Money.Min(bc, Round.Floor(ebitMa4, 10_000 * EconParams.IcrMinDen,
                                                   EconParams.IcrMinNum * rb));   // 丸め #10（上限枠は切り捨て）
            }
            Money floored = Money.Max(bc, s.InitialCreditRemaining[c]);   // L885: max(min(B,C), L_t)
            Money cap = Money.Min(a, floored);                            // L885: min(A, ·)（A は floor の外側）
            return Money.Max(Money.Zero, cap - s.Debt[c]);
        }

        public static Money EbitMa4Sum(WorldState s, int c)
        {
            Money sum = Money.Zero;
            for (int k = 0; k < Dim.EbitMa4Len; k++) sum += s.EbitMa4[c * Dim.EbitMa4Len + k];
            return sum;
        }

        public static Money InterestMa4Sum(WorldState s, int c)
        {
            Money sum = Money.Zero;
            for (int k = 0; k < Dim.InterestMa4Len; k++) sum += s.InterestMa4[c * Dim.InterestMa4Len + k];
            return sum;
        }

        public static Fx? EquityRatio(WorldState s, int c)
        {
            Money equity = Equity(s, c);
            Int128 denom = (Int128)s.Debt[c].Raw + equity.Raw;
            if (denom <= 0) return null;
            Int128 q = DivRound.Div((Int128)equity.Raw * Fx.OneRaw, denom, Rounding.Floor);
            if (q > long.MaxValue || q < long.MinValue) return null;
            return new Fx(DivRound.NarrowToInt64(q, "BusinessEconomy.EquityRatio"));
        }

        public static Fx? Icr(WorldState s, int c)
        {
            Money interest = InterestMa4Sum(s, c);
            if (interest.Raw <= 0) return null;
            Money ebit = EbitMa4Sum(s, c);
            Int128 q = DivRound.Div((Int128)ebit.Raw * Fx.OneRaw, (Int128)interest.Raw, Rounding.Floor);
            if (q > long.MaxValue || q < long.MinValue) return null;
            return new Fx(DivRound.NarrowToInt64(q, "BusinessEconomy.Icr"));
        }

        /// <summary>
        /// 直近 4 ティックの営業 CF 合計（40-01 §3.3）。プレイヤーは #85 `hist` の `SR-C9`、AI は会社別のリング #129 `ocf_ma4`。
        /// AI は 0 を返していたので、累積の営業 CF が一度正になった後は設備の発注上限が 0 になり投資が止まっていた（economy.md 1388 行は AI にも適用・PL 裁定 answer-pbr の T1）
        /// </summary>
        public static Money Ocf4TickSum(WorldState s, int c)
        {
            Money sum = Money.Zero;
            if (c != 0)
            {
                for (int k = 0; k < Dim.EbitMa4Len; k++) sum += s.OcfMa4[c * Dim.EbitMa4Len + k];
                return sum;
            }
            for (int k = 1; k <= 4; k++) sum += new Money(Sr.Read(s, Sr.C9_OperatingCf, k));
            return sum;
        }

        public static void InterestExpense(WorldState s, LedgerBuffer buf, MacroRates rates)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                int slot = c * Dim.InterestMa4Len + (s.Tick.Value % Dim.InterestMa4Len);
                if (s.Debt[c].Raw <= 0) { s.InterestMa4[slot] = Money.Zero; continue; }
                long rb = rates.BorrowRateBps(s, c);
                // 年率 bps → 1 ティック: D × rb / (10000 × 4)
                Money interest = Round.Ceil(s.Debt[c], rb, 10_000 * EconParams.TicksPerYear);
                s.InterestMa4[slot] = interest;
                if (interest.Raw > 0)
                    EconomyLedger.PostCash(buf, new EntityId(c + 1),
                        Account.P11_InterestExpense, -interest, FsCode.S3);
            }
        }

        /// <summary>
        /// 国債の受取利息（P-09。**F6**）と満期償還（A-07。**F6**）。
        /// 利息 ＝ `B_t · r_f,t / 400`。31 §2.1 #14（切り捨て・受取）。
        /// </summary>
        public static void GovernmentBonds(WorldState s, LedgerBuffer buf, MacroRates rates)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                var co = new EntityId(c + 1);
                Money face = GovBondBookValue(s, c);

                if (face.Raw > 0)
                {
                    Money coupon = Round.Floor(face, rates.RfBps, 10_000 * EconParams.TicksPerYear);  // #14
                    if (coupon.Raw > 0)
                        EconomyLedger.PostCash(buf, co, Account.P09_InterestIncomeBond, coupon, FsCode.F6);
                }

                // 満期償還（額面償還。L_gb = 20 ティック）。列は添字順に走査する（C9）。
                Money redeemed = Money.Zero;
                for (int i = s.Bonds[c].Count - 1; i >= 0; i--)
                {
                    BondLot lot = s.Bonds[c][i];
                    if (s.Tick.Value - lot.IssueTick.Value < EconParams.GovBondMaturity) continue;
                    redeemed += lot.Face;
                    s.Bonds[c].RemoveAt(i);
                }
                if (redeemed.Raw > 0)
                    EconomyLedger.PostCash(buf, co, Account.A07_GovBond, redeemed, FsCode.F6);
            }
        }

        /// <summary>国債の保有簿価合計（額面の合計。31 §9.1）。`GovernmentBonds`／`ApplyGovBondTrade` と共有する唯一の定義。</summary>
        public static Money GovBondBookValue(WorldState s, int c)
        {
            Money face = Money.Zero;
            for (int i = 0; i < s.Bonds[c].Count; i++) face += s.Bonds[c][i].Face;
            return face;
        }

        /// <summary>国債保有上限 ＝ `θ_gb · E_t`（31 §9.1）。丸め #10（上限枠は切り捨て）。</summary>
        public static Money GovBondCap(WorldState s, int c)
            => Round.Floor(Money.Max(Money.Zero, Equity(s, c)),
                           EconParams.ThetaGbNum, EconParams.ThetaGbDen);

        /// <summary>コベナンツ上限 ＝ `θ_cov · E_t`（31 §6.1・FR-706）。丸め #10（上限枠は切り捨て）。</summary>
        public static Money CovenantCap(WorldState s, int c)
            => Round.Floor(Money.Max(Money.Zero, Equity(s, c)),
                           EconParams.ThetaCovNum, EconParams.ThetaCovDen);

        public static Money AiShareMarketValue(WorldState s, int c)
        {
            var price = new Money[Dim.Companies];
            for (int j = 0; j < Dim.Companies; j++)
                price[j] = s.S[j] > 0 ? Market.IssuerAbsorption.MarketPriceOfOrPHat(s, j) : Money.Zero;
            return Market.PoolPositionLimits.HoldingsMarketValue(s, price, c);
        }

        /// <summary>
        /// **金融資産合計 ＝ 国債簿価 ＋ AI 競合株時価評価額**（`31` §6.1。現金は含めない）。
        /// `FR-706`／`FR-707` のコベナンツ判定・`FR-713` の国債保有上限の併存判定（§9.1）が共有する量。
        /// </summary>
        public static Money FinancialAssets(WorldState s, int c)
            => GovBondBookValue(s, c) + AiShareMarketValue(s, c);

        /// <summary>
        /// **`TradeGovBond`（買い）の量的上限**（`FR-713`・`FR-706`。`31` §9.1）。
        /// 常時 `θ_gb·E` が拘束し、有利子負債 `D_t > 0` の局面ではさらに
        /// `θ_cov·E − AI 競合株時価` との `min` を取る（§9.1「併存局面は国債側を拘束する」）。
        /// コベナンツ側の残余がマイナスになる場合は 0 に切り下げる（負の上限は意味を持たない）。
        /// </summary>
        public static Money GovBondBuyCap(WorldState s, int c)
        {
            Money cap = GovBondCap(s, c);
            if (s.Debt[c].Raw > 0)
            {
                Money covRoom = CovenantCap(s, c) - AiShareMarketValue(s, c);
                if (covRoom.Raw < 0) covRoom = Money.Zero;
                if (covRoom.Raw < cap.Raw) cap = covRoom;
            }
            return cap;
        }

        // ══ T11 —— S8 法人税 ══════════════════════════════════════════════
        /// <summary>
        /// 法人税（P-19。S8）＝ `課税所得 × τ_t`。31 §2.1 #12（切り上げ・納税）。
        /// **`τ_t = t_corp,t` はマクロ更新と同一のティック値を参照する**（31 §7.1・B-3）。
        /// 課税所得は「税引前当期純利益」＝ 当ティックの P/L から P-19 を除いた合計であり、
        /// 本段の時点で P-19 は未記帳であるため `ChartOfAccounts.NetIncome` がそのまま税引前になる。
        /// </summary>
        public static void CorporateTax(WorldState s, LedgerBuffer buf, Money[] plScratch)
        {
            long tauNum = EconParams.CorporateTaxNum(s.Regime);
            // 年の課税所得で課税し、赤字は繰り越す（realism-finance B1）。費用は期ごとに「年初からの所得にかかる税」の増分を計上する
            // （年度末にまとめると前期の純利益を読む配当・配当性向が期ごとにゆがむ・rev-realism2 P2-4）。年の合計は年度末の一括と同じ
            bool yearEnd = (s.Tick.Value + 1) % EconParams.TicksPerYear == 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                var span = new ReadOnlySpan<Money>(plScratch, c * Dim.PlItems, Dim.PlItems);
                long limitPct = s.CompaniesArr[c].Listed ? EconParams.LossCarryLimitListedPct : EconParams.LossCarryLimitUnlistedPct;
                Money before = s.TaxYtd[c];
                s.TaxYtd[c] += ChartOfAccounts.NetIncome(span);
                Money after = s.TaxYtd[c];
                Money tax = TaxOnYearToDate(after, s.TaxLossCarry[c], limitPct, tauNum) - TaxOnYearToDate(before, s.TaxLossCarry[c], limitPct, tauNum);
                if (tax.Raw != 0)
                    EconomyLedger.PostCash(buf, new EntityId(c + 1),
                        Account.P19_IncomeTax, -tax, FsCode.S8);
                if (!yearEnd) continue;

                s.TaxYtd[c] = Money.Zero;
                if (after.Raw <= 0)
                {
                    s.TaxLossCarry[c] += -after;   // 欠損金の繰越。期限（10 年）は 40 期の中で尽きないので持たない
                    continue;
                }
                s.TaxLossCarry[c] -= Money.Min(s.TaxLossCarry[c], Round.Floor(after, limitPct, 100));
            }
        }

        // 年初からの課税所得 ytd にかかる税（繰越欠損金の控除は所得の limitPct% まで・国税庁 No.5762）。#12 の切り上げ
        private static Money TaxOnYearToDate(Money ytd, Money carry, long limitPct, long tauNum)
        {
            if (ytd.Raw <= 0) return Money.Zero;
            Money used = Money.Min(carry, Round.Floor(ytd, limitPct, 100));
            return Round.Ceil(ytd - used, tauNum, EconParams.TCorpDen);
        }

        /// <summary>当ティックの仕訳から会社別の P/L（借方正・pl_acc と同じ並び）を積む。</summary>
        public static void AccumulatePl(LedgerBuffer buf, Money[] plOut)
        {
            for (int i = 0; i < plOut.Length; i++) plOut[i] = Money.Zero;
            for (int i = 0; i < buf.Count; i++)
            {
                ref readonly JournalEntry e = ref buf.At(i);
                if (!ChartOfAccounts.IsPl(e.Account)) continue;
                int c = e.Company.Value - 1;
                if (c < 0 || c >= Dim.Companies) continue;
                plOut[c * Dim.PlItems + ChartOfAccounts.PlIndex(e.Account)] += e.Amount;
            }
        }

        /// <summary>
        /// KI-001: プレイヤー配当への INV-E1 上限（31 §3.5(5)・§3.6）。
        /// 減額であり繰延ではない。AI は株価を読まず利益の 12% を払うのでこの上限を使わない。
        /// **`null` ＝ 上限が定義域外**（未上場・発行済株式 0。配当利回りが定義できないため無制限）。
        /// **`Money.Zero`（または途中額）＝ 上場後の実額上限**（利回り上限・当期純利益・価格のいずれかが
        /// 0 以下なら 0。AI 側の `continue` と同じ条件で 0 になる）。
        /// </summary>
        public static Money? DividendCapInvE1(WorldState s, int c)
        {
            if (!s.CompaniesArr[c].Listed || s.S[c] <= 0) return null;

            long reBps = MacroRates.Compute(s).ReBps;
            long yieldTargetBps = reBps - AiDividendReaction.YieldMarginBps;
            if (yieldTargetBps <= 0) return Money.Zero;

            var pl = new ReadOnlySpan<Money>(s.PlAcc, c * Dim.PlItems, Dim.PlItems);
            Money ni = ChartOfAccounts.NetIncome(pl);
            if (ni.Raw <= 0) return Money.Zero;

            Money price = Market.IssuerAbsorption.MarketPriceOf(s, c);
            if (price.Raw <= 0) return Money.Zero;

            Int128 numerator = (Int128)yieldTargetBps * price.Raw * s.S[c] * Fx.OneRaw;
            Int128 denominator = (Int128)EconParams.TicksPerYear * 10_000L * ni.Raw;
            Int128 ratioRaw = DivRound.Div(numerator, denominator, Rounding.Nearest);

            if (ratioRaw < 0) ratioRaw = 0;
            if (ratioRaw > (Int128)Fx.OneRaw) ratioRaw = (Int128)Fx.OneRaw;
            var payoutRatio = new Fx(DivRound.NarrowToInt64(ratioRaw, "BusinessEconomy.DividendCapInvE1"));

            return Fx.MulToMoney(ni, payoutRatio, Rounding.Floor);
        }

        /// <summary>会社法 458・461 条の純資産の下限 300 万円（÷ 1.3033 円/CU を 10 万 CU で丸め・balance-sheet.md §7.4）。</summary>
        public const long NetAssetsFloorCu = 2_300_000;

        /// <summary>
        /// 分配可能額 ＝ max(0, min(E-02 − 自己株式, 純資産 − 下限))（会社法 461 条 2 項・計算規則 158 条 6 号）。
        /// T1 で読むので前ティックの締め後の残高（毎ティックの締めを臨時決算と読む）。E-01 は資本金＋資本準備金で、
        /// その他資本剰余金は 0（economy.md §8.1 S4）。上場を問わず掛ける。
        /// </summary>
        public static Money DistributableAmount(WorldState s, int c)
        {
            Money surplus = -(s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E02_RetainedEarnings))]
                            + s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E03_TreasuryStockPendingDisposal))]);
            Money byNetAssets = Equity(s, c) - new Money(NetAssetsFloorCu);
            Money d = surplus < byNetAssets ? surplus : byNetAssets;
            return d.Raw > 0 ? d : Money.Zero;
        }

        // ══ コマンド適用（T1 から呼ぶ）═════════════════════════════════════
        /// <summary>C-06 配当（E-02 / A-01。**S4**）。31 §2.1 #13（切り捨て）は金額算出側の規律。</summary>
        public static void ApplyDividend(LedgerBuffer buf, EntityId co, Money amount)
        {
            if (amount.Raw <= 0) return;
            EconomyLedger.PostCash(buf, co, Account.E02_RetainedEarnings, -amount, FsCode.S4);
        }

        /// <summary>C-08 借入の実行（L-01 / A-01。**F2**）と返済（**S3**）。
        /// F2 実行時のみ`L_t`（`s.InitialCreditRemaining`。#119）を引出額ぶん差し引く
        /// （`31`§6.1 L878「返済しても復活しない（使い切り）」。`isRepay`分岐は触れない。
        /// `Money.Max(Money.Zero,·)`で下限 0——`L_t`を使い切った後の借入は通常の3制約のみが
        /// 拘束する〔L886〕ため、負値にする意味が無い）。</summary>
        public static void ApplyLoan(WorldState s, LedgerBuffer buf, int c, Money amount, bool isRepay)
        {
            if (amount.Raw <= 0) return;
            var co = new EntityId(c + 1);
            if (isRepay)
            {
                Money pay = Money.Min(amount, s.Debt[c]);
                if (pay.Raw <= 0) return;
                EconomyLedger.PostCash(buf, co, Account.L01_InterestBearingDebt, -pay, FsCode.S3);
                s.Debt[c] -= pay;
                LoanAmortization.CancelSchedule(s, c, pay);
            }
            else
            {
                MacroRates rates = MacroRates.Compute(s);
                Money draw = Money.Min(amount, AvailableBorrowing(s, c, rates));
                if (draw.Raw <= 0) return;
                EconomyLedger.PostCash(buf, co, Account.L01_InterestBearingDebt, draw, FsCode.F2);
                s.Debt[c] += draw;
                s.InitialCreditRemaining[c] = Money.Max(Money.Zero, s.InitialCreditRemaining[c] - draw);
                LoanAmortization.ScheduleNewDraw(s, c, draw, rates.BorrowRateBps(s, c));
            }
        }

        /// <summary>
        /// C-12 国債の売買。購入は **S11**（資産への振替）、償還・利息は **F6**。
        /// 価格変動を持たない（FR-886）ため途中売却は `簿価 + 経過利息`。
        /// </summary>
        public static void ApplyGovBondTrade(WorldState s, LedgerBuffer buf, int c, Money amount, bool isBuy)
        {
            if (amount.Raw <= 0) return;
            var co = new EntityId(c + 1);
            if (isBuy)
            {
                EconomyLedger.PostCash(buf, co, Account.A07_GovBond, -amount, FsCode.S11);
                s.Bonds[c].Add(new BondLot { Face = amount, IssueTick = s.Tick, Accrued = Money.Zero });
            }
            else
            {
                Money held = GovBondBookValue(s, c);
                Money sell = Money.Min(amount, held);
                if (sell.Raw <= 0) return;
                EconomyLedger.PostCash(buf, co, Account.A07_GovBond, sell, FsCode.F6);
                Money left = sell;
                for (int i = s.Bonds[c].Count - 1; i >= 0 && left.Raw > 0; i--)
                {
                    BondLot lot = s.Bonds[c][i];
                    if (lot.Face <= left) { left -= lot.Face; s.Bonds[c].RemoveAt(i); }
                    else { lot.Face -= left; left = Money.Zero; s.Bonds[c][i] = lot; }
                }
            }
        }

        /// <summary>
        /// 中古設備価格 `V_used = C_new(G)·φ_gen(k)·φ_age(a)·φ_util(u)`（31 §5.3）。丸め #7（切り捨て・受取）。
        /// `C_new` の位置には従来どおり簿価を置く。**確率成分を持たず状態の決定的関数である**（FR-884）。
        /// </summary>
        public static readonly long[] PhiGenNum = { 100, 55, 28, 12, 5 };
        public const long PhiGenDen = 100;
        /// <summary>φ_age の下限 0.10。</summary>
        public const long PhiAgeFloorNum = 10, PhiAgeFloorDen = 100;
        /// <summary>`φ_util(u) = 0.85 + 0.15·u`（u ∈ [0,1]）の係数。</summary>
        public const long PhiUtilBaseNum = 85, PhiUtilSlopeNum = 15, PhiUtilDen = 100;

        /// <summary>φ_gen のみを適用する形（経過年数・稼働率が分からない呼び出し口用。φ_age = φ_util = 1）。</summary>
        public static Money UsedEquipmentValue(WorldState s, Money bookValue, int gen)
            => Round.Floor(bookValue, PhiGenNum[PhiGenIndex(s, gen)], PhiGenDen);   // 31 §2.1 #7（切り捨て）

        /// <summary>全項を適用する形。経過年数は当該セルの `equip_age`、稼働率は当該マーケットの負荷／容量。</summary>
        public static Money UsedEquipmentValue(WorldState s, int c, int market, int gen, Money bookValue)
        {
            Fx age = PhiAge(s.EquipAge[WorldState.IdxCMG(c, market, gen)]);
            // φ_util は分子のまま持ち（0.85 は Q32.32 で割り切れない）、最後に 1 回だけ切り捨てる。
            Int128 utilNum = (Int128)Fx.OneRaw * PhiUtilBaseNum + (Int128)Utilization(s, c, market).Raw * PhiUtilSlopeNum;
            Int128 num = (Int128)bookValue.Raw * PhiGenNum[PhiGenIndex(s, gen)] * age.Raw * utilNum;
            Int128 den = (Int128)PhiGenDen * Fx.OneRaw * Fx.OneRaw * PhiUtilDen;
            return new Money(DivRound.NarrowToInt64(DivRound.Div(num, den, Rounding.Floor), "UsedEquipmentValue"));
        }

        private static int PhiGenIndex(WorldState s, int gen)
        {
            int k = s.CurrentGen - gen;
            return k < 0 ? 0 : k > 4 ? 4 : k;
        }

        /// <summary>`φ_age(a) = max(0.10, 2^(−a/a_half))`。`2^x` は `exp(x·ln2)`（決定的な固定小数）。</summary>
        public static Fx PhiAge(Fx ageTicks)
        {
            Fx floor = Market.PriceMath.Ratio(PhiAgeFloorNum, PhiAgeFloorDen);
            long a = ageTicks.Raw;
            if (a <= 0) return Fx.One;
            long half = MinorEvents.MinorEventCatalog.AHalfTicks;
            // a ≥ 4·a_half なら 2^-4 < 0.10 で下限に張り付く（`PriceMath.Exp` の定義域 |x| ≤ 8 の内側に収める）。
            if (a >= 4 * half * Fx.OneRaw) return floor;
            Int128 x = DivRound.Div((Int128)a * Market.PriceMath.Ln2Raw, (Int128)half * Fx.OneRaw, Rounding.Nearest);
            Fx v = Market.PriceMath.Exp(new Fx(-DivRound.NarrowToInt64(x, "PhiAge")));
            return v < floor ? floor : v;
        }

        /// <summary>
        /// 稼働率 u ＝ clamp(負荷／容量, 0, 1)（切り捨て）。**仕様は「直近 4 ティックの平均」だが、
        /// 状態に稼働率の履歴が無い（`[GameState]` を変えない）ため当ティックの値を用いる。**
        /// 容量 0（設備無し・世代未初期化）は 1（φ_util = 1）。
        /// </summary>
        public static Fx Utilization(WorldState s, int c, int market)
        {
            long cap = QualityIndex.Capacity(s, c, market);
            if (cap <= 0) return Fx.One;
            long load = QualityIndex.Load(s, c, market);
            if (load >= cap) return Fx.One;
            return new Fx(DivRound.NarrowToInt64(
                DivRound.Div((Int128)load * Fx.OneRaw, (Int128)cap, Rounding.Floor), "Utilization"));
        }

        public const long OmegaLiqNum = 30, OmegaLiqDen = 100;

        public static Money ApplySellEquipmentToPool(
            WorldState s, LedgerBuffer buf, int c, int market, int gen, Money bookValue,
            Market.PoolEngine.PoolBudget? budget = null)
        {
            if (bookValue.Raw <= 0) return Money.Zero;
            if (Law.UsoRules.IsWithdrawalBlocked(
                    s, Law.LawModule.ParamsFor(s.Difficulty), c, market, gen, bookValue))
                return Money.Zero;

            int k = WorldState.IdxCMG(c, market, gen);
            Money cellCost = s.EquipCost[k];
            Money cellBook = s.Equip[k];
            if (cellCost.Raw <= 0 || cellBook.Raw <= 0) return Money.Zero;

            Money bookRequested = Money.Min(cellBook, bookValue);   // 実際に除却しうる簿価
            if (bookRequested.Raw <= 0) return Money.Zero;

            if (Market.TradingBlackout.IsGenerationTransitionWindow(
                    s, s.Tick, Market.TradingParams.Default.LBo))
            {
                long totalHeldBook = 0;
                for (int mm = 0; mm < Dim.Markets; mm++)
                for (int gg = 0; gg < Dim.Gens; gg++)
                    totalHeldBook += s.Equip[WorldState.IdxCMG(c, mm, gg)].Raw;
                if (Market.TradingBlackout.ExceedsEquipmentDisposalCap(bookRequested.Raw, totalHeldBook))
                    return Money.Zero;
            }

            Money desired = UsedEquipmentValue(s, c, market, gen, bookRequested);
            Money capacity = budget is null
                ? Market.PoolEngine.OmegaCap(Money.Max(Money.Zero, s.Pool), Market.PoolParams.OmegaLiqBp)
                : budget.Remaining;
            Money proceeds = Money.Min(desired, capacity);   // 部分約定
            if (proceeds.Raw <= 0) return Money.Zero;

            Money book = bookRequested;
            if (proceeds < desired)
            {
                // 切り上げ: φ < 1 では切り捨てた簿価の中古価格が残枠に 1 単位届かず、枠が満額約定しなくなる。
                book = Money.Min(bookRequested, Round.Ceil(bookRequested, proceeds.Raw, desired.Raw));
                if (book.Raw <= 0) return Money.Zero;
                proceeds = Money.Min(proceeds, UsedEquipmentValue(s, c, market, gen, book));
                if (proceeds.Raw <= 0) return Money.Zero;
            }

            Money cost = Round.Floor(cellCost, book.Raw, cellBook.Raw);   // 比例除却（切り捨て）
            if (cost < book) cost = book;                          // 取得原価は簿価を下回らない
            if (cost > cellCost) cost = cellCost;
            Money accumDep = cost - book;                          // 対応する償却累計（`A-04` へ戻す）

            budget?.Take(proceeds);
            EconomyLedger.PostAssetSaleToPool(buf, new EntityId(c + 1), proceeds, cost, accumDep);
            DepreciationSchedule.Scale(s, k, book, cellBook);   // 売った簿価の割合だけそのセルの償却予定も減らす
            s.EquipCost[k] = cellCost - cost;
            s.Stations[k] -= Round.Floor(s.Stations[k], book.Raw, cellBook.Raw);   // 売った簿価の割合だけ局も減る（r6）
            s.Equip[k] = cellBook - book;
            return proceeds;
        }
    }
}
