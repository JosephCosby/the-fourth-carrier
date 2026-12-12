using System;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.Economy
{
    /// <summary>
    /// **初期条件プリセット（シナリオカード・UI-12）。**
    /// `Create`が返した<see cref="WorldState"/>に対し<see cref="NewGameWorld.ApplyScenario"/>で
    /// 後処理として適用する（`Create`自体・シグネチャは無変更）。
    /// **`[GameState]`のフィールド集合は追加しない**——選択したプリセット自体はセーブに記録しない
    /// （`Create`→`ApplyScenario`の消費で完結し、以後は既存フィールドの値が変わっただけの
    /// 通常の`WorldState`になる）。ティックは進めない（ティック0開始固定）。
    /// </summary>
    public enum ScenarioPreset
    {
        /// <summary>既定。現行のフルキャンペーン開始（`Create`の戻り値をそのまま使う。無変更）。</summary>
        Standard = 0,
        /// <summary>資金逼迫。プレイヤー・AI各社の初期現金を60%に削減する。</summary>
        CashCrunch,
        /// <summary>強豪環境。AI社の初期加入者数を130%に拡大する。</summary>
        FierceCompetition,
    }

    public static class NewGameWorld
    {
        // ── `docs/core/balance-sheet.md` §2.7（プレイヤー）─────────────────────────────────────
        public const long InitialEquity = 60_000_000_000L;      // E_0 = 6.00×10^10 CU
        public const long InitialCash = 60_000_000_000L;        // 全額現金・固定資産 0
        public const long InitialCreditLine = 40_000_000_000L;  // L_0 = 4.00×10^10 CU
        public const long Pool0 = 360_000_000_000L;             // §2.4／§2.7

        // ── `docs/core/balance-sheet.md` §2.5（選抜 AI 3 社。5 社プールから乱択）──────────────
        /// <summary>プレイヤー IPO 時点の投下資本 `3.204×10^11 CU`（§2.2）。AI の IC はこの倍数で与えられる。</summary>
        public const long PlayerIpoIc = 320_400_000_000L;
        private static readonly long[] AiSubs = { 3_500_000, 3_000_000, 2_500_000 };
        private static readonly long[] AiIcPct = { 70, 60, 50 };
        private static readonly long[] AiCashPct = { 5, 5, 5 };

        /// <summary>
        /// **定義済み AI 5 社プール（スロット 1..5。`co.1`＝Meridian〜`co.5`＝Pinegrove。
        /// Shell 側の命名は不変——写像は状態化しない）から 3 社を選ぶ組合せ表（C(5,3)=10 通り）。**
        /// 各行は選抜スロット番号（1 始まり）を<u>昇順</u>で持つ固定表（辞書式順）。
        /// 乱数は「どの行を引くか」だけに使う（表自体は乱数で生成しない）。
        /// </summary>
        private static readonly int[][] AiSlotCombinations =
        {
            new[] { 1, 2, 3 },
            new[] { 1, 2, 4 },
            new[] { 1, 2, 5 },
            new[] { 1, 3, 4 },
            new[] { 1, 3, 5 },
            new[] { 1, 4, 5 },
            new[] { 2, 3, 4 },
            new[] { 2, 3, 5 },
            new[] { 2, 4, 5 },
            new[] { 3, 4, 5 },
        };

        /// <summary>
        /// **開始時に `Active`＋`Listed` にする AI スロット 3 つを、マスターシードから
        /// `Rng.DrawBelow` 1 回で選ぶ**。
        /// `StreamId.WorldGen`・鍵 0/0/0・`purposeId: 1`（`contracts/rng-keys.md` WorldGen 行。
        /// Harness 自身の `WorldGen` 使用は `purposeId: 0` のため衝突しない。**`StreamId` は
        /// 追加しない**——`WorldGen` は初期条件用にもとより予約されている）。
        /// 戻り値は昇順の 3 要素（スロット番号 1..5）——<see cref="AiSlotCombinations"/> の
        /// 該当行を防御的にコピーして返す（呼び出し側の変更が共有表に波及しないため）。
        /// 難易度・シナリオを引数に取らない（同じ `masterSeed` は常に同じ 3 社を選ぶ——決定論）。
        /// </summary>
        public static int[] InitialAiSlots(long masterSeed)
        {
            long idx = Rng.Rng.DrawBelow((ulong)masterSeed, StreamId.WorldGen, 0, 0, 0, 1, AiSlotCombinations.Length);
            return (int[])AiSlotCombinations[idx].Clone();
        }
        /// <summary>上場 3 社の発行済株式数（§2.5。`θ_max = 25%` が整数で割り切れる）。</summary>
        public const long AiListedShares = 12_000_000L;
        /// <summary>AI の自己資本比率 50%（§2.5。倒産を稀にするため保守的）。</summary>
        public const long AiEquityPct = 50;
        /// <summary>
        /// 初期流通比率 `φ_0 = 11,000,000 / 31,000,000 = 35.484%`（`docs/core/balance-sheet.md` §2.3）。
        /// **`φ_min = 25%`（同 §1 #62・［不可］）を満たす。**
        /// §2.5 は AI の流通比率を規定していないため、本書が持つ唯一の初期 `φ_0` を援用している。
        /// </summary>
        public const long FloatNum = 11_000_000, FloatDen = 31_000_000;

        // ── `docs/core/economy.md` §4.1（需要）──────────────────────────────────────────
        public const long NationalDemand = 20_000_000L;
        /// <summary>`κ_m`（全国比・百分率）。CORE／RING／PORT／BELT／VALE／FARN。</summary>
        private static readonly long[] KappaPct = { 28, 20, 17, 15, 12, 8 };
        /// <summary>セグメント構成比 P 20%／S 50%／V 30%。</summary>
        private static readonly long[] SegPct = { 20, 50, 30 };

        /// <summary>
        /// 加入者を `κ_m` 比でマーケットへ、構成比でセグメントへ配る（端数は最後のセル）。
        /// AI の開始配分と <see cref="EstablishedStart"/> の自社が同じ配り方を使う。
        /// </summary>
        internal static void PlaceSubscribers(WorldState s, int c, long total)
        {
            long placedM = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long inM = m == Dim.Markets - 1 ? total - placedM : total * KappaPct[m] / 100;
                placedM += inM;
                long placedS = 0;
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    long v = seg == Dim.Segments - 1 ? inM - placedS : inM * SegPct[seg] / 100;
                    placedS += v;
                    s.SubN[WorldState.IdxCMS(c, m, seg)] = v;
                }
            }
        }

        /// <summary>初期免許の残存ティック（§2.7「残存 40 ティック」）。</summary>
        public const int InitialLicenseTerm = 40;
        /// <summary>初期免許のマイルストーン: `t = 8` に `cov` 45%（§2.7・`docs/core/game-design.md` §3 phase 0）。</summary>
        public const int MilestoneTick = 8;
        public const long MilestoneCovBp = 4_500;

        /// <summary>
        /// **世代（#25 gen_perf・#26 gen_capex）を `docs/core/economy.md` §5.2 の漸化式で敷く。**
        /// <code>
        /// perf_1  = 1.00           perf_G  = perf_{G−1}·(1+u_G)   u_G ~ 一様(0.35, 0.75)
        /// capex_1 = C_new(G_0)     capex_G = capex_{G−1}·(1+v_G)  v_G ~ 一様(0.20, 0.55)
        /// </code>
        /// 鍵は `contracts/rng-keys` §1.4 の `Generation` ストリーム（key = 世代番号 G／0／0）。
        ///
        /// ### なぜ `Create` から切り出したか〔判定記録 88 §1.6〕
        /// **`#25`／`#26` を初期化していたのは `NewGameWorld` <u>だけ</u>で、
        /// `M2Fixture`・`M3Fixture`・`M3AuctionFixture` は全世代 0 のままだった。**
        /// `docs/core/economy.md` §4.5 の `genmix` は分母が `perf_{G_current}`・§4.5.1 (2) の `容量` は
        /// `cap_cell(G) = cap_base·perf_G/perf_{G_0}` を要求するため、**0 のままだと品質が計算できない。**
        /// **値を fixture 側へ複製すると drift する** ∴ **公開して同じ 1 か所を呼ばせる。**
        /// **新しい数値は 1 つも増えていない**（本メソッドは移動しただけである）。
        /// </summary>
        public static void InitGenerations(WorldState s, long masterSeed)
        {
            s.GenPerf[0] = Fx.One;
            s.GenCapex[0] = new Money(NetworkPhysics.CNewG0);
            for (int g = 1; g < Dim.Gens; g++)
            {
                ulong ru = Rng.Rng.Draw((ulong)masterSeed, StreamId.Generation, g + 1, 0, 0, 0, 0);
                ulong rv = Rng.Rng.Draw((ulong)masterSeed, StreamId.Generation, g + 1, 0, 1, 0, 0);
                // 一様(0.35, 0.75) と 一様(0.20, 0.55) を bp の整数格子で引く（浮動小数点を使わない）
                long uBp = 3_500 + (long)(ru % 4_001UL);          // [3500, 7500] bp
                long vBp = 2_000 + (long)(rv % 3_501UL);          // [2000, 5500] bp
                s.GenPerf[g] = new Fx(s.GenPerf[g - 1].Raw + Round.Floor(new Money(s.GenPerf[g - 1].Raw), uBp, 10_000).Raw);
                s.GenCapex[g] = s.GenCapex[g - 1] + Round.Floor(s.GenCapex[g - 1], vBp, 10_000);
            }
        }

        /// <summary>オークション周期 `T_au = 20`（`docs/core/politics-law.md` §10.1。`phase = t mod 20`）。</summary>
        public const int AuctionCycle = 20;
        /// <summary>`C-GEN`: 告知ティックの位相は `[10, 18]` に置けない（`docs/core/economy.md` §13.2 v1.4.6）。</summary>
        public const int GenPhaseForbiddenLo = 10, GenPhaseForbiddenHi = 18;
        /// <summary>`L_ann`（告知 → 切替）＝ **4 ティック**。`docs/core/balance-sheet.md` §1 **行 9**・区分［**不可**］。</summary>
        public const int LAnn = 4;
        /// <summary>
        /// 隣接世代の告知間隔 ＝ **20〜40 ティック**。
        /// **`docs/core/economy.md` §5.2 L809 と §13.2 が「5 世代／100〜200 ティック ⇒ 間隔 20〜40 ティック」と明記**している
        /// （要件 Q-4 のキャンペーン長からの帰結）。**`docs/core/balance-sheet.md` に較正表の行としては存在しない** → 判定記録 88 `DC-13`。
        /// </summary>
        public const int GenGapMin = 20, GenGapMax = 40;

        public static void InitGenerationSchedule(WorldState s, long masterSeed)
        {
            int prevAnn = 0;
            for (int g = 1; g < Dim.Gens; g++)
            {
                int ann = -1;
                // **棄却サンプリング**（`docs/core/economy.md` §13.2 v1.4.6）。採択率は許容 phase 11/20 ＝ **55%** ∴
                // 64 回すべて棄却される確率は `0.45^64 ≈ 6.4×10^-23`。**到達したら飽和させず例外**（A-3）。
                for (int attempt = 0; attempt < 64; attempt++)
                {
                    ulong r = Rng.Rng.Draw((ulong)masterSeed, StreamId.Generation, g + 1, 0, 2, 0, attempt);
                    int gap = GenGapMin + (int)(r % (ulong)(GenGapMax - GenGapMin + 1));   // [20, 40]
                    int cand = prevAnn + gap;
                    int phase = cand % AuctionCycle;
                    if (phase >= GenPhaseForbiddenLo && phase <= GenPhaseForbiddenHi) continue;  // C-GEN
                    ann = cand;
                    break;
                }
                if (ann < 0)
                    throw new InvalidOperationException(
                        $"InitGenerationSchedule: 世代 {g + 1} の告知ティックが 64 回の棄却で決まらない"
                        + "（docs/core/economy.md §13.2 は採択率 20% 未満をカレンダー設定エラーとする）");

                // FR-210: 隣接世代交代の間隔 > W+K = 7。間隔の下限が 20 なので構造的に満たす。
                s.GenAnnTick[g] = new TickIndex(ann);
                s.GenSwTick[g] = new TickIndex(ann + LAnn);
                prevAnn = ann;
            }
        }

        /// <summary>
        /// **`#12 N`（需要総量）を `docs/core/economy.md` §4.1 の `κ_m` × セグメント比で敷く。**
        /// 全国 `Σ N = 20,000,000`（`docs/core/economy.md` §15.2・`docs/core/balance-sheet.md` §1.3 **行 30**）。端数は最終セグメントへ。
        ///
        /// ### なぜ `Create` から切り出したか〔判定記録 88 `DC-11`〕
        /// **`M2Fixture` は 18 セル全部に一律 `2,000,000` を置いていた ＝ 総需要 36,000,000**
        /// で、**正本の 20,000,000 の 180%**である（`docs/core/economy.md` §15.2 との食い違い）。
        /// `T4` が加入者を動かさなかった頃は害が出なかったが、
        /// **選択関数を入れると「浸透率 31% の埋まっていない市場」に見え、加入者が急伸する。**
        /// ∴ **fixture にも正本と同じ 1 か所を呼ばせる。**新しい数値は 0 個。
        /// </summary>
        /// <summary>
        /// 選抜 AI の<paramref name="rank"/>（0 始まり。**スロット番号ではない**——選抜 3 社を
        /// 昇順スロット順に並べたときの<u>順位</u>。`InitialAiSlots` が返す配列の添字と同一）
        /// の投下資本。`docs/core/balance-sheet.md` §2.5 の基準値（`PlayerIpoIc` の <see cref="AiIcPct"/> 倍）を
        /// 難易度「AI 初期規模」（<paramref name="aiRatio"/>。`docs/core/game-design.md` §9.1 行 3）で倍する。
        /// **設備・現金の両方がここから導出される唯一の値**（`Create` 内の 2 箇所——設備配分
        /// ループと現金・負債ループ——が同じ結果を得るための共有点）。
        /// </summary>
        private static long AiIc(int rank, (long Num, long Den) aiRatio)
            => DifficultyParams.ScaleFloor(PlayerIpoIc / 100 * AiIcPct[rank], aiRatio);

        /// <summary>開始時の他社の網の稼働率の目標（80%。AI の混雑の増設が始まる境）。</summary>
        private const long AiStartLoadPct = 80;

        /// <summary>
        /// 他社の設備の投下資本 <paramref name="equipIc"/> を市場に配る: まず各市場に稼働率 80% の容量を置き、残りで全市場の被覆を同じ率に広げる（総額は変えない）。
        /// 面積（必要セル数）の比だけで配ると、人口が密で面積の小さい m0 が稼働率 300〜500% で始まり、
        /// 現金のゲートが開いた期に溜まった混雑の増設が一度に出て最大手が未加入を先取りした（タスク 20261118-968f13f3）。
        /// 加入者を置いた後に呼ぶ。容量だけで総額を超えるときは容量の比で配る
        /// </summary>
        internal static void AllocateAiNetwork(WorldState s, int c, long equipIc, Span<long> shares)
        {
            Span<long> capNeed = stackalloc long[Dim.Markets];
            long capTotal = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long load = QualityIndex.Load(s, c, m);
                capNeed[m] = DivRound.NarrowToInt64(DivRound.Div((Int128)load * 100 * NetworkPhysics.CNewG0,
                    (Int128)AiStartLoadPct * QualityIndex.CapBase, Rounding.Ceiling), "AllocateAiNetwork.capNeed");
                capTotal += capNeed[m];
            }
            if (capTotal >= equipIc)
            {
                long placed = 0;
                for (int m = 0; m < Dim.Markets; m++)
                {
                    shares[m] = m == Dim.Markets - 1 ? equipIc - placed
                        : DivRound.NarrowToInt64(DivRound.Div((Int128)equipIc * capNeed[m], (Int128)capTotal, Rounding.Floor), "AllocateAiNetwork.scaled");
                    placed += shares[m];
                }
                return;
            }
            // Σ max(容量, 被覆 cov の局) ≤ equipIc を満たす最大の cov を二分で求める
            long lo = 0, hi = Fx.OneRaw;
            while (lo < hi)
            {
                long mid = lo + (hi - lo + 1) / 2;
                long sum = 0;
                for (int m = 0; m < Dim.Markets; m++)
                {
                    long cov = NetworkPhysics.RequiredEquipRawFor(mid, m);
                    sum += cov > capNeed[m] ? cov : capNeed[m];
                }
                if (sum <= equipIc) lo = mid; else hi = mid - 1;
            }
            long total = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long cov = NetworkPhysics.RequiredEquipRawFor(lo, m);
                shares[m] = cov > capNeed[m] ? cov : capNeed[m];
                total += shares[m];
            }
            shares[Dim.Markets - 1] += equipIc - total;   // 二分の端数（総額を保つ）
        }

        /// <summary>セル (m, seg) の初期加入可能総数（端数は最後のセグメント）。</summary>
        public static long InitialDemand(int m, int seg) => InitialDemand(m, seg, 100);

        /// <summary>国の大きさ <paramref name="scalePct"/>（<see cref="WorldState.DemandScalePct"/>）を掛けたセル (m, seg) の初期加入可能総数。</summary>
        public static long InitialDemand(int m, int seg, int scalePct)
        {
            long popM = NationalDemand * scalePct / 100 * KappaPct[m] / 100;
            if (seg < Dim.Segments - 1) return popM * SegPct[seg] / 100;
            long placed = 0;
            for (int g = 0; g < Dim.Segments - 1; g++) placed += popM * SegPct[g] / 100;
            return popM - placed;
        }

        /// <summary>
        /// `N̄_{m,g} = 1.6 × 初期値`（`docs/core/economy.md` §4.1・［確定］）。初期値は定数と国の大きさ（保存の欄 #135）から毎回導けるため
        /// 保存の型には持たない（<see cref="DemandGrowth"/> が読む）。
        /// </summary>
        public static long DemandCap(int m, int seg) => InitialDemand(m, seg) * 16 / 10;

        public static long DemandCap(WorldState s, int m, int seg) => InitialDemand(m, seg, s.DemandScalePct) * 16 / 10;

        public static void InitDemand(WorldState s)
        {
            for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                    s.N[WorldState.IdxMS(m, seg)] = InitialDemand(m, seg, s.DemandScalePct);
        }

        public static WorldState Create(long masterSeed, Difficulty difficulty) => Create(masterSeed, difficulty, 100, 100);

        /// <summary>
        /// 他社 3 社の規模（加入者と投下資本）を <paramref name="aiScalePct"/>、国の大きさを <paramref name="demandScalePct"/> 倍にして作る。
        /// 始まりの状態（<see cref="EstablishedStart"/>）だけが 100 以外で呼ぶ。
        /// </summary>
        internal static WorldState Create(long masterSeed, Difficulty difficulty, int aiScalePct, int demandScalePct)
        {
            (long Num, long Den) capitalRatio = DifficultyParams.FoundingCapital(difficulty);
            (long Num, long Den) creditRatio = DifficultyParams.CreditLine(difficulty);
            (long Num, long Den) aiBase = DifficultyParams.AiInitialScale(difficulty);
            (long Num, long Den) aiRatio = (aiBase.Num * aiScalePct, aiBase.Den * 100);

            var s = new WorldState
            {
                MasterSeed = masterSeed,
                DemandScalePct = demandScalePct,
                Tick = new TickIndex(0),
                Phase = new Phase(0),
                Difficulty = difficulty,
                Regime = Regime.IND,          // §2.7（33 PL-1a）
                Stage = Stage.Founding,
                NextEntityId = 1,
                CurrentGen = 0,
            };

            // ── 会社（プレイヤー 1 ＋ AI 最大 5〔選抜 3・参入プール 2〕。上場は選抜 3 社）────────────────────────────
            // **`aiSlots` は昇順 3 要素（スロット番号 1..5）**。非選抜の 2 スロットは
            // `Active = false` のまま残り、`AuctionAnnounce.MaybeSpawnEntrant` の参入プールになる
            // （初期非上場 AI は存在しない——初期非上場だった旧 AI-4 行は削除済み）。
            int[] aiSlots = InitialAiSlots(masterSeed);
            for (int c = 0; c < Dim.Companies; c++)
            {
                bool isSelectedAi = Array.IndexOf(aiSlots, c) >= 0;
                s.CompaniesArr[c] = new Company
                {
                    Id = EntityIdAllocator.Next(ref s.NextEntityId),
                    Kind = c == 0 ? CompanyKind.Player : CompanyKind.Ai,
                    Listed = isSelectedAi,                        // 上場は選抜 3 社のみ（§2.5）
                    Active = c == 0 || isSelectedAi,
                    EntryTick = new TickIndex(0),
                };
                if (isSelectedAi)
                {
                    s.S[c] = AiListedShares;
                    long floatShares = AiListedShares * FloatNum / FloatDen;
                    s.FriendlyShares[c] = AiListedShares - floatShares;
                }
                s.AdBudget[c] = new Money(BusinessEconomy.AdBudgetDefaultBps);
                s.AdStock[c] = SubscriberChoice.BrandSteadyState;   // 業界平均の広告を続けた定常から始める（r7）
                s.PayoutRatio[c] = Fx.Zero;
            }

            s.DelegationParam[0] = Delegation.DelegationDefaults.CapexCapRatio;
            s.DelegationParam[2] = Delegation.DelegationDefaults.AdBudgetRatio;
            s.DelegationParam[3] = Delegation.DelegationDefaults.DividendPayoutRatio;
            s.DelegationParam[4] = Delegation.DelegationDefaults.GovBondTransferRatio;

            InitGenerations(s, masterSeed);

            InitDemand(s);

            // 世代交代の予定表（`#23`／`#24`）。**`InitGenerations` とは別に呼ぶ** ——
            // **`GenPerf`／`GenCapex`（世代の<u>性質</u>）は品質指数 `Q` に要るので fixture も要るが、
            // 交代の<u>予定表</u>は「時間が進む本物の世界」の性質である。**
            // `M2Fixture` は `CurrentGen = 2` 固定の会計検査用の世界であり、予定表を持たない。
            InitGenerationSchedule(s, masterSeed);

            // ── AI の加入者（§2.5。難易度「AI 初期規模」により <see cref="DifficultyParams.AiInitialScale"/>
            // 倍する。`docs/core/game-design.md` §9.1 行 3）。マーケットへは `κ_m` 比・セグメントへは構成比で配る ────
            // **`rank`（0..2）＝ 選抜スロットの昇順順位**（`aiSlots[rank]` が実スロット）。
            // 規模は選抜スロット昇順に §2.5 の上場 3 行を割り当てる——
            // 最小の選抜スロットが常に最大手（3.5M 行）になる。
            for (int rank = 0; rank < aiSlots.Length; rank++)
            {
                int c = aiSlots[rank];
                PlaceSubscribers(s, c, DifficultyParams.ScaleFloor(AiSubs[rank], aiRatio));
            }
            // 料金は全社が基準 ARPU から始める（`docs/core/balance-sheet.md` §1.3 #34）。プレイヤーは加入者 0 でも提示価格を持つ。
            for (int c = 0; c < Dim.Companies; c++)
            for (int m = 0; m < Dim.Markets; m++)
            for (int seg = 0; seg < Dim.Segments; seg++)
                s.P[WorldState.IdxCMS(c, m, seg)] = new Money(EconParams.ArpuBase);

            Span<long> shares = stackalloc long[Dim.Markets];
            for (int rank = 0; rank < aiSlots.Length; rank++)
            {
                int c = aiSlots[rank];
                long ic = AiIc(rank, aiRatio);
                long equipIc = ic * (100 - LicenseCapitalPct) / 100;
                AllocateAiNetwork(s, c, equipIc, shares);
                for (int m = 0; m < Dim.Markets; m++)
                {
                    long share = shares[m];
                    // 全額を初代（`gen = 0`）に置く。**世代を進める機構が無い**ため
                    // 上位世代へ配ると「誰も到達できない世代の設備」を最初から持つことになる。
                    s.EquipCost[WorldState.IdxCMG(c, m, 0)] = new Money(share);
                    s.Equip[WorldState.IdxCMG(c, m, 0)] = new Money(share);
                    s.Stations[WorldState.IdxCMG(c, m, 0)] = new Money(share);
                }
            }

            AddLicense(s, 1, band: 0, milestone: true);                       // プレイヤー
            for (int rank = 0; rank < aiSlots.Length; rank++)
                AddLicense(s, aiSlots[rank] + 1, band: rank + 1, milestone: false);

            // ── 勘定・現金・資本（借方正: 資産 ＋／負債・純資産 −）────────────────────
            int iCash = AccountInfo.Index(Account.A01_Cash);
            int iEquip = AccountInfo.Index(Account.A03_EquipmentCost);
            int iLic = AccountInfo.Index(Account.A05_LicenseIntangible);
            int iDebt = AccountInfo.Index(Account.L01_InterestBearingDebt);
            int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);

            MacroRates genesisRates = MacroRates.Compute(s);

            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                Money equipCost = Money.Zero;
                for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Gens; g++)
                    equipCost += s.EquipCost[WorldState.IdxCMG(c, m, g)];

                Money cash, debt, licenseValue = Money.Zero;
                if (c == 0)
                {
                    // §2.7。難易度「初期資本」により倍する（`docs/core/game-design.md` §9.1 行 1・2）。
                    cash = DifficultyParams.ScaleFloor(new Money(InitialCash), capitalRatio);
                    debt = Money.Zero;                             // D_0 = 0
                    s.InitialCreditRemaining[c] = DifficultyParams.ScaleFloor(new Money(InitialCreditLine), creditRatio);
                }
                else
                {
                    // 選抜 AI のみここへ来る（非選抜スロットは上のループで `Active = false`）。
                    // `rank` はスロット `c` の昇順順位——`AiIc`／`AiCashPct` の添字（`InitialAiSlots`
                    // 参照）。
                    int rank = Array.IndexOf(aiSlots, c);
                    long ic = AiIc(rank, aiRatio);
                    cash = new Money(ic / 100 * AiCashPct[rank]);
                    // KI-002: 免許分 ψ・IC（A-05）。equipIc は既に (100-ψ)% だけを設備へ計上済み
                    // （上の equipIc 計算）ため、残り ψ 分を免許無形資産として計上する。
                    // `ic - equipCost` で取るため二重の丸めを持ち込まない。
                    licenseValue = new Money(ic - equipCost.Raw);
                    // KI-1326 是正: 自己資本比率 50%（§2.5）⇒ 負債 ＝ 総資産の 50%（A-05 込み）
                    debt = new Money((equipCost.Raw + cash.Raw + licenseValue.Raw) * (100 - AiEquityPct) / 100);
                    s.InitialCreditRemaining[c] = Money.Zero;
                }

                s.Cash[c] = cash;
                s.Debt[c] = debt;
                s.Accounts[WorldState.IdxCA(c, iCash)] = cash;
                s.Accounts[WorldState.IdxCA(c, iEquip)] = equipCost;
                s.Accounts[WorldState.IdxCA(c, iLic)] = licenseValue;
                s.Accounts[WorldState.IdxCA(c, iDebt)] = -debt;
                Money paid = cash + equipCost + licenseValue - debt;   // I-1 を t=0 から閉じる
                s.Accounts[WorldState.IdxCA(c, iPaid)] = -paid;
                s.EquityPaid[c] = paid;
                s.Retained[c] = Money.Zero;

                // `#36 undrawn` ＝ t=0 時点の実行可能借入（`31`§6.1 L885 の完全式）。
                // 会計（`Accounts`・`EquityPaid`・`Retained`・`Debt`）が確定した直後に計算する
                // （`Equity`／`FixedAssets` はいずれも `s.Accounts` から導出するため）。
                s.Undrawn[c] = BusinessEconomy.AvailableBorrowing(s, c, genesisRates);
            }

            NetworkPhysics.RefreshCoverage(s);

            // ── マクロ・プール・世論 ────────────────────────────────────────
            s.Pool = new Money(Pool0);
            for (int i = 0; i < Dim.Opinion; i++) s.Opinion[i] = new Fx(Fx.OneRaw / 2);
            s.WageIndex = Fx.One;
            // **`c_t` は難易度の平均水準 `c̄`（`docs/core/game-design.md` §9.1 行 8）を中心に定常分布する**
            // （`BusinessEconomy.Macro` が平均調整 AR(2) として実装。標準は `c̄ = 0` のため
            // 既存の挙動と 1 ビットも変わらない）。世界の開始点はその平均そのもの（偏差 0）に置く。
            Fx cBar = EconParams.BpsToFx(DifficultyParams.CBarBps(difficulty));
            s.C = cBar;
            s.CPrev = cBar;
            s.Pi = EconParams.BpsToFx(EconParams.PiTargetBps);
            s.Z = Fx.Zero;

            RefreshRatings(s);
            Law.LicenseBooks.SeedFromAccounts(s);   // 会社の A-05 を保有中の免許の取得原価へ割り当てる
            // 開始時の借入にも 40 ティックの元利均等の返済予定を置く（economy.md §6.1。予定が無いと返済されず、現金と負債を両建てで抱え続けた・PL 裁定 answer-pbr2 の U1）
            LoanAmortization.ScheduleOpeningDebt(s);
            DepreciationSchedule.SeedFromAccounts(s);   // 開始の設備は新品として 40 期に配る
            return s;
        }

        private static void RefreshRatings(WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                s.RatingArr[c] = CreditRating.Compute(s, c);
            }
        }

        // ── シナリオプリセット（UI-12）────────────────────────────

        /// <summary>CashCrunch: 初期現金を60%に削減する比率。</summary>
        public const long CashCrunchCashNum = 60, CashCrunchCashDen = 100;
        /// <summary>FierceCompetition: AI初期加入者数を130%に拡大する比率。</summary>
        public const long FierceCompetitionSubNum = 130, FierceCompetitionSubDen = 100;

        public static void ApplyScenario(WorldState s, ScenarioPreset preset)
        {
            switch (preset)
            {
                case ScenarioPreset.CashCrunch: ApplyCashCrunch(s); break;
                case ScenarioPreset.FierceCompetition: ApplyFierceCompetition(s); break;
                case ScenarioPreset.Standard:
                default: break;   // 無変更（`Create`の戻り値をそのまま使う）
            }

            RefreshRatings(s);
        }

        private static void ApplyCashCrunch(WorldState s)
        {
            int iCash = AccountInfo.Index(Account.A01_Cash);
            int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);
            MacroRates rates = MacroRates.Compute(s);
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                Money oldCash = s.Cash[c];
                Money newCash = Round.Floor(oldCash, CashCrunchCashNum, CashCrunchCashDen);
                Money delta = oldCash - newCash;                 // 減少分（≥0）
                if (delta.Raw == 0) continue;
                s.Cash[c] = newCash;
                s.Accounts[WorldState.IdxCA(c, iCash)] -= delta;
                s.EquityPaid[c] -= delta;
                s.Accounts[WorldState.IdxCA(c, iPaid)] += delta;  // E-01 は借方正で負値のため+delta＝簿価を同額減らす
                s.Undrawn[c] = BusinessEconomy.AvailableBorrowing(s, c, rates);
            }
        }

        /// <summary>
        /// FierceCompetition: AI社の初期加入者数（`s.SubN`。マーケット×セグメント別）を130%に拡大する。
        /// 加入者数は元帳（`s.Accounts`）に属さず会計恒等式と無関係——設備・現金・被覆(`#20 cov`)は
        /// 対象外（加入者数のみを倍する設計）。
        /// </summary>
        private static void ApplyFierceCompetition(WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (c == Carrier.Core.Politics.AuctionValuation.PlayerSlot) continue;   // AI社のみ対象
                if (!s.CompaniesArr[c].Active) continue;
                for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    int idx = WorldState.IdxCMS(c, m, seg);
                    s.SubN[idx] = DifficultyParams.ScaleFloor(s.SubN[idx], (FierceCompetitionSubNum, FierceCompetitionSubDen));
                }
            }
        }

        /// <summary>
        /// 免許簿価比率 `ψ = 0.24`（`docs/core/balance-sheet.md` §1 行 35a）の百分率表現。
        /// `k_r` は同書 v1.2.7 で「設備＋周波数免許」へ再定義された ∴ **設備だけを積むときは `(1−ψ)`**。
        /// </summary>
        public const long LicenseCapitalPct = 24;

        private static void AddLicense(WorldState s, int holderId, int band, bool milestone)
        {
            s.Licenses.Add(new License
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Holder = new EntityId(holderId),
                Status = LicenseStatus.Active,
                Band = band,
                Gen = 0,
                Expiry = new TickIndex(InitialLicenseTerm),
                Tier = 1,
                GrantedTick = new TickIndex(0),
                VPubFrozen = new Money(1_000_000_000),
                Milestones = milestone
                    ? new[]
                      {
                          new Milestone
                          {
                              Deadline = new TickIndex(MilestoneTick),
                              TargetCov = Law.LicenseRules.BpToFx(MilestoneCovBp),
                              Met = false,
                          },
                      }
                    : Array.Empty<Milestone>(),
            });
        }
    }
}
