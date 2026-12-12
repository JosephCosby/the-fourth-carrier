using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // 専決の承認の線・却下の線が慎重さ・分析・傾聴で動く（ProposalDelegation.ApproveLineFiftieths／RejectLineFiftieths・PL 裁定 pl-k29）
    public class DelegationLineTests
    {
        private static OfficerState Officer(int caution, int analysis, int listening) =>
            new OfficerState { Caution = caution, Analysis = analysis, Listening = listening };

        [Fact]
        public void AllFifty_KeepsTheOldLines()
        {
            var o = Officer(50, 50, 50);
            Assert.Equal(0, ProposalDelegation.ApproveLineFiftieths(o));
            Assert.Equal(-10 * 50, ProposalDelegation.RejectLineFiftieths(o));
        }

        [Theory]
        [InlineData(100, 100, 100, 1, -3)]
        [InlineData(0, 100, 100, -7, -11)]
        [InlineData(100, 0, 0, 7, -9)]
        [InlineData(0, 0, 0, -1, -17)]
        public void Lines_MatchThePlTable(int caution, int analysis, int listening, int approve, int reject)
        {
            var o = Officer(caution, analysis, listening);
            Assert.Equal(approve * 50, ProposalDelegation.ApproveLineFiftieths(o));
            Assert.Equal(reject * 50, ProposalDelegation.RejectLineFiftieths(o));
        }

        [Fact]
        public void Band_StaysBetween4And16_AndNeverInverts()
        {
            for (int c = 0; c <= 100; c += 10)
                for (int a = 0; a <= 100; a += 10)
                    for (int l = 0; l <= 100; l += 10)
                    {
                        var o = Officer(c, a, l);
                        int band = ProposalDelegation.ApproveLineFiftieths(o) - ProposalDelegation.RejectLineFiftieths(o);
                        Assert.InRange(band, 4 * 50, 16 * 50);
                    }
        }
    }
}
