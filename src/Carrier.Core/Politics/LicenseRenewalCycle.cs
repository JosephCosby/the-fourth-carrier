using System;
using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    public static class LicenseRenewalCycle
    {
        /// <summary>
        /// **毎ティック 1 度**。有効期間に達した `Active` 免許を LIC-7 で審査する。
        /// 添字の昇順に走査する（決定的。FR-114／FR-821。乱数を 1 個も引かない —— LIC-7 は
        /// 「確率過程ではなく決定的な適格判定」である）。申請の操作は無く満了のティックに自動で審査する（licensing.md LIC-6）。
        /// </summary>
        public static void Step(WorldState s, AuctionParams P, LedgerBuffer buf, EventBuffer ev)
        {
            LawParams p = LawModule.ParamsFor(s.Difficulty);
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (!LicenseRenewalReview.DueAt(in lic, s.Tick)) continue;

                bool forgiven = LobbyEffect.RenewalRelief(s, lic.Id, lic.RenewalCount);

                Money vPub = AuctionValuation.ComputeVpub(s, P, GenOf(in lic));
                LicenseRenewalReview.Review(s, i, p, vPub, forgiven, buf, ev);
            }
        }

        /// <summary>
        /// `ComputeVpub` の `μ_gen` は `Dim.Gens` 長の表である。
        /// **免許の世代は付与時のロットから来るため常に範囲内だが、範囲外を黙って落とさない**
        /// （範囲外なら添字例外になるほうが、誤った `V_pub` で更新料を課すより安全である）。
        /// </summary>
        private static int GenOf(in License lic)
        {
            if (lic.Gen < 0 || lic.Gen >= Dim.Gens)
                throw new InvalidOperationException(
                    $"免許 {lic.Id.Value} の世代 {lic.Gen} が μ_gen の値域 [0, {Dim.Gens}) の外にある");
            return lic.Gen;
        }
    }
}
