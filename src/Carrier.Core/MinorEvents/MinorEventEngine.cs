using System;
using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.Rng;

namespace Carrier.Core.MinorEvents
{
    public static class MinorEventEngine
    {
        private const int PlayerSlot = MinorEventCatalog.PlayerSlot;

        /// <summary>`#99 deferred_events` に当該 (market, family) の繰り延べが存在するか（規則 8）。</summary>
        private static bool HasDeferredFor(WorldState s, int market, MinorEventKind family)
            => s.DeferredEvents.Any(d => d.Kind == family && d.Target.Value == market);

        /// <summary>規則 5「未対応」＝ `#99` に滞留する同一 family の件数（G-2 の解釈）。
        /// KI-1330: `docs/core/data-model.md` v1.1.12（D-4003-19）は #87／#99 を別概念と述べており定義が未確定。</summary>
        private static int Unattended(WorldState s, MinorEventKind family)
            => s.DeferredEvents.Count(d => d.Kind == family);

        /// <summary>「上限」列を `Money`（直近 4 ティック売上高比）に換算する。</summary>
        private static Money CapMoney(WorldState s, MinorEventKind family, int variant)
            => Round.Ceil(RevenueBase.Revenue4(s, PlayerSlot), MinorEventCatalog.CapBp(family, variant), Scale.Bp);

        /// <summary>
        /// 「上限」列を状態変数への劣化幅（`Fx`）に換算する。**主担当承認済みの実装判断**
        /// （main への確認 2 点目。判定記録 §「効果の絶対値」節）: 対応（支出）側は
        /// `CapMoney` で上限そのものを支出額とし、未対応側は同じ上限比率を対象変数への
        /// `Fx` 直接デルタとして適用する。数値は `docs/core/game-design.md` §11.2 の確定値の転用であり発明ではない。
        /// </summary>
        private static Fx CapFraction(long bp) => new Fx(bp * Fx.OneRaw / 10_000L);

        /// <summary>規則 1: 発生判定 `u_event = PRNG(seed, Event, tick, market, family)`（鍵から直接引く・stateless）。</summary>
        private static bool DrawPasses(WorldState s, int market, int family)
        {
            ulong u = Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.Event, s.Tick.Value, market, family, 0, 0);
            return Rng.Rng.ToUnitFx(u).Raw < MinorEventCatalog.EventRateBp * Fx.OneRaw / 10_000L;
        }

        /// <summary>
        /// 規則 8（繰り延べ中の組は判定しない）・規則 4（3 ティック連続提示の禁止）・規則 2（同一組は ID 昇順 1 件）を通った
        /// 「トリガ条件を満たす組」を、ID 昇順（family → variant）・同順位は市場の回転順（`tick % 市場数` 起点）で返す。
        /// </summary>
        private static List<(MinorEventKind Family, int Variant, int Market, int Rot)> TriggeredPairs(WorldState s)
        {
            var list = new List<(MinorEventKind Family, int Variant, int Market, int Rot)>();
            int start = s.Tick.Value % Dim.Markets;
            for (int fi = 0; fi < Dim.Families; fi++)
            {
                var family = (MinorEventKind)fi;
                bool blocked = s.FamilyPresentedRecent[WorldState.IdxFH(fi, 0)]
                             && s.FamilyPresentedRecent[WorldState.IdxFH(fi, 1)];
                if (blocked) continue;                                          // 規則 4
                for (int m = 0; m < Dim.Markets; m++)
                {
                    if (HasDeferredFor(s, m, family)) continue;                 // 規則 8
                    int variant = MinorEventCatalog.SelectVariant(s, family, m); // 規則 2
                    if (variant != 0) list.Add((family, variant, m, (m - start + Dim.Markets) % Dim.Markets));
                }
            }
            list.Sort((x, y) =>
            {
                int c = ((int)x.Family * 4 + x.Variant).CompareTo((int)y.Family * 4 + y.Variant);
                return c != 0 ? c : x.Rot.CompareTo(y.Rot);
            });
            return list;
        }

        private static (MinorEventKind Family, int Variant, int Market) DefaultCandidate(WorldState s)
        {
            int start = s.Tick.Value % Dim.Markets;
            for (int k = 0; k < Dim.Markets; k++)
            {
                int m = (start + k) % Dim.Markets;
                if (!HasDeferredFor(s, m, MinorEventKind.Failure)) return (MinorEventKind.Failure, 2, m);
            }
            return (MinorEventKind.Failure, 2, start);   // 全市場が繰り延べ中という上限30に近い極限状態の最終手段
        }

        /// <summary>放置で失効した事象の `Choice`（応答なし。`-2` は規則 5 のエスカレーション）。</summary>
        public const int ChoiceLapsed = -3;

        /// <summary>提示から応答なしでこのティック数が過ぎると失効する（E1-1「放置（2 ティック品質低下）」）。</summary>
        public const int NeglectLapseTicks = 2;

        /// <summary>
        /// 放置の掃き出し: 提示から <see cref="NeglectLapseTicks"/> ティック応答がない事象を失効させ、
        /// 「未対応時の作用先」を 1 回だけ動かす。当ティックの提示より前に行う（提示した瞬間に失効させない）。
        /// 規則 5: 同一 family の未対応（#99）が 4 件を超えていれば作用先は増やさず、`violations`／`O_*` を 1 段階上げる。
        /// </summary>
        private static void SweepNeglected(WorldState s, LedgerBuffer buf, EventBuffer ev)
        {
            for (int i = 0; i < s.MinorEventLog.Count; i++)
            {
                MinorEvent e = s.MinorEventLog[i];
                if (e.Resolved || s.Tick.Value - e.RaisedTick.Value < NeglectLapseTicks) continue;
                if (Unattended(s, e.Kind) > 4)
                {
                    MinorEventEffects.ApplyUnattendedEscalation(s, buf, ev, e);
                    WriteLogResolved(s, e, choice: -2);
                    ev.Add(new MinorEventEscalated(e.Id, e.Kind, s.Tick));
                }
                else
                {
                    MinorEventEffects.ApplyNeglect(s, e);
                    WriteLogResolved(s, e, choice: ChoiceLapsed);
                    ev.Add(new MinorEventResolved(e.Id, e.Kind, e.Variant, ChoiceLapsed, s.Tick));
                }
            }
        }

        /// <summary>Tick 段（`T6_Politics` 末尾）から呼ぶ生成本体。</summary>
        public static void Generate(WorldState s, LedgerBuffer buf, EventBuffer ev)
        {
            SweepNeglected(s, buf, ev);

            // 規則 1・2: 毎ティック各 (market, family) を抽選し、通った組が新規候補（ID 昇順）。
            var triggered = TriggeredPairs(s);
            var cands = new List<(MinorEventKind Family, int Variant, int Market)>();
            foreach (var p in triggered)
                if (DrawPasses(s, p.Market, (int)p.Family)) cands.Add((p.Family, p.Variant, p.Market));
            // 規則 2: 0 件なら、トリガを満たす候補の ID 昇順の先頭を強制する。候補も無ければ E1-2 を既定とする。
            if (cands.Count == 0)
                cands.Add(triggered.Count > 0
                    ? (triggered[0].Family, triggered[0].Variant, triggered[0].Market)
                    : DefaultCandidate(s));

            var fired = new List<MinorEvent>(s.DeferredEvents);
            fired.Sort((a, b) =>
            {
                int c = a.RaisedTick.Value.CompareTo(b.RaisedTick.Value);
                return c != 0 ? c : a.Id.Value.CompareTo(b.Id.Value);
            });
            // 規則 2・3: 繰り延べ分が最優先・合計 3 件まで。ID は枠に残った新規だけに振る。
            for (int i = 0; i < cands.Count && fired.Count < 3; i++)
                fired.Add(new MinorEvent
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Kind = cands[i].Family,
                    Target = new EntityId(cands[i].Market),
                    RaisedTick = s.Tick,
                    Resolved = false,
                    Variant = cands[i].Variant,
                    Choice = -1,
                });
            if (fired.Count > 3) fired = fired.GetRange(0, 3);

            Money budget = Round.Ceil(RevenueBase.Revenue4(s, PlayerSlot), TotalImpactBudgetBp, Scale.Bp);
            Money cumulative = Money.Zero;
            var presentedFamilies = new bool[Dim.Families];

            foreach (MinorEvent e in fired)
            {
                Money cap = CapMoney(s, e.Kind, e.Variant);
                bool overBudget = (cumulative + cap) > budget;
                bool alreadyDeferred = s.DeferredEvents.Any(d => d.Id == e.Id);

                if (overBudget)
                {
                    // 規則 3: 繰り延べる。規則 5: 同一 family の未対応が 4 件を超えていれば
                    // ここでエスカレーションし、繰り延べのまま放置しない（`docs/core/detailed-design/40-03-politics-law.md` §7）。
                    int unattended = Unattended(s, e.Kind);
                    if (unattended > 4)
                    {
                        MinorEventEffects.ApplyUnattendedEscalation(s, buf, ev, e);
                        RemoveFromDeferred(s, e.Id);
                        WriteLogResolved(s, e, choice: -2);
                        ev.Add(new MinorEventEscalated(e.Id, e.Kind, s.Tick));
                    }
                    else
                    {
                        if (!alreadyDeferred) s.DeferredEvents.Add(e);
                        ev.Add(new MinorEventDeferred(e.Id, e.Kind, e.Variant, s.Tick));
                    }
                    continue;
                }

                cumulative += cap;
                if (alreadyDeferred) RemoveFromDeferred(s, e.Id);
                UpsertLogUnresolved(s, e);
                presentedFamilies[(int)e.Kind] = true;
                ev.Add(new MinorEventRaised(e.Id, e.Kind, e.Variant, e.Target, s.Tick));
            }

            // 規則 4 の履歴シフト（毎ティック末尾）。
            for (int f = 0; f < Dim.Families; f++)
            {
                s.FamilyPresentedRecent[WorldState.IdxFH(f, 1)] = s.FamilyPresentedRecent[WorldState.IdxFH(f, 0)];
                s.FamilyPresentedRecent[WorldState.IdxFH(f, 0)] = presentedFamilies[f];
            }
        }

        // `docs/core/game-design.md` 894 行「1 ティックの合計損益影響の上限を、直近 4 ティック売上高の 3.0% とする」
        // ［本書・確定値］。`Law.LawParams.MaterialityBp`（REG-10 の 3%）と同値だが**別概念**
        // （REG-10 は重要規制裁定の閾値、本値は小粒事象の合算上限）——値の一致は docs/core/game-design.md 896 行
        // 「これにより小粒事象が REG-10 の重要性閾値に到達せず…」という設計意図そのものであり、
        // 二重定義ではなく同じ 3.0% を意図的に共有している。独立した定数として複製する
        // （`Law` 層の定数を直接読むと層を跨ぐため。`GameConstants.LDep` と同型の理由）。
        private const long TotalImpactBudgetBp = 300;

        private static void RemoveFromDeferred(WorldState s, EntityId id)
        {
            for (int i = s.DeferredEvents.Count - 1; i >= 0; i--)
                if (s.DeferredEvents[i].Id == id) { s.DeferredEvents.RemoveAt(i); return; }
        }

        private static void UpsertLogUnresolved(WorldState s, MinorEvent e)
        {
            for (int i = 0; i < s.MinorEventLog.Count; i++)
                if (s.MinorEventLog[i].Id == e.Id) { s.MinorEventLog[i] = e; return; }
            // セーブ（Serializer.WriteEvents）は Id 昇順で書く。追加も Id の順に差し込み、読み戻しても記録を順に見る処理の結果が変わらないようにする
            int at = s.MinorEventLog.Count;
            while (at > 0 && s.MinorEventLog[at - 1].Id.Value > e.Id.Value) at--;
            s.MinorEventLog.Insert(at, e);
        }

        private static void WriteLogResolved(WorldState s, MinorEvent e, int choice)
        {
            e.Resolved = true; e.Choice = choice;
            UpsertLogUnresolved(s, e);
        }

        // ── `RespondToMinorEvent`（C-23）: T0 検証 ────────────────────────────
        public static ReasonCode Validate(WorldState s, RespondToMinorEvent cmd)
        {
            int ci = cmd.Company.Value - 1;
            if (ci < 0 || ci >= Dim.Companies) return ReasonCode.UnknownCompany;
            if (!Market.CapitalActions.IsPlayer(s, ci)) return ReasonCode.MinorEventNotPlayerCompany;
            int idx = FindLogIndex(s, cmd.Event);
            if (idx < 0) return ReasonCode.MinorEventNotFound;
            if (s.MinorEventLog[idx].Resolved) return ReasonCode.MinorEventAlreadyResolved;
            MinorEvent e = s.MinorEventLog[idx];
            int n = MinorEventCatalog.ChoiceCount(e.Kind, e.Variant);
            if (cmd.Choice < 0 || cmd.Choice >= n) return ReasonCode.MinorEventChoiceOutOfRange;
            return ReasonCode.None;
        }

        private static int FindLogIndex(WorldState s, EntityId id)
        {
            for (int i = 0; i < s.MinorEventLog.Count; i++) if (s.MinorEventLog[i].Id == id) return i;
            return -1;
        }

        /// <summary>`T1_ApplyCommands` から呼ぶ適用本体。`Validate` が緑を返した後にのみ呼ばれる前提。</summary>
        public static void Apply(WorldState s, LedgerBuffer buf, EventBuffer ev, RespondToMinorEvent cmd)
        {
            int idx = FindLogIndex(s, cmd.Event);
            if (idx < 0) return; // T0 が守るため到達しない
            MinorEvent e = s.MinorEventLog[idx];
            MinorEventEffects.ApplyChoice(s, buf, ev, e, cmd.Choice);
            e.Resolved = true; e.Choice = cmd.Choice;
            s.MinorEventLog[idx] = e;
            ev.Add(new MinorEventResolved(e.Id, e.Kind, e.Variant, cmd.Choice, s.Tick));
        }
    }
}
