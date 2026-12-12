using System;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    /// <summary>
    /// 勘定科目の構造（42 §7）。科目の列挙そのものは Carrier.Core.Ledger.Account が持ち、
    /// 本クラスは「区分」「P/L の分解」「pl_acc の添字」だけを与える。
    ///
    /// 符号規約: 全体を通じて**借方正**である（M1 の Ledger／Tick と同一）。
    ///   収益 P-01 は貸方に立つため accounts[·, P-01] は**負**、費用は**正**である。
    ///   ∴ 営業利益・当期純利益は「借方正合計の符号反転」で得られる。
    /// </summary>
    public static class ChartOfAccounts
    {
        // ── 科目の区分（42 §7.2〜§7.5）──────────────────────────────────
        /// <summary>資産（A-01〜A-13）。現金系 A-01／A-02／A-11 を含む。</summary>
        public static bool IsAsset(Account a) => (int)a >= 1 && (int)a <= 13;
        /// <summary>負債（L-01〜L-04）。</summary>
        public static bool IsLiability(Account a) => (int)a >= 21 && (int)a <= 24;
        /// <summary>純資産（E-01〜E-03）。A-11 は「純資産」ではなくプール現金であり資産側に置く（42 §7.4 の表内配置に注意）。</summary>
        public static bool IsEquity(Account a) => (int)a >= 31 && (int)a <= 33;
        /// <summary>損益（P-01〜P-23）。</summary>
        public static bool IsPl(Account a) => (int)a >= 41 && (int)a <= 63;

        /// <summary>計算値の 2 科目（P-08 営業利益・P-20 当期純利益）。記帳しない。</summary>
        public static bool IsComputedPl(Account a)
            => a == Account.P08_OperatingIncome || a == Account.P20_NetIncome;

        // ── pl_acc（#30。Money[7, N_pl]・N_pl = 23）の第 2 添字 ──────────────
        /// <summary>P-01..P-23 → 0..22。P 科目以外は −1。</summary>
        public static int PlIndex(Account a) => IsPl(a) ? (int)a - 41 : -1;

        /// <summary>0..22 → P-01..P-23。</summary>
        public static Account PlAccountAt(int index)
        {
            if (index < 0 || index >= Dim.PlItems)
                throw new ArgumentOutOfRangeException(nameof(index), index, "pl_acc の添字は 0..22");
            return (Account)(41 + index);
        }

        // ── 42 §7.5.1 —— P-08 と P-20 の分解［本節が正本］─────────────────
        //
        //   P-08 = P-01 − (P-02..P-07) − P-18 − P-23 − P-22
        //   P-20 = P-08 + P-09 + P-10 − P-11 ± P-12 − P-13 − P-14
        //          − P-15 − P-16 − P-17 − P-19 − P-21
        //
        // 借方正の表現では、どちらも「該当科目の借方正残高の総和の符号反転」である。

        /// <summary>P-08 の内側にある実科目（10 件）。42 §7.5.1。</summary>
        public static readonly Account[] P08Members = new Account[]
        {
            Account.P01_Revenue,
            Account.P02_Personnel, Account.P03_EquipmentMaintenance,
            Account.P04_SellingAdvertising, Account.P05_OtherOperating,
            Account.P06_DepreciationEquipment, Account.P07_AmortizationLicense,
            Account.P18_LicenseAnnualFee,
            Account.P23_UsoFundContribution,
            Account.P22_GoodwillAmortization,
        };

        /// <summary>P-20 の分解のうち P-08 の**外側**にある実科目（11 件）。42 §7.5.1。</summary>
        public static readonly Account[] P20OutsideP08Members = new Account[]
        {
            Account.P09_InterestIncomeBond, Account.P10_DividendIncome,
            Account.P11_InterestExpense, Account.P12_EquipmentDisposalPl,
            Account.P13_LicenseWriteOff, Account.P14_InvestmentValuationLossPl,
            Account.P15_FinesAndFees, Account.P16_LobbyingExpense,
            Account.P17_ShortSwingDisgorgement, Account.P19_IncomeTax,
            Account.P21_ShareIssuanceCost,
        };

        /// <summary>
        /// 42 §7.5.1 が「機械的検査」として要求する網羅性:
        /// **P-01〜P-23 の全 23 損益科目が P-08 と P-20 の分解のいずれかにちょうど 1 回現れる**
        /// （計算値 P-08・P-20 自身は分解の結果であり被加数ではない）。
        /// 二重控除・脱落があれば false を返す。
        /// </summary>
        public static bool PlDecompositionCoversEachExactlyOnce(out string detail)
        {
            Span<int> count = stackalloc int[Dim.PlItems];
            for (int i = 0; i < Dim.PlItems; i++) count[i] = 0;
            for (int i = 0; i < P08Members.Length; i++) count[PlIndex(P08Members[i])]++;
            for (int i = 0; i < P20OutsideP08Members.Length; i++) count[PlIndex(P20OutsideP08Members[i])]++;

            for (int i = 0; i < Dim.PlItems; i++)
            {
                Account a = PlAccountAt(i);
                int expected = IsComputedPl(a) ? 0 : 1;   // P-08・P-20 は計算値
                if (count[i] != expected)
                {
                    detail = $"{a} の出現回数 {count[i]}（期待 {expected}）";
                    return false;
                }
            }
            detail = "";
            return true;
        }

        /// <summary>
        /// 営業利益 P-08（正 ＝ 利益）。42 §7.5.1。入力は借方正の当期 P/L（pl_acc の 1 社分）。
        /// </summary>
        public static Money OperatingIncome(ReadOnlySpan<Money> plAccOfCompany)
        {
            Money t = Money.Zero;
            for (int i = 0; i < P08Members.Length; i++) t += plAccOfCompany[PlIndex(P08Members[i])];
            return -t;
        }

        /// <summary>当期純利益 P-20（正 ＝ 利益）。42 §7.5.1。</summary>
        public static Money NetIncome(ReadOnlySpan<Money> plAccOfCompany)
        {
            Money t = Money.Zero;
            for (int i = 0; i < P08Members.Length; i++) t += plAccOfCompany[PlIndex(P08Members[i])];
            for (int i = 0; i < P20OutsideP08Members.Length; i++) t += plAccOfCompany[PlIndex(P20OutsideP08Members[i])];
            return -t;
        }

        /// <summary>
        /// 42 §7.7［本節が正本］: `WC_min` の基数「営業費用」
        /// ＝ P-02 + P-03 + P-04 + P-05 + P-18 + P-23（**現金支出性のある営業費用のみ**）。
        /// 非現金（P-06・P-07・P-22）は算入しない。
        /// </summary>
        public static readonly Account[] WcMinBaseMembers = new Account[]
        {
            Account.P02_Personnel, Account.P03_EquipmentMaintenance,
            Account.P04_SellingAdvertising, Account.P05_OtherOperating,
            Account.P18_LicenseAnnualFee, Account.P23_UsoFundContribution,
        };

        /// <summary>WC_min の基数（正 ＝ 費用額）。42 §7.7。</summary>
        public static Money WcMinBase(ReadOnlySpan<Money> plAccOfCompany)
        {
            Money t = Money.Zero;
            for (int i = 0; i < WcMinBaseMembers.Length; i++) t += plAccOfCompany[PlIndex(WcMinBaseMembers[i])];
            return t;   // 費用は借方正なのでそのまま正
        }

        /// <summary>
        /// 40-04 §11.1 #4 が M2 の宿題とする `SR-C6`（営業費用）の科目集合。
        /// **42 §7.7 が正本**（P-02＋P-03＋P-04＋P-05＋P-18＋P-23。UB-8 決着済み）。
        /// WcMinBaseMembers と同一集合である旨を明示するための別名。
        /// </summary>
        public static Account[] SrC6Members => WcMinBaseMembers;
    }
}
