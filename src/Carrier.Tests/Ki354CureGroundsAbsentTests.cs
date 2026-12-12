using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class Ki354CureGroundsAbsentTests
    {
        private readonly ITestOutputHelper _o;
        public Ki354CureGroundsAbsentTests(ITestOutputHelper o) => _o = o;

        private static WorldState WorldWithLicense(int tier, out EntityId lid)
        {
            WorldState s = M3Fixture.New();
            lid = M3Fixture.Grant(s, 0, 0, 0, tier, 1_000_000);
            return s;
        }

        private static License PutAtStep4(WorldState s, EntityId lid, int entered,
                                           params (int Deadline, bool Met)[] milestones)
        {
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            var ms = new Milestone[milestones.Length];
            for (int i = 0; i < milestones.Length; i++)
                ms[i] = new Milestone
                {
                    Deadline = new TickIndex(milestones[i].Deadline),
                    TargetCov = Fx.One,
                    Met = milestones[i].Met,
                };
            lic.Milestones = ms;
            lic.SanctionStep = 4; lic.CurrentSanctionStep = 4;
            lic.SanctionEnteredTick = new TickIndex(entered);
            lic.Violations = 4;
            lic.ViolationsAtStep4Entry = 4;
            s.Licenses[li] = lic;
            return s.Licenses[li];
        }

        // ══════════════════════════════════════════════════════════════════════
        // (a) 満了後にマイルストーン Met → 4→3・SanctionStepRegressed 1 件・PermitsDeployment 素通し
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void A_MilestoneCuredWellAfterExpiry_RegressesToStep3_AndDeploymentIsPermitted()
        {
            WorldState s = WorldWithLicense(2, out EntityId lid);
            LawParams p = M3Fixture.P();
            const int E = 100;
            PutAtStep4(s, lid, E, (Deadline: E, Met: false));
            var (buf, ev) = M3Fixture.Buffers();

            const int cureAt = E + 15;
            s.Tick = new TickIndex(cureAt);
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            Milestone ms = lic.Milestones[0]; ms.Met = true; lic.Milestones[0] = ms;
            s.Licenses[li] = lic;

            Assert.True(SanctionLadder.CureGroundsAbsent(s, in lic), "前提: 是正根拠が両方消えている");

            SanctionLadder.Step(s, li, p, buf, ev);
            License f = s.Licenses[li];

            _o.WriteLine($"[KI-354 (a) 実測] elapsed={cureAt - E}（満了 8 を大きく超過） 現段={f.CurrentSanctionStep}"
                       + $"・後退事象={M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev)} 件");

            Assert.Equal(3, f.CurrentSanctionStep);
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev));
            Assert.True(Carrier.Core.Law.DeploymentHalt.PermitsDeployment(s, in f, 0),
                "第3段へ後退したので、第4段専用の敷設禁止はもう掛からないはず");
        }

        // ══════════════════════════════════════════════════════════════════════
        // (b) since のみ根拠で指定解除／ロード正規化 → 4→3（旧セーブ固着の治癒経路）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// マイルストーンではなく `UsoBreachSince` だけを根拠に第 4 段へ居座っていた免許が、
        /// `since` が外部要因（指定解除・`SaveFile` 版 18 の旧セーブ正規化）で 0 になった瞬間に
        /// 4→3 へ後退する——「旧セーブ固着の治癒経路」そのもの。
        /// </summary>
        [Fact]
        public void B_SinceOnlyGroundsClearedExternally_RegressesToStep3()
        {
            WorldState s = WorldWithLicense(2, out EntityId lid);
            LawParams p = M3Fixture.P();
            const int E = 200;
            // マイルストーンは無し（or 全部 Met）——理由は since だけにする。
            PutAtStep4(s, lid, E);
            int c = Concentration.SlotOf(s, M3Fixture.Id(s, 0));
            Assert.True(c >= 0);
            s.UsoBreachSince[WorldState.IdxCM(c, 0)] = new TickIndex(E - 5);   // 進入前から継続していた割り込み

            var (buf, ev) = M3Fixture.Buffers();
            int li = LicenseRules.IndexOf(s, lid);

            // まず満了前（`elapsed < 8`）で since が生きている間は後退しない
            // （この時点では `HasUnresolvedBreach` が真であり、旧来の分岐にすら入らない）。
            s.Tick = new TickIndex(E + 3);
            SanctionLadder.Step(s, li, p, buf, ev);
            Assert.Equal(4, s.Licenses[li].CurrentSanctionStep);   // 前提: since が生きている間は後退しない

            // ★満了を過ぎた時点（`CuredWithinPeriod` の elapsed<8 条件がもう使えない）で、
            //   外部要因（指定解除など）だけで since が 0 になる
            //   ——`CureGroundsAbsent`（新条件）でしか拾えない経路であることを保証する。
            s.UsoBreachSince[WorldState.IdxCM(c, 0)] = new TickIndex(0);
            s.Tick = new TickIndex(E + 20);
            License beforeRegression = s.Licenses[li];
            Assert.False(SanctionLadder.CuredWithinPeriod(s, in beforeRegression),
                "前提: 満了を過ぎているのでCuredWithinPeriod単独では後退できないはず");
            SanctionLadder.Step(s, li, p, buf, ev);
            License f = s.Licenses[li];

            _o.WriteLine($"[KI-354 (b) 実測] since 消失後 現段={f.CurrentSanctionStep}"
                       + $"・後退事象={M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev)} 件");

            Assert.Equal(3, f.CurrentSanctionStep);
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev));
        }

        // ══════════════════════════════════════════════════════════════════════
        // (c) since≠0 だが未成熟（elapsed<2）では後退しない
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void C_FreshImmatureUsoBreach_PreventsRegression_EvenThoughHasUnresolvedBreachIsFalse()
        {
            WorldState s = WorldWithLicense(2, out EntityId lid);
            LawParams p = M3Fixture.P();
            const int E = 50;
            PutAtStep4(s, lid, E, (Deadline: E, Met: true));   // マイルストーンは進入時に既に解消済み
            int c = Concentration.SlotOf(s, M3Fixture.Id(s, 0));

            const int t = E + 12;   // 満了（8）は大きく過ぎている
            s.UsoBreachSince[WorldState.IdxCM(c, 0)] = new TickIndex(t - 1);   // elapsed = 1 < UsoBreachTicks(2)
            s.Tick = new TickIndex(t);

            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            Assert.False(SanctionLadder.HasUnresolvedBreach(s, in lic),
                "前提: 未成熟な割り込みは HasUnresolvedBreach をまだ真にしない");
            Assert.False(SanctionLadder.CureGroundsAbsent(s, in lic),
                "since が非0である以上、CureGroundsAbsentは偽のはず（HasUnresolvedBreachより厳しい）");

            var (buf, ev) = M3Fixture.Buffers();
            SanctionLadder.Step(s, li, p, buf, ev);
            License f = s.Licenses[li];

            _o.WriteLine($"[KI-354 (c) 実測] 未成熟since={s.UsoBreachSince[WorldState.IdxCM(c, 0)].Value}"
                       + $"・現段={f.CurrentSanctionStep}・後退事象={M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev)} 件");

            Assert.Equal(4, f.CurrentSanctionStep);
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev));
        }

        [Fact]
        public void D_UnresolvedReoffenceDuringCure_StillRevokes_NoSpuriousRegression()
        {
            WorldState s = WorldWithLicense(2, out EntityId lid);
            LawParams p = M3Fixture.P();
            const int E = 300;
            PutAtStep4(s, lid, E, (Deadline: E, Met: false), (Deadline: E + 3, Met: false));
            var (buf, ev) = M3Fixture.Buffers();
            int li = LicenseRules.IndexOf(s, lid);

            for (int t = E; t <= E + 10; t++)
            {
                s.Tick = new TickIndex(t);
                SanctionLadder.Step(s, li, p, buf, ev);
                if (s.Licenses[li].Status != LicenseStatus.Active) break;
            }

            License f = s.Licenses[li];
            _o.WriteLine($"[KI-354 (d) 実測] status={f.Status}・段={f.CurrentSanctionStep}"
                       + $"・後退事象={M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev)} 件");

            Assert.Equal(LicenseStatus.Revoked, f.Status);
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev));
        }
    }
}
