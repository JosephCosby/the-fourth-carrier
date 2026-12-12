using System;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    public static class EconomyLedger
    {
        /// <summary>写像表（42 §7.6・本実装の CashPaths）に無い脚を弾く。FR-703 の実行時検査。</summary>
        public static void ValidateLeg(FsCode fs, Account a)
        {
            if (!CashPaths.IsLegAllowed(fs, a))
                throw new InvalidOperationException(
                    $"写像表に無い脚: {fs} → {a}（42 §7.6。FR-702／FR-703／NFR-013）");
        }

        /// <summary>
        /// 現金 1 脚 ＋ 非現金 1 脚の標準仕訳。
        /// <paramref name="cashDelta"/> は現金の増減（正 ＝ 流入・負 ＝ 流出）。
        /// </summary>
        public static void PostCash(LedgerBuffer buf, EntityId co,
                                    Account counterLeg, Money cashDelta, FsCode fs)
        {
            ValidateLeg(fs, Account.A01_Cash);
            ValidateLeg(fs, counterLeg);
            int sec = CashPaths.Section(fs, counterLeg);
            Ledger.Ledger.Post(buf, new JournalEntry(co, Account.A01_Cash, cashDelta, fs), sec);
            Ledger.Ledger.Post(buf, new JournalEntry(co, counterLeg, -cashDelta, fs), sec);
        }

        /// <summary>非現金仕訳（減価償却・償却累計・繰延）。`fs_code = null`（40-01 §4.1）。</summary>
        public static void PostNonCash(LedgerBuffer buf, EntityId co,
                                       Account debit, Account credit, Money amount)
        {
            Ledger.Ledger.Post(buf, new JournalEntry(co, debit, amount, null), -1);
            Ledger.Ledger.Post(buf, new JournalEntry(co, credit, -amount, null), -1);
        }

        /// <summary>売主側の共通脚（A-01・A-03・A-04・P-12）。売却損益 ＝ 対価 − 簿価（FR-209）。</summary>
        private static void PostSellerLegs(LedgerBuffer buf, EntityId seller,
                                           Money proceeds, Money cost, Money accumDep)
        {
            if (cost.Raw < 0 || accumDep.Raw < 0 || proceeds.Raw < 0)
                throw new ArgumentException("F4: 対価・取得原価・償却累計は非負");
            if (accumDep > cost) throw new ArgumentException("F4: 償却累計が取得原価を超える");

            Money bookValue = cost - accumDep;
            Money gain = proceeds - bookValue;                 // 正 ＝ 売却益
            const int sec = CfSectionId.Investing;             // 31 §5.3・FR-209

            ValidateLeg(FsCode.F4, Account.A01_Cash);
            ValidateLeg(FsCode.F4, Account.A03_EquipmentCost);
            ValidateLeg(FsCode.F4, Account.A04_EquipmentAccumDep);
            ValidateLeg(FsCode.F4, Account.P12_EquipmentDisposalPl);

            Ledger.Ledger.Post(buf, new JournalEntry(seller, Account.A01_Cash, proceeds, FsCode.F4), sec);
            Ledger.Ledger.Post(buf, new JournalEntry(seller, Account.A03_EquipmentCost, -cost, FsCode.F4), sec);
            // A-04 は貸方科目（借方正では負残高）。除却は同額を借方へ戻す。
            Ledger.Ledger.Post(buf, new JournalEntry(seller, Account.A04_EquipmentAccumDep, accumDep, FsCode.F4), sec);
            // P-12 売却損益（益は貸方 ＝ 借方正では負）。
            Ledger.Ledger.Post(buf, new JournalEntry(seller, Account.P12_EquipmentDisposalPl, -gain, FsCode.F4), sec);
        }

        /// <summary>
        /// **F4-a**（設備の市場売却・除却）。相手方 ＝ AI 投資家プール［確定］。
        /// プール脚 A-11 は EntityId.None に立てる（プールは会社ではない。42 §7.4 A-11 行）。
        /// 約定上限 `min(売却希望額, ω_liq · Pool_t)` の適用は呼び出し側の責務（INV-E3）。
        /// </summary>
        public static void PostAssetSaleToPool(LedgerBuffer buf, EntityId seller,
                                               Money proceeds, Money cost, Money accumDep)
        {
            PostSellerLegs(buf, seller, proceeds, cost, accumDep);
            ValidateLeg(FsCode.F4, Account.A11_AiInvestorPoolCash);
            Ledger.Ledger.Post(buf,
                new JournalEntry(EntityId.None, Account.A11_AiInvestorPoolCash, -proceeds, FsCode.F4),
                CfSectionId.Investing);
        }

        public static void PostAssetSaleToPeer(LedgerBuffer buf, EntityId seller, EntityId buyer,
                                               Money proceeds, Money cost, Money accumDep)
        {
            if (!buyer.IsValid) throw new ArgumentException("F4-b: 買い手が不在（AT-14 の不成立分岐であり記帳しない）");
            if (buyer == seller) throw new ArgumentException("F4-b: 売主と買主が同一");

            PostSellerLegs(buf, seller, proceeds, cost, accumDep);
            const int sec = CfSectionId.Investing;
            Ledger.Ledger.Post(buf, new JournalEntry(buyer, Account.A01_Cash, -proceeds, FsCode.F4), sec);
            Ledger.Ledger.Post(buf, new JournalEntry(buyer, Account.A03_EquipmentCost, proceeds, FsCode.F4), sec);
        }
    }
}
