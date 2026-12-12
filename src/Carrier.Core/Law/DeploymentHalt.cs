using System;
using Carrier.Core.Model;

namespace Carrier.Core.Law
{
    public static class DeploymentHalt
    {
        /// <summary>`deployment_halted` に対応する段（`docs/core/detailed-design/40-03-politics-law.md` D-4003-18 ① の [Derived]）。</summary>
        public const int HaltedStep = 4;

        public static bool IsHalted(in License lic)
            => LicenseRules.IsActive(lic.Status) && lic.CurrentSanctionStep == HaltedStep;

        /// <summary>
        /// **この免許のもとで当該マーケットへ敷設してよいか**（`Tick.cs` L1190 の接続点が呼ぶ唯一の口）。
        ///
        /// **第 4 段でなければ常に真** —— **既存の挙動を 1 ビットも変えない**ことを
        /// 型の入口で明示している（部長の条件 2）。
        /// </summary>
        public static bool PermitsDeployment(WorldState s, in License lic, int market)
        {
            if (lic.CurrentSanctionStep != HaltedStep) return true;   // ★第 4 段以外は素通し
            return CureRequiresDeploymentIn(s, in lic, market);
        }

        public static bool PermitsDeploymentAmount(WorldState s, in License lic, int market, Money amount)
        {
            if (lic.CurrentSanctionStep != HaltedStep) return true;   // ★第 4 段以外は素通し
            if (!CureRequiresDeploymentIn(s, in lic, market)) return false;
            if (amount.Raw <= 0) return true;                          // 量を増やさない指示は素通し
            return amount.Raw <= RemainingCureCapacity(s, in lic, market);
        }

        public static long RemainingCureCapacity(WorldState s, in License lic, int market)
        {
            int slot = Concentration.SlotOf(s, lic.Holder);
            if (slot < 0) return 0;

            // 事由ごとに「要求水準 − 持つ局 − 発注中 + 着地までの減価」を出し、最も小さい物を採る（最小限の原則）。
            // 事由 ① の義務の段は lic.Gen 以上の局で数え、事由 ② の USO は全世代の局で数える（LIC-3・REG-7）
            long best = -1;
            // 事由 ①: いま破っているマイルストーン
            if (lic.Milestones is not null)
            {
                bool openingBlocked = LicenseRules.UsoEntryBlocked(s, slot, market);   // 開局の段は USO 指定で未参入の市場を対象にしない
                long haveGen = LicenseRules.StationsRawFromGen(s, slot, market, lic.Gen);
                long remainGen = -haveGen - InFlightEquipRaw(s, in lic, market, lic.Gen) + DecayDuringLandingWindow(s, slot, market, lic.Gen);
                for (int i = 0; i < lic.Milestones.Length; i++)
                {
                    Milestone ms = lic.Milestones[i];
                    if (ms.Met || ms.Deadline.Value > s.Tick.Value) continue;
                    long r = RequiredEquipRawFor(ms.TargetCov.Raw, market);
                    if (r <= 0) continue;
                    if (openingBlocked && LicenseRules.IsOpeningStage(in lic, i)) continue;
                    if (best < 0 || r + remainGen < best) best = r + remainGen;
                }
            }
            // 事由 ②: USO 最低水準（記録された割り込みがあるマーケットのみ）
            if (s.UsoBreachSince[WorldState.IdxCM(slot, market)].Value != 0)
            {
                long r = RequiredEquipRawFor(LicenseRules.BpToFx(LawParams.UsoMinCoverageBp).Raw, market);
                if (r > 0)
                {
                    long have = LicenseRules.StationsRawFromGen(s, slot, market, 0);
                    long remain = r - have - InFlightEquipRaw(s, in lic, market, 0) + DecayDuringLandingWindow(s, slot, market, 0);
                    if (best < 0 || remain < best) best = remain;
                }
            }

            return best > 0 ? best : 0;
        }

        /// <summary>
        /// **発注が着地しきるまでに `#17 equip` から失われる減価**（`SF-1` 後の補正項）。
        /// 導出と近似の射程は <see cref="RemainingCureCapacity"/> の doc に書いた。
        /// **定数は `L_dep = 40`（`docs/core/balance-sheet.md` §1 行 14）と `CapexLagTicks = 2`（`docs/core/economy.md` §13.3.1）だけ。**
        /// </summary>
        public static long DecayDuringLandingWindow(WorldState s, int slot, int market, int minGen = 0)
        {
            if (slot < 0 || slot >= Dim.Companies) return 0;
            long cost = 0;
            for (int g = minGen < 0 ? 0 : minGen; g < Dim.Gens; g++) cost += s.EquipCost[WorldState.IdxCMG(slot, market, g)].Raw;
            if (cost <= 0) return 0;
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)cost * CapexLagTicks,
                             (Int128)Economy.EconParams.LDepTicks, Rounding.Ceiling),
                "DeploymentHalt.DecayDuringLandingWindow");
        }

        /// <summary>発注中の未着地の額。minGen 以上の世代の発注だけ数える（発注は世代を持ち、その世代の局として着地する）</summary>
        public static long InFlightEquipRaw(WorldState s, in License lic, int market, int minGen = 0)
        {
            long sum = 0;
            for (int i = 0; i < s.CapexOrders.Count; i++)
            {
                CapexOrder o = s.CapexOrders[i];
                if (o.Company != lic.Holder) continue;
                if (o.Market.Value != market || o.Gen < minGen) continue;
                int first = s.Tick.Value - o.OrderTick.Value;
                if (first < 0) first = 0;                    // 未来日付の発注は全額が未着地
                for (int k = first; k <= CapexLagTicks; k++)
                    sum += InstallmentRaw(o.Amount, k);
            }
            return sum;
        }

        /// <summary>`31` §13.3.1 の分割ティック数（`GameConstants.LCapex` と同値。一致は検査が固定する）。</summary>
        public const int CapexLagTicks = 2;

        /// <summary>`31` §13.3.1: 50/30/20。**`Tick.Installment` と同一**（検査で突き合わせる）。</summary>
        public static long InstallmentRaw(Money amount, int k)
        {
            if (k < 0 || k > CapexLagTicks) return 0;
            long i0 = Round.Floor(amount, 50, 100).Raw;
            long i1 = Round.Floor(amount, 30, 100).Raw;
            return k switch { 0 => i0, 1 => i1, _ => amount.Raw - i0 - i1 };
        }

        public static long RequiredEquipRawFor(long covRaw, int market)
            => Economy.NetworkPhysics.RequiredEquipRawFor(covRaw, market);

        public static bool CureRequiresDeploymentIn(WorldState s, in License lic, int market)
        {
            if (market < 0 || market >= Dim.Markets) return false;
            if (!LicenseRules.IsActive(lic.Status)) return false;
            int slot = Concentration.SlotOf(s, lic.Holder);
            if (slot < 0) return false;

            long popM = 0;
            for (int g = 0; g < Dim.Segments; g++) popM += s.N[WorldState.IdxMS(market, g)];

            long covM = LicenseRules.CoverageBpFromGen(s, slot, market, lic.Gen);   // 義務の段は lic.Gen 以上の局で数える

            if (popM > 0 && lic.Milestones is not null)
                for (int i = 0; i < lic.Milestones.Length; i++)
                {
                    Milestone ms = lic.Milestones[i];
                    if (ms.Met) continue;
                    if (ms.Deadline.Value > s.Tick.Value) continue;   // まだ違反していない
                    if (LicenseRules.IsOpeningStage(in lic, i) && LicenseRules.UsoEntryBlocked(s, slot, market)) continue;
                    if (covM < LicenseRules.MilestoneTargetBp(in ms)) return true;
                }

            if (s.UsoBreachSince[WorldState.IdxCM(slot, market)].Value != 0) return true;

            return false;
        }

        public static bool PermitsDiscretionaryExpansion(WorldState s, EntityId company)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
                if (s.Licenses[i].Holder == company && IsHalted(s.Licenses[i])) return false;
            return true;
        }

        /// <summary>
        /// マーケット単位の被覆率（bp）。**`NationalCoverageBp` の丸め（切り捨て）と同じ向き**にそろえる
        /// —— 向きが違うと、全国平均は未達なのにどのマーケットも「達している」と判定されうる。
        /// </summary>
        public static long CoverageBpIn(WorldState s, int slot, int market)
            => DivRound.NarrowToInt64(
                DivRound.Div((Int128)s.Cov[WorldState.IdxCM(slot, market)].Raw * Scale.Bp,
                             (Int128)Fx.OneRaw, Rounding.Floor), "DeploymentHalt.CoverageBpIn");
    }
}
