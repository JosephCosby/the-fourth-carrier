using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.Politics
{
    /// <summary>ロビイング起票の拒否理由（33 §5.1・§5.5）。例外にしない（40-01 §5.2 規約 3）。</summary>
    public enum LobbyRejectReason
    {
        None = 0,
        /// <summary>C-S9-i の較正（標準化係数・ΔV_flip）が未注入。**この状態では起票できない。**</summary>
        NotCalibrated = 1,
        /// <summary>LOB-4: 対象にできるのは種別 1〜3 のみ。</summary>
        InvalidSubjectKind = 2,
        /// <summary>LOB-2: 期間 D ∈ [2, 6]。</summary>
        InvalidDuration = 3,
        /// <summary>LOB-12: 同時並行は 1 本まで。</summary>
        ConcurrentLimit = 4,
        /// <summary>LOB-12: 1 周期あたり 2 本まで。</summary>
        PerCycleLimit = 5,
        /// <summary>C-S9-i: L &lt; L_min のキャンペーンは開始できない。</summary>
        BelowMinBudget = 6,
        /// <summary>予算が正でない。</summary>
        InvalidBudget = 7,
    }

    /// <summary>
    /// **33 §5 ロビイング**（LOB-1〜LOB-12・C-S9-i）と **40-03 §6.5**。
    ///
    /// ### 「金を積めば必ず通る」形にしないための 5 つの構造（33 の条文どおり。発明ではない）
    /// 1. **上限 p_max ＝ 0.60**（LOB-6）—— **いくら積んでも確実にはならない。**
    ///    予算 L は `1 − exp(−L/·)` を通すため**逓減**し、0.60 を超えない。
    /// 2. **シード束縛（PL-12）** —— `u_lobby`／`u_expose` は**対象事案キー**だけで決まる。
    ///    **中止・再開は event_key を前進させない**（LOB-3）。∴「中止して引き直す」経路が存在しない。
    ///    結果を変えるには**予算を増やす ＝ S9 の追加支出**しかない。
    /// 3. **遅延** —— 費用は期間 D（2〜6 ティック）にわたり均等支出され（LOB-3）、
    ///    効果は**対象の確定ティックまでに完了していなければ**適用されない（LOB-2）。
    ///    **成功しても結果は確定しない**（LOB-8: **分布のシフトのみ**）。
    /// 4. **反作用** —— 発覚（LOB-9・LOB-10）で 4 点同時のペナルティ:
    ///    課徴金 L × 2.0（S7）／SCANDAL +0.15（→ O_bigbiz ↑ → SOC の得票率 ↑）／
    ///    当該効果の取消／遵法フラグ 8 ティック（裁定の a に +0.15・開催条件 4 が成立）。
    /// 5. **本数と最低予算の上限（LOB-12・C-S9-i）** —— 周期あたり 2 本・同時 1 本、かつ
    ///    `L_min ≥ ΔV_flip / (1 + r_max × D/4)`。**偵察で毎回確実に反転させる主体でも
    ///    投下 S9 に対する利回りは年率 15% を超えない**（33 §5.5）。
    ///
    /// ### 非開示（LOB-5・LOB-7・FR-505）
    /// `p_success` は `[NonDisclosure]`。**成否そのものも事象にしない**（成否 1 ビットから
    /// p_success を二分探索できるため）。開示するのは**定性シグナル 3 段階**と**発覚**のみ。
    /// </summary>
    public static class LobbyEngine
    {
        /// <summary>LOB-6b の種別コード。1 ＝ 重要規制裁定／2 ＝ 独禁審査／3 ＝ 免許更新審査。</summary>
        public const int KindRuling = 1;
        public const int KindMergerReview = 2;
        public const int KindLicenseRenewal = 3;

        /// <summary>
        /// **LOB-4（明文規則。派生ではない）** —— ロビイングの対象にできるのは
        /// **重要規制裁定・独禁審査・免許更新審査の 3 つだけ**であり、
        /// **選挙・世論・オークション形式・リザーブ係数 ρ・set-aside の発動閾値および規模
        /// （FR-513〜515 の全パラメータ）・難易度パラメータは対象にできない。**
        ///
        /// ### なぜ範囲検査（`1 ≤ kind ≤ 3`）で書かないのか［拘束的］
        /// **上位が「規則」と定めたものを下位が「派生」で実装すると、上位の意図が消える。**
        /// 範囲検査は「今たまたま 3 つしか無いこと」に依存しており、
        /// **種別を 1 つ足して上限を 4 に広げた瞬間に LOB-4 が黙って破れる。**
        /// ∴ **許可する 3 つを個別に列挙する**（規則を先に・無条件で書く）。
        /// 禁止側は `M3PoliticsTests.Lobby_LOB4_ForbiddenTargetsHaveNoSubjectKind` が
        /// **名前で**固定する —— 禁止対象の種別コードが増えたらビルドではなく検査が落ちる。
        ///
        /// **LOB-4 が必須である理由**（33 §5.1）: FR-515 は競争促進機構の閾値を
        /// 「高く置いて空文化できないようにする」ために外部係留を課している。
        /// **ロビイングで閾値を動かせるなら、係留は同じ理由で空文化する。**
        /// 世論を対象外にするのは、鎖 A（プレイヤーの操作 → 世論 → 選挙）を金で迂回させないためである。
        /// </summary>
        public static bool IsTargetableSubjectKind(int subjectKind)
            => subjectKind == KindRuling
            || subjectKind == KindMergerReview
            || subjectKind == KindLicenseRenewal;

        /// <summary>ロビイングの主体はプレイヤー（会社スロット 0 ＝ `EntityId(1)`）。</summary>
        public static EntityId PlayerId => new EntityId(1);

        // ── L_ref・L_min（33 §5.2・§5.5）─────────────────────────────────────

        /// <summary>
        /// **L_ref ＝ 直近 4 ティック売上高 × 0.5%**（33 §5.2）。直近 4 ティック売上高は課徴金と同じ当ティックの売上 × 4
        /// （regulation.md §4.2.3・`Law.RevenueBase.Revenue4`。今の料金 × 加入者なので段の順によらない）。
        /// **切り捨て**（基準額を過大にしない保守側 ＝ p_success を過大にしない向き）。
        /// </summary>
        public static Money LRef(WorldState s, PoliticsParams p)
            => Round.Floor(Law.RevenueBase.Revenue4(s, PlayerId.Value - 1), p.LRefRevenueNum, p.LRefRevenueDen);

        /// <summary>
        /// **C-S9-i**: `L_min(対象) ≥ ΔV_flip(対象) / (1 + r_max × D / 4)`、`r_max ＝ 0.15`。
        /// **切り上げ**（下限であるから、切り上げた方が制約が厳しくなる ＝ 上限論証を弱めない）。
        /// </summary>
        public static Money MinBudget(Money deltaVFlip, int duration, PoliticsParams p)
        {
            if (duration <= 0) throw new ArgumentOutOfRangeException(nameof(duration));
            // 分母 = 1 + r_max × D/4 を Q32.32 の有理数で作る
            Fx factor = Fx.One + new Fx(DivRound.NarrowToInt64(
                DivRound.Div((Int128)p.RMax.Raw * duration, (Int128)4, Rounding.Nearest), "MinBudget.factor"));
            if (factor.Raw <= 0) return deltaVFlip;
            return new Money(DivRound.NarrowToInt64(
                DivRound.Div((Int128)deltaVFlip.Raw * Fx.OneRaw, (Int128)factor.Raw, Rounding.Ceiling), "MinBudget"));
        }

        // ── 確率（33 §5.2・§5.4）────────────────────────────────────────────

        /// <summary>x の上限（exp(−64) ≒ 1.6e-28。これ以上は 1 − exp(−x) ＝ 1 と区別できない）。</summary>
        private static readonly Fx ExpArgCap = Fx.FromInt(64);

        /// <summary>`L / (L_ref × 標準化係数)` を Q32.32 で返す（上限 64 でクランプ）。</summary>
        private static Fx ExpArgument(Money budget, Money lRef, PoliticsParams p)
        {
            long num = p.LobbyStandardizationNum!.Value;
            long den = p.LobbyStandardizationDen!.Value;
            Int128 denom = (Int128)lRef.Raw * num;
            if (denom <= Int128.Zero) return ExpArgCap;          // L_ref → 0 の極限
            Int128 q = DivRound.Div((Int128)budget.Raw * den * Fx.OneRaw, denom, Rounding.Nearest);
            if (q > (Int128)ExpArgCap.Raw) return ExpArgCap;
            if (q < Int128.Zero) return Fx.Zero;
            return new Fx((long)q);
        }

        /// <summary>
        /// **(D/4)^0.5、0.7〜1.25 でクリップ**（33 §5.2）。
        /// **D ∈ [2, 6] の全域でクリップは不活性である**（√0.5 ＝ 0.7071 &gt; 0.70、√1.5 ＝ 1.2247 &lt; 1.25）。
        /// AUC-9b の `cap` と同じ「不活性な安全弁」であり、実装は条文どおり残す。
        /// </summary>
        public static Fx DurationFactor(int duration, PoliticsParams p)
        {
            if (duration <= 0) return p.LobbyDurationClipLo;
            Fx raw = PoliticsNumerics.SqrtRatio(duration, 4);
            return PoliticsNumerics.Clamp(raw, p.LobbyDurationClipLo, p.LobbyDurationClipHi);
        }

        /// <summary>
        /// **p_success ＝ p_max × (1 − exp(−L / (L_ref × 標準化係数))) × (D/4)^0.5 × align(regime)**（33 §5.2）。
        /// **`p_max` により、いくら積んでも 0.60 を超えない**（LOB-6）。
        /// </summary>
        public static Fx SuccessProbability(Money budget, Money lRef, int duration, Regime regime, PoliticsParams p)
        {
            Fx sat = Fx.One - PoliticsNumerics.ExpNeg(ExpArgument(budget, lRef, p));
            Fx v = Fx.Mul(p.LobbyPMax, sat, Rounding.Nearest);
            v = Fx.Mul(v, DurationFactor(duration, p), Rounding.Nearest);
            v = Fx.Mul(v, p.LobbyAlign[(int)regime], Rounding.Nearest);
            return PoliticsNumerics.Clamp01(v);
        }

        /// <summary>
        /// **p_expose ＝ clamp( χ_expose × (0.05 + 0.25 × (L/L_ref) / (1 + L/L_ref)), 0, 0.45 )**（33 §5.4）。
        /// `χ_expose` はレジーム依存（§3.5 #12）。
        /// </summary>
        public static Fx ExposeProbability(Money budget, Money lRef, Regime regime, PoliticsParams p)
        {
            // r/(1+r) を r ＝ L/L_ref から直接作る（除算 1 回で済ませ、r の桁溢れを避ける）:
            //   r/(1+r) = L / (L + L_ref)
            Int128 den = (Int128)budget.Raw + lRef.Raw;
            Fx frac;
            if (den <= Int128.Zero) frac = Fx.One;
            else
            {
                Int128 q = DivRound.Div((Int128)budget.Raw * Fx.OneRaw, den, Rounding.Nearest);
                frac = new Fx(DivRound.NarrowToInt64(q, "ExposeProbability.frac"));
            }
            Fx inner = p.ExposeBase + Fx.Mul(p.ExposeSlope, frac, Rounding.Nearest);
            Fx v = Fx.Mul(RegimePolicy.ChiExpose[(int)regime], inner, Rounding.Nearest);
            return PoliticsNumerics.Clamp(v, Fx.Zero, p.ExposeCap);
        }

        // ── u の導出（PL-12・contracts/rng-keys §1.3 #5・#6）───────────────────

        public static Fx DrawSuccessU(WorldState s, in LobbyCampaign c)
            => Rng.Rng.ToUnitFx(Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.Lobby,
                                             c.SubjectKind, c.SubjectKey0, c.SubjectKey1, 0, 0));

        /// <summary>**u_expose ＝ PRNG(seed, `Expose`, 対象事案キー)**。鍵は `Lobby` と同一・ストリームが違うため独立。</summary>
        public static Fx DrawExposeU(WorldState s, in LobbyCampaign c)
            => Rng.Rng.ToUnitFx(Rng.Rng.Draw((ulong)s.MasterSeed, StreamId.Expose,
                                             c.SubjectKind, c.SubjectKey0, c.SubjectKey1, 0, 0));

        // ── 起票・中止（LOB-1〜LOB-4・LOB-12）─────────────────────────────────

        /// <summary>キャンペーンが完了しているか（`spent ≥ budget`）。**「状態」を追加せずに判定する。**</summary>
        public static bool IsFinished(in LobbyCampaign c) => c.Spent >= c.Budget;

        /// <summary>現在走っているキャンペーンの本数（LOB-12 の同時並行制限）。</summary>
        public static int ActiveCount(WorldState s)
        {
            int n = 0;
            for (int i = 0; i < s.LobbyCampaigns.Count; i++)
                if (!IsFinished(s.LobbyCampaigns[i])) n++;
            return n;
        }

        /// <summary>
        /// LOB-12 の本数制限。**`LobbyCampaign` に開始ティックが無いため
        /// 「当該周期に開始した本数」を復元できない**（→ 欠陥 D-M3P-7）。
        /// ∴ **累積レートで代替する**: `起票総数 ≤ 2 × (経過周期数 + 1)`。
        /// 長期の総本数（＝ 33 §5.5 が閉じたい総 U_S9）は条文と同一に保たれ、
        /// 失われるのは**周期内のバースト禁止**のみである。
        /// </summary>
        public static bool WithinCumulativeCap(WorldState s, PoliticsParams p)   // LOB-12 は周期ごとに 2 本。累積の率で代用 DEFER(D-11)
        {
            int cycles = s.Tick.Value / p.CycleTicks;
            long cap = (long)p.LobbyMaxPerCycle * (cycles + 1);
            return s.LobbyCampaigns.Count < cap;
        }

        /// <summary>
        /// **LOB-2 の起票**。対象（種別 ＋ 固有キー）・予算 L・期間 D の 3 つだけを受け取る
        /// （毎ティック押すボタンを作らない。LOB-1）。
        ///
        /// **LOB-4**: 選挙・世論・オークション形式・ρ・set-aside の閾値／規模・難易度は
        /// **種別コードが存在しないため型として指定できない。**
        /// </summary>
        public static bool TryStart(WorldState s, PoliticsParams p, int subjectKind, long key0, long key1,
                                    Money budget, int duration, out EntityId id, out LobbyRejectReason reason)
        {
            id = EntityId.None;
            if (!p.LobbyCalibrated) { reason = LobbyRejectReason.NotCalibrated; return false; }
            if (!IsTargetableSubjectKind(subjectKind))   // LOB-4（列挙。範囲検査にしない）
            { reason = LobbyRejectReason.InvalidSubjectKind; return false; }
            if (duration < p.LobbyMinDuration || duration > p.LobbyMaxDuration)
            { reason = LobbyRejectReason.InvalidDuration; return false; }
            if (budget.Raw <= 0) { reason = LobbyRejectReason.InvalidBudget; return false; }
            if (ActiveCount(s) >= p.LobbyMaxConcurrent) { reason = LobbyRejectReason.ConcurrentLimit; return false; }
            if (!WithinCumulativeCap(s, p)) { reason = LobbyRejectReason.PerCycleLimit; return false; }

            Money floor = MinBudget(p.DeltaVFlipByKind[subjectKind]!.Value, duration, p);
            if (budget < floor) { reason = LobbyRejectReason.BelowMinBudget; return false; }

            id = EntityIdAllocator.Next(ref s.NextEntityId);
            s.LobbyCampaigns.Add(new LobbyCampaign
            {
                Id = id,
                SubjectKind = subjectKind,
                SubjectKey0 = key0,
                SubjectKey1 = key1,
                Budget = budget,
                Duration = duration,
                Spent = Money.Zero,
                PSuccess = Fx.Zero,
                Exposed = false,
            });
            reason = LobbyRejectReason.None;
            return true;
        }

        /// <summary>
        /// **LOB-3 の中止**。**既支出分は戻らない**（返金の仕訳を一切起こさない）。
        /// **event_key は前進しない** —— 同一事案への再起票は同じ `u_lobby`／`u_expose` を引く。
        ///
        /// 中止は「その時点でキャンペーンが終了した」ものとして扱い、
        /// **実支出額 L' ＝ spent・実期間 D' ＝ 経過ティック数で直ちに決着させる。**
        /// **中止して発覚判定から逃れる経路を作らないため**である
        /// （33 §5.5 は偵察主体が「発覚しない局面でのみ支出する」ことを想定しており、
        ///  中止による回避を許すと選別の自由度がもう 1 本増える）。
        /// </summary>
        public static bool Cancel(WorldState s, PoliticsParams p, EntityId campaign,
                                  LedgerBuffer buf, EventBuffer ev)
        {
            for (int i = 0; i < s.LobbyCampaigns.Count; i++)
            {
                LobbyCampaign c = s.LobbyCampaigns[i];
                if (c.Id != campaign || IsFinished(c)) continue;

                int elapsed = ElapsedTicks(in c);
                Money spent = c.Spent;
                c.Budget = spent;                                   // 以後の支出は発生しない
                int d = elapsed < p.LobbyMinDuration ? p.LobbyMinDuration
                      : (elapsed > p.LobbyMaxDuration ? p.LobbyMaxDuration : elapsed);
                c.Duration = d;
                s.LobbyCampaigns[i] = c;
                ev.Add(new LobbyCampaignCancelled(c.Id, spent));

                if (spent.Raw > 0)
                {
                    if (p.LobbyCalibrated) Resolve(s, p, i, buf, ev);
                    else DiscardUncalibrated(s, in c, ev);
                }
                return true;
            }
            return false;
        }

        // ── 毎ティックの進行（33 §11.2 第 12 段・40-03 §6.5）───────────────────

        /// <summary>
        /// 既に支払った installment の本数。`spent = k × floor(budget/D)`（最終期のみ残余）であるから
        /// 逆算できる。**新しい状態を作らないための導出である。**
        /// </summary>
        public static int ElapsedTicks(in LobbyCampaign c)
        {
            if (c.Duration <= 0) return 0;
            Money step = Round.Floor(c.Budget, 1, c.Duration);
            if (step.Raw <= 0) return c.Spent.Raw > 0 ? c.Duration : 0;
            long k = c.Spent.Raw / step.Raw;
            if (k > c.Duration) k = c.Duration;
            return (int)k;
        }

        /// <summary>
        /// **LOB-3 の期間按分**（33 §0.5 #1）: 各ティックは**切り捨て**、
        /// **残余は最終ティックへ全額寄せる**。総和は L に厳密一致する（X-5）。
        /// </summary>
        public static Money Installment(in LobbyCampaign c)
        {
            int k = ElapsedTicks(in c);
            if (k >= c.Duration) return c.Budget - c.Spent;
            Money step = Round.Floor(c.Budget, 1, c.Duration);
            if (k == c.Duration - 1) return c.Budget - c.Spent;   // 最終期は残余
            return step;
        }

        /// <summary>
        /// 1 ティックの進行。**S9 の按分支出**を行い、期間満了時に決着させる。
        /// 記帳は **P-16（ロビイング費用）／`FsCode.S9`**（40-03 §6.5・§8.1）。
        /// </summary>
        public static void Step(WorldState s, PoliticsParams p, LedgerBuffer buf, EventBuffer ev)
        {
            for (int i = 0; i < s.LobbyCampaigns.Count; i++)
            {
                LobbyCampaign c = s.LobbyCampaigns[i];
                if (IsFinished(c)) continue;

                Money inst = Installment(in c);
                if (inst.Raw > 0)
                {
                    EconomyLedger.PostCash(buf, PlayerId, Account.P16_LobbyingExpense, -inst, FsCode.S9);
                    c.Spent += inst;
                    s.LobbyCampaigns[i] = c;
                }
                if (IsFinished(c))
                {
                    if (p.LobbyCalibrated) Resolve(s, p, i, buf, ev);
                    else DiscardUncalibrated(s, in c, ev);
                }
            }
        }

        private static void DiscardUncalibrated(WorldState s, in LobbyCampaign c, EventBuffer ev)
            => ev.Add(new LobbyCampaignDiscardedUncalibrated(c.Id, c.Spent));

        private static void Resolve(WorldState s, PoliticsParams p, int index, LedgerBuffer buf, EventBuffer ev)
        {
            LobbyCampaign c = s.LobbyCampaigns[index];
            Money lRef = LRef(s, p);
            Fx pSuccess = SuccessProbability(c.Budget, lRef, c.Duration, s.Regime, p);
            c.PSuccess = pSuccess;                       // [NonDisclosure]。ℓ の導出にのみ用いる

            // ① 発覚判定（成否にかかわらず行う。LOB-9）
            Fx pExpose = ExposeProbability(c.Budget, lRef, s.Regime, p);
            bool exposed = DrawExposeU(s, in c) < pExpose;
            c.Exposed = exposed;
            s.LobbyCampaigns[index] = c;

            // ② 定性シグナル（LOB-7。成否を問わず開示。a の数値は開示しない）
            if (TryTargetAdversity(s, in c, out Fx a))
                ev.Add(new LobbySignalDisclosed(c.Id, QuantizeSignal(a, p)));

            if (!exposed) return;

            // ③ LOB-10 の 4 点同時
            Money fine = new Money(DivRound.NarrowToInt64(
                DivRound.Div((Int128)c.Budget.Raw * p.ExposeFineNum, (Int128)p.ExposeFineDen, Rounding.Ceiling),
                "LobbyEngine.fine"));                                   // 33 §0.5 #2: 支払は切り上げ
            EconomyLedger.PostCash(buf, PlayerId, Account.P15_FinesAndFees, -fine, FsCode.S7);
            ev.Add(new LobbyExposed(c.Id, fine));

            s.Scandal = OpinionModel.RaiseScandal(s.Scandal, p);
            ev.Add(new ScandalRaised(s.Scandal));

            // ③ 効果の取消は `LobbyEffect.*` が `exposed` を見て 0 を返すことで実現する
            //    （「既に確定した結果は覆らないが、未確定分には適用されない」の実装形）。

            // ④ 遵法フラグ 8 ティック
            var until = new TickIndex(s.Tick.Value + p.ComplianceFlagTicks);
            if (until.Value > s.ComplianceFlagUntil.Value) s.ComplianceFlagUntil = until;
            ev.Add(new ComplianceFlagged(s.ComplianceFlagUntil));

            ScoreAcc sa = s.ScoreAcc;
            sa.LobbyExposedCount += 1;
            s.ScoreAcc = sa;
        }

        /// <summary>
        /// **LOB-7 の定性シグナル**: 不利度指数 a を 3 段階に量子化する
        /// （0 ＝ 見通しは良好／1 ＝ 不透明／2 ＝ 厳しい）。
        /// **33 §5.3 は「3 段階」とのみ定め、境界値を与えていない**（→ 欠陥 D-M3P-8）。
        /// ∴ **[0,1] を等分する 3 分位（1/3・2/3）**を用いる —— 自由なパラメータを 1 つも導入しない
        /// 唯一の分割であり、数値の発明にあたらない。境界は `PoliticsParams` から差し替えられる。
        /// </summary>
        public static int QuantizeSignal(Fx a, PoliticsParams p)   // 3 段の境界は仕様に無く等分 DEFER(D-11)
        {
            Fx t1 = p.SignalThreshold1 ?? PoliticsNumerics.Ratio(1, 3);
            Fx t2 = p.SignalThreshold2 ?? PoliticsNumerics.Ratio(2, 3);
            if (a < t1) return 0;
            return a < t2 ? 1 : 2;
        }

        /// <summary>
        /// 対象事案の不利度指数 a を**読み取る**（書き換えない）。
        /// 裁定・審査の `a` は規制／独禁の担当が算出する量であり、本エンジンは**参照のみ**行う。
        /// </summary>
        private static bool TryTargetAdversity(WorldState s, in LobbyCampaign c, out Fx a)
        {
            a = Fx.Zero;
            if (c.SubjectKind == KindRuling)
            {
                for (int i = 0; i < s.RulingActive.Count; i++)
                    if (s.RulingActive[i].SlotTick.Value == c.SubjectKey0) { a = s.RulingActive[i].A; return true; }
                return false;
            }
            if (c.SubjectKind == KindMergerReview)
            {
                for (int i = 0; i < s.MergerPending.Count; i++)
                {
                    MergerCase m = s.MergerPending[i];
                    if (m.Target.Value == c.SubjectKey0
                        && m.ApplyTick.Value / TickPipeline.GameConstants.TEpochMerger == c.SubjectKey1)
                    { a = m.A; return true; }
                }
                return false;
            }
            return false;   // 免許更新審査は a を持たない（情状の可否のみ。33 §5.3）
        }

        public static Fx DueMergerDelta(WorldState s, TickIndex t, PoliticsParams p)
        {
            for (int i = 0; i < s.MergerPending.Count; i++)
            {
                MergerCase mc = s.MergerPending[i];
                if (mc.State != Model.MergerState.Filed) continue;
                if (t.Value < Law.Antitrust.ResolveTick(s, in mc, in Law.PresenceRule.Default).Value) continue;
                return LobbyEffect.MergerDelta(s, mc.Target, mc.ApplyTick, p);
            }
            return Fx.Zero;
        }
    }

    /// <summary>
    /// **LOB-8 の効果 —— 分布のシフトのみ**（33 §5.3）。
    ///
    /// 裁定・独禁審査の不利度指数 `a` は 33 §4.2.3／§6.4.2 の式の中で `− ℓ` として入る。
    /// ∴ **本クラスは「引く量」を返す問い合わせ API であり、他担当の構造体を書き換えない。**
    ///
    /// ### 呼び出し義務（未接続なら LOB-8 は事実上未実装になる）
    /// - `domains/politics-law/regulation`（裁定 `a` の算出）→ <see cref="RulingDelta"/>
    /// - `domains/politics-law/antitrust`（審査 `a` の算出）→ <see cref="MergerDelta"/>
    /// - `domains/politics-law/licensing`（更新審査）→ <see cref="RenewalRelief"/>
    /// </summary>
    public static class LobbyEffect
    {
        /// <summary>
        /// 当該キャンペーンが成功したか。**u はシード束縛であり状態に保持しない**（33 §3.7c）。
        /// **発覚した場合は取り消される**（LOB-10③）。
        /// </summary>
        private static bool Succeeded(WorldState s, in LobbyCampaign c)   // 確定 tick に払い終えると効果が間に合わない（LOB-2 の「まで」）DEFER(D-11)
            => LobbyEngine.IsFinished(c) && !c.Exposed && LobbyEngine.DrawSuccessU(s, in c) < c.PSuccess;

        private static Fx Delta(Fx pSuccess, Fx coef, Fx cap)
        {
            Fx v = Fx.Mul(coef, pSuccess, Rounding.Nearest);
            return v < cap ? v : cap;
        }

        /// <summary>**ℓ_ruling ＝ min(0.20, 0.25 × p_success)**（33 §5.3）。対象は当該裁定スロットのティック。</summary>
        public static Fx RulingDelta(WorldState s, TickIndex slotTick, PoliticsParams p)
        {
            for (int i = 0; i < s.LobbyCampaigns.Count; i++)
            {
                LobbyCampaign c = s.LobbyCampaigns[i];
                if (c.SubjectKind != LobbyEngine.KindRuling || c.SubjectKey0 != slotTick.Value) continue;
                if (!Succeeded(s, in c)) continue;
                return Delta(c.PSuccess, p.LRulingCoef, p.LRulingCap);
            }
            return Fx.Zero;
        }

        /// <summary>**ℓ_merger ＝ min(0.15, 0.20 × p_success)**（33 §5.3）。鍵は AT-17 と同一。</summary>
        public static Fx MergerDelta(WorldState s, EntityId target, TickIndex applyTick, PoliticsParams p)
        {
            long epoch = applyTick.Value / TickPipeline.GameConstants.TEpochMerger;
            for (int i = 0; i < s.LobbyCampaigns.Count; i++)
            {
                LobbyCampaign c = s.LobbyCampaigns[i];
                if (c.SubjectKind != LobbyEngine.KindMergerReview) continue;
                if (c.SubjectKey0 != target.Value || c.SubjectKey1 != epoch) continue;
                if (!Succeeded(s, in c)) continue;
                return Delta(c.PSuccess, p.LMergerCoef, p.LMergerCap);
            }
            return Fx.Zero;
        }

        /// <summary>
        /// 免許更新審査: **マイルストーン未達 1 件分を情状として不問にする（1 件まで）**（33 §5.3）。
        /// 鍵は (免許 ID, 更新回)。
        /// </summary>
        public static bool RenewalRelief(WorldState s, EntityId licenseId, int renewalCount)
        {
            for (int i = 0; i < s.LobbyCampaigns.Count; i++)
            {
                LobbyCampaign c = s.LobbyCampaigns[i];
                if (c.SubjectKind != LobbyEngine.KindLicenseRenewal) continue;
                if (c.SubjectKey0 != licenseId.Value || c.SubjectKey1 != renewalCount) continue;
                if (!Succeeded(s, in c)) continue;
                return true;
            }
            return false;
        }
    }
}
