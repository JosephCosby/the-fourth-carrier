# docs

- 課題・裁定・調査の結果はイシュー・プルリクエストに書く。docs に状態や経緯を書かない。
- 名前は話題で付ける。新しい資料に連番を付けない。使わなくなった資料は `git rm` で消す（履歴は git が持つ）。

## 上から読む
| 層 | 資料 | 何か |
|---|---|---|
| 何のゲームか | `concept.md` | 企画の柱・今の見本が企画から変えた物・柱が見本のどこにあるか（1 枚） |
| | `future-ideas.md` | 将来案の一覧（今は作らない物の置き場への道） |
| 遊び方 | `showcase/play-intent.md` | どう遊んでほしいか・機能の優先度（画面の配置の正本） |
| | `showcase/fullgame-flow.md` | ゲーム全体の流れ・画面一覧・1 期の順番・始まりと終わり |
| | `showcase/meeting-flow.md` | 経営会議の流れ |
| | `showcase/tutorial.md` | チュートリアル（通常版の案・未実装。unityroom 版は序章） |
| | `showcase/normal-edition.md` | 通常版の完成の定義・EA との切り替え・物差し・作る順 |
| 仕組み | `governance/ringi-spec.md` | 稟議・経営会議・取締役会・解職の現行仕様（稟議 22 型は §2.3） |
| | `governance/policy.md` | 方針の札 |
| | `governance/goal-system.md`・`showcase/goal-display.md` | 目標（年度計画）の仕組みと見せ方 |
| | `governance/misconduct.md` | 裏の手（倫理に反する行動）: 圧力・機会・ゆるみで開く入口と本体の手・隠し方・発覚・罰・戻り道（判断待ちの案） |
| | `governance/core-state.md`・`core-proposal-generator.md`・`core-decision-service.md` | Core 側の統治の状態・稟議の起案（起案される型）・決裁の詳細設計 |
| | `core/fiscal-plan.md`・`core/established-start.md`・`core/founding-start.md`・`core/people-generation.md` | 年度計画と解職・始まりの状態（IPO 直前・創業から）・人のシード生成 |
| | `core/headcount-m3.md` | 通常版（M3）の部署ごとの従業員数・委託・部署別賃金 |
| 画面 | `showcase/ui-policy.md` | 押せる物の見た目・オーバーレイ・押せないボタンは押せない見た目で置く |
| | `ui/` | 全画面共通の要件（`README.md`）・部品 C01〜C17・色と文字の基準（`tokens.md`）・画面設計（`screens/`） |
| | `showcase/rationale.md` | 画面の要素と文の根拠の表 |
| | `showcase/screen-ids.md`・`showcase/characters.md` | 画面の番号と名前（ScreenTag と揃える）・登場人物（固定は 4 人だけ） |
| | `showcase/unity-ui-design.md`・`showcase/structure-fixes.md` | Unity の画面の基本設計・見本の構造の問題の直し方 |
| コード | `code-map.md` | フォルダごとの責任・読み書きする状態・呼び出し元・正本の docs。触る前に該当の行を読む |
| | [C# 規約](conventions/coding.md)・[UI 規約](conventions/ui.md) | 命名・値の置き場・表示・部品・検査 |

## core（経営の計算。企画の柱の細部）
| 資料 | 何か |
|---|---|
| `core/requirements.md`・`core/requirements/` | 要件定義（機能 FR・非機能 NFR・受入基準）。部品は `scope.md`（やる・やらない）・`functional.md`・`non-functional.md`・`acceptance-matrix.md` |
| `core/game-design.md` | GDD（プレイヤー体験・四半期の操作・8 四半期の書き下し 3 本・委任・難易度・チュートリアル・小粒の事象・エンドゲーム） |
| `core/economy.md` | 経済の式（加入者・設備・損益・資金調達） |
| `core/stock-market.md` | 株式市場 |
| `core/politics-law.md`・`core/domains/politics-law/` | 政治・法制度・オークション。部品は免許・規制・ロビイング・選挙と世論・独禁・労働 |
| `core/balance-sheet.md` | 数値バランス表 |
| `core/architecture.md`・`core/data-model.md`・`core/data/` | 構成・データモデル（状態の目録・型と ID・保存の形） |
| `core/contracts/` | 層をまたぐ契約（索引は `contracts/README.md`） |
| `core/detailed-design/` | 詳細設計 4 本（会計・市場・政治と法・UI への結合） |

## 旧い番号名の読み替え
本文とコードのコメントに残る旧い名前はこの表で読む。

| 旧い名前 | 今 |
|---|---|
| `20-requirements` | `core/requirements.md` |
| `30-game-design`・`31-economy-design`・`32-stock-market-design`・`33-politics-law-design`・`34-architecture` | `core/game-design.md`・`economy.md`・`stock-market.md`・`politics-law.md`・`architecture.md` |
| `40-detailed-design/40-01`〜`40-04`・`41-data-model`・`42-balance-sheet` | `core/detailed-design/`・`core/data-model.md`・`core/balance-sheet.md` |
| `97-ringi-spec`・`97-fullgame-flow` | `governance/ringi-spec.md`・`showcase/fullgame-flow.md` |
| `00-project-plan`・`10-concept`・`35-ui-design`・`95`・`96-ui-inventory`・`96-mocks`・`97-ringi-design*`・`97-pre-03` | `design-origin/<名前>`（企画書・基本設計・見本。今の仕様の元） |
| `11`〜`14`・`21`・`36`〜`39`・`43`〜`93` | `godot-edition/docs/<名前>.md`（Godot 時代の保管。この公開リポジトリには含めない） |
