using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.Law
{
    /// <summary>
    /// (1) 料金規制（REG-1・REG-2）。動かす項目は**売上高**。
    /// **上限を超える料金プランは設定できない**——受理段階の述語として提供する。
    /// </summary>
    public static class PriceCapRules
    {
        public const int RegulatedSegment = Dim.Segments - 1;

        /// <summary>参照 ARPU（当該マーケット・当該セグメントの加入者加重平均料金・自社を含む）。REG-13 条件 3 の市場平均。料金上限には使わない。</summary>
        public static Money ReferenceArpu(WorldState s, int m, int seg)
        {
            long subs = 0; Int128 acc = Int128.Zero;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                int k = WorldState.IdxCMS(c, m, seg);
                long n = s.SubN[k];
                if (n <= 0) continue;
                subs += n;
                acc += (Int128)s.P[k].Raw * n;
            }
            if (subs <= 0) return Money.Zero;
            return new Money(DivRound.NarrowToInt64(DivRound.Div(acc, (Int128)subs, Rounding.Floor), "ReferenceArpu"));
        }

        /// <summary>REG-1: 提示 ARPU の上限 ＝ φ_price × ARPU_ref。ARPU_ref は auction.md §2.5.1b の規制ベンチマーク
        /// （自社の料金・加入者を含めない・全市場で 1 つ。X-2）。LIB は上限なし。</summary>
        public static Money Cap(WorldState s, LawParams p, int m)
        {
            long phi = p.PhiPrice(s.Regime);
            if (phi == LawParams.NoPriceCap) return new Money(long.MaxValue);
            return Round.Floor(Politics.AuctionValuation.ArpuRef(s), phi, Scale.Bp);
        }

        /// <summary>REG-1: 上限を超える料金は設定できない（`SetPlanPrice` の受理判定）。</summary>
        public static bool IsPriceAllowed(WorldState s, LawParams p, int m, int seg, Money price)
        {
            if (seg != RegulatedSegment) return true;
            return price <= Cap(s, p, m);
        }

        public static void Step(WorldState s, LawParams p, EventBuffer ev)
        {
            long phi = p.PhiPrice(s.Regime);
            if (phi == LawParams.NoPriceCap) return;   // LIB: 上限そのものが無い

            int seg = RegulatedSegment;
            for (int m = 0; m < Dim.Markets; m++)
            {
                Money cap = Cap(s, p, m);               // 式の単一実装点は `Cap` のまま（重複させない）。REG-2 の 4 期の移行なしで即時に切り下げる DEFER(D-48)

                for (int c = 0; c < Dim.Companies; c++)
                {
                    if (!s.CompaniesArr[c].Active) continue;
                    int k = WorldState.IdxCMS(c, m, seg);
                    if (s.P[k] > cap) s.P[k] = cap;
                }
            }
        }
    }

    /// <summary>(2) 接続義務（REG-3・REG-4・REG-5）。動かす項目は**営業費用（設備維持費）**。</summary>
    public static class AccessRules
    {
        /// <summary>
        /// REG-3: 義務の発動・解除（**ヒステリシス**）。
        /// 発動 `share &gt; θ`・解除 `share &lt; θ − 5%pt`。**義務者は全事業者**（DM-17）。
        /// </summary>
        public static bool NextActive(bool current, long shareBp, long thetaBp)
            => current ? shareBp >= thetaBp - LawParams.AccessReleaseDeltaBp : shareBp > thetaBp;

        /// <summary>REG-4: `η_eff ＝ η_access × clamp((share − θ)/0.10, 0, 1)`（bp）。**階段関数にしない**。</summary>
        public static long EtaEffBp(long shareBp, long thetaBp, long etaAccessBp)
        {
            long over = shareBp - thetaBp;
            if (over <= 0) return 0;
            long ramp = over >= LawParams.AccessRampWidthBp ? Scale.Bp
                      : DivRound.NarrowToInt64(
                          DivRound.Div((Int128)over * Scale.Bp, (Int128)LawParams.AccessRampWidthBp,
                                       Rounding.Floor), "EtaEffBp");
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)etaAccessBp * ramp, (Int128)Scale.Bp, Rounding.Floor), "EtaEffBp2");
        }

        /// <summary>REG-4: 他事業者 j の実効品質 `q_j' ＝ q_j ＋ η_eff × max(0, q_self − q_j)`。</summary>
        public static Fx TransferredQuality(Fx qSelf, Fx qOther, long etaEffBp)
        {
            if (qSelf <= qOther || etaEffBp <= 0) return qOther;
            long gap = qSelf.Raw - qOther.Raw;
            long add = DivRound.NarrowToInt64(
                DivRound.Div((Int128)gap * etaEffBp, (Int128)Scale.Bp, Rounding.Floor), "TransferredQuality");
            return new Fx(qOther.Raw + add);
        }

        /// <summary>
        /// 義務者 `slot` の今の η_eff（bp）。η_eff は保存しない派生量なので、発動中のフラグと全国シェアから
        /// 毎回導く（T4 の品質移転と T6 の維持費が同じ値を読む単一の入口）。
        /// </summary>
        public static long ObligorEtaEffBp(WorldState s, LawParams p, int slot)
        {
            if (!s.CompaniesArr[slot].Active || !s.AccessActive[slot]) return 0;
            return EtaEffBp(Concentration.NationalShareBp(s, slot), p.ThetaAccess(s.Regime), p.EtaAccess(s.Regime));
        }

        /// <summary>
        /// REG-4: 全義務者について `q_j' ＝ q_j ＋ η_eff × max(0, q_self − q_j)` を求め、`qFrac`（`Q/100`・7×6）を置き換える。
        /// 義務者が複数いるときは**移転前の q** から各義務者ぶんを計算して最大を採る（添字順に依存しない）。
        /// 義務者自身の品質は、他の義務者の移転を受けない限り変わらない（自社は Q のまま）。
        /// </summary>
        public static void ApplyQualityTransfer(WorldState s, LawParams p, Fx[] qFrac)
        {
            Span<long> eta = stackalloc long[Dim.Companies];
            bool any = false;
            for (int c = 0; c < Dim.Companies; c++)
            {
                eta[c] = ObligorEtaEffBp(s, p, c);
                if (eta[c] > 0) any = true;
            }
            if (!any) return;

            var raw = (Fx[])qFrac.Clone();
            for (int m = 0; m < Dim.Markets; m++)
            for (int j = 0; j < Dim.Companies; j++)
            {
                if (!s.CompaniesArr[j].Active) continue;
                Fx best = raw[WorldState.IdxCM(j, m)];
                for (int c = 0; c < Dim.Companies; c++)
                {
                    if (c == j || eta[c] <= 0) continue;
                    Fx q = TransferredQuality(raw[WorldState.IdxCM(c, m)], raw[WorldState.IdxCM(j, m)], eta[c]);
                    if (q > best) best = q;
                }
                qFrac[WorldState.IdxCM(j, m)] = best;
            }
        }

        /// <summary>
        /// REG-4: 義務者の維持費の増分（P-03 への上乗せ）。当該マーケットの設備維持費（簿価 × m_maint・切り上げ）に
        /// `0.20 × η_eff` を掛けた額をマーケットごとに求めて合計する。
        /// </summary>
        public static Money MaintenanceIncrement(WorldState s, LawParams p, int slot)
        {
            long etaEff = ObligorEtaEffBp(s, p, slot);
            if (etaEff <= 0) return Money.Zero;
            Money total = Money.Zero;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long bv = 0;
                for (int g = 0; g < Dim.Gens; g++) bv += s.Equip[WorldState.IdxCMG(slot, m, g)].Raw;
                if (bv <= 0) continue;
                Money maint = Round.Ceil(new Money(bv), Economy.EconParams.MaintNum, Economy.EconParams.MaintDen);
                total += OpexIncrement(maint, etaEff);
            }
            return total;
        }

        public static Money OpexIncrement(Money marketMaintenance, long etaEffBp)
        {
            long coef = DivRound.NarrowToInt64(
                DivRound.Div((Int128)LawParams.AccessOpexCoefBp * etaEffBp, (Int128)Scale.Bp, Rounding.Floor),
                "OpexIncrement");
            return Round.Ceil(marketMaintenance, coef, Scale.Bp);   // 支出は切り上げ（X-4）
        }

        /// <summary>REG-3／REG-4 の 1 ティック。**全事業者について独立に判定する**（DM-17）。</summary>
        public static void Step(WorldState s, LawParams p, EventBuffer ev)
        {
            long theta = p.ThetaAccess(s.Regime);
            long eta = p.EtaAccess(s.Regime);
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                long share = Concentration.NationalShareBp(s, c);
                bool prev = s.AccessActive[c];
                bool next = NextActive(prev, share, theta);
                if (next != prev)
                {
                    s.AccessActive[c] = next;
                    ev.Add(new LawEvent.AccessObligationChanged(Concentration.IdOf(s, c), next));
                }
                if (!next) continue;
                long etaEff = EtaEffBp(share, theta, eta);
                ev.Add(new LawEvent.QualityTransfer(Concentration.IdOf(s, c), etaEff));
                ev.Add(new LawEvent.OpexMultiplier(Concentration.IdOf(s, c),
                    Scale.Bp + DivRound.NarrowToInt64(
                        DivRound.Div((Int128)LawParams.AccessOpexCoefBp * etaEff, (Int128)Scale.Bp,
                                     Rounding.Floor), "OpexMul")));
            }
        }

        public const bool WholesaleCashTransferImplemented = false;
    }

    /// <summary>(3) ユニバーサルサービス義務（REG-6〜REG-9）。</summary>
    public static class UsoRules
    {
        private static readonly bool[] UsoM = { false, false, false, false, true, true };

        public static void Designate(WorldState s, LawParams p, Span<bool> designated)
        {
            for (int m = 0; m < Dim.Markets; m++) designated[m] = false;
            int n = p.NUsoOf(s.Regime);
            if (n <= 0) return;

            Span<long> key = stackalloc long[Dim.Markets];
            Span<int> order = stackalloc int[Dim.Markets];
            for (int m = 0; m < Dim.Markets; m++)
            {
                order[m] = m;
                // uso_m（是）優先・同グループ内は添字降順（表の行順＝不採算度昇順を反転）。
                key[m] = (UsoM[m] ? 0L : 1L) * (Dim.Markets + 1) + (Dim.Markets - m);
            }
            for (int i = 1; i < Dim.Markets; i++)      // 昇順（不採算度の高い順）・挿入ソート
            {
                int oi = order[i]; long ki = key[oi];
                int j = i - 1;
                while (j >= 0 && key[order[j]] > ki) { order[j + 1] = order[j]; j--; }
                order[j + 1] = oi;
            }
            for (int i = 0; i < n && i < Dim.Markets; i++) designated[order[i]] = true;
        }

        /// <summary>
        /// REG-7: 対象マーケットで免許を持つ事業者は最低カバレッジ 60%・最低品質ティア 2 を維持する。品質ティア 2 は「その市場で持っている最良の世代 ≥ 現行世代 − 2」
        /// （世代の添字 ≥ 2 と読むと、世代 0 から始まる世界では免許のある設備で誰も満たせなかった・PL 裁定 answer-w3 の W5）。
        /// </summary>
        public static bool MeetsMinimum(WorldState s, int slot, int m, int qualityTier)
        {
            long cov = s.Cov[WorldState.IdxCM(slot, m)].Raw;
            bool covOk = (Int128)cov * Scale.Bp >= (Int128)LawParams.UsoMinCoverageBp * Fx.OneRaw;
            return covOk && (qualityTier >= s.CurrentGen - LawParams.UsoMinQualityTier || !CanDeployRequiredGeneration(s, slot));
        }

        /// <summary>
        /// 品質の条項を満たす手があるか: 現行世代 − 2 以上のどれかの世代の有効な免許を持つ。持たない事業者は新しい世代の局を建てられないので、
        /// 品質の条項を課さない（競りに負けた報いは FR-402 の品質競争力の低下で、制裁が更新を断って免許を失うことではない・regulation.md REG-7）
        /// </summary>
        public static bool CanDeployRequiredGeneration(WorldState s, int slot)
        {
            EntityId id = new EntityId(slot + 1);
            int lowest = s.CurrentGen - LawParams.UsoMinQualityTier;
            for (int g = lowest < 0 ? 0 : lowest; g < Dim.Gens; g++)
                if (TickPipeline.Licensing.HasActiveLicenseForGeneration(s, id, g)) return true;
            return false;
        }

        public static int QualityTier(WorldState s, int slot, int m)
        {
            int best = -1;
            int running = ForcedRoaming.RunningGenMask(s, slot);   // LIC-10d
            for (int g = 0; g < Dim.Gens; g++)
                if ((running & (1 << g)) != 0 && s.Stations[WorldState.IdxCMG(slot, m, g)].Raw > 0) best = g;
            return best < 0 ? 0 : best;
        }

        public static bool IsWithdrawalBlocked(WorldState s, LawParams p, int slot, int m, int gen, Money bookValue)
        {
            if (m < 0 || m >= Dim.Markets || gen < 0 || gen >= Dim.Gens) return false;
            if (bookValue.Raw <= 0) return false;

            Span<bool> designated = stackalloc bool[Dim.Markets];
            Designate(s, p, designated);
            if (!designated[m]) return false;
            if (!Concentration.HoldsActiveLicense(s, Concentration.IdOf(s, slot))) return false;

            int k = WorldState.IdxCMG(slot, m, gen);
            Money cellBook = s.Equip[k];
            if (cellBook.Raw <= 0) return false;
            Money removedBook = Money.Min(cellBook, bookValue);
            if (removedBook.Raw <= 0) return false;
            // 被覆は局の物量（取得原価）で数える（r6）。売る簿価の割合だけ局が減る（BusinessEconomy の比例除却と同じ）
            int running = ForcedRoaming.RunningGenMask(s, slot);   // LIC-10d: Cov と同じ数え方
            long removed = (running & (1 << gen)) == 0 ? 0 : Round.Floor(s.Stations[k], removedBook.Raw, cellBook.Raw).Raw;

            long sum = 0;
            for (int g = 0; g < Dim.Gens; g++)
                if ((running & (1 << g)) != 0) sum += s.Stations[WorldState.IdxCMG(slot, m, g)].Raw;
            long sumAfter = sum - removed;
            if (sumAfter < 0) sumAfter = 0;

            bool CovOkAt(long equipRawSum, long thresholdBp)
            {
                Fx cov = Economy.NetworkPhysics.Coverage(equipRawSum, m);
                // `MeetsMinimum`／`Concentration.CoverageMeetsThreshold` と同一の整数比較
                // （丸めの向きを判定間でそろえる）。
                return (Int128)cov.Raw * Scale.Bp >= (Int128)thresholdBp * Fx.OneRaw;
            }

            bool wasOk = CovOkAt(sum, LawParams.UsoMinCoverageBp);           // covBefore ≥ 60%
            bool staysOk = CovOkAt(sumAfter, LawParams.UsoMinCoverageBp);    // covAfter ≥ 60%
            if (wasOk && !staysOk) return true;                             // 第 1 層（60%）: 境界を跨ぐ注文のみブロック

            bool presentBefore = CovOkAt(sum, PresenceRule.PresenceCovThresholdBp);      // covBefore ≥ 5%
            bool presentAfter = CovOkAt(sumAfter, PresenceRule.PresenceCovThresholdBp);  // covAfter ≥ 5%
            return presentBefore && !presentAfter;                          // 第 2 層（5%）: 境界を跨ぐ注文のみブロック
        }

        public static Money Levy(WorldState s, LawParams p, int slot)
            => Round.Ceil(RevenueBase.TickRevenue(s, slot), p.TauUso(s.Regime), Scale.Bp);

        public static void Step(WorldState s, LawParams p, EventBuffer ev)
        {
            Span<bool> designated = stackalloc bool[Dim.Markets];
            Designate(s, p, designated);
            for (int m = 0; m < Dim.Markets; m++) if (designated[m]) ev.Add(new LawEvent.UsoDesignated(m));

            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                for (int m = 0; m < Dim.Markets; m++)
                {
                    int k = WorldState.IdxCM(c, m);
                    bool isObligor = designated[m]
                        && (Concentration.IsPresent(s, c, m, in PresenceRule.Default) || s.UsoBreachSince[k].Value != 0);
                    if (!isObligor) { s.UsoBreachSince[k] = new TickIndex(0); continue; }
                    if (!MeetsMinimum(s, c, m, QualityTier(s, c, m)))
                    {
                        if (s.UsoBreachSince[k].Value == 0) s.UsoBreachSince[k] = s.Tick;
                        if (s.Tick.Value - s.UsoBreachSince[k].Value >= LawParams.UsoBreachTicks)
                            ev.Add(new LawEvent.UsoBreach(Concentration.IdOf(s, c), m));
                    }
                    else s.UsoBreachSince[k] = new TickIndex(0);
                }
            }
        }
    }

    /// <summary>REG-10・REG-11: 重要性の閾値。**重要規制裁定のみが (D-2) の対象事象①**。</summary>
    public static class MaterialityGate
    {
        /// <summary>|損益影響| ≥ 3% × 直近 4 ティック売上高。</summary>
        public static bool IsMaterial(WorldState s, int slot, Money impact)
        {
            Money threshold = Round.Ceil(RevenueBase.Revenue4(s, slot), LawParams.MaterialityBp, Scale.Bp);
            return Money.Abs(impact) >= threshold;
        }
    }

    /// <summary>重要規制裁定（`docs/core/politics-law.md` §4.2。REG-10〜REG-15）。</summary>
    public static class RulingEngine
    {
        /// <summary>REG-13条件1・2・`RecentViolationCount`の主語（`Achievements.cs`／`CampaignJudgment.cs`と同じ定数）。</summary>
        private static readonly EntityId Player = new EntityId(1);

        /// <summary>
        /// REG-12: 確定ティックは `t ≡ 0 (mod 20)` と `t ≡ 4 (mod 20)` の 2 スロット。
        /// </summary>
        public static bool IsSlotTick(TickIndex t)
        {
            int ph = t.Value % LawParams.TEpoch;
            for (int i = 0; i < LawParams.RulingSlotPhases.Length; i++)
                if (ph == LawParams.RulingSlotPhases[i]) return true;
            return false;
        }

        public static bool IsDecisionTick(TickIndex t)
            => IsSlotTick(new TickIndex(t.Value + LawParams.RulingNoticeLeadTicks));

        public static bool OpenConditionMet(WorldState s, LawParams p) => OpenCause(s, p).HasValue;

        /// <summary>
        /// REG-13 条件 1 を成り立たせる免許: 自社の有効な免許のうち、期限を過ぎて達成していないマイルストーンを持つ最初の 1 枚の添字（無ければ −1）。
        /// 審理の種別が免許の義務のとき、処分の対象はこの免許（regulation.md §4.2.3）
        /// </summary>
        public static int FirstOverdueLicense(WorldState s)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Holder != Player || l.Status != LicenseStatus.Active || l.Milestones is null) continue;
                for (int k = 0; k < l.Milestones.Length; k++)
                {
                    Milestone ms = l.Milestones[k];
                    if (ms.Met) continue;
                    if (ms.Deadline.Value <= s.Tick.Value) return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// REG-13 の条件のうち最初に成り立つものの公示の種別（REG-14）。条件 1 → Spectrum・2 → Uso・3 → Tariff・4 → Conduct。
        /// 開かない（どれも不成立）なら null。
        /// </summary>
        public static RulingKind? OpenCause(WorldState s, LawParams p)
        {
            if (CauseHolds(s, RulingKind.Spectrum)) return RulingKind.Spectrum;
            if (CauseHolds(s, RulingKind.Uso)) return RulingKind.Uso;
            if (CauseHolds(s, RulingKind.Tariff)) return RulingKind.Tariff;
            if (CauseHolds(s, RulingKind.Conduct)) return RulingKind.Conduct;
            return null;
        }

        /// <summary>
        /// REG-13 の条件のうち種別 kind に当たる 1 つが今成り立つか（OpenCause の各条件・是正命令の期限の判定が共有する）。
        /// 1 免許の義務の未達・2 USO の割り込み・3 O_afford ≥ 0.65 かつ ARPU が市場平均の 115% 以上・4 直近 8 ティックのロビイング発覚（遵法フラグ LOB-10④ と同じ窓）
        /// </summary>
        public static bool CauseHolds(WorldState s, RulingKind kind)
        {
            const int player = 0;
            switch (kind)
            {
                case RulingKind.Spectrum:
                    return FirstOverdueLicense(s) >= 0;
                case RulingKind.Uso:
                    for (int m = 0; m < Dim.Markets; m++)
                        if (s.UsoBreachSince[WorldState.IdxCM(player, m)].Value != 0) return true;
                    return false;
                case RulingKind.Tariff:
                    return Scale.FxToPpm(s.Opinion[OpinionIndex.Afford]) >= LawParams.RulingAffordThresholdPpm
                        && PlayerArpuExceedsMarket(s, player);
                case RulingKind.Conduct:
                    return s.Tick.Value < s.ComplianceFlagUntil.Value;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 審理を開いた理由の公開の値（regulation.md §4.5・REG-15 の外に出してよい物）: 義務の水準 TargetBp と自社の今の値 NowBp（どちらも bp）。
        /// Spectrum: Opening は開局の段（人口のある市場の最低の被覆）、ほかは全国の被覆（どちらもその免許の世代以上の局）。
        /// Uso: Market は割り込んでいる市場で被覆が最低の物。Tariff: NowBp は自社 ARPU の市場平均に対する比の最大（Market はその市場）・TargetBp は REG-13 条件 3 の 115%
        /// </summary>
        public readonly struct CauseValue
        {
            public readonly bool Opening;
            public readonly int Market;
            public readonly long NowBp;
            public readonly long TargetBp;

            public CauseValue(bool opening, int market, long nowBp, long targetBp)
            {
                Opening = opening; Market = market; NowBp = nowBp; TargetBp = targetBp;
            }
        }

        /// <summary>
        /// 種別 kind の開いた理由の公開の値。今その理由が成り立っていなければ null（Spectrum は期限の過ぎた未達の段が無い・Uso は被覆の不足でない
        /// 〔品質の条項だけの割り込みを含む〕・Tariff は市場平均が無い）。OpenCause と同じ選び方で、式は変えない
        /// </summary>
        public static CauseValue? CauseValueOf(WorldState s, RulingKind kind)
        {
            const int player = 0;
            switch (kind)
            {
                case RulingKind.Spectrum:
                    for (int i = 0; i < s.Licenses.Count; i++)
                    {
                        License l = s.Licenses[i];
                        if (l.Holder != Player || l.Status != LicenseStatus.Active || l.Milestones is null) continue;
                        for (int k = 0; k < l.Milestones.Length; k++)
                        {
                            Milestone ms = l.Milestones[k];
                            if (ms.Met || ms.Deadline.Value > s.Tick.Value) continue;
                            long target = LicenseRules.MilestoneTargetBp(in ms);
                            long shortfall = LicenseRules.MilestoneShortfallBp(s, player, in l, k, target);
                            return new CauseValue(LicenseRules.IsOpeningStage(in l, k), -1, target - shortfall, target);
                        }
                    }
                    return null;
                case RulingKind.Uso:
                {
                    int worstM = -1; long worstBp = long.MaxValue;
                    for (int m = 0; m < Dim.Markets; m++)
                    {
                        if (s.UsoBreachSince[WorldState.IdxCM(player, m)].Value == 0) continue;
                        long bp = LicenseRules.CoverageBpFromGen(s, player, m, 0);
                        if (bp < worstBp) { worstBp = bp; worstM = m; }
                    }
                    if (worstM < 0 || worstBp >= LawParams.UsoMinCoverageBp) return null;
                    return new CauseValue(false, worstM, worstBp, LawParams.UsoMinCoverageBp);
                }
                case RulingKind.Tariff:
                {
                    int seg = PriceCapRules.RegulatedSegment;
                    int bestM = -1; long bestBp = long.MinValue;
                    for (int m = 0; m < Dim.Markets; m++)
                    {
                        Money avg = PriceCapRules.ReferenceArpu(s, m, seg);
                        if (avg.Raw <= 0) continue;
                        long bp = DivRound.NarrowToInt64(
                            DivRound.Div((Int128)s.P[WorldState.IdxCMS(player, m, seg)].Raw * Scale.Bp, (Int128)avg.Raw, Rounding.Floor), "CauseValueOf");
                        if (bp > bestBp) { bestBp = bp; bestM = m; }
                    }
                    return bestM < 0 ? null : new CauseValue(false, bestM, bestBp, LawParams.RulingArpuExcessBp);
                }
                default:
                    return null;
            }
        }

        private static bool PlayerArpuExceedsMarket(WorldState s, int player)
        {
            int seg = PriceCapRules.RegulatedSegment;
            for (int m = 0; m < Dim.Markets; m++)
            {
                Money mine = s.P[WorldState.IdxCMS(player, m, seg)];
                Money avg = PriceCapRules.ReferenceArpu(s, m, seg);
                if (avg.Raw <= 0) continue;
                if ((Int128)mine.Raw * Scale.Bp >= (Int128)LawParams.RulingArpuExcessBp * avg.Raw) return true;
            }
            return false;
        }

        /// <summary>
        /// **a**（ppm。[NonDisclosure]・REG-15）。
        /// `clamp(0.15·n_violation + 0.5·O_afford + 0.4·O_bigbiz + σ_reg + 遵法フラグ − ℓ_ruling, 0, 1)`。
        /// </summary>
        public static long ARulingPpm(WorldState s, LawParams p, long lRulingPpm)
        {
            long l = Scale.Clamp(lRulingPpm, 0, LawParams.LobbyRulingCapPpm);
            Int128 acc = (Int128)LawParams.RulingViolationCoefPpm * RecentViolationCount(s);
            acc += Mul(LawParams.RulingAffordCoefPpm, Scale.FxToPpm(s.Opinion[OpinionIndex.Afford]));
            acc += Mul(LawParams.RulingBigbizCoefPpm, Scale.FxToPpm(s.Opinion[OpinionIndex.BigBiz]));
            acc += p.SigmaReg(s.Regime);
            if (s.Tick.Value < s.ComplianceFlagUntil.Value) acc += LawParams.ComplianceFlagPenaltyPpm;
            acc -= l;
            return Scale.Clamp(DivRound.NarrowToInt64(acc, "ARulingPpm"), 0, Scale.Ppm);
        }

        private static Int128 Mul(long a, long b)
            => DivRound.Div((Int128)a * b, (Int128)Scale.Ppm, Rounding.Floor);

        public static long RecentViolationCount(WorldState s)
        {
            long n = 0;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Holder != Player) continue;
                if (l.CurrentSanctionStep <= 0) continue;
                if (s.Tick.Value - l.SanctionEnteredTick.Value < LawParams.RulingLookbackTicks) n++;
            }
            return n;
        }

        /// <summary>§4.2.3 c₁ ＝ clamp(0.75 − 0.80 a)。</summary>
        public static long C1Ppm(long a) => Scale.Clamp(
            DivRound.NarrowToInt64((Int128)LawParams.RulingC1BasePpm - Mul(LawParams.RulingC1SlopePpm, a), "C1"),
            0, Scale.Ppm);

        /// <summary>§4.2.3 c₂ ＝ clamp(c₁ + 0.45 − 0.20 a)。</summary>
        public static long C2Ppm(long c1, long a) => Scale.Clamp(
            DivRound.NarrowToInt64((Int128)c1 + LawParams.RulingC2BasePpm - Mul(LawParams.RulingC2SlopePpm, a), "C2"),
            0, Scale.Ppm);

        /// <summary>§4.2.3 c₃ ＝ clamp(c₂ + 0.35)。</summary>
        public static long C3Ppm(long c2) => Scale.Clamp(c2 + LawParams.RulingC3BasePpm, 0, Scale.Ppm);

        /// <summary>u_ruling ＝ PRNG(seed, Regulator, 絶対スロットティック)。drawIndex は 0 固定。</summary>
        public static long UPpm(WorldState s, TickIndex slotTick)
            => Scale.UnitToPpm(Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.Regulator, slotTick.Value, 0, 0, 0, 0));

        /// <summary>4 値の分岐。</summary>
        public static RulingOutcome Branch(long u, long c1, long c2, long c3)
            => u < c1 ? RulingOutcome.Dismissed
             : u < c2 ? RulingOutcome.CorrectionOrder
             : u < c3 ? RulingOutcome.Fine
             : RulingOutcome.ObligationTierRaised;

        /// <summary>REG-13／REG-14 の開催と公示。判定ティックで 1 スロットぶんの案件を立てる。</summary>
        public static void OpenIfDue(WorldState s, LawParams p, EventBuffer ev)
        {
            if (!IsDecisionTick(s.Tick)) return;
            var slot = s.Tick + LawParams.RulingNoticeLeadTicks;
            for (int i = 0; i < s.RulingActive.Count; i++)
                if (s.RulingActive[i].SlotTick.Value == slot.Value) return;      // 二重起票の防止
            RulingKind? cause = OpenCause(s, p);
            if (cause is null) return;

            s.RulingIndex += 1;
            RulingKind kind = cause.Value;
            s.RulingActive.Add(new RulingCase
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                SlotTick = slot,
                Kind = kind,
                A = Fx.Zero, C = Fx.Zero,     // REG-15: 保存しない（確定時に導出）
                Resolved = false,
            });
            ev.Add(new LawEvent.RulingOpened(slot, slot, kind));                  // 4 ティック前公示
        }

        /// <summary>確定ティックの処理。結果を適用し案件を除く。</summary>
        public static void ResolveDue(WorldState s, LawParams p, long lRulingPpm,
                                      LedgerBuffer buf, EventBuffer ev)
        {
            for (int i = s.RulingActive.Count - 1; i >= 0; i--)
            {
                RulingCase rc = s.RulingActive[i];
                if (rc.Resolved)
                {
                    // 是正命令の期限（確定から RulingCorrectionDeadlineTicks）。命じた理由が残っていれば課徴金、直っていれば何もしない
                    if (rc.SlotTick.Value + LawParams.RulingCorrectionDeadlineTicks != s.Tick.Value) continue;
                    CorrectionDeadline(s, p, in rc, buf, ev);
                    s.RulingActive.RemoveAt(i);
                    continue;
                }
                if (rc.SlotTick.Value != s.Tick.Value) continue;

                long a = ARulingPpm(s, p, lRulingPpm);
                long c1 = C1Ppm(a), c2 = C2Ppm(c1, a), c3 = C3Ppm(c2);
                long u = UPpm(s, rc.SlotTick);
                RulingOutcome outcome = Branch(u, c1, c2, c3);
                bool ordered = Apply(s, p, outcome, rc.Kind, buf, ev);
                ev.Add(new LawEvent.RulingResolved(rc.Id, outcome));
                if (ordered)
                {
                    rc.Resolved = true;        // 期限まで残す（期限は SlotTick + 8・理由は Kind。保存の欄は足さない）
                    s.RulingActive[i] = rc;
                }
                else s.RulingActive.RemoveAt(i);
            }
        }

        /// <summary>処分を付ける免許の添字。免許の義務の審理は、その未達を持つ免許（Id 最小の創業の免許は達成済みで、加重が何も変えなかった）。確定までに達成したときとほかの種別は Id 最小の 1 枚。無ければ −1</summary>
        private static int TargetLicense(WorldState s, RulingKind kind)
        {
            EntityId player = Antitrust.PlayerId(s);
            int target = kind == RulingKind.Spectrum ? FirstOverdueLicense(s) : -1;
            if (target < 0)
                for (int i = 0; i < s.Licenses.Count; i++)
                {
                    License l = s.Licenses[i];
                    if (l.Status != LicenseStatus.Active || l.Holder != player) continue;
                    if (target < 0 || l.Id.Value < s.Licenses[target].Id.Value) target = i;
                }
            return target;
        }

        private static void ImposeConductFine(WorldState s, LawParams p, in License lic, LedgerBuffer buf, EventBuffer ev)
        {
            Money amt = SanctionLadder.ConductFineAmount(s, in lic, p, 1);
            if (amt.Raw <= 0) return;
            Economy.EconomyLedger.PostCash(buf, lic.Holder, Account.P15_FinesAndFees, -amt, FsCode.S7);
            ev.Add(new LawEvent.FineImposed(lic.Holder, lic.Id, amt, 0));
            SanctionLadder.RaiseFineScandal(s, ev);
        }

        private static void CorrectionDeadline(WorldState s, LawParams p, in RulingCase rc, LedgerBuffer buf, EventBuffer ev)
        {
            int target = TargetLicense(s, rc.Kind);
            if (target < 0) return;
            License lic = s.Licenses[target];
            if (CauseHolds(s, rc.Kind)) ImposeConductFine(s, p, in lic, buf, ev);
            else ev.Add(new LawEvent.RulingCorrectionCured(rc.Id, lic.Id));
        }

        /// <summary>結果を適用する。是正命令を出したら true（事案を期限まで残す）</summary>
        private static bool Apply(WorldState s, LawParams p, RulingOutcome outcome, RulingKind kind,
                                  LedgerBuffer buf, EventBuffer ev)
        {
            int target = TargetLicense(s, kind);
            if (target < 0) return false;

            License lic = s.Licenses[target];
            switch (outcome)
            {
                case RulingOutcome.Dismissed:
                    break;
                case RulingOutcome.CorrectionOrder:
                    ev.Add(new LawEvent.CorrectionOrder(lic.Id, LawParams.RulingCorrectionDeadlineTicks));
                    return true;
                case RulingOutcome.Fine:
                    ImposeConductFine(s, p, in lic, buf, ev);
                    break;
                case RulingOutcome.ObligationTierRaised:
                    if (lic.Tier < 2)
                    {
                        LicenseRules.RaiseTier(ref lic);   // LIC-8: 未達を消さない
                        s.Licenses[target] = lic;
                    }
                    ev.Add(new LawEvent.ObligationTierRaised(lic.Id, lic.Tier));
                    break;
            }
            return false;
        }
    }
}
