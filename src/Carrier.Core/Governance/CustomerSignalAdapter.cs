using Carrier.Core.Economy;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 顧客の信号（ringi-spec §11.3）。自社の市場ごとに 4 種の弱さ 0〜100 を今の状態から作る。
    /// 詳細品質が無いので屋内・地下は 100−品質の推定、混雑は容量不足率（負荷−容量）÷負荷、圏外は 100−人口カバー率。
    /// 前期差は前の値との差。組織の段（OrganizationStep.Run）の終わりと初期化で更新し、型 7 の起案と画面が読む。
    /// </summary>
    public static class CustomerSignalAdapter
    {
        private const int Player = 0;

        public static int Weakness(WorldState s, int market, SignalKind kind)
        {
            switch (kind)
            {
                case SignalKind.Indoor:
                case SignalKind.Underground:
                    return Clip(100 - (int)(QualityIndex.Quality100(s, Player, market).Raw / Fx.OneRaw));
                case SignalKind.Congestion:
                    long load = QualityIndex.Load(s, Player, market);
                    long capacity = QualityIndex.Capacity(s, Player, market);
                    return load <= 0 || load <= capacity ? 0 : Clip((int)((load - capacity) * 100 / load));
                default:
                    return Clip(100 - (int)(s.Cov[WorldState.IdxCM(Player, market)].Raw * 100 / Fx.OneRaw));
            }
        }

        public static bool IsEstimated(SignalKind kind) => kind == SignalKind.Indoor || kind == SignalKind.Underground;

        public static void Refresh(WorldState s)
        {
            GovernanceState g = s.Governance;
            if (g == null) return;
            var next = new System.Collections.Generic.List<CustomerSignal>();
            for (int m = 0; m < Dim.Markets; m++)
                for (int k = 0; k <= (int)SignalKind.NoService; k++)
                {
                    var kind = (SignalKind)k;
                    int weakness = Weakness(s, m, kind);
                    int at = g.CustomerSignals.FindIndex(x => x.RegionId == m && x.Kind == kind);
                    int previous = at >= 0 ? g.CustomerSignals[at].Weakness : weakness;
                    next.Add(new CustomerSignal { RegionId = m, Kind = kind, Weakness = weakness, PreviousDelta = weakness - previous, IsEstimated = IsEstimated(kind), IsKnown = true });
                }
            g.CustomerSignals = next;
        }

        private static int Clip(int x) => x < 0 ? 0 : x > 100 ? 100 : x;
    }
}
