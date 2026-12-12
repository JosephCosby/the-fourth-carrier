using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Tests
{
    /// <summary>
    /// 配当の試験の前提: 開始時は E-02 が 0 で分配可能額も 0（会社法 461 条）。払込資本の半分を利益剰余金へ振り替え、
    /// 純資産を変えずに分配可能額を作る（INV-E1・現金の上限の試験が分配可能額で先に止まらないように）。
    /// </summary>
    internal static class DividendTestWorld
    {
        public static WorldState WithSurplus(WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                int iPaid = WorldState.IdxCA(c, AccountInfo.Index(Account.E01_PaidInCapital));
                int iRet = WorldState.IdxCA(c, AccountInfo.Index(Account.E02_RetainedEarnings));
                Money half = new Money(s.Accounts[iPaid].Raw / 2);   // 貸方は負
                s.Accounts[iPaid] -= half;
                s.Accounts[iRet] += half;
                s.EquityPaid[c] = -s.Accounts[iPaid];   // 写しも合わせる（Verify FS-5 ほか）
                s.Retained[c] = -s.Accounts[iRet];
            }
            return s;
        }
    }
}
