using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    public static class LoanAmortization
    {
        /// <summary>
        /// 新規 F2 引出し時に呼ぶ（`BusinessEconomy.ApplyLoan` の `isRepay=false` 分岐のみ）。
        /// 年金式で `draw` を `EconParams.LLoanTicks` 期の元本へ分解し、各期の返済期日
        /// （引出し時点の `s.Tick` から `1..LLoanTicks` 期後）のリングスロットへ加算する。
        ///
        /// 年金式 `P = D·r·q^n/(q^n−1)`（`q = 1+r`）。`q^n` は**逐次乗算**で求める
        /// （`docs/core/architecture.md` §5.2 が Core での `System.Math`・`double`・`decimal` を
        /// 禁止するため `Math.Pow` を使わない）。`D·r` の部分は `BusinessEconomy.InterestExpense`
        /// （`BusinessEconomy.cs:410`）と**同一の有理式**（`Round.Ceil(x, rb, 10_000·TicksPerYear)`）
        /// で求める——Core が既に持つ利息の定義をもう一つ作らない。
        /// </summary>
        public static void ScheduleNewDraw(WorldState s, int c, Money draw, long borrowRateBpsAnnual)
        {
            if (draw.Raw <= 0) return;
            int n = EconParams.LLoanTicks;
            long rb = borrowRateBpsAnnual;
            long denomBps = 10_000 * EconParams.TicksPerYear;   // InterestExpense と同じ分母

            // r = rb / denomBps（無次元）。q = 1 + r。q^n は逐次乗算（Rounding.Nearest。
            // 内部の近似精度の話であり §2.1 の丸め表が対象とする「記帳される金額」ではない）。
            Fx r = Fx.Div(Fx.FromInt(rb), Fx.FromInt(denomBps), Rounding.Nearest);
            Fx q = Fx.One + r;
            Fx qn = Fx.One;
            for (int i = 0; i < n; i++) qn = Fx.Mul(qn, q, Rounding.Nearest);

            Fx denom = qn - Fx.One;
            Money payment;
            if (denom.Raw <= 0)
            {
                // r ≈ 0（理論上ほぼ到達しない防御分岐）: 均等分割。残余は最終回へ（下のループが担う）。
                payment = Round.Ceil(draw, 1, n);
            }
            else
            {
                // D·r は InterestExpense（BusinessEconomy.cs:410）と同一の有理式で求める。
                Money dTimesR = Round.Ceil(draw, rb, denomBps);
                Fx factor = Fx.Div(qn, denom, Rounding.Nearest);      // q^n/(q^n−1)
                payment = Fx.MulToMoney(dTimesR, factor, Rounding.Ceiling);   // 既定: 切り上げ
            }

            Money balance = draw;
            for (int k = 1; k <= n; k++)
            {
                Money principal;
                if (k == n)
                {
                    // 等価規則: 残余を最終回へ寄せる（完済時に残高がちょうど 0）。31 §2.1 #9。
                    principal = balance;
                }
                else
                {
                    // 期中利息（InterestExpense と同一の有理式・同じ切り上げ）。R#11 相当。
                    Money interest = Round.Ceil(balance, rb, denomBps);
                    principal = payment - interest;                  // 残りが元本（切り捨て相当）
                    if (principal.Raw < 0) principal = Money.Zero;
                    if (principal.Raw > balance.Raw) principal = balance;
                    balance -= principal;
                }
                if (principal.Raw <= 0) continue;
                int dueTick = s.Tick.Value + k;
                int slot = c * Dim.DebtScheduleLen + (dueTick % Dim.DebtScheduleLen);
                s.DebtSchedule[slot] += principal;
            }
        }

        /// <summary>
        /// T10。当ティックが返済期日のスケジュールを消化する（S3・元本のみ）。
        /// 利息には一切触れない（`InterestExpense` が本メソッドより<u>前</u>に同じ T10 内で
        /// 当ティック分を確定済み——二重計上にならない。`Tick.cs` の呼び出し順序を参照）。
        ///
        /// **手動返済（`ApplyLoan` の `isRepay=true`）は `CancelSchedule` でスケジュールも
        /// 同時に書き換える**（下記参照）ため、通常はここで `s.Debt` がスケジュール分未満まで
        /// 減っている状況そのものが起きない。それでも `Money.Min(due, s.Debt[c])` で頭打ちに
        /// している（`s.Debt` を負にしない最終防御。取消し漏れがあっても暴走しない）。
        /// </summary>
        public static void RepayDueInstallments(WorldState s, LedgerBuffer buf)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                int slot = c * Dim.DebtScheduleLen + (s.Tick.Value % Dim.DebtScheduleLen);
                Money due = s.DebtSchedule[slot];
                if (due.Raw <= 0) continue;
                s.DebtSchedule[slot] = Money.Zero;

                Money pay = Money.Min(due, s.Debt[c]);
                if (pay.Raw <= 0) continue;
                EconomyLedger.PostCash(buf, new EntityId(c + 1),
                    Account.L01_InterestBearingDebt, -pay, FsCode.S3);
                s.Debt[c] -= pay;
            }
        }

        /// <summary>
        /// 開始時の借入残高に返済予定を置く（各開始経路の残高と格付が確定した後に 1 回。入金は起こさない）。
        /// 既にある予定は消してから置き直すので、NewGameWorld の後で EstablishedStart が残高を変えても重複しない（PL 裁定 answer-cash の V2）
        /// </summary>
        public static void ScheduleOpeningDebt(WorldState s)
        {
            MacroRates rates = MacroRates.Compute(s);
            for (int c = 0; c < Dim.Companies; c++)
            {
                for (int k = 0; k < Dim.DebtScheduleLen; k++) s.DebtSchedule[c * Dim.DebtScheduleLen + k] = Money.Zero;
                if (s.CompaniesArr[c].Active && s.Debt[c].Raw > 0)
                    ScheduleNewDraw(s, c, s.Debt[c], rates.BorrowRateBps(s, c));
            }
        }

        /// <summary>
        /// c の返済予定を、firstDue ティック後から every ティックおきの count 回の均等な元本に置き直す（その前は利息だけ）。
        /// 開始時の借入を社債・期限一括に近い形にする（EstablishedStart・20261119-c65f9ee3）。
        /// </summary>
        public static void ScheduleDeferredEqual(WorldState s, int c, int firstDue, int every, int count)
        {
            for (int k = 0; k < Dim.DebtScheduleLen; k++) s.DebtSchedule[c * Dim.DebtScheduleLen + k] = Money.Zero;
            if (s.Debt[c].Raw <= 0 || count <= 0) return;
            if (firstDue + every * (count - 1) >= Dim.DebtScheduleLen) throw new System.ArgumentOutOfRangeException(nameof(count));
            Money each = Round.Ceil(s.Debt[c], 1, count);
            Money left = s.Debt[c];
            for (int i = 0; i < count && left.Raw > 0; i++)
            {
                Money principal = i == count - 1 ? left : Money.Min(each, left);
                int due = s.Tick.Value + firstDue + every * i;
                s.DebtSchedule[c * Dim.DebtScheduleLen + (due % Dim.DebtScheduleLen)] += principal;
                left -= principal;
            }
        }

        public static void CancelSchedule(WorldState s, int c, Money repaidAmount)
        {
            if (repaidAmount.Raw <= 0) return;
            Money remaining = repaidAmount;
            for (int k = Dim.DebtScheduleLen - 1; k >= 0 && remaining.Raw > 0; k--)
            {
                int slot = c * Dim.DebtScheduleLen + ((s.Tick.Value + k) % Dim.DebtScheduleLen);
                Money entry = s.DebtSchedule[slot];
                if (entry.Raw <= 0) continue;
                Money cancel = Money.Min(entry, remaining);
                s.DebtSchedule[slot] = entry - cancel;
                remaining -= cancel;
            }
        }
    }
}
