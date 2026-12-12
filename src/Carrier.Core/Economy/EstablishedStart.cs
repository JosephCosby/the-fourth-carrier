using System;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    /// <summary>
    /// 自社が加入者・設備・現金を持って始まる状態（DEC-097 中核の遊びの試作）。
    /// <c>NewGameWorld.Create</c> の後に自社（c = 0）と選抜 AI 3 社の m3〜m5 の設備を上書きする。AI の加入者・現金・規模は Create のまま。
    /// 設計と数値の理由は <c>docs/core/established-start.md</c>。
    /// </summary>
    public static class EstablishedStart
    {
        private const int Player = 0;
        // balance-sheet §1 行 35a: 免許簿価比率 ψ。設備だけを積むので (1 − ψ) を掛ける。
        private const long PsiLicensePct = 24;
        // balance-sheet §2.3 の S_0（IPO 直前）。stock-market §11.3.1: IPO 前は全株式が友好保有（F^s = S）。
        // NewGameWorld の S = 0 は Exploit17 の不変条件のため、NewGameWorld は変えずここで置く。
        private const long PlayerIssuedShares = 20_000_000L;

        // DEC-097 の始まりの状態。現金は DEC-097 の 560,346,696,127 CU（約 46.7 億ドル）から 40 億ドル（4,800 億 CU）減らした。
        // 全部承認しても余り稟議を選ぶ必要が無かった（58597ec2 のユーザーの指摘・3 シード×16 期の実測は タスク 20261119-411840a0）
        public const long CenterSubscribers = 4_921_000L;
        public const long CenterCashRaw = 80_346_696_127L;
        // 加入者・現金の幅（中心の ±10%）。
        public const int RangeBp = 1_000;
        // 有利子負債は設備取得原価の 50%（助走を終えた時点で調整 EBITDA の約 2 倍）。取得原価 ÷ 4 では実質無借金・払込資本 27 億ドルと、上場前の独立系の携帯会社
        // MetroPCS（2006 年・借入 26 億ドル・自己資本 4.1 億ドル・同年に周波数の落札に約 14 億ドル）より成熟しすぎていた。借入の枠（economy.md §6.1）は取得原価の約 70% で、
        // 75% では始めから枠を使い切り資金繰り防衛の稟議が作れなかった（GovernanceFlowTests）。50% は助走を終えた時点で約 4 億ドルの枠が残る（20261119-c65f9ee3）
        public const long DebtPctOfEquip = 50;
        // 開始の借入は 6 年目（24 ティック後）から年 1 回の 9 回で返す（それまでは利息だけ）。MetroPCS の借入 26 億ドルのうち 10 億ドルは 2014 年満期の社債（424B4）。
        // 全部承認の 6 シード×16 期で解任の議案に入るのは、取得原価 ÷ 4 で 3、50% の元利均等で 5、50% のこの形で 2（75% の元利均等は 6）
        public const int DebtFirstDueTicks = 24, DebtInstallments = 9;

        // 始まりの自社の設備の経年（k5）。創業 7 年目の会社が 1 年目から 6 年かけて同じ額ずつ建てた形を、経年 2・6・10・14・18・22 期の 6 層で置く（平均 12 期＝3 年）。
        // 各層は残りの期だけ償却し、建てた時から今までの分を累計償却（A-04）に積む（取得原価の 30%）。局は経年 12 期から寿命（StationLife）で減り始める
        private static readonly int[] OpeningLayerAgesTicks = { 2, 6, 10, 14, 18, 22 };
        public const int OpeningEquipAgeTicks = 12;

        // 売って借り戻した設備の割合と賃料（established-start.md の 6）。実例で売るのは受動インフラ（鉄塔・屋上設備）で、4 社の取引の対象は設備の簿価の
        // 2〜12%（虎の巻 telecom-sale-leaseback-start-review.md）。受動インフラの半分を売った形で 5%（判断 QFc2LbweHkCzMhomzzxRRk の答え・5e7944fa）。
        // 賃料は代金の年 5.17%（米国の鉄塔の売却と借り戻し 3 件の初年度の賃料÷代金の中央値・幅 4.57〜6.53%。虎の巻 telecom-sale-leaseback-rent.md）の 1/4。
        // 実例の年 2% の値上げは置かない DEFER(D-78)
        public const long SoldPct = 5;
        public const long LeaseRentBpPerTick = 129;

        // 国と他社の大きさ（創業の世界に対する百分率）。自社の規模は保ち、画面の始まり（4 ティックの助走の後）の自社の全国シェアを約 8% にする
        // （ユーザーの選び 20261121-445750a6。総務省の令和 8 年度第 1 四半期でドコモ 32%・KDDI 27%・ソフトバンク 19%・楽天 4%）。
        // 他社の投下資本も加入者と同じ倍率（投下資本だけ 2 倍にすると他社の網が稼働率 90〜100% で混み、自社が助走で 11% まで伸びた）。
        // 国の大きさは浸透率を創業の世界と同じ約 90% に保つ（溜まりを残すと未加入を先取りして急伸する・968f13f3）。自社を縮めて合わせる形は、6 シードとも 12 期で解任になった（20261121-e7a18369）
        public const int AiScalePct = 390, DemandScalePct = 316;

        // USO 対象になりうる市場（m3 は SOC、m4・m5 は IND／SOC。Regulation.UsoRules.Designate）。
        private const int FirstUsoMarket = 3;
        // 開始の被覆の下限と、シードで振る幅。局は償却で減らない（r6）ので REG-7 の 60% を上回れば何もしなくても保つ。
        public const int UsoCoverageLowBp = 7_300;
        public const int UsoCoverageBandBp = 1_000;

        // WorldGen の purposeId。0 = Harness・1 = 開始時 AI の選抜（NewGameWorld.InitialAiSlots）。
        private const int PurposeId = 2;
        private const int DrawSubscribers = 0, DrawCash = 1, DrawCoverage = 2;
        // 選抜 AI の被覆の抽選は別の purposeId（自社の乱数の消費順を動かさない）。key0 = 会社の添字。
        private const int AiPurposeId = 4;

        public static WorldState Create(long masterSeed, long playerSubscribers, Money playerCash)
            => Create(masterSeed, playerSubscribers, playerCash, UsoCoverageLowBp + UsoCoverageBandBp / 2);

        /// <summary>
        /// m3〜m5 の被覆を <paramref name="usoCoverageBp"/>（bp）にして始める（境界の試験が使う）。選抜 AI は既定ではそれ以上の網を保ち、
        /// <paramref name="exactAiCoverage"/> のときだけ m3〜m5 の局をちょうどその被覆まで減らす（AI に USO の違反が立つことの対照）。
        /// </summary>
        public static WorldState Create(long masterSeed, long playerSubscribers, Money playerCash, int usoCoverageBp, bool exactAiCoverage = false)
        {
            var cov = new int[Dim.Markets];
            for (int m = FirstUsoMarket; m < Dim.Markets; m++) cov[m] = usoCoverageBp;
            return Build(masterSeed, playerSubscribers, playerCash, cov, (c, m) => usoCoverageBp, exactAiCoverage);
        }

        /// <summary>加入者・現金・m3〜m5 の被覆をシードから幅を持って決めて始める。</summary>
        public static WorldState CreateFromSeed(long masterSeed)
        {
            long subs = Spread(masterSeed, DrawSubscribers, 0, CenterSubscribers);
            long cash = Spread(masterSeed, DrawCash, 0, CenterCashRaw);
            var cov = new int[Dim.Markets];
            for (int m = FirstUsoMarket; m < Dim.Markets; m++)
                cov[m] = UsoCoverageLowBp + (int)Draw(masterSeed, DrawCoverage, m, UsoCoverageBandBp + 1);
            return Build(masterSeed, subs, new Money(cash), cov,
                (c, m) => UsoCoverageLowBp + (int)Carrier.Core.Rng.Rng.DrawBelow((ulong)masterSeed,
                    Carrier.Core.Rng.StreamId.WorldGen, c, DrawCoverage, m, AiPurposeId, UsoCoverageBandBp + 1));
        }

        private static long Draw(long masterSeed, int item, int market, long bound)
            => Carrier.Core.Rng.Rng.DrawBelow((ulong)masterSeed, Carrier.Core.Rng.StreamId.WorldGen,
                0, item, market, PurposeId, bound);

        private static long Spread(long masterSeed, int item, int market, long center)
            => center + center * (Draw(masterSeed, item, market, 2L * RangeBp + 1) - RangeBp) / 10_000;

        private static WorldState Build(long masterSeed, long playerSubscribers, Money playerCash, int[] usoCovBp, Func<int, int, int> aiCovBp, bool exactAiCoverage = false)
        {
            WorldState s = NewGameWorld.Create(masterSeed, Difficulty.Standard, AiScalePct, DemandScalePct);
            int c = Player;
            s.S[c] = PlayerIssuedShares;
            s.FriendlyShares[c] = PlayerIssuedShares;

            NewGameWorld.PlaceSubscribers(s, c, playerSubscribers);
            NewGameWorld.InitDemand(s);

            long cellsTotal = 0;
            for (int m = 0; m < Dim.Markets; m++) cellsTotal += NetworkPhysics.RequiredCells(m);
            long annualRevenue = playerSubscribers * EconParams.ArpuBase * EconParams.TicksPerYear;
            long equipIc = annualRevenue * 178 / 100 * (100 - PsiLicensePct) / 100;
            for (int m = 0; m < Dim.Markets; m++)
            {
                // 売上比の置き方（M2Fixture と同じ）を土台にし、USO 対象の市場だけ目標の被覆に満たなければ引き上げる。
                long share = equipIc / cellsTotal * NetworkPhysics.RequiredCells(m);
                if (usoCovBp[m] > 0)
                {
                    long covRaw = Fx.OneRaw * usoCovBp[m] / 10_000;
                    long need = NetworkPhysics.RequiredEquipRawFor(covRaw, m);
                    if (need > share) share = need;
                }
                // 開始の設備は免許のある世代 0 だけに置く（FR-205・FR-208。5 世代に均等に置くと世代交代が来ても genmix が 1 に張り付いた・answer-w3 の W5）
                for (int g = 0; g < Dim.Gens; g++)
                {
                    int k = WorldState.IdxCMG(c, m, g);
                    long v = g == 0 ? share : 0;
                    s.EquipCost[k] = new Money(v);
                    s.Equip[k] = new Money(v);
                    s.Stations[k] = new Money(v);
                    s.EquipAge[k] = new Fx((long)OpeningEquipAgeTicks * Fx.OneRaw);
                }
            }
            RaiseAiUsoEquipment(s, masterSeed, aiCovBp, exactAiCoverage);
            NetworkPhysics.RefreshCoverage(s);

            Money equipCost = Money.Zero;
            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Gens; g++)
                equipCost += s.EquipCost[WorldState.IdxCMG(c, m, g)];
            Money debt = new Money(equipCost.Raw / 100 * DebtPctOfEquip);

            // 売って借り戻した設備（c65f9ee3 k6）: 設備の SoldPct を簿価でファンドに売り、代金を出資の代わりに建設へ回した形。
            // 局の物量 Stations は減らず（使い続ける）、帳簿の設備と償却だけが減る。借入は売る前の原価で結んだまま
            long proceeds = 0;
            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Gens; g++)
            {
                int k = WorldState.IdxCMG(c, m, g);
                long before = s.EquipCost[k].Raw;
                if (before <= 0) continue;
                long after = before - before / 100 * SoldPct;
                proceeds += (before - AgedAccumulated(before)) - (after - AgedAccumulated(after));
                s.EquipCost[k] = new Money(after);
            }
            equipCost = Money.Zero;
            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Gens; g++)
                equipCost += s.EquipCost[WorldState.IdxCMG(c, m, g)];
            s.LeaseRent[c] = new Money(proceeds / 10_000 * LeaseRentBpPerTick);

            // 簿価 ＝ 取得原価 − 建ててから今までの償却（層ごと）。償却の予定は SeedFromAccounts の後に層の残りの期で置き直す
            long accum = 0;
            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Gens; g++)
            {
                int k = WorldState.IdxCMG(c, m, g);
                long a = AgedAccumulated(s.EquipCost[k].Raw);
                s.Equip[k] = new Money(s.EquipCost[k].Raw - a);
                accum += a;
            }

            int iCash = AccountInfo.Index(Account.A01_Cash);
            int iEquip = AccountInfo.Index(Account.A03_EquipmentCost);
            int iAccum = AccountInfo.Index(Account.A04_EquipmentAccumDep);
            int iLic = AccountInfo.Index(Account.A05_LicenseIntangible);
            int iDebt = AccountInfo.Index(Account.L01_InterestBearingDebt);
            int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);
            Money licenseValue = s.Accounts[WorldState.IdxCA(c, iLic)];

            s.Cash[c] = playerCash;
            s.Debt[c] = debt;
            s.Accounts[WorldState.IdxCA(c, iCash)] = playerCash;
            s.Accounts[WorldState.IdxCA(c, iEquip)] = equipCost;
            s.Accounts[WorldState.IdxCA(c, iAccum)] = new Money(-accum);
            s.Accounts[WorldState.IdxCA(c, iDebt)] = -debt;
            Money paid = playerCash + equipCost - new Money(accum) + licenseValue - debt;
            s.Accounts[WorldState.IdxCA(c, iPaid)] = -paid;
            s.EquityPaid[c] = paid;
            s.Retained[c] = Money.Zero;
            // 当初の融資枠 L_0（economy.md §7.1）は、設備を建てた時の担保（取得原価 × 担保率）で結んだ枠とする。
            // 経年で簿価が原価の 7 割になると今の担保枠（簿価 × 7 割）が始まりの借入を割り、空き枠 0 で資金繰りの稟議を作れなかった（42c118eb の後・GovernanceFlowTests）
            Money grossFixed = equipCost + licenseValue;   // 売った設備は担保から外れる
            s.InitialCreditRemaining[c] = Round.Floor(grossFixed, EconParams.CollateralNum, EconParams.CollateralDen);
            s.Undrawn[c] = BusinessEconomy.AvailableBorrowing(s, c, MacroRates.Compute(s));

            for (int i = 0; i < Dim.Companies; i++)
            {
                if (!s.CompaniesArr[i].Active) continue;
                s.RatingArr[i] = CreditRating.Compute(s, i);
            }
            // unityroom 版は AI を始まりの 3 社から増やさない（concept.md の版の差・32 点の 16）。参入枠を使い切った状態にし、set-aside の枠も出さない
            s.EntrantsUsed = Carrier.Core.Politics.AuctionAnnounce.EntrantSlotsLifetime;
            LoanAmortization.ScheduleOpeningDebt(s);   // 自社の借入を置き換え、AI の借入を足した後の残高で置き直す
            LoanAmortization.ScheduleDeferredEqual(s, c, DebtFirstDueTicks, (int)EconParams.TicksPerYear, DebtInstallments);
            DepreciationSchedule.SeedFromAccounts(s);   // 設備を置き換え・引き上げた後の原価で配り直す
            DepreciationSchedule.Reset(s, c);           // 自社は経年の層ごとに残りの期だけ（k5）
            for (int q = 0; q < Dim.Markets * Dim.Gens; q++)
            {
                long cost = s.EquipCost[c * Dim.Markets * Dim.Gens + q].Raw;
                if (cost <= 0) continue;
                for (int i = 0; i < OpeningLayerAgesTicks.Length; i++)
                    DepreciationSchedule.AddAged(s, c * Dim.Markets * Dim.Gens + q, new Money(LayerCost(cost, i)), OpeningLayerAgesTicks[i]);
            }
            GovernanceBootstrap.Apply(s, masterSeed);
            return s;
        }

        // 層 i の取得原価（端数は最後の層）
        private static long LayerCost(long cost, int i)
        {
            int n = OpeningLayerAgesTicks.Length;
            long each = cost / n;
            return i == n - 1 ? cost - each * (n - 1) : each;
        }

        // 取得原価 cost のセルの、建ててから今までの償却の合計（AddAged が置く残りと足して取得原価に戻る）
        private static long AgedAccumulated(long cost)
        {
            long a = 0;
            for (int i = 0; i < OpeningLayerAgesTicks.Length; i++)
                a += LayerCost(cost, i) - DepreciationSchedule.AgedRemaining(LayerCost(cost, i), OpeningLayerAgesTicks[i]);
            return a;
        }

        private const long AiSubscribersPct = 130, AiCashWcPct = 101, AiCashMaintTicks = 2;

        /// <summary>
        /// 選抜 AI 3 社の m3〜m5 を、自社と同じ置き方（目標被覆まで引き上げ・世代 0 だけ）にする。
        /// 網を保って黒字で始まるように（PL 裁定 answer-w14 の Z1）: 設備の増分は全額を資本金に（借入にすると利息と約定返済で t0 の手残りが網を保つ額に届かなかった）、
        /// 加入者は創業の世界の 130%（今の料金の式で t19 に寄る先）、現金は WC_min×1.01 ＋ 取得原価 ÷ 40 × 2 以上（維持の発注は現金 − WC_min − 未払いから出し、分割払いで 2 期分が要る。差額は資本金）。
        /// </summary>
        private static void RaiseAiUsoEquipment(WorldState s, long masterSeed, Func<int, int, int> aiCovBp, bool exact)
        {
            int[] slots = NewGameWorld.InitialAiSlots(masterSeed);
            if (slots.Length != 3) throw new InvalidOperationException("選抜 AI が 3 社でない: " + slots.Length);
            int iEquip = AccountInfo.Index(Account.A03_EquipmentCost);
            int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);
            MacroRates rates = MacroRates.Compute(s);
            foreach (int c in slots)
            {
                if (!s.CompaniesArr[c].Active || !s.CompaniesArr[c].Listed)
                    throw new InvalidOperationException("選抜 AI が稼働・上場でない: " + c);
                Money delta = Money.Zero;
                for (int m = FirstUsoMarket; m < Dim.Markets; m++)
                {
                    long old = 0;
                    for (int g = 0; g < Dim.Gens; g++) old += s.EquipCost[WorldState.IdxCMG(c, m, g)].Raw;
                    long need = NetworkPhysics.RequiredEquipRawFor(Fx.OneRaw * aiCovBp(c, m) / 10_000, m);
                    long share = exact || need > old ? need : old;
                    for (int g = 0; g < Dim.Gens; g++)
                    {
                        int k = WorldState.IdxCMG(c, m, g);
                        long v = g == 0 ? share : 0;
                        s.EquipCost[k] = new Money(v);
                        s.Equip[k] = new Money(v);
                        s.Stations[k] = new Money(v);
                        s.EquipAge[k] = Fx.Zero;
                    }
                    delta += new Money(share - old);
                }
                s.Accounts[WorldState.IdxCA(c, iEquip)] += delta;
                Money paid = s.EquityPaid[c] + delta;
                s.Accounts[WorldState.IdxCA(c, iPaid)] = -paid;
                s.EquityPaid[c] = paid;
            }
            NetworkPhysics.RefreshCoverage(s);
            int iCash = AccountInfo.Index(Account.A01_Cash);
            foreach (int c in slots)
            {
                NewGameWorld.PlaceSubscribers(s, c, BusinessEconomy.SubscriberTotal(s, c) * AiSubscribersPct / 100);
                Money want = new Money(Politics.AuctionBidding.WcMin(s, c).Raw / 100 * AiCashWcPct
                                     + s.Accounts[WorldState.IdxCA(c, iEquip)].Raw / EconParams.LDepTicks * AiCashMaintTicks);
                if (want > s.Cash[c])
                {
                    s.EquityPaid[c] += want - s.Cash[c];
                    s.Cash[c] = want;
                    s.Accounts[WorldState.IdxCA(c, iCash)] = want;
                    s.Accounts[WorldState.IdxCA(c, iPaid)] = -s.EquityPaid[c];
                }
            }
            foreach (int c in slots) s.Undrawn[c] = BusinessEconomy.AvailableBorrowing(s, c, rates);
        }
    }
}
