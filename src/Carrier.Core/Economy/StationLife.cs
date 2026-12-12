using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    /// <summary>
    /// 局の寿命（r6・タスク 20261116-c116bda7）。局は帳簿の償却では消えず、年を取るほど故障で使えなくなる。
    /// 摩耗故障の標準形（ワイブル分布・形状 2）で、ハザード `h(a) = 2a/λ²`。平均寿命 `λ·Γ(1.5)` を償却年数 `L_dep = 40` 期に合わせ
    /// `λ² ≈ 2037`（λ ≈ 45.1 期）。定常で毎期の建て替えはおよそ償却費と同じ額になる（設備投資 ÷ 減価償却 ≒ 1、Damodaran 2026 の無線 76%・通信 105%）。
    /// 経年は会社×市場×世代の平均（新しい局が入ると物量の加重で若返る）で近似する。
    /// </summary>
    public static class StationLife
    {
        /// <summary>`λ²`［期²］。平均寿命 40 期 ＝ λ·Γ(1.5) ⇒ λ = 40/0.886227 = 45.135、λ² = 2037.2。</summary>
        public const long LambdaSqTicks = 2037;

        /// <summary>当期に故障で使えなくなる局の物量 `⌊Stations × 2a/λ²⌋`（a は期首の平均経年［期］）。</summary>
        public static Money Retired(Money stations, Fx age)
        {
            if (stations.Raw <= 0 || age.Raw <= 0) return Money.Zero;
            System.Int128 v = DivRound.Div((System.Int128)stations.Raw * age.Raw * 2,
                                           (System.Int128)LambdaSqTicks * Fx.OneRaw, Rounding.Floor);
            long r = DivRound.NarrowToInt64(v, "StationLife.Retired");
            return new Money(r > stations.Raw ? stations.Raw : r);
        }
    }
}
