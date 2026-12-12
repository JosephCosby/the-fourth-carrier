using System;
using Carrier.Core.Economy;
using Carrier.Core.Model;

namespace Carrier.Core.MinorEvents
{
    public static class MinorEventCatalog
    {
        public const int PlayerSlot = 0;

        /// <summary>`a_half`（設備の減価半減期）＝ 24 ティック。`docs/core/balance-sheet.md` §1 行 40［確定/範囲内可 20〜32］。</summary>
        public const long AHalfTicks = 24;

        /// <summary>
        /// 規則 1: トリガ条件を満たす (market, family) 1 組あたりの 1 ティックの発生確率（bp）。
        /// ★較正待ち（`docs/core/detailed-design/40-03-politics-law.md` §0.3 `event_rate[f]`。正本に数値が無い）。
        /// 暫定値: 1 ティックの新規が 1〜3 件に収まる規模（規則 2 が下限 1・上限 3 で挟む）。
        /// </summary>
        public const long EventRateBp = 2_000;

        public static long CapBp(MinorEventKind family, int variant) => (family, variant) switch
        {
            (MinorEventKind.Failure, 1) => 100,
            (MinorEventKind.Failure, 2) => 150,
            (MinorEventKind.Failure, 3) => 100,
            (MinorEventKind.LocalPriceCut, 1) => 200,
            (MinorEventKind.LocalPriceCut, 2) => 200,
            (MinorEventKind.LocalPriceCut, 3) => 150,
            (MinorEventKind.Complaint, 1) => 80,
            (MinorEventKind.Complaint, 2) => 50,
            (MinorEventKind.Complaint, 3) => 100,
            (MinorEventKind.Poaching, 1) => 120,
            (MinorEventKind.Poaching, 2) => 100,
            (MinorEventKind.Poaching, 3) => 150,
            (MinorEventKind.RegulatoryInquiry, 1) => 80,
            (MinorEventKind.RegulatoryInquiry, 2) => 50,
            (MinorEventKind.RegulatoryInquiry, 3) => 100,
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };

        /// <summary>選択肢の数（`docs/core/game-design.md` §11.2「提示される選択肢」列）。</summary>
        public static int ChoiceCount(MinorEventKind family, int variant) => (family, variant) switch
        {
            (MinorEventKind.Failure, 1) => 2,
            (MinorEventKind.Failure, 2) => 3,
            (MinorEventKind.Failure, 3) => 2,
            (MinorEventKind.LocalPriceCut, 1) => 3,
            (MinorEventKind.LocalPriceCut, 2) => 2,
            (MinorEventKind.LocalPriceCut, 3) => 2,
            (MinorEventKind.Complaint, 1) => 3,
            (MinorEventKind.Complaint, 2) => 2,
            (MinorEventKind.Complaint, 3) => 2,
            (MinorEventKind.Poaching, 1) => 2,
            (MinorEventKind.Poaching, 2) => 2,
            (MinorEventKind.Poaching, 3) => 2,
            (MinorEventKind.RegulatoryInquiry, 1) => 2,
            (MinorEventKind.RegulatoryInquiry, 2) => 2,
            (MinorEventKind.RegulatoryInquiry, 3) => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };

        public static string ChoiceLabelKey(MinorEventKind family, int variant, int choice)
            => $"sc29.choice.e{(int)family + 1}_{variant}.{choice}";

        /// <summary>当該マーケットの自社合計加入者数（3 セグメント合計）。</summary>
        public static long Load(WorldState s, int c, int m)
        {
            long n = 0;
            for (int seg = 0; seg < Dim.Segments; seg++) n += s.SubN[WorldState.IdxCMS(c, m, seg)];
            return n;
        }

        /// <summary>プレイヤーの現有アクティブ免許のうち ID 最小のもの（無ければ -1）。上記 doc の近似。</summary>
        public static int PlayerPrimaryLicenseIndex(WorldState s)
        {
            EntityId holder = s.CompaniesArr[PlayerSlot].Id;
            int best = -1; int bestId = int.MaxValue;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder != holder) continue;
                if (lic.Status != LicenseStatus.Active) continue;
                if (lic.Id.Value < bestId) { bestId = lic.Id.Value; best = i; }
            }
            return best;
        }

        /// <summary>
        /// `docs/core/game-design.md` §11.2「トリガ条件」列。`market` は 0..5。真偽は決定的（状態の純関数）。
        /// </summary>
        public static bool TriggerMet(WorldState s, MinorEventKind family, int variant, int market)
        {
            const int player = PlayerSlot;
            switch (family, variant)
            {
                case (MinorEventKind.Failure, 1):
                {
                    // 稼働率 ≥ 0.85 ⇔ load/capacity ≥ 0.85 ⇔ load*100 ≥ capacity*85
                    long capacity = QualityIndex.Capacity(s, player, market);
                    if (capacity <= 0) return false;
                    long load = Load(s, player, market);
                    return load * 100 >= capacity * 85;
                }
                case (MinorEventKind.Failure, 2):
                {
                    // 保有設備の平均経過年数 ≥ a_half
                    long sumAgeRaw = 0; long count = 0;
                    for (int g = 0; g < Dim.Gens; g++)
                    {
                        int k = WorldState.IdxCMG(player, market, g);
                        if (s.Stations[k].Raw == 0) continue;
                        sumAgeRaw += s.EquipAge[k].Raw; count++;
                    }
                    if (count == 0) return false;
                    long avgAgeRaw = sumAgeRaw / count;
                    return avgAgeRaw >= AHalfTicks * Fx.OneRaw;
                }
                case (MinorEventKind.Failure, 3):
                {
                    // headroom < 0.20 ⇔ load/capacity > 0.80 ⇔ load*100 > capacity*80
                    long capacity = QualityIndex.Capacity(s, player, market);
                    if (capacity <= 0) return false;
                    long load = Load(s, player, market);
                    return load * 100 > capacity * 80;
                }
                case (MinorEventKind.LocalPriceCut, 1):
                {
                    // AI 競合 1 社の当該セグメント価格が自社 −8% 以下（いずれかのセグメントで）
                    for (int seg = 0; seg < Dim.Segments; seg++)
                    {
                        Money pPlayer = s.P[WorldState.IdxCMS(player, market, seg)];
                        if (pPlayer.Raw <= 0) continue;
                        for (int c = 0; c < Dim.Companies; c++)
                        {
                            if (c == player || s.CompaniesArr[c].Kind != CompanyKind.Ai || !s.CompaniesArr[c].Active) continue;
                            Money pAi = s.P[WorldState.IdxCMS(c, market, seg)];
                            if (pAi.Raw <= 0) continue;
                            if (pAi.Raw * 100 <= pPlayer.Raw * 92) return true;
                        }
                    }
                    return false;
                }
                case (MinorEventKind.LocalPriceCut, 2):
                    // set-aside 経由の参入社が存在する（#71 entrants_used。マーケット非依存）
                    return s.EntrantsUsed > 0;
                case (MinorEventKind.LocalPriceCut, 3):
                {
                    // 競合の販売費（#16 ad_budget・bp）が自社比 +20%
                    long selfBp = s.AdBudget[player].Raw;
                    for (int c = 0; c < Dim.Companies; c++)
                    {
                        if (c == player || s.CompaniesArr[c].Kind != CompanyKind.Ai || !s.CompaniesArr[c].Active) continue;
                        if (s.AdBudget[c].Raw * 10 > selfBp * 12) return true;
                    }
                    return false;
                }
                case (MinorEventKind.Complaint, 1):
                {
                    // マーケット人口カバレッジ < 義務水準 + 0.10（近似: 現有免許の全国の段の最初の目標。開局の段は 5〜10% で近似に低すぎる）
                    int li = PlayerPrimaryLicenseIndex(s);
                    if (li < 0 || s.Licenses[li].Milestones is not { Length: > 0 } ms) return false;
                    License primary = s.Licenses[li];
                    int stage = Carrier.Core.Law.LicenseRules.IsOpeningStage(in primary, 0) ? 1 : 0;
                    Fx obligation = ms[stage].TargetCov;
                    Fx cov = s.Cov[WorldState.IdxCM(player, market)];
                    return cov.Raw < obligation.Raw + (Fx.OneRaw / 10);
                }
                case (MinorEventKind.Complaint, 2):
                {
                    // 規制対象セグメント ARPU が市場平均 +10% 超（加重平均。全セグメント横断で判定）
                    for (int seg = 0; seg < Dim.Segments; seg++)
                    {
                        Money pPlayer = s.P[WorldState.IdxCMS(player, market, seg)];
                        if (pPlayer.Raw <= 0) continue;
                        Int128 weightedSum = 0; long totalN = 0;
                        for (int c = 0; c < Dim.Companies; c++)
                        {
                            if (!s.CompaniesArr[c].Active) continue;
                            int k = WorldState.IdxCMS(c, market, seg);
                            long n = s.SubN[k];
                            if (n <= 0) continue;
                            weightedSum += (Int128)s.P[k].Raw * n; totalN += n;
                        }
                        if (totalN <= 0) continue;
                        // pPlayer > avg*1.10 ⇔ pPlayer*totalN*10 > weightedSum*11
                        if ((Int128)pPlayer.Raw * totalN * 10 > weightedSum * 11) return true;
                    }
                    return false;
                }
                case (MinorEventKind.Complaint, 3):
                {
                    // 当該ティックに新規 capex 発注がある
                    for (int i = 0; i < s.CapexOrders.Count; i++)
                    {
                        CapexOrder o = s.CapexOrders[i];
                        if (o.Company == s.CompaniesArr[player].Id && o.Market.Value == market
                            && o.OrderTick.Value == s.Tick.Value) return true;
                    }
                    return false;
                }
                case (MinorEventKind.Poaching, 1):
                    return s.WageIndex.Raw < Fx.OneRaw;
                case (MinorEventKind.Poaching, 2):
                {
                    // 直近4ティック純増数が業界平均以下 ——`#85 hist` は会社次元を持たない（D-8）ため
                    // 多ティック純増の厳密な再現は不可。**近似**: 当ティックの加入者水準を
                    // AI 各社の平均と比較する（判定記録に明記）。
                    // **退化ケースの除外**: 業界（AI 各社）の合計が 0（誰も加入者を獲得していない
                    // 段階）では「業界平均」自体が無意味であり、`0 ≤ 0` を恒真として誤検出しない
                    // （ゲーム開始直後に本行が常時トリガするのを防ぐ。判定記録に明記）。
                    long playerN = Load(s, player, market);
                    long sumAi = 0; int cnt = 0;
                    for (int c = 0; c < Dim.Companies; c++)
                    {
                        if (c == player || s.CompaniesArr[c].Kind != CompanyKind.Ai || !s.CompaniesArr[c].Active) continue;
                        sumAi += Load(s, c, market); cnt++;
                    }
                    if (cnt == 0 || sumAi <= 0) return false;
                    return playerN * cnt <= sumAi;
                }
                case (MinorEventKind.Poaching, 3):
                    return s.WageIndex < Economy.LaborModel.RThr && s.Scandal.Raw > 0;
                case (MinorEventKind.RegulatoryInquiry, 1):
                {
                    // 直近4ティックにマイルストーン進捗の遅れ（近似: 期限超過の未達マイルストーンが存在）
                    int li = PlayerPrimaryLicenseIndex(s);
                    if (li < 0 || s.Licenses[li].Milestones is not { } ms) return false;
                    foreach (Milestone m in ms)
                        if (!m.Met && m.Deadline.Value < s.Tick.Value) return true;
                    return false;
                }
                case (MinorEventKind.RegulatoryInquiry, 2):
                    // 直近4ティックに料金改定が2回以上——回数を追う既存状態が無く、新規状態も
                    // 作らない（`docs/core/game-design.md` 849）ため、正本のデータで判別不能。個別に発生しない
                    // （判定記録に明記。他の2件・規則2の最低保証が全体の発生を担保する）。
                    return false;
                case (MinorEventKind.RegulatoryInquiry, 3):
                {
                    // USO 指定マーケットの品質ティアが2に近い（近似: 現有免許の Tier==2）
                    int li = PlayerPrimaryLicenseIndex(s);
                    return li >= 0 && s.Licenses[li].Tier == 2;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(variant));
            }
        }

        /// <summary>規則2「同一(market,family)についてトリガ条件を満たす候補のうちID昇順の1件」。0=無し。</summary>
        public static int SelectVariant(WorldState s, MinorEventKind family, int market)
        {
            for (int v = 1; v <= 3; v++)
                if (TriggerMet(s, family, v, market)) return v;
            return 0;
        }
    }
}
