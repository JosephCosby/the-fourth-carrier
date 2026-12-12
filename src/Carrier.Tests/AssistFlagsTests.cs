using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    public sealed class AssistFlagsTests
    {
        /// <summary>
        /// **陰**: 両ビットを立てた状態を保存して読み直すと、アクセサは「補助 OFF」を返す。
        /// 陽側だけだと「常に ON を返す実装」でも緑になるための対。
        /// </summary>
        [Fact]
        public void BothBitsSet_RoundTrips_AccessorsReportAssistOff()
        {
            WorldState s = WorldState.CreateMinimal(4200);
            s.AssistFlags = AssistOptions.WhatIfDisabledBit | AssistOptions.SensitivityDisabledBit;

            byte[] file = SaveFile.Encode(s);
            SaveFile.DecodeResult r = SaveFile.Decode(file);
            Assert.True(r.ChecksumOk);
            Assert.NotNull(r.State);

            Assert.False(AssistOptions.WhatIfEnabled(r.State!),
                "両ビットを立てたのに What-if プランナーが有効と読める");
            Assert.False(AssistOptions.SensitivityEnabled(r.State!),
                "両ビットを立てたのに感応度分析が有効と読める");
        }

        /// <summary>ビットは独立——片方だけ立てても他方のアクセサは ON のままである。</summary>
        [Fact]
        public void OnlyWhatIfBitSet_SensitivityAccessorStaysEnabled()
        {
            WorldState s = WorldState.CreateMinimal(4201);
            s.AssistFlags = AssistOptions.WhatIfDisabledBit;

            Assert.False(AssistOptions.WhatIfEnabled(s));
            Assert.True(AssistOptions.SensitivityEnabled(s));
        }

        [Fact]
        public void AllDisabledBits_FollowNamingConvention_AndAccessorReportsOnAtZero()
        {
            WorldState s = WorldState.CreateMinimal(4202);
            Assert.Equal(0, s.AssistFlags);   // 前提: 既定値は0（全補助ON）

            List<FieldInfo> fields = typeof(AssistOptions)
                .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(f => f.IsLiteral && !f.IsInitOnly && f.FieldType == typeof(int))
                .ToList();

            Assert.True(fields.Count > 0,
                "AssistOptions に public const int フィールドが1つも見つからない —— 反射走査が壊れている");

            foreach (FieldInfo field in fields)
            {
                Assert.True(field.Name.EndsWith("DisabledBit", StringComparison.Ordinal),
                    $"AssistOptions.{field.Name} は `*DisabledBit` 命名規約に従っていない —— " +
                    "正極性のビット（例: `TutorialEnabledBit`）が追加されると、旧セーブ（AssistFlags=0）で " +
                    "黙って当該機能がOFFへ倒れる（`0=全補助ON`前提の崩壊）。ビット名は必ず `*DisabledBit`（負極性）にすること。");

                string accessorName = field.Name[..^"DisabledBit".Length] + "Enabled";
                MethodInfo? accessor = typeof(AssistOptions).GetMethod(
                    accessorName, BindingFlags.Public | BindingFlags.Static, new[] { typeof(WorldState) });
                Assert.True(accessor is not null,
                    $"AssistOptions.{accessorName}(WorldState) が見つからない —— " +
                    $"{field.Name} に対応するアクセサの命名規約（`*DisabledBit` → `XxxEnabled`）が破れている。");

                var enabled = (bool)accessor!.Invoke(null, new object[] { s })!;
                Assert.True(enabled,
                    $"AssistOptions.{accessorName}(s) は AssistFlags==0 のとき true（補助ON）を返すべき —— " +
                    $"{field.Name} のビットが立っていないのに OFF と読める（旧セーブ互換の前提が崩れている）。");
            }
        }
    }
}
