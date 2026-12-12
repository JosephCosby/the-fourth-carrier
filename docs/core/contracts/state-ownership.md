# 契約: 状態の所有者と書き込み権

| 項目 | 値 |
|---|---|
| 契約 ID | `contracts/state-ownership` |
| 版 | 1.0 |
| 当事者（生成側） | `domains/*` 全 32・`balance/chart-of-accounts`・`contracts/blackout-window`・`contracts/rng-keys`・`data/history-series` |
| 当事者（消費側） | `ui/*`（書けないことの根拠）・`verification/invariants`・`verification/ci-checks` |
| 依拠する部品 | `contracts/name-registry`・`contracts/tick-order` |
| 参照する識別子 | `data/gamestate-catalog` の全フィールド ID（**所有者写像の左辺。綴りのみ**） |
| 変更手続き | **全当事者の合意 ＋ `decisions/decision-ledger` への記録 ＋ 影響部品の版数更新** |
| 最終照合 | 2026-08-19（`data/gamestate-catalog` 現物・`contracts/tick-order` v1.0 に対して照合。**フィールド総数は着手時点の現物実測 188 を採用**——計画 §2.5 の記載 183、`data/gamestate-catalog` §3.13 の記載 184 はいずれも起草時点の値であり、**本契約の起草中に `data/gamestate-catalog` §3.14（部長裁定 D2-21・2026-08-19）が #102〜#105 を追記して 104／188 へ変わった**。§3 参照） |

## 1. 契約の内容

### 1.1 所有モデル（原則）

**GameState の各フィールドについて「どの部品が書けるか」を排他的に定める。読み取りは自由、書き込みは単一所有。**

- **「所有」＝書き込み権の所在**であり、「どこで定義・議論されたか」ではない。`data/gamestate-catalog` の「出所」列は**定義の出典**であって**書き込み者ではない**——両者を混同すると誤った所有者を割り当てる（本契約はこの区別を検査規律として §1.6 に明記する）。
- 所有の決定は以下の優先順で行った。優先度の高い証拠のみを「確定」とし、低い証拠は「文書レベルのみ」に留め、根拠が無いものは「未決」として登録する（**発明しない**）。
  1. `contracts/tick-order` §1.1 の「書く」列が**フィールド ID・フィールド名を明示的に**列挙している行（最も直接的な書き込み証拠）。
  2. 既存契約の自己宣言（例: `contracts/blackout-window` の「所有する状態」・`contracts/rng-keys` の「所有する状態」）。
  3. `33` §11.1「本書が所有する状態変数」の自己宣言（**文書レベル**——`domains/politics-law/*` 11 部品のどれが所有するかまでは特定できない）。
  4. `34` §4.2.2 の `[CallGraphOwner]` 例示（メソッド名までは分かるが、そのメソッドがどの `domains/politics-law/*` 部品に属するかは特定できない場合がある）。
- 上記 4 種のいずれにも当たらないフィールドは**未決**として登録し、発明しない（§1.5）。

### 1.2 状態と入出力

| 区分 | 内容 |
|---|---|
| 入力 | `data/gamestate-catalog` の全フィールド（着手時点の現物実測 **188**＝トップレベル 104 ＋ エンティティ型内部 84） |
| 出力 | フィールド → 所有部品 の写像（確定・文書レベルのみ・未決の 3 区分） |
| 所有する状態 | なし（メタ） |
| 読み取り専用参照 | `data/gamestate-catalog`・`contracts/tick-order` |
| 呼び出しタイミング／段 | 該当なし（静的検査で使う） |
| コマンド・イベント | `contracts/commands-events` の各コマンドの書き込み集合宣言と一致すること |

### 1.3 確定した所有権（34 フィールド）

**根拠 = `contracts/tick-order` §1.1 の「書く」列に、フィールド ID または完全一致するフィールド名が明記されている行。**曖昧な一般名詞（「設備」「政治状態」等）は使わない。#54 のみ、同一段に 2 候補（`position-limits-and-pool`／`capital-actions`）が並記されていたため、`data/gamestate-catalog` #54 備考の出典（`32 §9.6`）を `meta/path-map.md` で解決して一意化した（発明ではなく既存の 2 部品からの選択）。

| # | フィールド | 所有部品 | 根拠 |
|---|---|---|---|
| 1 | `master_seed` | `contracts/rng-keys` | 自己宣言「所有する状態: 乱数状態（`41`§3.12）」＋ 備考「永続化すべき乱数状態はこれと`tick`のみ」 |
| 8 | `c` | `domains/economy/macro-cycle` | tick-order T3「書く: c,pi,z,c_prev」 |
| 9 | `pi` | `domains/economy/macro-cycle` | 同上 |
| 10 | `z` | `domains/economy/macro-cycle` | 同上 |
| 11 | `c_prev` | `domains/economy/macro-cycle` | 同上 |
| 13 | `n[company,market,segment]` | `domains/economy/subscriber-market` | tick-order T4「書く: n・churn_acc」 |
| 15 | `churn_acc` | `domains/economy/subscriber-market` | 同上 |
| 20 | `cov` | `domains/economy/equipment-generations` | tick-order T5「書く: cov・cap・品質」 |
| 21 | `cap` | `domains/economy/equipment-generations` | 同上 |
| 27 | `accounts` | `balance/chart-of-accounts` | tick-order T15「書く: accounts・cash・#48 pool・pl_acc・cf_acc・retained・#92・#94・#90・#93」（所有欄も同部品） |
| 28 | `cash` | `balance/chart-of-accounts` | 同上 |
| 30 | `pl_acc` | `balance/chart-of-accounts` | 同上 |
| 31 | `cf_acc` | `balance/chart-of-accounts` | 同上 |
| 32 | `retained` | `balance/chart-of-accounts` | 同上 |
| 34 | `debt` | `domains/economy/funding-credit` | tick-order T10「書く: debt・rating・ebit_ma4」 |
| 37 | `rating` | `domains/economy/funding-credit` | 同上 |
| 38 | `ebit_ma4` | `domains/economy/funding-credit` | 同上 |
| 45 | `A` | `domains/capital-market/price-formation` | tick-order T16「書く: P̂・A・price_hist」 |
| 46 | `P_hat` | `domains/capital-market/price-formation` | 同上 |
| 47 | `price_hist` | `domains/capital-market/price-formation` | 同上 |
| 48 | `pool` | `balance/chart-of-accounts` | tick-order T15（上記） |
| 54 | `pending_disposal` | `domains/capital-market/capital-actions` | tick-order T13「書く: #54 pending_disposal」＋ `meta/path-map.md`「`32 §9.6` → `capital-actions`」で一意化 |
| 74 | `blackout_set` | `contracts/blackout-window` | tick-order T14「書く: #74 blackout_set」＋ 自己宣言「所有する状態: #74 blackout_set」 |
| 85 | `hist` | `data/history-series` | tick-order T17「書く: #85 hist・#91 delegation_log」 |
| 90 | `ever_positive_ocf` | `balance/chart-of-accounts` | tick-order T15（上記） |
| 91 | `delegation_log` | `data/history-series` | tick-order T17（上記） |
| 92 | `cum_ocf` | `balance/chart-of-accounts` | tick-order T15（上記） |
| 93 | `ever_positive_ebit` | `balance/chart-of-accounts` | tick-order T15（上記） |
| 94 | `cum_ebit` | `balance/chart-of-accounts` | tick-order T15（上記） |
| — | `Company.active`（型内部） | `domains/politics-law/labor-and-ai-exit` | tick-order T12「書く: Company.active」・所有＝§1.4.1 |
| — | `DelegationExec` 全 4 フィールド（型内部。`tick,item,command_id,amount`） | `data/history-series` | `#91 delegation_log` の要素型（T17 で同時に確定） |

**INV-O-3 との関係**: 上表 29 フィールドは `contracts/tick-order`（＝旧 `40-01` §2.1 の「書く」列を昇格したもの）から機械的に導出しているため、**構成上、両者は一致する**。コードが存在する段（M-stage）で CI 照合として有効化する。

### 1.4 文書レベルのみ確定（56 フィールド。部品は未定）

**根拠 = `33` §11.1「本書が所有する状態変数」の自己宣言（22 行・ほぼ逐語）。**`domains/politics-law/*` が所有することは確定するが、11 部品（`auction-mechanics`・`auction-settlement`・`auction-pricing-and-setaside`・`ai-bidding`・`licensing`・`regulation`・`antitrust`・`elections-and-opinion`・`lobbying`・`labor-and-ai-exit`・`political-calendar`）のどれかは、`33` §11.1 にも `34` §4.2.2 にも書かれていない。**発明しない。**

| # | フィールド | 所有（文書レベル） | `33` §11.1 の記載 |
|---|---|---|---|
| 57 | `regime` | `domains/politics-law/*`（部品未定） | ✓ |
| 58 | `regime_transition_progress` | 同上 | ✓ |
| 59 | `opinion[4]` | 同上 | ✓ |
| 60 | `scandal` | 同上 | ✓ |
| 61 | `election_index` | 同上 | ✓ |
| 62 | `auction_index` | 同上 | ✓ |
| 63 | `ruling_index` | 同上 | ✓ |
| 64 | `ruling_active` | 同上 | ✓（`a`・`c`・`u` は `contracts/non-disclosure` の対象） |
| 65 | `merger_index` | 同上 | ✓ |
| 66 | `merger_pending` | 同上 | ✓ |
| 67 | `lobby_index` | 同上 | ✓ |
| 68 | `lobby_campaigns[]` | 同上 | ✓ |
| 69 | `licenses[]` | 同上 | ✓ |
| 70 | `setaside_trigger_active` | 同上 | ✓ |
| 71 | `entrants_used` | 同上 | ✓ |
| 72 | `wage_index` | 同上 | ✓ |
| 73 | `compliance_flag_until` | 同上 | ✓ |

**上記の入れ物（コンテナ）フィールドが所有する要素型**（コンテナの所有宣言が要素の書き込みも含むと解する。**この解釈自体が判断事項——§1.7 D-S25-1 として登録**）:

| 型 | フィールド（全件） | 所有（文書レベル） | 根拠 |
|---|---|---|---|
| `License`（15） | `id,holder,status,band,gen,expiry,tier,milestones,violations,renewal_count,sanction_step,v_pub_frozen,granted_tick,sanction_entered_tick,violations_at_step4_entry` | `domains/politics-law/*`（部品未定） | `#69 licenses[]` の要素型。**追加ヒント（未確定）**: `34`§4.2.2 の `[WriteSet]` 例が `GrantLicense` の書き込み集合として `status・holder・expiry・tier・milestones・granted_tick・#69` を明示し、`[CallGraphOwner]` 例が `sanction_step`→`SanctionLadder`・`renewal_count`→`Renew` を挙げる。**いずれもメソッド名までで、`domains/politics-law/*` のどの部品かは特定できない**（`id` は「どこからも書き換えない」の例として挙げられている＝初期化のみ） |
| `Milestone`（3） | `deadline,target_cov,met` | `domains/politics-law/*`（部品未定） | `License.milestones` の要素型（`License` の一部として同じ扱い） |
| `RulingCase`（6） | `id,slot_tick,kind,a,c,resolved` | `domains/politics-law/*`（部品未定） | `#64 ruling_active` の要素型 |
| `MergerCase`（6） | `id,target,apply_tick,a,c,state` | `domains/politics-law/*`（部品未定） | `#66 merger_pending` の要素型 |
| `LobbyCampaign`（9） | `id,subject_kind,subject_key0,subject_key1,budget,duration,spent,p_success,exposed` | `domains/politics-law/*`（部品未定） | `#68 lobby_campaigns[]` の要素型 |

### 1.5 未決フィールド一覧（98 フィールド。**発明していない。部長裁定またはユーザー確認へ回す**）

**注意——段 2.5 のゲート判定の分母は本節の 98 ではない。**`INV-O-1`（ちょうど 1 つの所有部品）を満たさないのは、
本節（98・完全に未定）と **§1.4（56・文書レベルのみで部品未定）の合計 154 フィールド**である。
本節の 98 だけを空にしても、§1.4 の 56 が残っていれば段 2.5 の完了条件（「未決フィールド一覧が空になったこと」）は満たさない。

**`data/gamestate-catalog` の 4 つの宣言済みソース（`40-01`§2.1「書く」列・`40-01`§8・`34`§4.2.2・`33`§11.1）のいずれにも、書き込み者を特定できる記述が無いフィールド。**`#49`・`#53` は `data/gamestate-catalog` §3 自身が「最初から未決フィールド一覧に登録すること」と指示している（`INV-GS-4` の対象）。

#### 1.5.1 トップレベル（58）

| # | フィールド |
|---|---|
| 2 | `tick` |
| 3 | `phase` |
| 4 | `difficulty` |
| 5 | `next_entity_id` |
| 6 | `integrity_compromised` |
| 7 | `campaign_achieved_tick` |
| 12 | `N[market,segment]` |
| 14 | `p[company,market,segment]` |
| 16 | `ad_budget` |
| 17 | `equip` |
| 18 | `equip_cost` |
| 19 | `equip_age` |
| 22 | `current_gen` |
| 23 | `gen_ann_tick` |
| 24 | `gen_sw_tick` |
| 25 | `gen_perf` |
| 26 | `gen_capex` |
| **29** | **`fs_ledger_tick`**〔**特記。§1.5.3 参照** — 単一所有モデルに構造的に馴染まない可能性〕 |
| 33 | `equity_paid` |
| 35 | `debt_schedule` |
| 36 | `undrawn` |
| 39 | `dividend_streak` |
| 40 | `payout_ratio` |
| 41 | `bonds` |
| 42 | `S` |
| 43 | `F_s` |
| 44 | `hold` |
| **49** | **`trade_log`**〔`data/gamestate-catalog` §3 が明示登録を指示。**必須**〕 |
| 50 | `auth_remaining` |
| 51 | `auth_expiry` |
| 52 | `auth_pending_tick` |
| **53** | **`buyback_recent`**〔`data/gamestate-catalog` §3 が明示登録を指示。**必須**〕 |
| 55 | `disposal_deadline` |
| 56 | `listed_since` |
| 75 | `active_lots[]` |
| 76 | `bid_bond_locked` |
| 77 | `bids` |
| 78 | `bid_cap` |
| 79 | `delegation_on[6]` |
| 80 | `delegation_param[6]` |
| 81 | `lesson_read[21]` |
| 82 | `stage` |
| 83 | `achievements[]` |
| 84 | `score_acc` |
| 86 | `hist_head` |
| 87 | `minor_event_log[]` |
| 88 | `capex_orders[]`（T2 の「読む」列に現れるのみ。書き手は特定できない） |
| 95 | `carried_lots[]` |
| 96 | `uso_breach_since` |
| 97 | `access_active` |
| 98 | `neg_streak` |
| 99 | `deferred_events[]` |
| 100 | `extraordinary_pending[band]` |
| 101 | `companies[company]` |
| **102** | **`gdpi`**〔**新規。§1.5.4 参照**〕 |
| **103** | **`pool_hist`**〔**新規。§1.5.4 参照**〕 |
| **104** | **`ipo_apply_tick`**〔**新規。§1.5.4 参照**〕 |
| **105** | **`ipo_shares`**〔**新規。§1.5.4 参照**〕 |

#### 1.5.2 エンティティ型内部（40）

| 型 | フィールド（全件） | 備考 |
|---|---|---|
| `Company`（5） | `id,kind,listed,entry_tick,ever_held_license` | `active` のみ確定（§1.3） |
| `Lot`（8） | `id,band,gen,pool_kind,v_pub,reserve,tier,k_buildout` | 親 `#75 active_lots` も未決のため文書レベルにも入らない |
| `MinorEvent`（5） | `id,kind,target,raised_tick,resolved` | 親 `#87`／`#99` も未決 |
| `CapexOrder`（5） | `company,market,gen,amount,order_tick` | 親 `#88` も未決 |
| `BondLot`（3） | `face,issue_tick,accrued` | 親 `#41` も未決 |
| `TradeRecord`（5） | `tick,kind,issuer,qty,unit_price` | 親 `#49`（必須登録）の要素型 |
| **`JournalEntry`（4）** | `company,account,amount,fs_id` | **特記。§1.5.3 参照**（`#29 fs_ledger_tick` と同じ多重書き手の懸念） |
| `ScoreAcc`（5） | `achieved_tick,sanction_ge2_count,license_revoked_count,lobby_exposed_count,roic_ma40` | |

#### 1.5.3 特記 —— 単一所有モデルと整合しない可能性がある 2 件〔判断事項 D-S25-2〕

`#29 fs_ledger_tick`（＝ `JournalEntry[]`）は、`40-01`§2.1.1 と `40-01`§4.1 の記述によれば「**`T15` 以外の全段が `Ledger.Post(ref LedgerBuffer buf, …)` を通じて仕訳を積む**」対象であり、**多数の `domains/*` 部品が同一ティック内で書き込む共有バッファである**。`34`§4.2.2 の `[WriteSet]` 機構も「メソッド単位」の宣言でありグローバル単一所有を前提にしていない。∴ `INV-O-1`「全フィールドにちょうど 1 つの所有部品」という枠組みが本フィールドにそのまま適用できるか自体が未決——**「バッファ機構の所有者」（例: `contracts/cash-paths` または `balance/chart-of-accounts`）と「個々の書き込み権」（＝全 `domains/*`）を分けて考える必要があるかもしれない。発明せず、この整理そのものを部長裁定に委ねる。**

#### 1.5.4 新規フィールド `#102`〜`#105`（`data/gamestate-catalog` §3.14・部長裁定 D2-21・2026-08-19 追記）〔判断事項 D-S25-3〕

本契約の起草中に `data/gamestate-catalog` が追記された。4 件はいずれも「所有段」欄を持つが、**「所有段」は執筆時点の `contracts/tick-order` の段所有（§1.1）と整合しない**——`#102`・`#103` の所有段は `T13`（`contracts/tick-order` では `domains/capital-market/position-limits-and-pool`・`domains/capital-market/capital-actions`）だが、`#102 gdpi` の内容（`31`§3.6 の GDP 指数）はマクロ経済（`domains/economy/macro-cycle`）の主題であり、`contracts/tick-order` 自体はこの追記を反映していない（**段 1a で確定した契約であり、本移送担当は D2-10 によりこれを更新しない**）。

| # | フィールド | 出所（`data/gamestate-catalog` §3.14.1） | 所有段（同欄） | 所有部品 |
|---|---|---|---|---|
| 102 | `gdpi` | `31 §3.6`（GDP 指数の再帰式） | `T13` | **未定**（内容はマクロ経済／所有段は資本市場。矛盾を解消せず登録） |
| 103 | `pool_hist` | `32 §11.3`（プール残高の K=4 平均の入力） | `T13` | **未定**（`domains/capital-market/position-limits-and-pool` が有力候補だが `contracts/tick-order` 未反映のため確定させない） |
| 104 | `ipo_apply_tick` | `32 §11.4`（IPO 申請〜上場の進行） | `T1`（申請）／`T13`（上場） | **未定**（`domains/capital-market/ipo` が有力候補だが同上の理由で未確定） |
| 105 | `ipo_shares` | `32 §11.4` | `T1` | **未定**（同上） |

**この 4 件は `contracts/tick-order` の改訂（§1.1 表への追加行）を要する可能性が高いが、本契約は `contracts/tick-order` を書き換えない**（他部品であり、本担当の割り当て外）。**部長への申告事項として §1.7 に登録する。**

### 1.6 検査機構（`34`§4.2.2・`40-01`§8 が定める。**二重割り当てにつき本節は要約参照とする**）

**発見**: `meta/path-map.md` は `34`§4.2.2 を**本契約と `contracts/commands-events.md` の両方**の移送元として記録している（L419・L420）。実際に確認したところ、**`contracts/commands-events` §1.2.2「書き込み集合の宣言と呼び出しグラフ検査」が `34`§4.2.2 の全内容（`[WriteSet]` 属性・`WS-1`〜`WS-3`・`[CallGraphOwner]`／`[CallGraphDeny]`・`CG-1`〜`CG-4`・`CHK-B`／`CHK-C`／`CHK-16`／`CHK-17` の対応・`GrantLicense`／`TransferLicense`／`SanctionLadder`／`Renew` の例・実装コスト表）を段 1a で既に完全に移送済みである**。本契約が同じ内容を再掲すると二重記載（計画 §4.3 規則違反）になるため、**再掲せず参照する**。同様に `40-01`§8（フィールド ID マニフェストの CI 照合）も `meta/path-map.md` L548・L549 により本契約と `verification/ci-checks`（段 6・未作成）の両方が移送元に持つ——**現時点では `verification/ci-checks` が存在しないため実体の二重記載は無いが、段 6 の担当は本契約 §1.6 を先に確認すること**。

**要約**（詳細と全識別子は `contracts/commands-events` §1.2.2 を参照）: `[WriteSet]` 属性でメソッドの書込フィールド集合を宣言し（`WS-1`〜`WS-3`）、`[CallGraphOwner]`／`[CallGraphDeny]` で所有メソッド以外からの到達を静的に禁止する（`CG-1`〜`CG-4`）。フィールド ID マニフェスト（`gamestate-manifest.tsv`）が `[WriteSet]` の文字列照合表を兼ねる。**これが `INV-O-2`（所有部品以外からの書き込みをビルド時に静的検査で落とす）の実装手段である。**本契約に固有の追加規律は 1 点のみ: **`domains/*` が宣言する `[WriteSet]` の集合は、本契約 §1.3（確定）の写像と一致しなければならない**（`commands-events` L563 が既に同じ規律を「`contracts/state-ownership` の所有表と一致させる」と明記——相互参照が既に成立している）。

### 1.7 部長への申告事項（**発明せず登録**）

| ID | 内容 | 種別 |
|---|---|---|
| **D-S25-1** | `33`§11.1 が宣言する「所有」は文書単位（`33`＝`domains/politics-law/*`）であり、11 部品のどれかを特定しない。**コンテナ（例: `licenses[]`）の所有が要素型（`License`）の書き込みも含むと解釈してよいか**——本契約は「含む」と仮置きして §1.4 に反映したが、この解釈自体が判断事項である | 判断事項 |
| **D-S25-2** | `#29 fs_ledger_tick`（`JournalEntry[]`）は多数の `domains/*` が `Ledger.Post` 経由で共有する書き込み対象であり、`INV-O-1` の単一所有モデルにそのまま当てはまらない可能性がある。「機構の所有者」と「個々の書き込み権」を分離する規約が要るか | 判断事項 |
| **D-S25-3** | `#102`〜`#105`（`data/gamestate-catalog` §3.14・D2-21・2026-08-19）の「所有段」が `contracts/tick-order` 現行版の段所有と整合しない（例: `#102 gdpi` はマクロ経済の内容だが所有段は株式市場・プール系の `T13`）。`contracts/tick-order` の改訂が必要な可能性があるが、本契約はそれを行わない | 判断事項（他部品への回付） |
| **D-S25-4** | `domains/politics-law/*` 11 部品への細分がまだ存在しないため、§1.4 の 56 フィールドは「段 4（L2 ドメイン）着手後に確定する」以外に前進させる手段が本契約の宣言済みソースには無い。段 4 の `politics-law` 担当への申し送り事項として登録する | 申し送り |
| **D-S25-5** | `34`§4.2.2 の移送元が本契約と `contracts/commands-events` に二重割り当て（`meta/path-map.md` L419-420）。**本契約は再掲せず commands-events §1.2.2 を参照する側へ回った**（§1.6）。同様に `40-01`§8 も本契約と `verification/ci-checks`（未作成）に二重割り当て（同 L548-549）——**段 6 着手時に本契約 §1.6 と突き合わせること** | 判断事項（登録のみ。本担当は参照側を選んだ） |
| **D-S25-6**（**確認済み・対立なし**） | §1.3 の T15 系 10 フィールド（`accounts`・`cash`・`pl_acc`・`cf_acc`・`retained`・`#48`・`#90`・`#92`〜`#94`）について、`contracts/statement-close`（L7「状態の所有は `balance/chart-of-accounts`」）と `contracts/cash-paths`（L257「勘定科目への写像は `balance/chart-of-accounts` が所有する」）の両方を確認した。**いずれも本契約の判定（`balance/chart-of-accounts`）と一致し、対立は無かった**（handbook §3「他部品が同じ量を主張しているなら、値を突き合わせる」を適用した結果）。全 17 契約中「所有する状態」の自己宣言を持つのは `rng-keys`・`blackout-window` のみで、他 15 契約に本契約の§1.3・§1.4 と競合する自己宣言は無い | 確認記録 |

## 2. 当事者ごとの義務

| 当事者 | 義務 | 未達時の帰結 |
|---|---|---|
| `domains/*`（生成側・§1.3 で確定した各部品） | 自部品が所有すると確定したフィールド以外を書かない。書く場合は `[WriteSet]` を宣言する | `INV-O-2`（CG-1／CG-2 の静的検査）が落ちる |
| `balance/chart-of-accounts`（T15 の記帳確定） | `accounts`・`cash`・`pool` ほか §1.3 の 10 フィールドは **T15 の集計処理からのみ**書く（`contracts/tick-order` §1.1 の拘束） | `T15` 以外での直接代入が I-2／I-5 を破る（`40-01`§2.1.1 の既知の失敗様式） |
| `domains/politics-law/*`（生成側・§1.4 の 56 フィールド） | 部品分割が確定するまで、これらのフィールドを**politics-law 群の外**の部品から書かない（文書レベルの所有は確定済み） | `contracts/README` の規則 2（層内は同一群内のみ）に違反する経路を作る |
| 全 `domains/*`（`Ledger.Post` 経由の生成側） | `#29 fs_ledger_tick` は `Ledger.Post` を通じてのみ書く（直接代入しない） | `T15` より前に勘定残高が動き `I-2`／`I-4`／`I-5` が破れる |
| `ui/*`（消費側） | 本契約に無い書き込み経路を持たない（`contracts/commands-events` の `INV-C-1` により UI は状態を書かない） | `INV-U-3`（`contracts/ui-readable-state`）が破れる |
| `verification/invariants`・`verification/ci-checks`（消費側） | `INV-O-1`〜`INV-O-3` を機械検査として実装する | 台帳が宣言のみになる |
| **段 4 の `domains/politics-law/*` 担当**（将来の当事者） | §1.4・§1.7 D-S25-1 を解消し、56 フィールドの部品単位所有を確定する | §1.4 が「文書レベルのみ」のまま段 7 の完了条件（未決一覧が空）を満たせない |

## 3. この契約が守られていることの検査

- **`INV-O-1`** 全フィールドにちょうど 1 つの所有部品がある（欠落・重複ゼロ）。**現時点では §1.3（34／188）のみが充足。§1.4（56）は文書レベル止まり、§1.5（98）は未充足——ゲートの分母は §1.4 ＋ §1.5 ＝ 154。**段 2.5 の完了条件は「欠落ゼロ」ではなく「未決フィールド一覧が空になったこと」（計画 §7.1 段 2.5）だが、**その一覧を § 1.5 の 98 だけと読み違えないこと**（§1.4 の 56 も同じ意味で未完了である）。
- **`INV-O-2`** 所有部品以外からの書き込みはビルド時に静的検査で落ちる（§1.6 の WS-1〜3・CG-1〜2。M-stage で有効化）。
- **`INV-O-3`** `contracts/tick-order` の「書く」列と本表が一致する（§1.3 の 29 フィールドは構成上一致。CI 照合は実コードが存在する段で有効化）。
- 機械検査の登録先: `verification/ci-checks`。

## 4. 由来

**なぜ契約に昇格させたか**〔計画 §2.3 CT-04〕: GameState の書き込み権が `40-01`§2.1 の「書く」列・`34`§4.2.2 の書き込み集合宣言・`33`§11.1 の 3 箇所に分散しており、指示が名指しした境界「GameState と状態変更の所有者」に対応する部品が存在しなかった。

| 本契約の節 | 移送元（旧座標・現物実測） | 実測行数 | 性質 |
|---|---|---|---|
| §1.3（確定した所有権の抽出元） | 旧 `40-01`§2.1 L95–115「書く」列（表全体 21 行のうち該当列を抽出） | 21（表全体。列のみの抽出のため本文相当行数は数えない） | 列抽出（`contracts/name-registry` が `41`§3 で行った先例と同型） |
| §1.3（同上。参照のみ） | `contracts/tick-order` §1.1（既存の段 1a 部品。読み取り専用参照） | — | 参照（移送ではない） |
| §1.4（文書レベルの所有権） | 旧 `33`§11.1 L2770–2790（本文相当。末尾の空行 L2791 を除く） | 21 | ほぼ逐語（表をそのまま採用。要約 `c`＝0） |
| §1.5・§1.7（未決一覧・判断事項） | `data/gamestate-catalog`（現物 188 フィールドとの突合。§3.14 は 2026-08-19 追記分） | — | 新規導出（**要約ではない。移送していないので `c` は無関係**——§1.3・§1.4 が確定した 90 フィールドを 188 から除いた残りを機械的に列挙した） |
| §1.6（検査機構。**移送ではなく参照**） | 旧 `34`§4.2.2 L428–497（**読了・突合のみ。転記していない**） | 70 | **移送 0**——`meta/path-map.md` で `contracts/commands-events` §1.2.2 が段 1a で既に全内容を移送済みと判明（D-S25-5）。本節は突合の上で 10 行程度の要約 ＋ 参照に留めた |
| §1.6（同上。CI マニフェスト） | 旧 `40-01`§8 L884–908（**読了・突合のみ。転記していない**） | 25 | **移送 0**——`verification/ci-checks` 未作成のため現時点で唯一の記述だが、機構の骨子のみを要約し、詳細（`gamestate-manifest.tsv` の生成手順・エラー処理）は原文参照とした |

**移送元 X ＝ 21（§1.3 列抽出）＋ 21（§1.4 逐語相当）＝ 42 行**（`34`§4.2.2 の 70 行・`40-01`§8 の 25 行は**読んで突合したが転記元として数えない**——§1.6 は要約＋参照であり移送ではないため。`data/gamestate-catalog`・`contracts/tick-order`・`contracts/commands-events` は読み取り専用参照であり X に算入しない）。
**Y ＝ 本文相当（新規導出の所有権マッピング表・未決一覧・判断事項を含む）。**
**差の内訳: 重複削除 0・要約 `c` ＝ 0（§1.4 は逐語。§1.6 は「移送」ではなく「要約＋参照」であり `c` の対象外）・新規合成（所有権マッピング・未決一覧・判断事項）＝ Y の大半を占める。**計画自身が「移送元は約 120 行＋表の 1 列しかなく、183（現物 188）フィールドの所有者写像は作れない」と明記しているとおり、**本契約は「移送」ではなく「宣言済み 4 ソースからの合成（うち 2 ソースは既存部品への二重割り当てが判明し参照へ切替）＋未決部分の明示登録」である**〔段 2.5 の性質。§7.1〕。

**旧参照 → 新参照の対照表**（本文中で書き換えた参照）:

| 旧参照 | 現在の表記（D2-13 適用後） | 段 7 の最終形（部品パス） |
|---|---|---|
| `40-01`§2.1 | `contracts/tick-order` §1.1（既存） | `contracts/tick-order` |
| `40-01`§8 | 本契約 §1.6(3) | 本契約 §1.6 |
| `34`§4.2.2 | 本契約 §1.6(1)(2) | 本契約 §1.6 |
| `33`§11.1 | 本契約 §1.4 | 本契約 §1.4 |
| `data/gamestate-catalog` §3〜§3.14 | `data/gamestate-catalog`（既存） | `data/gamestate-catalog` |
| `41`§3 の標識 | `data/gamestate-catalog`（既存部品を参照。本文は移送しない） | `data/gamestate-catalog` |
| `32`§9.6 | `domains/capital-market/capital-actions`（`meta/path-map.md` 経由） | `domains/capital-market/capital-actions` |

**本契約が所有しない参照**: `41`§3.12「乱数について」は `contracts/rng-keys` §1.7 が所有する（`data/gamestate-catalog` の由来節で既に解決済み。`47-coverage-holes-fix.md` E-6）。本契約は `41`§3.12 を再掲しない。
