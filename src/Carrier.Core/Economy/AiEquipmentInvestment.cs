using System;
using Carrier.Core.Commands;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Economy
{
    public sealed record AiEquipmentInvestmentOrdered(
        EntityId Company, int Market, int Gen, Money Amount, bool CapClamped) : GameEvent;

    public static class AiEquipmentInvestment
    {
        /// <summary>稼働率がこれを超えた市場に増設する（80%。小事象「故障 3」の headroom 0.20 と同じ境）。戻す先は 70%。</summary>
        private const long CongestHighPct = 80, CongestTargetPct = 70;
        /// <summary>被覆を広げる 1 段（0.05 ＝ presence の閾値と同じ刻み）。採算が合う間だけ段を進める。</summary>
        private const long CovStepBp = 500;
        /// <summary>まだ客の居ない市場での見込みシェアの下限（10%）。0 だと限界効果が 0 で新しい市場に入れない。</summary>
        private const long EntryShareBp = 1_000;

        /// <summary>`T1_ApplyCommands` の末尾（`AiPricing.Apply` の直後）から呼ぶ。</summary>
        public static void Apply(TickCtx x)
        {
            WorldState s = x.S;

            // ループの外で 1 度だけ確保し、会社ごとに書き直して再利用する（CA2014: ループ内 stackalloc の回避）。
            Span<long> desired = stackalloc long[Dim.Markets];
            Span<Money> alloc = stackalloc Money[Dim.Markets];

            for (int c = 1; c < Dim.Companies; c++)                  // AI のみ（j≠0）
            {
                if (!s.CompaniesArr[c].Active) continue;
                if (Law.ForcedRoaming.IsRoaming(s, c)) continue;   // LIC-10c: 免許が無い間は局を動かせないので建てない
                var co = new EntityId(c + 1);
                Money cap = Tick.CapexCap(s, co);                           // 設備発注上限はすべての発注に掛ける

                // ① 義務（PL 裁定 answer-cash2 の W1 の 3）: 運転資金と発注済みの未払いを残した現金の内で、ゲートより先に出す。借りては出さない
                long baseTotal = Ai.AiFunds.BaseNeeds(s, c, desired);
                Money afford = s.Cash[c] - AuctionBidding.WcMin(s, c) - AuctionBidding.CommitBeforePayment(s, c, s.Tick);
                Money placed = Place(x, s, co, desired, baseTotal, Money.Min(cap, afford), alloc);
                cap -= placed;

                // ③ 告知中の競りの留保は、④ 混雑と採算の投資のゲートに使う現金から引く（ロットが無ければ HEAD と同じ動き）。
                // 発注額を現金で頭打ちにはしない（V1 の頭打ちは競りの無い世界でシェアを寄せた・answer-cash2 の W2）
                // ゲート1（§8.1.2 の 4 点の 4 番目）: 現金 < 4 ティック分の opex → 0。**上限計算より先に評価**
                Money cashFloor = AuctionBidding.CashOpexPerTick(s, c) * 4;
                if (s.Cash[c] - placed - Ai.AiBidPolicy.AuctionReserve(s, AuctionParams.Default, c) < cashFloor) continue;

                // 混雑の増設を先に、残りの枠で被覆を広げる（今の客を失う手当てが先。合算して比で配ると、現金の少ない社は
                // m0 の稼働率 120〜157% を 20 期放っておいて被覆を広げ、客を失い続けた・タスク 20261118-968f13f3）
                Span<long> pending = stackalloc long[Dim.Markets];
                long totalCongest = 0;
                for (int m = 0; m < Dim.Markets; m++)
                {
                    pending[m] = Ai.AiFunds.UnpaidIn(s, co, m);
                    long want = CongestionNeed(s, c, m) - pending[m];
                    pending[m] = want < 0 ? -want : 0;           // 混雑の分で使い切らなかった未払いは被覆の分から引く
                    desired[m] = want > 0 ? want : 0;
                    totalCongest += desired[m];
                }
                alloc.Clear();
                cap -= Place(x, s, co, desired, totalCongest, cap, alloc);

                long totalCover = 0;
                long annuity = Ai.AiBidPolicy.AnnuityFactorRaw(Ai.AiBidPolicy.WaccBps(s, c), (int)EconParams.LDepTicks);
                for (int m = 0; m < Dim.Markets; m++)
                {
                    long want = CoverageNeed(s, c, m, annuity) - alloc[m].Raw - pending[m];
                    desired[m] = want > 0 ? want : 0;
                    totalCover += desired[m];
                }
                Place(x, s, co, desired, totalCover, cap, alloc);
            }
        }

        /// <summary>
        /// 混雑の増設（r3・タスク 20261116-c116bda7）: 稼働率 負荷/容量 が 80% を超えたら、70% に戻す容量ぶんの局（現行世代）を求める。
        /// 局の物量 = Δ容量 × C_new(G_0) × perf_0 ／ (cap_base × perf_current)（QualityIndex.Capacity の逆）。
        /// </summary>
        public static long CongestionNeed(WorldState s, int c, int m)
        {
            long cap = QualityIndex.Capacity(s, c, m);
            long load = QualityIndex.Load(s, c, m);
            if (load <= 0 || load * 100 <= cap * CongestHighPct) return 0;
            long perf0 = s.GenPerf[0].Raw, perfCur = s.GenPerf[s.CurrentGen].Raw;
            if (perf0 <= 0 || perfCur <= 0) return 0;
            long capTarget = (load * 100 + CongestTargetPct - 1) / CongestTargetPct;
            Int128 num = (Int128)(capTarget - cap) * NetworkPhysics.CNewG0 * perf0;
            return DivRound.NarrowToInt64(DivRound.Div(num, (Int128)QualityIndex.CapBase * perfCur, Rounding.Ceiling),
                                          "AiEquipmentInvestment.CongestionNeed");
        }

        /// <summary>
        /// 被覆を広げる投資（r3）: 0.05 刻みで、広げた分で増える客の粗利の現在価値が局の代金を上回る間だけ進める（割引は自社の WACC・40 期の年金）。
        /// 客の増え Δn = Σ_g N·s·(1−s)·(θ_g·k' + β_g·w_c)·Δcov（外部選択肢つきロジットの限界効果。s は市場の人口に対する自社の比、客の居ない市場は 10%）。
        /// k' は被覆の効用の傾き（0.90 を超える段は 1/4・SubscriberChoice.CoverageTerm）。
        /// 寿命で減った局の建て替えもこの判定で出る（被覆が下がると同じ段が再び採算に乗る）。
        /// </summary>
        public static long CoverageNeed(WorldState s, int c, int m, long annuityRaw)
        {
            long have = 0;
            for (int g = 0; g < Dim.Gens; g++) have += s.Stations[WorldState.IdxCMG(c, m, g)].Raw;
            long margin = Ai.AiBidPolicy.UnitGrossMargin(s, c, m).Raw;
            if (margin <= 0 || annuityRaw <= 0) return 0;
            // Σ_g N·s(1−s)·(θ·k'+β·w_c) を 1 段（Δcov）あたりの人数で。k' = 1（≤ 0.90）と 1/4（0.90 超）の 2 通り
            Int128 perStep = Int128.Zero, perStepAbove = Int128.Zero;
            for (int g = 0; g < Dim.Segments; g++)
            {
                long nCap = s.N[WorldState.IdxMS(m, g)];
                if (nCap <= 0) continue;
                long own = s.SubN[WorldState.IdxCMS(c, m, g)];
                long shareBp = own * 10_000 / nCap;
                if (shareBp < EntryShareBp) shareBp = EntryShareBp;
                Int128 betaPart = (Int128)SubscriberChoice.BetaOf(g).Raw * QualityIndex.WCovNum / QualityIndex.WDen;
                long theta = SubscriberChoice.ThetaOf(g).Raw;
                Int128 people = (Int128)nCap * shareBp * (10_000 - shareBp) / 100_000_000;
                perStep += people * (theta + betaPart) * CovStepBp / 10_000;
                perStepAbove += people * (theta / SubscriberChoice.CovSlopeAboveDen + betaPart) * CovStepBp / 10_000;
            }
            // 1 段の便益（Q32.32 の人数 × 粗利 × 年金係数）
            Int128 benefitBelow = Benefit(perStep, margin, annuityRaw), benefitAbove = Benefit(perStepAbove, margin, annuityRaw);
            long covBp = (long)((Int128)s.Cov[WorldState.IdxCM(c, m)].Raw * 10_000 / Fx.OneRaw);
            long target = covBp;
            while (target + CovStepBp <= 10_000)
            {
                long costStep = NetworkPhysics.RequiredEquipRawFor(Fx.OneRaw * (target + CovStepBp) / 10_000, m)
                              - NetworkPhysics.RequiredEquipRawFor(Fx.OneRaw * target / 10_000, m);
                if ((target + CovStepBp > SubscriberChoice.CovKneeBp ? benefitAbove : benefitBelow) <= costStep) break;
                target += CovStepBp;
            }
            if (target == covBp) return 0;
            long need = NetworkPhysics.RequiredEquipRawFor(Fx.OneRaw * target / 10_000, m) - have;
            return need > 0 ? need : 0;
        }

        private static Int128 Benefit(Int128 perStep, long margin, long annuityRaw)
            => DivRound.Div(DivRound.Div(perStep * margin, (Int128)Fx.OneRaw, Rounding.Floor) * annuityRaw, (Int128)Fx.OneRaw, Rounding.Floor);

        // 上限 limit の内で市場ごとの希望額を発注する（超えるときは最大剰余法・E-R2）。発注した額の和を返す
        private static Money Place(TickCtx x, WorldState s, EntityId co, Span<long> desired, long total, Money limit, Span<Money> alloc)
        {
            if (total <= 0 || limit.Raw <= 0) return Money.Zero;
            bool capClamped = false;
            if (total > limit.Raw)
            {
                Round.LargestRemainder(limit, desired, alloc);
                capClamped = true;
            }
            else
            {
                for (int m = 0; m < Dim.Markets; m++) alloc[m] = new Money(desired[m]);
            }

            Money sum = Money.Zero;
            for (int m = 0; m < Dim.Markets; m++)                           // マーケットID昇順で発注・0額は発行しない
            {
                if (alloc[m].Raw <= 0) continue;
                alloc[m] = CapToCureLimit(s, co, m, alloc[m]);
                int gen = DeployableGen(s, co, m, alloc[m]);
                if (gen < 0) { alloc[m] = Money.Zero; continue; }
                s.AddCapexOrder(new CapexOrder
                {
                    Company = co, Market = new EntityId(m), Gen = gen,
                    Amount = alloc[m], OrderTick = s.Tick,
                });
                x.Ev.Add(new AiEquipmentInvestmentOrdered(co, m, gen, alloc[m], capClamped));
                sum += alloc[m];
            }
            return sum;
        }

        /// <summary>
        /// 最も新しい世代の免許が工事停止中（制裁の第 4 段）で、量が是正の上限（DeploymentHalt.RemainingCureCapacity）を超えるときは、上限で切る。
        /// 切らないと DeployableGen が停止していない古い世代へ回し、古い世代の局は停止中の免許の義務に数えられず是正が進まない
        /// （自社の 22 型が停止中の上限で切るのと同じ・StarterTemplates.ComplianceNeed）
        /// </summary>
        public static Money CapToCureLimit(WorldState s, EntityId co, int m, Money amount)
        {
            int top = -1;
            for (int g = s.CurrentGen; g >= 0 && top < 0; g--)
                if (TickPipeline.Licensing.HasActiveLicenseForGeneration(s, co, g)) top = g;
            if (top < 0 || TickPipeline.Licensing.CanDeployGeneration(s, co, top, m, amount)) return amount;
            long best = 0;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder != co || lic.Gen != top || !Law.DeploymentHalt.IsHalted(in lic)) continue;
                if (!Law.DeploymentHalt.CureRequiresDeploymentIn(s, in lic, m)) continue;
                long r = Law.DeploymentHalt.RemainingCureCapacity(s, in lic, m);
                if (r > best) best = r;
            }
            return best > 0 && best < amount.Raw ? new Money(best) : amount;
        }

        /// <summary>
        /// 発注する世代: 現行世代から下へ、敷設できる免許を持つ最も新しい世代（FR-205・AUC-16。プレイヤーの T0 の受理と同じ検査。
        /// 判断 20261118-f8916e94 の 4C）。どの世代も敷設できなければ −1（発注しない）。
        /// </summary>
        internal static int DeployableGen(WorldState s, EntityId co, int m, Money amount)
        {
            for (int g = s.CurrentGen; g >= 0; g--)
                if (TickPipeline.Licensing.CanDeployGeneration(s, co, g, m, amount)) return g;
            return -1;
        }
    }
}
