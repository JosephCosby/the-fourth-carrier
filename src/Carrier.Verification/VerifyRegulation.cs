using System;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Verification
{
    public static class VerifyRegulation
    {
        public static void Run(TickCtx x, VerifyResult r)
        {
            WorldState s = x.S;
            CheckLicenseHolding(s, r);
            CheckSanctionLadder(s, r);
            CheckSanctionCashIsPureSink(s, r);
            CheckUsoBreachClock(s, r);
            CheckSanctionSeverityIsMonotone(s, Carrier.Core.Law.LawModule.ParamsFor(s.Difficulty), r);
        }

        // ══ REG-LIC —— 免許の保有 ═══════════════════════════════════

        public static void CheckLicenseHolding(WorldState s, VerifyResult r)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];

                // L1: 失効した免許が保有者に紐づいたままでない
                if (l.Status != LicenseStatus.Active && l.Holder.IsValid)
                    r.Add("REG-LIC",
                        $"license#{l.Id.Value}（band={l.Band} gen={l.Gen}）が {l.Status} なのに "
                        + $"holder={l.Holder.Value} を持つ —— 剥奪・返上が実効を持たない（LIC-10 第 5 段・AT-15）");

                if (l.Status != LicenseStatus.Active) continue;

                // L2: 有効な免許は必ず保有者を持つ
                if (!l.Holder.IsValid)
                    r.Add("REG-LIC",
                        $"license#{l.Id.Value}（band={l.Band} gen={l.Gen}）が Active なのに保有者が無い"
                        + " —— 年次免許料・USO 義務・カバレッジ義務が誰にも係らない");

                // L3 廃止（DEC-075）: (帯域,世代) は複数保有者を跨いで複数枚 Active でよい（lot モデル）
            }
        }

        // ══ REG-LADDER —— 制裁ラダーの整合 ═══════════════════════════════════

        public static void CheckSanctionLadder(WorldState s, VerifyResult r)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];

                // S1: 段の範囲（CHK-21）
                if (l.SanctionStep < 0 || l.SanctionStep > LawParams.SanctionStepMax)
                    r.Add("REG-LADDER",
                        $"license#{l.Id.Value} sanction_step = {l.SanctionStep} が "
                        + $"0..{LawParams.SanctionStepMax} の外 —— ラダーが停止する");

                if (l.Violations < l.SanctionStep)
                    r.Add("REG-LADDER",
                        $"license#{l.Id.Value} violations = {l.Violations} < sanction_step = {l.SanctionStep}"
                        + " —— n_violation が段数を下回り、裁定の不利度指数 a が段の前進に反応しない"
                        + "（docs/core/politics-law.md REG-16b 根拠 1）");

                // S3: 第 4 段進入時のスナップショットが違反件数を超えない
                if (l.ViolationsAtStep4Entry > l.Violations)
                    r.Add("REG-LADDER",
                        $"license#{l.Id.Value} violations_at_step4_entry = {l.ViolationsAtStep4Entry}"
                        + $" > violations = {l.Violations} —— ReoffendedDuringCure が永久に偽になり"
                        + "第 5 段（剥奪）が到達不能になる（LIC-10）");

                if (l.SanctionStep >= 1 && l.SanctionEnteredTick.Value > s.Tick.Value)
                    r.Add("REG-LADDER",
                        $"license#{l.Id.Value} sanction_entered_tick = {l.SanctionEnteredTick.Value}"
                        + $" > t = {s.Tick.Value} —— GracePeriodExpired が永久に偽になりラダーが前進しない");

                if (l.CurrentSanctionStep == 4 || l.CurrentSanctionStep == LawParams.SanctionStepMax)
                {
                    int allowed = l.CurrentSanctionStep == 4 ? 1 : 2;
                    int counted = l.Violations - l.ViolationsAtStep4Entry;
                    if (counted > allowed)
                        r.Add("REG-LADDER",
                            $"license#{l.Id.Value} 第 {l.CurrentSanctionStep} 段で violations − "
                            + $"violations_at_step4_entry = {counted} > {allowed}"
                            + " —— 是正期間中の再違反が毎ティック計上されている。"
                            + "進入の翌ティックで ReoffendedDuringCure が成立し、**再違反の有無に関係なく**"
                            + "是正期間の満了と同時に必ず剥奪される（LIC-10 の「かつ再違反」が空文化し、"
                            + "第 4 段が『8 ティック後の確定全損』に戻る。docs/core/politics-law.md §7.4 N-4 に反する）");
                }
            }
        }

        // ══ REG-S7 —— 制裁の現金は純粋な sink である ══════════════════════════

        public static void CheckSanctionCashIsPureSink(WorldState s, VerifyResult r)
        {
            for (int i = 0; i < s.FsLedgerTick.Count; i++)
            {
                JournalEntry e = s.FsLedgerTick[i];
                if (e.Fs != FsCode.S7) continue;
                if (!AccountInfo.IsCashAccount(e.Account)) continue;
                if (e.Amount.Raw <= 0) continue;
                r.Add("REG-S7",
                    $"仕訳 #{i}: S7（制裁金・課徴金・USO 拠出）の現金脚 {e.Account} が +{e.Amount.Raw}"
                    + $"（company={e.Company.Value}）—— REG-17「どの主体の現金も増やさない」に反する。"
                    + "制裁が主体間の移転になっている");
                return;                          // 1 ティックにつき 1 件で足りる
            }
        }

        // ══ REG-SEVERITY —— 制裁の強さは違反の重さに対して単調 ════════════════

        public static void CheckSanctionSeverityIsMonotone(WorldState s, LawParams p, VerifyResult r)
            => CheckSanctionSeverityIsMonotone(s, p, r, null);

        public static void CheckSanctionSeverityIsMonotone(
            WorldState s, LawParams p, VerifyResult r, Func<WorldState, License, long>? basis)
        {
            Span<long> shortfall = stackalloc long[Dim.Companies];
            Span<long> fine = stackalloc long[Dim.Companies];
            Span<int> step = stackalloc int[Dim.Companies];
            Span<bool> live = stackalloc bool[Dim.Companies];

            for (int c = 0; c < Dim.Companies; c++) { live[c] = false; step[c] = -1; }

            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (!LicenseRules.IsActive(l.Status)) continue;
                int slot = Concentration.SlotOf(s, l.Holder);
                if (slot < 0 || l.CurrentSanctionStep < 1) continue;

                long worst = 0;
                if (l.Milestones is not null)
                    for (int k = 0; k < l.Milestones.Length; k++)
                    {
                        Milestone ms = l.Milestones[k];
                        if (ms.Met || ms.Deadline.Value > s.Tick.Value) continue;
                        long gap = LicenseRules.MilestoneShortfallBp(s, slot, in l, k, LicenseRules.MilestoneTargetBp(in ms));   // 義務の段の数え方（LIC-3）と同じ式
                        if (gap > worst) worst = gap;
                    }
                if (worst <= 0) continue;                     // いま破っている被覆義務が無い

                live[slot] = true; step[slot] = l.CurrentSanctionStep;
                shortfall[slot] = worst;
                fine[slot] = basis is null ? SanctionLadder.FineAmount(s, in l, p, 1).Raw : basis(s, l);
            }

            for (int a = 0; a < Dim.Companies; a++)
            {
                if (!live[a]) continue;
                for (int b = 0; b < Dim.Companies; b++)
                {
                    if (a == b || !live[b] || step[a] != step[b]) continue;
                    // a のほうが違反が重い（不足が大きい）のに、課徴金が小さい ⇒ 逆行
                    if (shortfall[a] > shortfall[b] && fine[a] < fine[b])
                    {
                        r.Add("REG-SEVERITY",
                            $"第 {step[a]} 段で制裁が違反の重さに逆行している —— "
                            + $"company{a}: 不足 {shortfall[a]} bp で課徴金 {fine[a]}、"
                            + $"company{b}: 不足 {shortfall[b]} bp で課徴金 {fine[b]}。"
                            + "**義務を大きく破るほど制裁が軽い**（docs/core/politics-law.md §4.4 の課徴金が売上高比例であり、"
                            + "被覆義務を大きく破る会社ほど売上が小さいため）——"
                            + "D2-46「制裁の強さは違反の重さに対して非減少」に反する");
                        return;                               // 1 ティックにつき 1 件で足りる
                    }
                }
            }
        }

        // ══ REG-USO —— USO 割り込みの時計 ════════════════════════════════════

        /// <summary>
        /// **`REG-USO`** —— `#96 uso_breach_since` の**時刻印の形**。
        ///
        /// `REG-8`（`docs/core/politics-law.md` §4.1(3)）は「既に割り込んでいる状態が **2 ティック継続**した場合、
        /// §4.4 の制裁ラダーへ移行する」と定める。判定は `t − since ≥ 2` である。
        ///
        /// | 規則 | 破れると何ができるか |
        /// |---|---|
        /// | **U1** `since ≤ t` | **未来の時刻印は `t − since ≥ 2` を永久に偽にする。**USO 対象マーケットで最低カバレッジ 60%／最低品質ティア 2 を割り込んでも**制裁ラダーへ移行しない** ——`REG-7`／`REG-8` が実質無効になり、**USO 対象マーケットから事実上撤退できる**（`REG-8` は撤退操作そのものを禁じているのに、義務を放置する経路が開く） |
        /// | **U2** `since ≥ 0` | 負の時刻印は `t − since ≥ 2` を**即座に真**にする ——**割り込んでいないのに制裁ラダーが起動する**（正当なプレイ中の誤処分） |
        ///
        /// ### なぜ「割り込みの<u>鮮度</u>」（いま割り込んでいるなら since != 0 か）を見ないか
        /// **`UsoRules.Step` は `T6` で走り、カバレッジは `T13`（capex・減耗）で動く。**
        /// ∴ `T18` で `MeetsMinimum` を計算し直して `since` と突き合わせると、
        /// **同一ティック内で正当に生じた差で誤発報する** —— knowhow 七つ子（測点が静かに変わる）そのもの。
        /// **測点の異なる述語を再計算して突き合わせてはならない。**
        ///
        /// ### 恒等式では落ちない
        /// 時刻印は現金・損益のどこにも現れない。
        /// </summary>
        public static void CheckUsoBreachClock(WorldState s, VerifyResult r)
        {
            for (int k = 0; k < s.UsoBreachSince.Length; k++)
            {
                int since = s.UsoBreachSince[k].Value;
                if (since == 0) continue;                       // 0 ＝ 未割り込み（既定値）
                if (since >= 0 && since <= s.Tick.Value) continue;
                r.Add("REG-USO",
                    $"uso_breach_since[{k}] = {since}（t = {s.Tick.Value}）が [0, t] の外 —— "
                    + (since > s.Tick.Value
                        ? "未来の時刻印は 2 ティック継続判定を永久に不成立にし、REG-8 の制裁ラダー移行が起きない"
                        : "負の時刻印は継続判定を即座に成立させ、割り込んでいないのに処分される"));
                return;                                          // 1 ティックにつき 1 件で足りる
            }
        }
    }
}
