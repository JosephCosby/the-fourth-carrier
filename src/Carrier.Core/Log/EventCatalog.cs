using System;
using Carrier.Core.Campaign;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.Politics;

namespace Carrier.Core.Log
{
    /// <summary>
    /// 事象の分類（`#121 event_log` の投影が使う）。**業界／政治／市場の3値のみ**——
    /// 「自社」は型でなく<b>行の属性</b>である（`LicenseGranted` は自社にも AI にも出る）。
    /// 投影で `A0 == 0`（自社スロット）なら自社系統に振る（`Concentration` の会社スロット規約。
    /// `WorldState.CreateMinimal` はプレイヤーをスロット 0 に割り当てる）。
    /// </summary>
    public enum EventCategory { Industry = 0, Politics = 1, Market = 2 }

    /// <summary>
    /// 1 件の事象種別。**素の `readonly struct`**（`CausalGraph.PublicFunction` と同型 ——
    /// `record struct` は C9（`string.GetHashCode`）を踏むため禁止。`Entities.LogEntry` の doc 参照）。
    /// </summary>
    public readonly struct EventKind
    {
        public readonly int Id;
        /// <summary>Loc キー。`"ev." + 型の単純名`（`"ev." + e.GetType().Name`
        /// と同一の値。**一意ではない** —— `ScandalRaised` が 2 型（`LawEvent`／`Politics` 直下）で
        /// 同じ `NameKey` を共有する。UI 投影は元々この畳み込みを前提に動いている。</summary>
        public readonly string NameKey;
        /// <summary>**一意な識別子**（凍結テストが使う）。入れ子型は `"親.子"`、直下型は `"型名"` のみ。</summary>
        public readonly string TypeName;
        public readonly EventCategory Category;
        /// <summary>`#121 event_log` へ記録する型か（`EventCatalog.Encode` が対応する `case` を持つか）。</summary>
        public readonly bool Recorded;

        public EventKind(int id, string nameKey, string typeName, EventCategory category, bool recorded)
        {
            Id = id; NameKey = nameKey; TypeName = typeName; Category = category; Recorded = recorded;
        }
    }

    public static class EventCatalog
    {
        public static readonly EventKind[] Kinds = BuildKinds();

        private static EventKind[] BuildKinds() => new[]
        {
            // ── Law.LawEvent（37）─────────────────────────────────────────
            new EventKind(1, "ev.LicenseGranted", "LawEvent.LicenseGranted", EventCategory.Industry, true),
            new EventKind(2, "ev.CompanyFlagSet", "LawEvent.CompanyFlagSet", EventCategory.Industry, false),
            new EventKind(3, "ev.LicenseTransferred", "LawEvent.LicenseTransferred", EventCategory.Industry, true),
            new EventKind(4, "ev.LicenseRenewed", "LawEvent.LicenseRenewed", EventCategory.Industry, true),
            new EventKind(5, "ev.LicenseRenewalDenied", "LawEvent.LicenseRenewalDenied", EventCategory.Industry, true),
            new EventKind(6, "ev.LicenseExpired", "LawEvent.LicenseExpired", EventCategory.Industry, true),
            new EventKind(7, "ev.LicenseAnnualFeeCharged", "LawEvent.LicenseAnnualFeeCharged", EventCategory.Industry, false),
            new EventKind(8, "ev.LicenseSurrendered", "LawEvent.LicenseSurrendered", EventCategory.Industry, true),
            new EventKind(9, "ev.LicenseRevoked", "LawEvent.LicenseRevoked", EventCategory.Industry, true),
            new EventKind(10, "ev.LotReturnedToRegulator", "LawEvent.LotReturnedToRegulator", EventCategory.Industry, false),
            new EventKind(11, "ev.MilestoneMet", "LawEvent.MilestoneMet", EventCategory.Industry, true),
            new EventKind(12, "ev.MilestoneMissed", "LawEvent.MilestoneMissed", EventCategory.Industry, true),
            new EventKind(13, "ev.UsoDesignated", "LawEvent.UsoDesignated", EventCategory.Industry, false),
            new EventKind(14, "ev.UsoBreach", "LawEvent.UsoBreach", EventCategory.Industry, false),
            new EventKind(15, "ev.AccessObligationChanged", "LawEvent.AccessObligationChanged", EventCategory.Industry, true),
            new EventKind(16, "ev.QualityTransfer", "LawEvent.QualityTransfer", EventCategory.Industry, false),
            new EventKind(17, "ev.OpexMultiplier", "LawEvent.OpexMultiplier", EventCategory.Industry, false),
            new EventKind(18, "ev.CorrectionOrder", "LawEvent.CorrectionOrder", EventCategory.Industry, true),
            new EventKind(19, "ev.FineImposed", "LawEvent.FineImposed", EventCategory.Industry, true),
            new EventKind(20, "ev.DeploymentHalted", "LawEvent.DeploymentHalted", EventCategory.Industry, true),
            new EventKind(21, "ev.SanctionStepAdvanced", "LawEvent.SanctionStepAdvanced", EventCategory.Industry, true),
            new EventKind(22, "ev.PlayerSanctionStepAdvanced", "LawEvent.PlayerSanctionStepAdvanced", EventCategory.Industry, true),
            new EventKind(23, "ev.SanctionStepRegressed", "LawEvent.SanctionStepRegressed", EventCategory.Industry, true),
            new EventKind(24, "ev.ViolationRecorded", "LawEvent.ViolationRecorded", EventCategory.Industry, true),
            // `ScandalRaised` は 2 型ある（`LawEvents.cs:82` の `long DeltaPpm` とここの `Fx NewScandal`）。
            // `RecordEvents` は `GetType().Name` で同じ `"ev.ScandalRaised"` に畳むが、`Id`／`TypeName` は別。
            new EventKind(25, "ev.ScandalRaised", "LawEvent.ScandalRaised", EventCategory.Politics, true),
            new EventKind(26, "ev.RulingOpened", "LawEvent.RulingOpened", EventCategory.Politics, true),
            new EventKind(27, "ev.RulingResolved", "LawEvent.RulingResolved", EventCategory.Politics, true),
            new EventKind(28, "ev.ObligationTierRaised", "LawEvent.ObligationTierRaised", EventCategory.Industry, true),
            new EventKind(29, "ev.MergerFiled", "LawEvent.MergerFiled", EventCategory.Industry, true),
            new EventKind(30, "ev.MergerResolved", "LawEvent.MergerResolved", EventCategory.Industry, true),
            new EventKind(31, "ev.RemedyOrdered", "LawEvent.RemedyOrdered", EventCategory.Industry, true),
            new EventKind(32, "ev.RemedyAssetsFrozen", "LawEvent.RemedyAssetsFrozen", EventCategory.Industry, false),
            new EventKind(33, "ev.RemedyTranche", "LawEvent.RemedyTranche", EventCategory.Industry, false),
            new EventKind(34, "ev.RemedyInfeasible", "LawEvent.RemedyInfeasible", EventCategory.Industry, false),
            new EventKind(35, "ev.MergerSettled", "LawEvent.MergerSettled", EventCategory.Industry, true),
            new EventKind(36, "ev.MergerSettlementRejected", "LawEvent.MergerSettlementRejected", EventCategory.Industry, false),
            new EventKind(37, "ev.MergerWithdrawn", "LawEvent.MergerWithdrawn", EventCategory.Industry, true),

            // ── Politics.AuctionEvent（12）────────────────────────────────
            new EventKind(38, "ev.AuctionAnnounced", "AuctionEvent.AuctionAnnounced", EventCategory.Industry, true),
            new EventKind(39, "ev.BidderRosterEntry", "AuctionEvent.BidderRosterEntry", EventCategory.Industry, false),
            new EventKind(40, "ev.SoleBidderRepricing", "AuctionEvent.SoleBidderRepricing", EventCategory.Industry, false),
            new EventKind(41, "ev.BidAccepted", "AuctionEvent.BidAccepted", EventCategory.Industry, false),
            new EventKind(42, "ev.AuctionResult", "AuctionEvent.AuctionResult", EventCategory.Industry, true),
            new EventKind(43, "ev.AuctionUnsold", "AuctionEvent.AuctionUnsold", EventCategory.Industry, true),
            new EventKind(44, "ev.CapBoundDiagnostic", "AuctionEvent.CapBoundDiagnostic", EventCategory.Industry, false),
            new EventKind(45, "ev.LotReturnedToRegulator", "AuctionEvent.LotReturnedToRegulator", EventCategory.Industry, false),
            new EventKind(46, "ev.BidderSuspended", "AuctionEvent.BidderSuspended", EventCategory.Industry, true),
            new EventKind(47, "ev.CapexOrderPlaced", "AuctionEvent.CapexOrderPlaced", EventCategory.Industry, true),
            new EventKind(48, "ev.ExtraordinaryAuctionNoticed", "AuctionEvent.ExtraordinaryAuctionNoticed", EventCategory.Industry, true),
            new EventKind(49, "ev.EntrantAdmitted", "AuctionEvent.EntrantAdmitted", EventCategory.Industry, true),

            // ── Politics（PoliticsEvents.cs。直下 11）────────────────────────
            new EventKind(50, "ev.OpinionUpdated", "OpinionUpdated", EventCategory.Politics, false),
            new EventKind(51, "ev.PollPublished", "PollPublished", EventCategory.Politics, false),
            new EventKind(52, "ev.RegimeChanged", "RegimeChanged", EventCategory.Politics, true),
            new EventKind(53, "ev.RegimeRetained", "RegimeRetained", EventCategory.Politics, true),
            new EventKind(54, "ev.LobbyCampaignStarted", "LobbyCampaignStarted", EventCategory.Politics, true),
            new EventKind(55, "ev.LobbyCampaignCancelled", "LobbyCampaignCancelled", EventCategory.Politics, true),
            new EventKind(56, "ev.LobbyCampaignDiscardedUncalibrated", "LobbyCampaignDiscardedUncalibrated", EventCategory.Politics, false),
            new EventKind(57, "ev.LobbySignalDisclosed", "LobbySignalDisclosed", EventCategory.Politics, false),
            new EventKind(58, "ev.LobbyExposed", "LobbyExposed", EventCategory.Politics, true),
            new EventKind(59, "ev.ComplianceFlagged", "ComplianceFlagged", EventCategory.Politics, true),
            new EventKind(60, "ev.ScandalRaised", "ScandalRaised", EventCategory.Politics, true),

            // ── Campaign（CampaignEvents.cs。3）───────────────────────────
            new EventKind(61, "ev.CampaignAchieved", "CampaignAchieved", EventCategory.Market, true),
            new EventKind(62, "ev.StageAdvancedToGrowth", "StageAdvancedToGrowth", EventCategory.Market, true),
            new EventKind(63, "ev.StageAdvancedToNational", "StageAdvancedToNational", EventCategory.Market, true),

            // ── MinorEvents（MinorEventEvents.cs。4）─────────────────────────
            new EventKind(64, "ev.MinorEventRaised", "MinorEventRaised", EventCategory.Industry, false),
            new EventKind(65, "ev.MinorEventDeferred", "MinorEventDeferred", EventCategory.Industry, false),
            new EventKind(66, "ev.MinorEventResolved", "MinorEventResolved", EventCategory.Industry, false),
            new EventKind(67, "ev.MinorEventEscalated", "MinorEventEscalated", EventCategory.Industry, false),

            // ── Economy（EquipmentGenerationEvents.cs。2）───────────────────
            new EventKind(68, "ev.EquipmentGenerationAdvanced", "EquipmentGenerationAdvanced", EventCategory.Industry, true),
            new EventKind(69, "ev.EquipmentGenerationAnnounced", "EquipmentGenerationAnnounced", EventCategory.Industry, true),

            // ── Economy（LaborEvents.cs。2）─────────────────────────────────
            new EventKind(70, "ev.QualityPenalty", "QualityPenalty", EventCategory.Industry, false),
            new EventKind(71, "ev.StrikeOccurred", "StrikeOccurred", EventCategory.Industry, true),

            // ── Market（IpoWiring.cs。2）───────────────────────────────────
            new EventKind(72, "ev.IpoApplicationExpired", "IpoApplicationExpired", EventCategory.Market, true),
            new EventKind(73, "ev.IpoListed", "IpoListed", EventCategory.Market, true),

            new EventKind(74, "ev.AiDividendDeclared", "AiDividendDeclared", EventCategory.Industry, false),

            // ── Economy（AiPricing.cs。1）───────────────────────────────────
            new EventKind(75, "ev.AiPriceAdjusted", "AiPriceAdjusted", EventCategory.Industry, false),

            new EventKind(76, "ev.AiEquipmentInvestmentOrdered", "AiEquipmentInvestmentOrdered", EventCategory.Industry, false),

            // ── Commands.GameEvent（直下入れ子。3）───────────────────────────
            new EventKind(77, "ev.TickAdvanced", "GameEvent.TickAdvanced", EventCategory.Industry, false),
            new EventKind(78, "ev.CommandRejected", "GameEvent.CommandRejected", EventCategory.Industry, false),
            new EventKind(79, "ev.CapexPlaced", "GameEvent.CapexPlaced", EventCategory.Industry, false),

            // ── Law（是正命令の帰結。k94）────────────────────────────────────
            new EventKind(80, "ev.RulingCorrectionCured", "LawEvent.RulingCorrectionCured", EventCategory.Politics, true),
        };

        /// <summary>免許 ID → 保有者の会社スロット。見つからなければ `-1`（同一ティック内で当該免許が失効・剥奪・返上され `Holder` が `EntityId.None` に
        /// 書き換わった<u>後</u>だと解決できない——`LicenseExpired`／`LicenseRevoked`／
        /// `LicenseSurrendered` はそのため常に `-1` になる。既知の限界であるベストエフォート）。</summary>
        private static int CoOfLicense(WorldState s, EntityId licenseId)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
                if (s.Licenses[i].Id == licenseId) return Concentration.SlotOf(s, s.Licenses[i].Holder);
            return -1;
        }

        /// <summary>プレイヤーの会社スロット。`WorldState.CreateMinimal` の割当規約（スロット 0）に
        /// 従う定数——`Politics.AuctionValuation.PlayerSlot` と同じ値の重複（`Model` から
        /// `Politics` を参照しないための重複。規則の重複ではない。`#102 gdpi` の
        /// `Gdpi0Ppm` 二重定義と同型の理由）。</summary>
        private const int PlayerSlot = 0;

        /// <summary>
        /// **型パターン `switch`。リフレクション禁止**（`Core/Log/EventCatalog.cs` クラス doc 参照）。
        /// `Recorded == false` の型（ホワイトリスト外）は `false` を返し `entry` は既定値
        /// （`Kind = 0` の番兵）のまま——呼び手（`Tick.cs`）はこれを「書かない」判断に使う。
        /// **`entry.Tick` はここでは設定しない**（クラス doc の非開示規律参照）。
        /// </summary>
        public static bool Encode(WorldState s, GameEvent e, out LogEntry entry)
        {
            entry = default;
            switch (e)
            {
                // ── Law（免許・制裁・独禁）────────────────────────────────
                case LawEvent.LicenseGranted x:
                    entry = new LogEntry { Kind = 1, A0 = Concentration.SlotOf(s, x.Holder), A1 = x.Band, V = x.VPubFrozen.Raw };
                    return true;
                case LawEvent.LicenseTransferred x:
                    entry = new LogEntry { Kind = 3, A0 = Concentration.SlotOf(s, x.NewHolder), A1 = 0, V = 0 };
                    return true;
                case LawEvent.LicenseRenewed x:
                    entry = new LogEntry { Kind = 4, A0 = CoOfLicense(s, x.LicenseId), A1 = x.Tier, V = 0 };
                    return true;
                case LawEvent.LicenseRenewalDenied x:
                    entry = new LogEntry { Kind = 5, A0 = CoOfLicense(s, x.LicenseId), A1 = x.Reason, V = 0 };
                    return true;
                case LawEvent.LicenseExpired x:
                    entry = new LogEntry { Kind = 6, A0 = CoOfLicense(s, x.LicenseId), A1 = x.Reason, V = 0 };
                    return true;
                case LawEvent.LicenseSurrendered x:
                    entry = new LogEntry { Kind = 8, A0 = CoOfLicense(s, x.LicenseId), A1 = 0, V = 0 };
                    return true;
                case LawEvent.LicenseRevoked x:
                    entry = new LogEntry { Kind = 9, A0 = CoOfLicense(s, x.LicenseId), A1 = 0, V = 0 };
                    return true;
                case LawEvent.MilestoneMet x:
                    entry = new LogEntry { Kind = 11, A0 = CoOfLicense(s, x.LicenseId), A1 = x.Index, V = 0 };
                    return true;
                case LawEvent.MilestoneMissed x:
                    entry = new LogEntry { Kind = 12, A0 = CoOfLicense(s, x.LicenseId), A1 = x.Index, V = 0 };
                    return true;
                case LawEvent.AccessObligationChanged x:
                    entry = new LogEntry { Kind = 15, A0 = Concentration.SlotOf(s, x.Obligor), A1 = x.Active ? 1 : 0, V = 0 };
                    return true;
                case LawEvent.CorrectionOrder x:
                    entry = new LogEntry { Kind = 18, A0 = CoOfLicense(s, x.LicenseId), A1 = x.GraceTicks, V = 0 };
                    return true;
                case LawEvent.FineImposed x:
                    entry = new LogEntry { Kind = 19, A0 = Concentration.SlotOf(s, x.Company), A1 = x.Step, V = 0 };
                    return true;
                case LawEvent.DeploymentHalted x:
                    entry = new LogEntry { Kind = 20, A0 = CoOfLicense(s, x.LicenseId), A1 = x.CureTicks, V = 0 };
                    return true;
                case LawEvent.SanctionStepAdvanced x:
                    entry = new LogEntry { Kind = 21, A0 = CoOfLicense(s, x.LicenseId), A1 = x.NewStep, V = 0 };
                    return true;
                case LawEvent.PlayerSanctionStepAdvanced x:
                    entry = new LogEntry { Kind = 22, A0 = CoOfLicense(s, x.LicenseId), A1 = x.NewStep, V = 0 };
                    return true;
                case LawEvent.SanctionStepRegressed x:
                    entry = new LogEntry { Kind = 23, A0 = CoOfLicense(s, x.LicenseId), A1 = x.NewStep, V = 0 };
                    return true;
                case LawEvent.ViolationRecorded x:
                    entry = new LogEntry { Kind = 24, A0 = CoOfLicense(s, x.LicenseId), A1 = 0, V = x.TotalViolations };
                    return true;
                case LawEvent.ScandalRaised x:
                    entry = new LogEntry { Kind = 25, A0 = -1, A1 = 0, V = x.DeltaPpm };
                    return true;
                case LawEvent.RulingOpened x:
                    entry = new LogEntry { Kind = 26, A0 = -1, A1 = (int)x.Kind, V = 0 };
                    return true;
                case LawEvent.RulingResolved x:
                    entry = new LogEntry { Kind = 27, A0 = -1, A1 = (int)x.Outcome, V = 0 };
                    return true;
                case LawEvent.ObligationTierRaised x:
                    entry = new LogEntry { Kind = 28, A0 = CoOfLicense(s, x.LicenseId), A1 = x.NewTier, V = 0 };
                    return true;
                case LawEvent.RulingCorrectionCured x:
                    entry = new LogEntry { Kind = 80, A0 = CoOfLicense(s, x.LicenseId), A1 = 0, V = 0 };
                    return true;
                case LawEvent.MergerFiled x:
                    entry = new LogEntry { Kind = 29, A0 = Concentration.SlotOf(s, x.Acquirer), A1 = (int)x.Zone, V = 0 };
                    return true;
                case LawEvent.MergerResolved x:
                    entry = new LogEntry { Kind = 30, A0 = Concentration.SlotOf(s, x.Acquirer), A1 = (int)x.Outcome, V = 0 };
                    return true;
                case LawEvent.RemedyOrdered x:
                    entry = new LogEntry { Kind = 31, A0 = Concentration.SlotOf(s, x.Acquirer), A1 = x.MarketCount, V = x.LicenseSurrenders };
                    return true;
                case LawEvent.MergerSettled x:
                    entry = new LogEntry { Kind = 35, A0 = Concentration.SlotOf(s, x.Acquirer), A1 = 0, V = x.Consideration.Raw };
                    return true;
                case LawEvent.MergerWithdrawn x:
                    entry = new LogEntry { Kind = 37, A0 = Concentration.SlotOf(s, x.Acquirer), A1 = 0, V = 0 };
                    return true;

                // ── Politics.AuctionEvent（オークション・免許入札）───────────
                case AuctionEvent.AuctionAnnounced x:
                    entry = new LogEntry { Kind = 38, A0 = -1, A1 = x.Band, V = x.ReserveOpen.Raw };
                    return true;
                case AuctionEvent.AuctionResult x:
                    entry = new LogEntry { Kind = 42, A0 = Concentration.SlotOf(s, x.Company), A1 = x.Band, V = x.ClearingPrice.Raw };
                    return true;
                case AuctionEvent.AuctionUnsold x:
                    entry = new LogEntry { Kind = 43, A0 = -1, A1 = x.Band, V = x.CarriedLots };
                    return true;
                case AuctionEvent.BidderSuspended x:
                    entry = new LogEntry { Kind = 46, A0 = Concentration.SlotOf(s, x.Company), A1 = 0, V = x.Until.Value };
                    return true;
                case AuctionEvent.CapexOrderPlaced x:
                    entry = new LogEntry { Kind = 47, A0 = Concentration.SlotOf(s, x.Company), A1 = x.Market, V = 0 };
                    return true;
                case AuctionEvent.ExtraordinaryAuctionNoticed x:
                    entry = new LogEntry { Kind = 48, A0 = -1, A1 = x.Band, V = x.SettleTick.Value };
                    return true;
                case AuctionEvent.EntrantAdmitted x:
                    entry = new LogEntry { Kind = 49, A0 = Concentration.SlotOf(s, x.Company), A1 = x.Band, V = x.InitialCapital.Raw };
                    return true;

                // ── Politics（政治・世論・選挙・ロビイング）─────────────────
                case RegimeChanged x:
                    entry = new LogEntry { Kind = 52, A0 = -1, A1 = (int)x.To, V = 0 };
                    return true;
                case RegimeRetained x:
                    entry = new LogEntry { Kind = 53, A0 = -1, A1 = (int)x.Regime, V = 0 };
                    return true;
                case LobbyCampaignStarted x:
                    // `LobbyCampaign` は `Company` フィールドを持たない——`FileLobbyCampaign` は
                    // `ICommand` 経由（T1）でしか発行されず AI はコマンドキューを使わないため、
                    // 存在するロビイングキャンペーンは構造上常にプレイヤー起票（クラス doc 参照）。
                    entry = new LogEntry { Kind = 54, A0 = PlayerSlot, A1 = x.SubjectKind, V = x.Budget.Raw };
                    return true;
                case LobbyCampaignCancelled x:
                    entry = new LogEntry { Kind = 55, A0 = PlayerSlot, A1 = 0, V = x.SpentSoFar.Raw };
                    return true;
                case LobbyExposed x:
                    entry = new LogEntry { Kind = 58, A0 = PlayerSlot, A1 = 0, V = x.Fine.Raw };
                    return true;
                case ComplianceFlagged x:
                    entry = new LogEntry { Kind = 59, A0 = -1, A1 = 0, V = x.Until.Value };
                    return true;
                case ScandalRaised x:
                    entry = new LogEntry { Kind = 60, A0 = -1, A1 = 0, V = x.NewScandal.Raw };
                    return true;

                // ── Campaign（FR-113・段階進行）─────────────────────────────
                case CampaignAchieved:
                    entry = new LogEntry { Kind = 61, A0 = PlayerSlot, A1 = 0, V = 0 };
                    return true;
                case StageAdvancedToGrowth:
                    entry = new LogEntry { Kind = 62, A0 = PlayerSlot, A1 = 0, V = 0 };
                    return true;
                case StageAdvancedToNational:
                    entry = new LogEntry { Kind = 63, A0 = PlayerSlot, A1 = 0, V = 0 };
                    return true;

                // ── Economy（設備世代・労働・AI 観測可能性フック）────────────
                case EquipmentGenerationAdvanced x:
                    entry = new LogEntry { Kind = 68, A0 = -1, A1 = x.NewGen, V = 0 };
                    return true;
                case EquipmentGenerationAnnounced x:
                    entry = new LogEntry { Kind = 69, A0 = -1, A1 = x.Gen, V = 0 };
                    return true;
                case StrikeOccurred:
                    // `LaborModel.Step` は「終始 player のみを扱う」（`Tick.cs:1406-1407`）ため
                    // 構造上常にプレイヤー（クラス doc 参照）。
                    entry = new LogEntry { Kind = 71, A0 = PlayerSlot, A1 = 0, V = 0 };
                    return true;

                // ── Market（IPO）───────────────────────────────────────────
                case Carrier.Core.Market.IpoApplicationExpired x:
                    entry = new LogEntry { Kind = 72, A0 = Concentration.SlotOf(s, x.Company), A1 = 0, V = 0 };
                    return true;
                case Carrier.Core.Market.IpoListed x:
                    entry = new LogEntry { Kind = 73, A0 = Concentration.SlotOf(s, x.Company), A1 = 0, V = x.Price.Raw };
                    return true;

                default:
                    return false;
            }
        }

        public static LogEntry EncodeCommand(WorldState s, ICommand cmd)
        {
            switch (cmd.CommandId)
            {
                case 1: { var c = (PlaceCapex)cmd; return new LogEntry { Kind = 1, A0 = -1, A1 = c.Market, V = c.Amount.Raw }; }
                case 2: { var c = (SellEquipment)cmd; return new LogEntry { Kind = 2, A0 = -1, A1 = c.Market, V = c.BookValue.Raw }; }
                case 3: { var c = (SetPlanPrice)cmd; return new LogEntry { Kind = 3, A0 = -1, A1 = c.Segment, V = c.Price.Raw }; }
                case 4: { var c = (SetAdBudget)cmd; return new LogEntry { Kind = 4, A0 = -1, A1 = 0, V = c.RevenueBps }; }
                case 5:
                    // `#91` の前例（`SetWageIndex` の `Fx.Raw` を Money 枠へ流用）と同じ手口。
                    { var c = (SetWageIndex)cmd; return new LogEntry { Kind = 5, A0 = -1, A1 = 0, V = c.Index.Raw }; }
                case 6: { var c = (DeclareDividend)cmd; return new LogEntry { Kind = 6, A0 = -1, A1 = 0, V = c.Amount.Raw }; }
                case 7: { var c = (SwitchGeneration)cmd; return new LogEntry { Kind = 7, A0 = -1, A1 = 0, V = c.TargetGenMix }; }
                case 8: { var c = (DrawOrRepayLoan)cmd; return new LogEntry { Kind = 8, A0 = -1, A1 = c.IsRepay ? 1 : 0, V = c.Amount.Raw }; }
                case 9: { var c = (IssueEquity)cmd; return new LogEntry { Kind = 9, A0 = -1, A1 = 0, V = c.Shares }; }
                case 10: { var c = (BuybackShares)cmd; return new LogEntry { Kind = 10, A0 = -1, A1 = 0, V = c.Shares }; }
                case 11:
                    { var c = (TradeAiShares)cmd; return new LogEntry { Kind = 11, A0 = Concentration.SlotOf(s, c.Issuer), A1 = c.IsBuy ? 1 : 0, V = c.Shares }; }
                case 12: { var c = (TradeGovBond)cmd; return new LogEntry { Kind = 12, A0 = -1, A1 = c.IsBuy ? 1 : 0, V = c.Amount.Raw }; }
                case 13: { var c = (ProposeAuthorizedCapital)cmd; return new LogEntry { Kind = 13, A0 = -1, A1 = 0, V = c.Shares }; }
                case 14: return new LogEntry { Kind = 14, A0 = -1, A1 = 0, V = 0 };   // RegisterForAuction（フィールド未使用）
                case 15: { var c = (SetBidCap)cmd; return new LogEntry { Kind = 15, A0 = -1, A1 = 0, V = c.Cap.Raw }; }
                case 16: { var c = (SubmitBid)cmd; return new LogEntry { Kind = 16, A0 = -1, A1 = 0, V = c.Bid.Raw }; }
                case 17:
                    { var c = (ApplyMergerReview)cmd; return new LogEntry { Kind = 17, A0 = Concentration.SlotOf(s, c.Target), A1 = 0, V = 0 }; }
                case 18: { var c = (AcceptRemedyOrWithdraw)cmd; return new LogEntry { Kind = 18, A0 = -1, A1 = c.IsWithdraw ? 1 : 0, V = 0 }; }
                case 19: return new LogEntry { Kind = 19, A0 = -1, A1 = 0, V = 0 };   // StartComplianceAction（フィールド未使用）
                case 20: { var c = (FileLobbyCampaign)cmd; return new LogEntry { Kind = 20, A0 = -1, A1 = c.SubjectKind, V = c.Budget.Raw }; }
                case 21: return new LogEntry { Kind = 21, A0 = -1, A1 = 0, V = 0 };   // CancelLobbyCampaign（フィールド未使用）
                case 22: return new LogEntry { Kind = 22, A0 = -1, A1 = 0, V = 0 };   // ApplyLicenseRenewal（フィールド未使用）
                case 23: { var c = (RespondToMinorEvent)cmd; return new LogEntry { Kind = 23, A0 = -1, A1 = c.Choice, V = 0 }; }
                case 24: { var c = (SetDelegation)cmd; return new LogEntry { Kind = 24, A0 = -1, A1 = c.Index, V = c.Param.Raw }; }
                case 25: { var c = (ExecuteIpo)cmd; return new LogEntry { Kind = 25, A0 = -1, A1 = 0, V = c.PublicShares }; }
                case 27: { var c = (RespondToUsoDesignation)cmd; return new LogEntry { Kind = 27, A0 = -1, A1 = c.Market, V = 0 }; }
                case 29: { var c = (PayOrganizationCost)cmd; return new LogEntry { Kind = 29, A0 = -1, A1 = 0, V = c.Amount.Raw }; }
                case 30: { var c = (PostMisconductRevenue)cmd; return new LogEntry { Kind = 30, A0 = -1, A1 = 0, V = c.Amount.Raw }; }
                case 31: { var c = (PayMisconductPenalty)cmd; return new LogEntry { Kind = 31, A0 = -1, A1 = 0, V = c.Amount.Raw }; }
                case 32: { var c = (PostMisconductSaving)cmd; return new LogEntry { Kind = 32, A0 = -1, A1 = 0, V = c.Amount.Raw }; }
                default:
                    // `26 AdvanceTick`・`28 SaveOrLoadGame` は呼び手が渡さない契約（クラス doc 参照）。
                    // 到達したら契約違反であり黙って握りつぶさない。
                    throw new InvalidOperationException(
                        "EncodeCommand: 行動列に含まれないはずのコマンド #" + cmd.CommandId);
            }
        }

        /// <summary>`LogEntry.V`の単位。<see cref="VUnitOf"/>／<see cref="CommandVUnitOf"/>参照。</summary>
        public enum VUnit { None, Money, Fx, Ppm, Bp, Tick, Count }

        /// <summary>`Kind`（`EventKind.Id`）別の`V`単位。**`Encode`の各`case`から機械的に転記**
        /// （`Recorded==true`の型のみ・`Excluded`は`Encode`に`case`が無いため対象外）。新しい
        /// `Recorded`型を追加したら本表にも追記すること（追記を忘れても`Fmt.Count`フォールバックへ
        /// 落ちるだけで実害は「単位の誤読」に留まる——実害の性質は`EventCatalogTests`の閉集合検査
        /// ほど厳格ではないため凍結テストは設けない）。</summary>
        public static VUnit VUnitOf(int kindId) => kindId switch
        {
            1 => VUnit.Money,          // LicenseGranted: VPubFrozen
            24 => VUnit.Count,         // ViolationRecorded: TotalViolations
            25 => VUnit.Ppm,           // ScandalRaised(Law): DeltaPpm
            31 => VUnit.Count,         // RemedyOrdered: LicenseSurrenders
            35 => VUnit.Money,         // MergerSettled: Consideration
            38 => VUnit.Money,         // AuctionAnnounced: ReserveOpen
            42 => VUnit.Money,         // AuctionResult: ClearingPrice
            43 => VUnit.Count,         // AuctionUnsold: CarriedLots
            46 => VUnit.Tick,          // BidderSuspended: Until
            48 => VUnit.Tick,          // ExtraordinaryAuctionNoticed: SettleTick
            49 => VUnit.Money,         // EntrantAdmitted: InitialCapital
            54 => VUnit.Money,         // LobbyCampaignStarted: Budget
            55 => VUnit.Money,         // LobbyCampaignCancelled: SpentSoFar
            58 => VUnit.Money,         // LobbyExposed: Fine
            59 => VUnit.Tick,          // ComplianceFlagged: Until
            60 => VUnit.Fx,            // ScandalRaised(Politics): NewScandal
            73 => VUnit.Money,         // IpoListed: Price
            _ => VUnit.None,           // 残りは全て V=0（FR-605等の理由で非開示・未使用）
        };

        public static VUnit CommandVUnitOf(int commandId) => commandId switch
        {
            1 => VUnit.Money,          // PlaceCapex: Amount
            2 => VUnit.Money,          // SellEquipment: BookValue
            3 => VUnit.Money,          // SetPlanPrice: Price
            4 => VUnit.Bp,             // SetAdBudget: RevenueBps
            5 => VUnit.Fx,             // SetWageIndex: Index
            6 => VUnit.Money,          // DeclareDividend: Amount
            7 => VUnit.Bp,             // SwitchGeneration: TargetGenMix（bp。0〜10,000。上のdoc参照）
            8 => VUnit.Money,          // DrawOrRepayLoan: Amount
            29 => VUnit.Money,         // PayOrganizationCost: Amount
            30 => VUnit.Money,         // PostMisconductRevenue: Amount
            31 => VUnit.Money,         // PayMisconductPenalty: Amount
            32 => VUnit.Money,         // PostMisconductSaving: Amount
            9 => VUnit.Count,          // IssueEquity: Shares
            10 => VUnit.Count,         // BuybackShares: Shares
            11 => VUnit.Count,         // TradeAiShares: Shares
            12 => VUnit.Money,         // TradeGovBond: Amount
            13 => VUnit.Count,         // ProposeAuthorizedCapital: Shares
            15 => VUnit.Money,         // SetBidCap: Cap
            16 => VUnit.Money,         // SubmitBid: Bid
            20 => VUnit.Money,         // FileLobbyCampaign: Budget
            24 => VUnit.Fx,            // SetDelegation: Param
            25 => VUnit.Count,         // ExecuteIpo: PublicShares
            _ => VUnit.None,           // 14/17/18/19/21/22/23/27はフィールド未使用（V=0）
        };

        /// <summary>Kind別の`V`単位ラベルキー（`Cells[6].Note`の正本の一部。
        /// <see cref="SnapshotBuilder"/>ではなくここに置くのは`VUnitOf`と同じ理由——`Encode`の
        /// `case`追加時に書き手の視界へ入れて乖離を防ぐ）。`VUnitOf`が`Money`／`None`を返す
        /// Kindは対象外（空文字列）——**`VUnitOf`が`Money`／`None`以外を返す全Kindがここで
        /// 非空を返すこと**を`Sc16VUnitSourceTextTests`が機械検査する。</summary>
        public static string EventVLabelKeyOf(int kindId) => kindId switch
        {
            24 => "v.count",           // ViolationRecorded: TotalViolations
            25 => "v.scandaldelta",    // ScandalRaised(Law): DeltaPpm（増分。kind 60 の水準 `v.scandal` と同じ見出しに並ぶため語で弁別する）
            31 => "v.count",           // RemedyOrdered: LicenseSurrenders
            43 => "v.count",           // AuctionUnsold: CarriedLots
            46 => "v.until",
            48 => "v.until",           // ExtraordinaryAuctionNoticed: SettleTick（同上）
            59 => "v.until",           // ComplianceFlagged: Until（同上）
            60 => "v.scandal",
            _ => "",                   // MoneyまたはV未使用
        };

        /// <summary>`CommandVLabelKeyOf`版（`EventVLabelKeyOf`と同じ規律）。</summary>
        public static string CommandVLabelKeyOf(int commandId) => commandId switch
        {
            4 => "v.rate",             // SetAdBudget: RevenueBps
            5 => "v.wageindex",
            7 => "v.rate",             // SwitchGeneration: TargetGenMix
            9 => "v.shares",
            10 => "v.shares",          // BuybackShares: Shares
            11 => "v.shares",          // TradeAiShares: Shares
            13 => "v.shares",          // ProposeAuthorizedCapital: Shares
            24 => "v.policy",
            25 => "v.shares",          // ExecuteIpo: PublicShares
            _ => "",                   // MoneyまたはV未使用
        };

        /// <summary>委任項目番号（`DelegationExec.Item`。0〜5）別の`Amount`単位。</summary>
        public static VUnit DelegationVUnitOf(int item) => item switch
        {
            0 => VUnit.Money,          // PlaceCapex: Amount
            1 => VUnit.Money,          // SetPlanPrice: Price
            2 => VUnit.Bp,             // SetAdBudget: RevenueBps
            3 => VUnit.Money,          // DeclareDividend: Amount
            4 => VUnit.Money,          // TradeGovBond: Amount
            5 => VUnit.Fx,             // SetWageIndex: Index
            _ => VUnit.None,
        };

        /// <summary>`DelegationVUnitOf`版のラベルキー（`EventVLabelKeyOf`/`CommandVLabelKeyOf`と
        /// 同じ規律。`Money`／`None`は空文字列）。単位はコマンド種別で決まるため、キー自体は
        /// `CommandVLabelKeyOf(4)`/`CommandVLabelKeyOf(5)`と同じ語を項目番号から直接引く。</summary>
        public static string DelegationVLabelKeyOf(int item) => item switch
        {
            2 => "v.rate",             // SetAdBudget: RevenueBps
            5 => "v.wageindex",        // SetWageIndex: Index
            _ => "",                   // MoneyまたはV未使用
        };

        /// <summary>Kind別のA1数値ラベルキー。空文字列は「未使用、またはenum値/bool値として
        /// 別表が扱う」。**値そのものの意味（enumの各値が何を指すか等）までは訳さない**——
        /// 「ラベル＋生値」に留める（第1段の意図的な限界。将来enum家族が用意できた型は
        /// `EventA1EnumValueKeyOf`側へ移すこと）。</summary>
        public static string EventA1LabelKeyOf(int kindId) => kindId switch
        {
            1 => "a1.band",            // LicenseGranted: Band
            4 => "a1.tier",            // LicenseRenewed: Tier
            5 => "a1.reason",          // LicenseRenewalDenied: Reason
            6 => "a1.reason",          // LicenseExpired: Reason
            11 => "a1.index",          // MilestoneMet: Index
            12 => "a1.index",          // MilestoneMissed: Index
            18 => "a1.gracetick",      // CorrectionOrder: GraceTicks
            19 => "a1.step",           // FineImposed: Step
            20 => "a1.curetick",       // DeploymentHalted: CureTicks
            21 => "a1.newstep",        // SanctionStepAdvanced: NewStep
            22 => "a1.newstep",        // PlayerSanctionStepAdvanced: NewStep
            23 => "a1.newstep",        // SanctionStepRegressed: NewStep
            28 => "a1.newtier",        // ObligationTierRaised: NewTier
            31 => "a1.marketcount",    // RemedyOrdered: MarketCount
            38 => "a1.band",           // AuctionAnnounced: Band
            42 => "a1.band",           // AuctionResult: Band
            43 => "a1.band",           // AuctionUnsold: Band
            47 => "a1.market",         // CapexOrderPlaced(Auction): Market
            48 => "a1.band",           // ExtraordinaryAuctionNoticed: Band
            49 => "a1.band",           // EntrantAdmitted: Band
            54 => "a1.subjectkind",    // LobbyCampaignStarted: SubjectKind
            68 => "a1.generation",     // EquipmentGenerationAdvanced: NewGen
            69 => "a1.generation",     // EquipmentGenerationAnnounced: Gen
            // 26/27/29/30/52/53はenum値（`EventA1EnumValueKeyOf`が扱う）・15はbool
            // （`EventA1BoolLabelOf`が扱う）ため、ここでは空文字列（対象外）のまま。
            _ => "",
        };

        /// <summary>Kind別・A1値別のenum値の完全な語キー。値そのものを語に置き換える
        /// （数値は画面に出さない）——既存Loc家族（`sc14.regime.*`／`sc13.zone.*`／
        /// `mergeroutcome.*`）を再利用できる型と、本表のために新設した`a1.rulingkind.*`／
        /// `a1.rulingoutcome.*`が対象。空文字列は「対象外の値」（呼び手は`EventA1LabelKeyOf`の
        /// 「ラベル＋生値」へフォールバックする）。</summary>
        public static string EventA1EnumValueKeyOf(int kindId, long a1) => kindId switch
        {
            26 => a1 switch   // RulingOpened: Kind（`Model.RulingKind` Tariff/Access/Spectrum/Uso/Conduct）
            {
                0 => "a1.rulingkind.tariff",
                1 => "a1.rulingkind.access",
                2 => "a1.rulingkind.spectrum",
                3 => "a1.rulingkind.uso",
                4 => "a1.rulingkind.conduct",
                _ => "",
            },
            27 => a1 switch   // RulingResolved: Outcome（`LawEvents.RulingOutcome`）
            {
                0 => "a1.rulingoutcome.dismissed",
                1 => "a1.rulingoutcome.correction",
                2 => "a1.rulingoutcome.fine",
                3 => "a1.rulingoutcome.obligation",
                _ => "",
            },
            29 => a1 switch   // MergerFiled: Zone（`LawEvents.MergerZone`）
            {
                0 => "sc13.zone.safeharbor",
                1 => "sc13.zone.scrutiny",
                2 => "sc13.zone.hardblock",
                _ => "",
            },
            30 => a1 switch   // MergerResolved: Outcome（`LawEvents.MergerOutcome`）
            {
                0 => "mergeroutcome.approved",
                1 => "mergeroutcome.conditional-approval",
                2 => "mergeroutcome.denied",
                _ => "",
            },
            52 => a1 switch   // RegimeChanged: To（`Model.Regime`）
            {
                0 => "sc14.regime.lib",
                1 => "sc14.regime.soc",
                2 => "sc14.regime.ind",
                _ => "",
            },
            53 => a1 switch   // RegimeRetained: Regime（`Model.Regime`。同上）
            {
                0 => "sc14.regime.lib",
                1 => "sc14.regime.soc",
                2 => "sc14.regime.ind",
                _ => "",
            },
            _ => "",
        };

        /// <summary>Kindがenum値表（<see cref="EventA1EnumValueKeyOf"/>）の対象か
        /// （`EventHasA1`の導出専用——特定の値を問わない静的な所属判定のため、値`0`が
        /// 全対象Kindで実在の割当を持つ本表の性質を使わず独立の一覧として持つ）。</summary>
        private static bool EventA1IsEnumValueKind(int kindId) => kindId switch
        {
            26 or 27 or 29 or 30 or 52 or 53 => true,
            _ => false,
        };

        /// <summary>Kind別のA1真偽ラベルキー対（真/偽）。0/1の生値を画面に出さず語だけを示す。
        /// 既定`("", "")`は「boolでない」。</summary>
        public static (string TrueKey, string FalseKey) EventA1BoolLabelOf(int kindId) => kindId switch
        {
            15 => ("a1.access.active", "a1.access.inactive"),   // AccessObligationChanged: Active
            _ => ("", ""),
        };

        public static bool EventHasA1(int kindId)
            => EventA1LabelKeyOf(kindId).Length > 0
               || EventA1IsEnumValueKind(kindId)
               || EventA1BoolLabelOf(kindId).TrueKey.Length > 0;

        /// <summary>`CommandA1LabelKeyOf`版（`EventA1LabelKeyOf`と同じ規律。`EncodeCommand`の
        /// 各`case`から機械的に転記）。コマンドのA1にはenum値表の対象は無い（`***A1EnumValueKeyOf`
        /// に相当する表はコマンド側には存在しない）。</summary>
        public static string CommandA1LabelKeyOf(int commandId) => commandId switch
        {
            1 => "a1.market",          // PlaceCapex: Market
            2 => "a1.market",          // SellEquipment: Market
            3 => "a1.segment",         // SetPlanPrice: Segment
            20 => "a1.subjectkind",    // FileLobbyCampaign: SubjectKind
            23 => "a1.choice",         // RespondToMinorEvent: Choice
            24 => "a1.index",          // SetDelegation: Index（`CommandA1EnumValueKeyOf`が範囲内の
                                        // 値を先取りするため通常到達しない。範囲外値への安全網としてのみ残す）
            27 => "a1.market",         // RespondToUsoDesignation: Market
            // 8/11/12/18はbool（`CommandA1BoolLabelOf`が扱う）ため空文字列のまま。
            _ => "",
        };

        public static string CommandA1EnumValueKeyOf(int commandId, long a1) => commandId switch
        {
            24 => a1 switch   // SetDelegation: Index（0..5 → del.1..del.6）
            {
                0 => "del.1",
                1 => "del.2",
                2 => "del.3",
                3 => "del.4",
                4 => "del.5",
                5 => "del.6",
                _ => "",
            },
            _ => "",
        };

        internal static bool CommandA1IsEnumValueKind(int commandId) => commandId switch
        {
            24 => true,
            _ => false,
        };

        /// <summary>`CommandA1BoolLabelOf`版（`EventA1BoolLabelOf`と同じ規律）。</summary>
        public static (string TrueKey, string FalseKey) CommandA1BoolLabelOf(int commandId) => commandId switch
        {
            8 => ("a1.loan.repay", "a1.loan.draw"),          // DrawOrRepayLoan: IsRepay
            11 => ("a1.trade.buy", "a1.trade.sell"),         // TradeAiShares: IsBuy
            12 => ("a1.trade.buy", "a1.trade.sell"),         // TradeGovBond: IsBuy
            18 => ("a1.remedy.withdraw", "a1.remedy.accept"), // AcceptRemedyOrWithdraw: IsWithdraw
            _ => ("", ""),
        };

        public static bool CommandHasA1(int commandId)
            => CommandA1IsEnumValueKind(commandId)
               || CommandA1LabelKeyOf(commandId).Length > 0
               || CommandA1BoolLabelOf(commandId).TrueKey.Length > 0;
    }
}
