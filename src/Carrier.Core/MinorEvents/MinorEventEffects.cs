using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;

namespace Carrier.Core.MinorEvents
{
    internal static class MinorEventEffects
    {
        private const int PlayerSlot = MinorEventCatalog.PlayerSlot;

        private static Money CapMoney(WorldState s, MinorEventKind family, int variant)
            => Round.Ceil(RevenueBase.Revenue4(s, PlayerSlot), MinorEventCatalog.CapBp(family, variant), Scale.Bp);

        private static Fx CapFraction(WorldState s, MinorEventKind family, int variant)
            => new Fx(MinorEventCatalog.CapBp(family, variant) * Fx.OneRaw / 10_000L);

        private static void Pay(WorldState s, LedgerBuffer buf, Account account, FsCode fs, Money amount)
        {
            EntityId co = s.CompaniesArr[PlayerSlot].Id;
            EconomyLedger.PostCash(buf, co, account, new Money(-amount.Raw), fs);
        }

        /// <summary>加入者控除（q・churn・share・純増数の代理。doc 冒頭の設計根拠を見よ）。</summary>
        private static void DegradeSubscribers(WorldState s, int market, Fx fraction)
        {
            for (int seg = 0; seg < Dim.Segments; seg++)
            {
                int k = WorldState.IdxCMS(PlayerSlot, market, seg);
                long n = s.SubN[k];
                if (n <= 0) continue;
                long loss = (long)(((Int128)n * fraction.Raw) / Fx.OneRaw);
                long next = n - loss;
                s.SubN[k] = next < 0 ? 0 : next;   // `System.Math` は C9 で禁止（禁止 API 検査）
            }
        }

        private static void BumpOpinion(WorldState s, int index, Fx delta)
            => s.Opinion[index] = s.Opinion[index] - delta;

        private static void NudgeWageIndex(WorldState s, Fx delta)
        {
            Fx next = s.WageIndex + delta;
            // 下限のみガード（`docs/core/detailed-design/40-03-politics-law.md` §6.4: r ≤ 0 は ComputeEmployees の分母を破綻させる。
            // `WageIndexOutOfRange` と同じ確定下限。上限は正本に規定が無く発明しない）。
            const long floorRaw = Fx.OneRaw / 100; // r = 0.01（構造的下限に十分な余裕を持つ最小値）
            s.WageIndex = next.Raw < floorRaw ? new Fx(floorRaw) : next;
        }

        private static void BumpViolations(WorldState s)
        {
            int li = MinorEventCatalog.PlayerPrimaryLicenseIndex(s);
            if (li < 0) return; // 現有免許が無ければ加算先が無い（サイレントではなく構造的に空。判定記録に明記）
            License lic = s.Licenses[li];
            // 第 4 段以降の違反の計上は制裁ラダー（`SanctionLadder`・M-9／LIC-10）だけが持つ。小粒事象が足すと
            // 是正期間中の再違反が毎ティック計上され REG-LADDER 検査に反するので、この段では足さない。
            if (lic.CurrentSanctionStep >= 4) return;
            lic.Violations += 1;
            s.Licenses[li] = lic;
        }

        private static void DelayPlayerCapexInMarket(WorldState s, int market)
        {
            for (int i = 0; i < s.CapexOrders.Count; i++)
            {
                CapexOrder o = s.CapexOrders[i];
                if (o.Company == s.CompaniesArr[PlayerSlot].Id && o.Market.Value == market
                    && o.OrderTick.Value == s.Tick.Value)
                {
                    o.OrderTick = new TickIndex(o.OrderTick.Value + 1);
                    s.CapexOrders[i] = o;
                }
            }
        }

        /// <summary>選択された `Choice` の効果を適用する（`docs/core/game-design.md` §11.2 の 15 行×選択肢）。</summary>
        public static void ApplyChoice(WorldState s, LedgerBuffer buf, EventBuffer ev, MinorEvent e, int choice)
        {
            int market = e.Target.Value;
            Money cap = CapMoney(s, e.Kind, e.Variant);
            Fx frac = CapFraction(s, e.Kind, e.Variant);

            switch (e.Kind, e.Variant, choice)
            {
                // ── E1 設備故障 ──────────────────────────────────────────
                case (MinorEventKind.Failure, 1, 0): Pay(s, buf, Account.P03_EquipmentMaintenance, FsCode.S2, cap); break;
                case (MinorEventKind.Failure, 1, 1): DegradeSubscribers(s, market, frac); break;
                case (MinorEventKind.Failure, 2, 0): Pay(s, buf, Account.A03_EquipmentCost, FsCode.S1, cap); break;
                case (MinorEventKind.Failure, 2, 1): Pay(s, buf, Account.P03_EquipmentMaintenance, FsCode.S2, cap); break;
                case (MinorEventKind.Failure, 2, 2): DegradeSubscribers(s, market, frac); break;
                case (MinorEventKind.Failure, 3, 0): Pay(s, buf, Account.A03_EquipmentCost, FsCode.S1, cap); break;
                case (MinorEventKind.Failure, 3, 1): DegradeSubscribers(s, market, frac); break;

                // ── E2 局地的値下げ ──────────────────────────────────────
                case (MinorEventKind.LocalPriceCut, 1, 0): break; // 追随: 料金改定そのものが対応（追加効果なし）
                case (MinorEventKind.LocalPriceCut, 1, 1): DegradeSubscribers(s, market, frac); break;
                case (MinorEventKind.LocalPriceCut, 1, 2): Pay(s, buf, Account.P04_SellingAdvertising, FsCode.S2, cap); break;
                case (MinorEventKind.LocalPriceCut, 2, 0): break; // 追随
                case (MinorEventKind.LocalPriceCut, 2, 1): DegradeSubscribers(s, market, frac); break;
                case (MinorEventKind.LocalPriceCut, 3, 0): Pay(s, buf, Account.P04_SellingAdvertising, FsCode.S2, cap); break;
                case (MinorEventKind.LocalPriceCut, 3, 1): DegradeSubscribers(s, market, frac); break;

                // ── E3 地域苦情 ──────────────────────────────────────────
                case (MinorEventKind.Complaint, 1, 0): Pay(s, buf, Account.A03_EquipmentCost, FsCode.S1, cap); break;
                case (MinorEventKind.Complaint, 1, 1): Pay(s, buf, Account.P05_OtherOperating, FsCode.S2, cap); break;
                case (MinorEventKind.Complaint, 1, 2): BumpOpinion(s, OpinionModel.ICover, frac); break;
                case (MinorEventKind.Complaint, 2, 0): break; // 該当プラン改定
                case (MinorEventKind.Complaint, 2, 1): BumpOpinion(s, OpinionModel.IAfford, frac); break;
                case (MinorEventKind.Complaint, 3, 0): Pay(s, buf, Account.P05_OtherOperating, FsCode.S2, cap); break;
                case (MinorEventKind.Complaint, 3, 1):
                    DelayPlayerCapexInMarket(s, market);
                    BumpOpinion(s, OpinionModel.ICover, new Fx(frac.Raw / 2));
                    break;

                // ── E4 引き抜き ──────────────────────────────────────────
                case (MinorEventKind.Poaching, 1, 0): NudgeWageIndex(s, frac); break;
                case (MinorEventKind.Poaching, 1, 1): NudgeWageIndex(s, -frac); break;
                case (MinorEventKind.Poaching, 2, 0): Pay(s, buf, Account.P04_SellingAdvertising, FsCode.S2, cap); break;
                case (MinorEventKind.Poaching, 2, 1): DegradeSubscribers(s, market, frac); break;
                case (MinorEventKind.Poaching, 3, 0): NudgeWageIndex(s, frac); break;
                case (MinorEventKind.Poaching, 3, 1): NudgeWageIndex(s, -frac); break;

                // ── E5 規制照会 ──────────────────────────────────────────
                case (MinorEventKind.RegulatoryInquiry, 1, 0): Pay(s, buf, Account.A03_EquipmentCost, FsCode.S1, cap); break;
                case (MinorEventKind.RegulatoryInquiry, 1, 1): BumpViolations(s); break;
                case (MinorEventKind.RegulatoryInquiry, 2, 0): break; // 表示修正（無償）
                case (MinorEventKind.RegulatoryInquiry, 2, 1):
                    Pay(s, buf, Account.P15_FinesAndFees, FsCode.S7, cap);
                    BumpViolations(s);
                    break;
                case (MinorEventKind.RegulatoryInquiry, 3, 0): Pay(s, buf, Account.A03_EquipmentCost, FsCode.S1, cap); break;
                case (MinorEventKind.RegulatoryInquiry, 3, 1):
                    BumpViolations(s);
                    BumpOpinion(s, OpinionModel.ICover, frac);
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(choice),
                        $"未定義の選択肢: {e.Kind}-{e.Variant} choice={choice}（T0 の Validate を必ず経由すること）");
            }
        }

        /// <summary>
        /// 放置（応答なしのまま失効）の代償。`docs/core/game-design.md` §11.2「未対応時の作用先」列の変数だけを、
        /// 上限比率ぶん 1 回動かす。現金は記帳しない（支出は対応した側だけが負う）。
        /// 各行は同じ表の「放置／据え置き／無視」に当たる選択肢の状態効果と一致させる
        /// （E1-3・E2-3 は能動的な選択肢が 2 つなので作用先の列から決める）。
        /// </summary>
        public static void ApplyNeglect(WorldState s, MinorEvent e)
        {
            int market = e.Target.Value;
            Fx frac = CapFraction(s, e.Kind, e.Variant);
            switch (e.Kind, e.Variant)
            {
                // E1: q（E1-2 は維持費も作用先だが、現金を動かさないので q のみ）、E1-3 は q・churn
                case (MinorEventKind.Failure, _): DegradeSubscribers(s, market, frac); break;
                // E2: 当該市場のシェア・N 流入・純増数
                case (MinorEventKind.LocalPriceCut, _): DegradeSubscribers(s, market, frac); break;
                // E3: O_cover／O_afford、E3-3 は capex 進捗も遅らせる
                case (MinorEventKind.Complaint, 1): BumpOpinion(s, OpinionModel.ICover, frac); break;
                case (MinorEventKind.Complaint, 2): BumpOpinion(s, OpinionModel.IAfford, frac); break;
                case (MinorEventKind.Complaint, 3):
                    DelayPlayerCapexInMarket(s, market);
                    BumpOpinion(s, OpinionModel.ICover, frac);
                    break;
                // E4: turnover・保守効率・p_strike（賃金指数の据え置き側 ＝ 低下）、E4-2 は純増数
                case (MinorEventKind.Poaching, 2): DegradeSubscribers(s, market, frac); break;
                case (MinorEventKind.Poaching, _): NudgeWageIndex(s, -frac); break;
                // E5: violations、E5-3 は O_cover も
                case (MinorEventKind.RegulatoryInquiry, 3):
                    BumpViolations(s);
                    BumpOpinion(s, OpinionModel.ICover, frac);
                    break;
                case (MinorEventKind.RegulatoryInquiry, _): BumpViolations(s); break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(e), $"未定義の事象: {e.Kind}-{e.Variant}");
            }
        }

        /// <summary>
        /// 規則 5（`EscalateUnattended`）: 通常の作用先への影響を飽和させ、代わりに
        /// `violations` または `O_*` への加算を 1 段階上げる（`docs/core/detailed-design/40-03-politics-law.md` §7）。
        /// </summary>
        public static void ApplyUnattendedEscalation(WorldState s, LedgerBuffer buf, EventBuffer ev, MinorEvent e)
        {
            if (e.Kind == MinorEventKind.RegulatoryInquiry)
                BumpViolations(s);
            else
                BumpOpinion(s, OpinionModel.ICover, CapFraction(s, e.Kind, e.Variant));
        }
    }
}
