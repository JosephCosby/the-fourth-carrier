using System;
using Carrier.Core.Commands;
using Carrier.Core.Model;
using MarketNs = Carrier.Core.Market;

namespace Carrier.Core.Law
{
    /// <summary>重要規制裁定の結果（`docs/core/politics-law.md` §4.2.3 の 4 値）。</summary>
    public enum RulingOutcome { Dismissed = 0, CorrectionOrder = 1, Fine = 2, ObligationTierRaised = 3 }

    public enum MergerOutcome { Approved = 0, ConditionalApproval = 1, Denied = 2 }

    public enum MergerZone { SafeHarbor = 0, Scrutiny = 1, HardBlock = 2 }

    public abstract record LawEvent : GameEvent
    {
        // ── §7 免許 ──────────────────────────────────────────────────────────

        public sealed record LicenseGranted(EntityId LicenseId, EntityId Holder, int Band, int Gen,
                                            TickIndex Expiry, int Tier,
                                            Money VPubFrozen, TickIndex GrantedTick) : LawEvent;

        /// <summary>`40-03` §4.3。生涯フラグ `ever_held_license` の立ち上げ（I-7f 単調・CHK-18）。</summary>
        public sealed record CompanyFlagSet(EntityId Company, bool EverHeldLicense) : LawEvent;

        public sealed record LicenseTransferred(EntityId LicenseId, EntityId NewHolder) : LawEvent;
        public sealed record LicenseRenewed(EntityId LicenseId, TickIndex Expiry, int Tier, int RenewalCount) : LawEvent;
        public sealed record LicenseRenewalDenied(EntityId LicenseId, int Reason) : LawEvent;

        public sealed record LicenseExpired(EntityId LicenseId, int Reason) : LawEvent;
        public sealed record LicenseAnnualFeeCharged(EntityId LicenseId, Money Amount) : LawEvent;
        public sealed record LicenseSurrendered(EntityId LicenseId) : LawEvent;
        public sealed record LicenseRevoked(EntityId LicenseId) : LawEvent;
        public sealed record LotReturnedToRegulator(int Band, int Gen) : LawEvent;
        public sealed record MilestoneMet(EntityId LicenseId, int Index) : LawEvent;
        public sealed record MilestoneMissed(EntityId LicenseId, int Index) : LawEvent;

        // ── §4 規制 ──────────────────────────────────────────────────────────
        public sealed record UsoDesignated(int Market) : LawEvent;
        public sealed record UsoBreach(EntityId Company, int Market) : LawEvent;
        public sealed record AccessObligationChanged(EntityId Obligor, bool Active) : LawEvent;
        public sealed record QualityTransfer(EntityId Obligor, long EtaEffBp) : LawEvent;
        public sealed record OpexMultiplier(EntityId Obligor, long MultiplierBp) : LawEvent;
        public sealed record CorrectionOrder(EntityId LicenseId, int GraceTicks) : LawEvent;
        public sealed record FineImposed(EntityId Company, EntityId LicenseId, Money Amount, int Step) : LawEvent;
        public sealed record DeploymentHalted(EntityId LicenseId, int CureTicks) : LawEvent;
        public sealed record SanctionStepAdvanced(EntityId LicenseId, int NewStep) : LawEvent;
        /// <summary>
        /// **プレイヤー限定の制裁進行**。`SanctionStepAdvanced`は
        /// `LawModule.cs`の全免許ループ（自社・AI競合問わず）から発行されるため、
        /// 演出トリガ等プレイヤー限定の消費者には誤発火する（AI競合の免許制裁でも発行されうる）。
        /// 本事象は`SanctionLadder.Step`内・`SanctionStepAdvanced`と同じ発行箇所で、
        /// プレイヤー保有免許（`lic.Holder == Antitrust.PlayerId(s)`）に限定して並行発行する。
        /// **既存`SanctionStepAdvanced`は変更しない**（他の消費先の意味を保つため。§9 で安全性確認済み）。
        /// </summary>
        public sealed record PlayerSanctionStepAdvanced(EntityId LicenseId, int NewStep) : LawEvent;
        public sealed record SanctionStepRegressed(EntityId LicenseId, int NewStep) : LawEvent;
        public sealed record ViolationRecorded(EntityId LicenseId, int TotalViolations) : LawEvent;
        public sealed record ScandalRaised(long DeltaPpm) : LawEvent;
        public sealed record RulingOpened(TickIndex SlotTick, TickIndex ResolveAt, RulingKind Kind) : LawEvent;
        public sealed record RulingResolved(EntityId CaseId, RulingOutcome Outcome) : LawEvent;
        public sealed record ObligationTierRaised(EntityId LicenseId, int NewTier) : LawEvent;
        /// <summary>是正命令の期限に、命じた理由が直っていた（課徴金は科さない。regulation.md §4.2.3「是正命令の帰結」）。</summary>
        public sealed record RulingCorrectionCured(EntityId CaseId, EntityId LicenseId) : LawEvent;

        // ── §6 独禁 ──────────────────────────────────────────────────────────
        public sealed record MergerFiled(EntityId Acquirer, EntityId Target, TickIndex ResolveAt, MergerZone Zone) : LawEvent;
        public sealed record MergerResolved(EntityId Acquirer, EntityId Target, MergerOutcome Outcome) : LawEvent;
        public sealed record RemedyOrdered(EntityId Acquirer, EntityId Target, int MarketCount, int LicenseSurrenders) : LawEvent;
        public sealed record RemedyAssetsFrozen(EntityId Acquirer, TickIndex Until, TickIndex ValuationTick) : LawEvent;
        public sealed record RemedyTranche(EntityId Seller, EntityId Buyer, int Market, Money Consideration, int Index) : LawEvent;
        /// <summary>AT-14。譲渡先が存在せず M&amp;A 全体が不成立（不許可と同じ帰結）。</summary>
        public sealed record RemedyInfeasible(EntityId Acquirer, EntityId Target, int Market) : LawEvent;

        public sealed record MergerSettled(EntityId Acquirer, EntityId Target,
                                           Money Consideration, Money Goodwill, Money NegativeGoodwill,
                                           Money RetainedEarningsWrittenOff) : LawEvent;
        public sealed record MergerSettlementRejected(EntityId Acquirer, EntityId Target,
                                                       MarketNs.MergerSettleRejection Reason) : LawEvent;
        public sealed record MergerWithdrawn(EntityId Acquirer, EntityId Target) : LawEvent;
    }
}
