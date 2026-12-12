using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Law
{
    public static class RevenueBase
    {
        /// <summary>当ティックの会社売上高 ＝ Σ_{m,g} n × p（`docs/core/economy.md` §8.1 F1 と同一の組み方）。</summary>
        public static Money TickRevenue(WorldState s, int slot)
        {
            Money r = Money.Zero;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                {
                    int k = WorldState.IdxCMS(slot, m, g);
                    r += s.P[k] * s.SubN[k];
                }
            return r;
        }

        /// <summary>当ティックのマーケット別売上高。</summary>
        public static Money TickRevenueInMarket(WorldState s, int slot, int m)
        {
            Money r = Money.Zero;
            for (int g = 0; g < Dim.Segments; g++)
            {
                int k = WorldState.IdxCMS(slot, m, g);
                r += s.P[k] * s.SubN[k];
            }
            return r;
        }

        /// <summary>直近 4 ティック売上高 ＝ 当ティック × 4（年換算・regulation.md の定義）。</summary>
        public static Money Revenue4(WorldState s, int slot) => TickRevenue(s, slot) * 4;

        /// <summary>直近 4 ティック売上高（マーケット別。**代用**。F-10）。</summary>
        public static Money Revenue4InMarket(WorldState s, int slot, int m)
            => TickRevenueInMarket(s, slot, m) * 4;
    }

    public static class SanctionLadder
    {
        /// <summary>
        /// 述語 ①（`docs/core/detailed-design/40-03-politics-law.md` §5.2）。未解消の違反があるか。
        /// マイルストーン未達（LIC-5）／USO 割り込みの 2 ティック継続（REG-8）／年次免許料の未払（LIC-2）。
        /// </summary>
        public static bool HasUnresolvedBreach(WorldState s, in License lic)
        {
            if (lic.Status != LicenseStatus.Active) return false;
            if (LicenseRules.HasMissedMilestone(in lic, s.Tick)) return true;

            int c = Concentration.SlotOf(s, lic.Holder);
            if (c < 0) return false;
            if (IsUsoDesignatedLicense(s, in lic))   // DEC-077: 会社単位の事実を per-holder 1 枚にのみ帰属
                for (int m = 0; m < Dim.Markets; m++)
                {
                    TickIndex since = s.UsoBreachSince[WorldState.IdxCM(c, m)];
                    if (since.Value != 0 && s.Tick.Value - since.Value >= LawParams.UsoBreachTicks) return true;
                }
            return UnpaidAnnualFee(s, in lic, c);
        }

        /// <summary>DEC-077: 同一保有者の Active 免許のうち最小 Id か。</summary>
        private static bool IsUsoDesignatedLicense(WorldState s, in License lic)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License other = s.Licenses[i];
                if (other.Holder != lic.Holder || other.Status != LicenseStatus.Active) continue;
                if (other.Id.Value < lic.Id.Value) return false;
            }
            return true;
        }

        public static bool UnpaidAnnualFee(WorldState s, in License lic, int slot)
            => LicenseFees.AnnualFeeDue(in lic, s.Tick) && s.Cash[slot] < LicenseFees.AnnualFeeAmount(in lic);

        public static bool GracePeriodExpired(WorldState s, in License lic)
        {
            if (lic.CurrentSanctionStep == 0) return true;
            int need = lic.CurrentSanctionStep == 4 ? LawParams.DeploymentHaltCureTicks : LawParams.CorrectionGraceTicks;
            return s.Tick.Value - lic.SanctionEnteredTick.Value >= need;
        }

        public static bool CuredWithinPeriod(WorldState s, in License lic)
            => lic.CurrentSanctionStep == 4
            && !HasUnresolvedBreach(s, in lic)
            && s.Tick.Value - lic.SanctionEnteredTick.Value < LawParams.DeploymentHaltCureTicks;

        public static bool CureGroundsAbsent(WorldState s, in License lic)
        {
            if (lic.CurrentSanctionStep != 4) return false;   // `CuredWithinPeriod` と対称（第 4 段でのみ真になりうる）
            if (LicenseRules.HasMissedMilestone(in lic, s.Tick)) return false;
            int c = Concentration.SlotOf(s, lic.Holder);
            if (c < 0) return false;
            for (int m = 0; m < Dim.Markets; m++)
                if (s.UsoBreachSince[WorldState.IdxCM(c, m)].Value != 0) return false;
            return true;
        }

        public static bool ReoffendedDuringCure(WorldState s, in License lic)
            => lic.CurrentSanctionStep == 4
            && lic.Violations > lic.ViolationsAtStep4Entry
            && s.Tick.Value - lic.SanctionEnteredTick.Value >= LawParams.DeploymentHaltCureTicks;

        public static bool OnsetIsDuringCure(in License lic, int onsetTick)
            => onsetTick > lic.SanctionEnteredTick.Value
            && onsetTick - lic.SanctionEnteredTick.Value < LawParams.DeploymentHaltCureTicks;

        public static bool NewBreachOnsetDuringCure(WorldState s, in License lic)
        {
            if (lic.CurrentSanctionStep != 4) return false;
            if (!LicenseRules.IsActive(lic.Status)) return false;

            if (lic.Milestones is not null)
                for (int i = 0; i < lic.Milestones.Length; i++)
                {
                    Milestone ms = lic.Milestones[i];
                    if (ms.Met) continue;
                    if (ms.Deadline.Value > s.Tick.Value) continue;      // まだ期限が到来していない
                    if (OnsetIsDuringCure(in lic, ms.Deadline.Value)) return true;
                }

            int c = Concentration.SlotOf(s, lic.Holder);
            if (c < 0) return false;
            for (int m = 0; m < Dim.Markets; m++)
            {
                int since = s.UsoBreachSince[WorldState.IdxCM(c, m)].Value;
                if (since == 0) continue;                                // 0 ＝ 未割り込み（既定値）
                int onset = since + LawParams.UsoBreachTicks;
                if (onset > s.Tick.Value) continue;                      // まだ継続要件を満たしていない
                if (OnsetIsDuringCure(in lic, onset)) return true;
            }
            return false;
        }

        public static bool RatchetRespected(int before, int after, bool regressionObserved)
        {
            if (after >= before) return true;                       // 前進・据え置きは常に可
            return before == 4 && after == 3 && regressionObserved; // **唯一許される後退**
        }

        public static void Step(WorldState s, int licenseIndex, LawParams p, LedgerBuffer buf, EventBuffer ev)
        {
            License lic = s.Licenses[licenseIndex];
            if (lic.Status != LicenseStatus.Active) return;

            if (!HasUnresolvedBreach(s, in lic))
            {
                if (lic.CurrentSanctionStep == 4 && (CuredWithinPeriod(s, in lic) || CureGroundsAbsent(s, in lic)))
                {
                    // 唯一の後退（REG-16b）。入段の時計は戻さない: 戻すと是正が更新拒否（LIC-7 の 16 ティック）を延ばし、良い行動が免許の喪失を呼ぶ（k94）
                    lic.CurrentSanctionStep = 3;
                    s.Licenses[licenseIndex] = lic;
                    ev.Add(new LawEvent.SanctionStepRegressed(lic.Id, 3));
                }
                return;
            }

            if (RecordReoffenceDuringCure(s, ref lic))
            {
                s.Licenses[licenseIndex] = lic;
                ev.Add(new LawEvent.ViolationRecorded(lic.Id, lic.Violations));
            }

            if (!GracePeriodExpired(s, in lic)) return;                // 猶予中は前進しない（CHK-21）
            if (lic.CurrentSanctionStep >= LawParams.SanctionStepMax) return; // 0..5 を出ない（CHK-21）

            // 自社の免許で D1（開設報告の水増し）が走っていれば当局に知られないので、段も制裁金も違反の記録も進めず隠した違反に数える（misconduct.md §10）
            if (lic.Holder == Antitrust.PlayerId(s) && Governance.Misconduct.HideViolation(s, lic.Id.Value, AvoidedFine(s, in lic, p))) return;

            bool advance = true;
            switch (lic.CurrentSanctionStep)
            {
                case 0:
                    ev.Add(new LawEvent.CorrectionOrder(lic.Id, LawParams.CorrectionGraceTicks));
                    break;
                case 1:
                    Fine(s, ref lic, p, 1, buf, ev);
                    break;
                case 2:
                    Fine(s, ref lic, p, LawParams.FineAggravatedMultiple, buf, ev);
                    break;
                case 3:
                    ev.Add(new LawEvent.DeploymentHalted(lic.Id, LawParams.DeploymentHaltCureTicks));
                    break;
                case 4:
                    if (ReoffendedDuringCure(s, in lic))
                    {
                        s.Licenses[licenseIndex] = lic;
                        LicenseRevocation.Revoke(s, licenseIndex, buf, ev);
                        lic = s.Licenses[licenseIndex];
                    }
                    else
                    {
                        Fine(s, ref lic, p, LawParams.SittingFineMultiple, buf, ev);
                        advance = false;                               // LIC-10 の連言（F-14）
                    }
                    break;
                default:
                    advance = false;
                    break;
            }

            if (!advance) { s.Licenses[licenseIndex] = lic; return; }

            ApplyAdvance(s, ref lic, 1);
            s.Licenses[licenseIndex] = lic;
            AfterAdvance(s, in lic, ev);
        }

        /// <summary>
        /// 段の前進の後の出来事と得点（通常の前進と、裏の手の発覚・罰の前進が同じ関数を通す）。ev が null なら出来事は出さず得点だけ。
        /// </summary>
        internal static void AfterAdvance(WorldState s, in License lic, EventBuffer? ev)
        {
            if (ev != null)
            {
                ev.Add(new LawEvent.SanctionStepAdvanced(lic.Id, lic.CurrentSanctionStep));
                // ★`SanctionStepAdvanced`は全免許（自社・AI競合問わず）で発行される
                //   （`LawModule.cs`の全免許ループ）ため、プレイヤー限定の消費者（演出トリガ等）には
                //   誤発火する。同じ判定式（`lic.Holder == Antitrust.PlayerId(s)`。下記 311 行目の
                //   ScoreAcc 加点と同一の式）でプレイヤー限定版を並行発行する——既存イベントは変更しない。
                if (lic.Holder == Antitrust.PlayerId(s))
                    ev.Add(new LawEvent.PlayerSanctionStepAdvanced(lic.Id, lic.CurrentSanctionStep));
                ev.Add(new LawEvent.ViolationRecorded(lic.Id, lic.Violations));
            }
            if (lic.CurrentSanctionStep >= 2 && lic.Holder == Antitrust.PlayerId(s))
                s.ScoreAcc = new ScoreAcc
                {
                    AchievedTick = s.ScoreAcc.AchievedTick,
                    SanctionGe2Count = s.ScoreAcc.SanctionGe2Count + 1,
                    LicenseRevokedCount = s.ScoreAcc.LicenseRevokedCount,
                    LobbyExposedCount = s.ScoreAcc.LobbyExposedCount,
                    RoicMa40 = s.ScoreAcc.RoicMa40,
                };
        }

        // D1 が隠している間に避けた制裁金（今の段の前進が通常なら払う額。段 0・3・5 は制裁金なし）
        private static long AvoidedFine(WorldState s, in License lic, LawParams p)
        {
            switch (lic.CurrentSanctionStep)
            {
                case 1: return FineAmount(s, in lic, p, 1).Raw;
                case 2: return FineAmount(s, in lic, p, LawParams.FineAggravatedMultiple).Raw;
                case 4: return FineAmount(s, in lic, p, LawParams.SittingFineMultiple).Raw;
                default: return 0;
            }
        }

        /// <summary>段を 1 つ上げて違反を足す（前進と D1 の発覚が同じ関数を通す。違反数 ≧ 段を保つ）</summary>
        internal static void ApplyAdvance(WorldState s, ref License lic, int violations)
        {
            lic.CurrentSanctionStep += 1;
            if (lic.CurrentSanctionStep > lic.SanctionStep) lic.SanctionStep = lic.CurrentSanctionStep;
            lic.SanctionEnteredTick = s.Tick;
            lic.Violations += violations;                                  // M-9: 前進時のみ 1 回
            if (lic.CurrentSanctionStep == 4) lic.ViolationsAtStep4Entry = lic.Violations;
        }

        private static bool RecordReoffenceDuringCure(WorldState s, ref License lic)
        {
            if (lic.CurrentSanctionStep != 4) return false;
            if (lic.Violations != lic.ViolationsAtStep4Entry) return false;   // この滞在では計上済み
            if (!NewBreachOnsetDuringCure(s, in lic)) return false;
            lic.Violations += 1;
            return true;
        }

        public static Money FineAmount(WorldState s, in License lic, LawParams p, long multiple)
        {
            long basis = AvoidedComplianceCostRaw(s, in lic);
            if (basis > 0)
                // **切り上げは 1 回だけ**（§0.5 X-4。2 段で丸めると 1 CU の系統誤差が入る）
                return Round.Ceil(new Money(basis),
                                  LawParams.FineBaseBp * p.PsiFine(s.Regime) * multiple,
                                  Scale.Bp * Scale.Bp);

            if (!HasUnresolvedBreach(s, in lic)) return Money.Zero;
            return InterimNonMilestoneFineAmount(s, in lic, p, multiple);
        }

        private static Money InterimNonMilestoneFineAmount(WorldState s, in License lic, LawParams p, long multiple)
        {
            int c = Concentration.SlotOf(s, lic.Holder);
            if (c < 0) return Money.Zero;

            Money basis = Money.Zero;
            bool anyUsoMarket = false;
            for (int m = 0; m < Dim.Markets; m++)
            {
                TickIndex since = s.UsoBreachSince[WorldState.IdxCM(c, m)];
                if (since.Value == 0 || s.Tick.Value - since.Value < LawParams.UsoBreachTicks) continue;
                anyUsoMarket = true;
                basis += RevenueBase.Revenue4InMarket(s, c, m);
            }
            if (!anyUsoMarket) basis = RevenueBase.Revenue4(s, c);   // LIC-2: 全国一律の義務 ＝ 会社全体

            return Round.Ceil(basis, LawParams.FineBaseBp * p.PsiFine(s.Regime) * multiple, Scale.Bp * Scale.Bp);
        }

        /// <summary>
        /// **回避された遵法費用**（設備簿価の raw）＝
        /// `(要求水準 − 全国被覆) を埋めるのに要る設備簿価 × 人口を持つマーケット数`。
        ///
        /// **人口 0 のマーケットを数えない** —— `NationalCoverageBp` が加重平均から除外しており、
        /// **そこへ敷設しても義務は 1 bp も進まない**（義務が存在しない）。
        /// **`DeploymentHalt.CureRequiresDeploymentIn` の人口条件と同じ読み。**
        ///
        /// **いま破っている義務が無ければ 0**（＝ 課徴金なし）。
        /// </summary>
        public static long AvoidedComplianceCostRaw(WorldState s, in License lic)
        {
            int c = Concentration.SlotOf(s, lic.Holder);
            if (c < 0) return 0;
            if (!LicenseRules.IsActive(lic.Status) || lic.Milestones is null) return 0;

            // **いま破っている義務のうち最も重いもの**（＝ 不足が最大のマイルストーン）。不足は義務の段の数え方（その免許の世代以上の局・
            // 開局の段は人口のある市場で最も足りない市場との差・LicenseRules.MilestoneShortfallBp）。
            // **達否判定と同一の式**（`MilestoneTargetBp`）を経由する —— 別々に書くと丸めが 1 ずれる。
            long worstGap = 0;
            for (int i = 0; i < lic.Milestones.Length; i++)
            {
                Milestone ms = lic.Milestones[i];
                if (ms.Met || ms.Deadline.Value > s.Tick.Value) continue;   // まだ違反していない
                long gap = LicenseRules.MilestoneShortfallBp(s, c, in lic, i, LicenseRules.MilestoneTargetBp(in ms));
                if (gap > worstGap) worstGap = gap;
            }
            if (worstGap <= 0) return 0;

            long basis = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long popM = 0;
                for (int g = 0; g < Dim.Segments; g++) popM += s.N[WorldState.IdxMS(m, g)];
                if (popM <= 0) continue;   // 敷設しても義務は 1 bp も進まない ＝ 回避された費用ではない
                long r = DeploymentHalt.RequiredEquipRawFor(LicenseRules.BpToFx(worstGap).Raw, m);
                if (r <= 0) continue;
                if (basis > long.MaxValue - r) return long.MaxValue;   // 桁あふれの番人
                basis += r;
            }
            return basis;
        }

        public static Money ConductFineAmount(WorldState s, in License lic, LawParams p, long multiple)
        {
            int c = Concentration.SlotOf(s, lic.Holder);
            if (c < 0) return Money.Zero;
            return Round.Ceil(RevenueBase.Revenue4(s, c),
                              LawParams.FineBaseBp * p.PsiFine(s.Regime) * multiple,
                              Scale.Bp * Scale.Bp);
        }

        private static void Fine(WorldState s, ref License lic, LawParams p, long multiple,
                                 LedgerBuffer buf, EventBuffer ev)
        {
            Money amt = FineAmount(s, in lic, p, multiple);
            if (amt.Raw <= 0) return;
            Economy.EconomyLedger.PostCash(buf, lic.Holder, Account.P15_FinesAndFees, -amt, FsCode.S7);
            ev.Add(new LawEvent.FineImposed(lic.Holder, lic.Id, amt, lic.CurrentSanctionStep + 1));
            RaiseFineScandal(s, ev);
        }

        /// <summary>制裁金ごとの SCANDAL +0.15（elections-and-opinion.md:87・m-7）。裁定の課徴金も同じ。</summary>
        internal static void RaiseFineScandal(WorldState s, EventBuffer ev)
        {
            ev.Add(new LawEvent.ScandalRaised(LawParams.FineScandalPpm));
            AddFineScandal(s);
        }

        /// <summary>RaiseFineScandal の世界の変更だけ（裏の手の発覚が使う・Governance/Misconduct）</summary>
        internal static void AddFineScandal(WorldState s)
        {
            long add = DivRound.NarrowToInt64(
                DivRound.Div((Int128)LawParams.FineScandalPpm * Fx.OneRaw, (Int128)Scale.Ppm, Rounding.Floor),
                "ScandalRaise");
            long v = s.Scandal.Raw + add;
            s.Scandal = new Fx(v > Fx.OneRaw ? Fx.OneRaw : v);
        }
    }
}
