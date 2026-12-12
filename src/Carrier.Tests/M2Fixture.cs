using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Verification;

namespace Carrier.Tests
{
    [Xunit.CollectionDefinition("M2")]
    public sealed class M2Collection { }

    /// <summary>
    /// M2 の検証用の世界。**42 §2.7 の初期 B/S の規模感（`D + E = IC + 現金`）に合わせた
    /// 貸借の釣り合う状態**を作る。較正の適合判定（ROIC 帯 8〜15%）は V7-a（M6）の対象であり、
    /// 本 fixture は**恒等式と経路閉包を検査できる規模**であることだけを保証する。
    /// </summary>
    public static class M2Fixture
    {
        /// <summary>プレイヤーの加入者数（31 §7.3 が序列の検証に用いる「5 百万人時点」）。</summary>
        public const long PlayerSubscribers = 5_000_000;
        public const long AiSubscribers = 1_000_000;

        /// <summary>
        /// **免許簿価比率 `ψ = k_lic/k_r`（全国キャリア期の典型 **0.24**）**。
        /// **`docs/core/balance-sheet.md` §1 **行 35a**・区分［測定で確定］**（レンジ 0.18〜0.30）。
        /// `k_r` は `docs/core/balance-sheet.md` v1.2.7 で「**設備＋周波数免許**」の投下資本全体の比へ再定義された ∴
        /// **設備だけを積むときは `(1 − ψ)` を掛ける。**
        /// </summary>
        public const long PsiLicensePct = 24;

        public static WorldState Create(long masterSeed)
        {
            var s = new WorldState
            {
                MasterSeed = masterSeed,
                Tick = new TickIndex(0),
                Phase = new Phase(0),
                Difficulty = Difficulty.Standard,
                Regime = Regime.IND,          // 基準レジーム（t_corp = 26%。PL-1a）
                Stage = Stage.Growth,
                NextEntityId = 1,
                CurrentGen = 2,
            };

            for (int c = 0; c < Dim.Companies; c++)
            {
                s.CompaniesArr[c] = new Company
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Kind = c == 0 ? CompanyKind.Player : CompanyKind.Ai,
                    Listed = c < 4,
                    Active = true,
                    EntryTick = new TickIndex(0),
                };
                s.S[c] = 1_000_000;
                s.FriendlyShares[c] = 400_000;
                s.PHat[c] = new Money(10_648);          // 42 §2.3 P_IPO
                s.AdBudget[c] = new Money(BusinessEconomy.AdBudgetDefaultBps);
                s.PayoutRatio[c] = Fx.Zero;
            }

            NewGameWorld.InitGenerations(s, masterSeed);

            // 加入者 126 セル。料金は基準 ARPU（42 §1.3 #34）。
            for (int c = 0; c < Dim.Companies; c++)
            {
                long total = c == 0 ? PlayerSubscribers : AiSubscribers;
                long per = total / (Dim.Markets * Dim.Segments);
                long remainder = total - per * (Dim.Markets * Dim.Segments);
                for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    int k = WorldState.IdxCMS(c, m, seg);
                    s.SubN[k] = per + (m == 0 && seg == 0 ? remainder : 0);
                    s.P[k] = new Money(EconParams.ArpuBase);
                }
            }

            NewGameWorld.InitDemand(s);

            long cellsTotal = 0;
            for (int m = 0; m < Dim.Markets; m++) cellsTotal += NetworkPhysics.RequiredCells(m);
            for (int c = 0; c < Dim.Companies; c++)
            {
                long subs = c == 0 ? PlayerSubscribers : AiSubscribers;
                long annualRevenue = subs * EconParams.ArpuBase * EconParams.TicksPerYear;
                long ic = annualRevenue * 178 / 100;                 // k_r ≈ 1.78（42 §1.3 #35）
                long equipIc = ic * (100 - PsiLicensePct) / 100;     // (1 − ψ)·k_r ＝ 設備ぶん
                long placed = 0;
                for (int m = 0; m < Dim.Markets; m++)
                {
                    long share = equipIc / cellsTotal * NetworkPhysics.RequiredCells(m);
                    if (m == Dim.Markets - 1) share = equipIc - placed;   // 端数は最終マーケットへ
                    placed += share;
                    long perCell = share / Dim.Gens;
                    for (int g = 0; g < Dim.Gens; g++)
                    {
                        int k = WorldState.IdxCMG(c, m, g);
                        long v = g == Dim.Gens - 1 ? share - perCell * (Dim.Gens - 1) : perCell;
                        s.EquipCost[k] = new Money(v);
                        s.Equip[k] = new Money(v);
                        s.Stations[k] = new Money(v);   // 局の物量（r6）
                        s.EquipAge[k] = Fx.Zero;
                    }
                }
            }

            NetworkPhysics.RefreshCoverage(s);

            // 免許 6 枚（帯域単位・全国 1 枚。裁定 1）。年次免許料 S6 を発火させる。
            for (int i = 0; i < 6; i++)
                s.Licenses.Add(new License
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Holder = new EntityId(i + 1),
                    Status = LicenseStatus.Active,
                    Band = i % Dim.Bands,
                    Gen = 2,
                    Expiry = new TickIndex(160),
                    Tier = 1,
                    Milestones = new Milestone[3],
                    VPubFrozen = new Money(1_000_000_000),
                    GrantedTick = new TickIndex(0),
                });

            // 貸借を釣り合わせる（I-1 が t = 0 から成立するように）。借方正: 資産 ＋／負債・純資産 −。
            for (int c = 0; c < Dim.Companies; c++)
            {
                Money equipCost = Money.Zero;
                for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Gens; g++)
                    equipCost += s.EquipCost[WorldState.IdxCMG(c, m, g)];

                // 現金は投下資本の 10%、有利子負債は 25%（e_min = 0.25 の内側）
                Money cash = new Money(equipCost.Raw / 10);
                Money debt = new Money(equipCost.Raw / 4);

                s.Cash[c] = cash;
                s.Debt[c] = debt;
                s.Undrawn[c] = new Money(equipCost.Raw / 10);   // > 0（T12 の飢餓判定に掛からない）
                s.RatingArr[c] = Rating.A;

                int iCash = AccountInfo.Index(Account.A01_Cash);
                int iEquip = AccountInfo.Index(Account.A03_EquipmentCost);
                int iDebt = AccountInfo.Index(Account.L01_InterestBearingDebt);
                int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);

                s.Accounts[WorldState.IdxCA(c, iCash)] = cash;
                s.Accounts[WorldState.IdxCA(c, iEquip)] = equipCost;
                s.Accounts[WorldState.IdxCA(c, iDebt)] = -debt;
                Money paid = cash + equipCost - debt;
                s.Accounts[WorldState.IdxCA(c, iPaid)] = -paid;
                s.EquityPaid[c] = paid;
                s.Retained[c] = Money.Zero;
            }

            s.Pool = new Money(334_651_000_000L);   // 42 §2.4 Pool_0 の下限相当
            for (int i = 0; i < Dim.Opinion; i++) s.Opinion[i] = new Fx(Fx.OneRaw / 2);
            s.WageIndex = Fx.One;
            s.C = Fx.Zero;
            s.CPrev = Fx.Zero;
            s.Pi = EconParams.BpsToFx(EconParams.PiTargetBps);
            s.Z = Fx.Zero;
            // 本番の始まりと同じく設備の償却予定を配る（配らないと残り÷40 の定率で減り続け、無為の会社が網と現金を長く保った・answer-ipo の I3）
            DepreciationSchedule.SeedFromAccounts(s);
            return s;
        }

        /// <summary>1 ティック進めて、確定直後（T18 の時点）の検証結果と ctx を返す。</summary>
        public static (WorldState Next, VerifyResult Verify, TickCtx Ctx) Step(
            WorldState s, params ICommand[] commands)
        {
            VerifyResult? captured = null;
            var ctx = new TickCtx
            {
                S = s.Clone(),
                Buf = new LedgerBuffer(),
                Ev = new EventBuffer(),
                Commands = commands ?? Array.Empty<ICommand>(),
                VerificationHook = c => captured = Verify.Run(c),
            };
            Tick.RunOn(ctx);
            return (ctx.S, captured!, ctx);
        }

        /// <summary>当ティックに現れた FsCode の集合（添字順の bool 配列。列挙型の反復を使わない）。</summary>
        public static void CollectPaths(WorldState s, bool[] seen)
        {
            for (int i = 0; i < s.FsLedgerTick.Count; i++)
            {
                JournalEntry e = s.FsLedgerTick[i];
                if (e.Fs is null) continue;
                seen[CashPaths.Index(e.Fs.Value)] = true;
            }
        }
    }
}
