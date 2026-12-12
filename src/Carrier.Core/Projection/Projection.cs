using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Log;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Projection
{
    public static class Projection
    {
        /// <summary>
        /// **投影できる最長の水平線。** `T5_EquipmentGenerations` をそのまま（除外せず）走らせる
        /// ため——`NewGameWorld.LAnn`（告知→切替のリードタイム。4 ティック）以内であれば、
        /// 投影ティック `t..t+H-1` 内で起こる世代切替は必ず「投影開始時点で既に告知済み」である
        /// （`ProjectionGateTests` が `MaxHorizon &lt;= NewGameWorld.LAnn` を主張して前提を守る）。
        /// </summary>
        public const int MaxHorizon = 4;

        public static readonly (string Id, Action<TickCtx> Fn)[] Pipeline = new (string, Action<TickCtx>)[]
        {
            ("T0",  Tick.T0_ValidateCommands),
            ("T1a", Tick.T1a_ApplyCommands),
            ("T1c", Tick.T1c_DividendBookkeeping),
            ("T2",  Tick.T2_CapexPayment),
            ("T4",  Tick.T4_SubscriberMarket),
            ("T5",  Tick.T5_EquipmentGenerations),
            ("T7a", Tick.T7a_Personnel),
            ("T8a", Tick.T8a_AnnualLicenseFees),
            ("S9",  S9_LobbySpend),
            ("T9",  Tick.T9_OpexNonCash),
            ("T10", Tick.T10_Funding),
            ("T11", Tick.T11_CorporateTax),
            ("T13", Tick.T13_StockAutoExec),
            ("T15", Tick.T15_CloseStatements),
            ("AdvanceClock", Tick.AdvanceClock),
        };

        public static void S9_LobbySpend(TickCtx x)
        {
            WorldState s = x.S;
            for (int i = 0; i < s.LobbyCampaigns.Count; i++)
            {
                LobbyCampaign c = s.LobbyCampaigns[i];
                if (LobbyEngine.IsFinished(c)) continue;

                Money inst = LobbyEngine.Installment(in c);
                if (inst.Raw <= 0) continue;

                EconomyLedger.PostCash(x.Buf, LobbyEngine.PlayerId, Account.P16_LobbyingExpense, -inst, FsCode.S9);
                c.Spent += inst;
                s.LobbyCampaigns[i] = c;
            }
        }

        private static readonly (string GapId, string StageId, int OnsetHorizon, string GapText)[] StageExclusionGaps =
        {
            ("T14", "T14", 2, "T14 blackout set held over"),
            ("T3",  "T3",  1, "macro rates (C/Pi/Z) stale under T3 exclusion so interest expense can diverge " +
                    "when player debt > 0"),
            ("T16", "T16", 2, "T16 price re-formation excluded so player stock price (PHat) stays fixed across " +
                    "the projection horizon; price-dependent T13 commands (BuybackShares/IssueEquity/" +
                    "TradeAiShares/ExecuteIpo/ProposeAuthorizedCapital) execute against the stale price " +
                    "for h>=1"),
        };

        private static readonly (string GapId, string GapText)[] FixedFidelityGaps =
        {
            ("LobbyFileCancel", "lobbying filing/cancel not processed"),
            ("LobbyResolution", "lobbying campaign resolution (success/exposure/fine) at completion not projected " +
                                "(S9 pro-rated spend itself IS projected — KI-207)"),
        };

        public static readonly string KnownFidelityGaps = BuildKnownFidelityGaps();

        private static string BuildKnownFidelityGaps()
        {
            HashSet<string> included = CoarseStageIdsIncluded();
            var parts = new List<string>();
            foreach ((string _, string gapText) in FixedFidelityGaps)
                parts.Add(gapText);
            foreach ((string _, string stageId, int _, string gapText) in StageExclusionGaps)
                if (!included.Contains(stageId))
                    parts.Add(gapText);
            return string.Join("; ", parts);
        }

        public static IReadOnlyList<string> ActiveFidelityGapIds(int horizon)
        {
            if (horizon < 1 || horizon > MaxHorizon)
                throw new ArgumentOutOfRangeException(nameof(horizon),
                    horizon, $"Projection.ActiveFidelityGapIds: horizon は 1..{MaxHorizon} の範囲（MaxHorizon）");

            HashSet<string> included = CoarseStageIdsIncluded();
            var ids = new List<string>();
            foreach ((string gapId, string _) in FixedFidelityGaps)
                ids.Add(gapId);
            foreach ((string gapId, string stageId, int onsetHorizon, string _) in StageExclusionGaps)
                if (!included.Contains(stageId) && horizon >= onsetHorizon)
                    ids.Add(gapId);
            return ids;
        }

        /// <summary>
        /// `Pipeline` の各段 ID を `Tick.Pipeline` と同じ粒度へ畳んだ集合（`T1a`／`T1c`→`T1`、
        /// `T7a`→`T7`、`T8a`→`T8`）。段丸ごと除外の判定に使う——`Projection.Pipeline` 側の
        /// 細分 ID のままでは `Tick.Pipeline` の粗い段 ID と文字列比較できないため。
        /// `AdvanceClock` は `Tick.Pipeline` に存在しない合成段なので対象外（畳まずそのまま
        /// 集合へ入れる。どの `StageExclusionGaps` 段 ID とも一致しないため実害は無い）。
        /// </summary>
        private static HashSet<string> CoarseStageIdsIncluded()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach ((string id, _) in Pipeline)
            {
                bool isSubStage = id != "AdvanceClock" && id.Length > 1 && char.IsLetter(id[^1]);
                set.Add(isSubStage ? id[..^1] : id);
            }
            return set;
        }

        /// <summary>
        /// **`s` から `horizon` ティックぶん先読みする。** 純関数（`s` を変更しない）。
        /// `cmds` は最初の投影ティック（t）にのみ適用され、以降のティックは
        /// `Delegation.Delegation.Plan` の計画コマンドのみを積む（
        /// 「待機コマンドの後・末尾へ積む」並び。ただし t+1 以降は待機コマンドが無いため
        /// 計画コマンドのみになる）。
        /// </summary>
        /// <returns>
        /// 長さ `horizon` の `WorldState[]`（各要素は当該投影ティック終了時点の状態）と、
        /// **最初の投影ティックだけの** `Rejection[]`（`t+1` 以降は棄却を収集しない——
        /// 新規のプレイヤー入力が無いティックの棄却は委任執行器由来であり、通常は起きない上、
        /// 収集しても表示先が無いため。設計裁定§1「初回ティックの Rejection[] だけ」）。
        /// </returns>
        public static ProjectionResult Project(WorldState s, IReadOnlyList<ICommand> cmds, int horizon)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (cmds is null) throw new ArgumentNullException(nameof(cmds));
            if (horizon < 1 || horizon > MaxHorizon)
                throw new ArgumentOutOfRangeException(nameof(horizon),
                    horizon, $"Projection.Project: horizon は 1..{MaxHorizon} の範囲（MaxHorizon）");

            // ── 入口で Clone()。以後 `s`（呼び手の状態）には一切触れない ──────────────
            WorldState current = s.Clone();

            // ── AI の CapexOrders をフォーク前に除去（1 回だけ）─────────────────────
            // `Tick.T2_CapexPayment` は `s.CapexOrders` に載っている**全社**の未払い installment を
            // 払う（`Tick.cs`）。フォーク元にAI（FR-605 非公開）の発注済み capex が残っていると、
            // 投影の T2 がそれを払い続けてしまい、AI の投資計画が t+1 以降の被覆（設備・支払）に
            // 漏れる。投影パイプラインは T1d（`AiEquipmentInvestment.Apply`）を走らせないため、
            // 投影中に新しい AI 発注が追加されることは無い——ゆえに「フォーク前に 1 回だけ」で足りる。
            int player = Market.IpoWiring.PlayerSlotOf(current);
            if (player < 0)
                throw new InvalidOperationException("Projection.Project: プレイヤー会社が見つからない");
            EntityId playerId = current.CompaniesArr[player].Id;
            for (int i = current.CapexOrders.Count - 1; i >= 0; i--)
                if (current.CapexOrders[i].Company != playerId)
                    current.CapexOrders.RemoveAt(i);

            var states = new WorldState[horizon];
            IReadOnlyList<Rejection> firstTickRejections = Array.Empty<Rejection>();

            for (int h = 0; h < horizon; h++)
            {
                IReadOnlyList<Delegation.DelegationAction> plan = Delegation.Delegation.Plan(current);
                List<ICommand> tickCmds;
                if (h == 0)
                {
                    tickCmds = new List<ICommand>(cmds.Count + plan.Count);
                    tickCmds.AddRange(cmds);
                }
                else
                {
                    tickCmds = new List<ICommand>(plan.Count);
                }
                for (int i = 0; i < plan.Count; i++) tickCmds.Add(plan[i].Command);

                var ctx = new TickCtx
                {
                    S = current.Clone(),
                    Buf = new LedgerBuffer(),
                    Ev = new EventBuffer(),
                    Commands = tickCmds,
                    VerificationHook = null,   // T18（検証フック）は除外段。Carrier.Verification は Core 外。
                };

                for (int p = 0; p < Pipeline.Length; p++) Pipeline[p].Fn(ctx);

                if (h == 0) firstTickRejections = ctx.Rejected;

                current = ctx.S;
                states[h] = current;
            }

            return new ProjectionResult(states, firstTickRejections);
        }
    }

    /// <summary>
    /// `Projection.Project` の戻り値。**`EventBuffer` を含めない**——
    /// `Tick.cs` の T5 告知ループ（`:1279-1281` 付近。世代交代の告知イベント）が
    /// **未告知の世代の事象を積みうる**ため、フォークの `EventBuffer` をそのまま Shell へ渡すと
    /// `t_ann`（FR-605 非公開の告知ティック）が漏れる。型でこの経路を遮断する
    /// （設計裁定§1「戻り値型に `EventBuffer` を含めない」）。
    /// </summary>
    public sealed class ProjectionResult
    {
        /// <summary>長さ `horizon`。`States[h]` は投影ティック `t+h+1` 終了時点の状態
        /// （`h=0` が最初の投影ティック）。</summary>
        public IReadOnlyList<WorldState> States { get; }

        /// <summary>最初の投影ティックだけの棄却。</summary>
        public IReadOnlyList<Rejection> FirstTickRejections { get; }

        public ProjectionResult(IReadOnlyList<WorldState> states, IReadOnlyList<Rejection> firstTickRejections)
        {
            States = states;
            FirstTickRejections = firstTickRejections;
        }
    }
}
