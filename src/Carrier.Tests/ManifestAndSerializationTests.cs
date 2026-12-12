using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Carrier.Core.Model;
using Carrier.Core.Rng;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// C1 フィールド ID マニフェスト照合（40-01 §8・41 §10 #9）。
    /// 生成器が出力する gamestate-manifest.tsv と登録済み *.expected.tsv の厳密一致。
    /// </summary>
    public class ManifestTests
    {
        /// <summary>[Field] 属性から マニフェストを生成する（ソースジェネレータの代替。§13 に差異を記録）。</summary>
        public static List<(int Id, string Owner, string Field, string Type, string DocName)> BuildManifest()
        {
            var rows = new List<(int, string, string, string, string)>();
            foreach (FieldInfo f in typeof(WorldState).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var attr = f.GetCustomAttribute<FieldAttribute>();
                if (attr is null) continue;
                rows.Add((attr.Id, nameof(WorldState), f.Name, f.FieldType.Name, attr.DocName));
            }
            // 保存の欄だけを WorldState に置き、持ち主は別の状態にある物（#137 series_keys）はプロパティで宣言する
            foreach (PropertyInfo p in typeof(WorldState).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var attr = p.GetCustomAttribute<FieldAttribute>();
                if (attr is null) continue;
                rows.Add((attr.Id, nameof(WorldState), p.Name, p.PropertyType.Name, attr.DocName));
            }
            rows.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            return rows;
        }

        public static string ToTsv(List<(int Id, string Owner, string Field, string Type, string DocName)> rows)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("FieldId\tOwnerType\tFieldName\tTypeName\tDocRef\n");
            foreach (var r in rows)
                sb.Append(r.Id).Append('\t').Append(r.Owner).Append('\t').Append(r.Field)
                  .Append('\t').Append(r.Type).Append('\t').Append(r.DocName).Append('\n');
            return sb.ToString();
        }

        [Fact]
        public void C1_TopLevelFieldCount()
        {
            var rows = BuildManifest();
            Assert.Equal(151, rows.Count);
            Assert.Equal(1, rows.First().Id);
            Assert.Equal(153, rows.Last().Id);
            Assert.Equal(rows.Last().Id - 2, rows.Count);   // 欠番は #89 と、WorldState に欄を持たない #147 misconduct_hands
        }

        [Fact]
        public void D2_21_ExistingFields_1To101_AreUnchanged()
        {
            string[] frozen =
            {
                "1:MasterSeed", "2:Tick", "3:Phase", "4:Difficulty", "5:NextEntityId",
                "6:IntegrityCompromised", "7:CampaignAchievedTick", "8:C", "9:Pi", "10:Z",
                "11:CPrev", "12:N", "13:SubN", "14:P", "15:ChurnAcc", "16:AdBudget",
                "17:Equip", "18:EquipCost", "19:EquipAge", "20:Cov", "21:Cap", "22:CurrentGen",
                "23:GenAnnTick", "24:GenSwTick", "25:GenPerf", "26:GenCapex", "27:Accounts",
                "28:Cash", "29:FsLedgerTick", "30:PlAcc", "31:CfAcc", "32:Retained",
                "33:EquityPaid", "34:Debt", "35:DebtSchedule", "36:Undrawn", "37:RatingArr",
                "38:EbitMa4", "39:DividendStreak", "40:PayoutRatio", "41:Bonds", "42:S",
                "43:FriendlyShares", "44:Hold", "45:CumAbsorb", "46:PHat", "47:PriceHistPrice",
                "48:Pool", "49:TradeLog", "50:AuthRemaining", "51:AuthExpiry", "52:AuthPendingTick",
                "53:BuybackRecent", "54:PendingDisposal", "55:DisposalDeadline", "56:ListedSince",
                "57:Regime", "58:RegimeTransitionProgress", "59:Opinion", "60:Scandal",
                "61:ElectionIndex", "62:AuctionIndex", "63:RulingIndex", "64:RulingActive",
                "65:MergerIndex", "66:MergerPending", "67:LobbyIndex", "68:LobbyCampaigns",
                "69:Licenses", "70:SetasideTriggerActive", "71:EntrantsUsed", "72:WageIndex",
                "73:ComplianceFlagUntil", "74:BlackoutSet", "75:ActiveLots", "76:BidBondLocked",
                "77:Bids", "78:BidCap", "79:DelegationOn", "80:DelegationParam", "81:LessonRead",
                "82:Stage", "83:Achievements", "84:ScoreAcc", "85:Hist", "86:HistHead",
                "87:MinorEventLog", "88:CapexOrders", "90:EverPositiveOcf", "91:DelegationLog",
                "92:CumOcf", "93:EverPositiveEbit", "94:CumEbit", "95:CarriedLots",
                "96:UsoBreachSince", "97:AccessActive", "98:NegStreak", "99:DeferredEvents",
                "100:ExtraordinaryPending", "101:CompaniesArr",
                "102:GdpiPpm", "103:PoolHist", "104:IpoApplyTick", "105:IpoShares",
                "106:AdStock", "107:IndustryCapexHist", "108:TargetGenMix", "109:CreditStreak",
                "110:AuctionLossRecovery", "111:NationalShareStreak", "112:RoicPostAchieveBps",
                "113:GenMixWindowAchieved", "114:RegimeExperienced", "115:StrikePending",
                "116:FamilyPresentedRecent", "117:PayoutRatioHist", "118:InterestMa4",
                "119:InitialCreditRemaining", "120:ApplicantFlowHist",
            };
            var actual = BuildManifest().Where(r => r.Id <= 120)
                                        .Select(r => r.Id + ":" + r.Field).ToArray();
            Assert.Equal(frozen, actual);

            // 直列化の並び（SER-2: ID 昇順）でも同一であること
            var handled = Serializer.HandledFields.Where(f => f.Id <= 120)
                                                  .Select(f => f.Id.ToString()).ToArray();
            Assert.Equal(frozen.Select(f => f.Split(':')[0]).ToArray(), handled);
        }

        /// <summary>SER-5: #89 は永久欠番。再利用しない。</summary>
        [Fact]
        public void SER5_Field89_IsPermanentlyVacant()
        {
            var rows = BuildManifest();
            Assert.DoesNotContain(rows, r => r.Id == 89);
        }

        [Fact]
        public void C1_FieldIds_AreUniqueAndComplete()
        {
            var rows = BuildManifest();
            var ids = rows.Select(r => r.Id).ToArray();
            Assert.Equal(ids.Length, ids.Distinct().Count());
            var missing = Enumerable.Range(1, ids.Max()).Except(ids).ToArray();
            // 147 misconduct_hands は WorldState の欄を持たず Misconduct の中を書く（Serializer の MisconductHandsField）
            Assert.Equal(new[] { 89, 147 }, missing);
        }

        /// <summary>
        /// SER-3 の CI 強制: 直列化器が全 [Field] を処理していること。
        /// 正本はコンパイルエラー（ソースジェネレータ）であり、本テストはその CI 等価物である（§13 参照）。
        /// </summary>
        [Fact]
        public void SER3_Serializer_HandlesEveryDeclaredField()
        {
            var declared = BuildManifest().Select(r => r.Id).ToHashSet();
            // **暫定 ID（旧 1000 = companies）を除外する迂回は撤去した** ——
            // 41 v1.1.14 が #101 を採番したため、全 [Field] が正規の目録に載る。
            var handled = Serializer.HandledFieldIds.ToHashSet();
            var unhandled = declared.Except(handled).OrderBy(x => x).ToArray();
            Assert.True(unhandled.Length == 0,
                "直列化されていない [Field]: " + string.Join(", ", unhandled));
            var extra = handled.Except(declared).Except(new[] { 147 }).OrderBy(x => x).ToArray();   // 147 misconduct_hands は Misconduct の中を書く（WorldState の欄なし）
            Assert.True(extra.Length == 0,
                "目録に無いフィールドを直列化している: " + string.Join(", ", extra));
        }

        /// <summary>マニフェストの生成が決定的であること（CI 照合の前提）。</summary>
        [Fact]
        public void C1_ManifestGeneration_IsDeterministic()
        {
            Assert.Equal(ToTsv(BuildManifest()), ToTsv(BuildManifest()));
        }

        [Fact]
        public void EntityTypes_Are14_With84Fields()
        {
            var types = new (Type T, int Expected)[]
            {
                (typeof(Company), 6), (typeof(License), 18), (typeof(Milestone), 3),
                (typeof(Lot), 8), (typeof(RulingCase), 6), (typeof(MergerCase), 10),
                (typeof(LobbyCampaign), 9), (typeof(MinorEvent), 7), (typeof(CapexOrder), 5),
                (typeof(DelegationExec), 4), (typeof(BondLot), 3), (typeof(TradeRecord), 5),
                (typeof(Carrier.Core.Ledger.JournalEntry), 4), (typeof(ScoreAcc), 5),
                (typeof(AuctionLossRecovery), 2), (typeof(LogEntry), 5),
            };
            Assert.Equal(16, types.Length);
            int total = 0;
            foreach (var (t, expected) in types)
            {
                int n = t.IsValueType && t.GetFields(BindingFlags.Public | BindingFlags.Instance).Length > 0
                    ? t.GetFields(BindingFlags.Public | BindingFlags.Instance).Length
                    : t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Length;
                Assert.True(n == expected, $"{t.Name}: 期待 {expected} フィールド、実際 {n}");
                total += n;
            }
            Assert.Equal(100, total);   // License に BookCost・BookAmort（セーブ版 26）
        }

        /// <summary>勘定科目 43 件（42 §7）。</summary>
        [Fact]
        public void ChartOfAccounts_Is43()
        {
            Assert.Equal(43, Carrier.Core.Ledger.AccountInfo.All.Length);
            Assert.Equal(43, Carrier.Core.Ledger.AccountInfo.All.Distinct().Count());
            Assert.Equal(43, Dim.Accounts);
        }

        /// <summary>FaucetSinkId は 18 経路 ＋ XFER ＝ 19 値。</summary>
        [Fact]
        public void FaucetSink_Is19Values()
            => Assert.Equal(19, Enum.GetValues(typeof(Carrier.Core.Ledger.FsCode)).Length);

        [Fact]
        public void DM20_Companies_AreSerializedInSlotOrder_NotSortedByEntityId()
        {
            var s = WorldState.CreateMinimal(1);
            // わざと EntityId が降順になるようスロットを組み、各スロットの cash を Id と結びつける
            for (int c = 0; c < Dim.Companies; c++)
            {
                Company co = s.CompaniesArr[c];
                co.Id = new EntityId(Dim.Companies - c);   // 7, 6, 5, ... 1（昇順ではない）
                s.CompaniesArr[c] = co;
                s.Cash[c] = new Money(1000 + c);
            }

            byte[] bytes = Serializer.ToCanonicalBytes(s);
            WorldState back = Serializer.FromCanonicalBytes(bytes);

            for (int c = 0; c < Dim.Companies; c++)
            {
                // スロット c の会社 ID が保たれている（並べ替えられていない）
                Assert.Equal(Dim.Companies - c, back.CompaniesArr[c].Id.Value);
                // スロット c の会計状態と会社属性が同じ添字で対応し続けている
                Assert.Equal(1000 + c, back.Cash[c].Raw);
            }
        }
    }

    /// <summary>C6 セーブ往復一致（NFR-014・41 §6.4）。P-6 の単体テスト側。</summary>
    public class SerializationTests
    {
        [Fact]
        public void SER2_SameState_ProducesSameBytes()
        {
            WorldState a = Harness_WorldInitProxy.Create(7);
            WorldState b = Harness_WorldInitProxy.Create(7);
            Assert.Equal(Serializer.ToCanonicalBytes(a), Serializer.ToCanonicalBytes(b));
        }

        [Fact]
        public void RoundTrip_IsByteIdentical()
        {
            WorldState s = Harness_WorldInitProxy.Create(11);
            byte[] canonical = Serializer.ToCanonicalBytes(s);
            WorldState back = Serializer.FromCanonicalBytes(canonical);
            Assert.Equal(canonical, Serializer.ToCanonicalBytes(back));
        }

        [Fact]
        public void SaveFile_DetectsSingleByteTamper()
        {
            WorldState s = Harness_WorldInitProxy.Create(13);
            byte[] file = SaveFile.Encode(s);
            Assert.True(SaveFile.Decode(file).ChecksumOk);
            for (int pos = 0; pos < file.Length; pos += Math.Max(1, file.Length / 50))
            {
                byte[] t = (byte[])file.Clone();
                t[pos] ^= 0x01;
                Assert.False(SaveFile.Decode(t).ChecksumOk, $"位置 {pos} の改変が検知されない");
            }
        }

        /// <summary>ヘッダとペイロードの不一致時は厳しい側（フラグ立ち）を採る（40-01 §6）。</summary>
        [Fact]
        public void IntegrityFlag_TakesStricterSide()
        {
            WorldState s = Harness_WorldInitProxy.Create(17);
            s.IntegrityCompromised = true;
            byte[] file = SaveFile.Encode(s);
            SaveFile.DecodeResult d = SaveFile.Decode(file);
            Assert.True(d.State!.IntegrityCompromised);
        }
    }

    /// <summary>RNG の契約検査（contracts/rng-keys §3）。</summary>
    public class RngTests
    {
        /// <summary>検査 1: 同じ鍵から常に同じ値が出る。</summary>
        [Fact]
        public void SameKey_SameValue()
        {
            for (int i = 0; i < 100; i++)
                Assert.Equal(Rng.Draw(42, StreamId.Macro, i, 0, 0, 0, 0),
                             Rng.Draw(42, StreamId.Macro, i, 0, 0, 0, 0));
        }

        /// <summary>検査 2: 14 ストリームの鍵空間が互いに交わらない。</summary>
        [Fact]
        public void Streams_DoNotCollide()
        {
            var seen = new Dictionary<ulong, string>();
            var streams = (StreamId[])Enum.GetValues(typeof(StreamId));
            Assert.Equal(14, streams.Length);
            foreach (StreamId st in streams)
                for (int k = 0; k < 500; k++)
                {
                    ulong v = Rng.Draw(99, st, k, 0, 0, 0, 0);
                    Assert.False(seen.ContainsKey(v), $"衝突: {st}/{k} と {seen.GetValueOrDefault(v)}");
                    seen[v] = $"{st}/{k}";
                }
        }

        /// <summary>Lobby／Expose の 3 種の事案 ID が同一クラス内で衝突しない（key0 の種別コード）。</summary>
        [Fact]
        public void LobbyExpose_NamespaceSeparation()
        {
            var seen = new HashSet<ulong>();
            for (int kind = 1; kind <= 3; kind++)
                for (int key = 0; key < 200; key++)
                    Assert.True(seen.Add(Rng.Draw(5, StreamId.Lobby, kind, key, 0, 0, 0)));
        }

        /// <summary>
        /// 検査 3: 偵察ロード耐性 —— 取り下げ・再申請を 20 ティック以内に繰り返しても
        /// 同じ u_merger を引く（PL-12 のシード束縛）。
        /// </summary>
        [Fact]
        public void MergerReview_ResistsReRoll_WithinEpoch()
        {
            const int TEpoch = 20;
            long target = 3;
            ulong first = Rng.Draw(1234, StreamId.MergerReview, target, 4 / TEpoch, 0, 0, 0);
            for (int applyTick = 0; applyTick < TEpoch; applyTick++)
                Assert.Equal(first, Rng.Draw(1234, StreamId.MergerReview, target, applyTick / TEpoch, 0, 0, 0));
            // エポックが変われば別の値（20 ティック待てば変わる）
            Assert.NotEqual(first, Rng.Draw(1234, StreamId.MergerReview, target, 20 / TEpoch, 0, 0, 0));
        }

        /// <summary>DrawBelow の drawIndex は棄却の試行回数（位置由来）であり呼び出し順序に依存しない。</summary>
        [Fact]
        public void DrawBelow_IsOrderIndependent()
        {
            long a = Rng.DrawBelow(7, StreamId.Demand, 1, 2, 3, 0, 100);
            for (int i = 0; i < 10; i++) Rng.DrawBelow(7, StreamId.Macro, 99, 0, 0, 0, 100);  // 余分な消費
            long b = Rng.DrawBelow(7, StreamId.Demand, 1, 2, 3, 0, 100);
            Assert.Equal(a, b);
            Assert.InRange(a, 0, 99);
        }
    }

    /// <summary>Carrier.Harness の WorldInit と同等の初期状態を作る（テスト側の複製を避けるための最小版）。</summary>
    internal static class Harness_WorldInitProxy
    {
        public static WorldState Create(long seed)
        {
            var s = new WorldState { MasterSeed = seed, NextEntityId = 1 };
            for (int c = 0; c < Dim.Companies; c++)
                s.CompaniesArr[c] = new Company
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Kind = c == 0 ? CompanyKind.Player : CompanyKind.Ai,
                    Listed = c < 4, Active = true, EntryTick = new TickIndex(0),
                };
            for (int i = 0; i < s.SubN.Length; i++) s.SubN[i] = 1000 + i;
            for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(1_000_000 + c);
            s.Pool = new Money(2_000_000);
            s.Licenses.Add(new License { Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Holder = new EntityId(1), Status = LicenseStatus.Active, Milestones = new Milestone[2] });
            return s;
        }
    }
}
