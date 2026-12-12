using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>KI-1001（REV-027重大1）: `Tick.CapexOutstanding`が`Tick.Commit`＋当ティック分の
    /// 分割額に一致すること、および実際にティックを進めた系列で単調に減ることを固定する。</summary>
    public class CapexOutstandingTests
    {
        private static EntityId PlayerCo => new EntityId(1);

        [Fact]
        public void CapexOutstanding_EqualsCommit_PlusCurrentTickInstallment()
        {
            WorldState s = WorldState.CreateMinimal(masterSeed: 1);
            var order = new CapexOrder
            {
                Company = PlayerCo, Market = new EntityId(1), Gen = 1,
                Amount = new Money(1_000_000L), OrderTick = s.Tick,
            };
            s.CapexOrders.Add(order);

            Money commit = Tick.Commit(s, PlayerCo);
            Money outstanding = Tick.CapexOutstanding(s, PlayerCo);
            Money thisTickInstalment = Tick.Installment(in order, s.Tick);

            Assert.Equal(commit.Raw + thisTickInstalment.Raw, outstanding.Raw);
        }

        /// <summary>発注ティック直後の画面は100%（当ティック分がまだ支払われていない）。
        /// ティックを1本進めるたびに支払が消化され、50%→20%→0の順に減る（REV-027重大1の
        /// プレイ実系列。`s.Tick`を直代入せず`Tick.Run`でパイプラインを回す）。</summary>
        [Fact]
        public void CapexOutstanding_DecreasesAcrossRealTicks_100_50_20_0()
        {
            WorldState s = WorldState.CreateMinimal(masterSeed: 1);
            s.CapexOrders.Add(new CapexOrder
            {
                Company = PlayerCo, Market = new EntityId(1), Gen = 1,
                Amount = new Money(1_000_000L), OrderTick = s.Tick,
            });

            Assert.Equal(1_000_000L, Tick.CapexOutstanding(s, PlayerCo).Raw);

            WorldState s1 = Tick.Run(s, Array.Empty<ICommand>()).Next;
            Assert.Equal(500_000L, Tick.CapexOutstanding(s1, PlayerCo).Raw);

            WorldState s2 = Tick.Run(s1, Array.Empty<ICommand>()).Next;
            Assert.Equal(200_000L, Tick.CapexOutstanding(s2, PlayerCo).Raw);

            WorldState s3 = Tick.Run(s2, Array.Empty<ICommand>()).Next;
            Assert.Equal(0L, Tick.CapexOutstanding(s3, PlayerCo).Raw);
        }

        /// <summary>KI-1040（REV-029軽微3）: 発注ティックの異なる2件（うち1件は支払途中）を
        /// 同時に持たせても`CapexOutstanding == Commit + 当期分`が成り立つことを固定する
        /// （手書き1件だけの標本では今後`Commit`だけが別規則で狭まっても検知できない）。</summary>
        [Fact]
        public void CapexOutstanding_EqualsCommit_PlusCurrentTickInstallment_TwoOrdersDifferentOffsets()
        {
            WorldState s = WorldState.CreateMinimal(masterSeed: 1);
            s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            s = Tick.Run(s, Array.Empty<ICommand>()).Next;   // s.Tick == 2（負のOrderTickを避ける）

            var fresh = new CapexOrder
            {
                Company = PlayerCo, Market = new EntityId(1), Gen = 1,
                Amount = new Money(900_000L), OrderTick = s.Tick,
            };
            var midway = new CapexOrder
            {
                Company = PlayerCo, Market = new EntityId(2), Gen = 1,
                Amount = new Money(600_000L), OrderTick = new TickIndex(s.Tick.Value - 1),
            };
            s.CapexOrders.Add(fresh);
            s.CapexOrders.Add(midway);

            Money commit = Tick.Commit(s, PlayerCo);
            Money outstanding = Tick.CapexOutstanding(s, PlayerCo);
            Money thisTickSum = Tick.Installment(in fresh, s.Tick) + Tick.Installment(in midway, s.Tick);

            Assert.Equal(commit.Raw + thisTickSum.Raw, outstanding.Raw);
        }

        /// <summary>KI-1101（REV-032中2是正）: 遅延を手書きOrderTickではなく実際に
        /// `MinorEventEffects.DelayPlayerCapexInMarket`規則をRespondToMinorEvent経由で駆動する
        /// （手書き版を置き換え）。T1（コマンド適用）がT2（capex支払）より前段であることが
        /// 二重支払いを防いでいる——段の順序が崩れると同じk=0分割額が原発注ティックと繰延後
        /// ティックの両方で支払われ、150%が出る。</summary>
        [Fact]
        public void CapexOutstanding_DelayedByMinorEventRule_NoDoublePayment()
        {
            WorldState s = WorldState.CreateMinimal(masterSeed: 1);
            const long amount = 1_000_000L;
            var order = new CapexOrder
            {
                Company = PlayerCo, Market = new EntityId(1), Gen = 1,
                Amount = new Money(amount), OrderTick = s.Tick,
            };
            s.CapexOrders.Add(order);

            EntityId eventId = EntityIdAllocator.Next(ref s.NextEntityId);
            s.MinorEventLog.Add(new MinorEvent
            {
                Id = eventId, Kind = MinorEventKind.Complaint, Variant = 3,
                Target = new EntityId(1), RaisedTick = s.Tick, Resolved = false, Choice = -1,
            });

            int idx = WorldState.IdxCA(PlayerCo.Value - 1, AccountInfo.Index(Account.A03_EquipmentCost));
            long equip0 = s.Accounts[idx].Raw;

            var cmds = new ICommand[] { new RespondToMinorEvent(PlayerCo, eventId, 1) };
            TickResult r0 = Tick.Run(s, cmds);
            Assert.Empty(r0.Rejected);
            WorldState s1 = r0.Next;

            CapexOrder shifted = s1.CapexOrders.Find(o => o.Company == PlayerCo && o.Market.Value == 1);
            Assert.Equal(order.OrderTick.Value + 1, shifted.OrderTick.Value);

            WorldState cur = s1;
            for (int i = 0; i < 3; i++)
            {
                cur = Tick.Run(cur, Array.Empty<ICommand>()).Next;
                long paidSoFar = cur.Accounts[idx].Raw - equip0;
                long outstanding = Tick.CapexOutstanding(cur, PlayerCo).Raw;
                Assert.Equal(amount, paidSoFar + outstanding);
                Assert.True(paidSoFar <= amount, "支払済みが発注額を超えてはならない（二重支払い検出）");
            }
        }

        /// <summary>KI-1040（REV-029軽微3）: 現金が実際に動いたことを固定する——`A03_EquipmentCost`
        /// の累計増分（＝支払済み額）と`CapexOutstanding`の和が常に発注額に一致する。支払段
        /// （`Tick.T2_CapexPayment`）が無効化されると累計増分が0のまま止まり、この等式が
        /// 2ティック目以降で崩れて検出できる（`CapexOutstanding`だけの系列テストは式の再現に
        /// すぎず、台帳への実際の記帳を確認しない——REV-029の指摘）。</summary>
        [Fact]
        public void CapexOutstanding_PaidSoFar_PlusOutstanding_EqualsAmount_AcrossRealTicks()
        {
            WorldState s = WorldState.CreateMinimal(masterSeed: 1);
            const long amount = 1_000_000L;
            s.CapexOrders.Add(new CapexOrder
            {
                Company = PlayerCo, Market = new EntityId(1), Gen = 1,
                Amount = new Money(amount), OrderTick = s.Tick,
            });

            int idx = WorldState.IdxCA(PlayerCo.Value - 1, AccountInfo.Index(Account.A03_EquipmentCost));
            long equip0 = s.Accounts[idx].Raw;

            WorldState cur = s;
            for (int i = 0; i < 3; i++)
            {
                cur = Tick.Run(cur, Array.Empty<ICommand>()).Next;
                long paidSoFar = cur.Accounts[idx].Raw - equip0;
                long outstanding = Tick.CapexOutstanding(cur, PlayerCo).Raw;
                Assert.Equal(amount, paidSoFar + outstanding);
                Assert.True(paidSoFar > 0, "テスト前提: 現金が実際に動いている（累計増分>0）");
            }
            Assert.Equal(amount, cur.Accounts[idx].Raw - equip0);   // 全額支払済み
        }
    }
}
