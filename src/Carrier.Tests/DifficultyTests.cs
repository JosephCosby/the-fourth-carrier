using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class DifficultyTests
    {
        private const long Seed = 950301L;

        private static readonly Difficulty[] AllDifficulties =
            { Difficulty.Standard, Difficulty.Challenge, Difficulty.Harsh };

        private static string DescribeVal(object? v) => v switch
        {
            null => "null",
            long[] la => string.Join(",", la),
            int[] ia => string.Join(",", ia),
            Fx[] fa => string.Join(",", fa.Select(f => f.Raw)),
            Fx f => f.Raw.ToString(),
            _ => v.ToString() ?? "",
        };

        /// <summary>
        /// **9 パラメータ＋周辺の不変項目**を 1 つの辞書へダンプする。
        /// キーは `9p.*`（`docs/core/game-design.md` §9.1 の 9 項目）と `law.*`（`LawParams` の全フィールド。うち
        /// `TauUsoBp`／`TierCov`／`PsiFineBp` の 3 つだけが `9p.*` と重複する概念）に分かれる。
        /// **`9p.*` に含めるのはこれで全 9 項目**（`FoundingCapital`・`CreditLine`・`AiInitialScale`・
        /// `KappaAi`・`GSubMultiplier`・`CBarBps` の 6 つ＋ `law.TauUsoBp`／`law.TierCov`／`law.PsiFineBp`
        /// の 3 つ）。
        /// </summary>
        private static Dictionary<string, string> Dump(Difficulty d)
        {
            var dict = new Dictionary<string, string>();

            (long Num, long Den) fc = DifficultyParams.FoundingCapital(d);
            (long Num, long Den) cl = DifficultyParams.CreditLine(d);
            (long Num, long Den) ai = DifficultyParams.AiInitialScale(d);
            (long Num, long Den) ka = DifficultyParams.KappaAi(d);
            (long Num, long Den) gs = DifficultyParams.GSubMultiplier(d);
            dict["9p.FoundingCapital"] = $"{fc.Num}/{fc.Den}";
            dict["9p.CreditLine"] = $"{cl.Num}/{cl.Den}";
            dict["9p.AiInitialScale"] = $"{ai.Num}/{ai.Den}";
            dict["9p.KappaAi"] = $"{ka.Num}/{ka.Den}";
            dict["9p.GSubMultiplier"] = $"{gs.Num}/{gs.Den}";
            dict["9p.CBarBps"] = DifficultyParams.CBarBps(d).ToString();

            LawParams law = LawParams.ForDifficulty(d);
            foreach (FieldInfo f in typeof(LawParams).GetFields(BindingFlags.Public | BindingFlags.Instance))
                dict["law." + f.Name] = DescribeVal(f.GetValue(law));

            // ── 不変の canary（`Difficulty` を引数に持たないため差が出てはならない代表値）─────
            dict["inv.PriceParams.W"] = PriceParams.W.ToString();
            dict["inv.PriceParams.K"] = PriceParams.K.ToString();
            dict["inv.PriceParams.GMax"] = $"{PriceParams.GMaxNum}/{PriceParams.GMaxDen}";
            dict["inv.PriceParams.ThetaMax"] = $"{PriceParams.ThetaMaxNum}/{PriceParams.ThetaMaxDen}";
            dict["inv.EconParams.ThetaGb"] = $"{EconParams.ThetaGbNum}/{EconParams.ThetaGbDen}";
            dict["inv.RegimePolicy.TCorp"] = DescribeVal(RegimePolicy.TCorp);
            dict["inv.RegimePolicy.TShare"] = DescribeVal(RegimePolicy.TShare);
            dict["inv.RegimePolicy.LambdaSaNum"] = DescribeVal(RegimePolicy.LambdaSaNum);
            dict["inv.RegimePolicy.DeltaRho"] = DescribeVal(RegimePolicy.DeltaRho);
            dict["inv.AuctionParams.STopBase"] = AuctionParams.Default.STopBase.Raw.ToString();
            dict["inv.AuctionParams.ShareDelta"] = AuctionParams.Default.ShareDelta.Raw.ToString();

            return dict;
        }

        /// <summary>`docs/core/game-design.md` §9.1 の 9 キー（唯一、差が許される集合）。</summary>
        private static readonly string[] NineKeys =
        {
            "9p.FoundingCapital", "9p.CreditLine", "9p.AiInitialScale", "9p.KappaAi",
            "9p.GSubMultiplier", "9p.CBarBps", "law.TauUsoBp", "law.TierCov", "law.PsiFineBp",
        };

        /// <summary>
        /// **FR-110**: 難易度 3 種のパラメータ辞書をダンプして差分を取り、`docs/core/game-design.md` §9.1 の
        /// 9 キー以外に差分が存在しないことを検査する。加えて、9 キーの**全て**が
        /// どこかのペアで実際に差を持つ（=「配線しただけで実は動いていない」ことを防ぐ）ことも検査する。
        /// </summary>
        [Fact]
        public void FR110_DifficultyDump_DiffersOnlyInTheNineDocumentedKeys()
        {
            var std = Dump(Difficulty.Standard);
            var cha = Dump(Difficulty.Challenge);
            var har = Dump(Difficulty.Harsh);

            Assert.Equal(std.Keys.OrderBy(k => k), cha.Keys.OrderBy(k => k));
            Assert.Equal(std.Keys.OrderBy(k => k), har.Keys.OrderBy(k => k));

            var union = new HashSet<string>();
            foreach (string k in std.Keys)
            {
                if (std[k] != cha[k]) union.Add(k);
                if (std[k] != har[k]) union.Add(k);
                if (cha[k] != har[k]) union.Add(k);
            }

            var unexpected = union.Except(NineKeys).OrderBy(k => k).ToArray();
            Assert.True(unexpected.Length == 0,
                "9 キー以外で難易度により差が生じている: " + string.Join(", ", unexpected));

            var missing = NineKeys.Except(union).OrderBy(k => k).ToArray();
            Assert.True(missing.Length == 0,
                "9 キーのうち、どの難易度ペアでも差が生じていないものがある（配線漏れの疑い）: "
                + string.Join(", ", missing));
        }

        /// <summary>
        /// **FR-111**: `docs/core/game-design.md` §9.2 の 16 禁止項目のうち `LawParams` の外側にある代表値、
        /// および PL-8 の追加 5 項目（`σ_AT` は `LawParams` に属するため
        /// `M3RegulationTests.CHK14_OnlyThreeFieldsMayVaryByDifficulty` の対象。残り 4 項目）が、
        /// **難易度に関わらず** `docs/core/game-design.md` §9.2 の確定値のまま一致することを検査する。
        /// これらはいずれも `Difficulty` を入力に取らない実装（`Market/`・`RegimeTransition` は
        /// `grep -rn "Difficulty" src/Carrier.Core/Market` が 0 件）であるため、差が生じるとすれば
        /// 将来の変更による regression のみである——本検査はその回帰検査として機能する。
        /// </summary>
        [Fact]
        public void FR111_InvariantItemsOutsideLawParams_MatchDocs30Section92()
        {
            // #1 規制期間 W = 3 ティック。
            Assert.Equal(3, PriceParams.W);
            // #2 基準価格の平均期間 K = 4 ティック。
            Assert.Equal(4, PriceParams.K);
            // #4 マーケットインパクト係数 λ = 0.35。
            Assert.Equal(35, PriceParams.LambdaNum); Assert.Equal(100, PriceParams.LambdaDen);
            // #5 建玉上限系: θ_max = 25%。
            Assert.Equal(25, PriceParams.ThetaMaxNum); Assert.Equal(100, PriceParams.ThetaMaxDen);
            // #9 発行承認枠 g_max = 発行済の 7%。
            Assert.Equal(7, PriceParams.GMaxNum); Assert.Equal(100, PriceParams.GMaxDen);
            // #10 期間あたり自己株式取得量上限 = 4 ティックあたり発行済の 2%。
            Assert.Equal(2, PriceParams.BuybackCapNum); Assert.Equal(100, PriceParams.BuybackCapDen);
            Assert.Equal(4, PriceParams.BuybackCapTicks);
            // #14 国債保有上限 θ_gb = 0.30。
            Assert.Equal(30, EconParams.ThetaGbNum); Assert.Equal(100, EconParams.ThetaGbDen);

            // PL-8 の追加 5 項目のうち σ_AT 以外（T_share・λ_SA・Δρ・t_corp）。
            // これらは `docs/core/politics-law.md` §3.5 のレジーム表の値（`RegimePolicy`）であり、`Difficulty` を
            // 引数に取らない（`grep -n "Difficulty" src/Carrier.Core/Politics/RegimeTransition.cs`
            // の 0 件で確認済み——`RegimePolicy` は同ファイルに定義されている）。
            // **`Fx.Raw` を百分率へ逆算しない**（整数除算の丸めで `40/100` 等が僅かにずれるため）。
            // `PoliticsNumerics.Ratio` と同じ生成経路で作った期待値どうしを `.Raw` で比較する。
            AssertFxArray(new[] { (50, 100), (40, 100), (50, 100) }, RegimePolicy.TShare);
            Assert.Equal(new long[] { 1, 1, 1 }, RegimePolicy.LambdaSaNum);
            Assert.Equal(new long[] { 4, 2, 4 }, RegimePolicy.LambdaSaDen);
            AssertFxArray(new[] { (22, 100), (32, 100), (26, 100) }, RegimePolicy.TCorp);
            AssertFxArray(new[] { (-5, 100), (0, 100), (5, 100) }, RegimePolicy.DeltaRho);
        }

        private static void AssertFxArray((int Num, int Den)[] expected, Fx[] actual)
        {
            Assert.Equal(expected.Length, actual.Length);
            for (int i = 0; i < expected.Length; i++)
                Assert.Equal(PoliticsNumerics.Ratio(expected[i].Num, expected[i].Den).Raw, actual[i].Raw);
        }

        /// <summary>
        /// **E2E ①**: `NewGameWorld.Create` の難易度分岐（初期資本・AI 初期規模）がコアの
        /// `WorldState` に実際に反映されることを検査する（`docs/core/game-design.md` §9.1 行 1〜3）。
        /// </summary>
        [Fact]
        public void E2E_Create_AppliesInitialCapitalAndAiScale_ByDifficulty()
        {
            WorldState std = NewGameWorld.Create(Seed, Difficulty.Standard);
            WorldState cha = NewGameWorld.Create(Seed, Difficulty.Challenge);
            WorldState har = NewGameWorld.Create(Seed, Difficulty.Harsh);

            // #1 創業時払込資本（＝ 初期現金。§2.7「全額現金」）。
            Assert.Equal(NewGameWorld.InitialCash, std.Cash[0].Raw);
            Assert.Equal(NewGameWorld.InitialCash * 75 / 100, cha.Cash[0].Raw);
            Assert.Equal(NewGameWorld.InitialCash * 55 / 100, har.Cash[0].Raw);

            // #2 初期融資枠。
            Assert.Equal(NewGameWorld.InitialCreditLine, std.Undrawn[0].Raw);
            Assert.Equal(NewGameWorld.InitialCreditLine * 80 / 100, cha.Undrawn[0].Raw);
            Assert.Equal(NewGameWorld.InitialCreditLine * 60 / 100, har.Undrawn[0].Raw);

            int repSlot = NewGameWorld.InitialAiSlots(Seed)[0];
            long AiOneSubs(WorldState s)
            {
                long total = 0;
                for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                    total += s.SubN[WorldState.IdxCMS(repSlot, m, seg)];
                return total;
            }
            long stdSubs = AiOneSubs(std);
            Assert.Equal(stdSubs * 125 / 100, AiOneSubs(cha));
            Assert.Equal(stdSubs * 155 / 100, AiOneSubs(har));

            // 標準難易度は既存の確定値のまま（回帰検査）。
            Assert.Equal(NewGameWorld.InitialCash, NewGameWorld.InitialEquity);
        }

        /// <summary>
        /// **E2E ②**: `s.Difficulty` から `LawModule.ParamsFor` を経て規制の実値
        /// （τ_USO・ψ_fine・tier_cov）が実際に届くこと（`docs/core/game-design.md` §9.1 行 5〜7）。
        /// `LawModule` は結線済み（`Tick.cs` の `T6`／`T8` が `LawModule.ParamsFor(s.Difficulty)` を
        /// 呼ぶ）ため、本検査は「`Create` が書いた `Difficulty` が正しく `ParamsFor` に届く」ことを見る。
        /// </summary>
        [Fact]
        public void E2E_WorldDifficulty_ReachesLawModuleParamsFor()
        {
            WorldState har = NewGameWorld.Create(Seed, Difficulty.Harsh);
            Assert.Equal(Difficulty.Harsh, har.Difficulty);

            LawParams viaModule = LawModule.ParamsFor(har.Difficulty);
            LawParams direct = LawParams.ForDifficulty(Difficulty.Harsh);
            Assert.Equal(direct.TauUsoBp, viaModule.TauUsoBp);
            Assert.Equal(direct.TierCov, viaModule.TierCov);
            Assert.Equal(direct.PsiFineBp, viaModule.PsiFineBp);
        }

        /// <summary>
        /// **E2E ③（`c̄`）**: `BusinessEconomy.Macro` の平均調整 AR(2) が正しく動くことを、
        /// 同一シード・異なる難易度の 2 世界を数ティック走らせて検査する。
        /// **鍵となる不変性**: 偏差の漸化式（`ρ1・ρ2・σ_c・ε_t`）は難易度に依存しないため、
        /// クランプが作動しない限り `c_harsh(t) − c_standard(t)` は**厳密に** `c̄_harsh − c̄_standard`
        /// のまま変化しない（`docs/core/economy.md` §3.2「`c_t ← c̄ + (AR(2) 成分)`」の直接の帰結）。
        /// </summary>
        [Fact]
        public void E2E_Macro_CBarShiftsObservedC_ByExactlyTheDifficultyDelta()
        {
            WorldState std = NewGameWorld.Create(Seed, Difficulty.Standard);
            WorldState har = NewGameWorld.Create(Seed, Difficulty.Harsh);

            long expectedDeltaBps = DifficultyParams.CBarBps(Difficulty.Harsh) - DifficultyParams.CBarBps(Difficulty.Standard);
            Assert.Equal(-120, expectedDeltaBps);

            // t=0（`Create` 直後）は偏差 0 であり、観測値そのものが c̄ に一致する。
            Assert.Equal(0L, EconParams.FxToBps(std.C));
            Assert.Equal(-120L, EconParams.FxToBps(har.C));

            for (int tick = 1; tick <= 5; tick++)
            {
                // 実際の進行に近づけるため（RNG の引きを変える）両世界のティックを揃えて進める——
                // 本検査の主張自体は eps の値に依存しない（下記コメント参照）が、
                // 同一 tick で eps が固定され続ける退化したケースを避ける。
                std.Tick = new TickIndex(tick);
                har.Tick = new TickIndex(tick);
                BusinessEconomy.Macro(std);
                BusinessEconomy.Macro(har);
                long cStd = EconParams.FxToBps(std.C);
                long cHar = EconParams.FxToBps(har.C);
                // クランプ（±400bp）が作動していないことを前提の一部として確認する。
                Assert.InRange(cStd, -399, 399);
                Assert.InRange(cHar, -399, 399);
                Assert.Equal(expectedDeltaBps, cHar - cStd);
            }
        }
    }
}
