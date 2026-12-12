using System;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;

namespace Carrier.Core.Ai
{
    /// <summary>
    /// AI の資金の使い道の順番（economy.md §8.1.2・PL 裁定 answer-cash2 の W1 の 3・answer-w3 の W3）:
    /// 義務（発注済みの分割払い・保有免許の次のマイルストーンに届く設備）
    /// → 告知中の競りの留保 → 混雑と採算の投資（AiEquipmentInvestment）→ 配当（残りから）。
    /// USO 指定市場の網は寿命の分を建て替えて保つが、最低水準まで建て増す項は置かない。置くと創業の世界で最大手だけが地方へ建て増しの後に都市部も伸ばし、
    /// 競りの前に参入枠の閾値を超えた（answer-w3 の W3）
    /// </summary>
    public static class AiFunds
    {
        /// <summary>市場ごとの義務の設備額（raw）。マイルストーンの被覆に対する今の局と未着の分割を引いた不足。</summary>
        public static long BaseNeeds(WorldState s, int c, Span<long> need)
        {
            var co = new EntityId(c + 1);
            // 保有中の免許ごとの、まだ満たしていない最も近いマイルストーンの目標。その免許の世代以上の局で数える（LIC-3）。
            // 全国被覆の段は各市場に同じ目標を置き、開局の段は人口のある市場だけに置く。市場ごとに免許の中で大きい不足を採る
            Span<long> duty = stackalloc long[Dim.Markets];
            Span<bool> usoBlocked = stackalloc bool[Dim.Markets];
            LicenseRules.UsoEntryBlockedMask(s, c, usoBlocked);
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder != co || lic.Status != LicenseStatus.Active || lic.Milestones is null) continue;
                int next = -1;
                for (int k = 0; k < lic.Milestones.Length; k++)
                    if (!lic.Milestones[k].Met && (next < 0 || lic.Milestones[k].Deadline.Value < lic.Milestones[next].Deadline.Value)) next = k;
                if (next < 0) continue;
                long target = lic.Milestones[next].TargetCov.Raw;
                bool opening = LicenseRules.IsOpeningStage(in lic, next);
                for (int m = 0; m < Dim.Markets; m++)
                {
                    if (opening && (LicenseRules.PopulationOf(s, m) <= 0 || usoBlocked[m])) continue;   // 開局は USO 指定で未参入の市場を対象にしない
                    long lack = NetworkPhysics.RequiredEquipRawFor(target, m) - LicenseRules.StationsRawFromGen(s, c, m, lic.Gen) - UnpaidIn(s, co, m, lic.Gen);
                    if (lack > duty[m]) duty[m] = lack;
                }
            }

            Span<bool> uso = stackalloc bool[Dim.Markets];
            UsoRules.Designate(s, LawModule.ParamsFor(s.Difficulty), uso);
            long total = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long upkeep = 0;
                for (int g = 0; g < Dim.Gens; g++)
                {
                    int k = WorldState.IdxCMG(c, m, g);
                    // USO 指定市場の義務者は、寿命で減る局を建て替えて今の網を保つ（main の W3 の「維持で保つ」。
                    // 採算の判定に任せると地方の被覆が 74%→34% まで割り、更新拒否で免許を失った・タスク 20261118-5701000c）
                    // 割り込んだ市場（創業の世界の地方など）は保たない（是正の量は現金に届かず、保つだけでは違反が続く）
                    if (uso[m] && s.UsoBreachSince[WorldState.IdxCM(c, m)].Value == 0 && Concentration.IsPresent(s, c, m, in PresenceRule.Default))
                        upkeep += Economy.StationLife.Retired(s.Stations[k], s.EquipAge[k]).Raw;
                }
                need[m] = duty[m] + upkeep;   // 局は償却で消えないので簿価の穴埋めは置かない（r6）
                total += need[m];
            }
            return total;
        }

        /// <summary>配当に回せる残り ＝ 現金 − WC_min − 発注済みの未払い − 義務 − 告知中の競りの留保（下限 0）。</summary>
        public static Money FreeForDividend(WorldState s, int c)
        {
            Span<long> need = stackalloc long[Dim.Markets];
            Money free = s.Cash[c] - AuctionBidding.WcMin(s, c) - AuctionBidding.CommitBeforePayment(s, c, s.Tick)
                       - new Money(BaseNeeds(s, c, need)) - AiBidPolicy.AuctionReserve(s, AuctionParams.Default, c);
            return free.Raw > 0 ? free : Money.Zero;
        }

        // 市場 m への発注のうち、まだ設備に入っていない分割（t−1 発注の 50%・t−2 発注の 20%。T1 から見た分）。
        // minGen 以上の世代の発注だけ数える（発注は世代を持ち、その世代の局として着地する。義務の段はその免許の世代以上の局で数える）
        public static long UnpaidIn(WorldState s, EntityId co, int m, int minGen = 0)
        {
            long sum = 0;
            for (int i = 0; i < s.CapexOrders.Count; i++)
            {
                CapexOrder o = s.CapexOrders[i];
                if (o.Company != co || o.Market.Value != m || o.Gen < minGen) continue;
                int k = s.Tick.Value - o.OrderTick.Value;
                if (k == 1) sum += o.Amount.Raw / 2;
                else if (k == 2) sum += o.Amount.Raw / 5;
            }
            return sum;
        }
    }
}
