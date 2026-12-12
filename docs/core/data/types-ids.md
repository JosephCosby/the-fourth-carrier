# data/types-ids —— 型体系・4 標識・`EntityId` 規則・`Fx` 固定小数点 API

| 項目 | 値 |
|---|---|
| 部品 ID | `data/types-ids`（＝パス。新採番しない・原則 6） |
| 層 | **L1**（内容参照してよいのは **L0・L1** のみ） |
| 状態 | canonical |
| 版 | 1.0（改訂履歴は `history/revision-history` が持つ。ここは版数のみ） |
| 読む順序 | 本ファイルのみ（`.impl` を持たない） |
| 由来 | 旧 41 §1（L46–129 全体）・§2.1／旧 40-01 §1.1・§3.1・§7.2＋§7.2.1（`Fx` 部分）／旧 34 §8.4。**全件は §7** |
| **依拠する部品** | **CT-07** |
| **参照する識別子** | `NFR-010`・`NFR-014`・`NFR-030`・`FR-932`（`requirements/non-functional` 所有）／`SER-5`・`I-7`・`I-7a`（`verification/invariants` 所有）。**型標識 5 種（`[GameState]`・`[Derived]`・`[UiTransient]`・`[NonDisclosure]`・`[NotForDisplay]`）は本部品 §2.1 が定義する**（`contracts/ui-readable-state` §1.1 にも同表があり、所属は判断事項 **J-T1**）。解決は `contracts/name-registry` を経由する |
| 使うパラメータ | なし（**本部品は較正可能な数値を持たない**。表現域の構造定数 `2^31 − 1`・`2^63`・Q32.32 は型の定義そのものであり較正対象ではない） |
| 識別子 | 発行: `Fx` 補助 API の規則 **`A-1`〜`A-12`**（`contracts/rounding-determinism` §1.6 が「規則本体は本部品」と明記）／参照: 上欄 |
| 最終照合 | 2026-08-18。**移送元の版は `meta/frozen-manifest.md`（段 0 ⓪ の凍結）を引く**〔§4.3 規則 6〕 |

---

## 1. 責務

**型体系・分類規律・`EntityId` 規則・固定小数点 `Fx` の API の唯一の正本。**
`[GameState]`／`[Derived]`／`[UiTransient]` を分ける**判定手順**と、Phase 4 が新しい変数を
持ち込むときの**手続き**を持つ。実装宣言（中心となる型・`Tick` の署名）と
**データ構造方針**（固定長配列・ヒープ確保の禁止）も本部品が持つ。

**決めないこと**: 標識が付く個々のフィールドの目録 ——
`[GameState]` の全目録（`data/gamestate-catalog`）／エンティティの内訳（`data/entities`）／
`[Derived]`・`[UiTransient]` の目録（`data/derived-catalog`）／丸め方向の規約と `Rounding` の tie 規則
（`contracts/rounding-determinism` §1.6）／禁止 API のビルド検査（同 §1.8）／較正値（`balance/*`）。

## 2. ルール・仕様

### 2.1 分類規律と型体系（旧 41 §1 全体・L46–129）

> **移送の注記**〔本部品が発明した内容ではない〕: 旧 41 §1.1「4 つの標識」**L48–61（14 行）は、**
> **段 1a で `contracts/ui-readable-state` §1.1 にも移送されている。**
> 計画 §2.5 は本部品の移送元を **`41` §1 L46–129（84 行）** と定め、その責務欄の筆頭に「4 標識」を挙げる。
> 一方、CT-10 が §1.1 を移送元に挙げているのは**計画 L722** である —— **`L722` は部長裁定 **D2-17** が
> **「v1.0 の残骸」と断じ、`41` §4・§4.1・§5 の実体を L1 へ戻すと決めた当の行である**
> （根拠 `TR-08`: **L0 の契約は L1 の実体を持てない**。CT-10 は綴りのみを持つ）。
> **∴ 本部品は計画 §2.5 の範囲どおり §1.1 を含めて移送した。D2-17 (a) と同型の再移送であり、削除ではない。**
> **CT-10 側の §1.1 を綴りのみに改めるかどうかは部長の確認事項である**（判断事項 **J-T1**）。
> **現状、標識定義表は 2 部品に存在する**（検査 T1 が件数 2 を実測して登録している）。

##### 1. 分類規律と型体系

##### 1.1 4 つの標識（`34` v1.2 §6.1・§5.6・§7.6）

| 標識 | 意味 | セーブ | 検査 |
|---|---|---|---|
| **`[GameState]`** | `Tick` の出力に影響しうる全データ。**本書 §3 が完全な目録である** | **含む** | 直列化生成器の対象。往復一致（FR-932）の比較対象 |
| **`[Derived]`** | ゲーム状態のみから決定的に再計算でき、それ自体は `Tick` の入力にならない値 | **含まない**（毎回再計算） | `[GameState]` の中に持てない（アーキテクチャテスト） |
| **`[UiTransient]`** | シェル側の UI 一時状態（入力途中の値等） | **含まない** | `[GameState]`・`[Derived]` のいずれからも参照不可。`Carrier.Core` に現れない |
| **`[NonDisclosure]`** | プレイヤーに開示してはならない値（直交する標識。`[GameState]` にも `[Derived]` にも付きうる） | 含みうる（`requirements/non-functional` §1.4 の「セーブ可視領域」の定義により、独自バイナリ形式は可視領域を持たない） | UI／ログ／平文セーブ／実績条件式の **4 経路**への到達禁止 |
| **`[NotForDisplay]`** | 知られても害はないが提示すると設計意図が壊れる内部表現（現状 `phase` のみ） | 含む | UI 書式化・文字列化・ログ到達の禁止 |

> **`[GameState]` と `[Derived]` の境界は `data/serialization` §6.1 の定義に従う。**
> **疑義 D-8（派生値をセーブに含めるかの裁定）は未決である**が、本書の分類は裁定に依存しない ——
> 「含める」に転んだ場合、**直列化生成器の対象が §4 まで広がるだけで、§3 の内容は変わらない。**

##### 1.2 型体系（`contracts/rounding-determinism` §5.2）

| 型 | 実装 | 用途 |
|---|---|---|
| **`Money`** | **`Int64`**（通貨最小単位 ＝ CU） | すべての金額。NFR-010。加減算は `checked` |
| **`Fx`** | **`Int64` バッキングの固定小数点 Q32.32** | 係数・比率・指数。乗除は `Int128` 中間、丸め方向は引数で明示 |
| **`Rational` 比較** | `a·d ≷ c·b` を `Int128` で評価 | **閾値の可否判定**（建玉上限・流通比率・コベナンツ・国債上限）。固定小数点の丸め誤差を判定に持ち込まない |
| **`EntityId`** | **`Int32`**（単調増加・再利用禁止。§2.1） | 全エンティティの同一性 |
| **`TickIndex`** | `Int32`（`t = 0` 起点） | 絶対ティック |
| **`Phase`** | **専用値型**（`Int32` バッキング・`int` への暗黙変換なし）＋ **`[NotForDisplay]`** | オークション／政治カレンダーの内部位相 0..19 |
| **`Ring<T>`** | **固定長 20 の環状バッファ** ＋ 書込位置 | 履歴系列（§3.11）。`data/serialization` §6.2 |
| **列挙型** | `Int32` バッキング。値は明示的に固定（並べ替え禁止） | レジーム・セグメント・帯域・世代・事象種別・`FaucetSinkId` 等 |
| **`Count`** | `Int64` | 加入者数・株数・設備基数（実数化しない） |

> **`double`／`float`／`decimal`／`System.Math` は `Carrier.Core` で禁止**（`contracts/rounding-determinism` §5.6）。
> `31`・`33` が `float[0,1]` と記す量（`opinion[4]`・`scandal`・`turnover` 等）は、
> **本書ではすべて `Fx`（Q32.32）で保持する。**［本書］ ——
> 兄弟設計書の `float` 表記は数学的な値域の記述であって実装型の指定ではないと解する（§11 疑義 DM-1）。

##### 1.3 §3 の計数単位（`[GameState]` 総数の定義）

> **計数単位は「フィールド」とする。**
> - **エンティティ型のフィールドは、その型ごとに 1 回だけ数える**（`License` が 8 フィールドなら、
>   免許が何枚あっても 8。インスタンス数は数えない）。
> - **配列・リストは 1 フィールド**（`licenses[]` は 1）。
> - **`Ring<T>` は 1 系列につき 1 フィールド**（20 ティック分で 1。書込位置は別途 1 フィールド）。
> - **固定長の添字付き配列**（`opinion[4]`）**は 1 フィールド。**
>
> この規則を §3 全体に一様に適用する。総数は §3.13 に集計する。

##### 1.4 分類の判定手順（Phase 4 が新しい変数を持ち込むときの手続き）

**§0.1 の拘束を実行可能にするための決定手続き**［本書］。上から順に評価する。

> **v1.1 で手順 2 と手順 3 の順序を入れ替えた**（`44` m-1）。
> v1.0 は手順 2 を「**`Tick` の出力に影響しうるか → No なら `[Derived]`**」としていたが、
> **本書自身の #83 `achievements[]` と #84 `score_acc` はいずれも `Tick` の出力に影響しない**
> （表示とスコアのためだけに存在する）。**v1.0 の手順に従うと両者が `[Derived]` に落ちるが、
> いずれも累積履歴であり現在状態から再計算できないため、`[Derived]` にすると失われる。**
> **「`Tick` に影響しない」かつ「再計算できない」量（累積カウンタ）が手順から漏れていた。**
> **再計算可能性のチェックを先行させることでこの穴を塞ぐ。**

| 順 | 問い | Yes のとき |
|---|---|---|
| 1 | **シェル側にしか存在せず、コアが知る必要がないか**（入力途中の値・スクロール位置） | **`[UiTransient]`**。§5 へ追記。**それ以上の手続きは不要** |
| **2** | **ゲーム状態のみから決定的に再計算できるか**（**v1.1 で手順 3 から繰り上げ**） | 3 へ。**No なら `[GameState]` 確定** → 5 へ（**`Tick` に影響するか否かを問わない**） |
| **3** | **`Tick` の出力に影響しうるか、またはセーブを跨いで保存されなければ失われるか** | 4 へ。**No なら `[Derived]`**（§4 へ追記。手続き不要） |
| 4 | **再計算のコストが 1 ティック予算（§8.2 の 3ms）に対して無視できるか** | **Yes なら `[Derived]`**（保持しない）。**No なら `[GameState]`** → 5 へ |
| 5 | **§3 へ追記し、`history/revision-history` §1.5 と同じ変更管理を経る**（理由・影響 ID・部長承認・§12 への記録） | — |

**本書の実例による検算**（v1.1。手順が §3 の分類を再現することの確認）:

| フィールド | 手順 2（再計算可能か） | 手順 3 | 手順 4 | 分類 |
|---|---|---|---|---|
| #83 `achievements[]` | **No**（累積履歴） | — | — | **`[GameState]`** ✔ |
| #84 `score_acc` | **No**（累積カウンタ） | — | — | **`[GameState]`** ✔ |
| #88 `capex_orders[]` | **No**（過去の発注列） | — | — | **`[GameState]`** ✔ |
| #23 `gen_ann_tick` | Yes（棄却サンプリング） | Yes | **No**（毎ティック棄却ループ） | **`[GameState]`** ✔ |
| #74 `blackout_set` | Yes（§10.3 で算出） | Yes | **No**（UI が毎ティック参照） | **`[GameState]`** ✔ |
| `COMMIT_i` | **Yes**（#88 の線形走査） | Yes | Yes | **`[Derived]`** ✔ |
| `ε_t`（株価の乱数の増分）・`m_t` | **Yes**（鍵から導出） | Yes | Yes | **`[Derived]`** ✔ |

> **手順 4 が「性能を理由に状態を増やす」唯一の正当な経路である。**
> **逆に、手順 2 で「再計算できる」ものを性能上の理由なく保持してはならない** ——
> 保持した瞬間に「状態と再計算結果が食い違う」という新しい欠陥面が生まれる（§9 DM-C4）。

---


### 2.2 `EntityId` の規則（旧 41 §2.1）

##### 2.1 `EntityId` の規則（`contracts/rng-keys` §5.4 の実装形）

> **`EntityId` は単調増加の割当子から発行し、一度使った値を再利用しない。**
> **割当子の次値 `next_entity_id` はゲーム状態に含める**（§3.1）。

```
EntityId    : Int32。0 は「無効・未割当」を表す予約値とする［本書］
発行        : id = next_entity_id ; next_entity_id += 1
再利用      : 禁止（アーキテクチャテスト I-7 で検査。`verification/invariants` §7.2）
スロット添字 : 固定長配列上の位置。EntityId とは別物であり、再利用してよい
```

**なぜ分離するか**（`contracts/rng-keys` §5.4）: `33` EXT-2（AI キャリアの倒産・退出）と AUC-28（新規参入）で主体が入れ替わる。
乱数の鍵に**スロット添字**を用いると、**退出した主体の乱数系列を新規参入社が引き継ぐ**。
とくに `MergerReview` ストリームは `key0 = 対象会社 EntityId` であるため、
これは「退出した会社で観測した `u_merger` が新会社にも適用される」という先読み経路になる。

| エンティティ | スロット上限 | `EntityId` の発行 |
|---|---|---|
| `Company` | **7**（プレイヤー 1 ＋ AI 最大 6）［要件 §5.3］ | 開始時に 5、参入時に最大 2 |
| `Market` | **6**［要件 Q-4］ | 開始時に 6。以後不変 |
| `License` | 可変（返還・剥奪・再発行がある） | 発行のたびに新規。**更新は同一 `EntityId` を保持し `renewal_count` を進める**（§2.5） |
| `Lot` | オークション 1 回あたり最大 5［33 AUC-17d］ | オークションごとに新規 |
| `RulingCase`／`MergerCase`／`LobbyCampaign` | 可変 | 起票のたびに新規 |
| `MinorEvent` | 可変 | 発生のたびに新規 |


### 2.3 中心となる型 —— 実装宣言（旧 40-01 §1.1）

##### 1.1 中心となる型

```csharp
public readonly record struct Money(long Raw);        // 通貨最小単位 CU。NFR-010
public readonly record struct Fx(long Raw);           // Q32.32 固定小数点。`contracts/rounding-determinism` §5.2
public readonly record struct EntityId(int Value);    // 0 = 無効・未割当（`data/types-ids` §2.1）
public readonly record struct TickIndex(int Value);
public readonly record struct Phase(int Value);       // [NotForDisplay]。int への暗黙変換を持たない

public sealed class WorldState { /* `41` v1.1.10 §3 の 93 トップレベルフィールド（#89 欠番・採番 #1〜#94） */ }

public interface ICommand { }                         // 閉集合。`contracts/commands-events` §7
public interface IPolicy { IEnumerable<ICommand> Decide(IWorldStateView view); }
```

```csharp
// ティックの唯一の入口。`contracts/rounding-determinism` §5.1
public static TickResult Tick(WorldState s, IReadOnlyList<ICommand> commands);

public sealed record TickResult(
    WorldState  Next,          // 新しい状態（s は変更しない）
    IReadOnlyList<GameEvent> Events,   // UI・チュートリアル・実績が購読する（§5.4）
    IReadOnlyList<Rejection> Rejected  // 受理されなかったコマンドと理由（§5.2）
);
```

> **`Tick` は純関数である。** 時刻・乱数源・I/O・並列性をこの関数の外に置かない（`contracts/rounding-determinism` §5.1）。
> 内部で可変バッファを用いてよいが、**呼び出し側から観測できる副作用を持たない。**

---


### 2.4 `[GameState]` の実装型対応（旧 40-01 §3.1）

##### 3.1 `[GameState]` の実装型対応

**`data/gamestate-catalog` の全フィールド**（トップレベル 127・エンティティ型内部 14 型）を実装する。
**型の対応は `data/types-ids` §1.2 の型体系に従う。本書は繰り返さない。**

**#89 の扱い（欠番）**:

```csharp
// `41` v1.1.7: #89 employees は [Derived] へ降格し欠番として予約。
//                   #90 ever_positive_ocf・#91 delegation_log・#92 cum_ocf・#93 ever_positive_ebit・#94 cum_ebit。
// [Field(89)] は永久に使用しない（SER-5）。
```

- **フィールド ID（`[Field(n)]`）は §6 の直列化に用いる番号であり、`data/gamestate-catalog` §3 の番号と 1 対 1 に対応させる。**
- **#89 を再利用しない**ことを §8 のマニフェスト照合で機械的に検査する（**#90 が最新の採番である**）。


### 2.5 `Fx` 補助 API と演算子（旧 40-01 §7.2・§7.2.1）

> **移送の範囲**: 旧 40-01 §7.2 L754–859 のうち **L754–821・L851–855（73 行）**。
> **L822–850（`Rounding` の定義と tie 規則）・L856–859（禁止 API）は `contracts/rounding-determinism`**
> **§1.6・§1.8 が段 1a で移送済みであり、同契約が所有する**（同 §4 の由来表・同 L45 の明記）。
> **計画 §2.5 の注記「§7.2.1 L765–859（95）」との差は判断事項 J-T2 に登録した。**

##### 7.2 数値

```csharp
// 乗除は Int128 を中間表現に用い、丸め方向を引数で明示する
public static Fx Mul(Fx a, Fx b, Rounding r);
public static Fx Div(Fx a, Fx b, Rounding r);

// 閾値の可否判定は有理数の厳密比較（固定小数点の丸め誤差を判定に持ち込まない）
public static bool RatioGe(long a, long b, long c, long d);   // a/b ≥ c/d ⇔ a·d ≥ c·b（Int128）
```

##### 7.2.1 `Fx` 補助 API と演算子（**v1.0.3 で追加。`40-02` v1.1.1 の N-4／X-9。v1.1.2 で演算子群を追加。同 **v1.2.1** の X-10**）

**`32` v1.1.6 §4.2.1 が `Φ` の単独評価を禁じて因数分解形 `Ψ` を確定した**結果
（`Φ_t(0) = P̂·S/λ` は `42` の初期値で Q32.32 の表現域を約 298 倍超過する）、
**`domains/capital-market/market-impact` §2.2 の実装が `Money` と `Fx` をまたぐ演算を要するようになった。**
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

// ── 演算子群（v1.1.2 で明示宣言。`40-02` v1.2.1 疑義 X-10）──────────────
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
| **A-10**〈**v1.1.2 新設。`40-02` X-10**〉 | **演算子には丸めが発生しない** | **比較は `Raw`（`Int64`）の符号つき整数比較そのもの、加減算は `Raw` の加減算そのものである。****スケールが同一（ともに Q32.32）であるため桁合わせが不要であり、丸めの余地が構造的に存在しない。****∴ `Rounding` 引数を取らない。**丸めが要るのは**スケールが変わる演算**（乗除・narrowing）だけであり、それらは A-1 のとおり方向を必須引数とする |
| **A-11**〈**v1.1.2 新設**〉 | **加減算・単項マイナスの桁溢れは例外**（`checked`） | **A-2／A-3 と同じ思想。**`Fx.MinValue` の単項マイナスも例外である（2 の補数の非対称性。A-6 と同型）。**飽和させない** —— **表現域超過はゲーム状況ではなく実装欠陥の合図であり、静かに飽和すると `domains/capital-market/market-impact` §4.2.1 の定義域検査（`|λA/S| ≤ 8`）を通過したように見えてしまう** |
| **A-12**〈**v1.1.2 新設**〉 | **`==` を等値判定に用いてよい** | **`Fx` は正規形を持つ**（同一の数値は同一の `Raw`）。**浮動小数点と異なり `NaN`・`-0.0`・非正規化数が存在しない**ため、`==` は数学的等号と一致する。**`GetHashCode` は `Raw.GetHashCode()`**（`contracts/rounding-determinism` §5.6 が禁じるのは**文字列**ハッシュのプロセス毎ランダム化であり、整数ハッシュは決定的である） |

> **なぜ明示宣言するか**（`40-02` X-10）: **A-4 の用例
> `Verify.Domain(Fx.Abs(x) <= Fx.FromInt(8))` は既に比較演算子を前提としている**が、
> v1.1.1 まで §7.2 の宣言に演算子が無かった。
> **`40-02` の M-8（`Fx` 補助 API の未宣言によるコンパイル不能）と同種の欠落**であり、
> **実質的に既存の要求を明文化するものである**（新しい機能の追加ではない）。

**設計の要点**

| # | 規則 | 理由 |
|---|---|---|
| **A-1** | **`MulToMoney`／`MulMoney` は丸め方向を引数で必須とする。既定値を持たせない** | **`contracts/rounding-determinism` §4.7 #1 が支配するのは外側の `⌈Ψ⌉` であって、この内側の narrowing ではない**（`40-02` N-4）。既定に委ねると**規約の外側で暗黙の丸めが入り、分割不利・往復損の性質が保証できなくなる** |
| **A-2** | **中間表現は `Int128`。`Int64` へ落とすのは最後の 1 回だけ** | `m.Raw`（`Int64`）× `f.Raw`（`Int64`）は最大 `2^126` オーダー。**途中で `Int64` に落とすと X-8 で除去したばかりの桁溢れが戻る** |
| **A-3** | **narrowing が表現域を超えたら例外を送出する。飽和させない** | **`32` V2 と同じ思想**。**飽和は「説明のつかない価格歪み」を生む**（X-8 が除去した当のもの）。**表現域超過はゲーム状況ではなく実装欠陥の合図である** —— 定義域は呼び出し側が保証する（下記 A-4） |
| **A-4** | **定義域の保証は呼び出し側の責務。API は検査するが回復しない** | `domains/capital-market/market-impact` §2.2 は `Verify.Domain(Fx.Abs(x) <= Fx.FromInt(8))` を**呼び出し前**に置く（`domains/capital-market/market-impact` §4.2.1 (2)）。**定義域を外れたときの正しい振る舞いは「価格をクランプする」ではなく「数量を切り下げる」**であり、それは受理判定（`domains/capital-market/market-impact` §2.3 の 7）の仕事である |
| **A-5** | **例外は §9 の最上位境界で捕捉され、緊急セーブ ＋ 安全停止になる** | **未捕捉のクラッシュにしない**（NFR-030・`data/serialization` §6.6）。**リリースでも `Carrier.Verification` は有効**であり（`contracts/README` §4.1 R-4）、I-7a（桁溢れ検知。`Int128` 中間結果を含む。`verification/invariants` §8.3）の**実際の検出点が本 API である** |
| **A-6** | **`Abs(Fx.MinValue)` も A-3 と同じく例外**（`−2^63` に正の対応値が無い） | 2 の補数の非対称性。**定義域検査（`|λA/S| ≤ 8`）を通っていれば到達しない**ため、到達は実装欠陥である |
| **A-7** | **`FromInt(v)` は `|v| ≤ 2^31 − 1` を要求する**（Q32.32 の整数部） | 超過は A-3 と同じ扱い。**`Fx.FromInt(8)` のような定義域定数の生成が主用途**であり、大きな値を渡す設計にはなっていない |

| # | 規則 | 内容 |
|---|---|---|
| **A-8** | **5 件すべてにゴールデンベクタを置く** | **境界値（表現域の直前・直後）・tie・負値・ゼロ**を含む固定表で単体テストする（`contracts/rounding-determinism` §5.2 の `DetMath` と同じ扱い）。**A-3 の例外送出そのものも期待値として固定する** |
| **A-9**〈**v1.1.1 で用例を差し替え。`45` R-2**〉 | **`MulToMoney` と `MulMoney` を使い分ける** | **金額尺度の結果は必ず `MulToMoney`**（`Money` を返す）。**`MulMoney` は「金額に比例するが金額ではない<u>無次元量</u>」を `Fx` で受ける場合にのみ用いる**（例: 比率・指数の中間項）。**`MulMoney` の方が表現域が著しく狭く**（Q32.32 の整数部は ±2^31 ＝ 約 2.1×10^9 であり、`42` の初期値規模の金額は容易に超える）、**代金相当量を `Fx` に入れると桁溢れする。**<br>**現時点で `MulMoney` の用例は存在しない** —— **`40-02` v1.2 は `Ψ` を `MulToMoney` 直行へ変更し、検査点 **V-M6l** で `Fx.MulMoney` の使用を［拘束的］に禁止した**（「代金相当量が `Fx` 型に入る式を V6 のコード検査で失敗とする。`Ψ` は必ず `Money`」）。**∴ 本 API は宣言のみを保持し、`Fx` 内の中間演算に限って将来用いうる**。**v1.0.3 の用例「`Ψ` の中間」は現行仕様と逆であったため撤回する** |


### 2.6 データ構造方針（旧 34 §8.4）

##### 8.4 データ構造方針

- **固定上限を前提に配列で持つ**: マーケット 6・事業主体の配列容量 7（ゲーム上の事業主体は最大 6＝AI 5 ＋プレイヤー）・世代 5 はいずれも要件で上限が確定している
  （`requirements/scope` §5.3）。動的コレクションではなく**添字アクセス可能な固定長配列**で保持し、
  反復順序を添字順に固定する（§5.6 の列挙順序規律と同じ目的）。
- **ティック処理でヒープ確保を行わない**: 作業領域は事前確保して再利用する。
  定常状態の gen0 確保量を CI で計測し、**ゼロに近い水準を維持する**（GC が §8.1 の予備 200ms を食わないため）。
- **LINQ をティック経路で使わない**（可読性のための使用は初期化・UI 側に限る）。
- **状態のコピー**: `Tick` の不変性（§5.1）は、毎ティック全状態をコピーする必要を意味しない。
  ダブルバッファ（前ティック状態と現ティック状態の 2 面）で足りる。
  往復検証（NFR-014）とゴールデントレースは前面の正準バイト列に対して行う。

---


## 3. 状態と入出力

| 区分 | 内容 |
|---|---|
| 入力 | なし |
| 出力 | 型定義・標識 |
| 所有する状態（書ける） | **なし**（`contracts/state-ownership` に登録する集合は空。本部品は型を定めるだけで状態を持たない） |
| 読み取り専用参照 | なし |
| 呼び出しタイミング／段／画面遷移 | **全段**（型として） |
| コマンド・イベント | なし |

## 4. 境界契約

**本節は契約への参照であり、契約の内容を再掲しない。**

| 相手 | 何を受け渡すか |
|---|---|
| **CT-07** `contracts/rounding-determinism` | **唯一の内容参照**。丸め方向の規約・`Rounding` の tie 規則（§1.6）・禁止 API のビルド検査（§1.8）は同契約が持つ。本部品は**機構**（`Fx` の API と規則 `A-1`〜`A-12`）だけを持つ |
| `contracts/ui-readable-state` | **同じ 4 標識の定義表を §1.1 に持つ**（段 1a）。**実体の所属は判断事項 J-T1。**同契約は綴りのみを持つのが `TR-08`／D2-17 の建付け |
| `contracts/name-registry` | 識別子の綴りと所有部品の解決（**名前解決であり内容参照ではない**。原則 1(A)） |
| `contracts/state-ownership` | 本部品は状態を所有しない（§3） |
| `data/gamestate-catalog` | `[GameState]` の全目録。本部品は**分類の手続き**だけを持ち、目録を持たない |
| `data/entities` | エンティティ型の内訳。本部品は `EntityId` の**発行規則**だけを持つ |
| `contracts/performance-budget` | ティック予算（旧 34 §8.1・§8.2）。§2.6 のデータ構造方針はその予算を守るための手段である |

## 5. 不変条件・受入テスト

| # | 内容 | 出典 |
|---|---|---|
| 1 | **金額は int64 表現である**（`Money` ＝ `Int64`。NFR-010） | 計画 §2.5 表 B |
| 2 | **`Fx` 演算が決定的である**（CT-07） | 同上 |
| 3 | **`EntityId` を再利用しない**（`I-7`。検査は `verification/invariants`） | §2.2 |
| 4 | **`A-1`〜`A-12` の 5 件すべてにゴールデンベクタを置く**（`A-8`） | §2.5 |
| 5 | **往復検証（NFR-014）は前面の正準バイト列に対して行う** | §2.6 |

**受入根拠として引くもの（移送しない）**: `42` §2.6「int64 安全域の確認」。
**`meta/path-map.md` は同節を `balance/initial-values` へ割り当てている**ため、
本部品は**参照に留めた**（判断事項 **J-T4**）。

## 6. 未解決の判断

**本部品は判断を発明しない。**次の 5 件は移送の過程で発見したものであり、**判断者は部長**である。
`decisions/open-questions` は未作成のため、当面は `60-restructure/51-s2-types-log.md` §5 が台帳である。

1. **J-T1 —— 4 標識の定義表の所有。**計画 §2.5 の責務欄は本部品の筆頭に「4 標識」を挙げるが、
   **段 1a で `contracts/ui-readable-state` §1.1 が旧 41 §1.1 L48–61 を移送済み**であり、
   `contracts/identifier-registry`（死角 a・型標識 7 種）も所有を
   `contracts/ui-readable-state`・`contracts/non-disclosure`・`contracts/state-ownership` と登記している。
   **本部品は再掲せず参照に留めた**（計画 §4.1 が「型定義の再掲」を禁じるため）。
   計画の責務欄を改めるか、標識表を L1 へ移すか。
2. **J-T2 —— 旧 40-01 §7.2 の分割線。**計画 §2.5 は「§7.2.1 L765–859（95 行）」、
   段 1a 群②の実測 `b` は「L754–821・L851–855（73 行）」。**本部品は 73 を採った。**
   根拠は行数注記ではなく現物である —— **`contracts/rounding-determinism` が L822–850・L856–859 を
   物理的に保持している**ため、95 を採ると二重の正本になる〔D2-2「行数注記は非権威」〕。
   段 1a レビュー（`60-restructure/46` L676）も「`data/types-ids` は 87 ＝ 73 ＋ 14」と集計済み。この採用の可否。
3. **J-T3 —— フィールド総数が移送先の 2 部品で食い違う**〔**恒等式・行数・識別子のいずれも動かさない。D2-14 型**〕。
   §2.3（旧 40-01 §1.1）は「**93** トップレベルフィールド（#89 欠番・採番 #1〜#94）」、
   §2.4（旧 40-01 §3.1）は「`41` **v1.1.10** §3 の **174** フィールド（トップレベル 93・エンティティ内部 81／14 型）」。
   一方、現行の旧 41 は **v1.1.13** であり §3.13 は「**99**／**84**／総計 **183**」と集計する（`data/gamestate-catalog` の移送先）。
   **逐語移送したため、本部品は 93／174／81 を、`data/gamestate-catalog` は 99／84／183 を主張する。**
   **どちらの部品も内部では整合しており、検査 1・2・3・5 はすべて素通りする。**
   旧 41 §3.13 の改訂履歴は「v1.1.7 で 174 → v1.1.10 で 180 → v1.1.11 で 183」と記すので、
   **40-01 の「174」は v1.1.7 相当であり、付された版番号「v1.1.10」自体も食い違っている。**
   陳腐化した引用として更新するか、生きた不一致として登録するか。
4. **J-T4 —— `42` §2.6 の扱い**（§5 末尾）。
5. **J-T5 —— 旧 41 §2 の見出し行 L130–131（2 行）がどの部品の移送元欄にも入っていない。**
   §1 は L46–129、§2.1 は L132–157、`data/entities` は L158–532 であり、**`## 2. エンティティ定義と ID 規則` の
   見出しと直後の空行が分母に入らない。**識別子・数値・式を 1 つも含まないため検査 2 では見えない。

## 7. 由来

**移送元の版は `meta/frozen-manifest.md`（段 0 ⓪ の凍結・2026-08-18 15:07 再生成）を引く**〔計画 §4.3 規則 6〕。

| 移送元（文書 §・行） | 行数 | 凍結時の行数／版 | 着地先 |
|---|---|---|---|
| 旧 `41` §1 L46–129（**§1.1 L48–61 を含む**） | **84** | 1,329 行／v1.1.13 | §2.1 |
| 旧 `41` §2.1 L132–157 | **26** | 同上 | §2.2 |
| 旧 `40-01` §1.1 L55–85 | **31** | 967 行／v1.1.5 | §2.3 |
| 旧 `40-01` §3.1 L257–272 | **16** | 同上 | §2.4 |
| 旧 `40-01` §7.2 L754–821・L851–855 | **73** | 同上 | §2.5 |
| 旧 `34` §8.4 L1107–1120 | **14** | 1,408 行／v1.2.3 | §2.6 |
| **計** | **244** | | |

**移送元の全量（X）＝ 244・Y本文 ＝ 244。`a` ＝ 0／`b` ＝ 0／`c` ＝ 0。逐語移送である。**
**旧 `41` §1.1 L48–61（14 行）は `contracts/ui-readable-state` §1.1 にも存在する**（段 1a）。
**D2-17 (a) と同型の再移送として本部品に含めた。**所属の確定は判断事項 **J-T1**。

### 7.1 旧参照 → 新参照の対応表〔部長裁定 D2-13〕

**旧参照欄は `docs/` 接頭辞を省いて示す**（検査 3 が `docs/[0-9][0-9]` の 0 件を要求するため、
対応表そのものが検査を落とさないようにする）。**原文の綴りは `docs/` ＋ 下欄の値**である。

| 旧参照 | 現在の表記 | 規則 | 段 7 の最終形 | 出現 |
|---|---|---|---|---|
| `20 §1.4` | `requirements/non-functional §1.4` | **R-a** | `requirements/non-functional` | 1 |
| `20 §1.5` | `history/revision-history §1.5` | **R-a** | `history/revision-history` | 1 |
| `34 §6.1` | `data/serialization §6.1` | **R-a** | `data/serialization` | 1 |
| `20 §5.3` | `requirements/scope §5.3` | **R-a** | `requirements/scope` | 1 |
| `32 §4.2.1` | `domains/capital-market/market-impact §4.2.1` | **R-a** | `domains/capital-market/market-impact` | 2 |
| `32 §4.7` | `contracts/rounding-determinism §4.7` | **R-a** | `contracts/rounding-determinism` | 1 |
| `34 §4.1` | `contracts/README §4.1` | **R-a** | `contracts/README` | 1 |
| `34 §5.1` | `contracts/rounding-determinism §5.1` | **R-a** | `contracts/rounding-determinism` | 2 |
| `34 §5.2` | `contracts/rounding-determinism §5.2` | **R-a** | `contracts/rounding-determinism` | 3 |
| `34 §5.4` | `contracts/rng-keys §5.4` | **R-a** | `contracts/rng-keys` | 2 |
| `34 §5.6` | `contracts/rounding-determinism §5.6` | **R-a** | `contracts/rounding-determinism` | 2 |
| `34 §6.2` | `data/serialization §6.2` | **R-a** | `data/serialization` | 1 |
| `34 §6.6` | `data/serialization §6.6` | **R-a** | `data/serialization` | 1 |
| `34 §7.2` | `verification/invariants §7.2` | **R-a** | `verification/invariants` | 1 |
| `40-02 §2.2` | `domains/capital-market/market-impact §2.2` | **R-a** | `domains/capital-market/market-impact` | 2 |
| `40-02 §2.3` | `domains/capital-market/market-impact §2.3` | **R-a** | `domains/capital-market/market-impact` | 1 |
| `41 §1.2` | `data/types-ids §1.2` | **R-a** | `data/types-ids` | 1 |
| `41 §2.1` | `data/types-ids §2.1` | **R-a** | `data/types-ids` | 1 |
| `41 §3` | `data/gamestate-catalog §3` | **R-a** | `data/gamestate-catalog` | 1 |
| `41 §7` | `contracts/commands-events §7` | **R-a** | `contracts/commands-events` | 1 |
| `41 §8.3` | `verification/invariants §8.3` | **R-a** | `verification/invariants` | 1 |
| `31` | `31` | R-b | （段 7 で部品パスへ） | 1 |
| `32` | `32` | R-b | （段 7 で部品パスへ） | 2 |
| `33` | `33` | R-b | （段 7 で部品パスへ） | 2 |
| `34` | `34` | R-b | （段 7 で部品パスへ） | 1 |
| `40-02` | `40-02` | R-b | （段 7 で部品パスへ） | 7 |
| `41` | `41` | R-b | （段 7 で部品パスへ） | 3 |
| `42` | `42` | R-b | （段 7 で部品パスへ） | 2 |
| `44` | `44` | R-b | （段 7 で部品パスへ） | 1 |
| `45` | `45` | R-b | （段 7 で部品パスへ） | 1 |

**裸の `§N` と「本書」は書き換えていない**（段 1a `contracts/ui-readable-state` と同じ扱い）。
**件数を記録する**〔ハンドブック §2④ ——「0 件を要求しない。件数を記録」〕:
**裸の `§N`・「本書」の件数は `60-restructure/51-s2-types-log.md` §3 の表に記録した**（本部品の移送本文 244 行に対する実測）。
**全件の解決先は `60-restructure/51-s2-types-log.md` §4 の台帳にある。**
