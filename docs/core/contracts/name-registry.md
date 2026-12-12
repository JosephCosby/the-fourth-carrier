# 契約: 識別子の名前解決（綴りと所有部品のみ）

| 項目 | 値 |
|---|---|
| 契約 ID | `contracts/name-registry` |
| 層 | **L0**（内容参照は L0 のみ。本契約は内容参照を 1 件も持たない） |
| 状態 | canonical |
| 版 | 1.0 |
| 当事者（生成側） | `data/gamestate-catalog`（フィールド ID）・`contracts/commands-events`（コマンド ID）・`balance/chart-of-accounts`（勘定科目 ID）・`ui/screens-decision`／`ui/screens-info-and-system`（画面 ID） |
| 当事者（消費側） | **全部品**（名前解決の唯一の解決先） |
| **依拠する部品** | **なし**（最下層） |
| **参照する識別子** | **なし。本契約が解決先そのものである** |
| 変更手続き | **全当事者の合意 ＋ `decisions/decision-ledger` への記録 ＋ 影響部品の版数更新** |
| 最終照合 | 2026-08-18。照合した移送元と版数は §4 に全件（相手**部品**は段 1a 時点で未作成のため、移送元文書の版数で代替する） |

## 1. 契約の内容

### 1.1 本契約が持つもの・持たないもの

| 区分 | 内容 |
|---|---|
| **持つ** | 識別子の**綴り**と、その識別子を**所有する部品**（＝ ID → 所有部品 の写像）。欠番・撤回済み ID の別。衝突する接頭辞の修飾形 |
| **持たない** | **型・意味・値・定義・単位・恒等式・faucet/sink 区分・画面の内容。**これらは所有部品が持つ |

**名前解決は層規則の対象外である**（原則 1(A)）。上位層が所有する識別子でも、**綴りを引くだけ**であれば
本契約を経由して下位層から参照してよい。**定義や値を読んだ時点でそれは内容参照であり、層規則に服する。**

### 1.2 名前空間と所有部品

| 名前空間 | 書式 | 件数 | 所有部品 | 由来 |
|---|---|---|---|---|
| `[GameState]` フィールド ID | `#<n>` ＋ 綴り | **99**（採番 `#1`–`#100`・`#89` は欠番） | `data/gamestate-catalog` | `41` §3 の 11 表 |
| コマンド ID | `C-<dd>`（ゼロ埋め 2 桁） | **28** | `contracts/commands-events` | `41` §7.2 |
| 勘定科目 ID | `A-`／`L-`／`E-`／`P-` ＋ ゼロ埋め 2 桁 | **43** | `balance/chart-of-accounts` | `42` §7.2–7.5 |
| 画面 ID | `SC-<dd>`（ゼロ埋め 2 桁） | **26** ＋ 常駐レイヤー 1 | `ui/screens-decision`（6）／`ui/screens-info-and-system`（20 ＋ 常駐） | `35` §8 |
| パラメータ名 | —— | **未登録** | `balance/parameter-registry` | **移送元が段 1a に存在しない。§5 の判断事項 (4)** |

### 1.3 `[GameState]` フィールド ID —— 所有部品 `data/gamestate-catalog`

| # | 綴り | # | 綴り | # | 綴り |
|---|---|---|---|---|---|
| 1 | `master_seed` | 2 | `tick` | 3 | `phase` |
| 4 | `difficulty` | 5 | `next_entity_id` | 6 | `integrity_compromised` |
| 7 | `campaign_achieved_tick` | 8 | `c` | 9 | `pi` |
| 10 | `z` | 11 | `c_prev` | 12 | `N[market, segment]` |
| 13 | `n[company, market, segment]` | 14 | `p[company, market, segment]` | 15 | `churn_acc[company, market, segment]` |
| 16 | `ad_budget[company]` | 17 | `equip[company, market, gen]` | 18 | `equip_cost[company, market, gen]` |
| 19 | `equip_age[company, market, gen]` | 20 | `cov[company, market]` | 21 | `cap[company, market]` |
| 22 | `current_gen` | 23 | `gen_ann_tick[gen]` | 24 | `gen_sw_tick[gen]` |
| 25 | `gen_perf[gen]` | 26 | `gen_capex[gen]` | 27 | `accounts[company, account]` |
| 28 | `cash[company]` | 29 | `fs_ledger_tick` | 30 | `pl_acc[company]` |
| 31 | `cf_acc[company]` | 32 | `retained[company]` | 33 | `equity_paid[company]` |
| 34 | `debt[company]` | 35 | `debt_schedule[company]` | 36 | `undrawn[company]` |
| 37 | `rating[company]` | 38 | `ebit_ma4[company]` | 39 | `dividend_streak[company]` |
| 40 | `payout_ratio[company]` | 41 | `bonds[company]` | 42 | `S[company]` |
| 43 | `F_s[company]` | 44 | `hold[company]` | 45 | `A[company]` |
| 46 | `P_hat[company]` | 47 | `price_hist[company]` | 48 | `pool` |
| 49 | `trade_log` | 50 | `auth_remaining` | 51 | `auth_expiry` |
| 52 | `auth_pending_tick` | 53 | `buyback_recent` | 54 | `pending_disposal` |
| 55 | `disposal_deadline` | 56 | `listed_since` | 57 | `regime` |
| 58 | `regime_transition_progress` | 59 | `opinion[4]` | 60 | `scandal` |
| 61 | `election_index` | 62 | `auction_index` | 63 | `ruling_index` |
| 64 | `ruling_active` | 65 | `merger_index` | 66 | `merger_pending` |
| 67 | `lobby_index` | 68 | `lobby_campaigns[]` | 69 | `licenses[]` |
| 70 | `setaside_trigger_active` | 71 | `entrants_used` | 72 | `wage_index` |
| 73 | `compliance_flag_until` | 74 | `blackout_set` | 75 | `active_lots[]` |
| 76 | `bid_bond_locked[company]` | 77 | `bids[company]` | 78 | `bid_cap[company]` |
| 79 | `delegation_on[6]` | 80 | `delegation_param[6]` | 81 | `lesson_read[21]` |
| 82 | `stage` | 83 | `achievements[]` | 84 | `score_acc` |
| 85 | `hist[series]` | 86 | `hist_head` | 87 | `minor_event_log[]` |
| 88 | `capex_orders[]` | ~~89~~ | ~~`employees[company]`~~ **欠番・再利用禁止** | 90 | `ever_positive_ocf[company]` |
| 91 | `delegation_log` | 92 | `cum_ocf[company]` | 93 | `ever_positive_ebit[company]` |
| 94 | `cum_ebit[company]` | 95 | `carried_lots[]` | 96 | `uso_breach_since[company, market]` |
| 97 | `access_active[company]` | 98 | `neg_streak[company]` | 99 | `deferred_events[]` |
| 100 | `extraordinary_pending[band]` | | | | |

**`#89` は欠番として予約され、再利用しない**（`41` §6.2 `SER-5`・`20` §1.2 の非再利用規律）。
**番号を詰めない**——`#28`・`#48`・`#76`・`#88` 等が複数文書から番号で参照されており、詰めると版間照合が成立しなくなる。

### 1.4 コマンド ID —— 所有部品 `contracts/commands-events`

| ID | 綴り | ID | 綴り |
|---|---|---|---|
| `C-01` | `PlaceCapex` | `C-02` | `SellEquipment` |
| `C-03` | `SetPlanPrice` | `C-04` | `SetAdBudget` |
| `C-05` | `SetWageIndex` | `C-06` | `DeclareDividend` |
| `C-07` | `SwitchGeneration` | `C-08` | `DrawLoan` / `RepayLoan` |
| `C-09` | `IssueEquity` | `C-10` | `BuybackShares` |
| `C-11` | `TradeAiShares` | `C-12` | `TradeGovBond` |
| `C-13` | `ProposeAuthorizedCapital` | `C-14` | `RegisterForAuction` |
| `C-15` | `SetBidCap` | `C-16` | `SubmitBid` |
| `C-17` | `ApplyMergerReview` | `C-18` | `AcceptRemedy` / `WithdrawMerger` |
| `C-19` | `StartComplianceAction` | `C-20` | `FileLobbyCampaign` |
| `C-21` | `CancelLobbyCampaign` | `C-22` | `ApplyLicenseRenewal` |
| `C-23` | `RespondToMinorEvent` | `C-24` | `SetDelegation` |
| `C-25` | `ExecuteIpo` | `C-26` | `AdvanceTick` |
| `C-27` | `RespondToUsoDesignation` | `C-28` | `SaveGame` / `LoadGame` |

### 1.5 勘定科目 ID —— 所有部品 `balance/chart-of-accounts`

| 接頭辞 | 件数 | ID |
|---|---|---|
| `A-` | 13 | `A-01` ・ `A-02` ・ `A-03` ・ `A-04` ・ `A-05` ・ `A-06` ・ `A-07` ・ `A-08` ・ `A-09` ・ `A-10` ・ **`A-11`** ・ `A-12` ・ `A-13` |
| `L-` | 4 | `L-01` ・ `L-02` ・ `L-03` ・ `L-04` |
| `E-` | 3 | `E-01` ・ `E-02` ・ `E-03` |
| `P-` | 23 | `P-01` ・ `P-02` ・ `P-03` ・ `P-04` ・ `P-05` ・ `P-06` ・ `P-07` ・ `P-08` ・ `P-09` ・ `P-10` ・ `P-11` ・ `P-12` ・ `P-13` ・ `P-14` ・ `P-15` ・ `P-16` ・ `P-17` ・ `P-18` ・ `P-19` ・ `P-20` ・ `P-21` ・ `P-22` ・ `P-23` |
| **合計** | **43** | |

**`A-11` の掲載位置について**〔移送時に発見。§5 の判断事項 (1)〕: `A-11`（AI 投資家プールの現金）の行は
**移送元 `42` では §7.4「純資産（E）」の表の中にある**（`E-01` と `E-02` の間）。**接頭辞・件数（資産 13）・
`42` §7.6 の恒等式行のいずれも資産としての扱いを示す**ため、本台帳は `A-` 系統に登録した。
**本契約は所在の是正を行わない。**

### 1.6 画面 ID

| 所有部品 | 件数 | ID |
|---|---|---|
| `ui/screens-decision` | 6 | `SC-10` ・ `SC-11` ・ `SC-12` ・ `SC-13` ・ `SC-14` ・ `SC-15` |
| `ui/screens-info-and-system` | 20 ＋ 1 | `SC-00` ・ `SC-01` ・ `SC-02` ・ `SC-03` ・ `SC-04` ・ `SC-05` ・ `SC-20` ・ `SC-21` ・ `SC-22` ・ `SC-23` ・ `SC-24` ・ `SC-25` ・ `SC-26` ・ `SC-27` ・ `SC-28` ・ `SC-29` ・ `SC-30` ・ `SC-31` ・ `SC-32` ・ `SC-33` ／ **常駐レイヤー（第 27 の UI 単位・ID を持たない）** |

### 1.7 衝突する接頭辞と修飾形

**本節は衝突の全数台帳ではない。全 66 系統の台帳は `contracts/identifier-registry` が持つ。**
本節は**本契約が解決する 4 名前空間に掛かる衝突だけ**を掲げる。

| 接頭辞 | 本契約が解決する意味 | 衝突する相手 | 分離できるか | 修飾形 |
|---|---|---|---|---|
| **`C-`** | コマンド ID `C-01`–`C-28` | UI コンポーネント ID `C-01`–`C-16`（**同じくゼロ埋め 2 桁**）／名前付き横断制約 `C-CAL`・`C-GEN`・`C-ROUND`・`C-RNG`・`C-ND`・`C-PUSH`・`C-S6`・`C-S9`・`C-EMP`・**`C-K`**（**1 文字接尾辞。センサスの死角**）／裁定 `C-1`–`C-5`（ゼロなし） | **不可**（`C-01`–`C-16` が全面重複。制約名はゼロ埋めでないので分離可） | `contracts/commands-events:C-10` ／ `ui/common-components:C-10` |
| **`A-`** | 資産勘定科目 `A-01`–`A-13` | `Fx` 設計規則 `A-1`–`A-12` | **`A-10`・`A-11`・`A-12` は表記同一で不可**（1–9 はゼロ埋めで分離可） | `balance/chart-of-accounts:A-11` ／ `data/types-ids:A-11` |
| `SC-` | 画面 ID `SC-00`–`SC-33` | 疑義 ID `SC-1`–`SC-7`（ゼロなし） | **ゼロ埋めで分離済み** | 疑義側は発行元を伴う |
| `P-` | 損益勘定科目 `P-01`–`P-23` | 技術検証プロトタイプ `P-1`–`P-9`（ゼロなし） | **ゼロ埋めで分離済み** | 同上 |
| `E-` | 純資産勘定科目 `E-01`–`E-03` | 経済側の疑義 ID `E-13` 等 | ゼロ埋めで分離（疑義側はゼロなし） | 同上 |
| `L-` | 負債勘定科目 `L-01`–`L-04` | レッスン ID `L-nn`／ビルド時検査 `L-1c`／**UI の規律 `L-A`**（**1 文字接尾辞。センサスの死角**） | **未決**（`contracts/identifier-registry` の判断事項） | 同上 |
| `#<n>` | フィールド番号 `#1`–`#100` | パラメータ表の行番号／測定項目の行番号 | **不可**（表記同一） | `data/gamestate-catalog:#88` ／ `balance/parameter-registry:#21` |

**修飾義務**: 上表で「不可」または「未決」の接頭辞は、**(i) 所有部品の外**で使うとき、
**または (ii) 両系列が同一ファイルに現れるとき**、`<所有部品>:<ID>` の形にする。**(ii) では所有側の裸形も禁止する。**
`#<n>` の修飾義務は**実害が確認されている唯一の系統**であり（両表がともに `#21` で終わっていたことによる取り違え事故）、
**移行の第 1 波で強制する。**

## 2. 当事者ごとの義務

| 当事者 | 義務 | 未達時の帰結 |
|---|---|---|
| `data/gamestate-catalog` | フィールドの追加・削除・改名を本台帳へ**同一改訂内で**反映する。**欠番を詰めない** | 番号による相互参照が全文書で壊れる（`#21` 取り違え事故と同型） |
| `contracts/commands-events` | コマンド ID と綴りを本台帳へ反映する。`C-` の修飾義務を守る | UI コンポーネント ID と取り違える。両系列が同一ファイルに同居する箇所が実在する |
| `balance/chart-of-accounts` | 科目 ID を本台帳へ反映する。**科目の意味・残高・恒等式・faucet/sink 区分は本台帳へ持ち込まない** | 本契約が値を持つ層になり、原則 2（式と値の分離）が崩れる |
| `ui/screens-decision`・`ui/screens-info-and-system` | 画面 ID を本台帳へ反映する | 画面 ID の解決先が失われる |
| `balance/parameter-registry` | **段 3 でパラメータ名の列を本台帳へ登録する**（§5 の判断事項 (4)） | パラメータ名の名前解決が成立せず、L0 の契約がパラメータ名を書けない |
| **全部品（消費側）** | 識別子を引くときは**綴りと所有部品だけ**を本契約から得る。**型・意味・値は所有部品から得る** | 名前解決と内容参照の区別が消え、層規則が空文になる |

## 3. この契約が守られていることの検査

（機械検査。実行場所の登録先は `verification/ci-checks`。）

1. **一意性**: 本台帳の全 ID に**ちょうど 1 つ**の所有部品がある（欠落・重複ゼロ）。
2. **網羅性**: 部品本文に現れる識別子で、**本台帳にも `contracts/identifier-registry` にも無いもの**が 0 件。
3. **非混入**: 本台帳に**型・意味・値・定義**が混入していない
   （`balance/` や `data/` の内容が本ファイルに現れないことの検査）。
4. **件数照合**: フィールド **99**（採番 `#1`–`#100`・`#89` 欠番）／コマンド **28**／科目 **43**（`A-` 13・`L-` 4・`E-` 3・`P-` 23）／
   画面 **26 ＋ 常駐レイヤー 1**。**所有部品側の目録と件数が一致すること。**
5. **修飾義務**: §1.7 で「不可」「未決」とした接頭辞の**裸形**が、所有部品の外に出現しない。
   両系列が同居するファイルでは所有側の裸形も出現しない。
6. **非再利用**: `#89` をはじめとする欠番・撤回済み ID が、本台帳以外の全部品で 0 件。

**不変条件 ID は本契約では発行しない**——`INV-`／`I-` の全値域の確定後に付番する（`contracts/identifier-registry`）。
上記 1〜6 は**検査の内容**であって ID ではない。

## 4. 由来

**列の抜き出しであり本文の移送ではない。**移送元の本文は各所有部品が持つ。

| 移送元（文書 §・行） | 版数（照合日 2026-08-18） | 抜いた列 | 本文の行き先 |
|---|---|---|---|
| `41` §3 の 11 表 L538–771（234 行） | **v1.1.13** | `#`／`フィールド` | `data/gamestate-catalog` |
| `41` §7.2 L985–1027（43 行） | **v1.1.13** | `#`（`C-nn`）／`コマンド` | `contracts/commands-events` |
| `42` §7.2–7.5 L1038–1121（84 行） | **v1.3.4** | 科目 ID 列 | `balance/chart-of-accounts` |
| `35` §8 L1082–1682（601 行） | **v1.4** | 見出しの `SC-` 列 | `ui/screens-decision`／`ui/screens-info-and-system` |

**衝突表（§1.7）の由来**: 計画 §6.2 の衝突一覧と §6.3 の採番規則 `R-2`・`R-3`・`R-7`・`R-8`。
**加えて識別子センサスの<u>死角の全件表</u>**（`stage0-audit.py gap`。**相異なる 40 トークン・延べ 337 件**。
正規表現が「ダッシュの後 2 文字以上」を要求するため写らなかった系統）**を入力に含めた**〔部長裁定 D2-13 の申し送り〕。
**本台帳の 4 名前空間に属する死角トークンは 0 件**（フィールド `#n`・コマンド `C-dd`・科目のゼロ埋め 2 桁・画面 `SC-dd` は
いずれもダッシュ後 2 桁以上のため死角に落ちない）**が、接頭辞の衝突相手として 2 件が加わった** —— **`C-K`**（較正セット名）と
**`L-A`**（UI の規律）。**登記簿をセンサスの出力だけから作ると、この 2 件は衝突表に載らなかった。**

### 4.1 旧参照 → 新参照の対応表〔部長裁定 D2-13〕

**旧参照欄は `docs/` 接頭辞を省いて示す**（検査 3 が `docs/[0-9][0-9]` の 0 件を要求するため、
対応表そのものが検査を落とさないようにする）。**原文の綴りは `docs/` ＋ 下欄の値**である。

**本部品は「列の抜き出し」であるため、移送元の本文に現れた旧参照を本文ごと持ち込んでいない。**
∴ 対応表は**由来欄に現れる 4 件のみ**である。

| 旧参照 | 規則 | 新参照 |
|---|---|---|
| `41` §3 | **R-b** | `41` §3（本文は `data/gamestate-catalog` へ） |
| `41` §7.2 | **R-b** | `41` §7.2（本文は `contracts/commands-events` へ） |
| `42` §7.2–7.5 | **R-b** | `42` §7.2–7.5（本文は `balance/chart-of-accounts` へ） |
| `35` §8 | **R-b** | `35` §8（本文は `ui/screens-decision`／`ui/screens-info-and-system` へ） |

**R-a 0 種／R-b 4 種。最終形は部品パスであり、段 7 で一括置換する。**

**なぜ契約に昇格させたか**: **L0 の契約が上位層を参照せずに識別子を書けるようにするための唯一の手段**である。
名前解決を層規則の対象外にする（原則 1(A)）には、**解決先が L0 に無ければならない。**

## 5. 未解決の判断（`decisions/open-questions` へ登録する候補）

**本契約は判断を発明しない。**次の 4 件は移送の過程で発見したものであり、判断者は部長である。

1. **`A-11` の掲載位置** —— 移送元 `42` では `A-11` の行が §7.4「純資産（E）」の表の中にある（§1.5 の注記）。
2. **`L-` の衝突が未決** —— 負債勘定科目とレッスン ID が同一接頭辞。分離軸が決まっていない。
3. ~~**本契約の行数**~~ —— **解決済み**〔部長裁定 D2-13 の付帯〕。「100 行以内」は**目標であって合格条件ではない**。
   **逐語移送（要約 `c` ＝ 0）を優先し、超過は行数を記録するに留める。****本部品の本文行数は §5 末尾に記録した。**
4. **パラメータ名の名前空間が空である** —— 本契約の目的はパラメータ名の解決を含むが、
   **移送元がパラメータ名の列を含まない**（`balance/parameter-registry` は段 3 で作られる）。
   **段 3 の完了条件に「パラメータ名の列を本台帳へ登録する」を加えるべきか。**
