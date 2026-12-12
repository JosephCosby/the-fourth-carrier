using Carrier.Core.Commands;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    /// <summary>
    /// 政治・世論・選挙・ロビイングが発行する事象。**40-01 §5.4「`[NonDisclosure]` の値を載せない」**。
    ///
    /// ### 非開示の規律（contracts/non-disclosure・33 §3.7c・FR-505）—— 本ファイルの設計根拠
    /// 載せてはならない量: `u_election`・`u_lobby`・`u_expose`・`p_success`・裁定の `a`／`c₁`〜`c₃`。
    ///
    /// **さらに「載せれば逆算できる量」も載せない。** 具体的には:
    /// - **ℓ（ロビイングの効果量）を事象に載せない。** `ℓ = min(0.20, 0.25 × p_success)` は
    ///   **p_success について可逆**であり、載せれば LOB-5（p_success 非開示）が空文になる。
    /// - **ロビイングの成否そのものを事象にしない。** LOB-5 は
    ///   「UI が表示するのは予算・期間・**発覚時のペナルティの内容**のみ」と定める。
    ///   成否を出すと `u_lobby &lt; p_success` の 1 ビットが漏れ、**偵察ロードで予算を振って
    ///   p_success を二分探索できる。** 開示されるのは LOB-7 の**定性シグナル 3 段階**のみである。
    ///
    /// **開示してよいもの**: 世論 4 変数と SCANDAL（PL-4）・得票率 v_r（PL-5）・政権交代（PL-10）・
    /// ロビイングの起票／中止（プレイヤー自身の操作）・**発覚**（LOB-11「発覚は公開情報になる」）。
    /// </summary>
    public sealed record OpinionUpdated(Fx Afford, Fx Cover, Fx BigBiz, Fx Industry, Fx Scandal) : GameEvent;

    /// <summary>PL-5: 得票率は**選挙前に正確に公開される**。抽選だけが不確実である。</summary>
    public sealed record PollPublished(TickIndex Tick, Fx VoteLib, Fx VoteSoc, Fx VoteInd) : GameEvent;

    /// <summary>PL-6: 選挙結果は (D-2) の対象事象④。PL-10: 移行スケジュールは t₀ に全期間分が公開される。</summary>
    public sealed record RegimeChanged(Regime From, Regime To, TickIndex T0) : GameEvent;

    /// <summary>選挙が行われたが政権が交代しなかった場合（現職続投）。</summary>
    public sealed record RegimeRetained(Regime Regime, TickIndex Tick) : GameEvent;

    /// <summary>LOB-2: 起票（対象種別・予算・期間はプレイヤー自身の入力であり公開情報）。</summary>
    public sealed record LobbyCampaignStarted(EntityId Campaign, int SubjectKind, Money Budget, int Duration) : GameEvent;

    /// <summary>LOB-3: 中止。**既支出分は戻らず、event_key も前進しない。**</summary>
    public sealed record LobbyCampaignCancelled(EntityId Campaign, Money SpentSoFar) : GameEvent;

    public sealed record LobbyCampaignDiscardedUncalibrated(EntityId Campaign, Money SpentSoFar) : GameEvent;

    /// <summary>
    /// LOB-7: **定性シグナルの開示**（成否を問わない）。対象事案の不利度指数 a を
    /// **3 段階に量子化**したもの（0 ＝ 見通しは良好／1 ＝ 不透明／2 ＝ 厳しい）。
    /// **a の数値・c₁〜c₃・u は開示しない。**
    /// </summary>
    public sealed record LobbySignalDisclosed(EntityId Campaign, int Level) : GameEvent;

    /// <summary>LOB-11: **発覚は公開情報になる**（世論パネルに表示される）。課徴金は L × 2.0（S7）。</summary>
    public sealed record LobbyExposed(EntityId Campaign, Money Fine) : GameEvent;

    /// <summary>LOB-10④: 遵法フラグ。以後 8 ティック、裁定の a に +0.15 が加算される。</summary>
    public sealed record ComplianceFlagged(TickIndex Until) : GameEvent;

    /// <summary>SCANDAL の加算（ロビイング発覚・制裁金・ストライキ）。値は公開（PL-4）。</summary>
    public sealed record ScandalRaised(Fx NewScandal) : GameEvent;
}
