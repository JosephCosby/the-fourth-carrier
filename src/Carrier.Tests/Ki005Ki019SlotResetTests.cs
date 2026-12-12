using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// KI-005／KI-019: スロット再利用（`AuctionAnnounce.ResetCompanySlotArrays`）の網羅性を
    /// リフレクションで固定する。`WorldState` の会社添字配列（`Length % Dim.Companies == 0`）を
    /// 総なめし、reset 後に対象スロットが既定値へ戻ることを検査する。
    ///
    /// **元帳経路の残高**（`Accounts`／`Cash`／`PlAcc`／`CfAcc`／`Retained`／`EquityPaid`／
    /// `BidBondLocked`）は対象外 —— 残高が動くのは T15 単段のみ（`Ledger.cs` 冒頭 doc）であり、
    /// T8（本関数の呼び出し元 `MaybeSpawnEntrant`）で直接ゼロ化すると I-2／I-5 の全社保存則が
    /// 破れる。退出側（`Tick.T12_AiBankruptcy`）がこれらを清算しない欠陥は別途起票した
    /// （KI-1310。`Tick.cs` は本バッチの対象外）。
    /// </summary>
    public sealed class Ki005Ki019SlotResetTests
    {
        private const int Slot = 5;   // M3AuctionFixture の参入候補スロット（5・6）

        /// <summary>会社添字ではないのに `Length % Dim.Companies == 0` になる偶然の一致。</summary>
        private static readonly HashSet<string> ExcludedCoincidental = new HashSet<string>
        {
            "LessonRead",   // Dim.Lessons=21=3×7。30 §10.2 のレッスンIDで会社次元を持たない
        };

        /// <summary>`Company` 構造体ごと代入される（`MaybeSpawnEntrant` 本体）。本関数の対象外。</summary>
        private static readonly HashSet<string> ExcludedWholesaleReplace = new HashSet<string>
        {
            "CompaniesArr",
        };

        /// <summary>
        /// 元帳経路の残高。T15（`Tick.T15_CloseStatements`）だけが書く単段原則の対象であり、
        /// T8 側の本関数で直接ゼロ化すると全社保存則が壊れる。退出側の清算漏れは別欠陥。
        /// </summary>
        private static readonly HashSet<string> ExcludedLedgerMirror = new HashSet<string>
        {
            "Accounts", "Cash", "PlAcc", "CfAcc", "Retained", "EquityPaid", "BidBondLocked",
            "Debt", "DebtSchedule", "Bonds",   // L01／A07 の鏡像。勘定と一緒にしか動かせない（REV-043・KI-1311）
        };

        private static bool ShouldSkip(FieldInfo f)
            => ExcludedCoincidental.Contains(f.Name)
            || ExcludedWholesaleReplace.Contains(f.Name)
            || ExcludedLedgerMirror.Contains(f.Name);

        private static readonly Dictionary<Type, Func<object>> DirtyFactory = new Dictionary<Type, Func<object>>
        {
            [typeof(Money)] = () => new Money(123_456_789L),
            [typeof(Fx)] = () => new Fx(123_456_789L),
            [typeof(long)] = () => 123_456_789L,
            [typeof(int)] = () => 123_456,
            [typeof(bool)] = () => true,
            [typeof(TickIndex)] = () => new TickIndex(999),
            [typeof(Rating)] = () => Rating.D,
        };

        /// <summary>会社添字配列の候補: 公開フィールドで配列型・要素数が `Dim.Companies` の倍数。</summary>
        private static List<FieldInfo> CompanyIndexedCandidates()
        {
            WorldState fresh = new WorldState();
            return typeof(WorldState)
                .GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Where(f => f.FieldType.IsArray)
                .Where(f =>
                {
                    var arr = (Array)f.GetValue(fresh)!;
                    return arr.Length > 0 && arr.Length % Dim.Companies == 0;
                })
                .ToList();
        }

        private static void DirtyOne(WorldState s, int slot, FieldInfo f)
        {
            var arr = (Array)f.GetValue(s)!;
            int stride = arr.Length / Dim.Companies;
            if (f.Name == "Bonds")
            {
                var list = (IList)arr.GetValue(slot)!;
                list.Add(Activator.CreateInstance(typeof(BondLot))!);
                return;
            }
            Type elemType = f.FieldType.GetElementType()!;
            if (!DirtyFactory.TryGetValue(elemType, out Func<object>? factory))
                throw new InvalidOperationException(
                    $"未対応の要素型 {elemType}（フィールド {f.Name}）—— DirtyFactory に追加すること");
            object v = factory();
            for (int k = 0; k < stride; k++) arr.SetValue(v, slot * stride + k);
        }

        private static bool SlotIsDefault(WorldState s, FieldInfo f, int slot, out string detail)
        {
            var arr = (Array)f.GetValue(s)!;
            int stride = arr.Length / Dim.Companies;
            if (f.Name == "Bonds")
            {
                var list = (IList)arr.GetValue(slot)!;
                detail = $"Count={list.Count}";
                return list.Count == 0;
            }
            Type elemType = f.FieldType.GetElementType()!;
            object dflt = Activator.CreateInstance(elemType)!;
            for (int k = 0; k < stride; k++)
            {
                int idx = slot * stride + k;
                object v = arr.GetValue(idx)!;
                if (!v.Equals(dflt))
                {
                    detail = $"idx={idx} value={v}";
                    return false;
                }
            }
            detail = "";
            return true;
        }

        [Fact]
        public void ResetCompanySlotArrays_ZeroesEveryAuxiliaryCompanyIndexedArray()
        {
            List<FieldInfo> candidates = CompanyIndexedCandidates();
            int checkedCount = candidates.Count(f => !ShouldSkip(f));
            Assert.True(checkedCount >= 25,
                $"会社添字候補が想定より少ない（{checkedCount} 件）—— 判定式かフィールド一覧が壊れている");

            WorldState s = M3AuctionFixture.Create();
            foreach (FieldInfo f in candidates)
                if (!ShouldSkip(f)) DirtyOne(s, Slot, f);

            AuctionAnnounce.ResetCompanySlotArrays(s, Slot);

            var stillDirty = new List<string>();
            foreach (FieldInfo f in candidates)
            {
                if (ShouldSkip(f)) continue;
                if (!SlotIsDefault(s, f, Slot, out string detail))
                    stillDirty.Add($"{f.Name}({detail})");
            }

            Assert.True(stillDirty.Count == 0,
                "reset 漏れ（既定値に戻っていない）: " + string.Join(", ", stillDirty));
        }

        /// <summary>陽性対照: 汚した値がリセットなしでは残ること（検査そのものが空振りでない）。</summary>
        [Fact]
        public void Dirty_WithoutReset_LeavesNonDefaultValues()
        {
            List<FieldInfo> candidates = CompanyIndexedCandidates();
            FieldInfo s0 = candidates.First(f => f.Name == "AdBudget");

            WorldState s = M3AuctionFixture.Create();
            DirtyOne(s, Slot, s0);

            Assert.False(SlotIsDefault(s, s0, Slot, out _), "Dirty が効いていない（対照が空振り）");
        }
    }
}
