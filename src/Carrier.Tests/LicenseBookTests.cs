using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    /// <summary>
    /// 免許ごとの取得原価・償却累計（License.BookCost／BookAmort・PL 裁定 answer-redo の S3・balance-sheet.md §8.1）。
    /// 会社の免許の純簿価（A-05 ＋ A-06）は、保有中の免許の純簿価の和に毎期一致する。満了の前の期に償却が終わり、
    /// 古い免許の満了で新しく落札した免許の簿価は動かない（会社単位で全額を除いていた頃は、満了の 1 期前に落札した 842 億が消えた）
    /// </summary>
    public sealed class LicenseBookTests
    {
        private readonly ITestOutputHelper _out;
        public LicenseBookTests(ITestOutputHelper output) { _out = output; }

        [Fact]
        public void CompanyLicenseBook_EqualsTheSumOfHeldLicenses_EveryTick_ThroughAuctionsAndExpiries()
        {
            WorldState s = NewGameWorld.Create(777L, Difficulty.Standard);
            // 落札を自然の進行に頼らない: AI に増資として現金と払込資本を同額足し（貸借は釣り合ったまま）、実際の決済の経路で新しい免許を取らせる（answer-cash の V2）
            var add = new Money(500_000_000_000L);
            for (int c = 1; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                s.Cash[c] += add;
                s.Accounts[WorldState.IdxCA(c, Carrier.Core.Ledger.AccountInfo.Index(Carrier.Core.Ledger.Account.A01_Cash))] += add;
                s.Accounts[WorldState.IdxCA(c, Carrier.Core.Ledger.AccountInfo.Index(Carrier.Core.Ledger.Account.E01_PaidInCapital))] -= add;
                s.EquityPaid[c] += add;
            }
            int auctionsWon = 0, expiries = 0;
            for (int t = 0; t < 140; t++)
            {
                // 常設検査は外す（この試験は簿価だけを見る）
                TickResult r = Tick.Run(s, Array.Empty<ICommand>(), null);
                s = r.Next;
                foreach (GameEvent e in r.Events)
                {
                    if (e is AuctionEvent.AuctionResult) auctionsWon++;
                    if (e is LawEvent.LicenseExpired) expiries++;
                }
                for (int c = 0; c < Dim.Companies; c++)
                {
                    if (!s.CompaniesArr[c].Active) continue;
                    long sum = 0;
                    foreach (License l in s.Licenses)
                        if (l.Holder == s.CompaniesArr[c].Id && l.Status == LicenseStatus.Active)
                        {
                            Assert.True(l.BookAmort <= l.BookCost, $"t={t} 免許 {l.Id.Value}: 償却累計 {l.BookAmort.Raw} が原価 {l.BookCost.Raw} を超えた");
                            sum += LicenseBooks.Net(in l).Raw;
                        }
                    Assert.Equal(sum, LicenseBooks.CompanyNet(s, c).Raw);
                }
            }
            _out.WriteLine($"落札 {auctionsWon} 件・満了 {expiries} 件");
            Assert.True(auctionsWon > 0 && expiries > 0, "落札と満了の両方を通っていない（前提が崩れた）");
        }
    }
}
