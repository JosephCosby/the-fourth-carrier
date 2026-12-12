using Carrier.Core.Governance;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    /// <summary>
    /// 創業から始める状態（EA の「創業から」・20261208-0bdcbdf0）。国と他社は <see cref="EstablishedStart"/> と同じ大きさの創業の世界（<c>NewGameWorld.Create</c>）で、
    /// 自社は免許 1 枚と創業の資本だけを持ち、網と加入者は 0 から。組織は IPO 直前の始まりと同じ形で置く（稟議で網を建てる）。
    /// </summary>
    public static class FoundingStart
    {
        private const int Player = 0;
        private const long PlayerIssuedShares = 20_000_000L;

        // 立ち上げ期の年数。新規参入の実例では開業から黒字まで 2〜4 年の赤字があり、初年度から黒字の例は無い（虎の巻 new-entrant-carriers.md §2・§5）。
        // 網を建てる 1 年を足して 5 年。創業の時点（FoundedTick）は助走の 1 年の前なので、遊びでは 1年度から 4 年（期 16 まで）。
        // 6 年（遊びで 5 年）にするとシード 8 で 4 通りとも期 40 より前に解職された（gate 8 --founding・レビュー P2-1）
        public const int LaunchGraceYears = 5;

        public static WorldState Create(long masterSeed)
        {
            WorldState s = NewGameWorld.Create(masterSeed, Difficulty.Standard, EstablishedStart.AiScalePct, EstablishedStart.DemandScalePct);
            s.S[Player] = PlayerIssuedShares;
            s.FriendlyShares[Player] = PlayerIssuedShares;
            // 競りは開かない（EA の決まり）ので参入枠も使い切った形にする（EstablishedStart と同じ）
            s.EntrantsUsed = Carrier.Core.Politics.AuctionAnnounce.EntrantSlotsLifetime;
            AddFoundingCapital(s);
            s.FoundedTick = s.Tick.Value;   // 組織の定員の下限・立ち上げ期の判定が GovernanceBootstrap.Apply の中から読むので、その前に置く
            GovernanceBootstrap.Apply(s, masterSeed);
            ShiftLicenseToPlayStart(s);
            return s;
        }

        // 創業の資本（CU）。IPO 直前の始まり（創業 7 年目）の払込資本が約 20 億ドル（established-start.md「有利子負債」の行）なので、
        // 創業の時点で同じ額の出資を受けた形にする（創業の世界の既定の 5 億ドルでは、全部承認で 1 年目に現金が −5.6 億ドルになった・20261208-0bdcbdf0）
        public const long FoundingCapital = 240_000_000_000L;

        private static void AddFoundingCapital(WorldState s)
        {
            Money add = new Money(FoundingCapital) - s.Cash[Player];
            if (add.Raw <= 0) return;
            int iCash = Ledger.AccountInfo.Index(Ledger.Account.A01_Cash);
            int iPaid = Ledger.AccountInfo.Index(Ledger.Account.E01_PaidInCapital);
            s.Cash[Player] += add;
            s.Accounts[WorldState.IdxCA(Player, iCash)] += add;
            s.Accounts[WorldState.IdxCA(Player, iPaid)] -= add;   // 資本の勘定は貸方（負）で持つ（NewGameWorld と同じ）
            s.EquityPaid[Player] += add;
            s.Undrawn[Player] = BusinessEconomy.AvailableBorrowing(s, Player, MacroRates.Compute(s));
            s.RatingArr[Player] = CreditRating.Compute(s, Player);
        }

        // 遊びは助走（GameRun.WarmupTicks・Program.WarmupTicks）の後の t4 から始まる。創業の免許の被覆の義務（t8 に 45%）と満了を t0 から数えると、
        // 遊び手は 4 期で人口の 45% を覆うことになり、どの遊び方も落として制裁が進み剥奪された（normal-edition.md「今の測り」）。義務は遊びの始まりから数える（economy.md の V7 B-1: t=8 の 45% が参照の遊び方で届く）
        public const int PlayStartTick = 4;

        private static void ShiftLicenseToPlayStart(WorldState s)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder.Value != Player + 1) continue;
                lic.Expiry = lic.Expiry + PlayStartTick;
                lic.GrantedTick = lic.GrantedTick + PlayStartTick;
                if (lic.Milestones != null)
                    for (int k = 0; k < lic.Milestones.Length; k++) lic.Milestones[k].Deadline = lic.Milestones[k].Deadline + PlayStartTick;
                s.Licenses[i] = lic;
            }
        }

        /// <summary>創業から始めた会社で、創業から <see cref="LaunchGraceYears"/> 年の間か。IPO 直前の始まりは常に偽</summary>
        public static bool InLaunchGrace(WorldState s) => s.FoundedTick >= 0 && s.Tick.Value - s.FoundedTick < LaunchGraceYears * EconParams.TicksPerYear;

        /// <summary>閉じた期（締めの後の世界 next の 1 つ前の時刻に始まった期）が立ち上げ期か。期 16 の締めまで含む（founding-start.md の立ち上げ期）</summary>
        public static bool ClosedQuarterInLaunchGrace(WorldState next) => next.FoundedTick >= 0 && next.Tick.Value - 1 - next.FoundedTick < LaunchGraceYears * EconParams.TicksPerYear;

        /// <summary>経路 B（赤字）が数える完了年度の数。創業から始めた会社は立ち上げ期が明けてからの年度だけ数え、IPO 直前の始まりは渡された数のまま</summary>
        public static int YearsAfterGrace(WorldState s, int completedYears)
        {
            if (s.FoundedTick < 0) return completedYears;
            long after = (s.Tick.Value - s.FoundedTick - LaunchGraceYears * EconParams.TicksPerYear) / EconParams.TicksPerYear;
            return after <= 0 ? 0 : after < completedYears ? (int)after : completedYears;
        }
    }
}
