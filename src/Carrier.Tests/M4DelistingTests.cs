using System;
using System.Collections.Generic;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public class M4DelistingTests
    {
        // ══ §14.1 定義とガード ══════════════════════════════════════════════

        [Fact]
        public void Phi_Definition_IsFloorOfFloatOverShares()
        {
            Assert.Equal(6_000, DelistingGuard.PhiBp(1_000_000, 400_000));
            Assert.Equal(10_000, DelistingGuard.PhiBp(1_000, 0));
            Assert.Equal(0, DelistingGuard.PhiBp(1_000, 1_000));
            Assert.Equal(-1, DelistingGuard.PhiBp(0, 0));            // 上場前は定義域外
            // 切り捨て（比率は切り捨て。32 §4.7 #12）
            Assert.Equal(3_333, DelistingGuard.PhiBp(3, 2));         // 1/3 = 33.33%
        }

        /// <summary>
        /// **切り下げ規約の<u>境界 1 株</u>**（§14.1）。掃引の全域で
        /// (a) `n = n_cancel` なら執行後 `φ ≥ φ_min`、(b) `n = n_cancel + 1` なら `φ < φ_min`
        /// を確かめる。**(b) が「最大の整数数量」であることの証明**であり、
        /// (a) だけでは「常に 0 を返す安全だが無用な実装」と区別できない。
        /// </summary>
        [Fact]
        public void MaxCancellable_IsMaximal_AndSafe_AtOneShareBoundary()
        {
            long[] shares = { 1_000, 999_983, 1_000_000, 20_000_000, 123_456_789 };
            int probes = 0;
            for (int i = 0; i < shares.Length; i++)
            {
                long S = shares[i];
                for (long fs = 0; fs <= S; fs += (S / 23) + 1)
                {
                    long n = DelistingGuard.MaxCancellableShares(S, fs);
                    Assert.True(n >= 0);
                    if (n > 0)
                    {
                        // (a) 執行後に厳密充足
                        Assert.True(DelistingGuard.PhiBp(S - n, fs) >= PoolParams.PhiMinBp,
                            $"S={S} F_s={fs} n={n}: 執行後 φ = {DelistingGuard.PhiBp(S - n, fs)} < {PoolParams.PhiMinBp}");
                    }
                    // (b) 1 株でも増やすと割る（＝ 最大である）
                    if (S - n - 1 > 0)
                        Assert.True(DelistingGuard.PhiBp(S - n - 1, fs) < PoolParams.PhiMinBp,
                            $"S={S} F_s={fs} n={n}: n+1 でも φ ≥ {PoolParams.PhiMinBp} —— 切り下げが最大でない");
                    probes++;
                }
            }
            Assert.True(probes > 0, "掃引が空 —— 検査が何も見ていない");
        }

        /// <summary>
        /// ★**陽性対照**★ 最小残存株数の丸めを**切り上げ → 切り捨て**にすると、
        /// **境界の 1 株で `φ` が φ_min を割る。**
        /// §14.2 の E12（整数丸め）が `φ` を減少させうる事象として列挙されている理由そのものである。
        /// </summary>
        [Fact]
        public void PositiveControl_FloorRoundingOfMinRemaining_BreaksGuardByOneShare()
        {
            int broken = 0;
            long[] shares = { 1_000, 999_983, 1_000_000, 20_000_000 };
            for (int i = 0; i < shares.Length; i++)
            {
                long S = shares[i];
                for (long fs = 1; fs <= S; fs += (S / 37) + 1)
                {
                    // 誤実装: minRemaining を切り捨てる
                    long badMin = (long)((Int128)fs * PoolParams.Bp / (PoolParams.Bp - PoolParams.PhiMinBp));
                    long badN = S - badMin;
                    if (badN <= 0 || badN >= S) continue;
                    if (DelistingGuard.PhiBp(S - badN, fs) < PoolParams.PhiMinBp) broken++;
                }
            }
            Assert.True(broken > 0,
                "陽性対照が検出されなかった —— 切り捨て実装でも φ が割れないなら境界検査が機能していない");
        }

        [Fact]
        public void CanCancel_RejectsErodingQuantity()
        {
            const long S = 1_000_000, Fs = 600_000;
            long max = DelistingGuard.MaxCancellableShares(S, Fs);
            Assert.True(DelistingGuard.CanCancel(S, Fs, max));
            Assert.False(DelistingGuard.CanCancel(S, Fs, max + 1));
            Assert.True(DelistingGuard.CanCancel(S, Fs, 0));
            Assert.False(DelistingGuard.CanCancel(S, Fs, S));       // 全株消却は不可
        }

        // ══ §14.3 基底ケース（§11.3.1 IPO-1）════════════════════════════════

        [Fact]
        public void IpoBaseCase_IsEnforced_AtBoundary()
        {
            long[] pre = { 1, 13, 1_000, 12_903_200, 999_999_937 };
            int probes = 0;
            for (int i = 0; i < pre.Length; i++)
            {
                long S = pre[i];
                long n = DelistingGuard.MinIpoSharesForBaseCase(S);
                Assert.True(DelistingGuard.PhiBp(S + n, S) >= PoolParams.PhiMinBp,
                    $"pre={S} n={n}: φ_0 = {DelistingGuard.PhiBp(S + n, S)} < {PoolParams.PhiMinBp}");
                if (n > 0)
                    Assert.False(DelistingGuard.MeetsIpoBaseCase(S, n - 1),
                        $"pre={S}: n−1 でも基底を満たす —— 最小値でない");
                Assert.True(DelistingGuard.MeetsIpoBaseCase(S, n));
                probes++;
            }
            Assert.True(probes > 0, "掃引が空");
        }

        // ══ §14.2 E4（到達不能。人為的に構成して検証する）═══════════════════

        /// <summary>
        /// **E4** —— §14.2 は「`n_a` は常に 0（到達不能）」としつつ、
        /// **FR-863 の受入基準を満たすため単体テストで人為的に状態を構成して検証する**ことを明示的に許可する。
        /// 処分待ちは流通株に数えない（L5）ので、M&amp;A の受理の条件（`MergerKeepsGuard`）を満たすときは
        /// どの分け方でも執行後 `φ ≥ φ_min`。
        /// </summary>
        [Fact]
        public void E4_SplitAcquiredSelfShares_NeverDropsPhi_ArtificialState()
        {
            long[] shares = { 1_000_000, 20_000_000 };
            int probes = 0;
            for (int i = 0; i < shares.Length; i++)
            {
                long S = shares[i];
                for (long fs = 0; fs < S; fs += (S / 11) + 1)
                for (long na = 1; na <= S / 2; na += (S / 9) + 1)
                {
                    var (cancel, sell) = DelistingGuard.SplitAcquiredSelfShares(S, fs, na);
                    Assert.Equal(na, cancel + sell);                       // 総和保存
                    long phiAfter = DelistingGuard.PhiBp(S - cancel, fs, sell);
                    if (DelistingGuard.MergerKeepsGuard(S, fs, 0, na))
                        Assert.True(phiAfter >= PoolParams.PhiMinBp,
                            $"S={S} F_s={fs} n_a={na}: 消却後 φ = {phiAfter} < {PoolParams.PhiMinBp}");
                    probes++;
                }
            }
            Assert.True(probes > 0, "掃引が空");
        }

        /// <summary>
        /// **FR-866（プール枯渇時）**: 売出しが約定しなくても
        /// **消却も上場廃止も発生させず、処分待ち状態を維持する。**
        /// 期限超過を上場廃止のトリガにしない（それは §14 の到達不能性を壊す）。
        /// </summary>
        [Fact]
        public void E4_PoolExhausted_NoCancellation_NoDelisting()
        {
            const long S = 1_000_000, Fs = 550_000, pending = 100_000;
            // プールが枯渇 → 受入額 0 → 今ティックの処分は 0 株
            long n = DelistingGuard.DisposalThisTick(pending, S, Money.Zero, new Money(10_000));
            Assert.Equal(0, n);
            // 売れないので処分待ちは減らず φ も動かない（処分待ちは流通株に数えない。L5）
            Assert.True(DelistingGuard.PhiBp(S, Fs, pending) >= PoolParams.PhiMinBp);

            // プールに余裕があれば 0.02·S を上限に処分が進む
            long quota = DelistingGuard.StagedDisposalPerTick(S);
            Assert.Equal(S * 200 / 10_000, quota);
            long m = DelistingGuard.DisposalThisTick(pending, S, new Money(long.MaxValue / 4), new Money(10_000));
            Assert.Equal(quota, m);
        }

        // ══ §14.2 列挙表 ═══════════════════════════════════════════════════

        /// <summary>
        /// 列挙表 E1〜E13 の効果が §14.2 の表と一致し、
        /// **`φ` を減少させうるのは E3・E4・E12 の 3 つだけ**であること（§14.3 帰納段の前提）。
        /// </summary>
        [Fact]
        public void Enumeration_OnlyE3_E4_E12_CanDecreasePhi()
        {
            Assert.Equal(13, DelistingGuard.AllEvents.Length);
            var decreasing = new List<FloatEvent>();
            for (int i = 0; i < DelistingGuard.AllEvents.Length; i++)
            {
                FloatEvent e = DelistingGuard.AllEvents[i];
                if (DelistingGuard.EffectOf(e) == FloatEffect.Decreases) decreasing.Add(e);
                Assert.Equal(DelistingGuard.EffectOf(e) == FloatEffect.Decreases,
                             DelistingGuard.RequiresGuard(e));
            }
            Assert.Equal(3, decreasing.Count);
            Assert.Contains(FloatEvent.E3_BuybackCancel, decreasing);
            Assert.Contains(FloatEvent.E4_MergerSelfShareCancel, decreasing);
            Assert.Contains(FloatEvent.E12_IntegerRounding, decreasing);
            // E13（v1.1 で追加された 13 件目）は「不変」—— AI 競合は自社株を保有しない
            Assert.Equal(FloatEffect.Unchanged, DelistingGuard.EffectOf(FloatEvent.E13_AiPeerBankruptcy));
        }

        /// <summary>
        /// **DL-9 —— 列挙の閉包**（必須攻撃項目 #8「列挙外の経路で `φ` が減少しないこと」）。
        ///
        /// `S`／`F^s` を書きうるメソッドを IL で列挙し、**E1〜E13 に対応づけられた許可リストに収まる**ことを見る。
        /// **これは他担当の新規コードにも効く** —— 誰かが列挙外の書き手を足したら、
        /// 本テストが落ちて「E 表への登録」を要求する。
        ///
        /// 走査は**過大近似**（`ldfld` ＋ `stelem` のヒューリスティック）。見逃す側には倒れない。
        /// </summary>
        [Fact]
        public void DL9_NoUnenumeratedWriterOf_S_or_FriendlyShares()
        {
            string core = typeof(WorldState).Assembly.Location;

            var allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                // ── §14.2 の列挙に対応づく真の書き手 ──────────────────────
                "Carrier.Core.Market.CapitalActions.ApplyIssue",     // E1 増資（S +m・φ ↑）
                "Carrier.Core.Market.IpoExecution.Apply",            // E2 IPO（S +n_IPO・φ ↑）
                "Carrier.Core.Market.CapitalActions.ApplyBuyback",   // E3 自社株買い＋即時消却（φ ↓・要ガード）
                "Carrier.Core.Market.MergerSettlement.Settle",       // E4 加入時の自社株消却（φ ↓・要ガード）
                // ── 事象ではないもの ────────────────────────────────────
                "Carrier.Core.Model.WorldState.Clone",               // ダブルバッファ（34 §8.4）
                "Carrier.Core.Model.WorldState..ctor",               // フィールド初期化子（stfld）
                "Carrier.Core.Economy.NewGameWorld.Create",
                "Carrier.Core.Economy.EstablishedStart.Build",       // 始まりの状態の組み立て（遊びの前に World を作る時点の代入・遊びの中の書き換えではない）
                "Carrier.Core.Economy.FoundingStart.Create",         // 創業の始まりの組み立て（同上）
                "Carrier.Core.Politics.AuctionAnnounce.ResetCompanySlotArrays",  // KI-019・KI-1314: 非事象
                // ── 走査の偽陽性（過大近似。M4Il の注記を参照）───────────
                // `s.S[c]` を**読み**、別の long[]（#47 price_hist_vol）へ書くため候補に入る。
                "Carrier.Core.Market.PriceFormation.StepT16",
                "Carrier.Core.Market.AiShareTrading.ApplyT1",
                "Carrier.Core.TickPipeline.Tick.T1a_ApplyCommands",
            };

            var offenders = new List<string>();
            string[] fields = { "S", "FriendlyShares" };
            var seen = new List<string>();
            for (int f = 0; f < fields.Length; f++)
            {
                List<string> writers = M4Il.MethodsWritingArrayField(core, "Carrier.Core.Model.WorldState", fields[f]);
                for (int i = 0; i < writers.Count; i++)
                {
                    if (!seen.Contains(writers[i])) seen.Add(writers[i]);
                    if (!allowed.Contains(writers[i])) offenders.Add($"{fields[f]}: {writers[i]}");
                }
            }

            Assert.NotEmpty(seen);          // 走査が機能していることの確認（0 件合格を防ぐ）
            Assert.True(offenders.Count == 0,
                "§14.2 の列挙外で S／F_s を書く経路がある。E 表への登録と φ ガードの適用が要る:\n  "
                + string.Join("\n  ", offenders));
        }

        /// <summary>
        /// **並行実装との突合**（部長規律: **「値が一致している」は「同じ規則を実装している」を意味しない**）。
        ///
        /// `n_cancel`（§9.6 ③）は 2 本ある ——
        /// 本担当の**閉形式**（`SplitAcquiredSelfShares`）と、
        /// M4 取引班の**探索形**（`CapitalActions.CancellableShares` ＝ `Truncate` による切り下げ）。
        /// **同じ入力集合に同じ判定を返すか**を掃引で確かめる（値の一致ではなく規則の一致）。
        /// **境界（`S − n = 0`・`F^s = 0`・`n_a > room`）を必ず掃引に含める。**
        /// </summary>
        [Fact]
        public void NCancel_TwoIndependentImplementations_AgreeOverFullSweep()
        {
            var cp = CapitalParams.Default;
            long[] sArr = { 2, 3, 1_000, 999_983, 1_000_000, 20_000_000 };
            int compared = 0;
            for (int i = 0; i < sArr.Length; i++)
            {
                long S = sArr[i];
                for (long fs = 0; fs < S; fs += (S / 13) + 1)
                for (long na = 1; na <= S; na += (S / 7) + 1)
                {
                    var (mine, _) = DelistingGuard.SplitAcquiredSelfShares(S, fs, na);
                    long peer = CapitalActions.CancellableShares(S, fs, na, cp);
                    Assert.Equal(peer, mine);
                    compared++;
                }
            }
            Assert.True(compared > 0, "掃引が空 —— 突合が何も比べていない");
        }

        // ══ 規則としての検査（本番ループ）═══════════════════════════════════

        [Fact]
        public void Delisting_NeverTriggered_OverMultiSeedLongRun()
        {
            long[] seeds = { 3, 101, 20_260_819 };
            int listedTickChecks = 0;
            long minPhi = long.MaxValue;
            var distinctPhi = new HashSet<long>();
            var distinctShares = new HashSet<long>();

            for (int si = 0; si < seeds.Length; si++)
            {
                WorldState s = M4PoolFixture.Create(seeds[si]);
                for (int t = 0; t < 40; t++)
                {
                    // **`φ` を動かすコマンドを毎ティック流す。**
                    // 出さない走行では `S`・`F^s` が 1 度も動かず、「違反 0 件」が
                    // 「検査が何も見ていない」と区別できない（空回りの防止）。
                    // **E3（自社株買い＋即時消却）は `φ` を下げる向き** ＝ ガードが効く側を攻める。
                    var cmds = new List<Carrier.Core.Commands.ICommand>
                    {
                        new Carrier.Core.Commands.BuybackShares(new EntityId(1), 2_000 + t * 37),
                    };
                    if (t % 4 == 0) cmds.Add(new Carrier.Core.Commands.IssueEquity(new EntityId(1), 1_500 + t));

                    var (next, r, _) = M4PoolFixture.Step(s, cmds.ToArray());
                    Assert.False(M4PoolFixture.Has(r, "PL-6"), $"seed={seeds[si]} t={t}: φ < φ_min");
                    for (int c = 0; c < Dim.Companies; c++)
                    {
                        if (!next.CompaniesArr[c].Listed) continue;
                        Assert.False(DelistingGuard.DelistingTriggered(next, c),
                            $"seed={seeds[si]} t={t} company={c}: 上場廃止条件に到達");
                        long phi = DelistingGuard.PhiBp(next, c);
                        if (phi >= 0 && phi < minPhi) minPhi = phi;
                        listedTickChecks++;
                    }
                    distinctPhi.Add(DelistingGuard.PhiBp(next, 0));
                    distinctShares.Add(next.S[0]);
                    s = next;
                }
            }

            Assert.True(listedTickChecks > 0, "上場社を 1 件も検査していない —— 走査が空");
            Assert.True(minPhi >= PoolParams.PhiMinBp, $"最小 φ = {minPhi} bp < {PoolParams.PhiMinBp} bp");

            // ── 測っている量が実際に動いたことの表明（空回りの検出）──────────
            Assert.True(distinctShares.Count > 1, "S が 1 度も動いていない —— E1／E3 を通っていない");
            Assert.True(distinctPhi.Count > 1, "φ が 1 度も動いていない —— ガードを検査できていない");
        }

        // ══ k28: 上場の申請・実行と上場後のガードが同じ φ_min ═══════════════

        /// <summary>
        /// φ_min の値そのものを固定する（ほかの k28 の試験は値を <see cref="PoolParams.PhiMinBp"/> から読むので、
        /// 値が 35% に戻っても落ちない）。上場の申請・実行（IPO-1）・上場後のガード・検証は同じ 25% を読み、
        /// 仕様の数（0.333334・S_0 = 2,000 万株で 6,666,667 株）と合う（stock-market.md §11.3.1・balance-sheet.md §2.4）。
        /// </summary>
        [Fact]
        public void PhiMin_IsOne25PercentValue_AndIpo1MinimumMatchesSpecArithmetic()
        {
            Assert.Equal(2_500, CapitalParams.Default.PhiMinBps);
            Assert.Equal(2_500, PoolParams.PhiMinBp);
            Assert.Equal(6_666_667, IpoExecution.MinPublicShares(20_000_000, CapitalParams.Default));
            Assert.Equal(6_666_667, DelistingGuard.MinIpoSharesForBaseCase(20_000_000));
            Assert.Equal(333_334, IpoExecution.MinPublicShares(1_000_000, CapitalParams.Default));
            // 上場の下限ちょうどの φ_0 は φ_min を満たし、1 株少ないと割る（IPO-1 の境界）
            Assert.True(DelistingGuard.PhiBp(20_000_000 + 6_666_667, 20_000_000) >= PoolParams.PhiMinBp);
            Assert.True(DelistingGuard.PhiBp(20_000_000 + 6_666_666, 20_000_000) < PoolParams.PhiMinBp);
        }


        /// <summary>
        /// IPO-1 の下限ちょうど（＋稟議が足す 1,000 株）で上場した直後は、次のティックから自社株買いが
        /// `FloatRatioGuard` に断られず約定する。上場後のガードが上場より高い値なら上場の直後から全部断られる。
        /// </summary>
        [Fact]
        public void Buyback_IsNotRejectedByFloatGuard_RightAfterListingAtTheMinimum()
        {
            CapitalParams cp = CapitalParams.Default;
            const long S0 = 1_000_000;
            long nIpo = IpoExecution.MinPublicShares(S0, in cp) + 1_000;   // ProposalGenerator.Alpha と同じ余裕
            WorldState s = M4TradingFixture.Unlisted();
            s.S[0] = S0;
            var x = M4TradingFixture.IpoInputs(s: S0, nIpo: nIpo);
            var d = IpoExecution.Decide(s, 0, in x, new TickIndex(0), new Money(2_000),
                                        new Money(1_000_000_000), true, Money.Zero, in cp, IpoParams.Default);
            Assert.True(d.Ok, "上場できない構成では検査にならない");
            Assert.True(IpoExecution.Apply(s, new LedgerBuffer(), 0, in x, in d, new TickIndex(0), new Money(2_000), new Carrier.Core.Commands.EventBuffer()));
            long phi0 = DelistingGuard.PhiBp(s, 0);
            Assert.InRange(phi0, PoolParams.PhiMinBp, PoolParams.PhiMinBp + 100);   // 下限のすぐ上で上場している

            var next = new TickIndex(1);
            BuybackQuote q = CapitalActions.QuoteBuyback(s, 0, 500, next, new Money(2_000),
                                                        TradingParams.Default, in cp, CapitalActions.NoImpact);
            Assert.Equal(CapitalRejectReason.None, q.Reason);
            Assert.Equal(500, q.Shares);
            long sBefore = s.S[0];
            CapitalActions.ApplyBuyback(s, new LedgerBuffer(), 0, in q, next, in cp);
            Assert.Equal(sBefore - 500, s.S[0]);
            Assert.True(DelistingGuard.PhiBp(s, 0) >= PoolParams.PhiMinBp);

            // 陽性対照: 上場後のガードだけ高い値（上場の下限より上）なら、同じ世界の買い戻しは全部断られる
            CapitalParams stricter = cp.WithPhiMin(PoolParams.PhiMinBp + 1_000);
            BuybackQuote q2 = CapitalActions.QuoteBuyback(s, 0, 500, next, new Money(2_000),
                                                         TradingParams.Default, in stricter, CapitalActions.NoImpact);
            Assert.Equal(CapitalRejectReason.FloatRatioGuard, q2.Reason);
        }

        /// <summary>
        /// 定理 2（§14.3）を、上場の下限ちょうどから始まる世界で全ティック確かめる。
        /// 基底（IPO-1）と帰納段（買い戻しのガード）が同じ値でなければ最初のティックから割れる。
        /// </summary>
        [Fact]
        public void Phi_StaysAtOrAboveMin_EveryTick_FromAWorldRightAfterListingAtTheMinimum()
        {
            WorldState s = M4PoolFixture.Create(20_261_210);
            long pre = s.S[0];
            long nIpo = IpoExecution.MinPublicShares(pre, CapitalParams.Default) + 1_000;
            s.FriendlyShares[0] = pre;       // 上場前は全株が友好保有
            s.S[0] = pre + nIpo;
            Assert.InRange(DelistingGuard.PhiBp(s, 0), PoolParams.PhiMinBp, PoolParams.PhiMinBp + 100);

            var distinctShares = new HashSet<long>(); distinctShares.Add(s.S[0]);
            for (int t = 0; t < 40; t++)
            {
                var cmds = new List<Carrier.Core.Commands.ICommand>
                {
                    new Carrier.Core.Commands.BuybackShares(new EntityId(1), 2_000 + t * 37),
                };
                if (t % 4 == 0) cmds.Add(new Carrier.Core.Commands.IssueEquity(new EntityId(1), 1_500 + t));
                var (next, r, _) = M4PoolFixture.Step(s, cmds.ToArray());
                Assert.False(M4PoolFixture.Has(r, "PL-6"), $"t={t}: φ < φ_min");
                for (int c = 0; c < Dim.Companies; c++)
                {
                    if (!next.CompaniesArr[c].Listed) continue;
                    Assert.True(DelistingGuard.PhiBp(next, c) >= PoolParams.PhiMinBp, $"t={t} company={c}: φ = {DelistingGuard.PhiBp(next, c)}");
                }
                distinctShares.Add(next.S[0]);
                s = next;
            }
            Assert.True(distinctShares.Count > 1, "S が 1 度も動いていない —— 買い戻しが通っていない");
            Assert.Equal(PoolParams.PhiMinBp, DelistingGuard.PhiBp(s, 0));   // 買い戻しがガードの下限ちょうどで止まっている（ガードが実際に効いた）
        }
    }
}
