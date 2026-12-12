# 設計の元（企画書・基本設計・見本）

今の仕様書（`docs/concept.md`・`docs/core/`・`docs/governance/`・`docs/showcase/`・`docs/ui/`）の元になった文書。食い違えば今の仕様書が正。仕様書に無い・薄い所、実装が仕様と食い違う所は、先にここで元の決めを確かめる（例: 差し戻しの理由札は `97-ringi-design.md` 228 行・`ringi-spec.md` §4.1 に残り、実装が抜けていた）。

| 文書 | 何か |
|---|---|
| `10-concept.md` | 企画書（`concept.md` の「企画 §n」の元） |
| `00-project-plan.md` | 工程・プロセス・品質基準 |
| `35-ui-design.md` | 画面の基本設計（Godot 時代の画面。今の画面の元の要件） |
| `95-board-game-visual-design.md` | DEC-095 ボードゲーム風の見た目の設計（DEC-096 で凍結） |
| `96-ui-inventory.md` | DEC-096 第 1 段階: 操作と情報の棚卸し |
| `96-mocks/` | DEC-096〜097 の画面の完成見本（HTML・H1〜H16 ほか）。今の画面（本社の机・回覧・取締役会など）の元 |
| `97-ringi-design.md`・`-rev1`〜`-rev3` | 稟議（起案・合議・決裁・専決・回覧・人事）の基本設計と補遺。`governance/ringi-spec.md` の各節が出典に挙げる |
| `97-pre-03-decision-review.md` | DEC-097 の前の決定の見直し |

要件定義と経済・株式・政治法・構成の基本設計は `docs/core/`（`requirements.md`・`game-design.md` ほか）、各設計のレビューと Godot 時代の詳細は `godot-edition/docs/`。
