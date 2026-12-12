using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Governance
{
    internal static class StarterTemplates
    {
        private const int Player = 0;
        private const int PlaceCapex = GovernanceConstants.CommandIdPlaceCapex;
        private const int SetPlanPrice = GovernanceConstants.CommandIdSetPlanPrice;
        private const int SetAdBudget = GovernanceConstants.CommandIdSetAdBudget;
        private const int DrawOrRepayLoan = GovernanceConstants.CommandIdDrawOrRepayLoan;
        private const int TradeGovBond = GovernanceConstants.CommandIdTradeGovBond;
        private const int ExecuteIpo = GovernanceConstants.CommandIdExecuteIpo;

        public static bool TryBuild(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState();
            switch (candidate.Kind)
            {
                case ProposalKind.CoreRegionAcquisition:
                    return BuildCoreRegionAcquisition(state, candidate, out proposal);
                case ProposalKind.CongestionRelief:
                    return BuildCongestionRelief(state, candidate, out proposal);
                case ProposalKind.LiquidityDefense:
                    return BuildLiquidityDefense(state, candidate, out proposal);
                case ProposalKind.LowPriceService:
                case ProposalKind.ValueUpgrade:
                case ProposalKind.CompetitorCounter:
                case ProposalKind.OutOfCoverageExpansion:
                case ProposalKind.ChurnPrevention:
                    return candidate.Members == null ? BuildAlpha(state, candidate, out proposal) : BuildBundle(state, candidate, out proposal);
                case ProposalKind.CapitalRaise:
                    return BuildCapitalRaise(state, candidate, out proposal);
                case ProposalKind.RegulatoryCompliance:
                    return BuildRegulatoryCompliance(state, candidate, out proposal);
                case ProposalKind.SpectrumAcquisition:
                    return BuildSpectrumAcquisition(state, candidate, out proposal);
                case ProposalKind.CapitalIncrease:
                    return BuildCapitalIncrease(state, candidate, out proposal);
                case ProposalKind.ShareholderReturn:
                    return BuildShareholderReturn(state, candidate, out proposal);
                case ProposalKind.CostReview:
                {
                    proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = (int)candidate.Kind, ReasonTemplateId = (int)candidate.Kind };
                    long cut = CostReviewCutBp(state, out _);
                    if (cut <= 0) return false;
                    long ad = state.AdBudget[Player].Raw;
                    proposal.Actions.Add(new ProposalAction { Sequence = 0, CommandId = SetAdBudget, RateBp = (int)(ad - cut), Quantity = ad });
                    // 見込みはほかの型と同じ（机に出るのは予測器の値で、ブランドが下がる分を含む・core-proposal-generator.md の 26）
                    proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
                    return IsMechanicallyValid(state, proposal);
                }
                case ProposalKind.AdIncrease:
                {
                    proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = (int)candidate.Kind, ReasonTemplateId = (int)candidate.Kind };
                    long ad = state.AdBudget[Player].Raw;
                    long to = GovernanceMath.Min(GameConstants.AdBudgetMaxBps, ad + AdIncreaseStepBp(candidate.Need));
                    if (to <= ad) return false;
                    proposal.Actions.Add(new ProposalAction { Sequence = 0, CommandId = SetAdBudget, RateBp = (int)to, Quantity = ad });
                    proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
                    return IsMechanicallyValid(state, proposal);
                }
                case ProposalKind.LoanRepayment:
                {
                    proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = (int)candidate.Kind, ReasonTemplateId = (int)candidate.Kind };
                    long pay = RepaymentAmount(state, candidate.Need);
                    if (pay <= 0) return false;
                    proposal.Actions.Add(new ProposalAction { Sequence = 0, CommandId = DrawOrRepayLoan, Target0 = 0, Amount = new Money(pay) });
                    proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
                    return IsMechanicallyValid(state, proposal);
                }
                case ProposalKind.PriceRevision:
                {
                    proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = (int)candidate.Kind, ReasonTemplateId = (int)candidate.Kind };
                    long own = state.P[WorldState.IdxCMS(Player, candidate.RegionId, candidate.SegmentId)].Raw, comp = CompetitorMeanPrice(state, candidate.RegionId, candidate.SegmentId).Raw;
                    if (own <= 0 || comp <= own) return false;
                    AddPrice(state, proposal, candidate.RegionId, candidate.SegmentId, (int)GovernanceMath.Min(5L, GovernanceMath.Max(1L, ((comp - own) * 100 / own + 1) / 2)));
                    proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
                    return IsMechanicallyValid(state, proposal);
                }
                case ProposalKind.Hire:
                case ProposalKind.Training:
                case ProposalKind.Renewal:
                    return BuildOrganization(state, candidate, out proposal);
                case ProposalKind.Promotion:
                    return BuildPromotion(state, candidate, out proposal);
                case ProposalKind.ExternalHire:
                    return BuildExternalHire(state, candidate, out proposal);
                default:
                    return false;
            }
        }

        public static bool IsOrganization(ProposalKind kind) => kind == ProposalKind.Hire || kind == ProposalKind.Training || kind == ProposalKind.Renewal;

        public static ProposalState FromCandidate(ProposalCandidate candidate)
        {
            ProposalState proposal = new ProposalState();
            proposal.TitleTemplateId = (int)candidate.Kind;
            proposal.ReasonTemplateId = (int)candidate.Kind;
            proposal.Actions = new System.Collections.Generic.List<ProposalAction>(candidate.Actions);
            proposal.Forecast = candidate.Forecast;
            return proposal;
        }

        public static bool IsMechanicallyValid(WorldState state, ProposalState proposal)
        {
            if (proposal.Actions.Count == 0)
            {
                return false;
            }

            if (AppointBundle.IsAppointKind(proposal.Kind) && (state.Governance == null || !AppointBundle.StillValid(state.Governance, proposal.Kind, AppointBundle.SelectedId(proposal))))
            {
                return false;
            }

            for (int i = 0; i < proposal.Actions.Count; i++)
            {
                ProposalAction action = proposal.Actions[i];
                if ((action.CommandId == PlaceCapex || action.CommandId == SetPlanPrice || action.CommandId == TradeGovBond) && action.Amount.Raw <= 0)
                {
                    return false;
                }

                // 返済（28 型）は借入残高まで。現金の上限は起案のときだけ見る（承認の後は自分の予約で使える現金が減る・ringi-spec §2.5）
                if (action.CommandId == DrawOrRepayLoan && (action.Amount.Raw <= 0 || action.Amount.Raw > (proposal.Kind == ProposalKind.LoanRepayment ? state.Debt[Player] : state.Undrawn[Player]).Raw))
                {
                    return false;
                }

                if (action.CommandId == SetAdBudget && (action.RateBp < 0 || action.RateBp > GameConstants.AdBudgetMaxBps))
                {
                    return false;
                }
            }

            return !IsFullWorld(state) || IsExecutable(state, proposal);
        }

        // 免許を持たない最小の世界（試験用）では Tick.Run の受理条件を再現できないので、拡張した検証を当てない。
        public static bool IsFullWorld(WorldState state)
        {
            return state.Licenses.Count > 0;
        }

        // Tick.Run の T0／適用が実際に拒否する条件（Tick.cs:288-303・485-516・586-600・721-）を、命令ごとに写した検証。
        // 命令ごとの受理条件の表は docs/governance/core-proposal-generator.md「機械的に不可の判定」。
        private static bool IsExecutable(WorldState state, ProposalState proposal) => NotExecutableReason(state, proposal) == null;

        /// <summary>実行できない理由の札（実行できれば null）。机の断りの文を理由ごとに分けるために読む（タスク 20261112-1b9094fd）。</summary>
        public static string NotExecutableReason(WorldState state, ProposalState proposal)
        {
            EntityId me = new EntityId(Player + 1);
            for (int i = 0; i < proposal.Actions.Count; i++)
            {
                ProposalAction a = proposal.Actions[i];
                switch (a.CommandId)
                {
                    case PlaceCapex:
                        if (a.Target0 < 0 || a.Target0 >= Dim.Markets || a.Target1 < 0 || a.Target1 >= Dim.Gens) return "Target";
                        // 有効な免許があるのに敷設を許されない（敷設停止の段）物と、免許の無い物を分ける（断りの文と取り下げの理由が事実と合うように・ringi-spec §4.4）
                        if (!Licensing.CanDeployGeneration(state, me, a.Target1, a.Target0, a.Amount))
                            return Licensing.HasActiveLicenseForGeneration(state, me, a.Target1) ? "Halt" : "License";
                        if (a.Amount > Tick.CapexCap(state, me)) return "CapexCap";
                        break;
                    case SetPlanPrice:
                        if (a.Target0 < 0 || a.Target0 >= Dim.Markets || a.Target1 < 0 || a.Target1 >= Dim.Segments) return "Target";
                        if (!PriceCapRules.IsPriceAllowed(state, LawModule.ParamsFor(state.Difficulty), a.Target0, a.Target1, a.Amount)) return "PriceCap";
                        if (proposal.Kind == ProposalKind.CompetitorCounter)
                        {
                            long now = state.P[WorldState.IdxCMS(Player, a.Target0, a.Target1)].Raw;
                            if (now <= 0 || GovernanceMath.Abs(a.Amount.Raw - now) * 100 > now * 5) return "PriceStep";
                        }
                        break;
                    case DrawOrRepayLoan:
                        if (proposal.Kind != ProposalKind.LoanRepayment && BusinessEconomy.FinancialAssets(state, Player).Raw > BusinessEconomy.CovenantCap(state, Player).Raw) return "Covenant";
                        break;
                    case TradeGovBond:
                        if (a.Amount.Raw > BusinessEconomy.GovBondBookValue(state, Player).Raw) return "GovBond";
                        break;
                    case ExecuteIpo:
                        if (!IpoAccepted(state, a.Quantity)) return "Ipo";
                        break;
                    case GovernanceConstants.CommandIdProposeAuthorizedCapital:
                        if (CapitalAuthorization.CanPropose(state, Player, a.Quantity, state.Tick, in CapitalParams.Default) != AuthRejectReason.None) return "Auth";
                        break;
                    case GovernanceConstants.CommandIdIssueEquity:
                        if (CapitalAuthorization.StateAt(state, state.Tick, in CapitalParams.Default) != AuthState.Effective || a.Quantity > state.AuthRemaining || TradingBlackout.IsBlackout(state, state.Tick)) return "Issue";
                        break;
                    case GovernanceConstants.CommandIdDeclareDividend:
                        // Tick は INV-E1 の上限と分配可能額を超える分を黙って減らす。書いた額より少なく払う稟議（待たせた分）は実行しない
                        if (a.Amount.Raw > DividendMax(state)) return "Dividend";
                        break;
                    case GovernanceConstants.CommandIdSubmitBid:
                    {
                        int li = AuctionBidding.FindLotIndex(state, new EntityId(a.Target0));
                        if (li < 0 || AuctionBidding.CanSubmitBid(state, AuctionParams.Default, Player, state.ActiveLots[li], a.Amount) != ReasonCode.None) return "Bid";
                        break;
                    }
                }
            }

            return null;
        }

        public static bool IpoAccepted(WorldState state, long shares)
        {
            return IpoWiring.Propose(state.Clone(), Player, shares, state.Tick) == IpoWiring.ProposeResult.Accepted;
        }

        public static Money CompetitorMeanPrice(WorldState state, int market, int segment)
        {
            long sum = 0;
            int count = 0;
            for (int c = 1; c < Dim.Companies; c++)
            {
                long p = state.P[WorldState.IdxCMS(c, market, segment)].Raw;
                if (state.CompaniesArr[c].Active && p > 0)
                {
                    sum += p;
                    count++;
                }
            }

            return new Money(count == 0 ? 0 : sum / count);
        }

        // 広告は全社の永続設定なので、承認を重ねると営業 CF が負になり CapexCap が尽きる（8 期の承認・却下の交互操作で実測）。1 件の増減はこの幅までに抑える。
        public const long MaxAdStepBp = 50;

        /// <summary>広告の増額（27 型）の増分 bp: ⌊幅 50bp × 規模 ÷ 150⌋（規模 150 で 1 件の幅に届く・ringi-spec §2.5）</summary>
        public static long AdIncreaseStepBp(int scalePct) => MaxAdStepBp * GovernanceMath.Max(0, GovernanceMath.Min(150, scalePct)) / 150;

        /// <summary>借入の返済（28 型）の額: min(借入残高, (使える現金 − 安全の水準)×規模÷150)。規模 50・100・150 で余りの 1/3・2/3・全部（ringi-spec §2.5）。返せなければ 0 以下</summary>
        public static long RepaymentAmount(WorldState state, int scalePct = 150)
        {
            long spare = UsableCash(state) - SafeCashLevel(state);
            return spare <= 0 ? spare : GovernanceMath.Min(state.Debt[Player].Raw, spare * GovernanceMath.Max(0, GovernanceMath.Min(150, scalePct)) / 150);
        }

        // 広告予算の増減 a(Y) = floor(10000 Y / 前期売上) bp（ringi-spec §2.2）。売上の履歴が無い世界は従来の換算（3000 bp/百万）。
        public static long AdDelta(WorldState state, Money size)
        {
            long revenue = Sr.Read(state, Sr.C7_Revenue, 1);
            return revenue > 0 ? GovernanceMath.Min(MaxAdStepBp, 10000 * size.Raw / revenue) : 3000 * size.Raw / 1000000;
        }

        private static bool BuildAlpha(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = (int)candidate.Kind, ReasonTemplateId = (int)candidate.Kind };
            Money x = candidate.StandardSize;
            if (x.Raw <= 0)
            {
                return false;
            }

            // 設備が CapexCap の 1% に満たない束は 4 期で何も動かさない（実測: 予測が全欄 0）ので起案しない。
            // 圏外の拡大は X を広告の幅で縮めるので下限を置かない（PL 裁定 answer-v4）
            if (candidate.Kind != ProposalKind.LowPriceService && candidate.Kind != ProposalKind.CompetitorCounter && candidate.Kind != ProposalKind.OutOfCoverageExpansion && x.Raw * 100 < Tick.CapexCap(state, new EntityId(Player + 1)).Raw)
            {
                return false;
            }

            int m = candidate.RegionId;
            int seg = candidate.SegmentId;
            long baseAd = state.AdBudget[Player].Raw;
            int d = 1 + 4 * candidate.Need / 100;
            switch (candidate.Kind)
            {
                case ProposalKind.LowPriceService:
                {
                    // 標準案は値下げ幅と広告の組合せを 4 期の真の得点で選ぶ（ProposalGenerator.ChooseSplits・PL 裁定 answer-v7 の I2）。選ぶ前は値下げ d%・広告 a(X)
                    long ad = AdBudgetDelta(state, x);
                    AddPrice(state, proposal, m, seg, -(candidate.LowPriceVariant ? candidate.PriceCutPct : d));
                    if (candidate.LowPriceVariant) ad = ad * candidate.AdPercent / 100;
                    if (ad > 0 || !candidate.LowPriceVariant) AddAd(proposal, baseAd, ad);
                    break;
                }
                case ProposalKind.ValueUpgrade:
                    AddPrice(state, proposal, m, seg, d);
                    AddCapex(state, proposal, m, x);   // 設備は X（ringi-spec §2.3・PL 裁定 M1 とユーザーの答え 20261115-f43a35d0 の 1）
                    break;
                case ProposalKind.CompetitorCounter:
                {
                    Money own = state.P[WorldState.IdxCMS(Player, m, seg)];
                    Money comp = CompetitorMeanPrice(state, m, seg);
                    if (comp.Raw <= 0 || own.Raw <= comp.Raw)
                    {
                        return false;
                    }

                    AddPrice(state, proposal, m, seg, -(int)GovernanceMath.Min(5L, (own.Raw - comp.Raw) * 50 / own.Raw));
                    AddAd(proposal, baseAd, AdBudgetDelta(state, x));
                    break;
                }
                case ProposalKind.OutOfCoverageExpansion:
                {
                    Money capex;
                    long adStep;
                    if (!Split(state, candidate, out capex, out adStep)) return false;
                    AddCapex(state, proposal, m, capex);
                    AddAd(proposal, baseAd, adStep);
                    break;
                }
                case ProposalKind.ChurnPrevention:
                    AddPrice(state, proposal, m, seg, -GovernanceMath.Min(d, 2));
                    AddCapex(state, proposal, m, x);
                    break;
            }

            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return proposal.Actions.Count > 0 && IsMechanicallyValid(state, proposal);
        }

        // 地域だけ違う似た案の束（32 点の 8）: 地域ごとの標準の命令をつなぎ、見込みは束全体で 1 つ。作れない地域は束から外す。
        // 広告は全社の設定なので 1 本にまとめ、地域ごとの増分の和を 1 件の幅 MaxAdStepBp で止める
        private static bool BuildBundle(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = (int)candidate.Kind, ReasonTemplateId = (int)candidate.Kind };
            int built = 0;
            long adDelta = 0;
            bool hasAd = false;
            // 創業から始めた会社の立ち上げ期は、束の設備の合計が 1 件の目安（X）を超える地域を足さない。5 地域の網の束が現金のほぼ全部（19.7 億ドル）になった（20261208-0bdcbdf0）
            bool capBundle = Economy.FoundingStart.InLaunchGrace(state);
            long capex = 0;
            foreach (ProposalCandidate m in candidate.Members!)
            {
                ProposalCandidate one = m;
                one.Members = null;
                one.CapexPercent = candidate.CapexPercent;
                one.LowPriceVariant = candidate.LowPriceVariant; one.PriceCutPct = candidate.PriceCutPct; one.AdPercent = candidate.AdPercent;
                if (!BuildAlpha(state, one, out ProposalState part)) continue;
                long partCapex = 0;
                foreach (ProposalAction a in part.Actions) if (a.CommandId == PlaceCapex) partCapex += a.Amount.Raw;
                if (capBundle && built > 0 && capex + partCapex > candidate.StandardSize.Raw) continue;
                capex += partCapex;
                foreach (ProposalAction a in part.Actions)
                {
                    if (a.CommandId == SetAdBudget) { hasAd = true; adDelta += a.RateBp - a.Quantity; continue; }
                    ProposalAction x = a;
                    x.Sequence = proposal.Actions.Count;
                    proposal.Actions.Add(x);
                }

                built++;
            }

            if (built == 0) return false;
            if (hasAd) AddAd(proposal, state.AdBudget[Player].Raw, GovernanceMath.Min(MaxAdStepBp, adDelta));
            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return IsMechanicallyValid(state, proposal);
        }

        private static void AddPrice(WorldState state, ProposalState proposal, int market, int segment, int percent)
        {
            Money price = state.P[WorldState.IdxCMS(Player, market, segment)];
            proposal.Actions.Add(new ProposalAction { Sequence = proposal.Actions.Count, CommandId = SetPlanPrice, Target0 = market, Target1 = segment, Amount = new Money(price.Raw * (100 + percent) / 100) });
        }

        private static void AddCapex(WorldState state, ProposalState proposal, int market, Money amount)
        {
            proposal.Actions.Add(new ProposalAction { Sequence = proposal.Actions.Count, CommandId = PlaceCapex, Target0 = market, Target1 = CapexGen(state, market, amount), Amount = amount });
        }

        // Quantity に起案時点の広告予算を残す。複数の稟議を同時に承認したとき、各稟議の「起案時点からの差」を足し合わせるのに使う。
        private static void AddAd(ProposalState proposal, long baseBp, long delta)
        {
            proposal.Actions.Add(new ProposalAction { Sequence = proposal.Actions.Count, CommandId = SetAdBudget, RateBp = (int)GovernanceMath.Max(0L, GovernanceMath.Min(GameConstants.AdBudgetMaxBps + 1L, baseBp + delta)), Quantity = baseBp });
        }

        private static bool BuildCapitalRaise(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = 17, ReasonTemplateId = 17 };
            if (candidate.Quantity <= 0)
            {
                return false;
            }

            proposal.Actions.Add(new ProposalAction { Sequence = 0, CommandId = ExecuteIpo, Quantity = candidate.Quantity });
            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return IsMechanicallyValid(state, proposal);
        }

        public static string RebuildReasonFromActions(ProposalState proposal)
        {
            for (int i = 0; i < proposal.Actions.Count; i++)
            {
                if (proposal.Actions[i].CommandId == SetAdBudget)
                {
                    return "全社広告予算 " + proposal.Actions[i].RateBp;
                }
            }

            return "";
        }

        private static bool BuildCoreRegionAcquisition(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind };
            if (candidate.StandardSize.Raw <= 0)
            {
                return false;
            }

            int priceIndex = WorldState.IdxCMS(Player, candidate.RegionId, candidate.SegmentId);
            Money price = state.P[priceIndex];
            int discountPercent = 1 + 4 * candidate.Need / 100;
            Money discounted = new Money(price.Raw * (100 - discountPercent) / 100);
            if (price.Raw <= 0 || discounted.Raw <= 0)
            {
                return false;
            }

            Money capex;
            long adStep;
            if (!Split(state, candidate, out capex, out adStep)) return false;
            long adBudget = state.AdBudget[Player].Raw + adStep;
            if (capex.Raw <= 0 || adBudget < 0 || adBudget > GameConstants.AdBudgetMaxBps)
            {
                return false;
            }

            proposal.TitleTemplateId = 1;
            proposal.ReasonTemplateId = 1;
            proposal.Actions.Add(new ProposalAction
            {
                Sequence = 0,
                CommandId = SetPlanPrice,
                Target0 = candidate.RegionId,
                Target1 = candidate.SegmentId,
                Amount = discounted,
            });
            proposal.Actions.Add(new ProposalAction
            {
                Sequence = 1,
                CommandId = PlaceCapex,
                Target0 = candidate.RegionId,
                Target1 = CapexGen(state, candidate.RegionId, capex),
                Amount = capex,
            });
            proposal.Actions.Add(new ProposalAction
            {
                Sequence = 2,
                CommandId = SetAdBudget,
                RateBp = (int)adBudget,
                Quantity = state.AdBudget[Player].Raw,
            });
            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return IsMechanicallyValid(state, proposal);
        }

        private static bool BuildCongestionRelief(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind };
            if (candidate.StandardSize.Raw <= 0)
            {
                return false;
            }

            long adBudget = state.AdBudget[Player].Raw - AdBudgetDelta(state, candidate.StandardSize);
            // 社長に頼まれた設備は広告が小さくても組む（0 で止める）。期首の候補は従来どおり作らない
            if (candidate.Requested && adBudget < 0) adBudget = 0;
            if (adBudget < 0 || adBudget > GameConstants.AdBudgetMaxBps)
            {
                return false;
            }

            proposal.TitleTemplateId = 7;
            proposal.ReasonTemplateId = 7;
            proposal.Actions.Add(new ProposalAction
            {
                Sequence = 0,
                CommandId = PlaceCapex,
                Target0 = candidate.RegionId,
                Target1 = CapexGen(state, candidate.RegionId, candidate.StandardSize),
                Amount = candidate.StandardSize,
            });
            proposal.Actions.Add(new ProposalAction
            {
                Sequence = 1,
                CommandId = SetAdBudget,
                RateBp = (int)adBudget,
                Quantity = state.AdBudget[Player].Raw,
            });
            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return IsMechanicallyValid(state, proposal);
        }

        /// <summary>銀行の担当の話を受けたときに書かせられる借入の稟議の額の見込み（BuildLiquidityDefense の借入と同じ式・枠の残りで抑える）。借りられなければ 0</summary>
        internal static Money BankLoanEstimate(WorldState state)
        {
            Money safeCash = AuctionBidding.CashOpexPerTick(state, Player) * GovernanceConstants.SafeCashQuarters;
            long undrawn = state.Undrawn[Player].Raw;
            long shortfall = SafeCashLevel(state) - UsableCash(state);
            if (shortfall <= 0) return new Money(GovernanceMath.Min(safeCash.Raw * MisconductParams.BankFundingNeedPct / 100, undrawn));
            long sale = GovernanceMath.Min(shortfall, BusinessEconomy.GovBondBookValue(state, Player).Raw);
            return new Money(GovernanceMath.Min(shortfall - sale, undrawn));
        }

        private static bool BuildLiquidityDefense(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind };
            Money safeCash = AuctionBidding.CashOpexPerTick(state, Player) * GovernanceConstants.SafeCashQuarters;
            // 候補の条件（ProposalGenerator）と同じく、満了の近い免許の更新料を足した水準で額を数える（条件だけ数えると、更新料の分の借入が出ず免許を失った）
            long shortfall = SafeCashLevel(state) - UsableCash(state);
            bool bank = false;
            if (shortfall <= 0)
            {
                // 銀行の担当の話を受けた後（misconduct.md §10）: 資金が足りていても、安全の水準の一部を枠の中で借りる稟議を書く（国債は売らない）
                if (!Misconduct.BankFundingOpen(state)) return false;
                bank = true;
                shortfall = safeCash.Raw * MisconductParams.BankFundingNeedPct / 100;
            }

            Money bonds = bank ? Money.Zero : BusinessEconomy.GovBondBookValue(state, Player);
            Money sale = new Money(GovernanceMath.Min(shortfall, bonds.Raw));
            Money loan = new Money(shortfall - sale.Raw);
            // 借入は枠の残りまで（越える分を案ごと捨てると、更新料を払えない期に借入の案が出なかった・core-proposal-generator.md の 15）
            loan = new Money(GovernanceMath.Min(loan.Raw, state.Undrawn[Player].Raw));

            if (sale.Raw <= 0 && loan.Raw <= 0)
            {
                return false;
            }

            proposal.TitleTemplateId = 15;
            proposal.ReasonTemplateId = 15;
            if (sale.Raw > 0)
            {
                proposal.Actions.Add(new ProposalAction
                {
                    Sequence = proposal.Actions.Count,
                    CommandId = TradeGovBond,
                    Target0 = 0,
                    Amount = sale,
                });
            }

            if (loan.Raw > 0)
            {
                proposal.Actions.Add(new ProposalAction
                {
                    Sequence = proposal.Actions.Count,
                    CommandId = DrawOrRepayLoan,
                    Target0 = 0,
                    Amount = loan,
                });
            }

            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return IsMechanicallyValid(state, proposal);
        }

        // 22 型（制度対応）の設備の部分（core-proposal-generator.md「足した種類」の 22）。市場ごとの設備の額を amount に書き、合計を返す。
        // 義務を落とすと是正命令から制裁が進み、敷設停止を経て剥奪で会社が終わる（regulation.md §4.4・normal-edition.md「今の測り」）
        private static bool BuildRegulatoryCompliance(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = (int)candidate.Kind, ReasonTemplateId = (int)candidate.Kind };
            Span<long> amount = stackalloc long[Dim.Markets];
            if (ComplianceAmounts(state, amount) <= 0) return false;
            for (int m = 0; m < Dim.Markets; m++)
                if (amount[m] > 0) AddCapex(state, proposal, m, new Money(amount[m]));
            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return proposal.Actions.Count > 0 && IsMechanicallyValid(state, proposal);
        }

        // 20 型（周波数確保）の 2 段（core-proposal-generator.md「足した種類」の 23）。上限は告知から決済の 2 期前まで、入札は入札の期（決済の 1 期前）。
        // 入札額は払える現金まで（自社は決済の期に命令なしでは借りず、決済は入札の期の期末の現金と自分の保証金で払う・AUC-8c）。
        // 上限と入札を分けるのは、同じ期の命令は期の初めの上限で検査されるため（auction.md AUC-13・AUC-3）
        private static bool BuildSpectrumAcquisition(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = (int)candidate.Kind, ReasonTemplateId = (int)candidate.Kind };
            int li = SpectrumLot(state, out Money cap);
            int step = SpectrumStep(state);
            if (li < 0 || step == 0) return false;
            Lot lot = state.ActiveLots[li];
            if (step == 1)
                proposal.Actions.Add(new ProposalAction { Sequence = 0, CommandId = GovernanceConstants.CommandIdSetBidCap, Amount = cap });
            else
                proposal.Actions.Add(new ProposalAction { Sequence = 0, CommandId = GovernanceConstants.CommandIdSubmitBid, Target0 = lot.Id.Value, Amount = AuctionSecondChance.IsLot(state, in lot) ? lot.Reserve : Money.Min(Money.Min(state.BidCap[Player], AuctionBidding.ComputeBidCapacity(state, Player) - AuctionBidding.DutyBuildout(state, Player, in lot)), PayableCash(state)) });
            // 払える現金が最低価格を割ると入札は成り立たず、案を出さない（IsMechanicallyValid が BelowReserve で落とす。上場の後は 24 型が不足を埋める）
            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return IsMechanicallyValid(state, proposal);
        }

        /// <summary>告知中の通常の競りで自社が入札資格を持つロットの添字（無ければ −1）と、推奨上限 B̄*（auction.md AUC-14・V̂ は AI と同じ私的価値の式）</summary>
        public static int SpectrumLot(WorldState state, out Money recommended)
        {
            recommended = Money.Zero;
            if (!IsFullWorld(state)) return -1;
            int band = AuctionSecondChance.WindowBandAndLead(state, out int lead);   // 17f の窓（AUC-17f）か通常の競りの窓
            if (lead == 0) return -1;
            for (int i = 0; i < state.ActiveLots.Count; i++)
            {
                Lot lot = state.ActiveLots[i];
                if (lot.Band != band || !AuctionBidding.IsEligibleForLot(state, Player, in lot)) continue;
                if (AuctionSecondChance.IsLot(state, in lot)) { recommended = lot.Reserve; return i; }   // 17f は最低価格だけで足りる（AUC-17f）
                Money vHat = Ai.AiBidPolicy.PrivateValue(state, AuctionParams.Default, Player, in lot);
                recommended = AuctionBidding.RecommendedCap(state, Player, in lot, vHat);
                return recommended >= lot.Reserve || state.BidCap[Player] >= lot.Reserve ? i : -1;
            }

            return -1;
        }

        // 24 型（増資）の 2 段（core-proposal-generator.md「足した種類」の 24・stock-market.md §9.2・§9.3）
        private static bool BuildCapitalIncrease(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = (int)candidate.Kind, ReasonTemplateId = (int)candidate.Kind };
            int step = CapitalIncreaseStep(state, out long shares);
            if (step == 0 || shares <= 0) return false;
            proposal.Actions.Add(new ProposalAction { Sequence = 0, CommandId = step == 1 ? GovernanceConstants.CommandIdProposeAuthorizedCapital : GovernanceConstants.CommandIdIssueEquity, Quantity = shares });
            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return IsMechanicallyValid(state, proposal);
        }

        // 18 型（株主還元・配当）の配当性向（参照プレイ方針 economy.md §10 の R7）と、増配に切り替える払える現金の発注上限に対する倍率
        public const int DividendPayoutPct = 30;
        public const int DividendRaiseCashMult = 3;

        // 配当の季節: 年度の 3 期目の初め。そこがブラックアウトなら（周期 20 のうち 4 期おきに当たる期がある）、ブラックアウトの外の次の期に回す
        private static bool DividendSeason(WorldState state)
        {
            if (TradingBlackout.IsBlackout(state, state.Tick)) return false;
            int q = state.FiscalPlan.PlanQuarter;
            return q == 2 || (q == 3 && TradingBlackout.IsBlackout(state, new TickIndex(state.Tick.Value - 1)));
        }

        /// <summary>配当の命令が受ける最大額 M ＝ INV-E1 の上限・分配可能額・現金の最も小さい額（未上場は 0・Tick の DeclareDividend と同じ）</summary>
        public static long DividendMax(WorldState state)
        {
            Money? cap = BusinessEconomy.DividendCapInvE1(state, Player);
            if (!cap.HasValue) return 0;
            long m = GovernanceMath.Min(cap.Value.Raw, BusinessEconomy.DistributableAmount(state, Player).Raw);
            return GovernanceMath.Max(0L, GovernanceMath.Min(m, state.Cash[Player].Raw));
        }

        /// <summary>
        /// 今の期に出す配当の額（0 なら出さない）。raise は増配の案。通常版・上場の後・年度に 1 回（配当の季節）・ブラックアウトの外・
        /// 24 型（増資）と入札の期でない・払える現金が発注上限と額の和以上で、払った後も安全の水準が残るとき（core-proposal-generator.md「足した種類」の 18）
        /// </summary>
        public static long ShareholderReturnAmount(WorldState state, out bool raise)
        {
            raise = false;
            if (!IsFullWorld(state) || state.FoundedTick < 0 || state.ShowcaseTermEnabled || !state.ListedSince.HasValue || !DividendSeason(state)) return 0;
            long max = DividendMax(state);
            if (max <= 0 || CapitalIncreaseStep(state, out _) != 0 || SpectrumStep(state) == 2) return 0;
            long netIncome = GovernanceMath.Max(0L, ChartOfAccounts.NetIncome(new ReadOnlySpan<Money>(state.PlAcc, Player * Dim.PlItems, Dim.PlItems)).Raw);
            long capexCap = GovernanceMath.Max(0L, Tick.CapexCap(state, new EntityId(Player + 1)).Raw);
            long payable = PayableCash(state).Raw;
            raise = payable >= DividendRaiseCashMult * capexCap;
            long amount = raise ? max : GovernanceMath.Min(max, netIncome * DividendPayoutPct / 100);
            if (amount <= 0 || payable - amount < capexCap || UsableCash(state) - amount < SafeCashLevel(state)) return 0;
            return amount;
        }

        // 18 型（配当）。1 本の DeclareDividend。増配の案は行の RateBp の目印で見分ける（画面の題と中身の行）
        private static bool BuildShareholderReturn(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = (int)candidate.Kind, ReasonTemplateId = (int)candidate.Kind };
            long amount = ShareholderReturnAmount(state, out bool raise);
            if (amount <= 0) return false;
            proposal.Actions.Add(new ProposalAction { Sequence = 0, CommandId = GovernanceConstants.CommandIdDeclareDividend, Amount = new Money(amount), RateBp = raise ? GovernanceConstants.DividendRaiseMark : 0 });
            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return IsMechanicallyValid(state, proposal);
        }

        /// <summary>配当の稟議の見込みの行の元（払う額・ROE の差・株価の動き・配当後の現金）。保存の型に持たず、読むときに今の世界から当てる（ringi-spec §2.4 の末尾）</summary>
        internal static ForecastReading.DividendView ReadDividend(WorldState state, ProposalState p)
        {
            long amount = 0;
            foreach (ProposalAction a in p.Actions)
                if (a.CommandId == GovernanceConstants.CommandIdDeclareDividend) amount += a.Amount.Raw;
            long paid = GovernanceMath.Min(amount, DividendMax(state));
            long equity = BusinessEconomy.Equity(state, Player).Raw;
            long income4 = IpoWiring.NetIncome4Of(state, Player).Raw;
            // ROE（bp）＝ 直近 4 期の純利益 ÷ 自己資本（年度計画の柱 3 と同じ式・AnnualReview.Measure）。払うと自己資本が paid 減る
            long roeBp = equity > 0 && equity - paid > 0 ? (long)((Int128)income4 * 10000 / (equity - paid) - (Int128)income4 * 10000 / equity) : 0;
            // 価格形成の式は配当を入力に持たない（FR-715）。払った現金の分だけ自己資本の価値が減り、公開ファンダメンタル指標が下がる目安（−配当額 ÷ 時価総額）
            Money price = IssuerAbsorption.MarketPriceOf(state, Player);
            Int128 marketCap = (Int128)price.Raw * state.S[Player];
            long priceBp = marketCap > 0 ? (long)(-(Int128)paid * 10000 / marketCap) : 0;
            return new ForecastReading.DividendView(roeBp, priceBp, state.Cash[Player].Raw - paid);
        }

        /// <summary>今の期に出す増資の段（0 出さない・1 発行承認枠の付議・2 増資の実行）と株数</summary>
        public static int CapitalIncreaseStep(WorldState state, out long shares)
        {
            shares = 0;
            if (!IsFullWorld(state) || !state.ListedSince.HasValue) return 0;
            CapitalParams p = CapitalParams.Default;
            AuthState st = CapitalAuthorization.StateAt(state, state.Tick, in p);
            if (st == AuthState.Effective && state.AuthRemaining > 0)
            {
                if (TradingBlackout.IsBlackout(state, state.Tick)) return 0;
                shares = state.AuthRemaining;
                return 2;
            }
            if (st == AuthState.Pending || st == AuthState.Effective || SpectrumGap(state) <= 0) return 0;
            shares = CapitalAuthorization.MaxResolutionShares(state.S[Player], in p);
            return CapitalAuthorization.CanPropose(state, Player, shares, state.Tick, in p) == AuthRejectReason.None ? 1 : 0;
        }

        /// <summary>告知中の通常の競りで、自社が入札資格を持ち私的価値が正のロットについて、最低価格＋義務の設備が入札余力を超える額（無ければ 0）</summary>
        public static long SpectrumGap(WorldState state)
        {
            int band = AuctionSecondChance.WindowBandAndLead(state, out int window);
            if (window == 0) return 0;
            foreach (Lot lot in state.ActiveLots)
            {
                if (lot.Band != band || !AuctionBidding.IsEligibleForLot(state, Player, in lot)) continue;
                if (Ai.AiBidPolicy.PrivateValue(state, AuctionParams.Default, Player, in lot) <= lot.Reserve) continue;
                long gap = GovernanceMath.Max(lot.Reserve.Raw + AuctionBidding.DutyBuildout(state, Player, in lot).Raw - AuctionBidding.ComputeBidCapacity(state, Player).Raw,
                                              lot.Reserve.Raw - PayableCash(state).Raw);
                return gap > 0 ? gap : 0;
            }
            return 0;
        }

        /// <summary>
        /// 26 型（費用の見直し・広告）の下げ幅（bp・0 なら出さない）と Need（core-proposal-generator.md「足した種類」の 26）。
        /// 年度の 2 期目の初めに、経過 1 期を年換算した EBITDA が目標に届かないとき、不足 ÷ 年換算の売上の率を、他社の広告の率の平均まで・MaxAdStepBp 以上で下げる
        /// </summary>
        public static long CostReviewCutBp(WorldState state, out int need)
        {
            need = 0;
            FiscalPlanState f = state.FiscalPlan;
            long ad = state.AdBudget[Player].Raw;
            // 年度に 1 回（2 期目の初め）。毎期出すと、机に出ない部下の決裁で毎期半分ずつ下がり広告が 0 になった
            if (!IsFullWorld(state) || state.FoundedTick < 0 || state.ShowcaseTermEnabled || f.PlanQuarter != 1) return 0;
            int e = -1;
            for (int i = 0; i < f.PillarCount; i++) if (f.PlanPillarId[i] == FiscalPlanParams.PillarEbitda) e = i;
            if (e < 0) return 0;
            var x = new long[FiscalPlanState.PillarSlots];
            var valid = new bool[FiscalPlanState.PillarSlots];
            AnnualReview.Measure(state, f.PlanQuarter, x, valid);
            long gap = f.PlanT[e] - x[e];
            if (!valid[e] || gap <= 0 || x[0] <= 0) return 0;
            long achieved = AnnualReview.Achievement(FiscalPlanParams.PillarEbitda, x[e], f.PlanB[e], f.PlanT[e]).Raw / Fx.OneRaw;
            // 下げる先の床は他社（動いている AI）の広告の率の平均（競合並み）
            long sum = 0, n = 0;
            for (int c = 1; c < Dim.Companies; c++)
                if (state.CompaniesArr[c].Active) { sum += state.AdBudget[c].Raw; n++; }
            long room = ad - (n > 0 ? sum / n : 0);
            if (room <= 0) return 0;
            need = (int)GovernanceMath.Max(20L, 100L - achieved);
            long cut = (long)((Int128)gap * Scale.Bp / x[0]) + 1;
            return GovernanceMath.Min(room, GovernanceMath.Max(cut, MaxAdStepBp));
        }

        /// <summary>
        /// 決済で払える現金 ＝ 使用可能現金 − これから払う物（2 期・同じ期の 22 型の額を含む・営業赤字を数える）− 安全の線（core-proposal-generator.md の 23 ②）。
        /// 決済は入札の期の期末の現金で払うので、入札の期に出ていく分を残す。決済の期の分割まで数えるのは落札の期の期末に現金を負にしないため、
        /// 安全の線を残すのは落札で安全条件を割ると年度が未達になり経路 C の議案に進むため（scratch/core-review/report.md 指摘 1）
        /// </summary>
        public static Money PayableCash(WorldState state)
        {
            Span<long> amount = stackalloc long[Dim.Markets];
            return new Money(UsableCash(state) - DueWithin(state, 2, ComplianceAmounts(state, amount), true) - SafetyLine(state));
        }

        /// <summary>
        /// これから払う物: 今の期から ticks 期のうちに出ていく現金（core-proposal-generator.md）。発注済みの設備の分割・同じ期に一緒に出る設備の分割・
        /// 借入の返済予定（残高まで）・営業 CF の赤字（直近 1 期 × ticks・数える型だけ）・入札済みで決済の前の落札代金（入札額 − 拘束済みの保証金）・不正の罰。
        /// 承認済みで未実行の稟議は予約として使用可能現金が引くので含めない
        /// </summary>
        public static long DueWithin(WorldState state, int ticks, long sameTickCapex, bool operatingDeficit)
        {
            long due = 0;
            int t = state.Tick.Value;
            var co = new EntityId(Player + 1);
            foreach (CapexOrder o in state.CapexOrders)
                if (o.Company == co)
                    for (int k = 0; k < ticks; k++) due += Tick.Installment(in o, new TickIndex(t + k)).Raw;
            var same = new CapexOrder { Company = co, Amount = new Money(sameTickCapex), OrderTick = state.Tick };
            for (int k = 0; k < ticks; k++) due += Tick.Installment(in same, new TickIndex(t + k)).Raw;
            long repay = 0;
            for (int k = 0; k < ticks; k++) repay += state.DebtSchedule[Player * Dim.DebtScheduleLen + ((t + k) % Dim.DebtScheduleLen)].Raw;
            due += GovernanceMath.Min(repay, state.Debt[Player].Raw);
            if (operatingDeficit && t >= 1) due += GovernanceMath.Max(0L, -Sr.Read(state, Sr.C9_OperatingCf, 1)) * ticks;
            if (state.Bids[Player].Raw > 0) due += GovernanceMath.Max(0L, state.Bids[Player].Raw - state.BidBondLocked[Player].Raw);
            due += Misconduct.PenaltyDue(state);   // 不正の罰（返金・制裁金）は期末の現金から取られる（GovernanceFlow の C-31）
            return due;
        }

        /// <summary>15 型（資金繰りの防衛）の安全の水準: 営業費用×安全の期数＋更新料。候補の条件・額・書き直しの検査・社長の頼みで同じ物を使う（core-proposal-generator.md の 15）</summary>
        public static long SafeCashLevel(WorldState state) =>
            AuctionBidding.CashOpexPerTick(state, Player).Raw * GovernanceConstants.SafeCashQuarters + RenewalReserve(state).Raw;

        /// <summary>安全の線: 解職の線（営業費用の 0.75 期分・goal-system.md の安全条件・AnnualReview の経路 C）＋更新料の取り置き</summary>
        public static long SafetyLine(WorldState state)
        {
            // 年度の判定（AnnualReview の経路 C）と同じ直近 1 期の営業費用の実績で数える。実績の無い始まりの期だけ見込みの単位費用（見込みは 2〜3 割高く入札の案が出ない期があった・k35）
            long cost = state.Tick.Value >= 1 ? Sr.Read(state, Sr.C6_OperatingExpense, 1) : 0;
            if (cost <= 0) cost = AuctionBidding.CashOpexPerTick(state, Player).Raw;
            return cost * FiscalPlanParams.SafeCashQuarters4 / 4 + RenewalReserve(state).Raw;
        }

        /// <summary>今の期に出す段（0 出さない・1 上限・2 入札）</summary>
        public static int SpectrumStep(WorldState state)
        {
            AuctionSecondChance.WindowBandAndLead(state, out int lead);
            int li = SpectrumLot(state, out Money recommended);
            Money reserve = li >= 0 ? state.ActiveLots[li].Reserve : Money.Zero;
            if (lead == AuctionCalendar.BidLead) return li >= 0 && state.BidCap[Player] >= reserve && state.Bids[Player].Raw == 0 ? 2 : 0;
            // 上限は競りをまたいで残るので、今のロットの最低価格に届かない上限は置き直す（core-proposal-generator.md の 23 ①）
            // ロットが見える最初の期（告知の次の期）には、前の競りの上限が推奨より低ければ推奨へ置き直す
            bool stale = lead == AuctionCalendar.AnnounceLead - 1 && state.BidCap[Player] < recommended;
            return lead > AuctionCalendar.BidLead && lead <= AuctionCalendar.AnnounceLead && (state.BidCap[Player].Raw == 0 || state.BidCap[Player] < reserve || stale) ? 1 : 0;
        }

        // 義務を見る窓（期限まで 8 期以内のまだ満たしていない被覆の義務）と、設備が届くまでの期数（発注の次の期に 5 割・その次に 2 割が未着・AiFunds.UnpaidIn）
        public const int ComplianceWindowTicks = 8;
        // 地方の最低被覆の余裕（寿命で 1 期に 1〜2pt 減るので、2 期で割らない幅）
        public const long UsoBufferBp = 300;
        private const int ComplianceLeadTicks = 2;

        public static long ComplianceAmounts(WorldState state, Span<long> amount)
        {
            long need = ComplianceNeed(state, amount);
            if (need <= 0) return 0;
            // 合計は使用可能現金から、これから払う物（3 期・自分の前の発注の残りまで・営業赤字は数えない）と安全の線を引いた額と、設備の発注上限まで（越えるときは比で縮める）。
            // 前の発注の残りを引かないと、続けて起案した期に 2 件目が 1 件目の未払いを使い、現金が 2 件目の額だけ解職の線を割った（scratch/core-review/report.md 指摘 2）
            long total = need;
            long room = UsableCash(state) - DueWithin(state, 3, 0, false) - SafetyLine(state);
            room = GovernanceMath.Min(room, Tick.CapexCap(state, new EntityId(Player + 1)).Raw);
            if (room <= 0) { for (int m = 0; m < Dim.Markets; m++) amount[m] = 0; return 0; }
            if (total > room)
            {
                long scaled = 0;
                for (int m = 0; m < Dim.Markets; m++) { amount[m] = (long)((Int128)amount[m] * room / total); scaled += amount[m]; }
                total = scaled;
            }

            return total;
        }

        /// <summary>22 型の市場ごとの不足（上限と現金で縮める前）。合計を返す。設備の発注上限の規則 CS-3 が下限に使う</summary>
        public static long ComplianceNeed(WorldState state, Span<long> amount)
        {
            for (int m = 0; m < Dim.Markets; m++) amount[m] = 0;
            var co = new EntityId(Player + 1);
            Span<bool> uso = stackalloc bool[Dim.Markets];
            UsoRules.Designate(state, LawModule.ParamsFor(state.Difficulty), uso);
            Span<long> have = stackalloc long[Dim.Markets];
            Span<long> pop = stackalloc long[Dim.Markets];
            long popAll = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                for (int g = 0; g < Dim.Gens; g++) have[m] += state.Stations[WorldState.IdxCMG(Player, m, g)].Raw;
                have[m] += Ai.AiFunds.UnpaidIn(state, co, m);
                for (int sg = 0; sg < Dim.Segments; sg++) pop[m] += state.N[WorldState.IdxMS(m, sg)];
                popAll += pop[m];
            }

            // ② ユニバーサルサービスの義務者の地域は、最低被覆に余裕 UsoBufferBp を足した被覆を割ったら、そこまでの不足（割ってから起案すると、違反まで 2 期・設備の到着も 2 期で間に合わなかった。AI は寿命の分を義務で建て替える・AiFunds）
            for (int m = 0; m < Dim.Markets; m++)
            {
                if (!uso[m] || UsoEntryBlocked(state, m)) continue;
                long keep = NetworkPhysics.RequiredEquipRawFor(LicenseRules.BpToFx(LawParams.UsoMinCoverageBp + UsoBufferBp).Raw, m);
                if (UsoRules.MeetsMinimum(state, Player, m, UsoRules.QualityTier(state, Player, m)) && have[m] >= keep) continue;
                long lack = keep - have[m];
                if (lack > 0) amount[m] += lack;
            }

            // ① 期限の近い被覆の義務。義務の段はその免許の世代以上の局で数える（LIC-3）。
            // 全国の段（+16・+24）は、入れない指定の地域を除いた地域を同じ被覆にそろえて、全国の目標に届く不足を残りの期数で割る。開局の段（+8）は人口のある全市場に同じ目標を置く
            Milestone? next = null; License nextLic = default; int nextIdx = -1;
            for (int i = 0; i < state.Licenses.Count; i++)
            {
                License lic = state.Licenses[i];
                if (lic.Holder != co || lic.Status != LicenseStatus.Active || lic.Milestones is null) continue;
                for (int k = 0; k < lic.Milestones.Length; k++)
                {
                    Milestone ms = lic.Milestones[k];
                    if (!ms.Met && ms.Deadline.Value - state.Tick.Value <= ComplianceWindowTicks && (next is null || ms.Deadline.Value < next.Value.Deadline.Value)) { next = ms; nextLic = lic; nextIdx = k; }
                }
            }

            Span<long> haveGen = stackalloc long[Dim.Markets];   // 義務の段の免許の世代以上の局＋その世代以上の未着の発注
            if (next is not null)
                for (int m = 0; m < Dim.Markets; m++)
                    haveGen[m] = LicenseRules.StationsRawFromGen(state, Player, m, nextLic.Gen) + Ai.AiFunds.UnpaidIn(state, co, m, nextLic.Gen);

            if (next is not null && popAll > 0 && LicenseRules.IsOpeningStage(in nextLic, nextIdx))
            {
                if (LicenseRules.MilestoneShortfallBp(state, Player, in nextLic, nextIdx, LicenseRules.MilestoneTargetBp(next.Value)) > 0)
                {
                    int leftOpen = GovernanceMath.Max(1, next.Value.Deadline.Value - state.Tick.Value - ComplianceLeadTicks);
                    for (int m = 0; m < Dim.Markets; m++)
                    {
                        if (pop[m] <= 0 || UsoEntryBlocked(state, m)) continue;   // 開局は USO 指定で未参入の市場を対象にしない
                        long lack = NetworkPhysics.RequiredEquipRawFor(next.Value.TargetCov.Raw, m) - haveGen[m] - amount[m];
                        if (lack > 0) amount[m] += (lack + leftOpen - 1) / leftOpen;
                    }
                }
            }
            else if (next is not null && popAll > 0 && (Int128)LicenseRules.NationalCoverageBp(state, Player, nextLic.Gen) * Fx.OneRaw < (Int128)next.Value.TargetCov.Raw * Scale.Bp)
            {
                Int128 blockedCov = 0; long allowedPop = 0;
                for (int m = 0; m < Dim.Markets; m++)
                {
                    if (UsoEntryBlocked(state, m)) blockedCov += (Int128)NetworkPhysics.Coverage(LicenseRules.StationsRawFromGen(state, Player, m, nextLic.Gen), m).Raw * pop[m];
                    else allowedPop += pop[m];
                }

                if (allowedPop > 0)
                {
                    Int128 want = (Int128)next.Value.TargetCov.Raw * popAll - blockedCov;
                    Int128 even = want <= 0 ? 0 : (want + allowedPop - 1) / allowedPop;
                    long cov = even > Fx.OneRaw ? Fx.OneRaw : (long)even;
                    // 入れない地方を除くと届かない目標（更新の後の 90% の段など）は、地方も最低被覆の余裕（63%）以上で入れる（全国が 80% で頭打ちになり、義務を落として更新が断られた・seed 1 p）
                    bool enterUso = even > Fx.OneRaw;
                    long usoCov = LicenseRules.BpToFx(LawParams.UsoMinCoverageBp + UsoBufferBp).Raw;
                    if (enterUso)
                    {
                        Int128 all = ((Int128)next.Value.TargetCov.Raw * popAll + popAll - 1) / popAll;
                        cov = all > Fx.OneRaw ? Fx.OneRaw : (long)all;
                    }
                    int left = GovernanceMath.Max(1, next.Value.Deadline.Value - state.Tick.Value - ComplianceLeadTicks);
                    for (int m = 0; m < Dim.Markets; m++)
                    {
                        bool blocked = UsoEntryBlocked(state, m);
                        if (blocked && !enterUso) continue;
                        long target = blocked && cov < usoCov ? usoCov : cov;
                        long lack = NetworkPhysics.RequiredEquipRawFor(target, m) - haveGen[m] - amount[m];
                        if (lack > 0) amount[m] += (lack + left - 1) / left;
                    }
                }
            }

            // 敷設停止（制裁の第 4 段）の間は、直すのに要る分（DeploymentHalt.RemainingCureCapacity）を越える設備は受け付けられない（63% の余裕を足すと不可になり、停止が解けずに剥奪された・seed 5）
            for (int i = 0; i < state.Licenses.Count; i++)
            {
                License lic = state.Licenses[i];
                if (lic.Holder != co || !DeploymentHalt.IsHalted(in lic)) continue;
                for (int m = 0; m < Dim.Markets; m++)
                    if (amount[m] > 0) amount[m] = GovernanceMath.Min(amount[m], GovernanceMath.Max(0L, DeploymentHalt.RemainingCureCapacity(state, in lic, m)));
            }

            long total = 0;
            for (int m = 0; m < Dim.Markets; m++) total += amount[m];
            return total;
        }

        // 免許の更新料（LIC-6）を取り置く窓。更新は満了のティックに審査され、現金が更新料に届かないと断られて免許を失う（RenewalDenial.CannotPayFee・通常版の関門で 6 通し）
        public const int RenewalReserveTicks = 4;

        /// <summary>満了まで <see cref="RenewalReserveTicks"/> 期以内の自社の有効な免許の更新料の和（今の公開免許価値で見積もる。資金繰りの防衛の起案と 22 型の額の上限が安全資金に足す）</summary>
        public static Money RenewalReserve(WorldState state)
        {
            Money sum = Money.Zero;
            if (!IsFullWorld(state)) return sum;
            var co = new EntityId(Player + 1);
            foreach (License lic in state.Licenses)
            {
                if (lic.Holder != co || lic.Status != LicenseStatus.Active) continue;
                int left = lic.Expiry.Value - state.Tick.Value;
                if (left < 0 || left > RenewalReserveTicks) continue;
                sum += LicenseFees.RenewalFee(AuctionValuation.ComputeVpub(state, AuctionParams.Default, lic.Gen));
            }
            return sum;
        }

        /// <summary>ユニバーサルサービス指定の地域で、自社がまだ義務者でない（被覆 5% 未満で違反の時刻印も無い）か。入ると REG-7 の 60% の義務者になる</summary>
        public static bool UsoEntryBlocked(WorldState state, int market)
        {
            return LicenseRules.UsoEntryBlocked(state, Player, market);
        }

        // 案の設備の世代: 今の世代から下へ、自社が敷設できる免許を持つ最も新しい世代（AI と同じ・economy.md §8.1.2 の 2）。今の世代で作ると、
        // 世代交代の後に新しい世代の免許を持たない自社の設備の案が全部「機械的に不可」になり、机が空になった。どの世代も敷設できなければ今の世代（不可のまま）
        internal static int CapexGen(WorldState state, int market, Money amount)
        {
            int g = AiEquipmentInvestment.DeployableGen(state, new EntityId(Player + 1), market, amount);
            return g >= 0 ? g : state.CurrentGen;
        }

        public static long UsableCash(WorldState state)
        {
            long reserved = 0;
            for (int i = 0; i < state.Governance.Reservations.Count; i++)
            {
                reserved += state.Governance.Reservations[i].Cash.Raw;
            }

            return GovernanceMath.Max(0L, state.Cash[Player].Raw - reserved);
        }

        // 免許を持つ世界の広告は a(0.03X)。ringi-spec §2.3 は a(0.3X) だが、広告は全社の永続設定で、0.3X では 1 件で売上の 10% を超え件ごとの差も MaxAdStepBp に潰れる（実測）。最小の世界は従来の換算（X 全額・3000 bp/百万）。
        private static long AdBudgetDelta(WorldState state, Money size)
        {
            return IsFullWorld(state) ? AdDelta(state, new Money(size.Raw * 3 / 100)) : AdDelta(state, size);
        }

        // 設備と広告の両方を持つ型（エリア獲得・圏外の拡大）の配分（PL 裁定 answer-v3 の C'）: 設備 X×r、広告の率の増分は a(X×(1−r))。
        // 設備と広告の増分の金額換算の和が標準規模 X。r は候補の CapexPercent（0 は 50 と読む）。広告の増分が 1 件の幅 MaxAdStepBp を超える配分は作らない（丸めて通さない）
        public static readonly int[] CapexPercents = { 50, 75, 25 };

        // 低価格サービスの標準案の候補（値下げ%・広告の割合%）。今の作り（d%・広告 a(X) の全額）を先に置き、同点はそれを残す。値下げは 1%〜d%、広告は 0・半分・全額（PL 裁定 answer-v7 の I2）
        internal static System.Collections.Generic.List<(int Cut, int Ad)> LowPriceVariants(int need)
        {
            int d = 1 + 4 * need / 100;
            var result = new System.Collections.Generic.List<(int, int)>();
            foreach (int cut in new[] { d, (d + 1) / 2, 1 })
                foreach (int ad in new[] { 100, 50, 0 })
                    if (!result.Contains((cut, ad))) result.Add((cut, ad));
            return result;
        }
        public static bool HasSplit(ProposalKind kind) => kind == ProposalKind.CoreRegionAcquisition || kind == ProposalKind.OutOfCoverageExpansion;

        private static bool Split(WorldState state, ProposalCandidate candidate, out Money capex, out long adStep)
        {
            int r = candidate.CapexPercent == 0 ? 50 : candidate.CapexPercent;
            long x = candidate.StandardSize.Raw;
            long revenue = Sr.Read(state, Sr.C7_Revenue, 1);
            // 圏外の拡大と地域獲得は、広告の最も多い 25% の配分でも増分が MaxAdStepBp に収まる大きさまで X を縮める（PL 裁定 answer-v4。
            // 満額の世界: 10000×0.75X×3%÷R ≤ 50 → X ≤ 50R÷225）。3 配分は同じ X で比べる。地域獲得は、純増の上限 0.8pt の後の売上の小さい序盤に
            // どの配分も 50bp を超え、社長に頼まれても 1 件も組めなかった（20261210-a2d1a51a k25）
            if ((candidate.Kind == ProposalKind.OutOfCoverageExpansion || candidate.Kind == ProposalKind.CoreRegionAcquisition) && revenue > 0)
                x = GovernanceMath.Min(x, IsFullWorld(state) ? MaxAdStepBp * revenue / 225 : MaxAdStepBp * revenue / 7500);
            capex = new Money(x * r / 100);
            Money ad = new Money(x * (100 - r) / 100);
            Money basis = IsFullWorld(state) ? new Money(ad.Raw * 3 / 100) : ad;
            if (revenue <= 0)
            {
                // 広告予算は売上に対する率なので、売上がまだ無い創業の会社では率に直せない。従来の換算だと率が上限を桁で超え、設備の案まで作れなかった（20261208-0bdcbdf0）。設備だけの案にする
                adStep = IsFullWorld(state) ? 0 : 3000 * basis.Raw / 1000000; // 免許の無い試験の世界は AdDelta と同じ従来の換算（幅で切らない）
                return true;
            }

            adStep = 10000 * basis.Raw / revenue;
            return adStep <= MaxAdStepBp;
        }

        // 人事の稟議（ringi-spec §12.1）。費用は 1 人 1 期の基準給与（人件費 ÷ 部署の合計員数）から: 採用は 50%／人、研修は員数×10%、職場の更新は員数×25%（標準全更新費）。
        // 採用の人数は 負荷を 100% に戻すのに足りない人数（OrganizationStep.StaffShortfall・士気で変わる 1 人の作業点で数える）・1 人以上
        public const int HirePercentOfWage = 50;
        public const int TrainingPercentOfWage = 10;
        public const int RenewalPercentOfWage = 25;

        // 1 人 1 期の基準給与は、財務諸表の人件費（LaborModel.PersonnelForPlayer）を部署の合計員数で割った額（WBase をそのまま掛けると人件費の約 4 倍になる）。創業から始めた会社は単価（founding-start.md）
        internal static long BaseWage(WorldState state)
        {
            // 創業から始めた会社は単価から（加入者 0 の間は人件費 0 で、割ると 0 になり人事の稟議が作られなかった・founding-start.md）
            if (state.FoundedTick >= 0) return LaborModel.WagePerHead(state).Raw;
            long staff = 0;
            foreach (DepartmentState d in state.Governance.Departments) staff += d.EmployeeCount;
            long perHead = LaborModel.PersonnelForPlayer(state).Raw / GovernanceMath.Max(1L, staff);
            // 人件費が 0 のとき（加入者がいない間）は単価（そのまま割ると費用 0 で人事の稟議が作られない）
            return perHead > 0 ? perHead : LaborModel.WagePerHead(state).Raw;
        }

        // 部長の増員（R-041・OfficerPromotion）。束は候補ごとの Appoint 行で、費用は選んだ人の給与の増分（毎期の固定費・実行の次の期から）
        private static bool BuildPromotion(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = (int)candidate.Kind, ReasonTemplateId = (int)candidate.Kind };
            proposal.Actions = OfficerPromotion.BuildActions(state.Governance, BaseWage(state));
            if (proposal.Actions.Count == 0) return false;
            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return true;
        }

        // 中途の課長採用（ExternalHire）。配属先は候補の CauseId（起案の元の ProposalGenerator が負荷の最も高い部署を渡す）。費用は選んだ人の課長の給与 1 期分（一度）＋次の期からの毎期
        private static bool BuildExternalHire(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind, TitleTemplateId = (int)candidate.Kind, ReasonTemplateId = (int)candidate.Kind };
            proposal.Actions = ExternalHire.BuildActions(state, candidate.CauseId);
            if (proposal.Actions.Count == 0) return false;
            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return true;
        }

        private static bool BuildOrganization(WorldState state, ProposalCandidate candidate, out ProposalState proposal)
        {
            proposal = new ProposalState { Kind = candidate.Kind };
            DepartmentState? target = null;
            foreach (DepartmentState d in state.Governance.Departments) if (d.Id == candidate.CauseId) target = d;
            if (target == null) return false;
            DepartmentState dept = target.Value;
            // 1 人 1 期の基準給与は、財務諸表の人件費（LaborModel.PersonnelForPlayer）を部署の合計員数で割った額（WBase をそのまま掛けると人件費の約 4 倍になる）
            long wage = BaseWage(state);
            long heads = 0;
            long cost;
            OrganizationEffectKind effect;
            if (candidate.Kind == ProposalKind.Hire)
            {
                heads = AnnualIntakeDue(state) ? AnnualIntakeHeads(state, dept) : GovernanceMath.Max(1L, OrganizationStep.StaffShortfall(state, dept));
                cost = wage * heads * HirePercentOfWage / 100;
                effect = OrganizationEffectKind.Hire;
            }
            else if (candidate.Kind == ProposalKind.Training)
            {
                cost = wage * dept.EmployeeCount * TrainingPercentOfWage / 100;
                effect = OrganizationEffectKind.Train;
            }
            else
            {
                cost = wage * dept.EmployeeCount * RenewalPercentOfWage / 100;
                effect = OrganizationEffectKind.Renew;
            }
            if (cost <= 0) return false;
            proposal.TitleTemplateId = (int)candidate.Kind;
            proposal.ReasonTemplateId = (int)candidate.Kind;
            proposal.Actions.Add(new ProposalAction
            {
                Sequence = 0, CommandId = GovernanceConstants.CommandIdPayOrganizationCost, Target0 = dept.Id, Target1 = -1,
                Quantity = heads, Amount = new Money(cost), OrganizationEffect = effect, OrganizationTargetId = dept.Id,
            });
            proposal.Forecast = BaseForecast(candidate, proposal.Actions, PreviousRevenue(state));
            return true;
        }

        internal static long PreviousRevenue(WorldState state) => Sr.Read(state, Sr.C7_Revenue, 1);

        /// <summary>定期採用（通常版・ringi-spec §12.1）を起案する期か: 創業から始めた短縮モードでない世界（通常版）の、年度の第 1 四半期</summary>
        public static bool AnnualIntakeDue(WorldState state) => IsFullWorld(state) && !state.ShowcaseTermEnabled && state.FoundedTick >= 0 && state.FiscalPlan.PlanQuarter == 0;

        /// <summary>定期採用の人数: 目安の人数への不足＋年の離職の見込み（OrganizationStep の離職率の士気の項: 年 1%＋(100−士気)×0.1%）</summary>
        public static long AnnualIntakeHeads(WorldState state, DepartmentState d)
        {
            long shortfall = GovernanceMath.Max(0L, GovernanceBootstrap.TargetHeadcount(state, d.Kind) - d.EmployeeCount);
            long leave = (long)d.EmployeeCount * (100 + 10 * (100 - d.Morale)) / 10000;
            return shortfall + leave;
        }

        /// <summary>専決の判定額に足す値下げの 4 期の減収（ringi-spec §7.1）。値下げの料金を含む束だけ、予測器の減収（RevenueLoss）の正の分を返す。値上げ・増収は 0</summary>
        public static Money PriceCutLoss(WorldState state, System.Collections.Generic.IReadOnlyList<ProposalAction> actions, Money revenueLoss)
        {
            if (revenueLoss.Raw <= 0) return Money.Zero;
            for (int i = 0; i < actions.Count; i++)
            {
                if (actions[i].CommandId != SetPlanPrice) continue;
                if (actions[i].Amount.Raw < state.P[WorldState.IdxCMS(Player, actions[i].Target0, actions[i].Target1)].Raw) return revenueLoss;
            }

            return Money.Zero;
        }

        /// <summary>
        /// 稟議の支出の見込み。AuthorityAmount（専決の判定額）は 4 期の支出＋借入・国債の元本。FourQuarterSpend（ringi-spec §1「当期／4期支出」）は命令ごとの支払い方で数える: 設備は発注額（50/30/20% の分割で 3 期のうちに払い切る・economy.md #19）・人事の費用は一度・部長の給与の増分は毎期（×4）・
        /// 広告は前期売上 × 引き上げ幅 bp × 4 期（広告費は売上の bp・BusinessEconomy）・料金の改定と借入・国債の売買は支出でない（0）。previousRevenue が 0 なら広告の分は数えない
        /// </summary>
        public static ProposalForecast BaseForecast(ProposalCandidate candidate, System.Collections.Generic.List<ProposalAction> actions, long previousRevenue = 0)
        {
            long spend = 0;
            long capital = 0;
            long four = 0;
            long loan = 0;
            bool promotion = AppointBundle.IsAppointKind(candidate.Kind);
            for (int i = 0; i < actions.Count; i++)
            {
                if (promotion && actions[i].RateBp != 1) continue;
                int command = actions[i].CommandId;
                if (command == SetAdBudget && previousRevenue > 0 && actions[i].RateBp > actions[i].Quantity)
                    four += (long)((Int128)previousRevenue * (actions[i].RateBp - actions[i].Quantity) / 10000) * 4;
                if (actions[i].Amount.Raw > 0)
                {
                    if (promotion) four += actions[i].Amount.Raw * 4;
                    else if (command != SetPlanPrice && command != DrawOrRepayLoan && command != TradeGovBond) four += actions[i].Amount.Raw;
                    spend += actions[i].Amount.Raw;
                    // 新規借入・国債の元本は専決の判定額に 1 回足す（4 期の支出には数えない・ringi-spec §7.1）
                    if (command == DrawOrRepayLoan || command == TradeGovBond) loan += actions[i].Amount.Raw;
                    // 配当の支払いも 1 年の正味の現金を減らす資本の流出に数える（設備と同じ「払う物」の行・ForecastReading の NetCash）
                    if (actions[i].CommandId == PlaceCapex || actions[i].CommandId == GovernanceConstants.CommandIdDeclareDividend)
                    {
                        capital += actions[i].Amount.Raw;
                    }
                }
            }

            Money amount = new Money(spend);
            return new ProposalForecast
            {
                CurrentQuarterSpend = amount,
                FourQuarterSpend = new Money(four),
                CapitalLocked = new Money(capital),
                // 判定額＝4 期の支出＋新規借入・国債の元本（値下げの減収は予測器の値が出てから PriceCutLoss で足す）。部長の増員は給与の増分 1 期分（AppointBundle と同じ）
                AuthorityAmount = promotion ? amount : new Money(four + loan),
                // 人事の稟議はシェアを動かさない（効きは部署の人数・研修・老朽）
                ShareDeltaBp = IsOrganization(candidate.Kind) || promotion || candidate.Kind == ProposalKind.ShareholderReturn || candidate.Kind == ProposalKind.LoanRepayment ? 0 : candidate.Need / 2,
                QualityDelta = candidate.Kind == ProposalKind.CongestionRelief ? candidate.Need / 4 : 0,
                ProfitMarginDeltaBp = IsOrganization(candidate.Kind) || promotion || candidate.Kind == ProposalKind.ShareholderReturn || candidate.Kind == ProposalKind.LoanRepayment ? 0 : -candidate.Need / 5,
                Width = 0,
            };
        }
    }
}
