using System;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    /// <summary>発行承認枠の状態（32 §9.3 の状態機械を 1 語で表したもの）。</summary>
    public enum AuthState
    {
        /// <summary>枠なし。</summary>
        None = 0,
        /// <summary>付議済み・効力発生前（`t &lt; 付議 + D_auth`）。**この間は 1 株も発行できない。**</summary>
        Pending = 1,
        /// <summary>発効中（`付議 + D_auth ≤ t &lt; auth_expiry`）。</summary>
        Effective = 2,
        /// <summary>失効（`t ≥ auth_expiry`）。**未使用分は消滅し繰り越さない。**</summary>
        Expired = 3,
    }

    /// <summary>
    /// 発行承認枠（32 §9.3。FR-849。引き渡し #20）。
    ///
    /// ```
    /// 決議:  g ≤ g_max = 0.07 · S_t                     ［確定］
    ///        ブラックアウト中は付議できない（FR-849②）
    ///        効力発生 = 付議ティック + D_auth ,  D_auth = 2
    ///        有効期間 = 効力発生から 4 ティック
    /// 失効:  auth_expiry 到達時に auth_remaining ← 0（未使用分は消滅・繰り越さない）
    /// 消費:  増資 m 株の実行時に auth_remaining ← auth_remaining − m
    /// ```
    ///
    /// ### 本機構が塞いでいる裏技
    /// **都度の発行承認である**（FR-849①。期間ごとに自動で最大値へリセットされる常設枠にしてはならない）。
    /// 常設枠なら、プレイヤーは恒常的に枠を最大に維持するだけでよく、
    /// **「枠を事前に広げようとすれば決議のリードタイムがかかるため偵察なしには準備できない」**
    /// という吸収層の論拠が働かない（企画書 §6.3.2(D-2)）。
    /// **決議自体をブラックアウト対象に含める**のも同じ理由である（FR-849②）——
    /// 事象確定の直前に決議を打てるなら `D_auth` は事象前に消化でき、吸収層が空文化する。
    ///
    /// ### 状態の格納（[GameState] を増やさない）
    /// **付議された枠 `g` を保持する専用フィールドは目録に無い**（#50・#51・#52 の 3 本だけ）。
    /// ∴ **`#50 auth_remaining` に付議時点で `g` を格納し、`#52 auth_pending_tick` が
    /// 立っている間は「発効していない」ものとして扱う。**
    /// 可用性の判定は常に <see cref="StateAt"/>（＝ ティックの関数）で行い、
    /// **段の配置に依存しない** —— 失効処理をどの段に置くかで境界が 1 ティックずれる事故を防ぐ。
    /// </summary>
    public static class CapitalAuthorization
    {
        public static AuthState StateAt(WorldState s, TickIndex t, in CapitalParams p)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (!s.AuthPendingTick.HasValue) return AuthState.None;
            if (t.Value >= s.AuthExpiry.Value) return AuthState.Expired;
            if (t.Value < s.AuthPendingTick.Value.Value + p.DAuth) return AuthState.Pending;
            return AuthState.Effective;
        }

        /// <summary>ティック `t` に発行に使える残枠（株数）。発効前・失効後は 0。</summary>
        public static long AvailableAt(WorldState s, TickIndex t, in CapitalParams p)
            => StateAt(s, t, in p) == AuthState.Effective ? s.AuthRemaining : 0;

        /// <summary>`g_max = 0.07 · S_t`（**切り捨て**。32 §4.7 #7「枠は切り捨て」）。</summary>
        public static long MaxResolutionShares(long sharesOutstanding, in CapitalParams p)
        {
            if (sharesOutstanding <= 0) return 0;
            return (long)DivRound.Div((Int128)sharesOutstanding * p.GMaxBps, (Int128)10_000, Rounding.Floor);
        }

        /// <summary>付議（`C-13`）の受理判定。**拒否理由を返す純関数**（状態を変更しない）。</summary>
        public static AuthRejectReason CanPropose(WorldState s, int company, long shares, TickIndex t, in CapitalParams p)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (company < 0 || company >= Dim.Companies) return AuthRejectReason.UnknownCompany;
            // 32 §5.7・FR-606: 資本政策を行うのはプレイヤー会社のみ。
            // **#50〜#52 は会社次元を持たないスカラ**であるため、会社を検査しないと
            // 「プレイヤーの枠」を AI 競合が使う形になる。
            if (!CapitalActions.IsPlayer(s, company)) return AuthRejectReason.NotPlayerCompany;
            if (shares <= 0) return AuthRejectReason.NonPositive;
            // FR-849②: ブラックアウト中は付議できない
            if (TradingBlackout.IsBlackout(s, t)
                && TradingBlackout.IsProhibitedDuringBlackout(CapitalOperation.AuthorizedCapitalResolution))
                return AuthRejectReason.Blackout;
            // 上場後にのみ有効化される（32 §9.7 の 7 機構のひとつ）
            if (!s.ListedSince.HasValue) return AuthRejectReason.NotListed;
            if (shares > MaxResolutionShares(s.S[company], in p)) return AuthRejectReason.ExceedsGMax;
            // 既に有効な枠がある間は重ねて付議できない（都度の発行承認。FR-849①）
            AuthState st = StateAt(s, t, in p);
            if (st == AuthState.Pending || st == AuthState.Effective) return AuthRejectReason.AlreadyOutstanding;
            return AuthRejectReason.None;
        }

        /// <summary>付議の適用。受理判定を通っていることを前提とする。</summary>
        public static bool Propose(WorldState s, int company, long shares, TickIndex t, in CapitalParams p)
        {
            if (CanPropose(s, company, shares, t, in p) != AuthRejectReason.None) return false;
            s.AuthRemaining = shares;
            s.AuthPendingTick = t;
            s.AuthExpiry = new TickIndex(t.Value + p.DAuth + p.AuthValidity);
            return true;
        }

        /// <summary>
        /// 失効の帳簿処理（べき等）。**判定は <see cref="StateAt"/> が持つため、
        /// 本メソッドを呼ばなくても枠は使えない。** 状態を掃除するだけである。
        /// </summary>
        public static void Step(WorldState s, TickIndex t, in CapitalParams p)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (!s.AuthPendingTick.HasValue) return;
            if (t.Value >= s.AuthExpiry.Value)
            {
                s.AuthRemaining = 0;              // 未使用分は消滅する（繰り越さない。検査点 V-C1）
                s.AuthPendingTick = null;
            }
        }

        /// <summary>枠の消費（増資の実行時）。残枠を超える消費は行わない。</summary>
        public static void Consume(WorldState s, long shares)
        {
            if (shares <= 0) return;
            if (shares > s.AuthRemaining)
                throw new InvalidOperationException(
                    $"発行承認枠を超える消費 {shares} > {s.AuthRemaining}（検査点 V-C2）");
            s.AuthRemaining -= shares;
        }
    }

    /// <summary>発行承認枠の拒否理由（`ReasonCode` を汚さないための局所列挙）。</summary>
    public enum AuthRejectReason
    {
        None = 0,
        UnknownCompany = 1,
        NonPositive = 2,
        /// <summary>ブラックアウト中の付議（FR-849②）。</summary>
        Blackout = 3,
        /// <summary>`g > g_max·S`（32 §9.3）。</summary>
        ExceedsGMax = 4,
        /// <summary>既に付議済み・発効中の枠がある（都度の発行承認。FR-849①）。</summary>
        AlreadyOutstanding = 5,
        NotListed = 6,
        /// <summary>プレイヤー会社以外は資本政策を行わない（32 §5.7・FR-606）。</summary>
        NotPlayerCompany = 7,
    }
}
