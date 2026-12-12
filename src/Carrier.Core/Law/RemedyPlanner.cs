using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Law
{
    public readonly struct RemedyPlan
    {
        /// <summary>マーケットごとの譲渡比率（bp。5% 刻み ＝ 500 の倍数）。</summary>
        public readonly long[] DivestBp;
        /// <summary>マーケットごとの譲渡先（AT-13。`EntityId.None` ＝ 譲渡不要）。</summary>
        public readonly EntityId[] Buyer;
        /// <summary>AT-15: 追加で免許の返上を課すか。</summary>
        public readonly bool RequiresLicenseSurrender;
        /// <summary>返上対象の免許（`RequiresLicenseSurrender` が真のときのみ有効）。</summary>
        public readonly EntityId SurrenderedLicense;
        /// <summary>AT-14: 履行可能か（買い手不在・条件到達不能なら偽）。</summary>
        public readonly bool Feasible;
        /// <summary>履行不能のときの当該マーケット（−1 ＝ 該当なし）。</summary>
        public readonly int InfeasibleMarket;

        public RemedyPlan(long[] divestBp, EntityId[] buyer, bool surrender, EntityId surrenderedLicense,
                          bool feasible, int infeasibleMarket)
        {
            DivestBp = divestBp; Buyer = buyer;
            RequiresLicenseSurrender = surrender; SurrenderedLicense = surrenderedLicense;
            Feasible = feasible; InfeasibleMarket = infeasibleMarket;
        }

        public int MarketsWithDivestiture()
        {
            int n = 0;
            for (int m = 0; m < Dim.Markets; m++) if (DivestBp[m] > 0) n++;
            return n;
        }
    }

    public static class RemedyPlanner
    {
        public static RemedyPlan Plan(WorldState s, in MergerPair pair, in PresenceRule rule)
        {
            var divest = new long[Dim.Markets];
            var buyer = new EntityId[Dim.Markets];
            for (int m = 0; m < Dim.Markets; m++) buyer[m] = EntityId.None;

            Span<int> order = stackalloc int[Dim.Markets];
            OrderMarketsByDeltaHhiDesc(s, in pair, order);

            bool feasible = true;
            int infeasible = -1;

            for (int k = 0; k < Dim.Markets; k++)
            {
                int m = order[k];
                if (Satisfied(s, m, in pair, in rule, 0, EntityId.None)) continue;

                long f = 0;
                EntityId b = EntityId.None;
                bool ok = false;
                while (f < Scale.Bp)
                {
                    f += LawParams.RemedyStepBp;                       // 5% 刻み
                    b = ChooseBuyer(s, m, in pair, in rule, f);
                    if (!b.IsValid) continue;                          // この規模では買い手がいない
                    if (Satisfied(s, m, in pair, in rule, f, b)) { ok = true; break; }
                }
                if (!ok) { feasible = false; infeasible = m; break; }
                divest[m] = f;
                buyer[m] = b;
            }

            bool surrender = false;
            EntityId surrenderedLicense = EntityId.None;
            if (feasible && SnatAfterRemedyAtLeast(s, in pair, divest, LawParams.SnatHardBlockBp))
            {
                surrenderedLicense = PickLicenseToSurrender(s, in pair);
                surrender = surrenderedLicense.IsValid;
            }

            return new RemedyPlan(divest, buyer, surrender, surrenderedLicense, feasible, infeasible);
        }

        /// <summary>AT-9 の 1: ΔHHI_m の降順。同値は添字昇順（決定性・AR-1）。挿入ソート（C9: 添字順反復）。</summary>
        public static void OrderMarketsByDeltaHhiDesc(WorldState s, in MergerPair pair, Span<int> order)
        {
            Span<long> key = stackalloc long[Dim.Markets];
            for (int m = 0; m < Dim.Markets; m++)
            {
                order[m] = m;
                long total = Concentration.MarketTotalSubs(s, m);
                key[m] = total <= 0 ? 0 : DeltaHhiPpm(s, m, in pair, total);
            }
            for (int i = 1; i < Dim.Markets; i++)
            {
                int oi = order[i]; long ki = key[oi];
                int j = i - 1;
                while (j >= 0 && key[order[j]] < ki) { order[j + 1] = order[j]; j--; }
                order[j + 1] = oi;
            }
        }

        private static long DeltaHhiPpm(WorldState s, int m, in MergerPair pair, long total)
        {
            Int128 d = Concentration.SumSqPost(s, m, in pair) - Concentration.SumSqPre(s, m);
            if (d <= Int128.Zero) return 0;
            return DivRound.NarrowToInt64(
                DivRound.Div(d * 10_000 * Scale.Ppm, (Int128)total * total, Rounding.Floor), "DeltaHhiPpm");
        }

        private static void PostRemedySubs(WorldState s, int m, in MergerPair pair,
                                           long divestBp, EntityId buyer, Span<long> outSubs)
        {
            int a = Concentration.SlotOf(s, pair.Acquirer);
            int bslot = buyer.IsValid ? Concentration.SlotOf(s, buyer) : -1;
            for (int c = 0; c < Dim.Companies; c++)
                outSubs[c] = s.CompaniesArr[c].Active ? Concentration.SubsInMarketPost(s, c, m, in pair) : 0;
            if (divestBp <= 0 || bslot < 0 || a < 0) return;
            long merged = outSubs[a];
            long qty = DivRound.NarrowToInt64(
                DivRound.Div((Int128)merged * divestBp, (Int128)Scale.Bp, Rounding.Ceiling), "PostRemedySubs");
            if (qty > merged) qty = merged;
            outSubs[a] = merged - qty;
            outSubs[bslot] += qty;
        }

        private static bool PresentAfterRemedy(WorldState s, int c, int m, in MergerPair pair,
                                               in PresenceRule rule, long divestBp, EntityId buyer)
        {
            int a = Concentration.SlotOf(s, pair.Acquirer);
            int t = Concentration.SlotOf(s, pair.Target);
            if (c == t) return false;

            bool hasLicense = Concentration.HoldsActiveLicense(s, Concentration.IdOf(s, c));
            if (c == a && t >= 0) hasLicense = hasLicense || Concentration.HoldsActiveLicense(s, Concentration.IdOf(s, t));
            if (rule.RequireActiveLicense && !hasLicense) return false;
            if (!rule.RequireCoverage) return s.CompaniesArr[c].Active;
            if (!s.CompaniesArr[c].Active) return false;

            long cov = s.Cov[WorldState.IdxCM(c, m)].Raw;
            long covMerged = a < 0 ? 0
                : s.Cov[WorldState.IdxCM(a, m)].Raw + (t >= 0 ? s.Cov[WorldState.IdxCM(t, m)].Raw : 0);

            if (c == a) cov = covMerged;
            long transferred = divestBp <= 0 ? 0 : DivRound.NarrowToInt64(
                DivRound.Div((Int128)covMerged * divestBp, (Int128)Scale.Bp, Rounding.Floor), "PresentAfterRemedy");
            if (buyer.IsValid && c == Concentration.SlotOf(s, buyer)) cov += transferred;
            else if (c == a) cov -= transferred;
            if (cov < 0) cov = 0;

            return (Int128)cov * Scale.Bp >= (Int128)rule.CovThresholdBp * Fx.OneRaw;
        }

        /// <summary>AT-9 の 3: （HHI_m &lt; 2500 または ΔHHI_m &lt; 150）かつ n_m ≥ 3。</summary>
        public static bool Satisfied(WorldState s, int m, in MergerPair pair, in PresenceRule rule,
                                     long divestBp, EntityId buyer)
        {
            long total = Concentration.MarketTotalSubs(s, m);
            Span<long> subs = stackalloc long[Dim.Companies];
            PostRemedySubs(s, m, in pair, divestBp, buyer, subs);

            bool hhiOk;
            if (total <= 0) hhiOk = true;
            else
            {
                Int128 sumSq = Int128.Zero;
                for (int c = 0; c < Dim.Companies; c++) sumSq += (Int128)subs[c] * subs[c];
                bool lt2500 = (Int128)10_000 * sumSq < (Int128)LawParams.HhiSafeHigh * total * total;
                Int128 d = (Int128)10_000 * (sumSq - Concentration.SumSqPre(s, m));
                bool dLt150 = d < (Int128)LawParams.DeltaHhiSafe * total * total;
                hhiOk = lt2500 || dLt150;
            }

            int n = 0;
            for (int c = 0; c < Dim.Companies; c++)
                if (PresentAfterRemedy(s, c, m, in pair, in rule, divestBp, buyer)) n++;

            return hhiOk && n >= LawParams.MinOperatorsPost;
        }

        /// <summary>AT-9 の 5: 全マーケットの譲渡後にも S_nat^post ≥ bp が残るか。</summary>
        public static bool SnatAfterRemedyAtLeast(WorldState s, in MergerPair pair, long[] divestBp, long bp)
        {
            long total = Concentration.NationalTotalSubs(s);
            if (total <= 0) return false;
            int a = Concentration.SlotOf(s, pair.Acquirer);
            if (a < 0) return false;
            long post = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long merged = Concentration.SubsInMarketPost(s, a, m, in pair);
                long qty = divestBp[m] <= 0 ? 0 : DivRound.NarrowToInt64(
                    DivRound.Div((Int128)merged * divestBp[m], (Int128)Scale.Bp, Rounding.Ceiling), "SnatAfterRemedy");
                if (qty > merged) qty = merged;
                post += merged - qty;
            }
            return (Int128)post * Scale.Bp >= (Int128)bp * total;
        }

        public static long PostRemedyHhiBp(WorldState s, int m, in MergerPair pair, long divestBp, EntityId buyer)
        {
            long total = Concentration.MarketTotalSubs(s, m);
            if (total <= 0) return 0;
            Span<long> subs = stackalloc long[Dim.Companies];
            PostRemedySubs(s, m, in pair, divestBp, buyer, subs);
            Int128 sumSq = Int128.Zero;
            for (int c = 0; c < Dim.Companies; c++) sumSq += (Int128)subs[c] * subs[c];
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)10_000 * sumSq, (Int128)total * total, Rounding.Floor),
                "RemedyPlanner.PostRemedyHhiBp");
        }

        public static long PostRemedySnatBp(WorldState s, in MergerPair pair, long[] divestBp)
        {
            long total = Concentration.NationalTotalSubs(s);
            if (total <= 0) return 0;
            int a = Concentration.SlotOf(s, pair.Acquirer);
            if (a < 0) return 0;
            long post = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long merged = Concentration.SubsInMarketPost(s, a, m, in pair);
                long qty = divestBp[m] <= 0 ? 0 : DivRound.NarrowToInt64(
                    DivRound.Div((Int128)merged * divestBp[m], (Int128)Scale.Bp, Rounding.Ceiling),
                    "RemedyPlanner.PostRemedySnatBp");
                if (qty > merged) qty = merged;
                post += merged - qty;
            }
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)post * Scale.Bp, (Int128)total, Rounding.Floor),
                "RemedyPlanner.PostRemedySnatBp");
        }

        // ── AT-11／AT-12 譲渡対価 ─────────────────────────────────────────────

        /// <summary>
        /// **AT-11** 加入者基盤成分 ＝ 譲渡加入者数 × ARPU_m × (1 − churn_m)^4 × ν（ν ＝ 6.0）。
        /// **切り捨て**（§0.5 #8。プレイヤーが受け取る側）。決定的で確率成分を持たない。
        /// </summary>
        public static Money SubscriberBaseValue(WorldState s, int sellerSlot, int m, long qty)
        {
            if (qty <= 0) return Money.Zero;
            long subs = Concentration.SubsInMarket(s, sellerSlot, m);
            if (subs <= 0) return Money.Zero;

            // ARPU_m（当該マーケットの加入者加重平均料金）
            Money revenue = Money.Zero;
            for (int g = 0; g < Dim.Segments; g++)
            {
                int k = WorldState.IdxCMS(sellerSlot, m, g);
                revenue += s.P[k] * s.SubN[k];
            }
            Money arpuTimesQty = Round.Floor(revenue, qty, subs);      // ARPU_m × 譲渡加入者数

            // (1 − churn_m)^4。churn は #15 churn_acc（Fx・0..1）の加入者加重平均を用いる。
            Fx churn = MarketChurn(s, sellerSlot, m);
            Fx one = Fx.One;
            Fx factor = one - churn;
            if (factor.Raw < 0) factor = Fx.Zero;
            Fx pow = Fx.One;
            for (int i = 0; i < LawParams.NuChurnHorizon; i++) pow = Fx.Mul(pow, factor, Rounding.Floor);

            Money v = Fx.MulToMoney(arpuTimesQty, pow, Rounding.Floor);
            return Round.Floor(v, LawParams.NuBp, Scale.Bp);            // × ν ＝ 6.0
        }

        private static Fx MarketChurn(WorldState s, int slot, int m)
        {
            long subs = 0; Int128 acc = Int128.Zero;
            for (int g = 0; g < Dim.Segments; g++)
            {
                int k = WorldState.IdxCMS(slot, m, g);
                long n = s.SubN[k];
                if (n <= 0) continue;
                subs += n;
                acc += (Int128)s.ChurnAcc[k].Raw * n;
            }
            if (subs <= 0) return Fx.Zero;
            long raw = DivRound.NarrowToInt64(DivRound.Div(acc, (Int128)subs, Rounding.Floor), "MarketChurn");
            if (raw < 0) raw = 0;
            if (raw > Fx.OneRaw) raw = Fx.OneRaw;
            return new Fx(raw);
        }

        /// <summary>
        /// **AT-12** 設備成分 ＝ Σ 中古設備価格関数(世代, 経過年数, 稼働率)。
        /// **買収時の企業価値評価と同一の関数**（`BusinessEconomy.UsedEquipmentValue`。FR-884・FR-885）を用いる。
        /// </summary>
        public static Money EquipmentComponent(WorldState s, int sellerSlot, int m, long divestBp)
        {
            if (divestBp <= 0) return Money.Zero;
            Money total = Money.Zero;
            for (int g = 0; g < Dim.Gens; g++)
            {
                int k = WorldState.IdxCMG(sellerSlot, m, g);
                Money book = s.Equip[k];
                if (book.Raw <= 0) continue;
                Money part = Round.Floor(book, divestBp, Scale.Bp);
                if (part.Raw <= 0) continue;
                total += Economy.BusinessEconomy.UsedEquipmentValue(s, sellerSlot, m, g, part);
            }
            return total;
        }

        /// <summary>事業価格 ＝ 設備成分 ＋ 加入者基盤成分（AT-12。買収時評価と同一式）。</summary>
        public static Money Consideration(WorldState s, in MergerPair pair, int m, long divestBp)
        {
            int a = Concentration.SlotOf(s, pair.Acquirer);
            int t = Concentration.SlotOf(s, pair.Target);
            if (a < 0) return Money.Zero;
            long merged = Concentration.SubsInMarketPost(s, a, m, in pair);
            long qty = divestBp <= 0 ? 0 : DivRound.NarrowToInt64(
                DivRound.Div((Int128)merged * divestBp, (Int128)Scale.Bp, Rounding.Ceiling), "Consideration");

            Money equip = EquipmentComponent(s, a, m, divestBp);
            if (t >= 0) equip += EquipmentComponent(s, t, m, divestBp);
            Money subsVal = SubscriberBaseValue(s, a, m, qty);
            if (t >= 0) subsVal += SubscriberBaseValue(s, t, m, qty);
            return equip + subsVal;
        }

        // ── AT-13／AT-14 買い手 ───────────────────────────────────────────────

        public static EntityId ChooseBuyer(WorldState s, int m, in MergerPair pair,   // AT-13 は受容関数の最大。今は現金最大 DEFER(D-44)
                                           in PresenceRule rule, long divestBp)
        {
            Money price = Consideration(s, in pair, m, divestBp);
            EntityId best = EntityId.None;
            Money bestCash = Money.Zero;
            for (int c = 0; c < Dim.Companies; c++)
            {
                Company co = s.CompaniesArr[c];
                if (!co.Active) continue;
                if (co.Kind != CompanyKind.Ai) continue;                 // AI 競合のみ（プールは不可）
                if (co.Id == pair.Acquirer || co.Id == pair.Target) continue;
                if (!Concentration.HoldsActiveLicense(s, co.Id)) continue;
                if (s.Cash[c] < price) continue;
                if (!best.IsValid || s.Cash[c] > bestCash
                    || (s.Cash[c] == bestCash && co.Id.Value < best.Value))
                { best = co.Id; bestCash = s.Cash[c]; }
            }
            return best;
        }

        /// <summary>
        /// AT-15: 返上する免許。**正本は「どの免許か」を定めていない**（§12 F-08）。
        /// 決定的に、被買収社から移転してくる免許のうち ID 最小のもの、無ければ買収社の ID 最小のもの。
        /// </summary>
        public static EntityId PickLicenseToSurrender(WorldState s, in MergerPair pair)
        {
            EntityId best = EntityId.None;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Status != LicenseStatus.Active) continue;
                if (l.Holder != pair.Target) continue;
                if (!best.IsValid || l.Id.Value < best.Value) best = l.Id;
            }
            if (best.IsValid) return best;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Status != LicenseStatus.Active) continue;
                if (l.Holder != pair.Acquirer) continue;
                if (!best.IsValid || l.Id.Value < best.Value) best = l.Id;
            }
            return best;
        }

        // ── 執行（AT-9b・AT-9c）───────────────────────────────────────────────

        public static void Order(WorldState s, in MergerPair pair, in RemedyPlan plan, LawParams p,
                                 LedgerBuffer buf, EventBuffer ev)
        {
            if (!plan.Feasible) return;
            int a = Concentration.SlotOf(s, pair.Acquirer);
            if (a < 0) return;
            int t = Concentration.SlotOf(s, pair.Target);

            ev.Add(new LawEvent.RemedyOrdered(pair.Acquirer, pair.Target,
                plan.MarketsWithDivestiture(), plan.RequiresLicenseSurrender ? 1 : 0));
            ev.Add(new LawEvent.RemedyAssetsFrozen(pair.Acquirer,
                s.Tick + (LawParams.RemedyTranches - 1), s.Tick));      // AT-9c: 評価は確定ティックで固定

            Span<Money> tranche = stackalloc Money[LawParams.RemedyTranches];
            Span<long> ratio = stackalloc long[LawParams.RemedyTranches];
            for (int i = 0; i < LawParams.RemedyTranches; i++) ratio[i] = 1;

            for (int m = 0; m < Dim.Markets; m++)
            {
                long f = plan.DivestBp[m];
                if (f <= 0) continue;
                EntityId buyer = plan.Buyer[m];
                if (!buyer.IsValid) continue;                            // AT-14（Plan が偽を返すはず）
                int buyerSlot = Concentration.SlotOf(s, buyer);

                Money price = Consideration(s, in pair, m, f);
                Money accumDep = Money.Zero;
                Money cost = DeductEquipmentFraction(s, a, m, f, ref accumDep);
                if (t >= 0) cost += DeductEquipmentFraction(s, t, m, f, ref accumDep);
                if (accumDep > cost) accumDep = cost;

                // **F4-b**（AT-13 の AI 競合が相手）。**F4-a（プール）は呼ばない。**
                Economy.EconomyLedger.PostAssetSaleToPeer(buf, pair.Acquirer, buyer, price, cost, accumDep);

                TransferSubscribers(s, a, buyerSlot, m, f);
                if (t >= 0) TransferSubscribers(s, t, buyerSlot, m, f);

                // AT-9b の分割スケジュール（総和 ＝ price。残余は最終ティックへ。§0.5 X-3／X-5）
                Round.TailResidue(price, ratio, LawParams.RemedyTranches, tranche);
                for (int i = 0; i < LawParams.RemedyTranches; i++)
                    ev.Add(new LawEvent.RemedyTranche(pair.Acquirer, buyer, m, tranche[i], i));
            }

            if (plan.RequiresLicenseSurrender && plan.SurrenderedLicense.IsValid)
                SurrenderLicense(s, plan.SurrenderedLicense, buf, ev);
        }

        private static Money DeductEquipmentFraction(WorldState s, int slot, int m, long f, ref Money accumDep)
        {
            Money cost = Money.Zero;
            for (int g = 0; g < Dim.Gens; g++)
            {
                int k = WorldState.IdxCMG(slot, m, g);
                Money c0 = Round.Floor(s.EquipCost[k], f, Scale.Bp);
                Money b0 = Round.Floor(s.Equip[k], f, Scale.Bp);
                s.Stations[k] -= Round.Floor(s.Stations[k], f, Scale.Bp);   // 手放す割合だけ局も移る（r6）
                if (c0.Raw <= 0) continue;
                Economy.DepreciationSchedule.Scale(s, k, b0, s.Equip[k]);
                cost += c0;
                Money d0 = c0 - b0;
                accumDep += d0.Raw > 0 ? d0 : Money.Zero;
                s.EquipCost[k] -= c0;
                s.Equip[k] -= b0;
            }
            return cost;
        }

        private static void TransferSubscribers(WorldState s, int from, int to, int m, long divestBp)
        {
            if (from < 0 || to < 0) return;
            for (int g = 0; g < Dim.Segments; g++)
            {
                int k = WorldState.IdxCMS(from, m, g);
                long n = s.SubN[k];
                if (n <= 0) continue;
                long qty = DivRound.NarrowToInt64(
                    DivRound.Div((Int128)n * divestBp, (Int128)Scale.Bp, Rounding.Ceiling), "TransferSubscribers");
                if (qty > n) qty = n;
                s.SubN[k] = n - qty;
                s.SubN[WorldState.IdxCMS(to, m, g)] += qty;
            }
        }

        /// <summary>
        /// **AT-15／AT-16**: 免許の返上。**無償**（規制当局は対価を支払わない）。
        /// 簿価は除却損（P-13）として P/L に計上（非現金。§8.1 の写像）。
        /// 生涯値（`renewal_count`・`violations`・`sanction_step`・`id`）は保持する（LIC-13b／LIC-13c）。
        /// </summary>
        public static void SurrenderLicense(WorldState s, EntityId licenseId, LedgerBuffer buf, EventBuffer ev)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Id != licenseId) continue;
                EntityId holder = l.Holder;
                l.Status = LicenseStatus.Returned;
                l.Holder = EntityId.None;
                s.Licenses[i] = l;                                  // 生涯値には触れない
                LicenseBooks.WriteOff(s, holder, buf, i);
                ev.Add(new LawEvent.LicenseSurrendered(licenseId));
                ev.Add(new LawEvent.LotReturnedToRegulator(l.Band, l.Gen));   // AUC-17 の再供給へ
                return;
            }
        }
    }
}
