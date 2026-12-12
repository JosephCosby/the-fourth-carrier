using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class KI297AiSelectionTests
    {
        private readonly ITestOutputHelper _out;
        public KI297AiSelectionTests(ITestOutputHelper o) { _out = o; }

        private static readonly Difficulty[] AllDifficulties =
            { Difficulty.Standard, Difficulty.Challenge, Difficulty.Harsh };

        private static readonly int[][] AllCombinations =
        {
            new[] { 1, 2, 3 },
            new[] { 1, 2, 4 },
            new[] { 1, 2, 5 },
            new[] { 1, 3, 4 },
            new[] { 1, 3, 5 },
            new[] { 1, 4, 5 },
            new[] { 2, 3, 4 },
            new[] { 2, 3, 5 },
            new[] { 2, 4, 5 },
            new[] { 3, 4, 5 },
        };

        private static string Key(int[] combo) => string.Join(",", combo);

        [Fact]
        public void InitialAiSlots_IsDeterministic_SameSeedAlwaysSelectsSameThreeCompanies()
        {
            for (long seed = 1; seed <= 20; seed++)
            {
                int[] first = NewGameWorld.InitialAiSlots(seed);
                int[] second = NewGameWorld.InitialAiSlots(seed);
                Assert.Equal(first, second);

                // `Create` 経由でも同じ選抜になること（配線の確認。乱数消費が `InitialAiSlots`
                // 呼び出し順やほかの初期化と干渉して結果がずれていないこと）。
                WorldState s = NewGameWorld.Create(seed, Difficulty.Standard);
                int[] listedSlots = ListedAiSlots(s);
                System.Array.Sort(listedSlots);
                Assert.Equal(first, listedSlots);
            }
        }

        [Fact]
        public void InitialAiSlots_AllTenCombinationsAreReachable_AcrossManySeeds()
        {
            var seen = new HashSet<string>();
            for (long seed = 0; seed < 500 && seen.Count < AllCombinations.Length; seed++)
                seen.Add(Key(NewGameWorld.InitialAiSlots(seed)));

            Assert.Equal(AllCombinations.Length, seen.Count);
            foreach (int[] combo in AllCombinations)
                Assert.Contains(Key(combo), seen);
        }

        [Fact]
        public void InitialAiSlots_EveryReturnedComboIsAValidC5Choose3RowInAscendingOrder()
        {
            for (long seed = 0; seed < 200; seed++)
            {
                int[] combo = NewGameWorld.InitialAiSlots(seed);
                Assert.Equal(3, combo.Length);
                Assert.True(combo[0] < combo[1] && combo[1] < combo[2], $"seed={seed}: 昇順であること（実測 {Key(combo)}）");
                foreach (int slot in combo) Assert.InRange(slot, 1, 5);
                Assert.Contains(Key(combo), AllCombinations.Select(Key));
            }
        }

        [Theory]
        [InlineData(1L)]
        [InlineData(2L)]
        [InlineData(20260828L)]
        [InlineData(999999L)]
        public void Create_ListedCompanyCount_EqualsActiveAiCompanyCount_EqualsThree(long seed)
        {
            WorldState s = NewGameWorld.Create(seed, Difficulty.Standard);
            int[] selected = NewGameWorld.InitialAiSlots(seed);

            int listedCount = 0, activeAiCompanies = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                Company co = s.CompaniesArr[c];
                if (co.Listed) listedCount++;
                if (co.Kind == CompanyKind.Ai && co.Active) activeAiCompanies++;
            }

            Assert.Equal(3, listedCount);
            Assert.Equal(3, activeAiCompanies);
            Assert.Equal(3, selected.Length);
        }

        [Theory]
        [InlineData(1L)]
        [InlineData(20260828L)]
        public void Create_NonSelectedAiSlots_RemainInactiveAndUnlisted(long seed)
        {
            WorldState s = NewGameWorld.Create(seed, Difficulty.Standard);
            int[] selected = NewGameWorld.InitialAiSlots(seed);

            for (int c = 1; c <= 5; c++)
            {
                if (System.Array.IndexOf(selected, c) >= 0) continue;   // 選抜スロットは対象外
                Company co = s.CompaniesArr[c];
                Assert.False(co.Active, $"slot={c}: 非選抜 AI は Active=false のままであること");
                Assert.False(co.Listed, $"slot={c}: 非選抜 AI は Listed=false のままであること");
            }
        }

        [Theory]
        [InlineData(1L)]
        [InlineData(20260828L)]
        public void Create_SelectedAiCompanies_HoldLicensesInBandsOneToThree_OneCompanyOneBand(long seed)
        {
            WorldState s = NewGameWorld.Create(seed, Difficulty.Standard);
            int[] selected = NewGameWorld.InitialAiSlots(seed);   // 昇順

            var bandsSeen = new HashSet<int>();
            for (int rank = 0; rank < selected.Length; rank++)
            {
                int slot = selected[rank];
                var holderId = new EntityId(slot + 1);
                License lic = s.Licenses.Single(l => l.Holder == holderId);
                Assert.InRange(lic.Band, 1, 3);
                Assert.True(bandsSeen.Add(lic.Band), $"帯域 {lic.Band} が重複していないこと（1 社 1 帯域）");
                // 昇順スロットの順位＝帯域（`NewGameWorld.Create` の `AddLicense(..., band: rank + 1, ...)`）。
                Assert.Equal(rank + 1, lic.Band);
            }
            Assert.Equal(new[] { 1, 2, 3 }, bandsSeen.OrderBy(b => b));
        }

        [Fact]
        public void HhiBase_PinsToMeasuredValue_AcrossSeedsAndDifficulties()
        {
            long hhiBase = AuctionParams.Default.HhiBase;
            foreach (Difficulty d in AllDifficulties)
                foreach (long seed in new long[] { 1, 2, 20260828, 999999 })
                {
                    WorldState s = NewGameWorld.Create(seed, d);
                    long hhi = AuctionValuation.HhiNational(s);
                    Assert.Equal(hhiBase, hhi);
                    Assert.False(s.SetasideTriggerActive, $"seed={seed} difficulty={d}: t=0 でトリガが立っていないこと（前提の確認）");
                }
        }

        [Fact]
        public void STopBase_PinsToMeasuredValue_AcrossSeedsAndDifficulties()
        {
            Fx sTopBase = AuctionParams.Default.STopBase;
            _out.WriteLine($"STopBase raw={sTopBase.Raw}/{Fx.One.Raw} ({(double)sTopBase.Raw / Fx.One.Raw:P4})");
            foreach (Difficulty d in AllDifficulties)
                foreach (long seed in new long[] { 1, 2, 20260828, 999999 })
                {
                    WorldState s = NewGameWorld.Create(seed, d);
                    Fx sTop = AuctionValuation.STop(s);
                    Assert.Equal(sTopBase, sTop);
                }
        }

        /// <summary>
        /// **AUC-24（静的 pin）**: `STopBase + ShareDelta`（実効発火閾値の S_top 脚。SOC で最も厳しい）は
        /// `TShare[LIB]`（＝`TShare[IND]`＝50%。本書のトリガ閾値の自己拘束上限）を超えないこと。
        /// `docs/core/domains/politics-law/auction.md` AUC-24「本書のトリガ閾値 T_share は、いかなるレジーム・
        /// いかなる難易度でも 50% を超えてはならない」の帰結として、ベースライン相対化後の実効閾値にも
        /// 同じ上限を課す——レジーム・難易度に依存しない定数同士の比較であるため乱数は使わない。
        /// </summary>
        [Fact]
        public void EffectiveSTopThreshold_NeverExceeds_TShareCeiling()
        {
            AuctionParams p = AuctionParams.Default;
            Fx effective = p.STopBase + p.ShareDelta;
            Fx ceiling = p.TShare[(int)Regime.LIB];
            Assert.True(ceiling == p.TShare[(int)Regime.IND], "AUC-24 前提: LIB と IND の T_share はいずれも 50% で同値であること");
            Assert.True(effective <= ceiling,
                $"実効 S_top 脚閾値（STopBase+ShareDelta={effective.Raw}/{Fx.One.Raw}）は "
                + $"T_share[LIB]（{ceiling.Raw}/{Fx.One.Raw}）を超えないこと（AUC-24 の自己拘束）");
        }

        /// <summary>
        /// **`ShareDelta` は `ShareHysteresis`（解除側のシェア差）と同値であることの機構的 pin**。
        /// `AuctionParams.cs` の `ShareDelta` doc コメントは「フィールド初期化子は同一クラスの
        /// 非静的フィールドを参照できない（CS0236）ため独立の literal で持つ。値がずれたら
        /// 両方を直す」と注意書きするだけであり、それを強制する機構ではない——本テストがその機構。
        /// </summary>
        [Fact]
        public void ShareDelta_EqualsShareHysteresis()
        {
            AuctionParams p = AuctionParams.Default;
            Assert.True(p.ShareDelta == p.ShareHysteresis,
                $"ShareDelta（{p.ShareDelta.Raw}/{Fx.One.Raw}）は ShareHysteresis（{p.ShareHysteresis.Raw}/{Fx.One.Raw}）と同値であること"
                + "（AuctionParams.cs で意図的に同値の独立 literal として持たれている。**同値は現時点の較正の帰結であり不変条件ではない**——"
                + "docs/93 2026-09-07 裁定は Δ_share を暫定としている。Δ_share を再裁定したら本テストは削除する）");
        }

        [Theory]
        [InlineData(Difficulty.Standard)]
        [InlineData(Difficulty.Challenge)]
        [InlineData(Difficulty.Harsh)]
        public void SocSTop_AtCreation_IsBelowSocTShare_AcrossDifficulties(Difficulty d)
        {
            foreach (long seed in new long[] { 1, 2, 20260828, 999999 })
            {
                WorldState s = NewGameWorld.Create(seed, d);
                s.Regime = Regime.SOC;
                Fx sTop = AuctionValuation.STop(s);
                Fx tShare = AuctionParams.Default.TShare[(int)Regime.SOC];
                _out.WriteLine($"difficulty={d} seed={seed}: S_top={sTop.Raw}/{Fx.One.Raw} "
                    + $"({(double)sTop.Raw / Fx.One.Raw:P4})  T_share[SOC]={tShare.Raw}/{Fx.One.Raw} "
                    + $"({(double)tShare.Raw / Fx.One.Raw:P4})");
                Assert.True(sTop < tShare,
                    $"difficulty={d} seed={seed}: S_top（実測 {sTop.Raw}/{Fx.One.Raw}）は "
                    + $"SOC の T_share（{tShare.Raw}/{Fx.One.Raw}）未満であること —— "
                    + "境界一致・逆転は t=0 の恒久 set-aside ラッチを再発させる");
                Assert.False(AuctionValuation.EvaluateTrigger(s, AuctionParams.Default),
                    $"difficulty={d} seed={seed}: SOC 下でも t=0 では set-aside トリガが非発火であること");
            }
        }

        [Fact]
        public void Ki299_AllSeeds0To499_SelectedThreeStartLicensed_NonSelectedAndSlot6Unlicensed()
        {
            var perCombo = new Dictionary<string, string>();
            var seedsPerCombo = new Dictionary<string, int>();
            var sw = System.Diagnostics.Stopwatch.StartNew();

            for (long seed = 0; seed < 500; seed++)
            {
                WorldState s = NewGameWorld.Create(seed, Difficulty.Standard);
                int[] selected = NewGameWorld.InitialAiSlots(seed);   // 昇順
                string key = Key(selected);

                // (a)(b) 選抜 3 社: Active && Listed && Ai、有効免許ちょうど 1 枚、帯域 1..3・1 社 1 帯域・順位＝帯域
                var bandsSeen = new HashSet<int>();
                for (int rank = 0; rank < selected.Length; rank++)
                {
                    int slot = selected[rank];
                    Company co = s.CompaniesArr[slot];
                    Assert.True(co.Active && co.Listed && co.Kind == CompanyKind.Ai,
                        $"seed={seed} combo=[{key}] slot={slot}: Active={co.Active} Listed={co.Listed} Kind={co.Kind}（選抜社は Active かつ Listed の AI であること）");
                    License[] active = s.Licenses.Where(l => l.Holder == co.Id && LicenseRules.IsActive(l.Status)).ToArray();
                    Assert.True(active.Length == 1,
                        $"seed={seed} combo=[{key}] slot={slot}: 有効免許が {active.Length} 枚（ちょうど 1 枚であること）");
                    Assert.InRange(active[0].Band, 1, 3);
                    Assert.Equal(rank + 1, active[0].Band);
                    Assert.True(bandsSeen.Add(active[0].Band),
                        $"seed={seed} combo=[{key}]: 帯域 {active[0].Band} が重複（1 社 1 帯域であること）");
                }
                Assert.Equal(new[] { 1, 2, 3 }, bandsSeen.OrderBy(b => b));

                // (c) 非選抜 2 スロット（昇順）: 起動時点では無免許（DEC-074 で Grant は per-holder key に
                // なり、別保有者の帯域は衝突なく即座に取得できるため、「順に試して初めて空く band」を
                // 見る意味が無い——NewGameWorld が付与しないという事実だけを見る）。
                int[] nonSelected = Enumerable.Range(1, 5).Where(c => System.Array.IndexOf(selected, c) < 0).ToArray();
                Assert.Equal(2, nonSelected.Length);
                for (int i = 0; i < nonSelected.Length; i++)
                {
                    int slot = nonSelected[i];
                    Activate(s, slot);
                    Assert.False(Concentration.HoldsActiveLicense(s, s.CompaniesArr[slot].Id),
                        $"seed={seed} combo=[{key}] 非選抜 slot={slot}: 起動直後は無免許であること");
                }

                // (d) slot 6: 起動しても無免許のままであること
                Activate(s, 6);
                Assert.True(s.CompaniesArr[6].Active, $"seed={seed} combo=[{key}] slot=6: Active のままであること");
                Assert.False(Concentration.HoldsActiveLicense(s, s.CompaniesArr[6].Id),
                    $"seed={seed} combo=[{key}] slot=6: 無免許であること");

                string row = $"selected=[{key}] bands 1,2,3 | nonSelected {nonSelected[0]},{nonSelected[1]}: unlicensed Active | slot6: unlicensed Active";
                if (perCombo.TryGetValue(key, out string? prev))
                    Assert.Equal(prev, row);   // 同一組合せは seed によらず同じ結果であること
                else
                    perCombo[key] = row;
                seedsPerCombo[key] = seedsPerCombo.TryGetValue(key, out int n) ? n + 1 : 1;
            }
            sw.Stop();

            _out.WriteLine($"seed 0..499 sweep: {sw.ElapsedMilliseconds} ms");
            foreach (int[] combo in AllCombinations)
            {
                string key = Key(combo);
                _out.WriteLine(perCombo.TryGetValue(key, out string? row)
                    ? $"{row} | seeds={seedsPerCombo[key]}"
                    : $"selected=[{key}] : NOT REACHED");
            }

            Assert.Equal(AllCombinations.Length, perCombo.Count);
            foreach (int[] combo in AllCombinations)
                Assert.True(perCombo.ContainsKey(Key(combo)), $"組合せ [{Key(combo)}] が seed 0..499 で到達していること");
        }

        private static void Activate(WorldState s, int slot)
        {
            Company co = s.CompaniesArr[slot];
            co.Active = true;
            s.CompaniesArr[slot] = co;
        }

        private static int[] ListedAiSlots(WorldState s)
        {
            var result = new List<int>(3);
            for (int c = 0; c < Dim.Companies; c++)
                if (s.CompaniesArr[c].Listed) result.Add(c);
            return result.ToArray();
        }
    }
}
