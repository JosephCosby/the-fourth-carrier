using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Projection
{
    public enum LeverKind
    {
        /// <summary>L1: 自社18セル（`Dim.Markets`×`Dim.Segments`）一律 ×1.1／×0.9。</summary>
        Price = 1,
        /// <summary>L2: 広告費率（`SetAdBudget`。上限 `GameConstants.AdBudgetMaxBps`）。</summary>
        AdBudget = 2,
        /// <summary>L3: 賃金指数（`SetWageIndex`／`#72 wage_index`）。</summary>
        WageIndex = 3,
        /// <summary>L4…: `cmds`（プレイヤーの待機コマンド列）内の1コマンドの金額。</summary>
        QueuedCommand = 4,
    }

    /// <summary>1本のレバー。安定な `Id`（表示順とは独立）を持つ。</summary>
    public readonly struct Lever
    {
        public readonly int Id;
        public readonly LeverKind Kind;
        /// <summary><see cref="LeverKind.QueuedCommand"/> のときの `cmds` 内添字。それ以外は -1。</summary>
        public readonly int QueueIndex;

        public Lever(int id, LeverKind kind, int queueIndex)
        {
            Id = id;
            Kind = kind;
            QueueIndex = queueIndex;
        }
    }

    /// <summary>1本のレバーの分析結果（±10%の帰結と基準からの差）。</summary>
    public readonly struct SensitivityResult
    {
        public readonly Lever Lever;
        public readonly Money Baseline;
        public readonly Money High;   // +10%
        public readonly Money Low;    // -10%
        public readonly Money AbsDelta;

        public SensitivityResult(Lever lever, Money baseline, Money high, Money low, Money absDelta)
        {
            Lever = lever;
            Baseline = baseline;
            High = high;
            Low = low;
            AbsDelta = absDelta;
        }
    }

    /// <summary>レバーの可動域（生の単位。Money は Raw、bp・株数はそのまま）。上限・下限が無ければ Has*=false。</summary>
    public readonly struct SensitivityBound
    {
        public readonly bool HasLower;
        public readonly long Lower;
        public readonly bool HasUpper;
        public readonly long Upper;

        public SensitivityBound(bool hasLower, long lower, bool hasUpper, long upper)
        {
            HasLower = hasLower;
            Lower = lower;
            HasUpper = hasUpper;
            Upper = upper;
        }

        public static readonly SensitivityBound Unbounded = new SensitivityBound(false, 0, false, 0);
    }

    /// <summary>
    /// **感応度分析（トルネード）の Core 計算。** `Projection.Project` をフォークして
    /// ±10% の帰結を比較する以外に実装しようがない（設計裁定§2「フォーク＋摂動＋差分として作る」）。
    ///
    /// ### 帰結指標（Stage 0 の選択）
    /// 初期の UI 案（brainstorm）は対象指標を「営業利益／ROIC／純増数／`B̄`」からプレイヤーが選ぶ
    /// 案を挙げるが、これは UI（第2段）の選択機構であって、いずれの正本にも Δ の対象を
    /// 固定する記述は無い。**本 Stage 0 は `Cash[player]`（投影ホライズン終端）を唯一の帰結指標に
    /// 固定する**——`ProjectionGateTests` ゲート6（忠実度）が検証する量と同一にすることで、
    /// 「投影が正しいこと」と「感応度が正しい投影の上に立っていること」を同じ土台で言えるようにする
    /// ため。指標選択の一般化は第2段の UI 発注に委ねる。
    ///
    /// ### コマンド分岐
    /// **`cmd.CommandId` の int switch＋明示キャストのみ**を用いる（設計裁定§2・罠節）——
    /// 型パターン `case TypeName`／`is TypeName` は使わず、`case &lt;int リテラル&gt;:` の形のみを使う。
    /// </summary>
    public static class Sensitivity
    {
        // L1〜L3（価格・広告費・賃金指数）に対応するコマンドは、その状態を直接動かす専用レバーが
        // 既にあるため、L4+ の「キュー内コマンドの金額」の掃引からは除外する（二重計上を避ける）。
        // SwitchGeneration は設計裁定が明示的に除外する（TargetGenMix の消費者が無く常に Δ=0 になる）。
        private const int CmdPlaceCapex = 1, CmdSellEquipment = 2, CmdSetPlanPrice = 3, CmdSetAdBudget = 4,
                           CmdSetWageIndex = 5, CmdDeclareDividend = 6, CmdSwitchGeneration = 7,
                           CmdDrawOrRepayLoan = 8, CmdIssueEquity = 9, CmdBuybackShares = 10,
                           CmdTradeAiShares = 11, CmdTradeGovBond = 12, CmdProposeAuthorizedCapital = 13,
                           CmdSetBidCap = 15, CmdSubmitBid = 16, CmdFileLobbyCampaign = 20, CmdExecuteIpo = 25;

        /// <summary>`s`・`cmds`・`horizon` からレバー一覧を作り、それぞれ ±10% の帰結を比較する。</summary>
        public static IReadOnlyList<SensitivityResult> Analyze(WorldState s, IReadOnlyList<ICommand> cmds, int horizon)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (cmds is null) throw new ArgumentNullException(nameof(cmds));

            Money baseline = Outcome(Projection.Project(s, cmds, horizon));

            IReadOnlyList<Lever> levers = BuildLevers(cmds);
            var results = new SensitivityResult[levers.Count];
            for (int i = 0; i < levers.Count; i++)
            {
                Lever lever = levers[i];
                IReadOnlyList<ICommand> up = Perturb(s, cmds, lever, 110, 100);
                IReadOnlyList<ICommand> down = Perturb(s, cmds, lever, 90, 100);
                Money high = Outcome(Projection.Project(s, up, horizon));
                Money low = Outcome(Projection.Project(s, down, horizon));
                Money dHigh = high - baseline;
                Money dLow = low - baseline;
                Money absDelta = Money.Max(Money.Abs(dHigh), Money.Abs(dLow));
                results[i] = new SensitivityResult(lever, baseline, high, low, absDelta);
            }

            // ── 並びは |Δ| 降順＋レバーIDのタイブレーク ─────────────────────────────
            // `List<T>.Sort`／`Array.Sort` は不安定（イントロソート）だが、比較子の第2キーに
            // 重複しないレバーIDを含めているため、比較子が「同値」を返す2要素は存在しない。
            // 不安定性が問題になるのは「同値」要素の入力順を保ちたい場合だけであり、
            // 本比較子は常に厳密な全順序を与えるので、安定でないソートでも結果は一意に決まる。
            Array.Sort(results, (a, b) =>
            {
                int byDelta = b.AbsDelta.CompareTo(a.AbsDelta);
                return byDelta != 0 ? byDelta : a.Lever.Id.CompareTo(b.Lever.Id);
            });
            return results;
        }

        /// <summary>レバー一覧（L1〜L3固定＋L4以降はキュー内の掃引可能なコマンド1つにつき1本）。</summary>
        public static IReadOnlyList<Lever> BuildLevers(IReadOnlyList<ICommand> cmds)
        {
            var levers = new List<Lever>(3 + cmds.Count)
            {
                new Lever(1, LeverKind.Price, -1),
                new Lever(2, LeverKind.AdBudget, -1),
                new Lever(3, LeverKind.WageIndex, -1),
            };
            int nextId = 4;
            for (int i = 0; i < cmds.Count; i++)
                if (TryScale(cmds[i], 100, 100, out _))
                    levers.Add(new Lever(nextId++, LeverKind.QueuedCommand, i));
            return levers;
        }

        /// <summary>レバーの可動域（設計裁定§2が名指しする5点のみ。他は発明せず Unbounded を返す）。</summary>
        public static SensitivityBound Bound(WorldState s, IReadOnlyList<ICommand> cmds, Lever lever)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            switch (lever.Kind)
            {
                case LeverKind.Price:
                {
                    // 18セル一律レバー1本につき上限は本来セルごとに異なりうる（`φ_price` は市場ごと・
                    // 規制対象セグメントのみに掛かる）。代表値として、規制対象セグメントを持つ市場の
                    // 中で最も厳しい（最小の）上限を返す——「これ以上は少なくとも1セルが必ず
                    // クランプ／拒否される」という保守的な目安。規制対象でないセグメントには
                    // 上限が無い（`PriceCapRules.IsPriceAllowed`）ため発明しない。
                    Law.LawParams p = Law.LawModule.ParamsFor(s.Difficulty);
                    long? min = null;
                    for (int m = 0; m < Dim.Markets; m++)
                    {
                        Money cap = Law.PriceCapRules.Cap(s, p, m);
                        if (cap.Raw == long.MaxValue) continue;   // LIB: 上限なし（`LawParams.NoPriceCap`）
                        if (min is null || cap.Raw < min.Value) min = cap.Raw;
                    }
                    return min.HasValue ? new SensitivityBound(true, 0, true, min.Value) : SensitivityBound.Unbounded;
                }
                case LeverKind.AdBudget:
                    return new SensitivityBound(true, 0, true, GameConstants.AdBudgetMaxBps);
                case LeverKind.WageIndex:
                    // r>0 のみが正本の確定制約（`ReasonCode.WageIndexOutOfRange`）。数値の天井は
                    // どの文書にも無いため発明しない（`docs/core/detailed-design/40-03` §6.4）。
                    return SensitivityBound.Unbounded;
                case LeverKind.QueuedCommand:
                default:
                    if (cmds is null) throw new ArgumentNullException(nameof(cmds));
                    return BoundForCommand(s, cmds[lever.QueueIndex]);
            }
        }

        private static SensitivityBound BoundForCommand(WorldState s, ICommand cmd)
        {
            switch (cmd.CommandId)
            {
                case CmdPlaceCapex:
                {
                    var c = (PlaceCapex)cmd;
                    return new SensitivityBound(true, 0, true, Tick.CapexCap(s, c.Company).Raw);
                }
                case CmdTradeGovBond:
                {
                    var c = (TradeGovBond)cmd;
                    int co = c.Company.Value - 1;
                    if (co < 0 || co >= Dim.Companies) return SensitivityBound.Unbounded;
                    return new SensitivityBound(true, 0, true, Economy.BusinessEconomy.GovBondBuyCap(s, co).Raw);
                }
                case CmdBuybackShares:
                {
                    var c = (BuybackShares)cmd;
                    int co = c.Company.Value - 1;
                    if (co < 0 || co >= Dim.Companies) return SensitivityBound.Unbounded;
                    long headroom = Market.CapitalActions.BuybackHeadroom(s, co, in Market.CapitalParams.Default);
                    return new SensitivityBound(true, 0, true, headroom);
                }
                default:
                    // 設計裁定§2が名指しするのは φ_price・AdBudgetMaxBps・Tick.CapexCap・
                    // GovBondBuyCap・自社株買い取得量上限の5点のみ。他のコマンドには
                    // 正本が定める単一の「可動域」が無いため発明せず Unbounded を返す。
                    return SensitivityBound.Unbounded;
            }
        }

        private static Money Outcome(ProjectionResult r)
        {
            WorldState final = r.States[r.States.Count - 1];
            int player = Market.IpoWiring.PlayerSlotOf(final);
            return player >= 0 ? final.Cash[player] : Money.Zero;
        }

        private static IReadOnlyList<ICommand> Perturb(
            WorldState s, IReadOnlyList<ICommand> cmds, Lever lever, long num, long den)
        {
            int player = Market.IpoWiring.PlayerSlotOf(s);
            EntityId playerId = s.CompaniesArr[player].Id;

            switch (lever.Kind)
            {
                case LeverKind.Price:
                {
                    var result = new List<ICommand>(cmds.Count + Dim.Markets * Dim.Segments);
                    result.AddRange(cmds);
                    for (int m = 0; m < Dim.Markets; m++)
                    for (int seg = 0; seg < Dim.Segments; seg++)
                    {
                        Money baseline = PostQueuePrice(s, cmds, playerId, player, m, seg);
                        result.Add(new SetPlanPrice(playerId, m, seg, Round.Floor(baseline, num, den)));
                    }
                    return result;
                }
                case LeverKind.AdBudget:
                {
                    var result = new List<ICommand>(cmds.Count + 1);
                    result.AddRange(cmds);
                    long baseline = PostQueueAdBudgetBps(s, cmds, playerId, player);
                    result.Add(new SetAdBudget(playerId, ScaleLongFloor(baseline, num, den)));
                    return result;
                }
                case LeverKind.WageIndex:
                {
                    var result = new List<ICommand>(cmds.Count + 1);
                    result.AddRange(cmds);
                    long baseline = PostQueueWageIndexRaw(s, cmds, playerId);
                    result.Add(new SetWageIndex(playerId, new Fx(ScaleLongFloor(baseline, num, den))));
                    return result;
                }
                case LeverKind.QueuedCommand:
                default:
                {
                    var result = new List<ICommand>(cmds);
                    if (TryScale(result[lever.QueueIndex], num, den, out ICommand scaled))
                        result[lever.QueueIndex] = scaled;
                    return result;
                }
            }
        }

        /// <summary>
        /// `SetPlanPrice` はセルごとの後勝ち（`Tick.T1a_ApplyCommands`）——`s.P` 基準の ±10% は
        /// キューに同一セルの `SetPlanPrice` があると意味がずれる（設計裁定§2）。
        /// ∴ 「キュー適用後の値」＝ キュー内の最後の一致コマンドの `Price`（無ければ現状態）を基準にする。
        /// </summary>
        private static Money PostQueuePrice(
            WorldState s, IReadOnlyList<ICommand> cmds, EntityId playerId, int player, int m, int seg)
        {
            Money value = s.P[WorldState.IdxCMS(player, m, seg)];
            for (int i = 0; i < cmds.Count; i++)
            {
                if (cmds[i].CommandId != CmdSetPlanPrice) continue;
                var c = (SetPlanPrice)cmds[i];
                if (c.Company == playerId && c.Market == m && c.Segment == seg) value = c.Price;
            }
            return value;
        }

        private static long PostQueueAdBudgetBps(
            WorldState s, IReadOnlyList<ICommand> cmds, EntityId playerId, int player)
        {
            long value = s.AdBudget[player].Raw;
            for (int i = 0; i < cmds.Count; i++)
            {
                if (cmds[i].CommandId != CmdSetAdBudget) continue;
                var c = (SetAdBudget)cmds[i];
                if (c.Company == playerId) value = c.RevenueBps;
            }
            return value;
        }

        private static long PostQueueWageIndexRaw(WorldState s, IReadOnlyList<ICommand> cmds, EntityId playerId)
        {
            long value = s.WageIndex.Raw;
            for (int i = 0; i < cmds.Count; i++)
            {
                if (cmds[i].CommandId != CmdSetWageIndex) continue;
                var c = (SetWageIndex)cmds[i];
                if (c.Company == playerId) value = c.Index.Raw;
            }
            return value;
        }

        /// <summary>
        /// `cmd` の金額フィールドを `num/den` 倍（`Round.Floor` と同じ丸め）した複製を作る。
        /// `record struct` の `with` で複製する（設計裁定§2）。返り値が `false` のときは
        /// 掃引対象にならないコマンド（金額を持たない、または L1〜L3・`SwitchGeneration` で
        /// 既に専用レバーがある）。
        /// </summary>
        private static bool TryScale(ICommand cmd, long num, long den, out ICommand scaled)
        {
            switch (cmd.CommandId)
            {
                case CmdPlaceCapex:
                {
                    var c = (PlaceCapex)cmd;
                    scaled = new PlaceCapex(c.Company, c.Market, c.Gen, Round.Floor(c.Amount, num, den));
                    return true;
                }
                case CmdSellEquipment:
                {
                    var c = (SellEquipment)cmd;
                    scaled = new SellEquipment(c.Company, c.Market, c.Gen, Round.Floor(c.BookValue, num, den));
                    return true;
                }
                case CmdDeclareDividend:
                {
                    var c = (DeclareDividend)cmd;
                    scaled = new DeclareDividend(c.Company, Round.Floor(c.Amount, num, den));
                    return true;
                }
                case CmdDrawOrRepayLoan:
                {
                    var c = (DrawOrRepayLoan)cmd;
                    scaled = new DrawOrRepayLoan(c.Company, Round.Floor(c.Amount, num, den), c.IsRepay);
                    return true;
                }
                case CmdIssueEquity:
                {
                    var c = (IssueEquity)cmd;
                    scaled = new IssueEquity(c.Company, ScaleLongFloor(c.Shares, num, den));
                    return true;
                }
                case CmdBuybackShares:
                {
                    var c = (BuybackShares)cmd;
                    scaled = new BuybackShares(c.Company, ScaleLongFloor(c.Shares, num, den));
                    return true;
                }
                case CmdTradeAiShares:
                {
                    var c = (TradeAiShares)cmd;
                    scaled = new TradeAiShares(c.Company, c.Issuer, c.IsBuy, ScaleLongFloor(c.Shares, num, den));
                    return true;
                }
                case CmdTradeGovBond:
                {
                    var c = (TradeGovBond)cmd;
                    scaled = new TradeGovBond(c.Company, c.IsBuy, Round.Floor(c.Amount, num, den));
                    return true;
                }
                case CmdProposeAuthorizedCapital:
                {
                    var c = (ProposeAuthorizedCapital)cmd;
                    scaled = new ProposeAuthorizedCapital(c.Company, ScaleLongFloor(c.Shares, num, den));
                    return true;
                }
                case CmdSetBidCap:
                {
                    var c = (SetBidCap)cmd;
                    scaled = new SetBidCap(c.Company, Round.Floor(c.Cap, num, den));
                    return true;
                }
                case CmdSubmitBid:
                {
                    var c = (SubmitBid)cmd;
                    scaled = new SubmitBid(c.Company, c.Lot, Round.Floor(c.Bid, num, den));
                    return true;
                }
                case CmdFileLobbyCampaign:
                {
                    var c = (FileLobbyCampaign)cmd;
                    scaled = new FileLobbyCampaign(c.Company, c.SubjectKind, c.Key0, c.Key1, Round.Floor(c.Budget, num, den), c.Duration);
                    return true;
                }
                case CmdExecuteIpo:
                {
                    var c = (ExecuteIpo)cmd;
                    scaled = new ExecuteIpo(c.Company, ScaleLongFloor(c.PublicShares, num, den));
                    return true;
                }
                default:
                    scaled = cmd;
                    return false;
            }
        }

        /// <summary>`long` 値の `num/den` 倍（切り捨て）。`System.Math` を使わず `DivRound` に揃える（C9）。</summary>
        private static long ScaleLongFloor(long value, long num, long den)
            => DivRound.NarrowToInt64(DivRound.Div((Int128)value * num, (Int128)den, Rounding.Floor),
                "Sensitivity.ScaleLongFloor");
    }
}
