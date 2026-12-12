using System;
using Carrier.Core.Model;

namespace Carrier.Core.Law
{
    /// <summary>
    /// LIC-10c: 免許を全部失った会社（免許を持ったことがあり、Active が 0 枚）は自社の局を動かせず、
    /// 他社の網へのローミングで営業を続け、割高なローミング料を払う（判断 20261118-f8916e94 の 3C）。
    /// 状態は持たず毎回導く。料金は REG-5 と同じく会社間の現金の授受にせず、払う側の費用（S2）だけを記帳する。
    /// </summary>
    public static class ForcedRoaming
    {
        /// <summary>品質は相手の網の品質の 85%（楽天の KDDI ローミングは月 5GB を超えると 1Mbps に絞られた）。</summary>
        public const long QualityBp = 8_500;
        /// <summary>ローミング料は 1 加入者 1 期あたり相場 p_ref の 50%（楽天は KDDI に 1GB 約 500〜550 円・虎の巻 roaming-and-coverage-obligations.md）。</summary>
        public const long FeeBp = 5_000;

        public static bool IsRoaming(WorldState s, int c)
        {
            Company co = s.CompaniesArr[c];
            return co.Active && co.EverHeldLicense && !Concentration.HoldsActiveLicense(s, co.Id);
        }

        /// <summary>
        /// LIC-10d: 会社 c の局を世代ごとに稼働へ数えるかのビット列（bit g ＝ 世代 g の局を数える）。Active の免許を 1 枚でも持つ会社は、その世代の
        /// Active の免許がある世代だけ数える。0 枚の会社は全世代（LIC-10c が別に扱う）。剥奪は保有者を残さないので、世代の免許の有無から毎期導く
        /// </summary>
        public static int RunningGenMask(WorldState s, int c)
        {
            EntityId id = s.CompaniesArr[c].Id;
            int mask = 0; bool any = false;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Holder != id || l.Status != LicenseStatus.Active) continue;
                any = true;
                if (l.Gen >= 0 && l.Gen < Dim.Gens) mask |= 1 << l.Gen;
            }
            return any ? mask : (1 << Dim.Gens) - 1;
        }

        /// <summary>市場 m でローミングを受ける相手: 免許を持つほかの会社のうち被覆の最も高い社（同点は添字の若い社）。いなければ −1。</summary>
        public static int Host(WorldState s, int c, int m)
        {
            int best = -1;
            long bestCov = -1;
            for (int j = 0; j < Dim.Companies; j++)
            {
                if (j == c || !s.CompaniesArr[j].Active) continue;
                long cov = s.Cov[WorldState.IdxCM(j, m)].Raw;
                if (cov <= bestCov) continue;
                if (!Concentration.HoldsActiveLicense(s, s.CompaniesArr[j].Id)) continue;
                best = j; bestCov = cov;
            }
            return best;
        }

        /// <summary>ローミングで客が受ける品質（Q/100）＝ 相手の品質 × 85%。</summary>
        public static Fx Quality(Fx hostQuality)
            => new Fx(DivRound.NarrowToInt64(
                DivRound.Div((Int128)hostQuality.Raw * QualityBp, (Int128)Scale.Bp, Rounding.Floor), "ForcedRoaming.Quality"));

        /// <summary>1 加入者 1 期あたりのローミング料（切り上げ・費用）。</summary>
        public static Money FeePerSubscriber(WorldState s)
            => Round.Ceil(Economy.SubscriberChoice.ReferencePrice(s), FeeBp, Scale.Bp);

        /// <summary>会社 c の当期のローミング料。ローミング中でなければ 0。</summary>
        public static Money Fee(WorldState s, int c)
        {
            if (!IsRoaming(s, c)) return Money.Zero;
            long n = Economy.BusinessEconomy.SubscriberTotal(s, c);
            return n <= 0 ? Money.Zero : FeePerSubscriber(s) * n;
        }
    }
}
