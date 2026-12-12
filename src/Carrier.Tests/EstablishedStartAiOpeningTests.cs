using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// 選抜 AI は網を保って黒字で始まる（PL 裁定 answer-w14 の Z1・answer-cash2 の W1 の 4）。200 シード × 3 社の t0 で
    /// 現金 ≥ WC_min、手残り（収入 − 現金の営業費用 − 利息と約定返済 − 税）≥ 網を保つ額（その期の設備の償却費）。
    /// </summary>
    public sealed class EstablishedStartAiOpeningTests
    {
        private enum Bucket { Revenue, Opex, Debt, Tax, Other }

        // 測り台（answer-w14 の w14h）と同じ分け方。現金の脚・振替・非現金は数えない
        private static Bucket Of(Account a, FsCode fs)
        {
            string n = a.ToString();
            if (n.StartsWith("P01")) return Bucket.Revenue;
            if (n.StartsWith("P02") || n.StartsWith("P03") || n.StartsWith("P04") || n.StartsWith("P05") || n.StartsWith("P18") || n.StartsWith("P23")) return Bucket.Opex;
            if (n.StartsWith("L01")) return fs == FsCode.F2 ? Bucket.Other : Bucket.Debt;
            if (n.StartsWith("P11") || n.StartsWith("L02")) return Bucket.Debt;
            if (n.StartsWith("L03") || n.Contains("Tax")) return Bucket.Tax;
            return Bucket.Other;
        }

        [Fact]
        public void Ai_FromSeed_200Seeds_T0_CashCoversWcMin_AndSurplusCoversDepreciation()
        {
            for (long seed = 1; seed <= 200; seed++)
            {
                WorldState s = EstablishedStart.CreateFromSeed(seed);
                int[] slots = NewGameWorld.InitialAiSlots(seed);
                foreach (int c in slots)
                    Assert.True(s.Cash[c] >= AuctionBidding.WcMin(s, c), $"seed {seed} c{c} 現金 {s.Cash[c].Raw} < WC_min {AuctionBidding.WcMin(s, c).Raw}");

                var ctx = new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = Array.Empty<ICommand>() };
                Tick.RunOn(ctx);
                foreach (int c in slots)
                {
                    long surplus = 0, dep = 0;
                    for (int i = 0; i < ctx.Buf.Count; i++)
                    {
                        JournalEntry e = ctx.Buf.At(i);
                        if (e.Company.Value != c + 1) continue;
                        if (e.Account == Account.P06_DepreciationEquipment) dep += e.Amount.Raw;
                        if (e.Account == Account.A01_Cash || !e.Fs.HasValue || e.Fs.Value == FsCode.XFER) continue;
                        if (Of(e.Account, e.Fs.Value) != Bucket.Other) surplus -= e.Amount.Raw;
                    }
                    Assert.True(surplus >= dep, $"seed {seed} c{c} 手残り {surplus} < 償却 {dep}");
                }
            }
        }
    }
}
