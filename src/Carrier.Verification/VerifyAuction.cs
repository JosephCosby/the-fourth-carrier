using System;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;

namespace Carrier.Verification
{
    public static class VerifyAuction
    {
        public static void Run(TickCtx x, VerifyResult r)
        {
            var s = x.S;
            var P = AuctionParams.Default;

            // CHK-06 ＝ INV-BOND（拘束区間外は 0・拘束区間内は ceil(γ_bond × b) に厳密一致）
            if (!AuctionInvariants.CheckBondInvariant(s, P, out string bond)) r.Add("CHK-06", bond);

            if (!AuctionInvariants.CheckPlayerNeverSetAsideEligible(s, out string sa)) r.Add("CHK-08", sa);

            // CHK-02 ＝ INV-BAND（同一帯域のロットは gen／tier が同一）
            if (!AuctionInvariants.CheckInvBand(s, out string band)) r.Add("CHK-02", band);

            // CHK-01 ＝ INV-LOT（開放プール限定）。供出済みのロットが残っている帯域についてのみ意味を持つ
            for (int b = 0; b < Dim.Bands; b++)
            {
                bool has = false;
                for (int i = 0; i < s.ActiveLots.Count; i++)
                    if (s.ActiveLots[i].Band == b && s.ActiveLots[i].PoolKind == PoolKind.Normal) { has = true; break; }
                if (!has) continue;
                if (!AuctionInvariants.CheckInvLot(s, b, out string lot)) r.Add("CHK-01", lot);
            }
        }
    }
}
