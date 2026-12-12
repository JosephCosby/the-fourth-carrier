using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.Rng;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    public class ProposalGeneratorDistortionTests
    {
        [Fact]
        public void ProposalGenerator_FixedDraws_ProduceDistortedBundlesForEveryKind()
        {
            AssertDistortedBundle(ProposalKind.CoreRegionAcquisition, 30, proposal => proposal.Actions[0].Amount.Raw == 920);
            AssertDistortedBundle(ProposalKind.CongestionRelief, 30, proposal => proposal.Actions[0].Amount.Raw == 2500000); // 規模過大の設備は ×2.5（answer-v9 の L2）
            AssertDistortedBundle(ProposalKind.CongestionRelief, 30, proposal => proposal.Actions[1].RateBp == 3000); // 広告を減らす案（6000→3000）は規模過大でも変えない（増やす案だけ増分を 50bp に）
            AssertDistortedBundle(ProposalKind.LiquidityDefense, 30, proposal => proposal.Actions.Count == 1 && proposal.Actions[0].CommandId == 8);
        }

        [Fact]
        public void ProposalGenerator_OversizeMakesCoreRegionPriceWorse()
        {
            WorldState state = CreateState(ProposalKind.CoreRegionAcquisition, FindSeed(ProposalKind.CoreRegionAcquisition, 30));

            ProposalGenerator.Generate(state);

            ProposalState proposal = Assert.Single(state.Governance.Proposals);
            Assert.Equal(920, proposal.Actions[0].Amount.Raw); // シェア 0% の必要度 85 で値引き 8%
        }

        // 歪みの抽選率は人物の境界で 1200／2500／5000bp の段（PL 裁定 answer-v10 の M1・M2）。50% の条件が有能慎重より先。専門性・野心・方針圧では変わらない
        [Theory]
        [InlineData(39, 50, 50, 50, 5000)]
        [InlineData(40, 50, 50, 50, 2500)]
        [InlineData(69, 60, 50, 50, 2500)]
        [InlineData(70, 60, 50, 50, 1200)]
        [InlineData(70, 59, 50, 50, 2500)]
        [InlineData(70, 60, 69, 50, 1200)]
        [InlineData(70, 60, 70, 50, 5000)]
        [InlineData(70, 60, 50, 69, 1200)]
        [InlineData(70, 60, 50, 70, 5000)]
        [InlineData(20, 100, 0, 0, 5000)]
        public void DistortionRate_StepsAtPersonBoundaries(int analysis, int caution, int optimism, int loyalty, int rateBp)
        {
            var o = new OfficerState { Analysis = analysis, Caution = caution, Optimism = optimism, Loyalty = loyalty };
            Assert.Equal(rateBp, ProposalGenerator.DistortionRateBp(o));
            o.Ambition = 100; o.Execution = 0;
            Assert.Equal(rateBp, ProposalGenerator.DistortionRateBp(o));
        }

        [Fact]
        public void ProposalGenerator_InvalidDistortedBundle_RevertsToStandardBundle()
        {
            WorldState state = CreateState(ProposalKind.CongestionRelief, FindSeed(ProposalKind.CongestionRelief, 30));
            // 標準の増減 −3000 bp を 1.5 倍すると率が負になり、差し戻しの経路を通す。
            state.AdBudget[0] = new Money(4000);

            ProposalGenerator.Generate(state);

            ProposalState proposal = Assert.Single(state.Governance.Proposals);
            Assert.Equal(1000, proposal.Actions[1].RateBp);
        }

        [Fact]
        public void ProposalGenerator_DescriptionRebuildsFromSavedActionsAfterReload()
        {
            WorldState state = CreateState(ProposalKind.CoreRegionAcquisition, 97);
            ProposalGenerator.Generate(state);
            string before = RebuildReasonFromActions(Assert.Single(state.Governance.Proposals));

            SaveFile.DecodeResult decoded = SaveFile.Decode(SaveFile.Encode(state));
            string after = RebuildReasonFromActions(Assert.Single(decoded.State.Governance.Proposals));

            Assert.Equal(before, after);
        }

        [Fact]
        public void ProposalGenerator_SameSeedAndState_ProducesSameDistortedBundle()
        {
            WorldState left = CreateState(ProposalKind.CoreRegionAcquisition, 97);
            WorldState right = CreateState(ProposalKind.CoreRegionAcquisition, 97);

            ProposalGenerator.Generate(left);
            ProposalGenerator.Generate(right);

            Assert.Equal(Serializer.ToCanonicalBytes(left), Serializer.ToCanonicalBytes(right));
        }

        [Fact]
        public void ProposalGenerator_UsesOnlyGovernanceStreamInSource()
        {
            string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Carrier.Core", "Governance", "ProposalGenerator.cs"));
            string code = CodeOnly(File.ReadAllText(path));
            MatchCollection streams = Regex.Matches(code, @"StreamId\.\w+");

            Assert.Single(streams);
            Assert.Equal("StreamId.Governance", streams[0].Value);
        }

        // 組合せ不良（種類 draw 60）の資金繰り防衛は、国債を売らず不足の全額を借入 1 行にする（ringi-spec の歪みの表・タスク 20261116-06849b1e）
        [Theory]
        [InlineData(1L)]
        [InlineData(1_000_000_000_000L)]
        public void BadMix_LiquidityDefense_BorrowsTheWholeShortfallWithoutSellingBonds(long bondFace)
        {
            WorldState state = CreateState(ProposalKind.LiquidityDefense, 97);
            state.Bonds[0].Add(new BondLot { Face = new Money(bondFace), IssueTick = state.Tick, Accrued = Money.Zero });
            state.MasterSeed = FindSeed(ProposalKind.LiquidityDefense, 60);
            ScoredDraft d = Assert.Single(ProposalGenerator.Drafts(state, null), x => x.Proposal.Kind == ProposalKind.LiquidityDefense);
            Assert.Equal(3, d.DistortionKind);
            Assert.NotNull(d.Standard);
            Assert.Contains(d.Standard!.Actions, a => a.CommandId == GovernanceConstants.CommandIdTradeGovBond);
            long total = 0;
            foreach (ProposalAction a in d.Standard.Actions) total += a.Amount.Raw;

            ProposalAction only = Assert.Single(d.Proposal.Actions);
            Assert.Equal(8, only.CommandId);
            Assert.Equal(total, only.Amount.Raw);
        }

        private static void AssertDistortedBundle(ProposalKind kind, int expectedRemainder, Func<ProposalState, bool> isDistorted)
        {
            WorldState state = CreateState(kind, 97);
            int seed = FindSeed(kind, expectedRemainder);
            state.MasterSeed = seed;
            Assert.Equal((ulong)expectedRemainder, Rng.Draw((ulong)seed, StreamId.Governance, 1, 1, (int)kind, 1, 0) % 100UL);

            ProposalGenerator.Generate(state);

            Assert.True(isDistorted(Assert.Single(state.Governance.Proposals)));
        }

        private static int FindSeed(ProposalKind kind, int remainder)
        {
            for (int seed = 0; ; seed++)
            {
                ulong draw = Rng.Draw((ulong)seed, StreamId.Governance, 1, 1, (int)kind, 1, 0);
                if (draw % 100UL == (ulong)remainder && draw / 100UL % 10000UL < 5000UL)
                {
                    return seed;
                }
            }
        }

        private static WorldState CreateState(ProposalKind kind, int seed)
        {
            WorldState state = WorldState.CreateMinimal(seed);
            state.GovernanceMode = GovernanceMode.Ringi;
            state.Tick = new TickIndex(1);
            state.Governance = new GovernanceState
            {
                GeneratedThroughTick = new TickIndex(0),
                NextProposalId = 1,
                NextProposalSeriesId = 1,
                RuleVersion = 1,
            };
            state.N[0] = 1000;
            state.P[0] = new Money(1000);
            state.AdBudget[0] = new Money(kind == ProposalKind.CongestionRelief ? 6000 : 300);
            AddDepartment(state, kind);
            AddSerializationDepartments(state, kind);
            return state;
        }

        private static void AddDepartment(WorldState state, ProposalKind kind)
        {
            DepartmentKind departmentKind = kind == ProposalKind.CoreRegionAcquisition ? DepartmentKind.SalesPlanning : kind == ProposalKind.CongestionRelief ? DepartmentKind.Network : DepartmentKind.Finance;
            state.Governance.Departments.Add(new DepartmentState
            {
                Id = 1,
                Kind = departmentKind,
                LeaderOfficerId = 1,
                EmployeeCount = 20 * 1000 / ProposalGenerator.DraftPermille(departmentKind),
                Morale = 50,
                BudgetGuide = new Money(1000000),
            });
            state.Governance.Officers.Add(new OfficerState
            {
                Id = 1,
                DepartmentId = 1,
                Analysis = 0,
                Execution = 50,
                SalesExpertise = 0,
                NetworkExpertise = 0,
                FinanceExpertise = 0,
                Optimism = 100,
                Ambition = 100,
                Caution = 0,
            });
            if (kind == ProposalKind.CongestionRelief)
            {
                state.Governance.CustomerSignals.Add(new CustomerSignal { Kind = SignalKind.Congestion, IsKnown = true, RegionId = 0, Weakness = 100 });
            }
            else if (kind == ProposalKind.LiquidityDefense)
            {
                Company company = state.CompaniesArr[0];
                company.Active = true;
                state.CompaniesArr[0] = company;
                state.Cash[0] = new Money(0);
                state.Undrawn[0] = new Money(100000000);
                state.SubN[0] = 1000;
            }
        }

        private static void AddSerializationDepartments(WorldState state, ProposalKind existingKind)
        {
            DepartmentKind existingDepartment = existingKind == ProposalKind.CoreRegionAcquisition ? DepartmentKind.SalesPlanning : existingKind == ProposalKind.CongestionRelief ? DepartmentKind.Network : DepartmentKind.Finance;
            for (int i = 0; i <= (int)DepartmentKind.Secretariat; i++)
            {
                DepartmentKind kind = (DepartmentKind)i;
                if (kind == existingDepartment)
                {
                    continue;
                }

                int id = state.Governance.Departments.Count + 1;
                state.Governance.Departments.Add(new DepartmentState
                {
                    Id = id,
                    Kind = kind,
                    LeaderOfficerId = id,
                    EmployeeCount = 0,
                });
                state.Governance.Officers.Add(new OfficerState
                {
                    Id = id,
                    DepartmentId = id,
                });
            }
        }

        private static string CodeOnly(string text)
        {
            return Regex.Replace(Regex.Replace(text, @"//.*|/\*[\s\S]*?\*/", ""), "\"(?:\\.|[^\"])*\"", "");
        }

        private static string RebuildReasonFromActions(ProposalState proposal)
        {
            for (int i = 0; i < proposal.Actions.Count; i++)
            {
                if (proposal.Actions[i].CommandId == 4)
                {
                    return "全社広告予算 " + proposal.Actions[i].RateBp;
                }
            }

            return "";
        }
    }
}
