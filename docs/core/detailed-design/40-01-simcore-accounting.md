# 詳細設計 40-01 — シミュレーションコアと会計エンジン

| 項目 | 内容 |
|---|---|
| 文書ID | docs/core/detailed-design/40-01-simcore-accounting.md |
| 工程 | **Phase 3（詳細設計）** — 40 系モジュール詳細設計の第 1 本 |
| 読者 | **Phase 4（実装）の担当者。本書と入力文書だけでコードを書けることを目標とする。** |
| レビュー | `docs/45-review-40-01.md`（判定「**不合格・差し戻し**」。Blocker 3・Major 5・Minor 4）→ **v1.1 で全件対応**。**再レビュー（同書 § v1.1）の判定は「条件付き合格」**（12 件全件解消）。**残余 Major 2・Minor 3 を v1.1.1 で是正** |
| 対象モジュール | `Carrier.Core`（Model／Ledger／Rules／Commands／Rng）・`Carrier.Verification`・`Carrier.Persistence` |
| 対象外 | UI（`docs/35`／40-02 以降）・Steam 統合（`docs/core/architecture.md` §4.5）・ハーネス（`docs/core/architecture.md` §7.4） |

### 入力文書の照合表（**すべて実確認。v1.1 で全 8 文書のヘッダを再度開いて確認した**）

| 文書 | 版 | 本書が受領した主な内容 |
|---|---|---|
| `docs/core/game-design.md` | **v1.1.8** | DI 27 項目・委任 6 項目の方針パラメータ・小粒事象カタログ §11.2 |
| `docs/core/economy.md` | **v1.3.4** | マクロ 3 変数・加入者モデル・設備会計・借入/格付・ROIC・faucet/sink 18 経路・**§2.1 丸め 19 箇所**・**§13.3.1 `COMMIT_i`／`L_capex`**・**§4.8-1 CS-1／CS-2** |
| `docs/core/stock-market.md` | **v1.1.8** | 価格 3 層分解・インパクト経路独立形・**§4.2.1（`Φ` の単独評価の禁止・因数分解形 `Ψ`・定義域）**・(A)(D)(D-2)・発行承認枠・IPO 公開算定式・§17 パラメータ表 |
| `docs/core/politics-law.md` | **v1.2.10** | §11.1 政治状態 14 変数・**§11.2 実行順序 17 段**・PL-12 乱数鍵・LIC-13b/13c・AUC-8b/INV-BOND・LAB-0 |
| `docs/core/architecture.md` | **v1.2.2** | モジュール境界 R-1〜R-4・コマンド一本化・カウンタ方式 RNG・数値型・セーブ機構・**ヘッドレス 3ms/tick** |
| `docs/design-origin/35-ui-design.md` | **v1.3** | 履歴保持粒度 §9.1b（20 ティックのリング）・非開示の静的ラベル |
| `docs/core/data-model.md` | **v1.1.10** | **`[GameState]` 174 フィールド**（トップレベル 93・**採番 #1〜#94 で #89 欠番**／エンティティ 14 型 81）・SER-1〜7・コマンド 28 種・不変条件写像（I-7f を含む） |
| `docs/core/balance-sheet.md` | **v1.2.8** | **43 科目**（**`P-23` USO 基金拠出を含む**）・恒等式の科目割当・§7.5.1 の `P-08` 算式・**§7.7 の `WC_min` 基数**・**A-12/A-13/L-04/P-22 のれん**・**LIC-BS**・初期値 |

### 規律

- **制度設計を再開しない。** 上記文書が正本である。**矛盾・未規定を発見した場合は §10 の疑義に登録し、部長判断に付す。**
- **他文書を編集しない。**
- **借用した数値は「所有文書＋版」とともに 1 回だけ書く。**他所では**節を参照し数字を繰り返さない**
  （版差し替え時に陳腐化する箇所を 1 点に閉じるため）。

---

## 1. モジュール構成と依存

`docs/core/architecture.md` §4.1 の構成を、本書の対象範囲について具体化する。**依存の向きは一方向であり R-1〜R-4 で機械検査される。**

```
Carrier.Core                     ★ エンジン非依存・UI 非依存・純 .NET
 ├ Carrier.Core.Model            型（Money/Fx/EntityId/Phase/Ring）・[GameState] 定義（docs/core/data-model.md §2/§3）
 ├ Carrier.Core.Ledger           元帳・勘定・仕訳・faucet/sink 帰属（docs/core/balance-sheet.md §7）
 ├ Carrier.Core.Rules            経済（31）・株式（32）・政治法制（33）の規則実装
 ├ Carrier.Core.Commands         ICommand の閉集合（docs/core/data-model.md §7）と受理判定
 └ Carrier.Core.Rng              カウンタ方式 RNG・DetMath（docs/core/architecture.md §5.4）
Carrier.Verification             不変条件（I-1〜I-7g ＋ 兄弟 18 件）。★リリースビルドに同梱
Carrier.Persistence              直列化・スキーマ版・マイグレーション・原子的書込
```

**本書が定める公開 API はこの 3 アセンブリの境界に限る。** 内部構造は実装者の裁量とするが、
**§2 の段の入出力・§4 の元帳 API・§5 のコマンド機構は本書の指定に従うこと**（検証と接触面がこれに依存するため）。

### 1.1 中心となる型

```csharp
public readonly record struct Money(long Raw);        // 通貨最小単位 CU。NFR-010
public readonly record struct Fx(long Raw);           // Q32.32 固定小数点。docs/core/architecture.md §5.2
public readonly record struct EntityId(int Value);    // 0 = 無効・未割当（docs/core/data-model.md §2.1）
public readonly record struct TickIndex(int Value);
public readonly record struct Phase(int Value);       // [NotForDisplay]。int への暗黙変換を持たない

public sealed class WorldState { /* docs/core/data-model.md v1.1.10 §3 の 93 トップレベルフィールド（#89 欠番・採番 #1〜#94） */ }

public interface ICommand { }                         // 閉集合。docs/core/data-model.md §7
public interface IPolicy { IEnumerable<ICommand> Decide(IWorldStateView view); }
```

```csharp
// ティックの唯一の入口。docs/core/architecture.md §5.1
public static TickResult Tick(WorldState s, IReadOnlyList<ICommand> commands);

public sealed record TickResult(
    WorldState  Next,          // 新しい状態（s は変更しない）
    IReadOnlyList<GameEvent> Events,   // UI・チュートリアル・実績が購読する（§5.4）
    IReadOnlyList<Rejection> Rejected  // 受理されなかったコマンドと理由（§5.2）
);
```

> **`Tick` は純関数である。** 時刻・乱数源・I/O・並列性をこの関数の外に置かない（`docs/core/architecture.md` §5.1）。
> 内部で可変バッファを用いてよいが、**呼び出し側から観測できる副作用を持たない。**

---

## 2. Tick パイプライン

### 2.1 統合実行順序

**`docs/core/politics-law.md` §11.2 は 33 自身の 17 段を定めるが、その第 1 段は「`docs/core/economy.md` が担当」、第 17 段は「会計基盤へのポスト」であり、
4 文書にまたがる全体順序は本書が初めて統合する。**

**段ごとに「所有文書／読む／書く／元帳へ記帳するか」を明示する。**

| # | 段 | 所有（`docs/core/politics-law.md` §11.2 の段番号） | 読む | 書く | **記帳** |
|---|---|---|---|---|---|
| **T0** | **コマンドの受理判定**（§5.2） | 34 §4.2 | 全状態 | — | — |
| **T1** | **コマンドの適用** | 41 §7 | 全状態 | 発注列・保有・免許申請・委任設定ほか | **あり** |
| **T2** | **capex 支払**（`L_capex` の 50/30/20%） | 31 §13.3.1（**33 第 1 段の内数**） | #88 `capex_orders` | 設備 | **あり**（S1） |
| **T3** | **マクロ更新** | 31 §3（**33 第 1 段**） | `c`,`pi`,`z`,`c_prev` | 同左 | — |
| **T4** | **加入者市場** | 31 §4（**33 第 1 段**） | 料金・品質・規模 | `n`・`churn_acc` | **あり**（F1） |
| **T5** | **設備・世代** | 31 §5（**33 第 1 段**） | 設備格子・世代諸元 | `cov`・`cap`・品質 | — |
| **T6** | **集中指標・set-aside トリガ・世論・レジーム移行・規制手段** | **33 第 2〜6 段** | 政治状態・集中指標 | 政治状態・規制パラメータ | **あり**（S2 接続義務） |
| **T7** | **労働** | **33 第 7 段** | `wage_index`・人件費 | 離職率・ストライキ | **あり**（S2） |
| **T8** | **免許義務判定・制裁ラダー・重要規制裁定・独禁審査・ロビイング・選挙・オークション** | **33 第 8〜14 段** | 免許・政治状態 | 免許・オークション結果・政権 | **あり**（S6・S7・S9） |
| **T9** | **営業費用・非現金仕訳**（維持費・減価償却・のれん償却） | 31 §5.1／42 §8 | 設備・免許・のれん | 償却累計額 | **あり**（S2／**非現金**） |
| **T10** | **資金調達・格付・利払** | 31 §6 | 負債・EBIT 移動平均 | `debt`・`rating`・`ebit_ma4`・`undrawn`・**#109 `credit_streak`・#118 `interest_ma4`** | **あり**（S3・F2） |
| **T11** | **法人税** | 31 §8.1 | 課税所得 | — | **あり**（S8） |
| **T12** | **AI の倒産判定・退出**（清算） | **33 第 15 段** | 現金・負債 | `Company.active` | **あり**（清算） |
| **T13** | **株式市場の自動執行**（段階的売出し・**AI 投資家プールの補充**） | 32 §5.4・§9.6 | `Pool_{t−1}`・処分待ち株式 | #54 `pending_disposal`（**株数**。現金・#48 `pool` は書かない） | **あり**（仕訳のみ） |
| **T14** | **ブラックアウト集合の再計算** | **33 第 16 段** | 政治イベント予定 | #74 `blackout_set` | — |
| **T15** | **三表の確定**（＝ `LedgerBuffer` の集計） | **33 第 17 段**／42 §7 | 当ティックの全仕訳 | `accounts`・`cash`・#48 `pool`・`pl_acc`・`cf_acc`・`retained`・**#92 `cum_ocf`・#94 `cum_ebit`・#90・#93** | — |
| **T16** | **株式市場の価格形成**（`V̂^pub` → `P̂` → `P`） | 32 §3 | **T15 で確定した三表** | `P̂`・`A`・`price_hist` | **なし** |
| **T17** | **履歴リングの更新** | 35 §9.1b | 当ティックの指標 | #85 `hist`・#91 `delegation_log`・**#121 `event_log`・#122 `command_log`** | — |
| **T18** | **不変条件の検査**（I-1〜I-7g ＋ 兄弟 18 件） | 41 §8 | 全状態・当ティック仕訳 | — | — |

#### 2.1.1 「記帳」と「三表の確定」の分離（**v1.1 で明確化。`docs/45` B-1**）

> **本書における「記帳」とは `Ledger.Post(ref LedgerBuffer buf, …)` による<u>仕訳の追加</u>であり、
> 勘定残高を動かす操作ではない**（§4.1）。
> **勘定残高・現金・#48 `pool`・三表が動くのは T15（三表の確定）の 1 段のみである。**

> ### **【拘束的】T15 以外の段は `LedgerBuffer` にしか書かない。**
> ### **`accounts`・`cash`・`pool` を直接代入する経路は T15 の集計処理にのみ存在してよい。**
>
> **とくに #48 `pool` は §4.5 が I-2／I-5 の現金集計に含める量であり、
> 「補充額を `pool` に直接加算し、かつ同額の仕訳も積む」と<u>同じ補充が 2 経路で入り I-5 が破れる。</u>**
> **これは B-1 と同一の失敗様式である**（v1.1.1 で明示。`docs/45` R-1）。
> **`Ledger.Post` 以外から `pool` を書けないよう、`WorldState` 側で書込アクセスを
> `Carrier.Core.Ledger` の集計処理に限定する**（アーキテクチャテストで検査）。
>
> **上表「書く」列の読み方**: **T15 以外の段の「書く」は「`LedgerBuffer` に仕訳を積む」および
> 「現金・勘定以外の状態（株数・免許・政治状態など）を更新する」ことを指す。**
> **現金・勘定・`pool` は含まれない。**

**∴ 不変条件の成立要件は次の 1 行に還元される**:

> ### **「記帳あり」の段は、すべて T15 より前に置かなければならない。**
> ### **T15 より後に置いてよいのは「記帳なし」の段だけである。**

**v1.0 の誤り（`docs/45` B-1）**: v1.0.3 までは三表確定の後に **T12（株式市場・プール補充）** と
**T13（AI 倒産・清算）** を置いていた。**本書自身が T2・T8 を三表確定の前に置いた論証
（「三表確定に含まれなければ I-2 が破れる」）が、この 2 段に適用されていなかった。**
とくに **#48 `pool` は §4.5 が I-2／I-5 の現金集計に含めている量**であり
（`Σ_company(cash ＋ bid_bond_locked) ＋ pool`）、**確定後に動かせば
リリースビルドで I-2 違反 → 緊急セーブ ＋ 安全停止（§9）が常時発生しうる。**

**v1.1 の是正**:

| 段 | v1.0 の位置 | v1.1 の位置 | 理由 |
|---|---|---|---|
| **AI 倒産・退出**（清算） | 三表確定の**後** | **T12（三表確定の前）** | 清算は現金を動かす。**`docs/core/politics-law.md` 第 15 段は元から会計ポスト〈第 17 段〉の前にある** |
| **プール補充・段階的売出し** | 三表確定の**後**（T12 に同居） | **T13（三表確定の前。仕訳のみ）** | いずれも現金集計を動かす。**`pool` は「非現金外生」ではない**（v1.0 の注記は誤り。`docs/45` m-2）。**残高反映は T15 の集計に一本化する**（v1.1.1。`docs/45` R-1） |
| **価格形成**（`V̂^pub` → `P̂` → `P`） | 同上 | **T16（三表確定の後）** | **記帳を伴わない。**かつ `docs/core/stock-market.md` **v1.1.6** §3.2 が「`V̂^pub` は**当ティックで確定した三表**を入力とする」と確定している |

> **すなわち v1.0 の T12 は「記帳を伴う自動執行」と「記帳を伴わない価格形成」を 1 段に混ぜていた。**
> **v1.1 は両者を T13 と T16 に分離し、三表確定を挟む形にした。**
> **プール補充が三表確定の前に移っても `docs/core/stock-market.md` §5.4 と矛盾しない** ——
> **補充式の入力は `Pool_{t−1}`（前ティックの残高）であり、当ティック内の順序に依存しない。**
> これは同節が「売却が補充を加速しない」ことの構造的保証として述べていることそのものである。

#### 2.1.2 `docs/core/politics-law.md` §11.2 の内部順序の保存（**v1.1 で是正。`docs/45` B-2**）

> **`docs/core/politics-law.md` §11.2 は冒頭で「順序を変えてはならない（決定性のため。FR-114・FR-821）」と明記している。**
> **∴ 33 の 17 段の<u>相対順序</u>は本書が変更してよいものではない。**

**v1.0 の誤り**: v1.0.3 は **労働（33 第 7 段）を第 8〜14 段の後ろへ**、
**AI 倒産（33 第 15 段）を株式市場の後ろへ**移していた。**いずれも根拠を示していなかった。**
また **T6 の対応範囲を「第 2〜15 段」と記していたが、実際に含むのは第 2〜6 段のみ**であった。

**v1.1 の是正**: **33 の 17 段を相対順序どおりに復元した。** 上表の「所有」列に段番号を明記する。

| 33 の段 | v1.1 の割付 | 33 の段 | v1.1 の割付 |
|---|---|---|---|
| 第 1 段（31 が担当） | **T2〜T5**（および T9〜T11。下記） | 第 15 段（AI 倒産） | **T12** |
| 第 2〜6 段 | **T6** | 第 16 段（ブラックアウト） | **T14** |
| **第 7 段（労働）** | **T7** | 第 17 段（会計ポスト） | **T15** |
| 第 8〜14 段 | **T8** | | |

> **他文書の段を 33 の段の<u>間</u>に挿入することは許される**（33 が拘束するのは自らの 17 段の相対順序である）。
> **本書が挿入したのは T9〜T11（`docs/core/economy.md` の非現金仕訳・資金調達・法人税）と T13（`docs/core/stock-market.md` の自動執行）である。**
> **`docs/core/economy.md` の処理が 33 第 1 段と第 15 段の間に分割される理由**:
> **法人税（31 §8.1 S8）は課税所得を要し、課税所得は 33 第 8〜14 段が生む S6・S7・S9 を織り込んだ後でなければ確定しない。**
> **∴ 31 の全処理を「第 1 段」に押し込むことは不可能である。**
> **`docs/core/politics-law.md` §11.2 第 17 段自身が「全 S6/S7/S8/S9 を三表へ」と述べており、S8（法人税）が
> 33 の各段の後に算定されることを前提としている。**
>
> **倒産（T12）を価格形成（T16）の前に置くことの帰結**（v1.0 は逆だった）:
> **当ティックに倒産する上場 AI は、株価を付けられる前に退出する。**
> `docs/core/politics-law.md` EXT-4 は上場社数が 3 を下回りうることを認め、`docs/core/stock-market.md` FR-883 の検査対象を
> 「その時点で上場している全社」としているため、**この順序では退出済みの社は当ティックの検査対象に入らない。**
> **これは `docs/core/politics-law.md` の順序に従った帰結であり、本書の設計判断ではない。**

**順序の根拠**（推測ではなく入力文書から導けるもののみを示す）:

| 制約 | 出所 |
|---|---|
| **T1（コマンド）が最初** | `docs/core/game-design.md` §2.1 の 3 段「読む → 決める → 確定する」。プレイヤーは**前ティックの情報**で決める |
| **33 の 17 段の相対順序を保存** | **`docs/core/politics-law.md` §11.2 冒頭「順序を変えてはならない」**（FR-114・FR-821） |
| **T11（法人税）が T8 より後** | 課税所得は 33 第 8〜14 段の S6・S7・S9 を織り込む（33 §11.2 第 17 段の記述） |
| **T12（倒産）が T11 より後** | EXT-1 の資金枯渇判定は**当ティックの全ての現金移動が済んだ残高**で行う必要がある |
| **「記帳あり」の全段が T15 より前** | **§2.1.1。** I-2・I-4・I-5 が T18 で評価されるため |
| **T16（価格形成）が T15 より後** | `docs/core/stock-market.md` **v1.1.6** §3.2「`V̂^pub` は**当ティックで確定した三表**を入力とする」［確定］ |
| **T18 が最後** | すべての記帳と確定が済んだ状態で 5 恒等式を評価する |

### 2.2 コマンドが参照する価格（`docs/core/stock-market.md` v1.1.6 §8.1 で確定）

> **T1 のコマンド適用は、`P̂_{t−1}`（前ティック末の参照価格）＋ 当ティック内の累積インパクトで約定する。**

**導出**: FR-823 は「**発注前に正確な約定見積り（数量・平均単価・総額・インパクト）を表示し、実際の約定結果が見積りと一致すること**」を
要求する（差分ゼロが受入基準）。**見積りは「決める」段でプレイヤーに提示される** —— その時点で観測可能な参照価格は
`P̂_{t−1}` しかない。**T16 で更新される `P̂_t` を約定に用いると、見積りと結果が原理的に一致しない。**
∴ **約定価格の基準は `P̂_{t−1}` でなければならない。**

- 同一ティック内の複数注文は、`docs/core/stock-market.md` §4.2 の**大域累積 `A` のポテンシャル形** `Φ_t(A)` により経路独立に評価する
  （分割しても総額が変わらない。`docs/core/architecture.md` §5.5 制約 3）。
- **`docs/core/stock-market.md` **v1.1.6** §8.1 が「約定は `P̂_{t−1}` を基準とする」［確定］と明文化した**（旧疑義 SC-2）。
  **本書 v1.0 の導出がそのまま正本へ昇格したものであり、v1.1 は当該規定に従う。**

### 2.3 計算量とヘッドレス 3ms/tick の予算

`docs/core/architecture.md` §8.2 の派生要件（ヘッドレス 1 ティック中央値 ≦ 3ms、常時検証 ON）に対する段別の見積り。
**最大規模構成**（マーケット 6・事業主体 7・世代 5・上場 4 銘柄）。

| 段 | 主要ループ | 概算演算回数 | 予算［本書］ |
|---|---|---|---|
| **T0・T1** | コマンド数 × 受理判定・適用 | ≦ 10^2 | 0.05ms |
| **T2** | `capex_orders`（高々 7 社 × 2 ティック分） | ≦ 10^2 | 0.01ms |
| **T3** | マクロ 3 変数 | 10^1 | 0.00ms |
| **T4** | **6 × 3 × 7 ＝ 126 セル**（選択関数・ARPU・解約） | ≦ 10^3 | 0.30ms |
| **T5** | **7 × 6 × 5 ＝ 210 セル** | ≦ 10^3 | 0.20ms |
| **T6・T7・T8**（33 第 2〜14 段） | 政治 14 状態 ＋ 免許 ≦ 30 ＋ ロット ≦ 5 ＋ 抽選 6 点 ＋ 労働 7 社 | ≦ 10^3 | **0.41ms** |
| **T9**（非現金仕訳） | 210 設備セル ＋ 免許 ＋ のれん | ≦ 10^3 | 0.20ms |
| **T10・T11**（資金調達・格付・利払・法人税） | 7 社 | 10^2 | 0.05ms |
| **T15**（三表の確定） | **全勘定科目**（`docs/core/balance-sheet.md` §7）**× 7 社** ＋ 累積値・フラグ更新 | ≦ 10^3 | 0.20ms |
| **T16**（価格形成） | 上場 4 銘柄 × DCF（`H_fc = 20` 期） | ≦ 10^3 | 0.40ms |
| **T12・T13・T14・T17**（倒産・自動執行・ブラックアウト・履歴） | 7 社 ＋ 20 ティック分のリング | ≦ 10^2 | 0.05ms |
| **T18** | **恒等式 5 本 × 7 社 ＋ 帰属検査 ＋ 健全性** | ≦ 10^3 | **0.30ms** |
| **小計** | | **≦ 10^4 オーダー** | **2.17ms** |
| 予備（GC・分岐予測ミス・低速機） | | | 0.83ms |
| **合計** | | | **3.00ms** |

> **`docs/core/architecture.md` §8.1 は上限割当（コア 40ms）、§8.2 は達成目標（3ms）である。**両者は両立する（3 ≦ 40）。
> **P-7 の合否判定は §8.2 の 3ms 単独で行う**（`docs/core/architecture.md` v1.2 M-6）。

**予算を守るための実装規約**（`docs/core/architecture.md` §8.4）:

1. **固定長配列で保持し添字順に反復する。**`Dictionary`／`HashSet` の列挙を使わない（決定論と性能の双方）。
2. **ティック経路で LINQ を使わない。** 可読性のための使用は初期化と UI 側に限る。
3. **ティック処理でヒープ確保を行わない。** 作業領域は事前確保して再利用し、**定常状態の gen0 確保量を CI で計測する。**
4. **ダブルバッファ**（前ティック状態・現ティック状態の 2 面）。毎ティックの全状態コピーはしない。

---

## 3. 状態管理

### 3.1 `[GameState]` の実装型対応

**`docs/core/data-model.md` v1.1.10 §3 の 174 フィールド**（トップレベル 93・エンティティ型内部 81／14 型）を実装する。
**型の対応は `docs/core/data-model.md` §1.2 の型体系に従う。本書は繰り返さない。**

**#89 の扱い（欠番）**:

```csharp
// docs/core/data-model.md v1.1.7: #89 employees は [Derived] へ降格し欠番として予約。
//                   #90 ever_positive_ocf・#91 delegation_log・#92 cum_ocf・#93 ever_positive_ebit・#94 cum_ebit。
// [Field(89)] は永久に使用しない（SER-5）。
```

- **フィールド ID（`[Field(n)]`）は §6 の直列化に用いる番号であり、`docs/core/data-model.md` §3 の番号と 1 対 1 に対応させる。**
- **#89 を再利用しない**ことを §8 のマニフェスト照合で機械的に検査する（**#90 が最新の採番である**）。

### 3.2 `CapexOrder` と `COMMIT_i`

```csharp
public readonly record struct CapexOrder(
    EntityId Company, EntityId Market, int Gen, Money Amount, TickIndex OrderTick);

// docs/core/economy.md v1.3.3 §13.3.1: L_capex = 2、支払 50%/30%/20%
public const int LCapex = 2;

public static Money Installment(in CapexOrder o, TickIndex t)
{
    int k = t.Value - o.OrderTick.Value;          // 0,1,2
    if (k < 0 || k > LCapex) return Money.Zero;
    Money a = o.Amount;
    Money i0 = Round.Floor(a, 50, 100);           // ⌊0.5·P⌋
    Money i1 = Round.Floor(a, 30, 100);           // ⌊0.3·P⌋
    return k switch { 0 => i0, 1 => i1, _ => a - i0 - i1 };  // 残余は最終期（docs/core/economy.md §2.1 #19）
}

public static Money Commit(in WorldState s, EntityId co)   // [Derived]
{
    Money sum = Money.Zero;
    foreach (ref readonly var o in s.CapexOrders.Span)      // 添字順
        if (o.Company == co)
            for (int k = s.Tick.Value - o.OrderTick.Value + 1; k <= LCapex; k++)
                sum += Installment(o, new TickIndex(o.OrderTick.Value + k));
    return sum;
}
```

- **`COMMIT_i` は状態ではない**（`docs/core/data-model.md` §4）。**列から毎回再計算する。**
- **支払完了（`t > OrderTick + L_capex`）の発注は列から除去する**（`docs/core/data-model.md` §2.7b）。
  **`License` が履歴として残るのとは対照的である。混同しないこと。**
- **`COMMIT_i` を控除する 2 箇所**: `docs/core/politics-law.md` AUC-31 の入札余力 `C_i`、`docs/core/economy.md` の CS-1 上限。
  **通常規則の設備発注上限（前 4 ティック営業 CF 合計 × 2.0）からは控除しない**（`docs/core/economy.md` v1.3.4 §13.3.1: 「上限は当ティックの新規発注額に課される」）。**CS-1 の上限からは控除する**（同上）。**v1.1 で表現を是正**（`docs/45` m-1。CS-1 は §4.8-1 の規則そのものであり、v1.0 の書き方は逆に読めた）。

### 3.3 CS-1／CS-2 の判定

`docs/core/economy.md` v1.3.3 §4.8-1 の冷態始動規則。**一方向（不可逆）であることが要点である。**

```csharp
// CS-2: 累積営業 CF が一度でも正になったら以後 CS-1 に戻らない（不可逆）
// ∴ 判定材料は「累積営業 CF が一度も正になっていない」という単調述語である。
```

> **判定材料（§10 疑義 SC-3 — 解消済み）**: **部長裁定により `docs/core/data-model.md` **v1.1.3** が
> **`ever_positive_ocf[company]` を `[GameState]` #90 として新設**した。
> 累積営業 CF そのものは #31 `cf_acc` の履歴から得られるが、**#85 `hist` は 20 ティックのリングであり
> （`docs/35` §9.1b）、20 ティックより前に一度だけ正になった事実は復元できない。**
> **∴ `Company.ever_held_license` と同型の単調フラグとして保持する。**

```csharp
public static Money CapexCap(in WorldState s, EntityId co)
{
    if (!s.EverPositiveOcf[co])                    // docs/core/data-model.md v1.1.7 #90
        return s.Cash[co] + AvailableBorrowing(s, co) - Commit(s, co);   // CS-1
    return Ocf4TickSum(s, co) * 2;                                        // 通常規則
}

// ── B-3 で追加した 3 関数の定義（v1.1） ──────────────────────────────
// いずれも [GameState] のみを入力とする純関数である。

public static Money CumulativeOcf(in WorldState s, EntityId co) => s.CumOcf[co];   // #92
public static Money CumulativeEbit(in WorldState s, EntityId co) => s.CumEbit[co]; // #94

// 直近 4 ティックの営業 CF 合計。#85 hist の SR-C9（営業 CF）系列から読む（docs/core/detailed-design-04 §6.2）
public static Money Ocf4TickSum(in WorldState s, EntityId co)
{
    Money sum = Money.Zero;
    for (int k = 1; k <= 4; k++) sum += s.Hist.Read(SeriesId.SR_C9, co, s.Tick, k);
    return sum;
}

// docs/core/economy.md v1.3.4 §6.1 の借入枠 3 制約 − 既存有利子負債
public static Money AvailableBorrowing(in WorldState s, EntityId co)
{
    Money a = Equity(s, co) * 3;                                  // D_max^A: e_min = 0.25 ⇒ 1/e_min − 1 = 3
    Money c = Fx.MulToMoney(FixedAssets(s, co), Collateral, Rounding.Floor);  // D_max^C: 固定資産簿価 × 0.70
    Money cap = Money.Min(a, c);
    if (s.EverPositiveEbit[co])                                   // #93。false の間は D_max^B を適用しない
    {
        Fx denom = Fx.Mul(IcrMin, BorrowRate(s, co), Rounding.Nearest);       // ICR_min · r_b
        cap = Money.Min(cap, Fx.MulToMoney(s.EbitMa4[co], Fx.Div(Fx.One, denom, Rounding.Floor), Rounding.Floor));
    }
    return Money.Max(Money.Zero, cap - s.Debt[co]);
}

// ── 上で用いたヘルパの出所（v1.1.1 で明示。docs/45 Minor） ──────────────
// Equity(s, co)       : 自己資本 ＝ #27 accounts の純資産区分（E-01＋E-02＋E-03）の集計（docs/core/balance-sheet.md §7）
// FixedAssets(s, co)  : 固定資産簿価 ＝ (A-03 − A-04) ＋ (A-05 − A-06)（同上。のれん A-12 は担保に算入しない）
// BorrowRate(s, co)   : 借入金利 r_b。★[Derived] であり [GameState] ではない（docs/core/data-model.md §4 の 4 帯）。
//                       マクロ 3 変数（#8〜#11）＋ 格付（#37）から毎回再計算する。s.Rb というフィールドは存在しない。
// Collateral = Fx 0.70（docs/core/economy.md §6.1）、IcrMin = Fx 2.0（同）。いずれも定数（GameConstants）。
```

> **`s.Rb[co]` と書いてはならない**（v1.1.1 で是正。`docs/45` Minor）——
> **4 帯（`r_f`・`r_e`・`s`・`r_b`）は `docs/core/data-model.md` §4 の `[Derived]` であり `[GameState]` に存在しない。**
> **v1.0 の擬似コードは存在しないフィールドを参照していた。**
> **`docs/core/data-model.md` §1.4 手順 2 の規律（再計算できるものは保持しない）に従い、毎回 `BorrowRate` で再計算する。**

**T15（三表の確定）における累積値とフラグの更新**（v1.1。`docs/45` B-3）:

```csharp
// 順序が重要。累積 → 判定 の順に行う。
public static void UpdateColdStartState(ref WorldState s, EntityId co, Money ocfThisTick, Money ebitThisTick)
{
    s.CumOcf[co]  += ocfThisTick;    // #92
    s.CumEbit[co] += ebitThisTick;   // #94

    if (!s.EverPositiveOcf[co]  && s.CumOcf[co]  > Money.Zero) s.EverPositiveOcf[co]  = true;  // #90
    if (!s.EverPositiveEbit[co] && s.CumEbit[co] > Money.Zero) s.EverPositiveEbit[co] = true;  // #93
    // いずれも単調。倒産・被買収・退出でも false に戻さない（I-7f）
}
```

> **なぜ累積値とフラグの両方を持つか**（`docs/core/data-model.md` v1.1.10 §2.2・DM-C19）:
> **累積値は符号が往復しうる。** 累積営業 CF が `t = 10` で正になり `t = 30` で負に戻ることは通常に起きる。
> **そのとき `cum_ocf > 0` は偽だがフラグは真でなければならない**（CS-2 の不可逆性）。
> **∴ フラグは累積値から導出できず、累積値もフラグから復元できない。両者は独立した状態である。**
>
> **`docs/45` B-3 が検出した欠陥**: v1.0.3 までは**フラグ（#90）だけが状態にあり、それを立てる入力が無かった。**
> **`CumulativeOcf` は `[GameState]` から計算できず、`AvailableBorrowing` は未定義であった。**
> **v1.1 は `docs/core/data-model.md` v1.1.7（#92・#93・#94）を受けて 3 関数を定義し、更新規則を T15 に置いた。**

#### 3.3.1 二重控除の禁止（**v1.1 で新設。`docs/core/politics-law.md` AUC-8b-2・`docs/core/detailed-design-03` CHK-16**）

> ### **CS-1 上限は `cash` を起点に独立評価する。`FreeCash`・`C_i` の出力を入力にしてはならない。**［拘束的］

`docs/core/politics-law.md` v1.2.7 **AUC-8b-2** と `docs/core/detailed-design-03` v1.0.2 **CHK-16** は、次の 3 者が
**いずれも `cash[c]` を起点に独立に計算され、互いの出力を入力にしないこと**を要求する
（呼び出しグラフ ＋ データフロー検査）。

| 量 | 定義（正本） | 起点 | 本書での実装 |
|---|---|---|---|
| `C_i`（入札余力） | `CASH + UNDRAWN − WC_min − COMMIT`（33 AUC-31） | `cash` | `docs/core/detailed-design-03` |
| `FreeCash`（保証金原資） | `CASH − 当ティック以降 2 ティック分の未払 installment`（33 AUC-8b-2） | `cash` | `docs/core/detailed-design-03` |
| **CS-1 上限** | `Cash + AvailableBorrowing − Commit` | **`s.Cash[co]`** | **本書 `CapexCap`** |

> **`Commit`（§3.2）は `s.CapexOrders` から独立に再計算しており、`FreeCash` の控除結果を再利用していない。**
> **∴ 現状の実装は CHK-16 を満たす。**
> **将来 `CapexCap` を「整理」して `FreeCash` を再利用する形にすると CHK-16 は静かに落ちる。**
> **本節はその根拠を 40-01 側に残すために置く**（`docs/45` M-3）。

> **単調性は不変条件 I-7f（`docs/core/data-model.md` v1.1.10 §8.3）で全ティック検査する。**
> **戻せると CS-1 が恒久フロアになり、`docs/core/economy.md` §4.8 の対抗力 #1
> （世代交代時に発注上限が品質低下を長引かせる）が消滅する**（`docs/core/data-model.md` DM-C17）。
> **`Company.active == false` の会社についてもフラグを保持する。**

---

## 4. 会計エンジン

### 4.1 元帳 API（`docs/core/architecture.md` §4.3 の実装形）

```csharp
public enum FsCode { F1,F2,F3,F4,F5,F6,F7, S1,S2,S3,S4,S5,S6,S7,S8,S9,S10,S11, XFER }
// docs/core/data-model.md v1.1.10 §3.5: 18 経路 ＋ XFER ＝ 19 値。XFER は faucet でも sink でもない。

public readonly record struct JournalEntry(
    EntityId Company, Account Account, Money Amount, FsCode? Fs);
    //                                              ↑ nullable。docs/core/balance-sheet.md §8.1 の「fs_code = null」に対応

public static class Ledger
{
    // 唯一の記帳経路。現金勘定に触れる仕訳は Fs が必須。
    public static void Post(ref LedgerBuffer buf, in JournalEntry e);
}
```

> **`Fs` を nullable にする根拠**: `docs/core/balance-sheet.md` v1.2.8 は**非現金仕訳に `fs_code = null` を用いる**
> （§8.1 の免許償却②、§8.6.2 の のれん償却③・取崩し④ ほか計 5 箇所）。
> `docs/core/data-model.md` §3.5 は「**現金勘定に触れる仕訳は `fs_id` を必須とする**」と定めており、**両者は整合する。**
> **型で強制する**: `Post` は `Account` が現金系（A-01／A-02／A-11）であるとき `Fs == null` を**実行時に拒否**し、
> **静的解析でも現金系勘定への `Fs` 省略呼び出しを検出する**（`docs/core/architecture.md` §4.3 の「付けずにコンパイルできない」の実装形）。

**勘定科目**は `docs/core/balance-sheet.md` **v1.2.8** §7 の **43 科目**をそのまま列挙型 `Account` にする
（**v1.1.2 で 42 → 43**。`docs/core/balance-sheet.md` v1.2.8 が **`P-23` USO 基金拠出**を新設した。D-42-13 部長承認）。
**本書は科目を追加も削除もしない。** 科目数・内訳は `docs/core/balance-sheet.md` §7 が正本であり、本書は繰り返さない。

> **`P-23` の性格**（`docs/core/balance-sheet.md` v1.2.8 §7）: **`τ_USO × 売上高`**（`docs/core/politics-law.md` REG-9）を **`P-15` から分離**したものである。
> **`fs_code = S7` は維持され、金額の付け替えは無い**（分割のみ）。**`P-08` 営業利益の<u>内側</u>**に入る。
> **∴ faucet/sink 18 経路（＋ `XFER`）に変更は無く、I-5・I-6 の検査対象も変わらない。**

### 4.2 のれん会計（`docs/core/balance-sheet.md` v1.2.8 §8.6〜§8.12）

```
取得ティック t（M&A は単一ティックの原子的決済。C_t と NA_t は同一 t で評価する）
  NA_t = 被取得社の資産合計 − 負債合計        （免許は LIC-BS 適用後の簿価）
  C_t  = docs/core/stock-market.md §10.2 の対価
  C_t > NA_t ⇒ G  = C_t − NA_t → A-12 に計上
  C_t < NA_t ⇒ NG = NA_t − C_t → L-04 に計上
```

| # | 仕訳 | `fs_code` |
|---|---|---|
| ① | 諸資産 / 諸負債・**A-12 のれん G** / A-01 現金 `C_t` | **S10**（対価のみ） |
| ② | 諸資産 / 諸負債・**L-04 負ののれん NG** / A-01 現金 `C_t` | **S10**（対価のみ） |
| ③ | **P-22 のれん償却** / **A-13 のれん償却累計額** | **null**（非現金） |
| ④ | **L-04 負ののれん** / **P-22 のれん償却（貸方）** | **null**（非現金） |
| ⑤ | 是正措置の事業譲渡: A-13（按分） / A-12（按分）、差額を P-12 へ | **null** |

- **帳簿価額 ＝ A-12 − A-13。** 取得時に損益は発生しない（B/S 科目のみ）。
- **`G`・`NG` は整数**（`C_t`・`NA_t` がいずれも整数）。**丸めは発生しない**（`docs/core/balance-sheet.md` §8.6.1）。
- **除却の按分基準は「受入時 `NA` 持分」に固定**（譲渡時の時価・簿価で按分するとのれん残高を操作できるため）。
  **分母・分子とも `max(0, ·)` を取り、合計 0 のときは按分せず全額を残す。**
- **のれんの計上・償却・取崩しはいっさい現金を動かさない。faucet/sink は増えない**（`docs/core/balance-sheet.md` §8.6.2）。

> **償却期間 `T_gw`（§10 疑義 SC-4 — 裁定済み）**: **`T_gw = 40 ティック`で確定**（**部長承認 2026-08-17**）。
> `docs/core/balance-sheet.md` 担当の逆提案 —— **`T_gw = 20` では FR-710 の序列が早く反転する（`f = 0.245` で ROIC 6.19% < 借入金利上限 6.30%）** ——
> を部長が承認したものである。
> **定数化の設計は維持する**（`GameConstants.TGw = 40`）。値を式中に散らさず 1 箇所に置く。
> **`docs/core/balance-sheet.md` §8.7 の「仮案への代案」という表現の明文化是正は部長が `docs/core/balance-sheet.md` 担当に指示する**（本書の対象外）。

### 4.3 LIC-BS（M&A 移転免許の会計処理。`docs/core/balance-sheet.md` v1.2.8 §8.1.1）

| 項目 | 実装 |
|---|---|
| 簿価 | **簿価引継ぎ** —— A-05 取得原価と A-06 償却累計額を**両建てのまま**移送。評価替えをしない |
| 償却期間 | **移転時点の残存有効期間 `R`**。**新規 40T の再起算はしない** |
| 各期償却額 | `(A-05 − A-06) ÷ R`。**残余は最終期へ寄せる**（`docs/core/economy.md` §2.1 の等価規則） |
| 更新時 | `R` 経過時点で引き継いだ旧簿価は**厳密に 0**。その後の更新は更新料を A-05 に計上して新たな取得として再起算（P-18 には入れない） |

> **`docs/core/politics-law.md` LIC-13c の「付与ごとの値」との対応**: **M&A 移転は「保有者の交代」であり付与ごとの値も引き継ぐ。
> AUC-17 の再オークションは「新たな付与」であり付与ごとの値はリセットする。**
> **∴ 実装は「M&A 移転」と「再オークション付与」を別のコード経路として持つ**（`docs/core/data-model.md` v1.1.10 §2.5・DM-C14）。
> **取り違えると LIC-13 と AUC-17b のいずれかが空文化する。**

### 4.4 丸め規律の実装写像

**`docs/core/economy.md` v1.3.3 §2.1 が全金額除算・按分 19 箇所を網羅列挙している**（v1.3.1 で 18 → 19。
#19 は capex の 50/30/20% 分割で、`docs/core/data-model.md` の疑義 DM-15 に応えて追加されたもの）。
**本書は箇所を再列挙しない。** 実装は次の 3 プリミティブに帰着させ、**各呼び出し点に §2.1 の番号をコメントで残す。**

```csharp
public static class Round
{
    // E-R1: 丸めの向きはプレイヤー不利側（支出・課税は切り上げ／収入・上限枠は切り捨て）
    public static Money Floor(Money a, long num, long den);
    public static Money Ceil (Money a, long num, long den);

    // E-R2: 端数の帰属。既定は最大剰余法＋配分先 ID 昇順。等価規則を許容（docs/core/architecture.md m-8 の緩和）
    public static void LargestRemainder(Money total, ReadOnlySpan<long> weights, Span<Money> outAlloc);

    // 等価規則: 残余を最終期へ寄せる（減価償却 #5・元利均等 #9・capex #19）
    public static void TailResidue(Money total, ReadOnlySpan<long> ratioNum, long ratioDen, Span<Money> outAlloc);
}
```

- **E-R3（総和保存）**: `LargestRemainder` と `TailResidue` は**出力の総和が入力に厳密一致する**ことを事後表明で検査する。
- **`docs/core/stock-market.md` §4.7 と `docs/core/politics-law.md` §0.5 も同一の規約を採る。**3 文書の丸め表はそれぞれが正本であり、本書は写像のみを与える。

### 4.5 恒等式の検査実装

**恒等式の内容と科目割当は `docs/core/balance-sheet.md` **v1.2.8** §7、フィールド写像は `docs/core/data-model.md` **v1.1.8** §8 が正本である。**
本書が定めるのは**検査のタイミングと失敗時の扱い**である。

> **I-4 の対象範囲（v1.1.2 で同期。`docs/core/balance-sheet.md` v1.2.8 §7.5.1）**:
> **`P-08`（営業利益・計算値）＝ `P-01 − (P-02..P-07) − P-18 − P-23 − P-22`**
> —— **`P-23` USO 基金拠出は `P-08` の内側**であり、**`P-18`（年次免許料）・`P-22`（のれん償却）と同じ扱いである。**
> **I-4（当期純利益 ＝ 利益剰余金の増減 ＋ 配当）の対象は `P-01`〜`P-23`（`P-20` は計算値）である**
> （v1.1.1 まで `P-01`〜`P-21` と記していた）。
> **`P-23` の新設は分割であって金額の付け替えではないため、I-4 の<u>数値</u>は変わらない。**

| 検査 | タイミング | ビルド |
|---|---|---|
| **I-1〜I-6** | **T18（ティック末）。全ティック** | **リリース同梱**（NFR-012・NFR-013） |
| **I-7a〜I-7g**（健全性。I-7f ＝ 生涯フラグの単調性／**I-7g ＝ `delegation_log` の健全性**） | 同上 | **リリース同梱** |
| 兄弟 18 件（INV-E1〜E3・INV-BAND・INV-LOT・INV-SA・INV-BOND・INV-BONDPRICE ほか） | 執行時拒否のものは T0／T1、全ティック検査のものは T18 | **リリース同梱**（コード検査のものは CI） |
| **セーブ往復一致（FR-932）** | 全ティック | **開発・CI のみ**（NFR-014） |

```csharp
public static VerifyResult Verify(in WorldState s, in LedgerBuffer buf);
// 許容誤差ゼロ。整数厳密一致（NFR-012）。
```

**失敗時の扱い（`docs/core/architecture.md` §7.2・§6.6）**:

| ビルド | 挙動 |
|---|---|
| 開発・CI | **テスト失敗として即停止。** |
| **リリース** | **緊急セーブ（`emergency/`）へ違反した状態をそのまま保存**し、「内部整合性エラー」を明示して**安全に停止する。** |

> **検出しながら続行してセーブを汚染しない。** 通常のオートセーブ系列（10 世代リング）を消費しない。
> **恒等式違反は Blocker である**（`docs/core/requirements.md` §6.4）。

**I-2・I-5 の「現金」**は **A-01 ＋ A-02 ＋ A-11**（`docs/core/balance-sheet.md` v1.2.8 裁定 C-3／C-4）。
本書の写像は `Σ_company(#28 cash ＋ #76 bid_bond_locked) ＋ #48 pool`（`docs/core/data-model.md` §8.2）。
**`XFER` を付した仕訳は I-5 の faucet／sink 合計に算入せず、I-6 では「帰属済み」として扱う。**

---

## 5. コマンド処理

### 5.1 閉集合であること

**`ICommand` の実装は `docs/core/data-model.md` v1.1.10 §7.2 の 28 種に限る。**
**§7.4 が列挙する操作（空売り・子会社・非上場社への資本取引・自己株式の再売却・自発的上場廃止ほか）は型を作らない。**
**「画面に出していない」ではなく「型が存在しない」ことで FR-806 等を満たす**（V1・V4・V6 がコード検査で判定できる）。

### 5.2 検証 → 適用 → イベント発行

```csharp
public interface ICommandHandler<TCmd> where TCmd : ICommand
{
    // 1) 受理判定（純関数。状態を変更しない）
    Rejection? Validate(in WorldState s, in TCmd c);

    // 2) 適用（受理されたものだけ。記帳はここで行う）
    void Apply(ref WorldState s, ref LedgerBuffer buf, in TCmd c, ref EventBuffer ev);
}
```

**規約**:

1. **`Validate` は副作用を持たず、`Apply` は `Validate` が通ったものにしか呼ばれない。**
2. **可否判定はコアが行う。**シェルの判定は UI の先読み表示にすぎない（`docs/core/architecture.md` §4.2）。
   **`docs/35` §4.5 I-4「可否判定をコアに委ねる」がこれに対応する。**
3. **拒否は例外にしない。** `Rejection { CommandIndex, ReasonCode, Detail }` を `TickResult` で返す。
   **理由コードは UI が理由をインライン表示するために必要である**（`docs/core/game-design.md` §7.2「実行不能をモーダルで告げない」）。
4. **上限超過時の挙動は機構ごとに異なる。取り違えないこと**:
   - **建玉上限（`docs/core/stock-market.md` §5.1）→ 全量拒否**（部分約定を認めると残余数量の二分探索の動機が生じるため）
   - **自己株式取得量上限（同 §9.4）→ 上限まで切り下げて執行**（速度制限であり残余情報がないため）
5. **`C-01 PlaceCapex` の受理判定は、`docs/core/detailed-design-03` **v1.1.1** §4.5b の述語
   `Licensing.CanDeployGeneration(s, company, gen, market)` を必ず呼ぶこと**［拘束的］
   （**v1.1.3 で追加。`docs/core/detailed-design-03` D-4003-15**）。

> **AUC-16／FR-205「落札できなければ次世代設備を敷設できない」の受理経路は T0 にしか無い。**
> **`docs/core/detailed-design-03` は述語を提供するのみで受理経路を持たない**（コマンド受理は `docs/core/architecture.md` §4.2 により本書の所管である）。
> **両者が接続されなければ AUC-16 は空文であり、免許は「持っているだけの飾り」になる。**
>
> ```csharp
> Rejection? Validate(in WorldState s, in PlaceCapex c)
> {
>     if (!Licensing.CanDeployGeneration(s, c.Company, c.Gen, c.Market))
>         return new Rejection(ReasonCode.NoLicenseForGeneration, …);   // AUC-16 / FR-205
>     if (c.Amount > CapexCap(s, c.Company)) return new Rejection(ReasonCode.CapexCapExceeded, …);  // §3.3
>     …
> }
> ```
>
> **述語の内容**（`docs/core/detailed-design-03` §4.5b が正本。本書は再掲しない）: 免許が **`status == Active`** かつ
> **`gen` 一致**かつ **`deployment_halted` に無い**（制裁ラダー第 4 段・LIC-10）。
> **免許は帯域単位・全国 1 枚であり、マーケットの一致要件は無い**（`docs/60-restructure/24-arbitration.md` 裁定 1）。
> 旧記述にあった「対象マーケットを含む」の条件は**恒真であり、参照先フィールドも `docs/core/data-model.md` に存在しない**ため、
> **`docs/core/detailed-design-03` v1.1.5 §4.5b で削除された。**なお **`c.Market` は上のコード面のとおり引き続き渡す**（述語は読まない）。
> **`deployment_halted` は `docs/core/data-model.md` の `[GameState]` に未登載であり、`docs/core/data-model.md` v1.1.10 の疑義 DM-19 として
> `docs/core/detailed-design-03` へ回付済みである。**述語が実装可能になるのは同疑義の決着後である。

6. **`C-16 SubmitBid` の受理判定は `docs/core/detailed-design-03` **v1.1.6** §3.5 の述語 `CanSubmitBid(s, c, lot, b, P)` を必ず呼び、
   受理された入札の副作用（`docs/core/data-model.md` **#77** `bids[company]` への記録と保証金の拘束記帳）は
   同 §3.5 の `AcceptBids` を `Apply` から呼ぶことで行うこと**［拘束的］
   （**v1.1.5 で追加。`docs/60-restructure/26` §6.1 指摘 F-1・同 `24` 裁定 2 ③**）。

> **AUC-7（単位需要 ＝ 1 事業者 1 入札）の受理経路は T0／T1 にしか無い。**
> **`docs/core/detailed-design-03` は述語と副作用ルーチンを提供するのみでコマンド経路を持たない**（規約 5 ＝ `C-01`／`CanDeployGeneration` と同一の分掌）。
> **両者が接続されなければ AUC-7 は空文であり、`docs/47` M-3 の是正は書かれたとおりでは効かない**
> —— **書き手が無い間 `AlreadyBid` は恒に偽**だからである。
>
> ```csharp
> Rejection? Validate(in WorldState s, in SubmitBid c)
> {
>     if (!Auction.CanSubmitBid(s, c.Company, lot, c.Bid, P))
>         return new Rejection(ReasonCode.AlreadyBid /* ほか 5 種 */, …);   // docs/core/detailed-design-03 §3.5 の 6 条件
>     …
> }
>
> void Apply(ref WorldState s, ref LedgerBuffer buf, in SubmitBid c, ref EventBuffer ev)
>     => Auction.AcceptBids(ref s, c.Company, lot, c.Bid, P, ref buf, ref ev);   // docs/core/detailed-design-03 §3.5 が正本。本書は式を再掲しない
> ```
>
> **`lot` の束縛は `docs/core/detailed-design-03` が定める**（§3.4 `IsEligible` のプール判定 → §3.6・§3.8 の束縛注記
> 「プール内のロットは `id` 以外すべて同一」）。**本書は新たに定めない。**
>
> **【なぜ `Apply`（T1）なのか】** **規約 1 により `Validate` は副作用を持てない。**
> ∴ **受理判定に書き込みを同居させることはできず、書き手は `Apply` にしか置けない。**
> **状態を変更しうる操作が `ICommand` に一本化されている**（`docs/core/architecture.md` §4.2）以上、
> **プレイヤーの入札という状態変更は T1 のコマンド適用経路以外に存在してはならない。**
> なお **§2.1 の T1 行「所有 ＝ `41` §7」はコマンド<u>集合</u>の所有**を指す ——
> **`docs/core/data-model.md` §0.2 は「本書が置くのは型・分類・構造・ID 規則であり、値ではない」**と自ら述べており、
> **適用の中身（`Validate`／`Apply` の契約と配線）は本節の所管である。**
>
> **【AI 経路との関係。分岐させない】** **AI キャリアの入札はコマンドではない**
> （`docs/core/data-model.md` §7.2 は**プレイヤー操作コマンド**の目録であり `AiBidPolicy` は含まれない）。
> AI は **T8** で `docs/core/detailed-design-03` §3.8 から**同じ `AcceptBids`** を呼ぶ。
> **呼び出し元は 2 つだが副作用の実体は 1 つ**であり、裁定 2 ③「AI・プレイヤーで分岐させない」を満たす。
> **T1 は T8 より前**（§2.1）であるため、**同一ティックではプレイヤーの入札が先に `#77` へ載り、AI 側の `AlreadyBid` と整合する。**
>
> **【exploit の観点】** 二重入札と保証金の二重ロックは **`FsCode.XFER`（A-01 → A-02 の振替）**であるため、
> §4.5 の現金写像 `Σ_company(#28 cash ＋ #76 bid_bond_locked) ＋ #48 pool` を**動かさない。**
> ∴ **NFR-012 の恒等式は閉じたまま `cash` だけが負に振れ、専用検査（`docs/core/detailed-design-03` §9 CHK-06 ＝ INV-BOND）だけが捕まえうる**
> （**ただし CHK-06 の条件そのものが書き手の存在下では成立しない。`docs/core/detailed-design-03` §3.5 の開放論点 OQ-C**）。
> **「恒等式が閉じていること」を本欠陥の反証に用いてはならない。**
>
> **【実装可能になる条件。いずれも判断者は部長】** `docs/core/detailed-design-03` §3.5 に登録した開放論点 3 件が決着するまで本経路は実装できない ——
> **OQ-B**（`s.bids` を消去する規定が正本に無い。2 回目以降のオークションで全社が締め出される）／
> **OQ-C**（**CHK-06「段 T8 終端で `bid_bond_locked` 全社 0」が、拘束が phase 18→19 にまたがる以上成立しない。**
> かつ本書 §2.1.1【拘束的】「勘定残高が動くのは T15 のみ」により、破れるティックも一意でない）／
> **OQ-D**（フェーズ暦 `18 -> AcceptBids` がフェーズ単位の dispatch であるのに対し `AcceptBids` は 1 入札単位。
> かつ `AiBidPolicy.Submit` の呼び出し元がコーパスに存在しない）。

### 5.3 委任執行器

```csharp
public sealed class DelegationExecutor
{
    // 出力型を許可 6 コマンドの共用体に制限する（docs/core/architecture.md §12 C-11）
    public IEnumerable<DelegatedCommand> Emit(IWorldStateView v, in DelegationSettings d);
}
public abstract record DelegatedCommand
{
    public sealed record Capex(...)    : DelegatedCommand;   // C-01（同世代内に限定）
    public sealed record PlanPrice(...): DelegatedCommand;   // C-03
    public sealed record AdBudget(...) : DelegatedCommand;   // C-04
    public sealed record Dividend(...) : DelegatedCommand;   // C-06
    public sealed record GovBond(...)  : DelegatedCommand;   // C-12（買のみ）
    public sealed record Wage(...)     : DelegatedCommand;   // C-05
}
```

- **写像は `docs/core/data-model.md` §7.6 が正本**（委任 6 項目 → 6 コマンド）。**本書は型制約の形だけを定める。**
- **`C-02 SellEquipment` は含まれない。** DI-02（維持・更新＝委任可）と DI-25（売却・除却＝委任不可）は別項目である。
- **委任が発行したコマンドも行動列に含まれる**（FR-109・FR-824）。**T1 で通常のコマンドと同一経路を通る。**
- **方針パラメータは定数であり状態依存の分岐を持たない**（`docs/core/game-design.md` §8.2。FR-107 の「機械的執行」の実装形）。

### 5.4 イベント発行

```csharp
public abstract record GameEvent;   // UI・チュートリアル・実績が購読する
```

> **実績の解除条件は `IWorldStateView`（非開示除外ビュー）のみを入力に取る**（`docs/core/architecture.md` v1.2.2 §4.5・§7.6 の第 4 経路）。
> **`GameEvent` に `[NonDisclosure]` の値を載せない。**アーキテクチャテストで検査する。

---

## 6. セーブ／ロード

**`docs/core/data-model.md` v1.1.10 §6 の SER-1〜SER-7 と `docs/core/architecture.md` v1.2.2 §6 に従う。本書は実装形のみを示す。**

```
[ヘッダ] magic(4) | formatVersion(2) | schemaVersion(4) | buildId(16)
         | displayFlags(4) | payloadLength(8) | checksum(32)
[ペイロード] 圧縮されたゲーム状態（integrity_compromised の正本を含む）

checksum = KeyedHash(固定鍵, ヘッダの checksum 欄を除く全バイト ‖ ペイロード)
```

| 規約 | 実装 |
|---|---|
| **SER-1／SER-5** | `[Field(n)]` を明示。**ID の再利用・詰め直しを禁止**（#89 は欠番） |
| **SER-2** | 型・フィールドとも **ID 昇順**に出力。同一状態から常に同一バイト列 |
| **SER-3** | **ソースジェネレータが `[GameState]` 型の未処理フィールドをコンパイルエラーにする** |
| **SER-6** | 配列・リストは `[長さ][要素…]`。**要素順を `EntityId` 昇順に正規化** |
| **SER-7** | 同じ生成器から **JSON ダンプ**（開発ビルドのみ）。往復不一致時の差分特定に用いる |

- **恒等式フラグの正本はペイロード内。**ヘッダの `displayFlags` は非権威的複製。**不一致時は厳しい側（フラグ立ち）。**
- **原子的書込**: `.tmp` → フラッシュ → 置換。`.bak` を退避。**書込中断 100 回で既存セーブ無破損**（FR-937）。
- **マイグレーション対象に履歴バッファを必ず含める**（#47 `price_hist`・#49 `trade_log`・#53 `buyback_recent`）。
  **欠落するとロード直後に (A) や (D-2) の規制期間が空になる**（`docs/core/architecture.md` §12 C-9）。
- **往復一致検証**は `Load(Save(s)) == s` を**正準バイト列の厳密一致**で判定する。**開発・CI で全ティック**（NFR-014）。

---

## 7. 決定論と数値

### 7.1 RNG（`docs/core/architecture.md` v1.2.2 §5.4）

```csharp
public static ulong Draw(ulong masterSeed, StreamId stream,
                         long key0, long key1, long key2, int purposeId, int drawIndex);
// 13 ストリーム: WorldGen, Generation, Macro, Demand, Event, Microstructure,
//               Election, Regulator, MergerReview, Labor, Lobby, Expose, AiBehavior
```

- **カウンタ方式（stateless）。**永続する乱数状態は `master_seed` と `tick` のみ。
- **`drawIndex` は位置由来**（ベクトル添字・棄却サンプリングの試行回数）。**大域カウンタからの供給を禁止する。**
  **アーキテクチャテストで可変フィールドからの供給を検出する。**
- **`EntityId` の再利用を禁止**（退出主体の乱数系列を新規参入社が引き継ぐため。`MergerReview` の key0 が対象会社 ID）。
- **`docs/core/politics-law.md` PL-12 の 6 抽選点との鍵対応は `docs/core/architecture.md` §5.4 の表が正本。**本書は繰り返さない。
- **ティック評価は単一スレッド。**並列性はハーネスのラン単位にのみ存在する。

### 7.2 数値

```csharp
// 乗除は Int128 を中間表現に用い、丸め方向を引数で明示する
public static Fx Mul(Fx a, Fx b, Rounding r);
public static Fx Div(Fx a, Fx b, Rounding r);

// 閾値の可否判定は有理数の厳密比較（固定小数点の丸め誤差を判定に持ち込まない）
public static bool RatioGe(long a, long b, long c, long d);   // a/b ≥ c/d ⇔ a·d ≥ c·b（Int128）
```

#### 7.2.1 `Fx` 補助 API と演算子（**v1.0.3 で追加。`docs/core/detailed-design-02` v1.1.1 の N-4／X-9。v1.1.2 で演算子群を追加。同 **v1.2.1** の X-10**）

**`docs/core/stock-market.md` v1.1.6 §4.2.1 が `Φ` の単独評価を禁じて因数分解形 `Ψ` を確定した**結果
（`Φ_t(0) = P̂·S/λ` は `docs/core/balance-sheet.md` の初期値で Q32.32 の表現域を約 298 倍超過する）、
**`docs/core/detailed-design-02` §2.2 の実装が `Money` と `Fx` をまたぐ演算を要するようになった。**
v1.0.2 までの 3 宣言（`Mul`／`Div`／`RatioGe`）では足りない。**次の 5 件を追加する。**

```csharp
public static class Fx
{
    public static readonly Fx One;                                  // Raw = 2^32
    public static Fx    FromInt(long v);                            // 整数部へ拡大
    public static Fx    Abs(Fx x);
    public static Money MulToMoney(Money m, Fx f, Rounding r);      // Int128 中間 → Money へ narrowing
    public static Fx    MulMoney  (Money m, Fx f, Rounding r);      // Int128 中間 → Fx へ narrowing
}

// ── 演算子群（v1.1.2 で明示宣言。docs/core/detailed-design-02 v1.2.1 疑義 X-10）──────────────
public readonly partial struct Fx
{
    // 比較（Raw の Int64 比較そのもの。Q32.32 は単調な表現であるため符号つき整数比較で厳密に一致する）
    public static bool operator ==(Fx a, Fx b);   public static bool operator !=(Fx a, Fx b);
    public static bool operator < (Fx a, Fx b);   public static bool operator <=(Fx a, Fx b);
    public static bool operator > (Fx a, Fx b);   public static bool operator >=(Fx a, Fx b);
    public int CompareTo(Fx other);               // ソート・二分探索用（IComparable<Fx>）

    // 加減算・単項マイナス（Raw の checked 加減算。丸めは発生しない）
    public static Fx operator +(Fx a, Fx b);
    public static Fx operator -(Fx a, Fx b);
    public static Fx operator -(Fx a);            // 単項マイナス
}
```

| # | 規則 | 内容 |
|---|---|---|
| **A-10**〈**v1.1.2 新設。`docs/core/detailed-design-02` X-10**〉 | **演算子には丸めが発生しない** | **比較は `Raw`（`Int64`）の符号つき整数比較そのもの、加減算は `Raw` の加減算そのものである。****スケールが同一（ともに Q32.32）であるため桁合わせが不要であり、丸めの余地が構造的に存在しない。****∴ `Rounding` 引数を取らない。**丸めが要るのは**スケールが変わる演算**（乗除・narrowing）だけであり、それらは A-1 のとおり方向を必須引数とする |
| **A-11**〈**v1.1.2 新設**〉 | **加減算・単項マイナスの桁溢れは例外**（`checked`） | **A-2／A-3 と同じ思想。**`Fx.MinValue` の単項マイナスも例外である（2 の補数の非対称性。A-6 と同型）。**飽和させない** —— **表現域超過はゲーム状況ではなく実装欠陥の合図であり、静かに飽和すると `docs/core/stock-market.md` §4.2.1 の定義域検査（`|λA/S| ≤ 8`）を通過したように見えてしまう** |
| **A-12**〈**v1.1.2 新設**〉 | **`==` を等値判定に用いてよい** | **`Fx` は正規形を持つ**（同一の数値は同一の `Raw`）。**浮動小数点と異なり `NaN`・`-0.0`・非正規化数が存在しない**ため、`==` は数学的等号と一致する。**`GetHashCode` は `Raw.GetHashCode()`**（`docs/core/architecture.md` §5.6 が禁じるのは**文字列**ハッシュのプロセス毎ランダム化であり、整数ハッシュは決定的である） |

> **なぜ明示宣言するか**（`docs/core/detailed-design-02` X-10）: **A-4 の用例
> `Verify.Domain(Fx.Abs(x) <= Fx.FromInt(8))` は既に比較演算子を前提としている**が、
> v1.1.1 まで §7.2 の宣言に演算子が無かった。
> **`docs/core/detailed-design-02` の M-8（`Fx` 補助 API の未宣言によるコンパイル不能）と同種の欠落**であり、
> **実質的に既存の要求を明文化するものである**（新しい機能の追加ではない）。

**設計の要点**

| # | 規則 | 理由 |
|---|---|---|
| **A-1** | **`MulToMoney`／`MulMoney` は丸め方向を引数で必須とする。既定値を持たせない** | **`docs/core/stock-market.md` §4.7 #1 が支配するのは外側の `⌈Ψ⌉` であって、この内側の narrowing ではない**（`docs/core/detailed-design-02` N-4）。既定に委ねると**規約の外側で暗黙の丸めが入り、分割不利・往復損の性質が保証できなくなる** |
| **A-2** | **中間表現は `Int128`。`Int64` へ落とすのは最後の 1 回だけ** | `m.Raw`（`Int64`）× `f.Raw`（`Int64`）は最大 `2^126` オーダー。**途中で `Int64` に落とすと X-8 で除去したばかりの桁溢れが戻る** |
| **A-3** | **narrowing が表現域を超えたら例外を送出する。飽和させない** | **`docs/core/stock-market.md` V2 と同じ思想**。**飽和は「説明のつかない価格歪み」を生む**（X-8 が除去した当のもの）。**表現域超過はゲーム状況ではなく実装欠陥の合図である** —— 定義域は呼び出し側が保証する（下記 A-4） |
| **A-4** | **定義域の保証は呼び出し側の責務。API は検査するが回復しない** | `docs/core/detailed-design-02` §2.2 は `Verify.Domain(Fx.Abs(x) <= Fx.FromInt(8))` を**呼び出し前**に置く（`docs/core/stock-market.md` §4.2.1 (2)）。**定義域を外れたときの正しい振る舞いは「価格をクランプする」ではなく「数量を切り下げる」**であり、それは受理判定（`docs/core/detailed-design-02` §2.3 の 7）の仕事である |
| **A-5** | **例外は §9 の最上位境界で捕捉され、緊急セーブ ＋ 安全停止になる** | **未捕捉のクラッシュにしない**（NFR-030・`docs/core/architecture.md` §6.6）。**リリースでも `Carrier.Verification` は有効**であり（`docs/core/architecture.md` §4.1 R-4）、I-7a（桁溢れ検知。`Int128` 中間結果を含む。`docs/core/data-model.md` §8.3）の**実際の検出点が本 API である** |
| **A-6** | **`Abs(Fx.MinValue)` も A-3 と同じく例外**（`−2^63` に正の対応値が無い） | 2 の補数の非対称性。**定義域検査（`|λA/S| ≤ 8`）を通っていれば到達しない**ため、到達は実装欠陥である |
| **A-7** | **`FromInt(v)` は `|v| ≤ 2^31 − 1` を要求する**（Q32.32 の整数部） | 超過は A-3 と同じ扱い。**`Fx.FromInt(8)` のような定義域定数の生成が主用途**であり、大きな値を渡す設計にはなっていない |

**`Rounding` の定義**

```csharp
public enum Rounding { ToZero, AwayFromZero, Floor, Ceiling, Nearest }
```

> **`Rounding` は方向の<u>機構</u>であって<u>規約</u>ではない。**
> **どの方向を選ぶかは各設計書の丸め表が持つ** —— `docs/core/economy.md` §2.1（E-R1／E-R2、19 箇所）・
> `docs/core/stock-market.md` §4.7・`docs/core/politics-law.md` §0.5。**本書はそれらを再掲しない**（§0 の規律）。
> **`docs/core/detailed-design-02` は因数分解形の内側をすべて `Rounding.Nearest` で指定している**
> （外側の `⌈Ψ⌉` が player-adverse を担うため、内側は偏りの無い最近接が正しい）。

> **`Nearest` の同値点（tie）の扱い**［**本書**。§10 疑義 SC-7 として登録］:
> **`Nearest` は半数を偶数側へ倒す（half-to-even／銀行家丸め）と定める。**
> **理由**: `docs/core/detailed-design-02` が内側に `Nearest` を選んだ意図は「**偏りの無い**最近接」である。
> **half-away-from-zero は符号に対しては対称だが、絶対値を系統的に増やす**ため、
> **因数分解形のように多数回適用される内側の丸めでは累積バイアスになる。**
> **half-to-even はこの累積バイアスを持たない。**
> **tie の規則を定めないと決定論が壊れる**（同じ入力に対して実装依存の結果が出る）ため、
> **機構の側で 1 つに固定する必要がある。**
> **上位・兄弟文書のいずれも tie 規則を規定していないため、本書が機構として確定し、疑義として登録する。**
> **全 `Rounding` 値の tie 挙動をゴールデンベクタに登録する**（下記 A-8）。
>
> **`docs/core/stock-market.md` v1.1.8 §4.7.1 が本確定を追認し、適用範囲を狭めた**（v1.1 で取り込み。`docs/45` M-1）:
> **「本表 #1〜#12 の 12 区分はすべて方向つきであり同値点が生じないため、
> tie 規則が効くのは `40-02` §2.2 が指定した<u>内側の中間演算のみ</u>である」**
> （`docs/core/economy.md` §2.1 の 19 箇所も全数が方向つきであることを実確認済み）。
> **∴ tie 規則は丸め表の 31 箇所には一切作用しない。**実装者はこの限定を前提としてよい。

| # | 規則 | 内容 |
|---|---|---|
| **A-8** | **5 件すべてにゴールデンベクタを置く** | **境界値（表現域の直前・直後）・tie・負値・ゼロ**を含む固定表で単体テストする（`docs/core/architecture.md` §5.2 の `DetMath` と同じ扱い）。**A-3 の例外送出そのものも期待値として固定する** |
| **A-9**〈**v1.1.1 で用例を差し替え。`docs/45` R-2**〉 | **`MulToMoney` と `MulMoney` を使い分ける** | **金額尺度の結果は必ず `MulToMoney`**（`Money` を返す）。**`MulMoney` は「金額に比例するが金額ではない<u>無次元量</u>」を `Fx` で受ける場合にのみ用いる**（例: 比率・指数の中間項）。**`MulMoney` の方が表現域が著しく狭く**（Q32.32 の整数部は ±2^31 ＝ 約 2.1×10^9 であり、`docs/core/balance-sheet.md` の初期値規模の金額は容易に超える）、**代金相当量を `Fx` に入れると桁溢れする。**<br>**現時点で `MulMoney` の用例は存在しない** —— **`docs/core/detailed-design-02` v1.2 は `Ψ` を `MulToMoney` 直行へ変更し、検査点 **V-M6l** で `Fx.MulMoney` の使用を［拘束的］に禁止した**（「代金相当量が `Fx` 型に入る式を V6 のコード検査で失敗とする。`Ψ` は必ず `Money`」）。**∴ 本 API は宣言のみを保持し、`Fx` 内の中間演算に限って将来用いうる**。**v1.0.3 の用例「`Ψ` の中間」は現行仕様と逆であったため撤回する** |

**`Carrier.Core` の禁止 API**（`docs/core/architecture.md` §5.6）: `double`／`float`／`decimal`／`System.Math`／
`DateTime.Now`／`System.Random`／`Guid.NewGuid`／**`string.GetHashCode()`**（.NET では既定でプロセスごとにランダム化される）／
`Dictionary`・`HashSet` の**列挙**／`Parallel`・`Task`／`CultureInfo.CurrentCulture` 依存の書式化・解析／ファイル・ネットワーク I/O。

### 7.3 IPO 清算価格 `p*` の評価（`docs/core/stock-market.md` v1.1.6 §11.3）

```
p* = [ ω_IPO · Pool^K_t · p_ref^ε / n_IPO ]^{1/(1+ε)}
ε = 2.50、ω_IPO = 0.084（構造上界 (1+ε)·c_rt。docs/core/stock-market.md §17・S-25）
```

**分数冪を浮動小数点なしで評価する必要がある。**

> **実装方針**［本書］: **`Fx` 上の `Exp`／`Log` を `DetMath` に実装し、`x^y = Exp(y · Log(x))` で評価する。**
> **中間は `Int128`。`Log` は範囲縮小＋多項式近似、`Exp` は同様。**
> **丸めは `docs/core/stock-market.md` §4.7 #10 のとおり切り捨て**（公開価格を低く＝調達額を少なく＝プレイヤー不利側）。
> **`DetMath` の全関数はゴールデンベクタ（入力→期待出力の固定表）による単体テストを持つ**（`docs/core/architecture.md` §5.2）。

> **精度基準（`docs/core/stock-market.md` v1.1.6 で確定。旧疑義 SC-5）**: 同書は
> **「`p*` の精度基準 —— 許容誤差は 0。『**同一実装の再現性**』で達成する」**［確定］と規定し、
> **ゴールデンベクタの登録**を求めている。
> **v1.0 は「`docs/core/stock-market.md` は許容誤差を規定していない」と書いていたが、これは誤りである**（`docs/45` M-1・m-3）。
> **本書の方針（`Exp`／`Log` による評価 ＋ ゴールデンベクタで固定）は当該規定と合致する** ——
> **「許容誤差 0」は「無限精度で正しい」ことではなく「同一実装が常に同一値を返す」ことを要求している。**
> **∴ `DetMath` の精度そのものではなく、その決定性とゴールデンベクタによる固定が要件である。**

---

## 8. フィールド ID マニフェストの CI 照合

**`docs/core/data-model.md` v1.1.10 §10 #9（M1 要件）の具体化。**
**§0.1 の中心的拘束「目録に無い `[GameState]` は存在しない」は、SER-3 だけでは強制できない** ——
SER-3 は**生成器が漏らすこと**を防ぐが、**型にフィールドを足して目録を更新しない経路を素通りさせる**（生成器は黙って直列化する）。

**実装**:

1. **ビルド時、ソースジェネレータが `gamestate-manifest.tsv` を出力する。**

```
FieldId	OwnerType	FieldName	TypeName	DocRef
1	WorldState	MasterSeed	Int64	docs/core/data-model.md#3.1-1
...
89	—	(欠番)	—	(docs/core/data-model.md v1.1.2 で employees を [Derived] へ降格。再利用しない)
90	WorldState	EverPositiveOcf	Bool[7]	docs/core/data-model.md#3.5-90
```

2. **リポジトリに `gamestate-manifest.expected.tsv` を登録する。**
3. **CI（毎コミット）が両者の厳密一致を検査する。** 不一致ならビルド失敗。
4. **差分が正当な場合、`docs/core/data-model.md` §3 の更新と `docs/core/requirements.md` §1.5 の変更管理を経てから expected を更新する。**

> **`docs/core/architecture.md` §7.1 のゴールデントレースと同型の運用である。**
> **これが無い限り「目録に無い状態は存在しない」は文書規律にとどまる。**

---

## 9. エラー処理と検査点

| 事象 | 扱い |
|---|---|
| **コマンドの受理拒否** | 例外にしない。`Rejection` を返す。**UI がインライン表示する**（`docs/core/game-design.md` §7.2） |
| **恒等式違反（I-1〜I-7g）** | **リリース: 緊急セーブ ＋ 安全停止。** 開発・CI: テスト失敗。**Blocker** |
| **桁溢れ**（`Money`・`Int128` 中間） | I-7a で検知。**恒等式違反と同じ扱い** |
| **未処理例外** | 最上位で捕捉 → **`emergency/` へ緊急セーブ**（NFR-030）。オートセーブのリングを消費しない |
| **セーブの整合性検証失敗** | `integrity_compromised` を立て、**以後の全セーブに引き継ぐ**（除去する操作は型として存在しない） |
| **セーブファイル破損** | `.bak` を提示する |
| **マイグレーション失敗** | ロードを中止し、**元ファイルを変更しない** |

---

## 10. 上位・兄弟文書への疑義

**本書は入力文書の値・式を変更していない。以下は実装仕様化の過程で発見した未規定・確認事項である。**

| ID | 疑義 | 本書の暫定処理 | 影響 |
|---|---|---|---|
| **SC-1**〈**確定・クローズ。v1.1**〉 | **`V̂^pub` が当ティックの三表を見るのか前ティックのものを見るのかが未規定。** `docs/core/stock-market.md` §3.2 は「公開情報から算出」、`docs/core/politics-law.md` AUC-18 は「落札 → 負債比率 → 格付 → スプレッド → 株価」の連鎖を定めるが、**評価時点が書かれていない** | **`docs/core/stock-market.md` v1.1.6 §3.2 が「`V̂^pub` は<u>当ティックで確定した三表</u>を入力とする」［確定］と明文化した。****本書 v1.0 の解釈がそのまま正本へ昇格したものであり、v1.1 は §2.1 T16 として当該規定に従う。本疑義は閉じる** | — |
| **SC-2**〈**確定・クローズ。v1.1**〉 | **コマンド適用時の約定基準価格が未規定。** `docs/core/stock-market.md` は `P̂_t` の生成規則を定めるが、**ティック内のどの時点の `P̂` で約定するかを明示していない** | **`docs/core/stock-market.md` v1.1.6 §8.1 が「約定は `P̂_{t−1}` を基準とする」［確定］と明文化した。****本書 v1.0 の導出がそのまま正本へ昇格したものであり、v1.1 は §2.2 で当該規定に従う。本疑義は閉じる** | — |
| **SC-3**〈**解消済み。v1.0.1**〉 | **CS-1／CS-2 の判定材料を保持するフィールドが `docs/core/data-model.md` §3 に無かった。** #85 `hist` は 20 ティックのリングであり、20 ティック以前に一度だけ正になった事実を復元できない | **部長裁定により採択。`docs/core/data-model.md` **v1.1.3** が `ever_positive_ocf[company]` を `[GameState]` **#90** として新設**（単調フラグ・倒産でも `false` に戻さない）。**不変条件 I-7f で単調性を全ティック検査**し、**接触面 DM-C17**（戻せると CS-1 が恒久フロアになり `docs/core/economy.md` §4.8 の対抗力 #1 が消滅する）を登録。本書 §3.3 に実装を記載。**総数は v1.1.7 で 174。本疑義は閉じる** | — |
| **SC-4**〈**裁定済み。v1.0.1**〉 | **のれん償却期間 `T_gw` の裁定記録が見当たらなかった。** `docs/core/balance-sheet.md` v1.2.3 §8.7 は `T_gw = 40` を「部長仮案 20 への代案として推奨」と記していた | **部長承認（2026-08-17）により `T_gw = 40` で確定。**`docs/core/balance-sheet.md` 担当の逆提案（**`T_gw = 20` では FR-710 の序列が反転する。ROIC 7.44% < 借入金利上限 7.50%**）を部長が承認したもの。**定数化の設計は維持**（§4.2）。**`docs/core/balance-sheet.md` §8.7 の表現の是正は部長が `docs/core/balance-sheet.md` 担当に指示する**（本書の対象外）。**本疑義は閉じる** | — |
| **SC-7**〈**追認済み・クローズ。v1.1**〉 | **`Rounding.Nearest` の同値点（tie）の扱いを、上位・兄弟文書のいずれも規定していない。** tie 規則を定めないと**同じ入力に対して実装依存の結果が出て決定論（NFR-011）が壊れる** | **本書が機構として `half-to-even`（銀行家丸め）に確定した**（§7.2.1）。`docs/core/detailed-design-02` が内側に `Nearest` を選んだ意図は「偏りの無い最近接」であり、**half-away-from-zero は絶対値を系統的に増やすため多数回適用で累積バイアスになる。****`docs/core/stock-market.md` v1.1.8 §4.7.1 が本確定を追認した**（「代案は無い」）。**併せて適用範囲を確定** —— **丸め表 31 箇所（`docs/core/stock-market.md` 12 区分・`docs/core/economy.md` 19 箇所）は全数が方向つきで同値点が生じないため、tie 規則が効くのは `40-02` §2.2 の内側の中間演算のみ**。v1.1 で §7.2.1 に取り込んだ。**本疑義は閉じる** | — |
| **SC-5**〈**確定・クローズ。v1.1**〉 | **IPO 清算価格 `p*` の許容誤差が未規定。** 分数冪を 2 回評価するため `DetMath` の精度が最終桁に影響する。**同一実装なら決定論は満たされる**が、`docs/core/balance-sheet.md` の初期値検算・V7 の判定と突き合わせる基準が無い | **`docs/core/stock-market.md` v1.1.6 が「許容誤差 0。同一実装の再現性で達成する」［確定］と規定済みであった。****v1.0 の §7.3 の「規定していない」という記述は誤りであり v1.1 で訂正した**（`docs/45` M-1・m-3）。本書の方針（`Exp`／`Log` ＋ ゴールデンベクタ）は当該規定と合致する。**本疑義は閉じる** | — |
| **SC-6**〈**解消済み。v1.0.3**〉 | **`docs/core/game-design.md` のヘッダ版が「v1.0」のまま**であり、本文の改訂履歴（v1.1.6 まで）と食い違う | **`docs/core/game-design.md` のヘッダが v1.1.8 に更新されたことを v1.0.3 で実確認した。**照合表を更新済み。**本疑義は閉じる** | — |

---
