using System;
using Carrier.Core.Commands;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Politics
{
    /// <summary>
    /// **政治・世論・選挙・ロビイングのティック段への接続点**（40-03 §2.2）。
    ///
    /// | 段 | 33 §11.2 の段 | 本クラス |
    /// |---|---|---|
    /// | **T6** | 4 世論の更新・5 レジーム移行の進行 | <see cref="CaptureT6"/> → <see cref="T6(TickCtx)"/> |
    /// | **T8** | 12 ロビイング・13 選挙 | <see cref="T8(TickCtx)"/>（完全形は <see cref="T8WithLobbyTick(TickCtx)"/>） |
    /// | **T14** | 16 ブラックアウト集合 | <see cref="ElectionBlackout.Contribute"/> |
    ///
    /// ### ★ 「採取 → 上書き」方式を採る理由（重要）
    /// `Tick.T6_Politics` には M1 の暫定コードが残っており、**33 の条文と食い違う**:
    /// SCANDAL を `X − (X&gt;&gt;5)`（＝ ×0.96875）で減衰させ（条文は **×0.85**）、
    /// `regime_transition_progress` を**デクリメント**する（PL-9 は 0→4 の**インクリメント**）。
    /// 共有ファイルは追記のみで既存行を消せないため、
    /// **T6 冒頭で期首値を採取し、T6 末尾で条文どおりの値に上書きする。**
    /// これにより暫定コードの効果は完全に打ち消され、**削除を 1 行も伴わずに条文が成立する。**
    /// （`Election` ストリームを世論ノイズに使っている暫定行は無害化される ——
    ///   結果が消費されないため。契約上の衛生は D-M3P-6 に回付。）
    ///
    /// ### ★ パラメータは引数で受ける（34 §4.1 R-2・FR-821／FR-932）
    /// 40-03 §0.4 の署名は `Step(WorldState s, in PoliticsParams P, …)` である。
    /// **書き換え可能な静的状態をティックの入力にしてはならない** ——
    /// セーブに含まれない環境変数が結果を変えると、同一セーブ・同一行動列の再生一致（FR-821）が壊れる。
    /// ∴ <see cref="Params"/> は **get のみ**であり、注入が要る呼び出し側は
    /// `PoliticsParams` を引数に取る多重定義を使う。
    /// </summary>
    public static class PoliticsStep
    {
        /// <summary>
        /// 出荷既定のパラメータ束。ロビイングの標準化係数と ΔV_flip は値が無く null で、起票は拒否される DEFER(D-11)。
        /// **setter を持たない** —— 差し替えが要る場合は引数付きの多重定義を用いる。
        /// </summary>
        public static PoliticsParams Params { get; } = PoliticsParams.Default();

        // ── T6 ────────────────────────────────────────────────────────────────

        /// <summary>**T6 の冒頭で呼ぶ**。世論・SCANDAL・移行進捗の期首値を採取する。</summary>
        public static void CaptureT6(TickCtx x)
        {
            WorldState s = x.S;
            for (int i = 0; i < Dim.Opinion; i++) x.OpeningOpinion[i] = s.Opinion[i];
            x.OpeningScandal = s.Scandal;
            x.OpeningRegimeProgress = s.RegimeTransitionProgress;
        }

        /// <summary>**T6 の末尾で呼ぶ**（出荷既定のパラメータで）。</summary>
        public static void T6(TickCtx x) => T6(x, Params);

        /// <summary>
        /// **33 §11.2 の第 4 段「世論の更新」・第 5 段「レジーム移行の進行」**。
        /// 期首値から条文どおりに再計算し、**当段のそれまでの書込を上書きする。**
        /// </summary>
        public static void T6(TickCtx x, PoliticsParams p)
        {
            WorldState s = x.S;

            OpinionModel.Step(s, p, x.OpeningOpinion, x.OpeningScandal,
                              nationalWeightedQuality: Economy.QualityIndex.NationalPopWeightedQuality(s),
                              industryGrowth8: Economy.IndustryAggregate.Growth8(s));
            x.Ev.Add(new OpinionUpdated(s.Opinion[OpinionModel.IAfford], s.Opinion[OpinionModel.ICover],
                                        s.Opinion[OpinionModel.IBigBiz], s.Opinion[OpinionModel.IIndustry],
                                        s.Scandal));

            // ── 第 5 段: レジーム移行の進行（PL-9）──
            //   **進捗は 0 → 4 に単調増加する**（暫定コードのデクリメントを打ち消す）。
            int k = x.OpeningRegimeProgress;
            if (k < p.RegimeTransitionTicks) k += 1;
            s.RegimeTransitionProgress = k;
            //   ★ 連続値 8 項の線形移行・離散値 5 項の一括切替は **旧レジームを保持する状態が無いため
            //      配線できない**（→ 欠陥 D-M3P-3）。純関数 `RegimeTransition.*` は実装済み。DEFER(D-53)
        }

        // ── T8 ────────────────────────────────────────────────────────────────

        /// <summary>
        /// **T8 の第 12〜13 段**のうち、共有段の暫定コードと衝突しない部分。
        /// (a) ロビイングの起票・中止コマンドの処理（LOB-2・LOB-3）
        /// (b) 選挙（PL-1a・PL-5・PL-6）
        ///
        /// (c) ロビイングの按分支出と決着は含まない（<see cref="T8WithLobbyTick(TickCtx)"/> が持つ）。
        /// </summary>
        public static void T8(TickCtx x) => T8(x, Params);

        /// <inheritdoc cref="T8(TickCtx)"/>
        public static void T8(TickCtx x, PoliticsParams p)
        {
            ApplyLobbyCommands(x, p);
            Election(x, p);
        }

        /// <summary>
        /// **33 §11.2 の第 12 段（ロビイング）＋ 第 13 段（選挙）の完全形。**
        /// 段内の順序は **起票・中止 → 按分支出と決着 → 選挙** である ——
        /// 起票をキャンペーンの進行より前に置かないと、**起票したティックが期間 D に算入されず
        /// 完了が 1 ティック遅れ、LOB-2「対象の確定ティックまでに完了しなければならない」を
        /// 取りこぼしうる。**
        /// </summary>
        public static void T8WithLobbyTick(TickCtx x) => T8WithLobbyTick(x, Params);

        /// <inheritdoc cref="T8WithLobbyTick(TickCtx)"/>
        public static void T8WithLobbyTick(TickCtx x, PoliticsParams p)
        {
            ApplyLobbyCommands(x, p);
            T8LobbyTick(x, p);
            Election(x, p);
        }

        /// <summary>LOB-2・LOB-3 のコマンド処理。**受理判定は例外にせず `Rejection` で返す**（40-01 §5.2 規約 3）。</summary>
        public static void ApplyLobbyCommands(TickCtx x) => ApplyLobbyCommands(x, Params);

        /// <inheritdoc cref="ApplyLobbyCommands(TickCtx)"/>
        public static void ApplyLobbyCommands(TickCtx x, PoliticsParams p)
        {
            WorldState s = x.S;
            for (int i = 0; i < x.Commands.Count; i++)
            {
                switch (x.Commands[i])
                {
                    case FileLobbyCampaign f:
                    {
                        if (f.Company != LobbyEngine.PlayerId)
                        { x.Rejected.Add(new Rejection(i, ReasonCode.UnknownCompany, "LOB-1: ロビイングはプレイヤーのみ")); break; }
                        bool ok = LobbyEngine.TryStart(s, p, f.SubjectKind, f.Key0, f.Key1,
                                                       f.Budget, f.Duration, out EntityId id, out LobbyRejectReason r);
                        if (ok) x.Ev.Add(new LobbyCampaignStarted(id, f.SubjectKind, f.Budget, f.Duration));
                        else x.Rejected.Add(new Rejection(i, MapReason(r), "lobbying.md §5.1／§5.5 " + r));
                        break;
                    }
                    case CancelLobbyCampaign c:
                    {
                        if (!LobbyEngine.Cancel(s, p, c.Campaign, x.Buf, x.Ev))
                            x.Rejected.Add(new Rejection(i, ReasonCode.LobbyCampaignNotFound, "LOB-3"));
                        break;
                    }
                    default: break;
                }
            }
        }

        /// <summary>**33 §11.2 第 12 段 ロビイング**の按分支出と決着（LOB-3・LOB-9・LOB-10）。</summary>
        public static void T8LobbyTick(TickCtx x) => T8LobbyTick(x, Params);

        /// <inheritdoc cref="T8LobbyTick(TickCtx)"/>
        public static void T8LobbyTick(TickCtx x, PoliticsParams p) => LobbyEngine.Step(x.S, p, x.Buf, x.Ev);

        /// <summary>**33 §11.2 第 13 段 選挙**（40-03 §6.1）。</summary>
        public static void Election(TickCtx x) => Election(x, Params);

        /// <summary>
        /// 得票率を公開し（PL-5）、`u_elec` で勝者を抽選し、交代なら `RegimeChanged` を発行する。
        /// </summary>
        public static void Election(TickCtx x, PoliticsParams p)
        {
            WorldState s = x.S;
            if (s.ShowcaseTermEnabled || !ElectionEngine.IsElectionTick(s.Tick, p)) return;

            Span<Fx> shares = stackalloc Fx[ElectionEngine.RegimeCount];
            Span<Fx> weights = stackalloc Fx[ElectionEngine.RegimeCount];
            // n_r（連続在任期数）は保持する状態が無く 0 を渡す（ElectionEngine.Poll・DEFER(D-54)）
            ElectionEngine.Poll(s, p, shares, weights);

            x.Ev.Add(new PollPublished(s.Tick, shares[0], shares[1], shares[2]));   // PL-5: 公開

            Fx u = ElectionEngine.DrawU(s, s.Tick);          // [NonDisclosure]。事象に載せない
            Regime winner = ElectionEngine.Pick(weights, u);

            s.ElectionIndex += 1;
            if (winner != s.Regime)
            {
                Regime from = s.Regime;
                s.Regime = winner;
                s.RegimeTransitionProgress = 0;              // PL-9: t₀+1 から 4 ティックで移行
                x.Ev.Add(new RegimeChanged(from, winner, s.Tick));
            }
            else x.Ev.Add(new RegimeRetained(winner, s.Tick));
        }

        private static ReasonCode MapReason(LobbyRejectReason r) => r switch
        {
            LobbyRejectReason.BelowMinBudget => ReasonCode.LobbyBudgetBelowMin,
            LobbyRejectReason.ConcurrentLimit or LobbyRejectReason.PerCycleLimit => ReasonCode.LobbyCampaignLimit,
            _ => ReasonCode.LobbyCampaignInvalid,
        };
    }
}
