# 詳細設計 — 政治・法制度・オークション（Phase 4 実装仕様）

| 項目 | 内容 |
|---|---|
| 文書ID | docs/core/detailed-design/40-03-politics-law.md |
| 工程 | Phase 3（詳細設計）。**Phase 4 実装者が本書だけでコードを書けることを目標とする** |
| 独立レビュー | `docs/47-review-40-03.md`（v1.1.2 で条件付き合格・最終。残 3 条件は v1.1.3 で是正） |
| 制度上の正本 | **`docs/core/politics-law.md` v1.2.10** |
| 統合実行順序の正本 | **`docs/core/detailed-design-01-simcore-accounting.md` v1.1 §2.1**（`40-02` v1.1 の先例に倣い「**40-01 を正**」とする） |

---

## 0. 本書の位置づけと規律

### 0.1 責務

`docs/core/politics-law.md` が確定した制度を、**関数シグネチャ・状態遷移・擬似コード・検査点**の水準へ落とす。
**新しい制度判断を行わない。**

- **`docs/core/politics-law.md` から一意に従うもの** → 本書で確定し、導出根拠を併記する。
- **一意に従わないもの** → **§10 の疑義として登録し、実装既定値を勝手に置かない。**

> **工程規律**〔拘束的〕: **新設・改訂した機構を書くときは、その機構が読む状態フィールドの実在を、書いたその場で `docs/core/data-model.md` に対して検査する**（擬似コードが参照する `s.*` を全数列挙して突合）。§11 の逆引き（条文 → 実装）だけでは、逆方向（実装 → 状態）の欠落を捕まえられない（`docs/47` G-2.3）。
> **網羅性**: 正本の条文がまるごと存在しない欠落を検査可能にするため、§11 に「正本条文 → 本書の写像先」の逆引き表を持つ（`docs/47` B-1）。
> **消去型クローズの禁止**: 「存在しない／不要」という消去型のクローズを行わず、肯定型（正本の該当行を引用して実装する）のみを採る（`docs/47` F-1）。

### 0.2 入力版の実確認（ファイルの版数欄を直接開いた）

| 文書 | **実確認した版** | 本書との関係 |
|---|---|---|
| `docs/core/politics-law.md` | **v1.2.10** | 制度上の正本。**AUC-6b**（B-1 の裁定）・**REG-3 の義務者を全事業者と明文化**（DM-17） |
| `docs/core/architecture.md` | **v1.2.3** | **§4.2.2 に `[WriteSet]` 属性と呼び出しグラフ検査を新設**（D-4003-12 受理） |
| `docs/core/detailed-design-01-simcore-accounting.md` | **v1.1.3** | **統合実行順序（T0〜T18）と元帳 API の正本**（v1.1.3 は D-4003-15 に答えて §5.2 に受理規約 5 を足した軽微改訂で、T0〜T18・§4.1・§5.4 に変更無し） |
| `docs/core/detailed-design-02-market.md` | **v1.2.1** | M&A・株式市場側の接触面 |
| `docs/core/data-model.md` | **v1.1.11** | **D-4003-18 を判定済み（採択 3・棄却 2）。**#100 `extraordinary_pending` ＋ `License.sanction_entered_tick`／`violations_at_step4_entry` を採択。**99 フィールド** |
| `docs/core/balance-sheet.md` | **v1.2.8** | 勘定科目 **43 種**（**P-23 を新設**）・`WC_min` 基数・LIC-BS |
| `docs/core/economy.md` | v1.3.4 | 加入者・設備・capex スケジュール |
| `docs/core/game-design.md` | v1.1.8 | 小粒事象の型録（§11.2・§11.3） |

> 〔拘束的。`60-restructure/29` 部長裁定 5〕**本書は「他文書の現在の版数」を数値で保持しない。**上表の第 2 列は「ファイルの版数欄を直接開いて実確認した版」、第 3 列は「その版に対して内容を照合した結果」であり、再照合していない版数を書けば偽の完了宣言になる。照合した版数は各文書のヘッダ（`| 版 |` の行）を実測して確認する。「参照先が古い」のと「実測と称して事実に反する」のは別種の欠陥である。

### 0.3 パラメータの規律

> **較正待ちの量をコード中の literal にしてはならない。すべて `PoliticsParams` 経由で注入する。**

| 区分 | パラメータと値 |
|---|---|
| **確定値（`PoliticsParams` の既定値として転記する）** | `β=5.0`・`γ_bond=0.15`・`W=3`・`K=4`・`B=3`・`L=2`・`N=6`・`T_epoch=20`・`A=20`・`E=10`・`T_lic=40`・`T_review=4`・`N_lots` clamp 上限 3・`ρ_low=0.20`／`ρ_high=0.45`・`δ=0.08`・`α_opinion=0.25`・`τ=0.35`・`β_inc=0.20`・`β_fat=0.12`・レジーム 13 パラメータ表（§3.5）・**`τ₀=0.06`・`η_lab=2.0`・`τ_min=0.02`・`τ_max=0.30`・`σ₀=1.20`・`r_thr=0.95`・`γ_lab=1.5`・`p_cap=0.30`・`λ_labor=(0.0/+0.4/+0.1)`**（`docs/core/domains/politics-law/labor-and-ai-exit.md` §8）・`σ_reg=(−0.10/+0.25/0.00)`・`p_max^lobby=0.60`・`align=(1.00/0.75/1.15)`・裁定と審査の係数（§5.4・§5.5） |
| **うち C-LAB による再較正の対象** | **`τ₀`・`σ₀`・`p_cap` の 3 項のみ**（`docs/core/politics-law.md` LAB-4）。**`η_lab`・`γ_lab`・`r_thr` は較正対象ですらない** |
| **真に較正待ち（正本に数値が無い。literal 禁止）** | **`w_base`**（C-EMP）・**採用単価 `hire_unit_cost`**・**`κ₀`／`λ_c`／`λ_s`／`κ_max`**（C-κ・C-K）・`L_ref`（ロビイング）・`event_rate[f]`（小粒事象）・`μ_gen[]`（`docs/core/economy.md`） |

**難易度が変更してよいのは `τ_USO`・`tier_cov`・`ψ_fine` の 3 項のみ**（`docs/core/politics-law.md` PL-8。§9 CHK-14）。

### 0.4 実行モデル（`docs/core/detailed-design-01` v1.1 §1.1・§4.1 に従う）

`40-01` の 2 経路に接続する（`EffectBuffer` という型は無い。`docs/47` C-2）。

```csharp
// 本書の各段の入口。40-01 の Tick から呼ばれる
static void Step(WorldState s, in PoliticsParams P,
                 ref LedgerBuffer ledger,      // 記帳（40-01 §4.1）
                 ref List<GameEvent> events);  // UI・チュートリアル・実績（40-01 §5.4）
```

- **記帳は `Ledger.Post(ref ledger, new JournalEntry(Company, Account, Amount, Fs))` のみ。**
  **`Account` は必須である**（`docs/core/balance-sheet.md` §7 の 43 科目）。**現金系（A-01／A-02／A-11）は `Fs` 必須。**
- **乱数**は `Rng.Next(streamId, key0, key1, key2)` のみ。**`drawIndex` は本書の全抽選点で 0 固定。**

---

## 1. モジュール構成

```
Carrier.Core.Politics/
  PoliticsModule.cs        // §2 の各段の入口
  Auction/ AuctionEngine.cs, BidEligibility.cs, AiBidPolicy.cs, LotSupply.cs
  Licensing/ LicenseStateMachine.cs, LicenseGrant.cs, LicenseTransfer.cs, LicenseFees.cs
  Regulation/ UsoRules.cs, AccessRules.cs, SanctionLadder.cs, RemedyPlanner.cs,
              MaterialityGate.cs, RulingEngine.cs, MergerReviewEngine.cs
  Politics/ ElectionEngine.cs, RegimeTransition.cs, OpinionModel.cs, LaborModel.cs, LobbyEngine.cs
  Events/ MinorEventEngine.cs, BlackoutCalendar.cs, ExitEngine.cs
```

**`LicenseGrant` と `LicenseTransfer` を別型に分けるのは §4.6 の静的検査のためである。**

---

## 2. ティック段への割付 — **`40-01` v1.1 §2.1 を正とする**

`40-01` §2.1 が 4 文書にまたがる統合順序 **T0〜T18** を定める（`33` §11.2 の連番「段 2〜16」を本書の段番号に用いない。`docs/47` C-1）。労働・AI 退出・ブラックアウト再計算の 3 段は T6 の外にある。`EXT-1` は「現金が負」で判定するため、判定段が変わると同一シードで倒産する会社の集合が変わり、免許返還 → ロット数 → 決済価格 → S6 へ波及する（FR-114／FR-821・FR-932）——単一の正本が必要である。

### 2.2 本書が所管する段

| 段 | 内容（`docs/core/politics-law.md` §11.2 の段番号） | 関数 | 節 |
|---|---|---|---|
| **T6** | 集中指標・set-aside トリガ・世論・レジーム移行・規制手段（**33 第 2〜6 段**） | `Concentration` / `AuctionEngine.EvaluateTrigger` / `OpinionModel` / `RegimeTransition` / `UsoRules` / `AccessRules` | §3.2・§5.1・§6.2・§6.3 |
| **T7** | **労働**（33 第 7 段） | `LaborModel.Step` | §6.4 |
| **T8** | 免許義務判定・制裁ラダー・裁定・審査・ロビイング・選挙・**オークション**（**33 第 8〜14 段**） | `LicenseFees` / `SanctionLadder` / `RulingEngine` / `MergerReviewEngine` / `LobbyEngine` / `ElectionEngine` / `AuctionEngine` | §3〜§6 |
| **T12** | **AI の倒産判定・退出**（33 第 15 段） | `ExitEngine.Step` | §5.6 |
| **T14** | **ブラックアウト集合の再計算**（33 第 16 段） | `BlackoutCalendar.Recompute` | §8.4 |

**T8 内部の順序は `docs/core/politics-law.md` §11.2 の第 8〜14 段の相対順序を保つ**（免許義務 → 制裁 → 裁定 → 審査 → ロビイング → 選挙 → オークション）。
**オークションが免許義務・制裁より後にある**ため、当ティックに発行された免許は当ティックの義務判定・制裁判定の対象にならない。

---

## 3. オークションエンジン

### 3.1 フェーズの導出

```
phase(t) = t mod 20
通常オークション:  11 -> Announce | 15 -> CloseRegistry | 18 -> AcceptBids | 19 -> Settle
臨時オークション（AUC-17e。settle は phase 6）:
    settle-8 -> Announce（phase 18・前周期。ここで凍結）
    settle-4 -> CloseRegistry（phase 2）
    settle-1 -> AcceptBids（phase 5）
    settle   -> Settle（phase 6）
```

> **上表の `AcceptBids` はフェーズの名であり、§3.5 のルーチン（1 入札単位）とは別物**〔`60-restructure/29` 裁定 3〕。フェーズ単位の dispatch は `docs/core/politics-law.md` §11.2 の段 14（phase 15: 登録締切・名簿公開／phase 18: 入札受付／phase 19: 決済 → S6 → 免許発行）の写像で、フェーズ単位のハンドラは `AuctionEngine.Step`（§0.4・§2.2）。
> **phase 18 で誰が入札者を回すか**: `docs/core/politics-law.md` AUC-30／AUC-31（すべての AI がオークションに参加でき、参加は自動判定）により段 14 が全 AI について §3.8 を呼ぶ。反復順序は `EntityId` 昇順——決定性（FR-114・FR-821）のためだけに必要であり、各社の `b` は自社状態のみから、`CanSubmitBid` の条件も他社入札に依存せずに決まるため順序は結果に影響しない（実装側のプロパティ検査で固定）。乱数順は §3.8 の【禁止】が排除する。プレイヤーの入札は T1（`40-01` §5.2 受理規約 6）で先に `#77` へ載る。

- **臨時の予告**は滞留 3 枚到達ティックに即時（FR-401）。**開催は予告から 8 ティック以上後の最初の phase 6。**
- **告知（phase 18）・入札（phase 5）はブラックアウト内に落ちるが実行できる** —— BL-4 は (D-2) の対象を
  資本政策取引に限定する。**`ComputeBlackoutSet` に臨時の告知・登録・入札を加えてはならない**（事象は決済のみ）。
- **`t ≡ 18` では通常の入札受理と臨時の告知が併走しうる。** `active_lots[]` をオークション識別子で区画化し、
  `Settle` は区画ごとに独立に行う。

### 3.2 集中指標と set-aside トリガ（T6）

```
S_top   = max_i (subs_i / Σ_j subs_j)          // 全事業者・全国
HHI_nat = Σ_i (share_i × 100)^2                 // 0..10000

EvaluateTrigger(s, P):                          // AUC-23（ヒステリシス）
  T = P.T_share[s.regime]
  if not active:                                // 発火側は両脚ともベースライン相対化（AUC-23b・AUC-23c）
    sTopLeg = S_top >= T and S_top >= P.S_top_base + P.Δ_share
    hhiLeg  = HHI_nat >= P.T_HHI and HHI_nat >= P.HHI_base + P.Δ_HHI
    if sTopLeg or hhiLeg -> true
  else:          if S_top < T - 0.05 and HHI_nat < 2200 -> false   // 解除側は両脚とも絶対値のまま
```

**適用は phase 11 で凍結する**（AUC-25）。`Announce` 内で 1 度読み、以後そのオークションでは再参照しない。

### 3.3 告知（Announce）

```
Announce(s, P, ref ledger, ref events):
  band, gen = Calendar.BandOf(s.auction_index)
  v_pub   = floor(ComputeVpub(s, P, band, gen))              // §3.3.1。凍結時点で整数化
  ρ_open  = (s.setaside_trigger_active ? P.ρ_high : P.ρ_low) + P.Δρ[s.regime]
  res_open= ceil(ρ_open × v_pub)
  res_sa  = ceil(0.5 × res_open)                             // ★AUC-21（C-6 で追加）
  cap     = floor(P.β × v_pub)                               // AUC-9b。不活性な安全弁
  tier    = P.tier_cov[s.regime]
  k_build = ComputeKBuildout(s, P, band, tier)               // κ(cov,share) × v_pub × tierMult(tier)

  n_op    = CountActiveLicensedOperators(s)                  // ★status == Active のみ（m-6b）
  n_new   = clamp(n_op - 1, 1, 5)                            // AUC-4
  n_sa    = 0
  if s.setaside_trigger_active and s.entrants_used < 2:      // AUC-26b（下記の同値変形）
      n_sa = max(1, ceil(n_new × P.λ_SA[s.regime]))

  lots = []
  for i in 0 .. n_new-1:
      pk = (i < n_sa) ? SetAside : Open
      lots.add(Lot{ id=NewId(), band, gen, pool_kind=pk, v_pub,
                    reserve = (pk == SetAside ? res_sa : res_open),   // ★AUC-21
                    tier, k_buildout = k_build })

  // ★AUC-17（返還免許のロット化）—— **開放プールに加算する**
  n_ret = max(0, Stagnant(s, band) - CountCarried(s, band))          // 二重供出の禁止（下記）
  n_ret = min(n_ret, 5 - lots.count)                                 // AUC-17d「N_lots は最大 5 まで」
  for i in 0 .. n_ret-1:
      lots.add(Lot{ id=NewId(), band, gen, pool_kind=Open, v_pub,
                    reserve = res_open, tier, k_buildout = k_build })

  lots.addRange(RefreezeCarried(s, band, v_pub, res_open, res_sa, tier, k_build))  // AUC-5b
  // ★AUC-27c: 枠の適格（有効な免許を 1 枚以上持ち・世代 gen の免許を持たず・全国シェアが免許事業者の中で最も低い）を告知の期の値で固める。
  // 自社の枠（足した枠・繰越の枠・AUC-26 の枠）への入札資格は、この値を決済まで使う（順位が入れ替わっても変えない）
  s.late_entrant_gen = (SetAsideLotCount(s, band) > 0 and LateEntrantLive(s, gen)) ? gen : -1   // #150（-1 は枠なし。通常の決済の後にも -1 へ戻す）
  EnforceInvLotOnSupply(s, band)                                     // ★AUC-17d
  events.add(new AuctionAnnounced(s.t, lots, cap))

// ★AUC-17d（`docs/core/politics-law.md` L672-675）: 拡張後の N_open に対しても INV-LOT を成立させる
EnforceInvLotOnSupply(s, band):
  lim   = max(1, |{c : IsEligible(s, c, Open)}| - 1)
  open  = |{lot ∈ s.active_lots : lot.band == band and lot.pool_kind == Open}|
  if open <= lim: return
  // 「適格入札者数 − 1 を超える分のロットは当該回では供出せず、次回へ繰り越す」
  // 後から積んだ側（＝加算分）から落とす。AUC-17d が「返還免許は<u>これに加算され</u>…超える分は繰り越す」と
  // 新規供出分を基準に加算分を切る形で書いているため。
  for lot in (band の Open ロットを追加順の逆に走査) while open > lim:
      s.carried_lots.add(lot); s.active_lots.remove(lot); open -= 1
```

> **AUC-17d（`EnforceInvLotOnSupply`）**: AUC-4 の `clamp(…, 1, 5)` は新規供出分しか律さない。繰越ロット（AUC-5b）と返還免許（AUC-17）が積み上がると `N_open` が `適格者 − 1` を超え INV-LOT が破れる（実測: 200 ティック走行の t=131 で `N_open = 6 > 5`）。INV-LOT が破れると全員が落札でき、FR-402 の受入基準（連続 2 回の落札失敗で次世代移行が不能になること）が検証不能になる。
>
> **返還免許の `pool_kind` は `Open`**［導出］—— AUC-5b (iii) が「新規に供出されるロットの `pool_kind` のみを AUC-26／AUC-26b が決める」と定めており、返還免許は新規供出ではない。set-aside に入れると新規参入者が他社の違反で戻った免許を半額で取得でき、AUC-21 の割引の趣旨から外れる。
>
> **二重供出の防止（`max(0, Stagnant − CountCarried)`）は保守側の選択**〔未決。判断者: 部長〕—— 返還免許は再付与されるまで `status ∈ {Returned, Revoked}` のままなので、ロット化した免許が売れ残って繰越に入ると「滞留免許」と「繰越ロット」の両方から供出されうる。正本は §3.4「0 者は繰越（AUC-5b）」と AUC-17c「滞留する」を併記しており一意に定めていない。供給が過少になることはあるが過大にはならない（過大は INV-LOT を破り FR-402 を壊すため非対称に重い）。一意化には正本側の追記が要る。

> **AUC-26b**: 参入枠を使い切ったら `N_SA = 0`（適格者の有無は phase 15 まで確定しないが `N_SA` は phase 11 で凍結される）。
> **AUC-27 の適格者は `ever_held_license == false` の会社**で、既存の全社は恒に `true`。例外の AUC-27c の自社は `N_SA` の外で 27c が 1 枚足すので、
> **`N_SA` の判定は `entrants_used < 2` だけで決まる。**
> **【依存条文の明示。`docs/47` N-m7】**上の「既存の全社は恒に `true`」は **`docs/core/politics-law.md` EXT-8**
> （**33:2610-2611**「**参入社は参入時点で set-aside ロット 1 枚を落札した状態**から始まり、
> 当該ロットの義務ティア（最低）に従って建設を開始する」）**に依存する** ——
> **参入社も参入と同時に免許保持者になる**ため、`ever_held_license == false` の会社が以後残らない。
> **∴ 本同値変形は EXT-8 を根拠として引いたうえで成立する**（依存条文を示さずに「新しい判断ではない」と断言しない）。

#### 3.3.1 `ComputeVpub`（`docs/core/domains/politics-law/auction.md` §2.5.1b）

```
arpu_rival = MA4( Σ_{i≠player}(arpu_i × subs_i) / Σ_{i≠player} subs_i )   // ★プレイヤー除外
arpu_ref   = max(arpu_rival, s.macro.arpu_index)                          // 外生系列で床を張る
V_pub      = Σ_{m∈対象} POP_m × arpu_ref × P.μ_gen[gen] × (T_lic/4) × P.δ
             // ★対象 ＝ 全 6 マーケット（docs/core/domains/politics-law/auction.md §2.5.1 の定義・24 裁定 1）。プレイヤー・ロット非依存の定数集合。Σ POP_m ＝ 全国人口
             // ★POP_m の束縛（29 部長裁定 2）: POP_m = Σ_g s.N[m, g]（docs/core/data-model.md #12 N[market, segment]「加入可能総数」）。
             //   正本は docs/core/economy.md §8.1.1。同 §8.1.1 の規則 BC-1（AI 義務 capex の按分）と同一の束縛でなければならない［拘束的］
```

**規律 X-1**: `player` を集計から除外することが唯一の関門。**§9 CHK-07 が実行時に検査する。**

#### 3.3.2 繰越ロットの再凍結（`docs/core/politics-law.md` AUC-5b）

```
RefreezeCarried(s, band, v_pub, res_open, res_sa, tier, k_build):
  for old in s.carried_lots.where(band == band):             // D-4003-9
      yield Lot{ id = NewId(),                               // 新規発番・旧ロットは破棄
                 band = old.band, gen = old.gen,
                 pool_kind = old.pool_kind,                  // ★AUC-26 の再決定対象にしない
                 v_pub, reserve = (old.pool_kind == SetAside ? res_sa : res_open),
                 tier, k_buildout = k_build }
```

### 3.4 登録締切（CloseRegistry）と **AUC-6**

```
CloseRegistry(s, P, ref events):
  for pool in [Open, SetAside]:
      eligible[pool] = s.companies.where(c => IsEligible(s, c, pool)
                         && (c == Player || IsRegistered(s, P, c, first_lot[pool])))   // AUC-2: AI は b_i ≥ R で受理条件を満たす社
  events.add(new BidderRosterPublished(eligible))            // AUC-2。名簿のみ公開（入札額は非公開）

  // ★★ AUC-6（単独入札者局面）— docs/core/politics-law.md v1.2.9 AUC-6b の再凍結 ★★
  if eligible[Open].count == 1 and NationalShare(s, sole) >= P.T_share[s.regime]:   // 単独入札者の全国シェアが T_share 以上のときだけ（AUC-6。未満は告知の R と義務ティアのまま売る）
      for lot in s.active_lots.where(pool_kind == Open):
          ρ_hi   = P.ρ_high + P.Δρ[s.regime]
          lot.reserve    = ceil(ρ_hi × lot.v_pub)                        // V_pub は再評価しない
          old_mult       = P.tierMult[lot.tier]
          lot.tier       = ObligationTier.High                           // 最上位へ
          lot.k_buildout = lot.k_buildout × P.tierMult[High] / old_mult   // 係数比のみ適用
      events.add(new SoleBidderRepricing(...))               // UI に明示（黙って値を変えない）
  // 0 者の場合は AUC-6 に該当しない。当該ロットは繰越（AUC-5b）

IsEligible(s, c, pool):
  // ★★【INV-SA。規則であって派生ではない】無条件・最優先で落とす★★
  if pool == SetAside and c == player: return LicensedWithoutGen(s, gen) and (gen == s.late_entrant_gen or LateEntrantLive(s, gen))
                                                           // INV-SA の唯一の例外（AUC-27c）。免許の条件（有効な免許 1 枚以上・世代 gen の免許なし）は毎回今の状態で見る。
                                                           // 固めるのは最小のシェアの判定だけで、通常の告知で固めた世代（#150・下の Announce）は決済まで保つ。LateEntrantLive は今のシェアでの判定で、告知と臨時の繰越の枠が使う
  if pool == SetAside: return s.companies[c].ever_held_license == false   // AUC-27
  else:                return s.companies[c].ever_held_license == true    // プール排他（AUC-7）
  // 併せて資格停止中でないこと（s.tick ≤ bidder_suspended_until[c] なら false・AUC-8c ③）
```

> **INV-SA は規則であって派生ではない**（`docs/core/politics-law.md` AUC-27「プレイヤー会社は、免許の保有状況にかかわらず、いかなる局面でも set-aside の適格者になりえない」）。`ever_held_license == false` だけで判定すると、キャンペーン開始直後（プレイヤーが未取得）にプレイヤーが `R_SA ＝ 0.5 × R` の半額 set-aside に適格になり、攻撃 A-17 が初期局面で開く。
> 〔拘束的・一般形〕**上位が「規則」と定めたものを下位が「派生」で実装すると、上位の意図が消える。**派生を残したまま条件を足すのではなく、規則として書く（条件を足す形では、次の改訂で派生側の条件が変わったときに規則が再び失われる）。

> **AUC-6 の再凍結が phase 15 である根拠**（`docs/core/politics-law.md` AUC-6b）: 適格入札者数は phase 15 まで確定しない。
> **名簿公開と同一ティックであるため、プレイヤーは「自分が唯一の入札者である」ことと「価格・義務が上がった」ことを同時に知る（単独入札者の全国シェアが T_share 以上のとき。未満なら上がらない）。**
> 入札は phase 18 であり **3 ティックの猶予**がある。**`V_pub` を再評価しないため規律 X-1 は無傷。**

### 3.5 入札受理（AcceptBids）

```
ComputeBidCapacity(s, c, P):                                 // AUC-31
  cash    = s.cash[c]
  undrawn = s.credit_line_max[c] - s.debt_drawn[c]
  wc_min  = 2 × CashOpex(s, c, t)                            // AUC-31（4 ティック × 0.5 の代わり）・★AUC-31b: 現金支出性のある営業費用のみ
                                                             //   docs/core/balance-sheet.md v1.2.8 §7.7: P-02+P-03+P-04+P-05+P-18+P-23（USO 拠出）
                                                             //   非現金 P-06／P-07 を含めない
  commit  = CommitFrom(s.capex_orders, c, s.t)               // docs/core/data-model.md §2.7b
  return cash + undrawn - wc_min - commit                    // AUC-32: 金融資産は算入しない

CommitFrom(orders, c, t) =                                   // L_capex=2・支払 50/30/20
    Σ_{o.company==c} ( o.order_tick == t-1 ? 0.20×o.amount : 0 )
                   + ( o.order_tick == t   ? 0.50×o.amount : 0 )

UnpaidInstallments(orders, c, t) = CommitFrom(orders, c, t)  // ★m-3: 同一式（当ティック以降 2 ティック分）
FreeCash(s, c) = s.cash[c] - UnpaidInstallments(s.capex_orders, c, s.t)   // AUC-8b-2

CanSubmitBid(s, c, lot, b, P):
  if not IsBidPhaseFor(s, lot):                        reject(NotBidPhase)  // ★AUC-3（入札の受理窓）
  if s.bids[c] != 0:                                   reject(AlreadyBid)   // ★M-3: 単位需要（AUC-7）
  if not IsEligibleForLot(s, c, lot):                  reject(NotEligible)  // AUC-7・7b・27・27c（同じ帯域・世代を持つ社も不適格）
  if b < lot.reserve:                                  reject(BelowReserve) // AUC-8
  if c == player and b > s.bid_cap[c]:                 reject(AboveSelfCap) // FR-408。B̄ は docs/core/data-model.md #78 ＝ プレイヤーの事前内部決定（41 L680）。AI の自己上限は AUC-35 の式そのもの（24 裁定 2）
  if b > ComputeBidCapacity(s,c,P) - DutyBuildout(s,c,lot):   reject(NoCapacity)   // AUC-36（関所は K_duty・RA-5・AuctionBidding.cs と同じ）
  if ceil(P.γ_bond × b) > FreeCash(s, c):              reject(NoBondCash)   // AUC-8b
  accept
```

> **★二重控除の禁止（`docs/core/politics-law.md` AUC-8b-2）**: `C_i` と `FreeCash` は**いずれも `s.cash[c]` を起点に独立に計算する。**
> **一方の出力を他方の入力にしてはならない**（同じ installment を 2 回引くことになる）。
> `40-01` の CS-1（capex 発注上限）も同型であり、3 者は互いの出力を参照しない。**§9 CHK-16。**

**受理の副作用 —— `s.bids[c]` の記録と保証金の拘束（記帳）**（`60-restructure/26` §6.1 F-1・裁定 2 ③）:

> **`CanSubmitBid` は受理<u>判定</u>のみを行い、状態を書かない**（`40-01` §5.2 規約 1「`Validate` は副作用を持たず、
> `Apply` は `Validate` が通ったものにしか呼ばれない」）。**受理判定と状態の書き込みを同じ場所に置かない。**
> **`s.bids[c]` への記録と保証金の拘束は、受理された入札に対してのみ行う<u>適用</u>**であり、**下の 1 経路に一元化する**
> （裁定 2 ③「AI・プレイヤーで分岐させない」）。

```
AcceptBids(s, c, lot, b, P, ref ledger, ref events):        // 呼び出しは CanSubmitBid が真のときのみ。内部に AI／プレイヤーの分岐を持たない
  bond      = ceil(P.γ_bond × b)                            // AUC-8b
  s.bids[c] = b                                             // ★docs/core/data-model.md #77 bids[company]。AlreadyBid（上記）が読む唯一の書き手
  Ledger.Post(ref ledger, new JournalEntry(c, Account.A_02,  bond, FsCode.XFER));  // 拘束現金 +（#76 bid_bond_locked）
  Ledger.Post(ref ledger, new JournalEntry(c, Account.A_01, -bond, FsCode.XFER));  // 現金 −
  events.add(new BidAccepted(c, lot))                       // ★AI 経路もここで発行する（§3.8 は自前で発行しない）
                                                            //   ★入札額 b を載せない（AUC-39）
```

> **`BidAccepted` に確定前の入札額 `b` を載せてはならない** —— ①`docs/core/detailed-design-01` §5.4［拘束的］「`GameEvent` に `[NonDisclosure]` の値を載せない」②`docs/core/politics-law.md` AUC-39「入札確定前、他者の入札額・`V_i`・`C_i` の正確値は UI・ログ・セーブ可視領域のいずれにも存在してはならない」③§9 CHK-15。本行は AI 経路でも発行されるため、載せれば他社の確定前入札額が UI に出る。発行後の公開は AUC-40（落札者一覧と決定価格のみ）を `AuctionResult` が担う。

> **AUC-3（入札の受理窓）**: 入札は `t ≡ 18 (mod 20)` の 1 回のみ（臨時は AUC-17e により phase 5）。ロットは phase 11（`Announce`）から phase 19（`Settle`）まで `active_lots` に居るため、フェーズを検査しないと phase 12〜17 の `C-16 SubmitBid` が受理され、(a) 拘束が phase 18 以外で `#76` に載り §9 CHK-06(i) が発火して緊急セーブと安全停止に至る（UI が正当と見せる操作でハードストップ）(b) phase 15 の AUC-6b 再凍結より前に入札が確定し、`AlreadyBid` により引き上げ後の `R`・`K_buildout` を見て入札し直せなくなる。
>
> ```
> IsBidPhaseFor(s, lot):   // 当該ロットが属するオークションの入札受付フェーズか
>   通常: phase == 18 かつ lot.band == BandOf(s.auction_index)
>   臨時: phase == 5  かつ s.extraordinary_pending[lot.band]
> ```
> 区画キーが `band` であることの根拠は §3.6 の注記と同じ（INV-BAND ＋ AUC-17 ＋ §3.9 により、同時に走る 2 つのオークションは必ず別帯域である）。

**呼び出し元は次の 2 つだけである。いずれも `CanSubmitBid` を通った後にのみ呼ぶ**:

| 入札者 | 呼び出し元 | ティック順 | 根拠 |
|---|---|---|---|
| **プレイヤー** | **`C-16 SubmitBid` の `Apply`**（`docs/core/detailed-design-01` **§5.2 受理規約 6**） | **T1（コマンドの適用）** | **状態を変更しうる操作は `ICommand` に一本化され集合は閉じている**（`docs/core/architecture.md` **§4.2**）。**コマンドの受理・適用の所管は `docs/core/detailed-design-01` §5.2**（同書 §5.2 の `Validate`／`Apply` 契約、および同節「コマンド受理は `docs/core/architecture.md` §4.2 により本書の所管である」）。**`docs/core/data-model.md` §7 が所管するのは「どのコマンドが存在するか」**（同書 §0.2「本書が置くのは型・分類・構造・ID 規則であり、値ではない」）であって適用の中身ではない |
| **AI** | **§3.8 `AiBidPolicy.Submit`** | **T8**（`docs/core/detailed-design-01` §2.1） | **AI 入札はコマンドではない**（`docs/core/data-model.md` §7.2 は**プレイヤー操作コマンド**の目録）。∴ T1 を通らず、オークション段で本ルーチンを直接呼ぶ |

> **`s.bids[c]` の書き手は本ルーチンただ 1 つ**（`60-restructure/26` §6.1 F-1）。書き手が無ければ `AlreadyBid` は恒に偽で、`docs/47` M-3（AUC-7 単位需要）の是正は効かない。**exploit の観点**: 二重入札と保証金の二重ロックは会計の恒等式を素通りする——拘束は `FsCode.XFER`（A-01 → A-02 の振替）であり、`docs/core/data-model.md` I-2／I-5 の現金写像 `Σ_company(#28 cash ＋ #76 bid_bond_locked) ＋ #48 pool` は振替では動かない。NFR-012 の恒等式は閉じたまま `cash` だけが負に振れ、AUC-8b（`γ_bond × b ≤ FreeCash`）が事後的に破れる。捕まえうるのは INV-BOND ＝ §9 CHK-06 という専用検査だけである。「恒等式が閉じていること」は本欠陥の反証にならない。
> `AcceptBids` の引数は 1 入札単位——コマンド列のループは `docs/core/architecture.md` §4.2 により `docs/core/detailed-design-01`（T1）の所管であり、本書がコマンド列を回すことはできない。`CashLocked` は再導入しない（拘束は上の `Ledger.Post` 2 行が表す）。

> **`s.bids` は `Settle` の末尾で消去する**〔`60-restructure/29` 裁定 1〕。消去が必要なこと自体は正本から一意に従う——①`docs/core/politics-law.md` AUC-7「1 事業者は 1 オークションにつき最大 1 個の入札」（`AlreadyBid` の射程は 1 オークション）②AUC-3「結果確定まで変更できない」（終端は phase 19 の決済）③`data/gamestate-catalog` #77「当該オークションの入札額」。消去点は §3.6 `Settle` の末尾（保証金解放ループの後・プール別ループの外）。`Announce`／`CloseRegistry` での初期化は採れない——§3.1「`t ≡ 18` では通常の入札受理と臨時の告知が併走しうる」＋ T1（プレイヤーの入札）は T8（臨時の Announce）より前であるため、同一ティックで記録された通常入札が消える。ティック印を併置する案は状態の新設を要し、より重い。

> **CHK-06 の測点は `docs/core/data-model.md` §8 の検査タイミング**〔裁定 2〕。`docs/core/data-model.md` §8／`contracts/cross-domain-invariants` の INV-BOND 行は「コード検査（静的）＋決済後の全ティック検査」であり「毎ティックの T8 終端」ではない。`docs/core/politics-law.md` T2-2d2 も「決済後の状態に `b_i` に比例する残存項が無いこと」。AUC-8b「拘束は phase 18 から phase 19 の決済完了まで」により「オークションティック」は 1 ティックではない。`docs/core/detailed-design-01` §2.1.1【拘束的】「勘定残高が動くのは T15 のみ」より、T8 終端の `bid_bond_locked` は phase 18 で恒に 0（拘束を検出できない）・phase 19 で恒に `bond`（正常系で必ず偽陽性）——旧 CHK-06 は測点の位相が 1 段ずれており検査として機能していなかった。新しい形は §9 CHK-06。（`docs/47` R-9 の「CHK-06 は T8 終端へ正しく再写像」判定は部長承認のもとで見直し済み。）

> **フェーズ単位 dispatch と `AcceptBids`**〔裁定 3〕: フェーズ単位 dispatch は `docs/core/politics-law.md` §11.2 段 14 の構造そのもので、ハンドラは `AuctionEngine.Step`（§0.4・§2.2）。`AiBidPolicy.Submit` の呼び出し元は段 14（AUC-30／AUC-31: 全 AI が自動参加・参加は自動判定）。反復順序は `EntityId` 昇順（決定性のためだけに必要。結果には影響しない）。詳細は §3.1 の注記。

**`FsCode.XFER` が必須である**（`docs/core/data-model.md` 裁定 C-3・`40-01` §4.1）。

### 3.6 開札・決済（Settle）

```
Settle(s, P, ref ledger, ref events):
 for pool in [Open, SetAside]:                               // AUC-12: 別建てで同じ規則
   lots  = s.active_lots.where(pool_kind == pool)
   if lots.isEmpty: continue                                 // ★N-m3: 当該プールは不成立（下の束縛の前提）
   reserve = lots[0].reserve                                 // ★N-m3: プール内のロットは reserve が同値（下記）
   valid = s.bids.where(b => IsEligibleForLot(lots[0]) and b >= reserve)   // AUC-7b (3) も決済で見る
   n     = lots.count
   n_eff = n                                                 // INV-LOT は告知と供出で成立させ、決済では削らない（AUC-5）
   // 落札者の無いロットと決済不能で戻ったロットは AUC-5b で次回再凍結
   sorted  = valid.sortDesc(b, tie: TieBreak)                // AUC-10
   winners = sorted.take(n_eff)
   priced  = (sorted.count > n_eff) ? min(sorted[n_eff].b, cap) : reserve
   P_clear = max(reserve, priced)                            // AUC-9

   if priced == cap and cap < sorted[n_eff].b:
       events.add(new Diagnostic("CAP_BOUND", ...))          // ★C-BETA 較正不足の警報（§3.6.1）

   for i in 0 .. winners.count-1:                            // ★N-m3: 落札者 i にロット lots[i] を割り当てる
       w = winners[i]; lot = lots[i]                         //   （winners.count ≤ n_eff = n = lots.count）
       if s.cash[w] < P_clear:                               // ★C-7: 決済不能ならデフォルト処理へ
           OnSettlementFailure(s, w, lot, ref ledger, ref events); continue;   // §3.7
       // 落札代金: 免許を無形固定資産に計上（docs/core/balance-sheet.md §8.1）
       Ledger.Post(ref ledger, new JournalEntry(w, Account.A_05,  P_clear, FsCode.S6));
       Ledger.Post(ref ledger, new JournalEntry(w, Account.A_01, -P_clear, FsCode.S6));
       GrantLicense(s, lot, w, ref events);                  // §4.3（★この経路のみ）
       if w != player:                                       // ★24 裁定 1: AUC-38 の射程は AI 落札者（docs/core/domains/politics-law/auction.md §2.7.5 L992「AI が落札した場合」）
           RegisterBuildoutCommitment(s, w, lot, ref events); // ★C-5: AUC-38（下記）
       //   プレイヤーの規律は AUC-36（入札時）＋LIC-3（期限）＋REG-16/LIC-10（制裁）＋FR-887（非転売）が受け持つ。
       //   プレイヤーへの自動発注は FR-201（docs/core/requirements.md L506 の投資先選択権）に反し、40-01 T0 の CapexCap 検査（40-01 §5.2）を素通りする
   events.add(new AuctionResult(winners, P_clear));          // AUC-40: 落札者と決定価格のみ

 // ★★ 以下 2 つは **プール別ループの<u>外</u>** に 1 度だけ置く（裁定 1）★★
 // ★F-4: 没収（§3.7）が先・解放が後。デフォルト者は既に A-02 を 0 にしているため二重解放しない
 for c in allBidders.where(c => not Defaulted(c)):           // 保証金の解放（INV-BOND）
     bond_c = ceil(P.γ_bond × s.bids[c])                     // ★束縛: AUC-8b の逐語（§3.5 と同一式）
     Ledger.Post(ref ledger, new JournalEntry(c, Account.A_01,  bond_c, FsCode.XFER));
     Ledger.Post(ref ledger, new JournalEntry(c, Account.A_02, -bond_c, FsCode.XFER));

 for c in s.companies: s.bids[c] = 0                         // ★【部長裁定 1 ＝ OQ-B → B-1】
```

> **解放ループと `AuctionResult` はプール別ループの外に 1 度だけ置く。**内側に置くと両プールが非空のとき同一の保証金が 2 度解放され、`A-02` が負に振れ `A-01` が存在しない拘束から現金を得る。`FsCode.XFER` の振替であるため NFR-012 の恒等式は 1 本も落ちず、捕まえうるのは §9 CHK-06 だけである（二重解放を注入した陽性対照が CHK-06(i) で落ちることを実測）。
> **`bond_c ＝ ceil(γ_bond × s.bids[c])`** は `docs/core/politics-law.md` AUC-8b「入札保証金 ＝ γ_bond × b_i」の逐語で、§3.5 の拘束時と同一の式。**`s.bid_bond_locked[c]` を読み戻さないこと**［拘束的］—— 読み戻すと二重ロックが二重解放で辻褄が合ってしまい、CHK-06(ii) の厳密一致が意味を失う。

> **`lot` の束縛**（`docs/47` N-m3）: ①`reserve` はプール種別だけで決まる（§3.3・AUC-21）ので同一プール内で同値であり `lots[0].reserve` が代表する。②§3.3 は同一オークションの全ロットに `band`・`gen`・`v_pub`・`tier`・`k_buildout` を同一値で与え、§9 CHK-02（INV-BAND）が同一性を実行時にも検査する。∴ 同一プール内のロットは `id` 以外すべて同一であり、落札者とロットの対応づけは結果に影響しないため添字順（落札者 `i` ← `lots[i]`）を採る。

**タイブレーク**（AUC-10・決定的）: `(a) share 昇順 → (b) 直近 20 ティック以内に免許の付与（落札・更新）を受けていない者 → (c) EntityId 昇順`。

**★AUC-38（落札した `K_buildout` の `COMMIT_i` 計上。C-5）**:

```
RegisterBuildoutCommitment(s, w, lot, ref events):          // ★24 裁定 1 (1): 呼び出しは w != player のときのみ
  // 按分は docs/core/economy.md §8.1.1 規則 BC-1（AI 義務 capex のマーケット別按分）。本書は式を再掲しない。
  // 入力は本関数が走る時点の s（cov・N）と lot のみ。乱数は引かない（24 裁定 1 要件 (ii)）。
  K   = lot.k_buildout
  u   = [ m in Markets : FloorMul(Pop(s, m), One − s.cov[w, m]) ]   // 未カバー人口 u_{w,m,t}。Fx×Count→Count・切り捨て明示（41 §1.2）
  wt  = (Σ u > 0) ? u : [ m in Markets : Pop(s, m) ]                // 按分重み w_{w,·,t}（BC-1 の場合分け。満被覆時の退避）
  W   = Σ wt                                                        // > 0（BC-1 の場合分けが保証）
  q   = [ m : (Int128)K * wt[m] / W ]                               // 整数除算（切り捨て）
  rho = [ m : (Int128)K * wt[m] − q[m] * W ]                        // 剰余（厳密整数。41 §1.2 の Rational 比較と同一原理）
  r   = K − Σ q                                                     // 0 ≤ r < |Markets|
  for m in Markets.sortDesc(rho[m], tie: m 昇順).take(r): q[m] += 1  // 最大剰余法（31 §2.1 E-R2 既定）
  for m in Markets.where(q[m] > 0):                                 // マーケット ID 昇順。0 額は発行しない
      events.add(new CapexOrderPlaced(company: w, market: m, gen: lot.gen,
                                      amount: q[m], order_tick: s.t))
  // Σ q[m] == lot.k_buildout（24 裁定 1 要件 (i)）。§9 CHK-20 が実行時に検査する。
  // Pop(s, m) = Σ_g s.N[m, g]（docs/core/data-model.md #12）。★§3.3.1 ComputeVpub の POP_m と同一の束縛を用いること（29 部長裁定 2）
  // docs/core/data-model.md #88 capex_orders[] に積まれ、CommitFrom 経由で以後の C_i を減らす
```

> 按分の正本は `docs/core/economy.md` §8.1.1 規則 `BC-1`（`60-restructure/29` 部長裁定 1・4）——`docs/core/economy.md` §8.1 が「AI の経済側の反応関数」の管轄を宣言しており、義務 capex の市場別配分はその関数系の延長。本書は式を再掲せず参照する。
> 拘束要件 4 点（裁定 `24` §1.4 (2)）の充足: **(i)** `Σ amount ＝ lot.k_buildout` は最大剰余法の構成から恒等的に成立（`a = 0` の m を発行しないことは総和に影響しない。`K = 0` は 0 件発行）**(ii)** 乱数を 1 個も引かず浮動小数も反復解法も無い **(iii)** `order_tick = s.t` の即値で落札ティックに 1 回で確定。支払スケジュールは `order_tick` と定数 `L_capex` の決定的関数 **(iv)** AI 落札者のみ（§3.6 の `if w != player`）。
> 「品質が市場平均を下回る量が最大のマーケット」へ配分する案は採らない——`Q̄` が `docs/core/economy.md` §4.4 で加入者加重平均品質と定義されているためプレイヤーが動かせ、攻撃者に有利な向きに動く（`60-restructure/27` §5.2）。

> **これが無いと `C_i` が恒久的に過大になり**、AI もプレイヤーも「義務履行の資金を勘定に入れないまま次の入札ができる」。
> `docs/core/domains/politics-law/auction.md` §2.10.2 の義務チャネル（引き渡し #8 の中核）が実装レベルで消える。

#### 3.6.1 `cap` は不活性な安全弁である（AUC-9b・C-BETA）

`cap` が `min` で選ばれることは**通常発生してはならない**。発生は **C-BETA の較正不足**を意味し、
**その局面では正直入札が優越でなくなる**（`docs/core/domains/politics-law/auction.md` §2.9.1b）。**診断を必ず出し、§9 CHK-05 の精査対象とする。**

### 3.7 デフォルト処理（AUC-8c）

```
OnSettlementFailure(s, c, lot, ref ledger, ref events):
  Ledger.Post(ref ledger, new JournalEntry(c, Account.P_15,  bond, FsCode.S7));  // 没収（費用）
  Ledger.Post(ref ledger, new JournalEntry(c, Account.A_02, -bond, FsCode.S7));  // 拘束現金 −
  events.add(new LotReturnedToRegulator(lot));               // 同一帯域の次回へ繰り越す（INV-BAND・AUC-5b）
  until = 今の期より後の最初の通常オークションの決済の期       // AUC-8c ③（期の数でなく競りの回で数える）
  s.bidder_suspended_until[c] = until                       // #149（0 は停止なし）
  events.add(new BidderSuspended(c, until));
  // ★繰り上げ落札を行わない（AUC-8c-2）。次順位者にとって第一価格になり優越性が壊れる
```

### 3.8 AI 入札行動（AUC-33・AUC-35）

```
AiBidPolicy.Submit(s, c, P, ref ledger, ref events):         // ref ledger: 受理副作用が保証金を記帳するため
  pool = s.companies[c].ever_held_license ? Open : SetAside   // ★23 OBS-1: §3.4 IsEligible のプール判定部。AUC-7 のプール排他により選択の余地は無い
  lots = s.active_lots.where(pool_kind == pool)
  if lots.isEmpty: return                                     // ★23 OBS-1: 当該プールは不成立（§3.6 と同一の前提）
  lot  = lots[0]                                              // ★23 OBS-1: プール内のロットは id 以外すべて同一（§3.6 の束縛注記と同じ 2 既定事実）
  V_i = PrivateValue(s, c, P, lot)                            // 閉じた式・1 回評価
  C_i = ComputeBidCapacity(s, c, P)
  b   = min(V_i, C_i - DutyBuildout(s,i,lot))                 // ★AUC-35 のとおり（関所は K_duty・RA-5・AiBidPolicy.cs と同じ）
  if not CanSubmitBid(s, c, lot, b, P):     return            // ★24 裁定 2: AUC-36 の対称性（33 L983–984）。AI 経路では Rejection を発行しない（黙って入札しない。M-8 の「下げない」と同じ保守側）
  AcceptBids(s, c, lot, b, P, ref ledger, ref events)         // 受理の副作用（s.bids[c] の記録・保証金の拘束・BidAccepted）は §3.5 の 1 経路に一元化する
```

> **【ゲートの一本化。`60-restructure/24` 裁定 2】**AI とプレイヤーは**同一の受理ゲート `CanSubmitBid` を通る**（`docs/core/politics-law.md` AUC-36）。
> ①§3.5 の `AboveSelfCap` は `c == player` に限る（FR-408 は `docs/core/data-model.md` #78 ＝ プレイヤーの事前内部決定であり、AI の自己上限は AUC-35 の式そのもの）。
> ②AI 経路は `CanSubmitBid` を**ブール判定として用い、`Rejection` を発行しない**（`Rejected` はコマンド専用〈`40-01` §1.1・§5.2〉。AI の確定前入札額を載せると `docs/core/data-model.md` #77 `[NonDisclosure]`・§9 CHK-15 の遮蔽が破れる）。
> ③**受理の副作用（`s.bids[c]` への記録と保証金の拘束記帳〈§3.5〉）は受理経路で一元化し、AI・プレイヤーで分岐させない**——これが `AlreadyBid` 検査（§3.5）と INV-BOND（CHK-06）の前提である。
> ④これにより §3.8 に `AlreadyBid` と `BidderSuspended`（AUC-8c・`docs/core/politics-law.md` T2-2s ③）が掛かる。⑤副作用の実体は §3.5 の `AcceptBids` 1 つ（本節はそれを呼ぶだけ。プレイヤー側の呼び出し元は `docs/core/detailed-design-01` §5.2 受理規約 6）。`NoCapacity` は `b = min(V_i, C_i − K)` の構成上恒真で無害。

> **保証金が払えない AI は入札額を切り下げず「入札しない」**（`docs/47` M-8。D-4003-11）。`b` が `FreeCash` に依存して下がると `P_clear` が AI の現金繰りに依存し、プレイヤーが capex の 50/30/20 スケジュールを読んで安く落札できる新規チャネルが開く。AUC-31 の「`b ≥ R` なら登録する」と同型の保守側。

**禁止**: 反復評価・最適応答・先読み・木探索（FR-602）／**AI 入札への乱数**（`AuctionAi` ストリームは削除要求済み）／阻止入札（AUC-37）。

### 3.9 返還免許のロット化・滞留・臨時オークションの起動（C-7）

```
LotSupply.Step(s, P, ref events):                            // T8 内・Announce の前
  for lic in s.licenses.where(status in {Returned, Revoked}):
  // ★stagnant は docs/core/data-model.md v1.1.11 が棄却（[Derived]）: licenses[] の status ∈ {Returned, Revoked} を帯域別に数える
  Stagnant(band) = s.licenses.where(l => l.band == band && l.status in {Returned, Revoked})
  for band in Bands:
      if HasScheduledAuction(s, band): continue              // 同一帯域の次回に合流（AUC-17）
      if Stagnant(band).count >= 3 and not s.extraordinary_pending[band]:   // #100（採択）
          notice = s.t
          settle = FirstPhase6AtLeast8TicksAfter(notice)     // AUC-17e
          events.add(new ExtraordinaryAuctionNoticed(band, notice, settle))
  // 1 回の phase 6 で開催する臨時オークションは 1 帯域に限る（INV-BAND）
  // 複数帯域が同時に 3 枚へ達した場合は帯域番号の昇順に以後の phase 6 で順次
```

**滞留したまま campaign が終了した免許は再供給されない**（`docs/core/politics-law.md` AUC-17c）。

> **役割の分離**: AUC-17（同一帯域の次回オークションへの合流）は §3.3 の `n_ret` 行が担い、本節が担うのは合流先が無い場合＝ AUC-17c の滞留と臨時オークションの起動だけ。両者は同一の `Stagnant(band)` を読み、`HasScheduledAuction(s, band)` が真なら §3.3 が合流させ、偽なら本節が滞留させる。
>
> **`Stagnant` の射程は AUC-17 の 3 経路**（剥奪 §7.4・是正措置による返上 §6.3.3・更新拒否 §7.3）。`status ∈ {Returned, Revoked}` の 2 値だけでは更新拒否（LIC-7）で戻った免許が滞留計数に入らず、臨時オークションも起動せず §3.3 の合流にも入らない＝電波が恒久的に遊休化する。`LicenseStatus.Expired` を書く経路は現時点で無いが LIC-7 が実装された瞬間に顕在化するため、3 経路を規則として書く（述語 `IsReturnedToRegulator` に 1 箇所へまとめ、`Active` 以外を一括で拾う形にはしない——列挙型に第 5 の値が増えたとき黙って射程に入らないように。D2-27）。`docs/core/data-model.md` の `stagnant[band]` の `[Derived]` 定義を 3 値へ追随させるかは部長判断。

> **`HasScheduledAuction(s, band)` の定義**:
> **「当該帯域が、現在<u>または次</u>のオークション周期で通常オークションの対象になること」**
> ＝ `band == BandOf(s.auction_index) or band == BandOf(s.auction_index + 1)`。
> **2 周期を見る理由**: 臨時は **phase 18（告知）→ 翌周期の phase 6（決済）**にまたがるため、
> **1 周期しか見ないと臨時と通常が同一帯域で重なり、区画キー（`band`）が壊れる**（§3.6 の束縛注記）。

---

## 4. 免許ライフサイクル

### 4.1 状態機械

```
(無) ──GrantLicense──▶ Active ──AT-15 返上──▶ Returned ──┐
                          │                              ├── GrantLicense（AUC-17 再オークション経由のみ）
                          └─LIC-10 第5段 剥奪──▶ Revoked ─┘
     Active ──TransferLicense──▶ Active   // holder のみ（M&A）
```

**インスタンスは決して削除しない**（LIC-13c・`docs/core/data-model.md` §2.5）。`status` と `holder`（未保有は `0`）で区別する。

### 4.2 生涯値と付与ごとの値（LIC-13c）

| 区分 | フィールド | 挙動 |
|---|---|---|
| **生涯値** | `id`・`renewal_count`・**`violations`**・**`sanction_step`** | **全遷移で保持。`renewal_count` は単調非減少** |
| **付与ごと** | `expiry`・`tier`・`milestones`・`v_pub_frozen`・`holder` | `GrantLicense` でリセット。`TransferLicense` では保持 |

> `sanction_step` が生涯値であることは `docs/core/politics-law.md` LIC-13c・`docs/core/data-model.md` §2.5 の双方が明記する。
> **付与ごとにリセットすると「返還 → 再取得で段を洗い流す」exploit が開く。**

### 4.3 `GrantLicense`（新規付与・再付与）

```
GrantLicense(s, lot, winner, ref events):
  lic = FindOrCreate(lot.band, lot.gen)                      // 返還・剥奪中の同一帯域免許を再利用
  events.add(new LicenseGranted(
      id: lic.id, holder: winner, status: Active,
      expiry: s.t + T_lic,                                   // ★AUC-17a: 常に新規 40 ティック
      tier: lot.tier, milestones: MakeMilestones(s.t, lot.tier),
      v_pub_frozen: lot.v_pub, granted_tick: s.t));          // D-4003-9
  events.add(new CompanyFlagSet(winner, ever_held_license: true));   // ★発行時に立てる
  // renewal_count・violations・sanction_step には触れない（生涯値）
```

**書き込み集合** `W_grant = { holder, status, expiry, tier, milestones, v_pub_frozen, granted_tick }`。

### 4.4 `TransferLicense`（M&A 移転）

```
TransferLicense(s, licenseId, newHolder, ref events):
  events.add(new LicenseTransferred(id: licenseId, holder: newHolder));
  // expiry・tier・milestones・violations・renewal_count・sanction_step・v_pub_frozen に触れない
```

**書き込み集合** `W_transfer = { holder }`。**簿価は `docs/core/balance-sheet.md` v1.2.7 §8.1.1 規則 LIC-BS**（簿価引継ぎ＋残存有効期間 `R_i` で償却）。

### 4.5 更新と料金

```
Renew(s, lic, P, ref ledger, ref events):                    // 期限 4 ティック前に申請可
  if not (NoDueMilestoneUnmet(s, lic) or LobbyForgivenOne(s, lic)):  deny(); return   // LIC-7 条件 1: 期限の来た未達だけ数える
  if HasSanctionStepAtLeast(s, lic, step: 2, within: 16):            deny(); return  // ★M-5
  fee = ceil(0.15 × ComputeVpub(s, P, lic.band, lic.gen))
  if s.cash[lic.holder] < fee:                                       deny(); return  // ★M-5 条件 3
  Ledger.Post(ref ledger, new JournalEntry(lic.holder, Account.A_05,  fee, FsCode.S6));  // 資産計上
  Ledger.Post(ref ledger, new JournalEntry(lic.holder, Account.A_01, -fee, FsCode.S6));
  events.add(new LicenseRenewed(id: lic.id, expiry: s.t + T_lic,
      tier: P.tier_cov[s.regime], milestones: MakeMilestones(s.t, tier),
      v_pub_frozen: <更新ティックの V_pub>, granted_tick: s.t,
      renewal_count: lic.renewal_count + 1));                // 単調非減少

AnnualFee(s, lic, ref ledger):                               // LIC-2。4 ティックごと
  if (s.t - lic.granted_tick) mod 4 == 0 and s.t > lic.granted_tick:
      fee = ceil(0.02 × lic.v_pub_frozen)                    // ★凍結値。再計算しない
      Ledger.Post(ref ledger, new JournalEntry(lic.holder, Account.P_18,  fee, FsCode.S6));
      Ledger.Post(ref ledger, new JournalEntry(lic.holder, Account.A_01, -fee, FsCode.S6));
```

**更新は (D-2) ブラックアウトの対象ではない**（LIC-9。判定が決定的で事前に完全予測できるため）。
**更新料は資産計上（A-05）・年次免許料は期間費用（P-18）**（`docs/core/balance-sheet.md` §7 の P-18 注記「年次免許料のみが期間費用」）。

### 4.5b 免許の効力 — 設備敷設の前提条件（`docs/core/politics-law.md` AUC-16／FR-205）

**落札できなければ次世代設備を敷設できない。**本書は「検証関数」を提供し、発注の受理判定は `40-01` が行う（コマンド受理は T0・`docs/core/architecture.md` §4.2 が正本のため）。

```
// 本書が提供する純関数（Carrier.Core.Politics.Licensing）
public static bool CanDeployGeneration(in WorldState s, EntityId c, int gen, EntityId market)
    => s.licenses.Any(l => l.holder == c
                        && l.status == LicenseStatus.Active      // ★status == Active のみ（m-6b）
                        && l.gen    == gen
                        && l.sanction_step != 4);                 // ★制裁ラダー第 4 段（LIC-10）
    // ★deployment_halted は docs/core/data-model.md v1.1.11 が棄却（[Derived]）: {l : l.status==Active ∧ l.sanction_step==4}
    // ★24 裁定 1: 免許は全国（帯域単位）であり、gen の一致で全マーケットに敷設可
    //   （FR-205 は「対応する周波数免許の保有」のみを要求。docs/core/requirements.md L510）。
    //   旧 `l.milestones.対象マーケット.Contains(market)` は恒真の項であり、
    //   参照先フィールドも docs/core/data-model.md に存在しない（Milestone は 3 フィールド。41 L263）ため削除した。
    //   market 仮引数は 40-01 §5.2 の受理判定の呼び出し面（40-01 L606）のため維持する（本述語では読まない）。
```

| 接続先 | 要求 |
|---|---|
| **`40-01` T0（コマンド受理判定）** | **`DeployEquipment`／`CapexOrder` の発注コマンドは、`CanDeployGeneration(s, c, gen, market)` が偽なら受理しない**（`Rejection` を返す）。**`docs/core/data-model.md` DI-31 と同型の受理段階での拒否である** |
| **`40-01` T2（capex 支払）** | 既に受理された発注は、**その後に免許を失っても支払を継続する**（発注は撤回不能。`docs/core/economy.md` §13.3.1 の 50/30/20 は確定スケジュール） |
| **制裁ラダー第 4 段** | `DeploymentHalted`（§5.2）は**新規敷設のみ**を止める。**既存設備の稼働は継続する** |

> **`40-01` への要求として §10 D-4003-15 に登録する** —— 受理判定は `40-01` の所管であり、
> **本書は述語を提供するのみで受理経路を持たない。**両者が接続されなければ AUC-16 は空文である。

### 4.6 M&A 移転と再付与の取り違えを防ぐ静的検査

| # | 検査 | 実装 |
|---|---|---|
| **CHK-A** | 各関数が発行する `Effect` のフィールド集合が宣言 `WriteSet` と**厳密一致** | 単体テスト＋実行時アサーション |
| **CHK-B** | **`GrantLicense` が M&A モジュール（`Carrier.Core.Market.Mna`）から到達不能。**`TransferLicense` がオークションモジュールから到達不能 | **メソッド単位の呼び出しグラフ規則が必要（D-4003-12）** |
| **CHK-C** | `id` はどこからも書き換えない。`renewal_count` は `Renew` のみ。**`sanction_step` は `SanctionLadder` のみ** | 静的検査 |

> 実行基盤は `docs/core/architecture.md` §4.2.2（`[WriteSet]` 属性とメソッド単位の呼び出しグラフ検査。D-4003-12）。`[WriteSet]` の宣言形式（`"License.status"` 等のフィールド名文字列）と `[GameState]` を書くメソッドへの属性必須化は同節に従う。

---

## 5. 規制

### 5.1 USO と接続義務

```
UsoRules.Step(s, P, ref ledger, ref events):
  designated = TopUnprofitable(s, P.n_USO[s.regime])         // 決定的。`docs/core/economy.md` §4.1 `uso_m` 優先・同群内は添字降順（KI-351）
  for c in AllOperators(s):                                  // ★M-2: 全事業者（プレイヤー限定にしない）
      for m in designated where HasLicense(c, m):
          if cov[c][m] < 0.60 or qualityTier[c][m] < 2:
              if s.uso_breach_since[c][m] == 0: s.uso_breach_since[c][m] = s.t   // ★D-4003-9
              if s.t - s.uso_breach_since[c][m] >= 2: events.add(new UsoBreach(c, m))
          else: s.uso_breach_since[c][m] = 0
      levy = ceil(P.τ_USO[s.regime] × revenue4(s, c))         // REG-9: 全事業者
      Ledger.Post(ref ledger, new JournalEntry(c, Account.P_23,  levy, FsCode.S7));   // ★P-23（42 v1.2.8 で P-15 から分離）
      Ledger.Post(ref ledger, new JournalEntry(c, Account.A_01, -levy, FsCode.S7));

AccessRules.Step(s, P, ref events):                          // REG-3〜4（★v1.1.1: 全事業者へ）
  θ = P.θ_access[s.regime]
  for c in AllOperators(s):                                  // ★DM-17: 義務者はプレイヤーに限らない
      sh = share(s, c)
      s.access_active[c] = s.access_active[c] ? (sh >= θ - 0.05)      // ヒステリシス
                                             : (sh >  θ)
      if s.access_active[c]:
          η_eff = P.η_access[s.regime] × clamp((sh - θ)/0.10, 0, 1)
          events.add(new QualityTransfer(obligor: c, η_eff));  // c 以外の同一マーケット事業者が受益
          events.add(new OpexMultiplier(c, 1 + 0.20 × η_eff)); // 義務者 c の P-03 に作用（S2）
```

> **REG-3 の義務者は全事業者である**（`docs/core/politics-law.md` v1.2.10・DM-17）。AI 最大手が閾値超の局面でプレイヤーがアクセスを受けられることが、企画書 §4.5 の創業期に対する正当な成長手段になる。`docs/core/data-model.md` #97 `access_active` は `bool[7]`（D-4003-16）。

**REG-8（FR-307）**: USO 指定マーケットでカバレッジ 60% を割る `SellEquipment` は**受理段階で拒否**（`docs/core/data-model.md` DI-31）。
**REG-5**: 規制卸料金という現金の授受を実装してはならない。

### 5.2 制裁ラダー（REG-16・LIC-10。**5 段**）

```
SanctionLadder.Step(s, lic, P, ref ledger, ref events):
  if not HasUnresolvedBreach(s, lic):
      if lic.sanction_step == 4 and CuredWithinPeriod(s, lic):
          events.add(new SanctionStepRegressed(lic, 3));     // ★第4段で是正 → 第3段へ戻る
      return
  if not GracePeriodExpired(s, lic): return                  // ★猶予/是正期間の満了までは前進しない
  if lic.sanction_step >= 5: return                          // ★範囲外へ進めない（41: 0..5）

  switch lic.sanction_step:
    0 -> events.add(new CorrectionOrder(lic, grace: 4))                  // 是正命令（無償）
    1 -> Fine(s, lic, P, mult: 1, ref ledger)                            // 課徴金
    2 -> Fine(s, lic, P, mult: 2, ref ledger)                            // 加重課徴金
    3 -> events.add(new DeploymentHalted(lic, cure: 8))                  // 第4段：新規敷設停止
                                                                          //  既存設備の稼働は継続
    4 -> if ReoffendedDuringCure(s, lic):
             events.add(new LicenseRevoked(lic));                         // 第5段：剥奪
             events.add(new LotReturnedToRegulator(lic.band));
             WriteOffLicense(s, lic, ref ledger);                         // P-13 免許除却損（非現金）
  events.add(new SanctionStepAdvanced(lic, lic.sanction_step + 1));
  events.add(new ViolationRecorded(lic));                    // ★M-9: 段が前進したティックにのみ 1 回

Fine(s, lic, P, mult, ref ledger):
  amt = ceil(revenue4_market(s, lic) × 0.08 × P.ψ_fine[difficulty] × mult)
  Ledger.Post(ref ledger, new JournalEntry(lic.holder, Account.P_15,  amt, FsCode.S7));
  Ledger.Post(ref ledger, new JournalEntry(lic.holder, Account.A_01, -amt, FsCode.S7));
  events.add(new ScandalRaised(0.15));                       // ★m-7: 制裁金による SCANDAL 加算
```

**5 述語の定義（`docs/core/politics-law.md` の条文と逐語対応させる）**:

```
// ① 未解消の違反があるか（**33:1890** REG-16「違反に対する処分は必ず次の順に段階を踏む」の前提）
HasUnresolvedBreach(s, lic) =
       lic.milestones.any(ms => ms.deadline <= s.t && !ms.met)          // LIC-5（33:2253）
    or s.uso_breach_since[lic.holder, m] != 0 && s.t - since >= 2       // REG-8（#96）
    or UnpaidAnnualFee(s, lic)                                          // LIC-2（**33:2213-2215**「未払いは §4.4 の制裁ラダーに直行する」）

// ② 猶予／是正期間が満了したか（33:1891「是正命令＝無償・猶予 4 ティック」／33:1894「第4段＝是正期間 8 ティック」）
GracePeriodExpired(s, lic) =
    s.t - lic.sanction_entered_tick >= (lic.sanction_step == 4 ? 8 : 4)
    // ★lic.sanction_entered_tick は docs/core/data-model.md に無い → D-4003-18

// ③ 第 4 段の是正期間内に解消したか（33:LIC-10「第 4 段の是正期間内に是正されれば第 3 段へ戻る」）
CuredWithinPeriod(s, lic) =
    lic.sanction_step == 4 and not HasUnresolvedBreach(s, lic)
    and s.t - lic.sanction_entered_tick < 8

// ④ 是正期間中に再違反したか（33:1895「第 4 段の是正期間内に是正されず、かつ是正期間中にさらに違反が発生した場合に限り剥奪」）
ReoffendedDuringCure(s, lic) =
    lic.sanction_step == 4
    and lic.violations > lic.violations_at_step4_entry                  // ★同上 → D-4003-18
    and s.t - lic.sanction_entered_tick >= 8

// ⑤ 重要規制裁定の開催条件（33:1849 REG-13 の 4 条件。いずれか 1 つで開催・決定的）
OpenConditionMet(s, t_slot) =
       AnyMilestoneMissWithin(s, 8)                                     // 条件 1
    or AnyUsoShortfallWithin(s, 8)                                      // 条件 2
    or (s.opinion[O_afford] >= 0.65
        and RegulatedSegmentArpu(s, player) >= 1.15 × MarketAvgArpu(s)) // 条件 3
    or LobbyExposedWithin(s, 8)                                         // 条件 4
```

> `sanction_entered_tick` と `violations_at_step4_entry` は D-4003-18 で `docs/core/data-model.md` v1.1.11 が採択。

> 猶予 4 ティックの満了前に前進しない・`sanction_step` は `0..5` を出ない・第 4 段で是正されれば第 3 段へ戻る（`docs/47` C-4）。`ViolationRecorded` を毎ティック発行すると REG-13 の `n_violation` が膨張し、裁定の不利度指数 `a = 0.15 × n_violation + …` が飽和する。段の前進時のみ 1 回に限る（M-9）。

### 5.3 是正措置（AT-9・AT-9b・AT-9c）

```
RemedyPlanner.Plan(s, acquirer, target):                     // 決定的・貪欲法・公開（AT-10）
  divest = {}
  for m in markets.sortDesc(ΔHHI_m):
      while not (HHI_post(m) < 2500 or ΔHHI_m < 150) or n_m_post(m) < 3:
          divest[m] += 0.05 × base(m)
  if S_nat_post >= 0.55: divest += LicenseSurrender(...)      // AT-15（返上・無償）
  return divest

Execute(s, divest, ref events):                               // AT-9b: 4 ティック分割
  events.add(new RemedyAssetsFrozen(divest.keys, until: s.t + 3, valuation_tick: s.t));  // AT-9c
  for k in 0..3: events.add(new RemedyTranche(tick: s.t + k, quantity: divest / 4));
  // 端数は最終ティックへ（X-3）。凍結中の移動・売却・除却は受理段階で拒否
```

**買い手が存在しない場合、是正措置は履行不能であり M&A 全体が不成立**（AT-14）。

### 5.4 重要規制裁定（REG-10〜15）

```
MaterialityGate.IsMaterial(impact, s) = |impact| >= 0.03 × revenue4(s)   // REG-10
// 閾値未満は §7 の小粒事象。ブラックアウトを発生させない（REG-11）

RulingEngine.Step(s, P, ref events):
  if phase(s.t) in {0, 4} and OpenConditionMet(s, s.t):      // REG-12/13: 2 スロット・独立・決定的
      events.add(new RulingOpened(slot: s.t, resolve_at: s.t + 4, kind: OpenCause(s, s.t)));  // REG-14: 4 ティック前公示・種別は開催を決めた条件の番号の若い方（1 免許の開設の義務・2 USO・3 料金・4 ロビー活動）
  for c in s.ruling_active where c.resolve_at == s.t:
      a  = clamp(0.15×n_viol + 0.5×O_afford + 0.4×O_bigbiz + P.σ_reg[s.regime]
                 + (s.t < s.compliance_flag_until ? 0.15 : 0)      // ★LOB-10 ④ 遵法フラグ
                 - ℓ_ruling, 0, 1)
      u  = Rng.Next(Regulator, s.t, 0, 0)                    // 絶対ティック鍵
      c1 = clamp(0.75 - 0.80×a, 0, 1); c2 = clamp(c1 + 0.45 - 0.20×a, 0, 1)
      c3 = clamp(c2 + 0.35, 0, 1)
      outcome = u<c1 ? Dismissed : u<c2 ? CorrectionOrder : u<c3 ? Fine : ObligationTierRaised
```

**`a`・`c1..c3`・`u` は `[NonDisclosure]`**（FR-505）。**`σ_reg` はレジーム依存だが PL-9 の 13 項の外にある（m-4 → D-4003-13）。**

### 5.5 独禁審査（AT-6〜AT-19）

```
File(s, acquirer, target, P, ref ledger, ref events):
  if s.merger_pending.any(m => m.epoch == s.t / 20): reject(OnePerEpoch)  // AT-17b
  fee = ceil(0.005 × EstimatedConsideration(s, target))                   // AT-6b
  Ledger.Post(ref ledger, new JournalEntry(acquirer, Account.P_15,  fee, FsCode.S7));
  Ledger.Post(ref ledger, new JournalEntry(acquirer, Account.A_01, -fee, FsCode.S7));
  events.add(new MergerFiled(target, resolve_at: s.t + T_review));

Resolve(s, m, P, ref events):
  zone = Classify(s, m)                                      // Safe / Scrutiny / HardBlock
  a    = clamp(0.35×HHI_post/10000 + 0.30×ΔHHI/1000 + 0.45×S_nat_post
               + 0.25×O_bigbiz + P.σ_AT[s.regime] - ℓ_merger, 0, 1)
  u    = Rng.Next(MergerReview, m.target, m.t_filed / 20, 0) // (対象社, エポック) 鍵
  c1   = (zone == HardBlock) ? 0 : clamp(0.85 - 0.95×a, 0, 1)
  c2   = clamp(c1 + 0.60 - 0.25×a, 0, 1)
  outcome = u<c1 ? Approved : u<c2 ? ConditionalApproval : Denied
```

**取り下げ・再申請は `u` を前進させない**（AT-17。鍵は `(対象会社, ⌊t_申請/20⌋)`）。

### 5.6 AI の倒産・退出（T12）と参入

```
ExitEngine.Step(s, P, ref events):                           // ★T12（40-01 v1.1 §2.1）
  for c in AiCompanies(s):
      broke = (s.cash[c] < 0 and Undrawn(s, c) == 0)   # s.cash[c] は当ティックの現金移動の後の残高（tick-order.md:113）。負なら先に未使用枠の内で借りる
      s.neg_streak[c] = broke ? s.neg_streak[c] + 1 : 0      // ★D-4003-9
      if s.neg_streak[c] >= 2:                               // EXT-1: 2 ティック連続
          events.add(new LicensesReturned(c));               // AUC-17 へ（band ごと）
          events.add(new EquipmentOffered(c));
          events.add(new SubscribersRedistributed(c));
          events.add(new CompanyDeactivated(c));             // active=false。EntityId は解放しない

CreateEntrant(s, lot, P, ref ledger, ref events):            // AUC-28・AUC-29。★M-7: Announce 直後
  cap0 = floor(1.5 × lot.v_pub + lot.k_buildout)
  events.add(new CompanyCreated(kind: AiUnlisted, ever_held_license: false));
  Ledger.Post(ref ledger, new JournalEntry(newCo, Account.A_01, cap0, FsCode.F7));  // 創業出資者
  events.add(new EntrantCountIncremented());                 // ★M-6: entrants_used += 1
  // ★AI 投資家プールを出所にしてはならない（FR-607 に抵触する）
```

**参入トリガの入力は `S_top` と `HHI_nat` のみ**（EXT-6）。**§9 CHK-09。**

---

## 6. 政治

### 6.1 選挙（PL-1a・PL-5）

```
IsElectionTick(t) = (t == 19) or (t > 19 and phase(t) in {9, 19})   // 初回は t=19。cycle 0 の phase 9 は開かない

Step(s, P, ref events):
  if not IsElectionTick(s.t): return
  for r in {LIB, SOC, IND}:
      score[r] = P.base[r] + Σ_i P.w[r][i]×s.opinion[i]
               + (r == s.regime ? P.β_inc : 0) - P.β_fat×min(consec_terms, 3)
  v = softmax(score / P.τ)
  events.add(new PollPublished(v));                          // ★得票率は公開（PL-5）
  u = Rng.Next(Election, s.t, 0, 0)                          // 絶対ティック鍵
  winner = CumulativePick(v, u)
  if winner != s.regime: events.add(new RegimeChanged(s.regime, winner, t0: s.t));
```

**スキップされた cycle 0 の phase 9 は鍵を消費しない**（鍵は絶対ティックであり呼ばなければ穴が空くだけ）。
**`t = 19` では選挙とオークションが同時に確定する。**ブラックアウトは `[19−1, 19+1] mod 20 = {18,19,0}` の**単一の窓**であり、
**`bool[20]` に OR 合成する**。

### 6.2 レジーム切替（PL-9・PL-9b・PL-11）

```
RegimeTransition.Step(s, P, ref events):
  if s.regime_transition_progress >= 4: return
  k = s.regime_transition_progress + 1                       // 1..4
  連続値 8 項 {φ_price, τ_USO, θ_access, η_access, Δρ, ψ_fine, χ_expose, t_corp}:
      cur[p] = old[p] + (new[p] - old[p]) × k / 4            // 有理数で保持。金額化時に X-4
  if k == 4: 離散値 5 項 {n_USO, tier_cov, σ_AT, T_share, λ_SA} を一括切替
```

**PL-9b（遡及の禁止）**: 移行中のパラメータは当該ティックに**新たに発生する事案**にのみ適用する
（課徴金＝違反確定ティックの `ψ_fine`／ロビイング＝開始ティックの `χ_expose`／審査＝申請ティックの `σ_AT`）。
**PL-11**: 発行済み免許の `tier` は遡及改定しない。

### 6.3 世論（PL-3・PL-4）

```
for i in 0..3: s.opinion[i] += P.α_opinion × (target[i] - s.opinion[i])   // α = 0.25
s.scandal *= 0.85
events.add(new OpinionUpdated(s.opinion, s.scandal));        // 全て公開
```

**単一ティックで世論を反転できない**（4 ティックで約 68% 収束）。**偵察ロードに対する構造的防御でもある。**

### 6.4 労働（T7・LAB-0〜2）

```
ComputeEmployees(s, c, P) = floor( LaborCost(s, c) / (s.wage_index[c] × P.w_base × s.gdpi) )   // [Derived]

LaborModel.Step(s, P, ref ledger, ref events):               // ★T7（T6 の後・S2 記帳）
  r        = s.wage_index[player]
  turnover = clamp(P.τ0 × pow(r, -P.η_lab), P.τ_min, P.τ_max)
  E        = ComputeEmployees(s, player, P)
  cost     = ceil(turnover × E × P.hire_unit_cost)
  Ledger.Post(ref ledger, new JournalEntry(player, Account.P_02,  cost, FsCode.S2));   // 人件費
  Ledger.Post(ref ledger, new JournalEntry(player, Account.A_01, -cost, FsCode.S2));
  events.add(new QualityPenalty((turnover - P.τ_min)/(P.τ_max - P.τ_min) × 0.15));
  p_strike = clamp(P.σ0 × pow(max(0, P.r_thr - r), P.γ_lab) × (1 + P.λ_labor[s.regime]), 0, P.p_cap)
  u = Rng.Next(Labor, s.t / 4, 0, 0)                         // 年次インデックス鍵
  if u < p_strike: events.add(new StrikeOccurred(quality×0.75, acquisition×0.40, scandal:+0.15));
```

**`w_base`・`hire_unit_cost` は較正待ち。literal にしてはならない。**

### 6.5 ロビイング（LOB-1〜12）

```
Start(s, cmd, P, ref events):
  if s.lobby_campaigns.count(started_in_cycle(s.t)) >= 2: reject(TwoPerCycle)   // LOB-12
  if s.lobby_campaigns.any(active): reject(OneConcurrent)                       // ★M-4: 同時並行 1 本
  if cmd.budget < L_min(cmd.target, P): reject(BelowMin)                        // C-S9-i
  key = (kindCode(cmd.target), k1(cmd.target), k2(cmd.target))                  // LOB-6b

Resolve(s, camp, P, ref ledger, ref events):
  u_l = Rng.Next(Lobby,  camp.key...); u_e = Rng.Next(Expose, camp.key...)      // 中止・再開で前進しない
  p_success = P.p_max × (1 - exp(-camp.L / (P.L_ref × 標準化係数)))
            × clamp(pow(camp.D/4, 0.5), 0.7, 1.25) × P.align[s.regime]
  p_expose  = clamp(P.χ_expose[s.regime] × (0.05 + 0.25×(L/L_ref)/(1 + L/L_ref)), 0, 0.45)  // ★m-3
  if u_l < p_success: events.add(new LobbyEffectApplied(ℓ));
  if u_e < p_expose:                                          // ★M-4: 4 点すべて
      amt = 2.0 × camp.L
      Ledger.Post(ref ledger, new JournalEntry(player, Account.P_15,  amt, FsCode.S7));
      Ledger.Post(ref ledger, new JournalEntry(player, Account.A_01, -amt, FsCode.S7));
      events.add(new ScandalRaised(0.15));
      events.add(new LobbyEffectRevoked(camp));                // ③効果の取消（未確定分）
      events.add(new ComplianceFlagged(until: s.t + 8));       // ④遵法フラグ
```

**費用は期間 D で均等按分し端数は最終ティックへ（X-3）。記帳は `P-16`／`FsCode.S9`。**

---

## 7. 小粒事象（`docs/core/game-design.md` §11.2・§11.3）

**`docs/core/game-design.md` §11.3 の 8 規則と本書の実装**:

| 規則 | `docs/core/game-design.md` の逐語 | 本書 |
|---|---|---|
| **1**（30:882-884） | 「毎ティック、各マーケット × 各 family について発生判定を行う。判定は `u_event = PRNG(seed, "event", tick, market, family)`」 | 上記ループ |
| **2**（30:885-893） | 「1 ティックあたり最低 1 件・最大 3 件を保証する」「**同一の `(market, family)` について当ティックに生成される事象は、トリガ条件を満たす候補のうち ID 昇順の 1 件に限る**」「**『最大 3 件』は生成の上限であり、繰り延べの発生源ではない**…超過分は『繰り延べ』ではなく『**当ティックには生成しない**』」 | `SelectVariant`・`take(3)` は**生成上限**として扱う |
| **3**（30:894-900） | 「1 ティックの合計損益影響の上限を、直近 4 ティック売上高の 3.0% とする。上限に達した場合、残りの事象は**次ティックへ繰り延べる**（消滅させない）」「**1 ティックに繰り延べられる件数は最大 2 件**」「**繰り延べられた事象は次ティックで最優先に提示する**（同一ティック内の順は元の発生ティック昇順 → 事象 ID 昇順）」 | `deferred` を先頭に戻し、上限超過分のみ繰り延べる |
| **4**（30:901-902） | 「**同一 family を 3 ティック連続で提示しない**［本書］。**連続した場合は次順位の family へ回す。**§6.4 で登録した『2 択の固定化』への対処である」 | **`NotThreeInARow` フィルタ**（下記） |
| **5**（30:903-904） | 「**未対応の累積**: 同一 family の未対応が 4 件を超えると、上表の『作用先』に対する影響が**それ以上増えなくなる**代わりに、**`violations` または `O_*` への加算が 1 段階上がる。新しい状態変数は作らない。**」 | **`EscalateUnattended`**（下記） |
| **6**（30:905） | 「達成後（endless）も同一規則で発生する」 | 分岐を設けない（実装上の作為不要） |
| **7**（30:906） | 「**委任は小粒事象を処理しない**（Q-13 禁止 6）。委任 ON のティックでも SC-29 に積まれる」 | 委任器から本エンジンを呼ばない（§9 CHK-22） |
| **8**（30:907-921） | 「**同一の `(market, family)` について、繰り延べ中の事象を同時に 2 件以上保持しない。**当該組に繰り延べ中の事象が存在するティックでは、**その組の発生判定（規則 1 の抽選）を行わない（スキップする）**」「**繰り延べ滞留数 ≤ 6 × 5 ＝ 30**」 | `SkipIfDeferred`（下記） |

```
// 規則 8: 繰り延べ中の組は抽選をスキップ（30:910）
for m in markets: for f in families(5):
    if s.deferred_events.any(d => d.market == m && d.family == f): continue   // ★規則 8
    if TriggerMet(s, m, f):
        u = Rng.Next(MinorEvent, s.t, m, f)                                   // 規則 1
        if u < P.event_rate[f]: cand.add(SelectVariant(s, m, f))              // 規則 2（ID 昇順 1 件）

// 規則 4: 同一 family の 3 ティック連続提示を避ける（30:901）
//   ★入力 family_presented_recent[family, 0..2] は docs/core/data-model.md に無い → D-4003-19
cand = cand.where(e => not (s.family_presented_recent[e.family, 0]
                        and s.family_presented_recent[e.family, 1]))
           .orElse(next_family_by_id)                                         // 「次順位の family へ回す」

fired = s.deferred_events.sortBy(orig_tick, id)                               // 規則 3: 最優先
      .concat(cand.sortBy(id)).take(3)                                        // 規則 2: 生成上限 3
budget = 0.03 × revenue4(s); cumulative = 0
for e in fired:
    if cumulative + e.cap > budget:
        s.deferred_events.add(e); events.add(new MinorEventDeferred(e)); continue   // 規則 3
    cumulative += e.cap; s.deferred_events.remove(e)
    events.add(new MinorEventRaised(e, choices: Catalog[e.id].choices))
```

**規則 5 の実装（`EscalateUnattended`）—— 小粒事象と規制を結ぶ唯一の橋**:

```
// 30:903-904「新しい状態変数は作らない」を満たす —— 未対応数は #99 deferred_events から導出する
unattended(f) = s.deferred_events.count(d => d.family == f)          // ★[Derived]。新規状態を作らない
if unattended(e.family) > 4:
    ApplyEffect(e, capped: true)                                     // ①作用先への影響を飽和させる
    if FamilyOf(e) == E5:                                            // ②加算を 1 段階上げる
        lic = LicenseCovering(s, e.target)                           // ★e.target（=マーケット）を覆う免許
        if lic != null: events.add(new ViolationRecorded(lic))       // → REG-13 開催条件 → 裁定の a（§5.4）
    else:
        events.add(new OpinionDelta(TargetOpinionOf(FamilyOf(e)), step: +1))
```

> **「未対応」＝ 繰り延べ中（#99）と解する導出**（`docs/47` G-2 ①）: `docs/core/data-model.md` に `MinorEvent[]` 型の状態は #87 `minor_event_log[]` と #99 `deferred_events[]` の 2 つしかなく、「提示済み・未回答」を保持する状態は存在しない。30:904「新しい状態変数は作らない」により新設は採れない。閾値 4 がこの解釈を裏付ける——規則 8 が同一 `(market, family)` の繰り延べを 1 件に制限するため 1 family あたりの繰り延べは最大 6 件（マーケット数 6）であり、「4 件を超える」は 5〜6 件を指す到達可能かつ意味のある閾値になる（「提示済み・未回答」と解すると上界が無く閾値 4 が恣意的になる）。30:920「繰り延べ滞留数 ≤ 6 × 5 ＝ 30」とも整合。∴ 規則 5 は `[Derived]` として実装でき、新規状態の要求は生じない。
> SC-29 は `docs/core/game-design.md` の UI 画面 ID（小粒事象インボックス）であり `docs/core/data-model.md` の状態識別子ではない（表示要件は `docs/35`／`40-04` の所管）。
> E5 系（規制照会）の作用先は `violations` であり、`violations` は REG-13 の裁定開催条件と §5.4 の不利度指数 `a` の入力。規則 5 は小粒事象と規制系を結ぶ唯一の橋であり、欠けると小粒事象を無視し続けても規制上の帰結が生じない。

**変種の選択**（`SelectVariant`）: 当該 family の 3 件のうち `TriggerMet` を満たすものを **ID 昇順で 1 件**（規則 2・決定的）。

**型録は `docs/core/game-design.md` §11.2 の 15 件（E1-1〜E5-3）をそのまま用いる。本書は選択肢を追加・改変しない。**
**小粒事象はブラックアウトを発生させない**（REG-11）。

---

## 8. 元帳・事象への接続（`40-01` **v1.1.2** §4.1・§5.4）

### 8.1 現金を伴う事象の勘定科目写像（**`Account` は必須**）

| 事象 | 借方 | 貸方 | `FsCode` | 正本 |
|---|---|---|---|---|
| 落札代金 | **A-05**（無形固定資産・免許） | A-01 | **S6** | AUC-11・`42` §8.1 |
| 年次免許料 | **P-18**（免許料・期間費用） | A-01 | **S6** | LIC-2・`42` §7 |
| 更新料 | **A-05**（資産計上・再償却） | A-01 | **S6** | LIC-6・`42` §7 P-18 注記 |
| 保証金の拘束 | **A-02**（拘束現金） | A-01 | **XFER** | AUC-8b・`41` 裁定 C-3 |
| 保証金の解放 | A-01 | **A-02** | **XFER** | 同上 |
| 保証金の没収 | **P-15** | **A-02** | **S7** | AUC-8c |
| USO 基金拠出 | **P-23**（**42 v1.2.8 で P-15 から分離**） | A-01 | **S7** | REG-9・D-42-13 |
| 課徴金 | **P-15** | A-01 | **S7** | REG-16 |
| 審査申請手数料 | **P-15** | A-01 | **S7** | AT-6b |
| ロビイング費用 | **P-16** | A-01 | **S9** | LOB-3 |
| 採用・研修費 | **P-02** | A-01 | **S2** | LAB-1 |
| 免許除却損（剥奪・返上） | **P-13** ＋ A-06 取崩 | **A-05** | **null**（非現金） | LIC-10・`42` §8 |
| 参入社の払込資本 | A-01 | 資本（`40-01` 所管） | **F7** | AUC-29 |

> **`Post` は現金系（A-01／A-02／A-11）で `Fs == null` を実行時に拒否する**（`40-01` §4.1）。
> **非現金仕訳（P-06／P-07／P-13／A-06）は `Fs = null` を用いる。**
> **本表の射程は「仕訳を生む事象」である**（免許除却損の 1 行だけが非現金仕訳を伴う）。
> **仕訳を生まない非現金事象は §8.1b に分けて掲げる。**

### 8.1b 本書が発行する非現金事象 —— M&A・是正措置の接触面（`docs/47` N-m6）

勘定科目を持たない事象も接触面である。本節は発行点を示すのみで、勘定科目・金額・新しい事象名を定めない。

| 発行する事象 | 発行点 | 受け手 | 正本 |
|---|---|---|---|
| `LicenseTransferred` | §4.4 | `40-02`（M&A 側。§0.2） | **LIC-14**・§8.3（簿価は `42` §8.1.1 **LIC-BS**） |
| `RemedyAssetsFrozen` | §5.3 | 同上 | **AT-9c** |
| `RemedyTranche` | §5.3 | 同上 | **AT-9b**（4 ティック分割）・AT-11〜13 |
| `MergerFiled` | §5.5 | 同上 | **AT-6b** |

> **本書では決められない 2 件**（`docs/60-restructure/22-findings-closure-log.md` OQ-1）:
> ①M&A の審査結果に相当する事象を本書は発行していない。§5.5 `Resolve` は `outcome ∈ {Approved, ConditionalApproval, Denied}` を計算するだけで発行点を持たず、審査結果が `40-02` へ届く経路が無い。`MergerResolved` はどの設計書にも存在しない名であり、事象名と搭載情報は `40-02` との合意事項として起票する。
> ②`docs/core/politics-law.md` AT-11〜13 の譲渡対価の所在（`RemedyTranche` で動く金額の借方・貸方）は `docs/core/balance-sheet.md` §7 の管轄。判断者は部長。

### 8.2 本書が消費するもの（読み取りのみ）

`cash`・`credit_line_max`／`debt_drawn`・`CashOpex`（`42` v1.2.7 §7.7 の基数）・`capex_orders`・
`subscribers`／`arpu`／`cov`／`q`・`revenue4`。**本書は書き換えない。**

### 8.3 M&A 移転免許の簿価 — **確定済み**

**`docs/core/balance-sheet.md` v1.2.7 §8.1.1 規則 LIC-BS**（**簿価引継ぎ＋残存有効期間 `R_i` で償却・ROIC 影響厳密ゼロ**）。
**本書は `LicenseTransferred` を発行するのみ。**AUC-17a（再付与は新規 40T）と矛盾しない ——
**再付与は新取得原価で `R = 40` から、移転は簿価と `R_i` をそのまま引き継ぐ**（§4.3／§4.4 の書き込み集合の分離がこれを表現する）。

### 8.4 ブラックアウト集合（T14）

```
ComputeBlackoutSet(s, P) -> bool[20]:
  set = all false; h = (B-1)/2                               // B=3 -> h=1
  for e in ScheduledEvents(s):                               // ①裁定 ②審査 ③オークション決済 ④選挙 ⑤世代交代
      for d in -h..+h: set[(e.tick + d) mod 20] |= true      // OR 合成（二重適用しない）
```

**臨時オークションの告知・登録・入札を加えてはならない**（事象は決済のみ）。
**ブラックアウト中に禁止されるのは資本政策取引のみ**（BL-4）。

---

## 9. 検査点

| ID | 検査 | 種別 | 由来 |
|---|---|---|---|
| CHK-01 | 告知・供出の後の `N_open ≤ max(1, 開放適格者 − 1)`（**開放プール限定**。決済では削らない） | 実行時 | AUC-5・M-11 |
| CHK-02 | 1 オークションの全ロットの `band`／`gen`／`tier`／`expiry` が同一 | 実行時 | INV-BAND |
| CHK-03 | `P_clear` が整数・`Σ 現金減少 = P × 落札者数` に厳密一致 | 実行時 | AUC-11 |
| CHK-04 | 落札者について `b_player` を落札圏内で変えても `P` 不変 | プロパティ | T2-2 |
| **CHK-05** | **正直入札の弱優越性**（`cap < s_{N_open}` の構成を意図的に含む。10 万構成） | プロパティ | T2-2p |
| **CHK-06** | **【部長裁定 2 ＝ OQ-C】測点は<u>ティック終端（T18）</u>。2 本立てで検査する** —— **(i) 拘束区間の外（`phase ∉ {18}`／臨時は `∉ {5}`）で `bid_bond_locked[c] == 0`**（`docs/core/data-model.md` §8 の「**決済後の全ティック検査**」）／**(ii) 拘束区間の内で `bid_bond_locked[c] == ceil(γ_bond × bids[c])` に<u>厳密一致</u>**（AUC-8b の逐語。**二重ロック・二重解放はここで落ちる**）。併せて**コベナンツ・保有上限・格付の入力に現れない**（静的）。<br>**旧「段 T8 終端で全社 0」を撤回する** —— `docs/core/detailed-design-01` §2.1.1【拘束的】「残高が動くのは T15 のみ」により、**phase 18 の T8 終端は恒に 0（拘束を検出できない）・phase 19 の T8 終端は恒に `bond`（正常系で必ず偽陽性）**であり、**測点の位相が 1 段ずれていた。**〔`docs/47` R-9 の判定は見直し済み〕<br>**(ii) を省いてはならない**［拘束的］—— **二重ロックは `FsCode.XFER` であり恒等式を素通りする**ため、(i) だけでは拘束ティックで検出できない | 実行時（T18）＋静的 | INV-BOND・**`docs/core/data-model.md` §8**・**`33` T2-2d2** |
| CHK-07 | プレイヤーの料金・加入者数のみを変えて `V_pub`／`R`／免許料／`K_buildout` が不変 | プロパティ | X-1 |
| CHK-08 | プレイヤーが set-aside のロットに入札できるのは AUC-27c の後発事業者枠だけ。枠の適格（有効な免許を 1 枚以上持ち、そのロットの世代の免許を持たず、全国シェアが免許事業者の中で最も低い）を、免許の一覧から独立に数えて確かめる（**全免許剥奪状態は適格にならない**） | 静的＋実行時 | INV-SA |
| CHK-09 | 参入トリガの入力に現金・株式売買・プール残高が含まれない | 静的 | EXT-6 |
| CHK-10 | 6 抽選点の `u` が `event_key` のみで決まり取り下げ・中止で前進しない | プロパティ | PL-12 |
| CHK-11 | `renewal_count` が **CHK-17 が列挙する 4 経路すべて**で単調非減少 | プロパティ | LIC-13b |
| CHK-12 | `GrantLicense` が M&A モジュールから到達不能 | 静的 | **`docs/core/architecture.md` §4.2.2**（D-4003-12） |
| CHK-13 | 按分の総和が総額に厳密一致・丸めの向きが X-4 どおり | 実行時 | X-3〜X-5 |
| CHK-14 | 3 難易度で `τ_USO`・`tier_cov`・`ψ_fine` 以外が完全一致 | 起動時 | PL-8 |
| CHK-15 | `a`・`c1..c3`・`u`・`p_success`・`V_i`・**`C_i`**・`b_j`（確定前）が UI・ログ・平文セーブに出現しない | 静的 | FR-505・**`33` AUC-39**（`docs/47` N-m2） |
| CHK-16 | **`C_i`・`FreeCash`・`40-01` の CS-1 が互いの出力を入力にしない** | 静的 | AUC-8b-2 |
| **CHK-17** | **`sanction_step` が次の 4 経路すべてでリセットされないこと**（`docs/core/politics-law.md` LIC-13b の逐語列挙）—— **①M&A 移転（LIC-13）②返上（AT-15）③剥奪（LIC-10 第 5 段）④再オークションによる再取得（AUC-17）**。かつ `GrantLicense` が `sanction_step` を発行しないこと。**CHK-11 は本列挙を参照する** | プロパティ＋静的 | §4.2・LIC-13b |
| **CHK-18** | **`ever_held_license` が `true → false` に戻らない**（倒産・被買収・退出のいずれの経路でも） | 実行時 | **`41` I-7f（m-1）** |
| **CHK-19** | **AUC-6 発動時に `reserve` と `tier` が引き上がること。**単独入札者の全国シェアが `T_share[regime]` 以上の局面で **`P_clear ≥ ceil((ρ_high + Δρ[regime]) × V_pub)`** かつ **`tier == High`** かつ **`k_buildout` がティア係数比で増加**していること | 実行時 | **B-1・33 AUC-6b** |
| **CHK-20** | **AI の落札のたびに `K_buildout` 相当の `CapexOrder` が積まれる**（AUC-38）。**発行された `CapexOrder` の `amount` の総和が `lot.k_buildout` に厳密一致すること**（X-3〜X-5・CHK-13 と同じ規律）。**プレイヤーの落札は対象外**（AUC-38 は `docs/core/domains/politics-law/auction.md` §2.7.5「AI の破綻防止」の条文。§3.6）。検査式は **`Σ_m CapexOrderPlaced.amount == lot.k_buildout` かつ `market` が 6 マーケットの部分集合かつ `amount > 0`**（0 額は発行しない）。**発行元は `docs/core/economy.md` §8.1.1 規則 `BC-1`** | 実行時 | **C-5**・**`60-restructure/24` 裁定 1**・**`29` 部長裁定 1** |
| **CHK-21** | `sanction_step` が 0..5 の範囲を出ない。猶予期間中に前進しない | 実行時 | **C-4** |
| **CHK-22** | **委任器から `MinorEventEngine` が到達不能**（`docs/core/game-design.md` §11.3 規則 7「委任は小粒事象を処理しない」） | 静的 | **30:906・Q-13 禁止 6** |
| **CHK-23** | **規則 8 の一意性**: 同一 `(market, family)` の繰り延べが同時に 2 件以上存在しない。**滞留総数 ≤ 30** | 実行時 | **30:909-921・`41` I-7h** |
| **CHK-24** | **規則 4**: 同一 family が 3 ティック連続で提示されない | 実行時 | **30:901** |
| **CHK-25** | **規則 5**: 同一 family の未対応が 4 件超のとき、作用先への影響が飽和し `violations`／`O_*` の加算が 1 段階上がる | 実行時 | **30:903-904** |

---

## 10. 疑義

| ID | 疑義 | 状態 |
|---|---|---|
| D-4003-1〜-6 | 臨時オークション（AUC-17e）／FreeCash（AUC-8b-2）／繰越ロット（AUC-5b）／`sanction_step` 生涯値／LIC-BS／`docs/core/game-design.md` 版数欄 | クローズ（`docs/core/politics-law.md` v1.2.6 の条文・`docs/core/balance-sheet.md` §8.1.1） |
| D-4003-7 | `sanction_step` 生涯値化の制度上の副作用 | 裁定済み・現行維持（記録は本書のみ。`docs/47` O-1） |
| D-4003-8 | AUC-6 の判定時点と AUC-19b／AUC-25 の凍結の競合 | `docs/core/politics-law.md` v1.2.9 AUC-6b（phase 15 で判定・開放プールについて `ρ` と `tier` を再凍結・`V_pub` は据え置き）。§3.4 |
| D-4003-9 | `docs/core/data-model.md` に無い状態 5 件（`License.granted_tick`・#95 `carried_lots[]`・#96 `uso_breach_since[7,6]`・#97 `access_active`・#98 `neg_streak[7]`） | `docs/core/data-model.md` v1.1.9 が全採択 |
| D-4003-10 | `Lot` に `cap`（`β × v_pub`）を保持するか | `docs/core/data-model.md` v1.1.9: 保持しない（`[Derived]`）。本書は毎回導出 `floor(β × lot.v_pub)` |
| D-4003-11 | AI が保証金を払えない場合の挙動（AUC-8b-2 は「下げて入札する」「入札しない」を定めない） | 本書は保守側「入札しない」を採用（§3.8）。正本側の裁定待ち |
| D-4003-12 | `docs/core/architecture.md` に `[WriteSet]` 属性と呼び出しグラフ規則が無い | `docs/core/architecture.md` v1.2.3 §4.2.2 が新設。§4.6 |
| D-4003-13 | `σ_reg` がレジーム依存でありながら PL-9 の 13 パラメータの外にある。政権交代の 4 ティック移行中の切替時点が未定 | `docs/core/politics-law.md` へ回付。本書は現在レジームを即時参照 |
| D-4003-14 | `B̄*` の絶対水準（`docs/core/politics-law.md` は式のみ） | 第 2 波の較正事項（`w_base`・`c_base` 確定後） |
| D-4003-15 | AUC-16 の受理判定は `40-01` T0 の所管（本書は述語 `CanDeployGeneration` のみ） | `40-01` v1.1.3 §5.2 受理規約 5 |
| D-4003-16 | #97 `access_active` を `bool` → `bool[7]` へ（REG-3 の義務者が全事業者。ヒステリシスは事業者ごとに経路依存） | `docs/core/data-model.md` v1.1.10 |
| D-4003-17 | `deferred_events[]`（規則 3 の繰り延べ。前ティックに見送った事象は当ティックの状態から復元できない） | `docs/core/data-model.md` v1.1.10 #99 |
| D-4003-18 | 本書が使用する状態 5 件 | `docs/core/data-model.md` v1.1.11: 採択 3（#100 `extraordinary_pending[band]`・`License.sanction_entered_tick`・`License.violations_at_step4_entry`。段に入ったティック・予告済みか否かは現在状態から復元できない）／棄却 2（`deployment_halted` ＝ `{l : l.status == Active ∧ l.sanction_step == 4}`・`stagnant[band]` ＝ `licenses[]` の `status ∈ {Returned, Revoked}` を帯域別に数える。§4.5b・§3.9） |
| D-4003-19 | 規則 4 が必要とする family 提示履歴（`family_presented_recent[family, 0..2]`） | `docs/core/data-model.md` v1.1.12: `[Derived]`（#87 `minor_event_log[]` の射程を「提示された全事象・`raised_tick` つき」と確定） |

---

## 11. 正本条文 → 本書の写像（網羅性の検査表）

本表は逆引きであり、`docs/core/politics-law.md` の条文 ID から本書の写像先を引く。対象範囲は本書が実装責務を負う条文——AUC 系・REG 系・LIC 系・AT 系・PL 系・LAB 系・LOB 系・EXT 系・BL 系・不変条件・規律 X 系。`docs/core/politics-law.md` と `docs/core/domains/politics-law/*` の設計論証（形式選定の評価軸・偵察耐性の論証・サイジング・C-κ／C-BETA／C-PUSH 等の較正制約）は実装対象でないため載せない（載せると「実装すべき条文」の識別を妨げる）。本表の空欄は許さない。

| `docs/core/politics-law.md` の条文 | 本書 | | `docs/core/politics-law.md` の条文 | 本書 |
|---|---|---|---|---|
| AUC-1／17e | §3.1 | | REG-1〜5 | §5.1 |
| AUC-2 | §3.4 | | REG-6〜9 | §5.1 |
| AUC-4／17d | §3.3 | | REG-10〜11 | §5.4 |
| AUC-5／5b | §3.3.2・§3.6 | | REG-12〜15 | §5.4 |
| **AUC-6／6b** | **§3.4** | | REG-16 | §5.2 |
| AUC-7 | §3.5 | | LIC-1〜5 | §4.5・§3.3・§5.2 |
| AUC-8／8b／8b-2／8c | §3.5・§3.7 | | LIC-6〜9 | §4.5 |
| AUC-9／9b | §3.6・§3.6.1 | | LIC-10 | §5.2 |
| AUC-10〜12 | §3.6 | | LIC-11／12 | §5.2・§4.4 |
| AUC-13／14／36 | §3.5 |
| **AUC-16** | **§4.5b** | | LIC-13／13b／13c | §4.2〜§4.4 |
| AUC-17／17a／17b／17c | §3.9・§4.3 | | AT-6／6b／9／9b／9c | §5.3・§5.5 |
| AUC-19／19b | §3.3.1 | | AT-10／14〜19 | §5.3・§5.5 |
| AUC-21 | §3.3 | | PL-1a／3〜5／7〜9b／11〜12 | §6.1〜§6.3 |
| AUC-23／25／25b | §3.2 | | LAB-0〜2／4 | §6.4 |
| AUC-26／26b | §3.3 | | LOB-1〜12 | §6.5 |
| AUC-27／28／29 | §3.4・§5.6 | | EXT-1〜6 | §5.6 |
| AUC-31／31b／32 | §3.5 | | BL-1〜5 | §8.4 |
| AUC-33／35／37／38 | §3.8・§3.6 | | X-1〜X-5 | §3.3.1・§8.1 |
| AUC-40 | §3.6 | | INV-BAND／INV-LOT／INV-SA／INV-BOND | §3.1・§3.6・§3.4・§3.5 |
