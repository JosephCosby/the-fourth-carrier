using System;
using System.Collections.Generic;
using System.Linq;
using Carrier.Core.MinorEvents;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    public sealed class Ki189MinorEventTests
    {
        /// <summary>`(family, variant)` の全組（15 件）を機械的に列挙する。
        /// `TriggerMet`/`CapBp`/`ChoiceCount` がいずれも `variant` 1..3 を受理する契約に
        /// 依拠する（`MinorEventCatalog.SelectVariant` と同じ範囲）。</summary>
        private static IEnumerable<(MinorEventKind Family, int Variant)> AllFamilyVariants()
        {
            foreach (MinorEventKind family in Enum.GetValues(typeof(MinorEventKind)).Cast<MinorEventKind>())
                for (int variant = 1; variant <= 3; variant++)
                    yield return (family, variant);
        }

        /// <summary>`(family, variant, choice)` の全組を `ChoiceCount` から機械的に導出する。</summary>
        private static IEnumerable<(MinorEventKind Family, int Variant, int Choice)> AllChoices()
        {
            foreach ((MinorEventKind family, int variant) in AllFamilyVariants())
            {
                int n = MinorEventCatalog.ChoiceCount(family, variant);
                for (int choice = 0; choice < n; choice++)
                    yield return (family, variant, choice);
            }
        }

        [Fact]
        public void AllFamilyVariants_Enumerates15Rows()
        {
            // 母集団抽出そのものが壊れていないかの自己検証（`docs/core/game-design.md`§11.2「15 件。各 family 3 件ずつ」）。
            List<(MinorEventKind, int)> rows = AllFamilyVariants().ToList();
            Assert.Equal(15, rows.Count);
            Assert.Equal(15, rows.Distinct().Count());
        }

        [Fact]
        public void AllChoices_TotalsMatchChoiceCountSum()
        {
            // 手書きの「33件」を主張しない——ChoiceCountの合計と一致することだけを主張する。
            int expected = AllFamilyVariants().Sum(fv => MinorEventCatalog.ChoiceCount(fv.Family, fv.Variant));
            int actual = AllChoices().Count();
            Assert.Equal(expected, actual);
            Assert.True(expected > 0, "ChoiceCount の合計が 0 —— 走査対象がズレた");
        }

        [Fact]
        public void ChoiceLabelKey_IsUniquePerFamilyVariantChoice()
        {
            List<(MinorEventKind Family, int Variant, int Choice)> all = AllChoices().ToList();
            var keys = all.Select(t => MinorEventCatalog.ChoiceLabelKey(t.Family, t.Variant, t.Choice)).ToList();
            Assert.Equal(all.Count, keys.Distinct(StringComparer.Ordinal).Count());
        }

        [Fact]
        public void ChoiceLabelKey_MatchesExpectedShape()
        {
            // `Loc.Catalog`のキー形状規約（`ValLocCrossCheckTests.StrictKeyShape`）に合わせる:
            // 英字始まり・`.`区切り・各セグメントは英数字/`_`/`-`。
            var shape = new System.Text.RegularExpressions.Regex(
                @"^[A-Za-z][A-Za-z0-9_-]*(\.[A-Za-z0-9_-]+)+$");
            foreach ((MinorEventKind family, int variant, int choice) in AllChoices())
            {
                string key = MinorEventCatalog.ChoiceLabelKey(family, variant, choice);
                Assert.True(shape.IsMatch(key), $"キー形状に合わない: {key}");
                Assert.StartsWith("sc29.choice.e", key, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void ChoiceLabelKey_EncodesEDocIdConvention()
        {
            // `docs/core/game-design.md`§11.2 のE-ID表記（E{family+1}-{variant}）と1:1で対応することを確かめる
            // （例: Failure/variant=1 → E1-1 → "sc29.choice.e1_1.0"）。
            Assert.Equal("sc29.choice.e1_1.0", MinorEventCatalog.ChoiceLabelKey(MinorEventKind.Failure, 1, 0));
            Assert.Equal("sc29.choice.e5_3.1", MinorEventCatalog.ChoiceLabelKey(MinorEventKind.RegulatoryInquiry, 3, 1));
        }

        /// <summary>陽性対照: 添字が異なれば必ず異なるキーになる（キー生成が定数を返す退化を防ぐ）。</summary>
        [Fact]
        public void PositiveControl_DifferentChoiceIndexProducesDifferentKey()
        {
            string k0 = MinorEventCatalog.ChoiceLabelKey(MinorEventKind.Failure, 2, 0);
            string k1 = MinorEventCatalog.ChoiceLabelKey(MinorEventKind.Failure, 2, 1);
            string k2 = MinorEventCatalog.ChoiceLabelKey(MinorEventKind.Failure, 2, 2);
            Assert.NotEqual(k0, k1);
            Assert.NotEqual(k1, k2);
            Assert.NotEqual(k0, k2);
        }
    }
}
