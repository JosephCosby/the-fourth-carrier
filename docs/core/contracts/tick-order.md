# 契約: ティック実行順序（T0〜T18）

| 項目 | 値 |
|---|---|
| 契約 ID | `contracts/tick-order` |
| 版 | 1.0 |
| 当事者（生成側） | `domains/economy/*`・`domains/capital-market/*`・`domains/politics-law/*`・`domains/game/*` |
| 当事者（消費側） | `data/serialization`・`verification/invariants`・`process/implementation-plan`・`balance/*`・`ui/*` |
| 依拠する部品 | `contracts/name-registry` |
| 参照する識別子 | `data/gamestate-catalog` のフィールド ID（**綴りのみ。型・意味・値は読まない**。解決先は `contracts/name-registry`） |
| 変更手続き | **全当事者の合意 ＋ `decisions/decision-ledger` への記録 ＋ 影響部品の版数更新** |
| 最終照合 | 2026-09-05（永続ログ2本・第0段。T17行の「書く」列に`#121 event_log`・`#122 command_log`（`Tick.T17_HistoryRing`末尾での新規書込）を追記。版数は不変——`T17`の実行内容そのもの・段順序は変えず、末尾追記フィールドの表記を追随したのみのため）。2026-08-29（KI-50是正。T10行の「書く」列を`Tick.cs`の`T10_Funding`実装と再照合し`undrawn`・`#109 credit_streak`・`#118 interest_ma4`の記載漏れを補った。版数は不変——契約の意味を変えず表記の追随のみのため）。2026-08-18（移送元 **8** 節を §4 に全件明記〔**うち 2 節は B-1 の追補**〕。相手部品は段 1a 時点で未作成のため部品との照合は未実施） |

## 1. 契約の内容

### 1.1 統合実行順序

**本契約 §1.2 は `33` 自身の 17 段を定めるが、その第 1 段は「`31` が担当」、第 17 段は「会計基盤へのポスト」であり、
4 文書にまたがる全体順序は本契約が初めて統合する。**

**段ごとに「所有部品／読む／書く／元帳へ記帳するか」を明示する。**

| # | 段 | 所有（**§1.2** の段番号） | 読む | 書く | **記帳** |
|---|---|---|---|---|---|
| **T0** | **コマンドの受理判定**（`contracts/commands-events`） | `contracts/commands-events` | 全状態 | — | — |
| **T1** | **コマンドの適用** | `contracts/commands-events` | 全状態 | 発注列・保有・免許申請・委任設定ほか | **あり** |
| **T2** | **capex 支払**（`L_capex` の 50/30/20%） | `contracts/cross-domain-invariants`（**§1.2 第 1 段の内数**） | #88 `capex_orders` | 設備 | **あり**（S1） |
| **T3** | **マクロ更新** | `domains/economy/macro-cycle`（**§1.2 第 1 段**） | `c`,`pi`,`z`,`c_prev` | 同左 | — |
| **T4** | **加入者市場** | `domains/economy/subscriber-market`（**§1.2 第 1 段**） | 料金・品質・規模 | `n`・`churn_acc` | **あり**（F1） |
| **T5** | **設備・世代** | `domains/economy/equipment-generations`（**§1.2 第 1 段**） | 設備格子・世代諸元 | `cov`・`cap`・品質 | — |
| **T6** | **集中指標・set-aside トリガ・世論・レジーム移行・規制手段** | **§1.2 第 2〜6 段** | 政治状態・集中指標 | 政治状態・規制パラメータ | **あり**（S2 接続義務） |
| **T7** | **労働** | **§1.2 第 7 段** | `wage_index`・人件費 | 離職率・ストライキ | **あり**（S2） |
| **T8** | **免許義務判定・制裁ラダー・重要規制裁定・独禁審査・ロビイング・選挙・オークション** | **§1.2 第 8〜14 段** | 免許・政治状態 | 免許・オークション結果・政権 | **あり**（S6・S7・S9） |
| **T9** | **営業費用・非現金仕訳**（維持費・減価償却・のれん償却） | `domains/economy/equipment-generations`／`balance/goodwill-intangibles` | 設備・免許・のれん | 償却累計額 | **あり**（S2／**非現金**） |
| **T10** | **資金調達・格付・利払** | `domains/economy/funding-credit` | 負債・EBIT 移動平均 | `debt`・`rating`・`ebit_ma4`・`undrawn`・**#109 `credit_streak`・#118 `interest_ma4`**（KI-50 是正） | **あり**（S3・F2） |
| **T11** | **法人税** | `contracts/cash-paths` | 課税所得 | — | **あり**（S8） |
| **T12** | **AI の倒産判定・退出**（清算） | **§1.2 第 15 段** | 現金・負債 | `Company.active` | **あり**（清算） |
| **T13** | **株式市場の自動執行**（段階的売出し・**AI 投資家プールの補充**） | `domains/capital-market/position-limits-and-pool`・`domains/capital-market/capital-actions` | `Pool_{t−1}`・処分待ち株式 | #54 `pending_disposal`（**株数**。現金・#48 `pool` は書かない） | **あり**（仕訳のみ） |
| **T14** | **ブラックアウト集合の再計算** | **§1.2 第 16 段** | 政治イベント予定 | #74 `blackout_set` | — |
| **T15** | **三表の確定**（＝ `LedgerBuffer` の集計） | **§1.2 第 17 段**／`balance/chart-of-accounts` | 当ティックの全仕訳 | `accounts`・`cash`・#48 `pool`・`pl_acc`・`cf_acc`・`retained`・**#92 `cum_ocf`・#94 `cum_ebit`・#90・#93** | — |
| **T16** | **株式市場の価格形成**（`V̂^pub` → `P̂` → `P`） | `domains/capital-market/price-formation` | **T15 で確定した三表** | `P̂`・`A`・`price_hist` | **なし** |
| **T17** | **履歴リングの更新** | `data/history-series` | 当ティックの指標 | #85 `hist`・#91 `delegation_log`・**#121 `event_log`・#122 `command_log`**（永続ログ2本・第0段。末尾） | — |
| **T18** | **不変条件の検査**（I-1〜I-7g ＋ 兄弟 18 件） | `verification/invariants` | 全状態・当ティック仕訳 | — | — |

### 1.2 1 ティックの実行順序（政治・法制側の 17 段）

`33` が担当する処理は次の順で実行する。**順序を変えてはならない**（決定性のため。FR-114・FR-821）。

```
1.  マクロ・加入者・財務の更新            （31 が担当。政治・法制側の入力）
2.  集中指標の算出                        AUC-22（S_top, HHI_nat）
3.  set-aside トリガの評価                AUC-23（ヒステリシス判定）
4.  世論の更新                            PL-3（O ← O + α(O* − O)）、SCANDAL の減衰
5.  レジーム移行の進行                    PL-9（連続値の線形移行 / 離散値の一括切替）
6.  規制手段の適用                        REG-1..9（料金上限・接続義務・USO）
7.  労働                                  domains/politics-law/labor-and-ai-exit（turnover → 費用・品質、u_strike 判定）
8.  免許の義務判定                        LIC-3..5（マイルストーン・年次免許料 S6）
9.  制裁ラダーの進行                      REG-16（是正命令 → 課徴金 S7）
10. 重要規制裁定                          phase 0/4 のとき: REG-13 開催判定 → 4 ティック前公示
                                          確定ティックのとき: u_ruling 判定 → 結果適用
11. 独禁審査                              申請 +T_review のとき: u_merger 判定 → 3 分岐適用
12. ロビイング                            LOB-3 の按分支出 S9、期間満了時に u_lobby / u_expose 判定
13. 選挙                                  phase 9/19 のとき: 得票率算出 → u_elec 抽選 → regime 更新
14. オークション                          phase 15: 登録締切・名簿公開
                                          phase 18: 入札受付（AUC-36 の実行可否判定）
                                          phase 19: AUC-4..12 で決済 → S6 → 免許発行
15. AI の倒産判定・退出処理               EXT-1..4
16. ブラックアウト集合の再計算            contracts/blackout-window（次ティック以降 20 ティック分を確定的に算出）
17. 会計基盤へのポスト                    全 S6/S7/S8/S9 を三表へ（FR-702 の全ティック検証対象）
```

---

### 1.3 §1.2 の内部順序の保存（**v1.1 で是正。`45` B-2**）

> **§1.2 は冒頭で「順序を変えてはならない（決定性のため。FR-114・FR-821）」と明記している。**
> **∴ 政治・法制側の 17 段の<u>相対順序</u>は本契約が変更してよいものではない。**

**v1.0 の誤り**: v1.0.3 は **労働（§1.2 第 7 段）を第 8〜14 段の後ろへ**、
**AI 倒産（§1.2 第 15 段）を株式市場の後ろへ**移していた。**いずれも根拠を示していなかった。**
また **T6 の対応範囲を「第 2〜15 段」と記していたが、実際に含むのは第 2〜6 段のみ**であった。

**v1.1 の是正**: **§1.2 の 17 段を相対順序どおりに復元した。** §1.1 の表の「所有」列に段番号を明記する。

| §1.2 の段 | v1.1 の割付 | §1.2 の段 | v1.1 の割付 |
|---|---|---|---|
| 第 1 段（`31` が担当） | **T2〜T5**（および T9〜T11。下記） | 第 15 段（AI 倒産） | **T12** |
| 第 2〜6 段 | **T6** | 第 16 段（ブラックアウト） | **T14** |
| **第 7 段（労働）** | **T7** | 第 17 段（会計ポスト） | **T15** |
| 第 8〜14 段 | **T8** | | |

> **他部品の段を §1.2 の段の<u>間</u>に挿入することは許される**（§1.2 が拘束するのは自らの 17 段の相対順序である）。
> **本契約が挿入したのは T9〜T11（`31` の非現金仕訳・資金調達・法人税）と T13（`32` の自動執行）である。**
> **`31` の処理が §1.2 第 1 段と第 15 段の間に分割される理由**:
> **法人税（`contracts/cash-paths` S8）は課税所得を要し、課税所得は §1.2 第 8〜14 段が生む S6・S7・S9 を織り込んだ後でなければ確定しない。**
> **∴ `31` の全処理を「第 1 段」に押し込むことは不可能である。**
> **§1.2 第 17 段自身が「全 S6/S7/S8/S9 を三表へ」と述べており、S8（法人税）が
> 政治・法制側の各段の後に算定されることを前提としている。**
>
> **倒産（T12）を価格形成（T16）の前に置くことの帰結**（v1.0 は逆だった）:
> **当ティックに倒産する上場 AI は、株価を付けられる前に退出する。**
> `33` EXT-4 は上場社数が 3 を下回りうることを認め、`32` FR-883 の検査対象を
> 「その時点で上場している全社」としているため、**この順序では退出済みの社は当ティックの検査対象に入らない。**
> **これは `33` の順序に従った帰結であり、本契約の設計判断ではない。**

**順序の根拠**（推測ではなく入力文書から導けるもののみを示す）:

| 制約 | 出所 |
|---|---|
| **T1（コマンド）が最初** | `domains/game/tick-operation-model` の 3 段「読む → 決める → 確定する」。プレイヤーは**前ティックの情報**で決める |
| **§1.2 の 17 段の相対順序を保存** | **§1.2 冒頭「順序を変えてはならない」**（FR-114・FR-821） |
| **T11（法人税）が T8 より後** | 課税所得は §1.2 第 8〜14 段の S6・S7・S9 を織り込む（§1.2 第 17 段の記述） |
| **T12（倒産）が T11 より後** | EXT-1 の資金枯渇判定は**当ティックの全ての現金移動が済んだ残高**で行う必要がある |
| **「記帳あり」の全段が T15 より前** | **`contracts/statement-close`。** I-2・I-4・I-5 が T18 で評価されるため |
| **T16（価格形成）が T15 より後** | `32` **v1.1.6** §3.2「`V̂^pub` は**当ティックで確定した三表**を入力とする」［確定］ |
| **T18 が最後** | すべての記帳と確定が済んだ状態で 5 恒等式を評価する |

### 1.4 ティック段への割付 — **§1.1 を正とする**

> **v1.0.2 の連番「段 2〜16」を撤回する**（`47` C-1）。
> **§1.1** が 4 文書にまたがる統合順序 **T0〜T18** を定めており、
> **労働・AI 退出・ブラックアウト再計算の 3 段は §1.1 では T6 の外に出ている。**
> **`40-02` v1.1 が同じ問題を「§1.1 を正」で決着させた先例に倣う。**

#### 1.4.1 `40-03` が所管する段

| 段 | 内容（**§1.2** の段番号） | 関数 | 節 |
|---|---|---|---|
| **T6** | 集中指標・set-aside トリガ・世論・レジーム移行・規制手段（**§1.2 第 2〜6 段**） | `Concentration` / `AuctionEngine.EvaluateTrigger` / `OpinionModel` / `RegimeTransition` / `UsoRules` / `AccessRules` | `domains/politics-law/auction-mechanics`・`regulation`・`elections-and-opinion` |
| **T7** | **労働**（§1.2 第 7 段） | `LaborModel.Step` | `domains/politics-law/labor-and-ai-exit` |
| **T8** | 免許義務判定・制裁ラダー・裁定・審査・ロビイング・選挙・**オークション**（**§1.2 第 8〜14 段**） | `LicenseFees` / `SanctionLadder` / `RulingEngine` / `MergerReviewEngine` / `LobbyEngine` / `ElectionEngine` / `AuctionEngine` | `domains/politics-law/*` |
| **T12** | **AI の倒産判定・退出**（§1.2 第 15 段） | `ExitEngine.Step` | `domains/politics-law/labor-and-ai-exit` |
| **T14** | **ブラックアウト集合の再計算**（§1.2 第 16 段） | `BlackoutCalendar.Recompute` | `contracts/blackout-window` |

**T8 内部の順序は §1.2 の第 8〜14 段の相対順序を保つ**（免許義務 → 制裁 → 裁定 → 審査 → ロビイング → 選挙 → オークション）。
**オークションが免許義務・制裁より後にある**ため、当ティックに発行された免許は当ティックの義務判定・制裁判定の対象にならない。

---

### 1.5 ティックパイプラインへの写像（**§1.1** の `T0`〜`T18` が正本）

**`40-02` が実装する処理は、§1.1 の段のどこに載るか**［拘束的］:

| **§1.1** の段 | `40-02` の節 | 内容 |
|---|---|---|
| **T1** コマンドの適用 | **`40-02` §2.3・§3・§4・§5** | **`C-09`〜`C-13`・`C-17`・`C-25` の受理判定と適用。約定は `P̂_{t−1}` 基準**（A-2） |
| **T3** マクロ更新 | `40-02` §7.1 | AR(2)・`r_f`・`ERP` |
| **T4** 加入者市場 | `40-02` §7.2 | 需要・シェア・`P-01` |
| **T7** 労働 | `40-02` §7.3 | 人件費（`σ_lab`。第 2 波待ち） |
| **T9** 営業費用・非現金仕訳 | `40-02` §7.3 | 減価償却・免許償却・**のれん償却（`P-22`）** |
| **T10** 資金調達・格付・利払 | `40-02` §7.4・§6.2 | `s` の下限の適用順序を含む |
| **T13** 株式市場の自動執行（段階的売出し・**AI 投資家プールの補充**） | **`40-02` §2.4** | **プール補充。入力は `Pool_{t−1}`（前ティック残高）であり当ティック内の順序に依存しない（`domains/capital-market/position-limits-and-pool`・`contracts/statement-close`）。<u>記帳のみ</u>（`LedgerBuffer` への仕訳追加）。残高反映は `T15` の集計に一本化する** |
| **T15** 三表の確定 | `40-02` §9.2 | —— |
| **T16** 株式市場の価格形成 | **`40-02` §2.1** | **`V̂^pub` → `P̂` → `P`。★ `T15` の確定三表を入力とする。<u>記帳なし</u>** |
| **T18** 不変条件の検査 | `40-02` §9 | **I-1〜I-6 ＋ I-7a〜I-7h**（`verification/invariants` の 14 件が正本）＋ 兄弟 18 件 |

> ### **約定は `P̂_{t−1}` で行う。**
> **`40-01` §2.2 は FR-823（発注前の約定見積りと実際の約定結果の<u>差分ゼロ</u>が受入基準）から
> 「見積り時点で観測可能なのは `P̂_{t−1}` しかない」ことを導いている。これは `40-02` の論拠より強い。**
> **`P̂_t` で約定すると、見積りと結果が<u>原理的に</u>一致しえない。**
>
> **`INV-M-PHAT` の検査はこの順序で容易になる** —— **`T1` の約定は `#45 A` を動かすが `#46 P̂` を動かさず、
> `P̂` は `T16` でのみ更新される。∴ `P̂` の系列は単一の更新点しか持たず、`P̂ = V̂^pub·e^m` の検査対象が一意に定まる。**

### 1.6 1 ティックの 3 段（FR-102）

| 段 | 内容 | 画面 |
|---|---|---|
| **読む** | 前四半期の決算（三表）、加入者 4 KPI、ネットワーク品質、競合の公表情報、マクロ 4 帯、規制状態、**カウントダウン群**（次の選挙／オークション／世代交代告知／資本政策の残りフリーティック数）、小粒事象インボックス | SC-01 ダッシュボード起点 |
| **決める** | `30` §2.2 の局面に応じて提示された意思決定項目に対する操作。**すべて `contracts/commands-events` のコマンドとして発行される** | SC-10〜SC-29 |
| **確定する** | 「四半期を確定」ボタン。**実時間経過では進行しない**（FR-102）。確定直後にオートセーブ（`30` §14.2） | SC-01 |

- **確定は取り消せない。** ただし確定前は、その四半期に発行したコマンドを個別に取り消せる（発行順に巻き戻す）。
  これは `contracts/commands-events` のコマンド集合が閉じていることで機械的に成立する。
- **未対応の小粒事象があるまま確定できる。** 強制しない（企画書 §4.3 は「対応の要否と優先順位の判断」を求めており、
  「全件対応」を求めていない）。確定時に未対応件数を非モーダルで表示する。

<!-- b1b3-追補 -->

### 1.7 由来 —— 企画書の四半期ティックと操作 3 段（`10` §4.1）

**計画 2.12.3 の割当表が「四半期ティック＝段の骨格。CT-02 の由来」として本契約に割り当てた節である。**
本契約 §1.6 の 3 段表（`30` §2.1 由来）の**出典**にあたる。

> **【追補移送】移送元 `10` §4.1 L250–258（**9 行**・現物実測）。逐語。要約 `c` ＝ 0。**〔B-1 の解消。`47-coverage-holes-fix.md`〕


シミュレーションの基本ティックは**四半期**を想定する（粒度の最終確定は Phase 1）。
1 ティックあたりのプレイヤー操作は次の 3 段構成とする。

1. **読む**: 前四半期の決算（三表）、加入者数・ARPU・解約率、ネットワーク品質指標、競合の動き、マクロ指標、規制環境。
2. **決める**: 設備投資、料金プラン改定、販売/広告、人員、資金調達、株式・自社株、政治・法務対応。
3. **確定する**: 四半期を進め、結果を次ティックの「読む」で受け取る。


---

### 1.8 政治・法制側の段の入口 —— 実行モデル（`40-03` §0.4）

**計画 2.12.3 の割当表が本契約に割り当てた節である。**本契約 §1.4.1 が `40-03` の所管段を定めるのに対し、本節は**その段が呼ばれる入口の署名**を定める。

> **【追補移送】移送元 `40-03` §0.4 L88–104（**17 行**・現物実測）。逐語。要約 `c` ＝ 0。**〔B-1 の解消。`47-coverage-holes-fix.md`〕


**`EffectBuffer` は存在しない**（`47` C-2）。**`40-01` の 2 経路に接続する。**

```csharp
// `40-03` の各段の入口。40-01 の Tick から呼ばれる
static void Step(WorldState s, in PoliticsParams P,
                 ref LedgerBuffer ledger,      // 記帳（40-01 §4.1）
                 ref List<GameEvent> events);  // UI・チュートリアル・実績（40-01 §5.4）
```

- **記帳は `Ledger.Post(ref ledger, new JournalEntry(Company, Account, Amount, Fs))` のみ。**
  **`Account` は必須である**（`balance/chart-of-accounts` の 43 科目）。**現金系（A-01／A-02／A-11）は `Fs` 必須。**
- **乱数**は `Rng.Next(streamId, key0, key1, key2)` のみ。**`drawIndex` は `40-03` の全抽選点で 0 固定。**

---


---


## 2. 当事者ごとの義務

| 当事者 | 義務 | 未達時の帰結 |
|---|---|---|
| `domains/politics-law/*`（生成側） | §1.2 の 17 段の**相対順序を変更しない**（FR-114・FR-821） | 決定性が破れ、同一シードで倒産する会社の集合が変わる（免許返還 → ロット数 → 決済価格 → S6 へ波及） |
| `domains/economy/*`・`domains/capital-market/*`・`domains/game/*`（生成側） | 自部品の処理を §1.1 の段に割り付け、**記帳ありの段を T15 より前に置く** | I-2・I-4・I-5 が T18 で破れる |
| 全 L2 部品 | 段の「読む／書く」欄に無いフィールドを当該段で書かない（書き込み権は `contracts/state-ownership`） | `contracts/state-ownership` の `INV-O-3`（`docs` の「書く」列と所有表の CI 照合）が落ちる |
| `data/serialization`・`verification/invariants`・`process/implementation-plan`（消費側） | 段番号 `T<n>` を本契約の綴りでのみ引用する（独自採番をしない） | 3 段の衝突と範囲のずれが再発する |

## 3. この契約が守られていることの検査

- **`INV-T-1`** 段は全順序であり欠番・重複がない。
- **`INV-T-2`** ある段が書くフィールドを、より前の段が読む場合、それは前ティックの値である（決定論の前提）。
- **`INV-T-3`** 記帳ありの段の仕訳は T15 で必ず三表に反映される。
- 受入テスト: ゴールデントレース回帰（`contracts/rounding-determinism`）＋ `verification/invariants` の全ティック検査。
- 機械検査の登録先: `verification/ci-checks`。

## 4. 由来

**なぜ契約に昇格させたか**: 9 文書＋4 レビューが `T<n>` を参照し、既に 3 段の衝突と範囲のずれが発生していたため（計画 §2.2 証拠 2）。

| 本契約の節 | 移送元（旧座標） | 実測行数 |
|---|---|---|
| §1.1 | 旧 `40-01` §2.1 L88–116 | 29 |
| §1.2 | 旧 `33` §11.2 L2792–2820 | 29 |
| §1.3 | 旧 `40-01` §2.1.2 L162–205 | 44 |
| §1.4・§1.4.1 | 旧 `40-03` §2 L122–156（**うち §2.1「相違一覧と訂正」L129–141＝13 行は履歴へ**） | 35（うち移送 22） |
| §1.5 | 旧 `40-02` §1.1 L67–92 | 26 |
| §1.6 | 旧 `30` §2.1 L173–185 | 13 |
| §1.7 〔**【追補移送・B-1】**〕 | 旧 `10` §4.1 L250–258 | 9 |
| §1.8 〔**【追補移送・B-1】**〕 | 旧 `40-03` §0.4 L88–104 | 17 |

**本契約が所有しない参照**: 旧 `40-01` §2.1.1 L117–161 は `contracts/statement-close` が所有する。

**旧参照 → 新参照の対照表**（本文中で書き換えた参照の全件）:

| 旧参照 | **現在の表記**（D2-13 適用後） | **段 7 の最終形**（部品パス） |
|---|---|---|
| `33` §11.2 | 本契約 §1.2 | 本契約 §1.2 |
| `31`（マクロ・加入者・財務の更新） | `31` | `domains/economy/*` |
| `31` §3 | `domains/economy/macro-cycle` | `domains/economy/macro-cycle` |
| `31` §4 | `domains/economy/subscriber-market` | `domains/economy/subscriber-market` |
| `31` §5・§5.1 | `domains/economy/equipment-generations` | `domains/economy/equipment-generations` |
| `31` §6 | `domains/economy/funding-credit` | `domains/economy/funding-credit` |
| `31` §8.1 | `contracts/cash-paths` | `contracts/cash-paths` |
| `31` §13.3.1 | `contracts/cross-domain-invariants` | `contracts/cross-domain-invariants` |
| `32` §3・§3.2 | `domains/capital-market/price-formation` | `domains/capital-market/price-formation` |
| `32` §4（インパクト） | `domains/capital-market/market-impact` | `domains/capital-market/market-impact` |
| `32` §5.4 | `domains/capital-market/position-limits-and-pool` | `domains/capital-market/position-limits-and-pool` |
| `32` §9.6 | `domains/capital-market/capital-actions` | `domains/capital-market/capital-actions` |
| `33` §8（労働）・EXT 系 | `domains/politics-law/labor-and-ai-exit` | `domains/politics-law/labor-and-ai-exit` |
| `33` §10.3（ブラックアウト） | `contracts/blackout-window` | `contracts/blackout-window` |
| `34` §4.2 | `contracts/commands-events` | `contracts/commands-events` |
| `35` §9.1b | `data/history-series` | `data/history-series` |
| `40-01` §2.1 | 本契約 §1.1 | 本契約 §1.1 |
| `40-01` §2.1.1 | `contracts/statement-close` | `contracts/statement-close` |
| `40-01` §7.2（数値 API） | `data/types-ids` | `data/types-ids` |
| `40-02`（株式市場の詳細設計） | `40-02` | `domains/capital-market/*` |
| `40-03`（政治・法制の詳細設計） | `40-03` | `domains/politics-law/*` |
| `41` §7 | `contracts/commands-events` | `contracts/commands-events` |
| `41` §8・§8.1 | `verification/invariants` | `verification/invariants` |
| `42` §7 | `balance/chart-of-accounts` | `balance/chart-of-accounts` |
| `42` §8 | `balance/goodwill-intangibles` | `balance/goodwill-intangibles` |
| `45` B-1・B-2／`47` C-1 | `45` | `history/review-findings-tracking` |
| `30` §2.1・§2.2・§14.2 | `domains/game/tick-operation-model` | `domains/game/tick-operation-model` |
