# 契約: コマンド・イベント・DI 写像

| 項目 | 値 |
|---|---|
| 契約 ID | `contracts/commands-events` |
| 版 | 1.0 |
| 当事者（生成側） | `ui/*`・`domains/game/delegation`・`verification/reference-policy`・`verification/redteam` |
| 当事者（消費側） | `domains/*` 全 32・`ui/*` 全 10・`verification/*`・`data/serialization` |
| 依拠する部品 | `contracts/tick-order`・`contracts/name-registry`・`contracts/state-ownership` |
| 参照する識別子 | フィールド ID（引数の型の綴り）・コマンド ID `C-01`〜`C-29`・`DI-` 番号（**綴りのみ**。解決先は `contracts/name-registry`） |
| 変更手続き | **全当事者の合意 ＋ `decisions/decision-ledger` への記録 ＋ 影響部品の版数更新** |
| 最終照合 | 2026-08-18（移送元 **7** 節を §4 に全件明記〔**うち 3 節は B-1 の追補**〕。相手部品は段 1a 時点で未作成のため部品との照合は未実施） |

## 1. 契約の内容

### 1.1 コマンド目録

#### 1.1.1 規律（本契約 §1.2）

> **状態を変更しうる操作は `ICommand` の実装として列挙され、その集合は閉じている（closed set）。**
> **UI・委任執行器・参照プレイ方針・レッドチームのスクリプトは、すべて同じコマンド集合のみを発行できる。**

- **`30` の DI（意思決定項目）と 1 対 1 ではない。** 1 つの DI が複数コマンドに分かれることも、
  複数 DI が同一コマンドを共有することもある。**本表は DI → コマンドの写像である。**
- **v1.0 の「仮」7 行は v1.0.1 ですべて解消した。**
  内訳: **本契約 §1.4.3 が 4 種**（C-01・C-02 の引数単位／C-04 の単位統一／C-07 の争点不在）、
  **`30` v1.1.4 が 3 種**（C-25 → **DI-30** 新設／C-27 → **DI-31** 新設／C-23 の選択肢型録を `30` §11.2 で確定）。
  **∴ 本表に「仮」は残っていない。**

#### 1.1.2 プレイヤー操作コマンド

| # | コマンド | 対応 DI | 引数 | 確定状況 |
|---|---|---|---|---|
| C-01 | `PlaceCapex` | DI-01 | market, gen, **金額（CU）** | **確定**（本契約 §1.4.3。`domains/economy/subscriber-market` の発注上限が金額で与えられるため。セル基数は `C_new(G)` から導出＝表示のみ） |
| C-02 | `SellEquipment` | **DI-25**・G2 | market, gen, **簿価（CU）** | **確定**（本契約 §1.4.3。`X_eq = 10%` が保有設備簿価に対する比であるため判定が 1 段で済む）。**DI 番号を v1.0.1 で訂正**（下記） |
| C-03 | `SetPlanPrice` | DI-03・E2 | market, segment, price | 確定 |
| C-04 | `SetAdBudget` | DI-04 | **売上高比率（ベーシスポイント）** | **確定**（本契約 §1.4.3。委任 ON/OFF で単位が変わらないよう比率に統一。金額は UI 側で換算表示） |
| C-05 | `SetWageIndex` | DI-05 | `Fx` | 確定 |
| C-06 | `DeclareDividend` | DI-06 | 金額 | 確定（INV-E1 の上限判定と連動。`contracts/rounding-determinism` #13） |
| C-07 | `SwitchGeneration` | G1（**旧 DI-24 は DI-25／G1 へ統合**） | 目標 `genmix` | **確定**（委任不可が確定済みであり粒度に争点なし。本契約 §1.4.1） |
| C-08 | `DrawLoan` / `RepayLoan` | DI-08 | 金額 | 確定 |
| C-09 | `IssueEquity` | DI-09・A4 | 株数 | 確定（発行承認枠 #50 を消費） |
| C-10 | `BuybackShares` | DI-11 | 株数 | 確定（`buyback_recent` #53 を消費）。**仕訳は `E-01 −Pay(n) / A-01 −Pay(n)`** ——**借方は #33 `equity_paid` の減額であり #32 `retained` を動かさない**（`42` v1.2 裁定 C-1。v1.1.1 で明記）。買戻株は即時消却（FR-869） |
| C-11 | `TradeAiShares` | DI-13 | issuer, 売買, 株数 | 確定 |
| C-12 | `TradeGovBond` | 委任 5 | 買/売, 金額 | 確定 |
| C-13 | `ProposeAuthorizedCapital` | DI-12・A4 | 枠株数 `g ≤ g_max` | 確定 |
| C-14 | `RegisterForAuction` | DI-14・A3 | — | 使わない（登録は自動・AUC-2） |
| C-15 | `SetBidCap` | DI-15・A1 | `B̄` | 確定 |
| C-16 | `SubmitBid` | DI-17・A1 | `b_player` | 確定（**1 回のみ・撤回不能**） |
| C-17 | `ApplyMergerReview` | DI-22・R3 | target | 確定（AT-6b の手数料 0.5% が即時 S7） |
| C-18 | `AcceptRemedy` / `WithdrawMerger` | R4 | — | 確定 |
| C-19 | `StartComplianceAction` | DI-19・R1 | case | 確定 |
| C-20 | `FileLobbyCampaign` | DI-18・R2 | subject, `L`, `D` | 確定 |
| C-21 | `CancelLobbyCampaign` | — | campaign | 確定（**鍵を前進させない**。LOB-3） |
| C-22 | `ApplyLicenseRenewal` | DI-20・DI-21 | license | 確定 |
| C-23 | `RespondToMinorEvent` | DI-26 | event, 選択肢 | **確定**（`domains/game/minor-events` の型録が「提示される選択肢」を全 family について確定。選択肢 enum はこれを写す） |
| C-24 | `SetDelegation` | DI-27 | index 0..5, on/off, param | 確定 |
| C-25 | `ExecuteIpo` | **DI-30** | 公開株数 | **確定**（`30` v1.1.4 が DI-30 を新設。**v1.0 の「DI-28 相当」は誤り** —— DI-28 は「RING への商用参入をオークション待ちにするか」であり IPO ではない。本契約 §1.4.1 X-2） |
| C-26 | `AdvanceTick` | — | — | 確定（**時間はこのコマンドでのみ進む**。FR-102） |
| C-27 | `RespondToUsoDesignation` | **DI-31** | market | **確定**（`30` v1.1.4 が DI-31 を新設。書き下し (c) phase 10 の対応 DI を DI-01 から DI-31 へ付け替え済み。本契約 §1.4.1 X-3） |
| C-28 | `SaveGame` / `LoadGame` | — | slot | 確定（**ゲーム状態を変更しないため厳密にはコマンドではない**。§1.1.3） |
| C-29 | `PayOrganizationCost` | — | company | 確定（人事の稟議〈採用・研修・職場の更新〉の費用。その期の現金からその他営業費用 P-05・S2 で払う。額は正・現金不足は拒否。ringi-spec §12.1） |

> **v1.0.1 での実害級の訂正（`process/handover-ledger` #13 の回付）**:
> **C-02 `SellEquipment` の対応 DI を `DI-02` から `DI-25` へ訂正した。**
> **`30` の DI-02 は「既存設備の維持・更新の発注」であり、委任許可リスト 1 に対応する（委任可）。**
> **設備の売却・除却は DI-25 であり、委任不可である。**
> v1.0 の写像は**委任可否を逆にしており**、そのまま実装すると
> **委任執行器が `SellEquipment` を発行できてしまい、FR-108 の「禁止リストに API 経路が存在しないこと」の検査を
> 通過してしまう**（Q-13 禁止リストは設備売却を委任対象外としている）。
> **§1.1.6 の委任写像は当初から C-01 のみを参照していたため、委任側の実装は影響を受けない**が、
> **DI → コマンドの正本である本表が誤っていた**ため訂正する。

#### 1.1.3 コマンドでないもの（明示）

- **セーブ／ロード**（C-28）は `Tick` の入力ではなく、行動列に含まれない。
- **ドロワー開閉・ペイン切替・ソート**（`ui/data-reachability`）は `[UiTransient]` であり、コマンドではない。
- **委任の自動執行は「コマンドを発行する」**（FR-109・FR-824）。委任執行器は上表のうち
  **許可リスト 6 項目に対応するコマンドのみを発行できる**よう、方針側の出力型で制限する（`34` §12 C-11）。

#### 1.1.4 存在してはならないコマンド（型として作らない）

FR-806・FR-609・FR-611・FR-869・FR-874・SC-05／06／22／24 に対応。

空売り／信用取引／デリバティブ／子会社の設立・IPO・清算／第三者銘柄の売買／
**非上場 AI 競合に対する一切の資本取引**（株式売買・持分取得・買収・是正措置譲渡）／
自己株式の再売却／**自発的上場廃止**／株式市場の無効化設定／免許の売買。

> **これらは「画面に出していない」ではなく「型が存在しない」ことで満たす。**
> V1・V4・V6 の受入基準（「UI・API 経路が存在しないこと」）がコード検査で確定的に判定できる。

#### 1.1.5 DI 番号の欠番について

**【v1.0.1 で解決】`30` v1.1.3 が欠番であることを明示し、v1.1.4 が DI-30・DI-31 を新設した。**

> **DI 体系は 27 項目**（**DI-01〜DI-31、欠番 3 件: DI-10・DI-23・DI-24**。最大番号 **DI-31**）。
>
> **欠番の理由**（`30` v1.1.3）: 起草過程で **DI-10「IPO」→ DI-09（増資・公募・第三者割当）**、
> **DI-23「是正措置の受諾／撤回」→ DI-22（M&A の着手）**、
> **DI-24「世代切替の実行タイミング」→ DI-25（旧世代設備の売却・除却）と `domains/game/tick-operation-model` G1** へそれぞれ統合された。
> **欠番は再利用しない。新規項目には現行の最大番号の次を割り当てる**
> （再利用すると `41` のデータモデルと `verification/proofs` の `S_t` 集合の版間比較が成立しなくなるため）。
>
> **DI-10 が IPO の欠番でありながら、IPO の DI が DI-30 として新設された**のは、
> DI-09 への統合が「増資と IPO を同一項目とする」判断であったのに対し、
> **IPO は `domains/capital-market/ipo` の IPO-1〜3 の充足判定を伴う別個の意思決定である**ことが
> 本契約 C-25 の起草で判明したためである（本契約 §1.4.1 X-2 → `30` v1.1.4）。**欠番 DI-10 は復活させない。**

#### 1.1.6 委任 6 項目 → コマンドの写像（FR-108 の許可リスト）

**委任執行器はこの 6 行のコマンドのみを発行できる**（`34` §12 C-11 の型制約の実装対象）。

| # | 委任できる操作（Q-13） | **対応 DI**（`verification/proofs`） | 発行コマンド | 執行ティック | 方針パラメータ（`domains/game/delegation`） |
|---|---|---|---|---|---|
| 1 | 既存設備の維持・更新の発注 | **DI-02** | **C-01** `PlaceCapex`（同世代内に限定） | 毎ティック | 更新閾値・1 ティック上限（保有簿価の 5%） |
| 2 | 料金プランの物価連動改定 | **DI-03**（部分可） | **C-03** `SetPlanPrice` | 4 ティックごと | 改定率 `π/400` |
| 3 | 広告・販売費の予算維持 | **DI-04** | **C-04** `SetAdBudget` | 毎ティック | 売上高比率（既定 4.0% ＝ **400bp**。§1.1.2 で単位を bp に統一） |
| 4 | 配当方針の定率執行 | **DI-06** | **C-06** `DeclareDividend` | 4 ティックごと | 配当性向（既定 30%） |
| 5 | 余剰資金の国債への定率振替 | **DI-07** | **C-12** `TradeGovBond`（買のみ） | 毎ティック | 振替率 50%・上限厳守 |
| 6 | 採用・賃金の物価連動改定 | **DI-05** | **C-05** `SetWageIndex` | 4 ティックごと | 改定率 `π/400` |

> **DI-02（維持・更新＝委任可）と DI-25（売却・除却＝委任不可）は別項目である。**
> 本表が参照するのは **C-01 のみ**であり、**C-02 `SellEquipment` は委任執行器の出力型に含まれない。**
> §1.1.2 の v1.0 の写像誤り（C-02 → DI-02）は本表には波及していなかった。

> **委任は最適化しない**（FR-107）。方針パラメータは**定数であり状態依存の分岐を持たない**（`domains/game/delegation`）。
> **執行器の出力型を上表 6 コマンドの共用体に制限する**ことで、
> 禁止リスト（資本政策・株式売買・入札・ロビイング・規制対応・免許手続・世代移行・小粒事象）への到達を型で塞ぐ。
> **委任が発行したコマンドも行動列に記録される**（FR-109・FR-824）。

> **委任 5 とコベナンツの相互作用**（`domains/game/delegation`・`31` §13.5-3）:
> C-12 が国債を積むと FR-707（借入実行時にも金融資産上限を判定）により**委任が原因で借入が実行不能になりうる。**
> **これは exploit ではなくプレイヤーが不利になる方向であり**（`31` §14 C-15）、
> **UI での提示は `30`／`35` の責務**である。本契約は状態としては #41 `bonds` と #34 `debt` の
> 併存として表現するに留める。

---

### 1.2 コマンドによる状態変更の一本化

> **状態を変更しうる操作は `ICommand` の実装として列挙され、その集合は閉じている（closed set）。**
> **UI・委任執行器・参照プレイ方針・レッドチームのスクリプトは、すべて同じコマンド集合のみを発行できる。**

これが担保するもの:

- **FR-108・FR-806・FR-609・FR-611・FR-869・FR-874 ほかの「UI・API 経路が存在しないこと」**が、
  「画面に出していない」ではなく**「型が存在しない」**として満たされる。V1・V4 の受入基準がコード検査で確定的に判定できる。
- **FR-109／FR-824（委任の自動執行が行動列に含まれること）**が構造的に成立する。
  委任執行器は方針からコマンドを生成する以外の能力を持たない。
- **FR-821（状態＋行動列に対する決定性）**の「行動列」がコマンド列そのものとして実体化する。
- **FR-802（対策の常時強制・迂回経路なし）**: コマンドの受理判定（可否・上限・ブラックアウト・クーリング）は
  `Carrier.Core.Rules` の一箇所で行われ、シェルはその判定結果を表示するだけである。
  **シェル側の判定は UI の先読み表示にすぎず、実際の可否はコアが決める。**

#### 1.2.1 一本化の唯一の例外 — 提示記録（`ILessonLog`）（**v1.2.1 で新設。`40-04` UB-4**）

> **例外は 1 経路のみである。他に例外を作ってはならない。**
>
> **シェルは `ILessonLog` を通じて `[GameState]` の 2 フィールドだけを直接更新できる**:
> **`41` #81 `lesson_read[21]`（レッスン既読）と #83 `achievements[]`（実績解除状態）。**
> **`ILessonLog` は他のフィールドへ書けない型として提供する**（書込先を型で限定する）。

**なぜコマンドにしないか**: いずれも**プレイヤーが「読んだ」「達成した」という提示の記録**であって
**意思決定ではない。** コマンドにすると `contracts/tick-order` の「読む → 決める → 確定する」の
**「決める」に混入し**、`ui/tutorial-ui` T-6 が定めた「ドックの開閉・既読はコマンドではない」と衝突する。
また **FR-109 の行動列**（委任の自動執行を含む）に既読が混ざると、**行動列の意味が「意思決定の列」でなくなる。**

**例外の境界 — この 3 点が成り立つ限りにおいてのみ許される**［本契約］:

| # | 条件 | 根拠と検査 |
|---|---|---|
| **1** | **書込先が `lesson_read`・`achievements` の 2 フィールドに限られる** | `ILessonLog` の型で限定。**アーキテクチャテストで、シェルから `WorldState` への書込が `AdvanceTick` と `ILessonLog` の 2 経路しか存在しないことを検査する** |
| **2** | **この 2 フィールドが `Tick` のいかなる規則の入力にもならない** | **決定論への影響がゼロであることの根拠。**同一の状態＋同一のコマンド列に対する `Tick` の出力は、既読状態によらず一致する。**コード検査**（`41` I-7 系と同じ静的検査に載せる） |
| **3** | **実績の解除条件は `IWorldStateView`（非開示除外ビュー）のみを入力に取る** | `contracts/non-disclosure` の第 4 経路。**既に規定済み。**本例外はこれを緩めない |

**3 つの機構への影響がゼロであることの確認**:

| 機構 | 影響 | 理由 |
|---|---|---|
| **決定論（FR-821・NFR-011）** | **なし** | 条件 2 により `Tick` の出力に現れない。**行動列にも入らない** |
| **リプレイ／ゴールデントレース（`contracts/rounding-determinism`）** | **なし** | ゴールデントレースは**ハーネスが生成する状態列**に対して取る。**ハーネスはレッスンを読まないため書込が発生しない。**仮に発生しても条件 2 により以後の `Tick` 出力は変わらない |
| **セーブ・checksum（`data/serialization`・FR-932）** | **通常どおり含まれる** | 2 フィールドは `[GameState]` であり、**ペイロードにも checksum の対象にも通常どおり入る。****除外しない** —— 除外すると往復一致（FR-932）の対象から漏れ、既読が失われる |

> **「checksum に影響がない」のではなく「決定論とリプレイに影響がない」ことが例外の根拠である。**
> **checksum は通常どおり変化する**（既読を付ければセーブの内容が変わるのは正しい挙動である）。
> **両者を取り違えないこと。**

#### 1.2.2 書き込み集合の宣言と呼び出しグラフ検査（**v1.2.3 で新設。`40-03` v1.1 の疑義 D-4003-12**）

> **v1.2.2 までのアーキテクチャテストは<u>アセンブリ／名前空間単位</u>であり
> （R-1〜R-4・禁止 API・`[NonDisclosure]`・`[UiTransient]`・`[NotForDisplay]`）、
> <u>メソッド単位</u>の規則を表現できなかった。**
> **`verification/ci-checks` の CHK-B・CHK-C、および CHK-16・CHK-17 はいずれもメソッド単位の性質であり、実行できなかった。**
> **本節はその機構を規定する。**

**(1) `[WriteSet]` 属性 —— メソッドが書き込む `[GameState]` フィールドの宣言**

```csharp
[AttributeUsage(AttributeTargets.Method)]
public sealed class WriteSetAttribute : Attribute
{
    public WriteSetAttribute(params string[] fields);   // 例: "License.status", "License.holder", "#69"
}

[WriteSet("License.status", "License.holder", "License.expiry", "License.tier",
          "License.milestones", "License.granted_tick", "#69")]
static void GrantLicense(ref WorldState s, in Lot lot, EntityId winner) { … }
```

- **宣言は `41` の識別子で書く** —— トップレベルは **`#n`**（採番）、エンティティ内部は **`型名.フィールド名`**。
  **`data/gamestate-catalog` の目録に無い識別子を書いたらビルド失敗**（`verification/ci-checks` のマニフェストと同じ突合を用いる）。
- **`[GameState]` を書くメソッドは `[WriteSet]` を必須とする。**属性が無いメソッドの書き込みはすべて違反である。

**(2) 宣言外書き込みの静的検査（CHK-A の静的化）**

| 検査 | 内容 |
|---|---|
| **WS-1** | **メソッドが実際に書き込むフィールド集合 ⊆ `[WriteSet]` の宣言**。超過は違反 |
| **WS-2** | **宣言したが書き込まないフィールドがあれば警告**（宣言の陳腐化を検出する。`40-03` CHK-A は「厳密一致」を求めるため、本検査で等号にする） |
| **WS-3** | **`[GameState]` を書くメソッドで `[WriteSet]` が無いものは違反** |

> **書き込みの追跡は、フィールドへの代入と `ref`／`out` での引き渡しの双方を対象とする。**
> **`ref WorldState` を受け取って別メソッドへ丸ごと渡す場合、被呼び出し側の `[WriteSet]` が呼び出し側へ伝播する**
> （下記 (3) の到達可能性と同じグラフを用いる）。

**(3) 呼び出しグラフの到達可能性検査**

```csharp
[CallGraphDeny(From = "Carrier.Core.Market.Mna", To = "GrantLicense")]
[CallGraphDeny(From = "Carrier.Core.Politics.Auction", To = "TransferLicense")]
[CallGraphOwner("sanction_step", Owner = "SanctionLadder")]   // 当該フィールドを書けるのは Owner のみ
```

| 検査 | 内容 | 対応する `40-03` の検査 |
|---|---|---|
| **CG-1** | **`From` の名前空間から `To` のメソッドへ到達可能な呼び出し経路が存在しないこと** | **CHK-B**（`GrantLicense` が M&A から到達不能／`TransferLicense` がオークションから到達不能） |
| **CG-2** | **`[CallGraphOwner]` で所有者を宣言したフィールドは、その所有メソッド（およびその配下）以外から書かれないこと** | **CHK-C**（`id` はどこからも書き換えない／`renewal_count` は `Renew` のみ／`sanction_step` は `SanctionLadder` のみ） |
| **CG-3** | **`40-03` CHK-16 の三脚**（`C_i`・`FreeCash`・CS-1 上限が互いの出力を入力にしない）を、**呼び出しグラフ＋データフローで検査** | **CHK-16**（`domains/economy/equipment-generations` が契約を持つ） |
| **CG-4** | **CHK-17 相当**（`40-03` が指定する到達不能規則） | CHK-17 |

> **CG-2 は「書き込み禁止」ではなく「所有者の指定」である。**
> `id` のように**どこからも書かれない**フィールドは `Owner` を空にして表現する（初期化のみ許す）。

**(4) 実装手段とコスト**

| 項目 | 内容 |
|---|---|
| **手段** | **Roslyn アナライザ**（`DiagnosticAnalyzer`）。WS-1〜3 はメソッド本体の構文木走査、CG-1〜4 は**呼び出しグラフの推移閉包**。**いずれもコンパイル時に完結し、実行時コストはゼロ** |
| **既存機構との関係** | **R-1〜R-4 のアセンブリ単位検査を置き換えない。補完である。**`verification/ci-checks` のマニフェスト（`gamestate-manifest.tsv`）を**識別子の照合表として共用する** —— `[WriteSet]` の文字列がマニフェストに無ければビルド失敗 |
| **本契約 §1.2.1 との関係** | **`ILessonLog` の 2 フィールド限定も `[WriteSet]` で表現できる。**「シェルから `WorldState` への書込経路が `AdvanceTick` と `ILessonLog` の 2 本しか存在しないこと」は **CG-1 の一形**（他の経路からの到達を拒否）として実装する |
| **実装コスト** | **アナライザ 1 プロジェクト**（推定 300〜600 行）。**WS-1〜3 は素直な構文解析。CG-1〜4 は呼び出しグラフの構築が要るが、`Carrier.Core` は単一アセンブリ・単一スレッドであり仮想呼び出しも限定的**（`ICommandHandler`・`IPolicy` のみ）であるため、**インタフェース経由の呼び出しは実装型を列挙して展開できる** |
| **M1 での検証可否** | **可。**M1 の CI（`verification/ci-checks`）に **WS-1〜3 と CG-1／CG-2 を組み込む。****CG-3（CHK-16 のデータフロー）は `domains/economy/equipment-generations` と `40-03` の実体が揃う M3 で有効化する**（M1 時点では対象コードが存在しない）。**アナライザ自体は M1 で作る** |

> **未解決として残す量**［正直に開示する］: **仮想呼び出し・デリゲート・リフレクションが増えると呼び出しグラフの
> 健全性（sound over-approximation）が崩れる。****`Carrier.Core` ではリフレクションを禁止 API に加える**
> （`contracts/rounding-determinism`）ことで対処するが、**デリゲートを使う設計が持ち込まれた場合は CG-1〜4 の適用範囲を見直す必要がある。**

### 1.3 コマンド処理

#### 1.3.1 閉集合であること

**`ICommand` の実装は本契約 §1.1.2 の 29 種（C-01〜C-29）に限る。**
**§1.1.4 が列挙する操作（空売り・子会社・非上場社への資本取引・自己株式の再売却・自発的上場廃止ほか）は型を作らない。**
**「画面に出していない」ではなく「型が存在しない」ことで FR-806 等を満たす**（V1・V4・V6 がコード検査で判定できる）。

#### 1.3.2 検証 → 適用 → イベント発行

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
2. **可否判定はコアが行う。**シェルの判定は UI の先読み表示にすぎない（本契約 §1.2）。
   **`ui/warnings-and-badges` I-4「可否判定をコアに委ねる」がこれに対応する。**
3. **拒否は例外にしない。** `Rejection { CommandIndex, ReasonCode, Detail }` を `TickResult` で返す。
   **理由コードは UI が理由をインライン表示するために必要である**（`30` §7.2「実行不能をモーダルで告げない」）。
4. **上限超過時の挙動は機構ごとに異なる。取り違えないこと**:
   - **建玉上限（`domains/capital-market/position-limits-and-pool`）→ 全量拒否**（部分約定を認めると残余数量の二分探索の動機が生じるため）
   - **自己株式取得量上限（`domains/capital-market/capital-actions`）→ 上限まで切り下げて執行**（速度制限であり残余情報がないため）
5. **`C-01 PlaceCapex` の受理判定は、`40-03` **v1.1.1** §4.5b の述語
   `Licensing.CanDeployGeneration(s, company, gen, market)` を必ず呼ぶこと**［拘束的］
   （**v1.1.3 で追加。`40-03` D-4003-15**）。

> **AUC-16／FR-205「落札できなければ次世代設備を敷設できない」の受理経路は T0 にしか無い。**
> **`40-03` は述語を提供するのみで受理経路を持たない**（コマンド受理は本契約 §1.2 により本契約の所管である）。
> **両者が接続されなければ AUC-16 は空文であり、免許は「持っているだけの飾り」になる。**
>
> ```csharp
> Rejection? Validate(in WorldState s, in PlaceCapex c)
> {
>     if (!Licensing.CanDeployGeneration(s, c.Company, c.Gen, c.Market))
>         return new Rejection(ReasonCode.NoLicenseForGeneration, …);   // AUC-16 / FR-205
>     if (c.Amount > CapexCap(s, c.Company)) return new Rejection(ReasonCode.CapexCapExceeded, …);  // capex 上限
>     …
> }
> ```
>
> **述語の内容**（`40-03` §4.5b が正本。本契約は再掲しない）: 免許が **`status == Active`** かつ
> **`gen` 一致**かつ **`deployment_halted` に無い**（制裁ラダー第 4 段・LIC-10）。
> **免許は帯域単位・全国 1 枚であり、マーケットの一致要件は無い**（`60-restructure/24-arbitration.md` 裁定 1）。
> 旧記述にあった「対象マーケットを含む」の条件は**恒真であり、参照先フィールドも `41` に存在しない**ため、
> **`40-03` v1.1.5 §4.5b で削除された。**なお **`c.Market` は上のコード面のとおり引き続き渡す**（述語は読まない）。
> **`deployment_halted` は `41` の `[GameState]` に未登載であり、`41` v1.1.10 の疑義 DM-19 として
> `40-03` へ回付済みである。**述語が実装可能になるのは同疑義の決着後である。

6. **`C-16 SubmitBid` の受理判定は `40-03` **v1.1.6** §3.5 の述語 `CanSubmitBid(s, c, lot, b, P)` を必ず呼び、
   受理された入札の副作用（`41` **#77** `bids[company]` への記録と保証金の拘束記帳）は
   同部品の `AcceptBids` を `Apply` から呼ぶことで行うこと**［拘束的］
   （**v1.1.5 で追加。`60-restructure/26-arbitration-applied.md` §6.1 指摘 F-1・`60-restructure/24-arbitration.md` 裁定 2 ③**）。

> **AUC-7（単位需要 ＝ 1 事業者 1 入札）の受理経路は T0／T1 にしか無い。**
> **`40-03` は述語と副作用ルーチンを提供するのみでコマンド経路を持たない**（規約 5 ＝ `C-01`／`CanDeployGeneration` と同一の分掌）。
> **両者が接続されなければ AUC-7 は空文であり、`47` M-3 の是正は書かれたとおりでは効かない**
> —— **書き手が無い間 `AlreadyBid` は恒に偽**だからである。
>
> ```csharp
> Rejection? Validate(in WorldState s, in SubmitBid c)
> {
>     if (!Auction.CanSubmitBid(s, c.Company, lot, c.Bid, P))
>         return new Rejection(ReasonCode.AlreadyBid /* ほか 5 種 */, …);   // auction-mechanics の 6 条件
>     …
> }
>
> void Apply(ref WorldState s, ref LedgerBuffer buf, in SubmitBid c, ref EventBuffer ev)
>     => Auction.AcceptBids(ref s, c.Company, lot, c.Bid, P, ref buf, ref ev);   // auction-mechanics が正本。本契約は式を再掲しない
> ```
>
> **`lot` の束縛は `40-03` が定める**（`auction-mechanics` の `IsEligible` のプール判定 → `auction-settlement`・`ai-bidding` の束縛注記
> 「プール内のロットは `id` 以外すべて同一」）。**本契約は新たに定めない。**
>
> **【なぜ `Apply`（T1）なのか】** **規約 1 により `Validate` は副作用を持てない。**
> ∴ **受理判定に書き込みを同居させることはできず、書き手は `Apply` にしか置けない。**
> **状態を変更しうる操作が `ICommand` に一本化されている**（本契約 §1.2）以上、
> **プレイヤーの入札という状態変更は T1 のコマンド適用経路以外に存在してはならない。**
> なお **`contracts/tick-order` の T1 行「所有 ＝ 本契約」はコマンド<u>集合</u>の所有**を指す ——
> **`41` §0.2 は「置くのは型・分類・構造・ID 規則であり、値ではない」**と自ら述べており、
> **適用の中身（`Validate`／`Apply` の契約と配線）は本節の所管である。**
>
> **【AI 経路との関係。分岐させない】** **AI キャリアの入札はコマンドではない**
> （本契約 §1.1.2 は**プレイヤー操作コマンド**の目録であり `AiBidPolicy` は含まれない）。
> AI は **T8** で `domains/politics-law/ai-bidding` から**同じ `AcceptBids`** を呼ぶ。
> **呼び出し元は 2 つだが副作用の実体は 1 つ**であり、裁定 2 ③「AI・プレイヤーで分岐させない」を満たす。
> **T1 は T8 より前**（`contracts/tick-order`）であるため、**同一ティックではプレイヤーの入札が先に `#77` へ載り、AI 側の `AlreadyBid` と整合する。**
>
> **【exploit の観点】** 二重入札と保証金の二重ロックは **`FsCode.XFER`（A-01 → A-02 の振替）**であるため、
> `contracts/cash-paths` の現金写像 `Σ_company(#28 cash ＋ #76 bid_bond_locked) ＋ #48 pool` を**動かさない。**
> ∴ **NFR-012 の恒等式は閉じたまま `cash` だけが負に振れ、専用検査（`verification/invariants` CHK-06 ＝ INV-BOND）だけが捕まえうる**
> （**ただし CHK-06 の条件そのものが書き手の存在下では成立しない。`decisions/open-questions` の OQ-C**）。
> **「恒等式が閉じていること」を本欠陥の反証に用いてはならない。**
>
> **【実装可能になる条件。いずれも判断者は部長】** `decisions/open-questions` に登録した開放論点 3 件が決着するまで本経路は実装できない ——
> **OQ-B**（`s.bids` を消去する規定が正本に無い。2 回目以降のオークションで全社が締め出される）／
> **OQ-C**（**CHK-06「段 T8 終端で `bid_bond_locked` 全社 0」が、拘束が phase 18→19 にまたがる以上成立しない。**
> かつ `40-01` §2.1.1【拘束的】「勘定残高が動くのは T15 のみ」により、破れるティックも一意でない）／
> **OQ-D**（フェーズ暦 `18 -> AcceptBids` がフェーズ単位の dispatch であるのに対し `AcceptBids` は 1 入札単位。
> かつ `AiBidPolicy.Submit` の呼び出し元がコーパスに存在しない）。

#### 1.3.3 委任執行器

```csharp
public sealed class DelegationExecutor
{
    // 出力型を許可 6 コマンドの共用体に制限する（`34` §12 C-11）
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

- **写像は本契約 §1.1.6 が正本**（委任 6 項目 → 6 コマンド）。**本節は型制約の形だけを定める。**
- **`C-02 SellEquipment` は含まれない。** DI-02（維持・更新＝委任可）と DI-25（売却・除却＝委任不可）は別項目である。
- **委任が発行したコマンドも行動列に含まれる**（FR-109・FR-824）。**T1 で通常のコマンドと同一経路を通る。**
- **方針パラメータは定数であり状態依存の分岐を持たない**（`domains/game/delegation`。FR-107 の「機械的執行」の実装形）。

#### 1.3.4 イベント発行

```csharp
public abstract record GameEvent;   // UI・チュートリアル・実績が購読する
```

> **実績の解除条件は `IWorldStateView`（非開示除外ビュー）のみを入力に取る**（`contracts/non-disclosure` の第 4 経路）。
> **`GameEvent` に `[NonDisclosure]` の値を載せない。**アーキテクチャテストで検査する。

---

### 1.4 D-42-4 —— DI 粒度とコマンド目録の突合

本契約 §1.1 のコマンド **C-01〜C-29**（うち「仮」6 種）と、`balance/calibration-wave2` の DI 粒度定義 G-1〜G-6・
DI 一覧を突合した。

#### 1.4.1 不一致の一覧（**5 件**）

| # | 不一致 | 深刻度 | 帰属 |
|---|---|---|---|
| **X-1** | **`balance/calibration-wave2` の DI 一覧が DI-01〜DI-08 の 8 件しかない。`30` の DI は **`DI-01`〜`DI-31` の採番・欠番 3 件（10・23・24）を除く 27 項目**である（v1.1.1 で件数訂正）。** `42` v1.0 は創業期（`30` §3）の書き下しからのみ抽出しており、**拡大期・全国期・endless の DI 21 件が欠落**していた | **高** | **`42`**（v1.1 で修復。§1.4.2） |
| **X-2** | **本契約 §1.1.2 の C-25 `ExecuteIpo` の対応 DI が「DI-28 相当」と仮置きされている。**`30` の DI-28 は「RING への商用参入をオークション待ちにするか」であり **IPO ではない** | 低 | **解決済み**（`30` v1.1.4 が **DI-30**〈IPO 実行〉を付番） |
| **X-3** | **本契約 §1.1.2 の C-27 `RespondToUsoDesignation` に DI 番号が無い**（`30` §5 の書き下しにあるが未付番） | 低 | **解決済み**（`30` v1.1.4 が **DI-31**〈USO 応答〉を付番） |
| **X-4** | **本契約 §1.1.2 の C-01 `PlaceCapex` の発注単位が「基数か金額か」未確定**（`42` の設備単価表に依存するとされている） | 中 | **`42`**（v1.1 で回答。§1.4.3） |
| **X-5** | **本契約 §1.1.2 の C-04 `SetAdBudget` の引数が「金額または売上高比率」で二重**（委任 3 は比率・手動は金額） | 低 | **`42`**（v1.1 で回答。§1.4.3） |

**「仮」6 種の解消状況**: C-01 **解消**（§1.4.3）／C-02 **解消**（§1.4.3）／C-04 **解消**（§1.4.3）／
C-07 解消（委任不可であることは確定済みであり粒度に争点なし）／C-23 **解消**（`30` v1.1.4 **§11.2** の型録が確定済み。v1.2 で訂正。`43` n-5）／
C-25 **解消**（`30` v1.1.4 が DI-30 を付番）／C-27 **解消**（同 DI-31）／**C-23 解消**（`30` v1.1.4 **§11.2** の型録が全 family の選択肢を確定済み。本契約 §1.1.2 も「確定」としている。**v1.2 で訂正。`43` n-5**）。
**∴ v1.2 時点で「仮」6 種はすべて解消。未解消 0。**（v1.1.1 の「型録待ち・未解消 1 種」は**参照節番号と状態の 2 点で誤り**であった —— C-23 が必要とするのは選択肢の型録であり、既に存在する）

#### 1.4.2 DI 一覧の修復（X-1）

> **`balance/calibration-wave2` の「DI-01〜DI-08 の計測項目」表は、`30` の<u>全 27 項目</u>（`DI-01`〜`DI-31`・欠番 10／23／24）へ拡張する。**
> **粒度規約 G-1〜G-6 は 29 件すべてにそのまま適用される**（規約自体の変更は不要であった）。
> **各 DI の `target_id`・`params` の具体は本契約 §1.1.2 のコマンド引数から機械的に導出する** ——
> **DI → コマンドの写像は本契約 §1.1.2 が正本であり、`42` はそれを参照する**（二重定義を避けるため）。

```
G-3 の記録内容の確定形（v1.1）:
  (tick, di_id ∈ DI-01..DI-31（欠番 10／23／24 を除く 27 項目）, actor_id, target_id?, command_id ∈ C-01..C-27,
   choice_id, params, cash_before, cash_after)
  ← v1.0 の 8 項目に **command_id** を追加（本契約 §1.1.2 の写像を実行時に記録するため）
```

#### 1.4.3 `42` が回答する 3 件（X-4・X-5・C-02）

| コマンド | 確定 |
|---|---|
| **C-01 `PlaceCapex`** | **引数は「金額（CU）」とする。** `domains/economy/subscriber-market` の設備発注上限が**前 4 ティック営業 CF 合計 × 2.0 という金額**で与えられており、基数で受けると上限判定に単価表の逆算が必要になる。**セル基数は金額と `C_new(G)` から導出する（表示のみ）** |
| **C-02 `SellEquipment`** | **引数は「簿価（CU）」とする。** `contracts/blackout-window` の `X_eq = 10%` が**保有設備簿価に対する比**で定義されているため、簿価で受けると判定が 1 段で済む |
| **C-04 `SetAdBudget`** | **引数は「売上高比率（ベーシスポイント）」に統一する。** 委任 3（`verification/reference-policy` R5「広告費 ＝ 収入の 4.0% 固定」）が比率で定義されており、手動側を金額にすると委任 ON/OFF で単位が変わる。**金額は UI 側で比率から換算して表示する**（`35`） |

---

<!-- b1b3-追補 -->

### 1.5 コマンドが参照する価格（`40-01` §2.2）

**計画 2.12.3 の割当表が本契約に割り当てた節である。**`contracts/tick-order` §1.5 は本節の**結論だけ**を引用しており、導出・ポテンシャル形・正本の所在は本節にしかない。

> **【追補移送】移送元 `40-01` §2.2 L206–219（**14 行**・現物実測）。逐語。要約 `c` ＝ 0。**〔B-1 の解消。`47-coverage-holes-fix.md`〕


> **T1 のコマンド適用は、`P̂_{t−1}`（前ティック末の参照価格）＋ 当ティック内の累積インパクトで約定する。**

**導出**: FR-823 は「**発注前に正確な約定見積り（数量・平均単価・総額・インパクト）を表示し、実際の約定結果が見積りと一致すること**」を
要求する（差分ゼロが受入基準）。**見積りは「決める」段でプレイヤーに提示される** —— その時点で観測可能な参照価格は
`P̂_{t−1}` しかない。**T16 で更新される `P̂_t` を約定に用いると、見積りと結果が原理的に一致しない。**
∴ **約定価格の基準は `P̂_{t−1}` でなければならない。**

- 同一ティック内の複数注文は、`domains/capital-market/market-impact` §4.2 の**大域累積 `A` のポテンシャル形** `Φ_t(A)` により経路独立に評価する
  （分割しても総額が変わらない。`contracts/rounding-determinism` §5.5 制約 3）。
- **`domains/capital-market/trading-restrictions` **v1.1.6** §8.1 が「約定は `P̂_{t−1}` を基準とする」［確定］と明文化した**（旧疑義 SC-2）。
  **`40-01` v1.0 の導出がそのまま正本へ昇格したものであり、`40-01` v1.1 は当該規定に従う。**


---

### 1.6 `40-03` が発行する非現金事象 —— M&A・是正措置の接触面（`40-03` §8.1b）

**計画 2.12.3 の割当表が本契約に割り当てた節であり、計画 L1244 が「意図的な除外に分類してはならない」と名指ししている。**事象識別子 → 発行点 → 受け手 → 正本条文 ID の写像＝本契約が所有する事象目録そのもの。

> **【追補移送】移送元 `40-03` §8.1b L1090–1112（**23 行**・現物実測）。逐語。要約 `c` ＝ 0。**〔B-1 の解消。`47-coverage-holes-fix.md`〕


> **経緯**: v1.0.2 の `40-03` §8.1 は非現金事象を受け手つきで列挙していたが、**v1.1 が `40-03` §8.1 を「現金を伴う事象の
> 勘定科目写像」へ絞った際、非現金事象の一覧ごと `40-03` から消えた**（`47` N-m6）。
> **勘定科目を持たない事象も接触面である。**∴ **発行点を明示して復元する。**
> **本節は発行点を示すのみで、勘定科目・金額・新しい事象名を定めない**（決められない 2 件は下記）。

| 発行する事象 | 発行点 | 受け手 | 正本 |
|---|---|---|---|
| `LicenseTransferred` | **`40-03` §4.4（L473）** | `40-02`（M&A 側。`40-02` §0.2） | **LIC-14**・`40-03` §8.3（簿価は `42` §8.1.1 **LIC-BS**） |
| `RemedyAssetsFrozen` | **`40-03` §5.3（L668）** | 同上 | **AT-9c** |
| `RemedyTranche` | **`40-03` §5.3（L669）** | 同上 | **AT-9b**（4 ティック分割）・AT-11〜13 |
| `MergerFiled` | **`40-03` §5.5（L704）** | 同上 | **AT-6b** |

> **【`40-03` では決められない 2 件。`60-restructure/22-findings-closure-log.md` の OQ-1 として登録済み】**
> ①**M&A の審査結果に相当する事象を `40-03` は発行していない。**`40-03` §5.5 `Resolve` は
> `outcome ∈ {Approved, ConditionalApproval, Denied}` を**計算するだけで発行点を持たない**（L699–705 を実読）。
> **∴ 審査結果が `40-02` へ届く経路が `40-03` に無い。**`47` N-m6 が挙げる `MergerResolved` は
> **`40-03` にも `33` にも存在しない名**であるため、**事象名と搭載情報は `40-02` との合意事項として起票する**
> （`40-03` が単独で命名すれば、存在しない識別子を正本に持ち込むことになる）。
> ②**`33` **AT-11〜13** の譲渡対価の所在**（`RemedyTranche` で動く金額の借方・貸方）が未定である。
> **`40-03` が勘定科目を選べば `balance/chart-of-accounts` の正本を侵す。**∴ 決めない。**判断者は部長。**


---

### 1.7 DI 粒度の固定（`42` §3.4）

**計画 2.7 の `balance/calibration-wave2` の移送元欄が「DI 粒度は CT-03 へ」と明記した節である。**本契約 §1.4 はこの規約を**参照**しているだけで、規約本体は本節にある。

> **【追補移送】移送元 `42` §3.4 L816–863（**48 行**・現物実測）。逐語。要約 `c` ＝ 0。**〔B-1 の解消。`47-coverage-holes-fix.md`〕


`30` の意思決定項目 **DI-01〜DI-08** の自動計測が依存する粒度を確定する。
**`41` が型定義を並行作成中であり、完成後に部長が突合する。**

**粒度規約**［`42`］:

| 規約 | 内容 |
|---|---|
| **G-1（記録単位）** | **1 レコード ＝ 1 (ティック, DI-ID, 主体) の組**。同一ティックに同一 DI が複数回発生する場合（例: マーケット別の capex）は **対象 ID（マーケット ID・セグメント ID・発行体 ID）を第 4 キーに加える** |
| **G-2（記録時点）** | **プレイヤーが確定操作を行ったティックの末尾**（`ui/data-reachability` §2.1-2 の「確定」イベント）。UI の途中入力は記録しない（`[UiTransient]`） |
| **G-3（記録内容）** | `(tick, di_id, actor_id, target_id?, choice_id, params: 整数配列, cash_before, cash_after)` の 8 項目。**`params` は整数 CU または整数ベーシスポイントのみ**（浮動小数を持たない。NFR-010） |
| **G-4（非選択の記録）** | **「決めなかった」ことも 1 レコードとして記録する**（`choice_id = NONE`）。FR-104 の「4 局面それぞれに固有の意思決定項目が 3 件以上」の検証は、**提示された選択肢の数**を数えるため、提示のみで選択されなかった DI も母数に入る |
| **G-5（集計の単位）** | V7 の集計は **(シード, DI-ID) 単位**。キャンペーン内での時系列は保持するが、**シードを跨ぐ平均は取らない**（分布として扱う。`31` §12.2） |
| **G-6（保持）** | **全期間保持**（`contracts/ui-readable-state` §9.1b の「全期間保持 2 例外」に DI ログを加える）。20 ティックのリングバッファでは FR-107 の 30 本比較が成立しないため |

**DI の計測項目**（**v1.1 で拡張・v1.1.1 で件数を訂正。`42` §9.2**）:

> **`30` の DI 体系は `DI-01`〜`DI-31` の採番で、欠番 3 件（DI-10・DI-23・DI-24）を除く<u>27 項目</u>である**
> （**v1.1.1 で訂正。`30` v1.1.4 からの回付** —— v1.1 の「DI-01〜DI-29 の 29 件」は
> **採番の最大値を件数と取り違えた誤り**であり、かつ **`DI-29` は存在しない**）。
> v1.0 の下表は創業期（`domains/game/experience-and-arc` §3）の書き下しからのみ抽出した 8 件であり、
> **拡大期・全国期・endless の 19 項目が欠落していた**（`42` §9.1 X-1）。
> **粒度規約 G-1〜G-6 は 27 項目すべてにそのまま適用される**（規約自体の変更は不要であった）。
>
> **v1.1.1 で新たに付番された 2 項目**（`30` v1.1.4。`42` §9.1 X-2・X-3 の回付に応じたもの）:
>
> | DI | 内容 | 対応コマンド | `target_id` | `params` の中身 |
> |---|---|---|---|---|
> | **DI-30** | **IPO の実行**（公開株数の決定。IPO-1／IPO-2／IPO-3 の同時充足） | **C-25 `ExecuteIpo`** | — | `n_IPO`・`p*`・`P_IPO`・`φ_0`・`Pool^K` |
> | **DI-31** | **USO 新規指定への応答**（指定マーケットのカバレッジを 60% へ引き上げるか） | **C-27 `RespondToUsoDesignation`** | マーケット ID | 発注額・現 `cov`・義務水準 60%・残ティック数 |
> **各 DI の `target_id`・`params` は **本契約 §1.1.2** のコマンド引数から機械的に導出する**
> （**DI → コマンドの写像は **本契約 §1.1.2** が正本**であり、`42` は二重定義しない）。
> 下表は**創業期の 8 件の例示**として残す。

| DI | 内容 | `target_id` | `params` の中身 |
|---|---|---|---|
| DI-01 | 初回・追加 capex の配分（面 vs 都市部） | マーケット ID | 発注額・目標 `cov` |
| DI-02 | 世代移行の実行タイミング | 世代番号 | 発注額・目標 `genmix` |
| DI-03 | セグメント別の初期料金 | セグメント ID | 提示料金・`φ_price` 上限との比 |
| DI-04 | 広告費水準 | — | 広告費・対売上比 |
| DI-05 | 賃金指数 `r` の設定 | — | `r`・`turnover`・`p_strike` |
| DI-06 | 配当の実施可否と水準 | — | 配当額・配当性向 |
| DI-07 | オークション入札上限 `B̄` の決定 | ロット ID | `B̄`・`B̄*`・`γ_bond × B̄` |
| DI-08 | 資金調達手段の選択（自己資本 / 借入 / 増資） | — | 調達額・調達後の自己資本比率・`r_b` |

---


---


## 2. 当事者ごとの義務

| 当事者 | 義務 | 未達時の帰結 |
|---|---|---|
| `ui/*`（生成側） | §1.1.2 の 28 コマンド以外の経路で `[GameState]` を書かない。**唯一の例外は §1.2.1 の `ILessonLog`** | `INV-C-1` が破れ、FR-108・FR-806 の「API 経路が存在しないこと」がコード検査で示せなくなる |
| `domains/game/delegation`（生成側・**C-11 の型制約**） | 執行器の出力型を §1.1.6 の 6 コマンドの共用体に制限する | 禁止リスト（Q-13）への到達を型で塞げず、FR-108 の検査を通過してしまう |
| `domains/*`（消費側） | 各コマンドの `[WriteSet]` を宣言し、`contracts/state-ownership` の所有表と一致させる | `INV-C-2`（WS-1〜3・CG-1〜4）が落ちる |
| `balance/calibration-wave2`（消費側） | DI 一覧を §1.1.2 の写像から導出し、**二重定義しない** | §1.4.1 の不一致 5 件が再発する |
| `verification/*`（消費側） | 参照プレイ方針・レッドチームのスクリプトも §1.1.2 のコマンドのみを発行する | 決定性（FR-821）の「行動列」がコマンド列と一致しなくなる |

## 3. この契約が守られていることの検査

- **`INV-C-1`** コマンドは閉集合であり、目録外の経路で GameState が変わらない（§1.2「一本化」・唯一の例外は提示記録 `ILessonLog` ＝ §1.2.1）。
- **`INV-C-2`** 全コマンドが書き込み集合を宣言し、呼び出しグラフ検査を通る（§1.2.2 の `CHK-` 系・`WS-1`〜`WS-3`・`CG-1`〜`CG-4`）。
- **`INV-C-3`** DI ↔ コマンドが全単射に近い写像であり、§1.4.1 の不一致 5 件が消えている。
- 機械検査の登録先: `verification/ci-checks`（Roslyn アナライザ・`gamestate-manifest.tsv` 突合）。

## 4. 由来

**なぜ契約に昇格させたか**: コマンド目録が 2 箇所で管理され、突合で**不一致 5 件**が記録されていたため（計画 §2.3 CT-03・原則 3・原則 4(a)(c)）。

| 本契約の節 | 移送元（旧座標） | 実測行数 |
|---|---|---|
| §1.1（§1.1.1〜§1.1.6） | 旧 `41` §7 L971–1092 | 122 |
| §1.2（§1.2.1・§1.2.2） | 旧 `34` §4.2 L379–497 | 119 |
| §1.3（§1.3.1〜§1.3.4） | 旧 `40-01` §5 L564–707 | **144**（計画の注記は 89） |
| §1.4（§1.4.1〜§1.4.3） | 旧 `42` §9 L1825–1868 | 44 |
| **合計** | | **429** |
| §1.5 〔**【追補移送・B-1】**〕 | 旧 `40-01` §2.2 L206–219 | 14 |
| §1.6 〔**【追補移送・B-1】**〕 | 旧 `40-03` §8.1b L1090–1112 | 23 |
| §1.7 〔**【追補移送・B-1】**〕 | 旧 `42` §3.4 L816–863 | 48 |

**旧参照 → 新参照の対照表**（本文中で書き換えた参照の全件）:

| 旧参照 | **現在の表記**（D2-13 適用後） | **段 7 の最終形**（部品パス） |
|---|---|---|
| `20`（NFR・FR） | `20` | `requirements/functional`・`requirements/non-functional` |
| `30`（DI 目録・書き下し）・`30` §3・§5 | `30` | `domains/game/experience-and-arc` |
| `30` §6.2・§6.3 | `verification/proofs` | `verification/proofs` |
| `30` §7.2 | `30` §7.2 | `ui/data-reachability` |
| `30` §8.2・§8.5 | `domains/game/delegation` | `domains/game/delegation` |
| `30` §11.2 | `domains/game/minor-events` | `domains/game/minor-events` |
| `30` §19 | `process/handover-ledger` | `process/handover-ledger` |
| `30` §2.1 | `contracts/tick-order` | `contracts/tick-order` |
| `30` §2.2 G1 | `domains/game/tick-operation-model` | `domains/game/tick-operation-model` |
| `31` §2.1 | `contracts/rounding-determinism` | `contracts/rounding-determinism` |
| `31` §4.8-1 | `domains/economy/subscriber-market` | `domains/economy/subscriber-market` |
| `31` §10 R5 | `verification/reference-policy` | `verification/reference-policy` |
| `31` §13.5-3・§14 C-15 | `31` §13.5 | `contracts/cross-domain-invariants` |
| `32` §5.1 | `domains/capital-market/position-limits-and-pool` | `domains/capital-market/position-limits-and-pool` |
| `32` §9.4 | `domains/capital-market/capital-actions` | `domains/capital-market/capital-actions` |
| `32` §8.4（`X_eq`） | `contracts/blackout-window` | `contracts/blackout-window` |
| `32` §11.3.1 | `domains/capital-market/ipo` | `domains/capital-market/ipo` |
| `34` §4.2 | 本契約 §1.2 | 本契約 §1.2 |
| `34` §4.5・§7.6 | `contracts/non-disclosure` | `contracts/non-disclosure` |
| `34` §5.6（禁止 API）・§7.1（ゴールデントレース） | `contracts/rounding-determinism` | `contracts/rounding-determinism` |
| `34` §6.3（セーブ・checksum） | `data/serialization` | `data/serialization` |
| `34` §12 C-11（接触面） | 本契約 §2（接触面は契約の当事者表へ集約・計画 §4.2） | 本契約 §2（接触面は契約の当事者表へ集約・計画 §4.2） |
| `35` §2.1-2 | `ui/data-reachability` | `ui/data-reachability` |
| `35` §4.5 I-4 | `ui/warnings-and-badges` | `ui/warnings-and-badges` |
| `35` §7.2 T-6 | `ui/tutorial-ui` | `ui/tutorial-ui` |
| `40-01` §3.3.1 | `domains/economy/equipment-generations` | `domains/economy/equipment-generations` |
| `40-01` §4.5（現金写像） | `contracts/cash-paths` | `contracts/cash-paths` |
| `40-01` §8（フィールド ID マニフェスト） | `verification/ci-checks` | `verification/ci-checks` |
| `40-01` §2.1.1（勘定残高が動くのは T15 のみ） | `contracts/statement-close` | `contracts/statement-close` |
| `40-03` §3.4・§3.5 | `domains/politics-law/auction-mechanics` | `domains/politics-law/auction-mechanics` |
| `40-03` §3.6 | `domains/politics-law/auction-settlement` | `domains/politics-law/auction-settlement` |
| `40-03` §3.8 | `domains/politics-law/ai-bidding` | `domains/politics-law/ai-bidding` |
| `40-03` §4.5b | `domains/politics-law/licensing` | `domains/politics-law/licensing` |
| `40-03` §4.6（CHK-A/B/C・CHK-16/17） | `verification/ci-checks` | `verification/ci-checks` |
| `40-03` §9（CHK-06 ＝ INV-BOND） | `verification/invariants` | `verification/invariants` |
| `40-03` §3.5 の開放論点 OQ-B・OQ-C・OQ-D／疑義 DM-19 | `decisions/open-questions` | `decisions/open-questions` |
| `40-04` UB-4／`43` n-5／`45`・`46`・`47` M-3・C-1／`42` v1.2 裁定 C-1／D-4003-12・D-4003-15 | `40-04` | `history/review-findings-tracking` |
| `41` §0.2・§1 | `data/types-ids` | `data/types-ids` |
| `41` §3・#77・#81・#83 | `data/gamestate-catalog` | `data/gamestate-catalog` |
| `41` §7・§7.2・§7.6 | 本契約 §1.1・§1.1.2・§1.1.6 | 本契約 §1.1・§1.1.2・§1.1.6 |
| `41` I-7 系・§8.1 | `41` | `verification/invariants` |
| `42` §3.4・§9 の帰属「本書」 | `balance/calibration-wave2` | `balance/calibration-wave2` |
| `42` §9.1・§9.2・§9.3 | 本契約 §1.4.1・§1.4.2・§1.4.3 | 本契約 §1.4.1・§1.4.2・§1.4.3 |
| `60-restructure/24-arbitration.md`・`26`（適用） | `60-restructure/24-arbitration.md`・`60-restructure/26-arbitration-applied.md` | `60-restructure/24-arbitration.md`・`60-restructure/26-arbitration-applied.md` |
