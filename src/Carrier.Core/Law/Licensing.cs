using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Law
{
    /// <summary>更新拒否の理由（LIC-7 の 3 条件）。</summary>
    public enum RenewalDenial { None = 0, MilestonesUnmet = 1, RecentSanction = 2, CannotPayFee = 3, OutOfWindow = 4 }

    /// <summary>
    /// 免許の規則（`docs/core/politics-law.md` §7。LIC-1〜LIC-14）。
    /// **免許は帯域単位・全国 1 枚であり、1 枚が全 6 マーケットを覆う**〔裁定〕。
    /// 商用提供はマーケット単位であり、その述語は `docs/core/economy.md` §4.3（`PresenceRule`）が所管する。
    /// </summary>
    public static class LicenseRules
    {

        /// <summary>**読み口 ①**: 効力を有する免許か（義務・料金・敷設可否・集計の対象）。</summary>
        public static bool IsActive(LicenseStatus st) => st == LicenseStatus.Active;

        public static bool IsReturnedToRegulator(LicenseStatus st)
            => st == LicenseStatus.Returned
            || st == LicenseStatus.Revoked
            || st == LicenseStatus.Expired;

        /// <summary>LIC-3: 取得ティックと義務ティアから 3 マイルストーンを作る。</summary>
        public static Milestone[] MakeMilestones(TickIndex grantedTick, int tier)
        {
            int t = (int)Scale.Clamp(tier, 0, 2);
            var ms = new Milestone[LawParams.MilestoneDeadlineOffsets.Length];
            for (int i = 0; i < ms.Length; i++)
                ms[i] = new Milestone
                {
                    Deadline = grantedTick + LawParams.MilestoneDeadlineOffsets[i],
                    TargetCov = BpToFx(LawParams.MilestoneCoverageBp[t, i]),
                    Met = false,
                };
            return ms;
        }

        /// <summary>
        /// LIC-8: 重要規制裁定による義務ティアの引き上げ。未達の項目の目標を段の差だけ上げる（期限・達成済み・未達の記録は消さない）。
        /// 全項目が達成済みでも項目は作り直さず段だけ上げる（新しい段の項目は次の更新で作る）。
        /// </summary>
        public static void RaiseTier(ref License lic)
        {
            int oldTier = (int)Scale.Clamp(lic.Tier, 0, 2);
            int newTier = (int)Scale.Clamp(lic.Tier + 1, 0, 2);
            if (newTier == oldTier) return;
            Milestone[] ms = lic.Milestones;
            if (ms != null)
            {
                ms = (Milestone[])ms.Clone();   // 配列は複製と共有されうる
                lic.Milestones = ms;
                int cols = LawParams.MilestoneCoverageBp.GetLength(1);
                int n = ms.Length < cols ? ms.Length : cols;
                for (int i = 0; i < n; i++)
                {
                    if (ms[i].Met) continue;
                    // 開局の段は開局の率の列（0）の差で、全国の段は全国の列の差で上げる。段が 1 つだけの免許（創業）の項目は全国の段なので列 1
                    int col = IsOpeningStage(in lic, i) ? 0 : (i == 0 ? 1 : i);
                    long diff = LawParams.MilestoneCoverageBp[newTier, col] - LawParams.MilestoneCoverageBp[oldTier, col];
                    long sum = FxToBpNearest(ms[i].TargetCov) + diff;
                    long bp = sum < Scale.Bp ? sum : Scale.Bp;   // bp で足してから 1 回だけ Fx にする（Fx 同士で足すと 1bp 低くなる）
                    ms[i].TargetCov = BpToFx(bp);
                }
            }
            lic.Tier = newTier;
        }

        private static long FxToBpNearest(Fx v)
            => DivRound.NarrowToInt64(
                DivRound.Div((Int128)v.Raw * Scale.Bp, (Int128)Fx.OneRaw, Rounding.Nearest), "FxToBpNearest");

        public static Fx BpToFx(long bp)
            => new Fx(DivRound.NarrowToInt64(
                DivRound.Div((Int128)bp * Fx.OneRaw, (Int128)Scale.Bp, Rounding.Nearest), "BpToFx"));

        /// <summary>
        /// 全国人口カバレッジ（bp）。
        /// `POP_m ＝ Σ_g N[m,g]`（`docs/core/economy.md` v1.4.5 決定 2 の束縛）で重み付けした cov の加重平均。
        /// **免許が全国 1 枚である以上、義務は全国人口に対して評価するほかない**〔裁定 1 の帰結〕。
        /// </summary>
        public static long NationalCoverageBp(WorldState s, int slot)
        {
            Int128 num = Int128.Zero; long pop = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long popM = 0;
                for (int g = 0; g < Dim.Segments; g++) popM += s.N[WorldState.IdxMS(m, g)];
                if (popM <= 0) continue;
                pop += popM;
                num += (Int128)s.Cov[WorldState.IdxCM(slot, m)].Raw * popM;
            }
            if (pop <= 0) return 0;
            Int128 covRaw = DivRound.Div(num, (Int128)pop, Rounding.Floor);
            return DivRound.NarrowToInt64(
                DivRound.Div(covRaw * Scale.Bp, (Int128)Fx.OneRaw, Rounding.Floor), "NationalCoverageBp");
        }

        /// <summary>
        /// 会社 slot の市場 m の、世代 minGen 以上の局の被覆（bp・切り捨て）。minGen ≤ 0 は全世代で s.Cov と同じ値（客の選び・品質・USO・集中が読む被覆）。
        /// LIC-3: 義務の段の達成と K_duty は、その免許の世代以上の局で数える
        /// </summary>
        public static long CoverageBpFromGen(WorldState s, int slot, int m, int minGen)
        {
            Fx cov = minGen <= 0
                ? s.Cov[WorldState.IdxCM(slot, m)]
                : Economy.NetworkPhysics.Coverage(StationsRawFromGen(s, slot, m, minGen), m);
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)cov.Raw * Scale.Bp, (Int128)Fx.OneRaw, Rounding.Floor), "CoverageBpFromGen");
        }

        /// <summary>会社 slot の市場 m の、世代 minGen 以上の局の簿価の和（raw）。</summary>
        public static long StationsRawFromGen(WorldState s, int slot, int m, int minGen)
        {
            long sum = 0;
            int running = ForcedRoaming.RunningGenMask(s, slot);   // LIC-10d
            for (int g = minGen < 0 ? 0 : minGen; g < Dim.Gens; g++)
                if ((running & (1 << g)) != 0) sum += s.Stations[WorldState.IdxCMG(slot, m, g)].Raw;
            return sum;
        }

        /// <summary>全国人口カバレッジ（bp）を世代 minGen 以上の局で数える。minGen ≤ 0 は <see cref="NationalCoverageBp(WorldState, int)"/> と同じ。</summary>
        public static long NationalCoverageBp(WorldState s, int slot, int minGen)
        {
            if (minGen <= 0) return NationalCoverageBp(s, slot);
            Int128 num = Int128.Zero; long pop = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long popM = PopulationOf(s, m);
                if (popM <= 0) continue;
                pop += popM;
                num += (Int128)Economy.NetworkPhysics.Coverage(StationsRawFromGen(s, slot, m, minGen), m).Raw * popM;
            }
            if (pop <= 0) return 0;
            Int128 covRaw = DivRound.Div(num, (Int128)pop, Rounding.Floor);
            return DivRound.NarrowToInt64(
                DivRound.Div(covRaw * Scale.Bp, (Int128)Fx.OneRaw, Rounding.Floor), "NationalCoverageBp");
        }

        public static long PopulationOf(WorldState s, int m)
        {
            long popM = 0;
            for (int g = 0; g < Dim.Segments; g++) popM += s.N[WorldState.IdxMS(m, g)];
            return popM;
        }

        /// <summary>
        /// 段 i が開局か（人口のある市場の全部で率に届く段）。段の種類は添字で決める: 3 段の免許の段 0。
        /// 段が 1 つだけの免許（創業の自社の免許・NewGameWorld）は全国の被覆の段のまま
        /// </summary>
        public static bool IsOpeningStage(in License lic, int i)
            => i == 0 && lic.Milestones is not null && lic.Milestones.Length >= LawParams.MilestoneDeadlineOffsets.Length;

        /// <summary>
        /// 段 i の目標 targetBp に対する不足（bp）。0 以下なら届いている。開局は人口のある市場の被覆の最小との差、ほかは全国被覆との差
        /// （どちらもその免許の世代 lic.Gen 以上の局で数える）。人口のある市場が無ければ目標そのまま（届かない）
        /// </summary>
        public static long MilestoneShortfallBp(WorldState s, int slot, in License lic, int i, long targetBp)
        {
            if (!IsOpeningStage(in lic, i)) return targetBp - NationalCoverageBp(s, slot, lic.Gen);
            Span<bool> blocked = stackalloc bool[Dim.Markets];
            UsoEntryBlockedMask(s, slot, blocked);
            long worst = long.MinValue; bool anyPop = false;
            for (int m = 0; m < Dim.Markets; m++)
            {
                if (PopulationOf(s, m) <= 0) continue;
                anyPop = true;
                if (blocked[m]) continue;   // 開局の対象にしない（入ると REG-7 の義務者になる）
                long gap = targetBp - CoverageBpFromGen(s, slot, m, lic.Gen);
                if (gap > worst) worst = gap;
            }
            if (!anyPop) return targetBp;
            return worst == long.MinValue ? 0 : worst;
        }

        /// <summary>
        /// USO 指定の地域で、会社 slot がまだ入っていない（違反の時刻印が無く、存在の閾値に届かない）市場。入ると REG-7 の 60% の義務者になるので、開局の段の対象にしない。
        /// 免許が 1 枚も無い最小の世界（試験用）は全部 false
        /// </summary>
        public static void UsoEntryBlockedMask(WorldState s, int slot, Span<bool> blocked)
        {
            for (int m = 0; m < Dim.Markets; m++) blocked[m] = false;
            if (s.Licenses.Count == 0) return;
            Span<bool> uso = stackalloc bool[Dim.Markets];
            UsoRules.Designate(s, LawModule.ParamsFor(s.Difficulty), uso);
            for (int m = 0; m < Dim.Markets; m++)
                blocked[m] = uso[m] && s.UsoBreachSince[WorldState.IdxCM(slot, m)].Value == 0
                          && !Concentration.IsPresent(s, slot, m, in PresenceRule.Default);
        }

        public static bool UsoEntryBlocked(WorldState s, int slot, int m)
        {
            Span<bool> blocked = stackalloc bool[Dim.Markets];
            UsoEntryBlockedMask(s, slot, blocked);
            return blocked[m];
        }

        /// <summary>読み込み用: 開局の段（段 0）の未達の目標を、その免許の段の開局の率に置き換える（開局の段を足す前のセーブは全国の率のまま持つ）。達成済みは変えない</summary>
        public static void RebaseOpeningTargets(WorldState s)
        {
            for (int k = 0; k < s.Licenses.Count; k++)
            {
                License lic = s.Licenses[k];
                if (!IsOpeningStage(in lic, 0) || lic.Milestones[0].Met) continue;
                int t = (int)Scale.Clamp(lic.Tier, 0, 2);
                lic.Milestones[0].TargetCov = BpToFx(LawParams.MilestoneCoverageBp[t, 0]);
            }
        }

        /// <summary>LIC-5: 期限到来済みで未達のマイルストーンがあるか。</summary>
        public static bool HasMissedMilestone(in License lic, TickIndex t)
        {
            if (lic.Milestones is null) return false;
            for (int i = 0; i < lic.Milestones.Length; i++)
            {
                Milestone ms = lic.Milestones[i];
                if (!ms.Met && ms.Deadline.Value <= t.Value) return true;
            }
            return false;
        }

        public static long MilestoneTargetBp(in Milestone ms)
            => DivRound.NarrowToInt64(
                DivRound.Div((Int128)ms.TargetCov.Raw * Scale.Bp, (Int128)Fx.OneRaw, Rounding.Floor),
                "MilestoneTargetBp");

        /// <summary>達成判定（決定的）。到達したマイルストーンに `Met` を立てる。</summary>
        public static void EvaluateMilestones(WorldState s, int licenseIndex, EventBuffer ev)
        {
            License lic = s.Licenses[licenseIndex];
            if (!IsActive(lic.Status) || lic.Milestones is null) return;
            int slot = Concentration.SlotOf(s, lic.Holder);
            if (slot < 0) return;
            bool changed = false;
            for (int i = 0; i < lic.Milestones.Length; i++)
            {
                Milestone ms = lic.Milestones[i];
                if (ms.Met) continue;
                long target = MilestoneTargetBp(in ms);
                if (MilestoneShortfallBp(s, slot, in lic, i, target) <= 0)
                {
                    ms.Met = true; lic.Milestones[i] = ms; changed = true;
                    ev.Add(new LawEvent.MilestoneMet(lic.Id, i));
                }
                else if (ms.Deadline.Value == s.Tick.Value)
                {
                    ev.Add(new LawEvent.MilestoneMissed(lic.Id, i));
                }
            }
            if (changed) s.Licenses[licenseIndex] = lic;
        }

        /// <summary>免許の添字。無ければ −1。</summary>
        public static int IndexOf(WorldState s, EntityId licenseId)
        {
            for (int i = 0; i < s.Licenses.Count; i++) if (s.Licenses[i].Id == licenseId) return i;
            return -1;
        }

        public static bool NoActiveLicenseOutlivesExpiry(WorldState s, out string detail)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (!IsActive(l.Status)) continue;
                if (l.Expiry.Value >= s.Tick.Value) continue;
                detail = $"INV-LIC-EXP 破れ: 免許 {l.Id.Value}（帯域 {l.Band}・世代 {l.Gen}）が "
                       + $"expiry={l.Expiry.Value} を過ぎて t={s.Tick.Value} でも Active である "
                       + "—— LIC-7 の更新審査が走っていない（電波が遊休化する）";
                return false;
            }
            detail = "";
            return true;
        }
    }

    public static class LicenseGrant
    {
        /// <summary>
        /// 返還・剥奪中の同じ帯域の免許を（同じ世代を先に）再利用して世代を移し、無ければ新規に採番する（LIC-13c・AUC-17）。
        /// **AUC-17a: 有効期間は常に新規 T_lic。**
        /// </summary>
        public static EntityId Grant(WorldState s, int band, int gen, int tier, Money vPub,
                                     EntityId winner, EventBuffer ev)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License a = s.Licenses[i];
                if (a.Band == band && a.Gen == gen && a.Holder == winner && LicenseRules.IsActive(a.Status))
                    return EntityId.None;                  // DEC-074: per-holder key
            }

            // 返還の記録は同じ帯域の物を、同じ世代を先に・無ければ並びの若い順に使い直し、世代を移す（auction.md AUC-17 再付与の世代。
            // 同じ世代しか見ないと、今の世代のロットとして売った古い世代の記録が残り続け、滞留が余分なロットと臨時を出し続けた）
            // 告知の後に返還されてまだ売りに出していない記録も新しいロットの付与に使われ、帯域の免許が 1 枚減る DEFER(D-135)
            int idx = -1;
            for (int pass = 0; pass < 2 && idx < 0; pass++)
                for (int i = 0; i < s.Licenses.Count; i++)
                {
                    License l = s.Licenses[i];
                    if (l.Band == band && (pass == 1 || l.Gen == gen) && LicenseRules.IsReturnedToRegulator(l.Status))
                    { idx = i; break; }
                }

            License lic;
            if (idx >= 0) lic = s.Licenses[idx];
            else
            {
                lic = new License { Id = EntityIdAllocator.Next(ref s.NextEntityId), Band = band, Gen = gen };
                s.Licenses.Add(lic);
                idx = s.Licenses.Count - 1;
            }

            // ── 付与ごとの値のみを書く（W_grant）──────────────────────────────
            lic.Holder = winner;
            lic.Gen = gen;
            lic.Status = LicenseStatus.Active;
            lic.Expiry = s.Tick + LawParams.TLic;
            lic.Tier = tier;
            lic.Milestones = LicenseRules.MakeMilestones(s.Tick, tier);
            lic.VPubFrozen = vPub;
            lic.GrantedTick = s.Tick;
            lic.CurrentSanctionStep = LawParams.RecidivistEntryStep;   // 現在段は付与ごとの値（LIC-13c・SL-3）。記録 SanctionStep・Violations は保つ
            lic.BookCost = Money.Zero;                                 // 原価は落札代金を記帳する側が置く（LicenseBooks）
            lic.BookAmort = Money.Zero;
            lic.SanctionEnteredTick = s.Tick;                          // ★時計（`LR2-1`）
            lic.ViolationsAtStep4Entry = lic.Violations;                // ★基準値（`LR2-1`）
            s.Licenses[idx] = lic;

            ev.Add(new LawEvent.LicenseGranted(lic.Id, winner, band, gen, lic.Expiry, tier,
                                               lic.VPubFrozen, lic.GrantedTick));

            int slot = Concentration.SlotOf(s, winner);
            if (slot >= 0)
            {
                Company co = s.CompaniesArr[slot];
                if (!co.EverHeldLicense)
                {
                    co.EverHeldLicense = true; s.CompaniesArr[slot] = co;                   // I-7f 単調
                    ev.Add(new LawEvent.CompanyFlagSet(winner, true));                      // CHK-18
                }
            }
            return lic.Id;
        }
    }

    /// <summary>
    /// **`TransferLicense`（M&amp;A 移転）。書込集合 W_transfer ＝ { holder } のみ**（`docs/core/detailed-design/40-03-politics-law.md` §4.4）。
    /// LIC-13: ① 有効期間の残余 ② 義務ティア ③ マイルストーンの起算点 ④ 違反履歴 ⑤ 更新回 を引き継ぐ。
    ///
    /// **CHK-B**: 本型はオークション経路から到達不能でなければならない。
    /// </summary>
    public static class LicenseTransfer
    {
        public static bool Transfer(WorldState s, EntityId licenseId, EntityId newHolder, EventBuffer ev)
        {
            int i = LicenseRules.IndexOf(s, licenseId);
            if (i < 0) return false;
            License lic = s.Licenses[i];
            if (lic.Status != LicenseStatus.Active) return false;
            lic.Holder = newHolder;                    // ★これ以外に触れない
            s.Licenses[i] = lic;
            int slot = Concentration.SlotOf(s, newHolder);
            if (slot >= 0)
            {
                Company co = s.CompaniesArr[slot];
                if (!co.EverHeldLicense) { co.EverHeldLicense = true; s.CompaniesArr[slot] = co; }
            }
            ev.Add(new LawEvent.LicenseTransferred(licenseId, newHolder));
            return true;
        }
    }

    /// <summary>免許の簿価処理（除却損 P-13。非現金）。</summary>
    public static class LicenseBooks
    {
        // 免許ごとに取得原価（BookCost）と償却累計（BookAmort）を持つ（PL 裁定 answer-redo の S3・balance-sheet.md §8.1）。
        // 会社の A-05／A-06 はその合計。会社単位で全額を除くと、満了と同じ頃に落札した新しい免許の簿価まで消えていた。
        // 免許に割り当たっていない会社の簿価（試験台が勘定だけを置いた分）は「残り」として扱い、保有する免許が無くなった時に除く

        /// <summary>会社の免許の純簿価（A-05 ＋ A-06）。</summary>
        public static Money CompanyNet(WorldState s, int c)
            => s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A05_LicenseIntangible))]
             + s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A06_LicenseAccumAmort))];

        public static Money Net(in License l) => l.BookCost - l.BookAmort;

        /// <summary>会社の免許の純簿価に、この期の待ち行列（残高が動くのは T15）の A-05／A-06 を足した値。</summary>
        public static Money CompanyNet(WorldState s, int c, LedgerBuffer buf)
        {
            Money net = CompanyNet(s, c);
            EntityId co = s.CompaniesArr[c].Id;
            for (int i = 0; i < buf.Count; i++)
            {
                ref readonly JournalEntry e = ref buf.At(i);
                if (e.Company == co && (e.Account == Account.A05_LicenseIntangible || e.Account == Account.A06_LicenseAccumAmort))
                    net += e.Amount;
            }
            return net;
        }

        /// <summary>
        /// 手放した免許（添字 <paramref name="idx"/>。呼ぶ前に Active でなくしておく）の純簿価を除却し（P-13）、原価と累計を相殺して 0 に戻す。
        /// 会社が保有する免許がこれで無くなれば、免許に割り当たっていない残りも除く。
        /// </summary>
        public static Money WriteOff(WorldState s, EntityId holder, LedgerBuffer buf, int idx)
        {
            Money posted = Remove(s, holder, buf, idx);
            return posted + WriteOffResidualIfNoneLeft(s, holder, buf);
        }

        /// <summary>1 枚の除却（残りは見ない）。会社の純簿価を超えては除かない。</summary>
        internal static Money Remove(WorldState s, EntityId holder, LedgerBuffer buf, int idx)
        {
            License l = s.Licenses[idx];
            int c = Concentration.SlotOf(s, holder);
            Money net = Net(in l);
            Money posted = Money.Zero;
            if (c >= 0)
            {
                Money cap = CompanyNet(s, c, buf);
                posted = net.Raw <= 0 ? Money.Zero : (net > cap ? Money.Max(cap, Money.Zero) : net);
                if (posted.Raw > 0)
                    Economy.EconomyLedger.PostNonCash(buf, holder, Account.P13_LicenseWriteOff, Account.A05_LicenseIntangible, posted);
                if (l.BookAmort.Raw > 0)   // 償却済みの分は原価と累計を相殺する（損益なし）
                    Economy.EconomyLedger.PostNonCash(buf, holder, Account.A06_LicenseAccumAmort, Account.A05_LicenseIntangible, l.BookAmort);
            }
            l.BookCost = Money.Zero;
            l.BookAmort = Money.Zero;
            s.Licenses[idx] = l;
            return posted;
        }

        /// <summary>保有する Active 免許が無ければ、会社の純簿価（この期の除却を引いた後）の残りを除却する。</summary>
        internal static Money WriteOffResidualIfNoneLeft(WorldState s, EntityId holder, LedgerBuffer buf)
        {
            int c = Concentration.SlotOf(s, holder);
            if (c < 0) return Money.Zero;
            for (int i = 0; i < s.Licenses.Count; i++)
                if (s.Licenses[i].Holder == holder && s.Licenses[i].Status == LicenseStatus.Active) return Money.Zero;
            Money rest = CompanyNet(s, c, buf);   // この期に除いた分は待ち行列に入っている
            if (rest.Raw <= 0) return Money.Zero;
            Economy.EconomyLedger.PostNonCash(buf, holder, Account.P13_LicenseWriteOff, Account.A05_LicenseIntangible, rest);
            return rest;
        }

        /// <summary>
        /// 世界を作った直後に、会社の A-05（免許の簿価）を保有中の免許へ割り当てる（等分・端数は最初の 1 枚）。
        /// </summary>
        public static void SeedFromAccounts(WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                EntityId co = s.CompaniesArr[c].Id;
                int n = 0;
                for (int i = 0; i < s.Licenses.Count; i++)
                    if (s.Licenses[i].Holder == co && s.Licenses[i].Status == LicenseStatus.Active) n++;
                if (n == 0) continue;
                long net = CompanyNet(s, c).Raw;
                if (net <= 0) continue;
                long each = net / n, first = net - each * (n - 1);
                bool done = false;
                for (int i = 0; i < s.Licenses.Count; i++)
                {
                    License l = s.Licenses[i];
                    if (l.Holder != co || l.Status != LicenseStatus.Active) continue;
                    l.BookCost = new Money(done ? each : first);
                    l.BookAmort = Money.Zero;
                    s.Licenses[i] = l;
                    done = true;
                }
            }
        }
    }

    /// <summary>免許料と更新（LIC-2・LIC-6〜LIC-9）。</summary>
    public static class LicenseFees
    {
        /// <summary>
        /// **LIC-2**: 年次免許料は **4 ティックごと**（`(t − granted_tick) mod 4 == 0 かつ t &gt; granted_tick`）。
        /// **毎ティックではない。**
        /// </summary>
        public static bool AnnualFeeDue(in License lic, TickIndex t)
        {
            if (lic.Status != LicenseStatus.Active) return false;
            int d = t.Value - lic.GrantedTick.Value;
            return d > 0 && d % LawParams.AnnualFeePeriod == 0;
        }

        /// <summary>LIC-2: `ceil(0.02 × v_pub_frozen)`。**凍結値であり再計算しない**（AUC-19b）。</summary>
        public static Money AnnualFeeAmount(in License lic)
            => Round.Ceil(lic.VPubFrozen, LawParams.AnnualFeeBp, Scale.Bp);

        /// <summary>年次免許料の記帳（P-18／S6。期間費用）。</summary>
        public static Money PostAnnualFee(WorldState s, in License lic, LedgerBuffer buf, EventBuffer ev)
        {
            if (!AnnualFeeDue(in lic, s.Tick)) return Money.Zero;
            Money fee = AnnualFeeAmount(in lic);
            if (fee.Raw <= 0) return Money.Zero;
            Economy.EconomyLedger.PostCash(buf, lic.Holder, Account.P18_LicenseAnnualFee, -fee, FsCode.S6);
            ev.Add(new LawEvent.LicenseAnnualFeeCharged(lic.Id, fee));
            return fee;
        }

        /// <summary>LIC-6: 更新料 ＝ `ceil(0.15 × V_pub)`。V_pub は更新申請ティックの値で固定する。</summary>
        public static Money RenewalFee(Money vPubAtApply)
            => Round.Ceil(vPubAtApply, LawParams.RenewalFeeBp, Scale.Bp);

        /// <summary>LIC-6: 満了の 4 ティック前から申請できる。</summary>
        public static bool InRenewalWindow(in License lic, TickIndex t)
            => lic.Status == LicenseStatus.Active
            && t.Value >= lic.Expiry.Value - LawParams.RenewalWindowTicks
            && t.Value <= lic.Expiry.Value;

        /// <summary>
        /// **LIC-7**: 更新は確率過程ではなく**決定的な適格判定**。3 条件をすべて満たせば更新。
        /// 条件 1 はロビイング成功により 1 件まで不問にできる（`milestoneForgiven`）。
        /// </summary>
        public static RenewalDenial CanRenew(WorldState s, in License lic, Money vPubAtApply,
                                             bool milestoneForgiven)
        {
            if (!InRenewalWindow(in lic, s.Tick)) return RenewalDenial.OutOfWindow;
            if (!MilestonesOkForRenewal(in lic, s.Tick, milestoneForgiven)) return RenewalDenial.MilestonesUnmet;
            if (HasSanctionAtLeastStepWithin(s, in lic, LawParams.RenewalSanctionBlockingStep,
                                             LawParams.RenewalSanctionLookback))
                return RenewalDenial.RecentSanction;
            int c = Concentration.SlotOf(s, lic.Holder);
            if (c < 0) return RenewalDenial.CannotPayFee;
            if (s.Cash[c] < RenewalFee(vPubAtApply)) return RenewalDenial.CannotPayFee;
            return RenewalDenial.None;
        }

        private static bool MilestonesOkForRenewal(in License lic, TickIndex now, bool forgiven)
        {
            if (lic.Milestones is null) return true;
            int unmet = 0;
            for (int i = 0; i < lic.Milestones.Length; i++)
                if (!lic.Milestones[i].Met && lic.Milestones[i].Deadline.Value <= now.Value) unmet++;
            return unmet == 0 || (forgiven && unmet == 1);
        }

        public static bool HasSanctionAtLeastStepWithin(WorldState s, in License lic, int step, int within)
            => lic.CurrentSanctionStep >= step
            && s.Tick.Value - lic.SanctionEnteredTick.Value < within;

        /// <summary>
        /// **LIC-6／LIC-8**: 更新の実行。更新料は **A-05（資産計上）／S6**。
        /// 有効期間は +T_lic、義務ティアはその時点のレジーム値、マイルストーンは更新時点から再起算。
        /// `renewal_count` は **+1（単調非減少。LIC-13b）**。
        /// </summary>
        public static bool Renew(WorldState s, EntityId licenseId, Money vPubAtApply, LawParams p,
                                 bool milestoneForgiven, LedgerBuffer buf, EventBuffer ev)
        {
            int i = LicenseRules.IndexOf(s, licenseId);
            if (i < 0) return false;
            License lic = s.Licenses[i];
            RenewalDenial d = CanRenew(s, in lic, vPubAtApply, milestoneForgiven);
            if (d != RenewalDenial.None) { ev.Add(new LawEvent.LicenseRenewalDenied(licenseId, (int)d)); return false; }

            Money fee = RenewalFee(vPubAtApply);
            if (fee.Raw > 0)
                Economy.EconomyLedger.PostCash(buf, lic.Holder, Account.A05_LicenseIntangible, -fee, FsCode.S6);

            // 加重で上がった段は政権の段が低くても下げない（LIC-8）。下げると加重が次の更新で消える
            int tier = System.Math.Max(p.TierCovOf(s.Regime), lic.Tier);
            lic.Expiry = s.Tick + LawParams.TLic;   // LIC-8: 満了のティックから +T_lic（審査は満了のティック・LIC-6）
            lic.Tier = tier;
            lic.Milestones = LicenseRules.MakeMilestones(s.Tick, tier);
            lic.VPubFrozen = vPubAtApply;
            lic.GrantedTick = s.Tick;
            lic.RenewalCount += 1;                                   // 単調非減少
            lic.BookCost += fee;                                     // 更新料は A-05 に計上し、新しい期間で償却する（answer-l3 の O1）
            s.Licenses[i] = lic;
            ev.Add(new LawEvent.LicenseRenewed(licenseId, lic.Expiry, tier, lic.RenewalCount));
            return true;
        }
    }

    public static class LicenseRenewalReview
    {
        /// <summary>審査の到来判定。**有効期間を過ぎた `Active` は必ず拾う**（`≥`）。</summary>
        public static bool DueAt(in License lic, TickIndex t)
            => LicenseRules.IsActive(lic.Status) && t.Value >= lic.Expiry.Value;

        /// <summary>
        /// 免許 1 枚の更新審査。適格なら更新し、不適格なら**更新拒否 → `Expired`**。
        /// 返り値は拒否理由（`None` ＝ 更新された）。
        /// </summary>
        public static RenewalDenial Review(WorldState s, int licenseIndex, LawParams p, Money vPubAtApply,
                                           bool milestoneForgiven, LedgerBuffer buf, EventBuffer ev)
        {
            License lic = s.Licenses[licenseIndex];
            RenewalDenial d = LicenseFees.CanRenew(s, in lic, vPubAtApply, milestoneForgiven);
            if (d == RenewalDenial.None)
            {
                LicenseFees.Renew(s, lic.Id, vPubAtApply, p, milestoneForgiven, buf, ev);   // LIC-6／LIC-8
                return RenewalDenial.None;
            }

            ev.Add(new LawEvent.LicenseRenewalDenied(lic.Id, (int)d));
            Expire(s, licenseIndex, d, buf, ev);
            return d;
        }

        public static void Expire(WorldState s, int licenseIndex, RenewalDenial reason,
                                  LedgerBuffer buf, EventBuffer ev)
        {
            License lic = s.Licenses[licenseIndex];
            EntityId holder = lic.Holder;
            lic.Status = LicenseStatus.Expired;
            lic.Holder = EntityId.None;
            s.Licenses[licenseIndex] = lic;                          // 生涯値には触れない
            LicenseBooks.WriteOff(s, holder, buf, licenseIndex);
            ev.Add(new LawEvent.LicenseExpired(lic.Id, (int)reason));
            ev.Add(new LawEvent.LotReturnedToRegulator(lic.Band, lic.Gen));   // ★AUC-17 の再供給へ
        }
    }

    /// <summary>免許の剥奪（LIC-10 第 5 段）。</summary>
    public static class LicenseRevocation
    {
        /// <summary>
        /// **LIC-10 第 5 段**: 剥奪。**補償は無い。**免許は AUC-17 で再供給される。
        /// 生涯値は保持し、実体は削除しない（LIC-13c）。
        /// </summary>
        public static void Revoke(WorldState s, int licenseIndex, LedgerBuffer buf, EventBuffer ev)
        {
            License lic = s.Licenses[licenseIndex];
            EntityId holder = lic.Holder;
            lic.Status = LicenseStatus.Revoked;
            lic.Holder = EntityId.None;
            s.Licenses[licenseIndex] = lic;                          // 生涯値には触れない
            LicenseBooks.WriteOff(s, holder, buf, licenseIndex);
            ev.Add(new LawEvent.LicenseRevoked(lic.Id));
            ev.Add(new LawEvent.LotReturnedToRegulator(lic.Band, lic.Gen));
            if (holder == Antitrust.PlayerId(s))
                s.ScoreAcc = new ScoreAcc
                {
                    AchievedTick = s.ScoreAcc.AchievedTick,
                    SanctionGe2Count = s.ScoreAcc.SanctionGe2Count,
                    LicenseRevokedCount = s.ScoreAcc.LicenseRevokedCount + 1,
                    LobbyExposedCount = s.ScoreAcc.LobbyExposedCount,
                    RoicMa40 = s.ScoreAcc.RoicMa40,
                };
        }
    }

    public static class LicenseBankruptcyExit
    {
        /// <summary>
        /// `holder` が保有する全 `Active` 免許を `Returned` にして規制当局へ返す（AUC-17 の
        /// 3 経路のうちの 1 つとして再供給対象になる。`AuctionLotSupply.Stagnant`／
        /// `IsReturnedToRegulator` は `status` から毎回再計算するため、本メソッドはそれ以外
        /// 何もする必要がない）。生涯値（`id`・`renewal_count`・`violations`・`sanction_step`）は
        /// 保持する（LIC-13b／LIC-13c）。免許を 1 枚も保有していなければ何もしない（`WriteOff`
        /// も呼ばない——空の記帳を作らないため）。
        /// </summary>
        public static void ReturnAll(WorldState s, EntityId holder, LedgerBuffer buf, EventBuffer ev)
        {
            bool any = false;
            var returned = new bool[s.Licenses.Count];
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Holder != holder || l.Status != LicenseStatus.Active) continue;
                returned[i] = true;
                l.Status = LicenseStatus.Returned;
                l.Holder = EntityId.None;
                s.Licenses[i] = l;                                  // 生涯値には触れない
                ev.Add(new LawEvent.LicenseSurrendered(l.Id));
                ev.Add(new LawEvent.LotReturnedToRegulator(l.Band, l.Gen));   // ★AUC-17 の再供給へ
                any = true;
            }
            if (!any) return;
            for (int i = 0; i < s.Licenses.Count; i++)
                if (returned[i]) LicenseBooks.Remove(s, holder, buf, i);
            LicenseBooks.WriteOffResidualIfNoneLeft(s, holder, buf);
        }
    }
}
