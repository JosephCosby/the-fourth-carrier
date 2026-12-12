# 契約: 暦とフェーズ位相の骨格

| 項目 | 値 |
|---|---|
| 契約 ID | `contracts/calendar-and-phases` |
| 版 | 1.1（2026-08-27: §1.3 シード行の制約 C-GEN 帯域下限を 11→10 へ拡張。ユーザー裁定④・`31` v1.4.6・`contracts/blackout-window` v1.1 と同期。§1.2・§1.3 の「オークション準備ウィンドウ [11,18]」・§1.3 の自由区間 `[11,17]` は別概念であり無改訂） |
| 当事者（生成側） | `domains/politics-law/political-calendar`（本ドメインが発生させる事象の宣言） |
| 当事者（消費側） | `domains/politics-law/*` 全 11・`domains/game/tick-operation-model`・`contracts/blackout-window`・`ui/calendar-and-countdown` |
| 依拠する部品 | `contracts/tick-order` |
| 参照する識別子 | 周期・位相のパラメータ**名**（**値は `balance/parameter-registry` が持ち、本契約は名前しか持たない**） |
| 変更手続き | **全当事者の合意 ＋ `decisions/decision-ledger` への記録 ＋ 影響部品の版数更新** |
| 最終照合 | 2026-08-18（移送元 3 節を §4 に全件明記。相手部品は段 1a 時点で未作成のため部品との照合は未実施） |

## 1. 契約の内容

### 1.1 時間の骨格

［要件］1 ティック ＝ 1 四半期、4 ティック ＝ 1 年（FR-101）。キャンペーン長 100〜200 ティック（Q-4）。

以下の周期・位相の t は世界 Tick。始まりの会社（`core/established-start.md`）は世界 Tick 0 で作られ、Unity 側の `GameRun.WarmupTicks`（4）だけ命令なしで進めた世界 Tick 4 から遊び手に渡る。

| 周期 | 長さ | 出所 |
|---|---|---|
| **オークション周期 A** | **20 ティック（5 年）** ［本契約］ | §1.2 の政治カレンダーの基本周期。通常オークションは平均 24 ティックに 1 回（AUC-1） |
| **議会任期 E** | **10 ティック（2.5 年）** ［本契約］ | `domains/politics-law/elections-and-opinion`。FR-501 の受入基準（選挙 10 回の観測）を 100 ティックの単一キャンペーンで満たすため |
| **免許有効期間 T_lic** | **40 ティック（10 年）** ［本契約］ | `domains/politics-law/licensing` |
| **重要規制裁定スロット** | **周期あたり最大 2 回**（発生は条件付き） ［本契約］ | `domains/politics-law/regulation` |
| **独禁審査期間 T_review** | **4 ティック（1 年）** ［本契約］ | `contracts/antitrust-review`。申請ティックはプレイヤーが選ぶ |

---

### 1.2 政治・規制カレンダー（`33` が確定する事象の周期）

**20 ティックのオークション周期を基本単位とし、位相（phase ＝ t mod 20）で全事象を配置する。**

| phase | 事象 | 種別 | 周期 | (D-2) 対象 |
|---|---|---|---|---|
| **0** | **重要規制裁定スロット①** | 条件付き発生（REG-13） | 20 ティック | **事象①** |
| **4** | **重要規制裁定スロット②** | 条件付き発生（REG-13） | 20 ティック | **事象①** |
| **6** | **臨時オークション（返還免許 3 枚滞留時）** | 条件付き発生（AUC-17c） | 20 ティック | **事象③** |
| **9** | **選挙結果（奇数回）** | 必ず発生 | 20 ティック | **事象④** |
| **11〜18** | **オークション準備ウィンドウ（8 四半期）** | — | 20 ティック | — |
| **15** | オークション登録締切・適格入札者名簿の公開 | 通常オークションを開く周期だけ（AUC-1） | 20 ティック | 対象外 |
| **18** | 入札受付 | 通常オークションを開く周期だけ（AUC-1） | 20 ティック | 対象外 |
| **19** | **オークション結果確定 ＋ 選挙結果（偶数回）** | オークションは開く周期だけ（AUC-1）。選挙は必ず発生 | 20 ティック | **事象③・④** |
| （任意） | **独禁審査の結果確定** | **プレイヤーの申請ティック + 4** | 不定期 | **事象②** |

**`33` が生成しない事象**: **事象⑤（技術世代交代の告知）**は `31`（FR-206・FR-208）が生成する。

### 1.3 時間の骨格（§1.2 のカレンダーの再掲・変更なし）

| phase | 事象 | (D-2) 対象 | 局面 |
|---|---|---|---|
| 0 | 重要規制裁定スロット①（条件付き・REG-13） | ① | P-REV |
| 4 | 重要規制裁定スロット②（条件付き） | ① | P-REV |
| 6 | 臨時オークション（返還免許 3 枚滞留時・条件付き） | ③ | — |
| 9 | 選挙結果（奇数回・必発）。**ただし第 1 周期（t=9）のみ開かれない**（`33` **PL-1a**。初回選挙は t=19） | ④ | P-ELE（第 1 周期は P-VAL） |
| 11〜18 | **オークション準備ウィンドウ（8 四半期）** | — | P-AUC |
| 15 | 登録締切・適格入札者名簿公開 | 対象外 | P-AUC |
| 18 | 入札受付（1 回のみ・変更不可） | 対象外 | P-AUC |
| 19 | オークション結果確定 ＋ 選挙結果（偶数回） | ③④ | P-AUC・P-ELE |
| 任意 | 独禁審査の結果確定（申請 +`T_review`） | ② | P-REV |
| シード | 技術世代交代の告知（`phase ∉ [10,18]`・制約 C-GEN。v1.1 で下限 11→10 へ拡張。`contracts/blackout-window` v1.1 と同期） | ⑤ | P-GEN |

**初期レジーム**［`33` **PL-1a**］: **IND（産業政策政権）を基準レジームとし、キャンペーン開始時の政権とする。
初期レジームは難易度に依存しない**（Q-9 の変更 4 項目を増やさないため。FR-110）。
**初回選挙は t = 19 であり、初期レジームは 19 ティック（約 4.75 年）継続する。** t = 20 以降は 10 ティック周期が一様に適用される。

**確定パラメータ**（**書き下しで実際に使う値のみを挙げる。出所を明記する** —— m-6 対応）:

| 記号／項目 | 値 | 出所 |
|---|---|---|
| `W`（規制期間）／`K`（基準価格の平均期間）／`L_bo`（ブラックアウト長）／`D_auth`（決議リードタイム）／`N`（自由区間の下限） | 3／4／3／2／6 | `balance/arguments-capital-market` |
| 自由区間 | `[11, 17]`（長さ 7・余裕 1 ティック） | `contracts/blackout-window` |
| **`g_max`（発行承認枠・1 決議あたり）** | **発行済株式数の 7%**（有効 4 ティック・都度の発行承認）**［v1.1 で 15% から訂正］** | **`domains/capital-market/capital-actions`・`balance/parameter-registry`** |
| **期間あたり自己株式取得量上限** | **4 ティックあたり発行済株式数の 2%**［v1.1 で 4% から訂正］ | **`domains/capital-market/capital-actions`・`balance/parameter-registry`** |
| 建玉上限 `X`／発行体別上限／最低流通株式比率 | 3%／25%／25% | `balance/arguments-capital-market` |
| `σ_ε`（株価の乱数の 1 期の幅）／`c_rt`（往復取引コスト） | 9.7%／ティック・2.40% | `balance/arguments-capital-market` |
| `X_eq`（設備の大量売却閾値） | 10% | `contracts/blackout-window` |
| **`γ_bond`（入札保証金率）** | **15%・現金からのみ拘束・融資枠の実行禁止** | **`33` AUC-8b** |
| `T_review`（独禁審査期間）／審査申請手数料／同一エポック内の申請対象 | 4 ティック／想定買収対価の 0.5%（S7）／**1 社** | `33` AT-6・**AT-6b・AT-17b** |

> **`balance/arguments-capital-market` の表を単独の出所にしない**（`30` v1.0 は §6.5 のみを引き、`balance/arguments-capital-market` と `domains/capital-market/capital-actions` の
> 不整合をそのまま取り込んだ。`39` B-2・`decisions/open-questions` D-32-1）。**上表は規範の所在（`capital-actions` 等）を各行に明記する。**

> **UI に phase の概念を見せない**［`domains/politics-law/political-calendar`］。カウントダウンと資本政策カレンダー帯（SC-26）で提示する。
> `30` の書き下しは設計者向けに phase 番号を用いる。

---

## 2. 当事者ごとの義務

| 当事者 | 義務 | 未達時の帰結 |
|---|---|---|
| `domains/politics-law/political-calendar`（生成側） | **暦・位相の骨格を自部品に持たない。**本契約を参照し、「本ドメインが発生させる事象」の宣言のみを持つ | 暦が 2 箇所で管理され、`domains/game/*` 側との衝突が再発する |
| `domains/politics-law/*` 全 11（消費側） | 事象の位相を本契約の phase 番号で宣言する | 位相のずれが `contracts/blackout-window` のフリー区間保証（FR-847・FR-848）へ波及する |
| `contracts/blackout-window`（消費側） | ブラックアウト集合を本契約の暦から決定的に算出する（T14） | `INV-B-1`（20 ティック窓にフリー区間が最低 1 つ）が保証できない |
| `ui/calendar-and-countdown`（消費側） | **プレイヤーに phase の概念を見せない。**カウントダウンと資本政策カレンダー帯で提示する | `CAL-3` 違反 |
| `balance/parameter-registry`（消費側） | 周期・位相の**値**を所有し、本契約は名前のみを持つ | 原則 2（式と値の分離）が破れる |

## 3. この契約が守られていることの検査

- **`CAL-1`** 暦は決定的（同一ティック番号から同一位相）。
- **`CAL-2`** 周期の値は `balance/parameter-registry` が持ち、本契約は名前のみ。
- **`CAL-3`** **プレイヤーに phase の概念を見せない**（UI 側の受入は `ui/calendar-and-countdown`）。
- 機械検査の登録先: `verification/ci-checks`。

## 4. 由来

**なぜ契約に昇格させたか**: 暦を 2 つの設計書が別々に持って衝突しており、かつ `contracts/blackout-window`（L0）が L2 の
`political-calendar` に依存する層違反になっていたため（計画 §2.1(A) PR-01-3・原則 3）。

| 本契約の節 | 移送元（旧座標） | 実測行数 |
|---|---|---|
| §1.1 | 旧 `33` §1.2 L217–230 | 14 |
| §1.2 | 旧 `33` §10.1 L2629–2646 | 18 |
| §1.3 | 旧 `30` §2.3 L225–265 | 41 |
| **合計** | | **73** |

**旧参照 → 新参照の対照表**（本文中で書き換えた参照の全件）:

| 旧参照 | **現在の表記**（D2-13 適用後） | **段 7 の最終形**（部品パス） |
|---|---|---|
| `33` §10.1 | 本契約 §1.2 | 本契約 §1.2 |
| `33` §3.2（PL-1・PL-1a） | `domains/politics-law/elections-and-opinion` | `domains/politics-law/elections-and-opinion` |
| `33` §4.2 | `domains/politics-law/regulation` | `domains/politics-law/regulation` |
| `33` §6.2 | `contracts/antitrust-review` | `contracts/antitrust-review` |
| `33` §7.1 | `domains/politics-law/licensing` | `domains/politics-law/licensing` |
| `33` §10.5 | `domains/politics-law/political-calendar` | `domains/politics-law/political-calendar` |
| `33` AUC-8b | `33` | `domains/politics-law/auction-mechanics` |
| `33` AT-6・AT-6b・AT-17b | `33` | `contracts/antitrust-review` |
| `31`（FR-206・FR-208） | `31` | `domains/economy/equipment-generations` |
| `32` §6.5・§8.5.3 | `balance/arguments-capital-market` | `balance/arguments-capital-market` |
| `32` §9.3・§9.4 | `domains/capital-market/capital-actions` | `domains/capital-market/capital-actions` |
| `32` §17 | `balance/parameter-registry` | `balance/parameter-registry` |
| `32` §8.4・§8.5.3（自由区間） | `contracts/blackout-window` | `contracts/blackout-window` |
| `32` §18 D-32-1 | `decisions/open-questions` | `decisions/open-questions` |
| `39` B-2 | `39` | `history/review-findings-tracking` |
| `30` §3〜§5（書き下し） | `domains/game/*` | `domains/game/*` |
