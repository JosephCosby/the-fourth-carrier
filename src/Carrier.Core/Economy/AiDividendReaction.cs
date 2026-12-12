using System;
using Carrier.Core.Commands;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Economy
{
    public sealed record AiDividendDeclared(EntityId Company, Money Amount, Fx PayoutRatio, bool Clamped) : GameEvent;

    public static class AiDividendReaction
    {
        /// <summary>INV-E1 の利回りマージン 5.00%pt（`31` §3.5(5)）［確定］。配当利回りの上限を 0〜4% に保つ（r_e ∈ [5,9]）。</summary>
        public const long YieldMarginBps = 500;

        /// <summary>AI の配当性向 12%［可変］。株価を読まずに利益に掛ける（株価から逆算すると株価の水準で AI の現金と競合の強さが動く）。12% は 1 件おきの 16 期・200 期の最大手シェア（KI-299）が前の逆算と同じになる値（17% 以上で 200 期の最大手が 48% に上がる・タスク 20261121-0b41ff6f）。</summary>
        public const long PayoutRatioBps = 1200;

        /// <summary>`T1_ApplyCommands` の末尾から呼ぶ。プレイヤー会社（c=0）は対象外。</summary>
        public static void Apply(TickCtx x)
        {
            WorldState s = x.S;
            var payoutRatio = new Fx(DivRound.NarrowToInt64(
                DivRound.Div((Int128)Fx.OneRaw * PayoutRatioBps, 10_000, Rounding.Nearest), "AiDividendReaction.PayoutRatio"));

            for (int c = 1; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                if (!s.CompaniesArr[c].Listed) continue;    // 非上場 AI は定義域外（クラス doc 参照）
                if (s.S[c] <= 0) continue;                  // 防御的（Listed と表裏一体のはずの再検査）

                var pl = new ReadOnlySpan<Money>(s.PlAcc, c * Dim.PlItems, Dim.PlItems);
                Money ni = ChartOfAccounts.NetIncome(pl);   // 前ティック確定値（T15 の直前。時点規律は上の doc）
                if (ni.Raw <= 0) continue;                  // 利益が無ければ配当なし

                // 配当額 ＝ floor(NI × 配当性向)（`31` §2.1 #13）
                Money amount = Fx.MulToMoney(ni, payoutRatio, Rounding.Floor);
                bool clamped = false;
                // 配当は義務・網の維持・競りの留保の後の残りから（PL 裁定 answer-cash2 の W1 の 3 と e）
                Money free = Ai.AiFunds.FreeForDividend(s, c);
                if (amount > free) { amount = free; clamped = true; }
                // 会社法 461 条の分配可能額は AI に掛けていない DEFER(D-58)
                if (amount.Raw <= 0) continue;

                var co = new EntityId(c + 1);
                BusinessEconomy.ApplyDividend(x.Buf, co, amount);   // 保有者（プレイヤー）の受取配当 P-10 は先送り DEFER(D-40)
                x.DividendsThisTick += amount;
                x.DividendsByCompany[c] += amount;
                x.Ev.Add(new AiDividendDeclared(co, amount, payoutRatio, clamped));
            }
        }
    }
}
