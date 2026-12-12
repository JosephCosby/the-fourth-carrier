# UI Toolkit

- UXML は固定の骨組み・名前・クラス、USS は見た目、C# はデータ・入力・状態クラスと可変の構造を担う。インラインの `style` は計算した棒の長さ・位置などに使う。
- [共通部品](components.md) で組み、画面 USS は並び・伸縮・配置と [確定トークン](../ui/tokens.md#確定トークン) の参照に使う。値は `Common/Resources/Common/Tokens.uss` の `:root` に置く。計算描画では `paint-*` のクラスの役を `UiRole.Watch` で読む（[確定トークン](../ui/tokens.md#確定トークン)）。
- F3 は基底配色。F1 は `Theme.Apply` が根に `.theme--f1` を付け、Tokens.uss の `.theme--f1` が役の割り当てを入れ替える。状態クラスや画面別セレクターで意味色を上書きしない。

## 検査と許可

ゲームの UI コード・USS・UXML は `unity/CarrierMock/Assets/UI/` に置く。Editor 専用の検査・設定は `Assets/Editor/`、操作の監査は `Assets/Audit/PressAudit.cs` が持つ。

機械検査は次の字面の新規出現と、許可の差分を止める。共通部品も対象。

| 範囲 | 止める書き方 |
|---|---|
| 配置 | `Assets/`・`Packages/` のうち `Assets/UI/` 外にある USS・UXML と、`UnityEngine.UIElements` を参照する C#（上の検査・監査を除く）。配置違反に個別許可は付けられない。 |
| UI USS | 宣言値の `#abc`・`rgb(...)` などの色、色とカスタムプロパティの名前色、余白・枠幅・角丸・字の大きさの数値、`--local-space: 8` のような単位なしを含むカスタムプロパティの数値。`Tokens.uss` の `:root` 内のカスタムプロパティに生値を置ける。 |
| UI C# | `new Color((1f), 0f, 0f)`、数値をチャンネルへ入れる `new Color { r = 1f, g = 0f, b = 0f, a = 1f }`、`Color.HSVToRGB(0f, 1f, 1f)`、`Color.red`、文字列の色コード。色は許可があっても 3D の描き先（`Room3D/` など検査器の `SCENE_COLOR`）の外では止める。`style` や字面で見つかる `IStyle` の別名へ余白・枠幅・角丸・字の大きさを代入する数値。括弧・数値キャスト・`new Label { style = { fontSize = 14 } }` の形も対象。 |
| UI C# の符号と部品 | 半角の符号を付ける `$"+{value}"`、`"-" + value`、`"前期比 " + "-" + value`、`string.Concat("-", value)` など。`Common/Parts.cs` を除く明示的な `new Button(...)` と `new Button { ... }`。 |
| UI/Core C# の数値書式 | `value.ToString("N0")` や `$"{value:N0}"`、`"{0:N0}"` などの標準・独自数値書式。 |

人のレビューでは、名前空間が字面に出ない UI コードの配置、検査・監査へのゲーム UI の混入、UXML の内容、型別名・型推論を経た生成、共通部品の組み直し、変数・ヘルパー経由の値や符号、区切りと符号を字面で区別できない連結、トークンの由来、表示カルチャー、実際の見た目を確かめる。検出例は [回帰試験](../../tools/test_check_ui_conventions.py)、既存の [置き換え箇所](audit.md) も参照。

- 検査器と回帰試験は Python 3.10 以上を使う。pre-commit は検査に使う `python` の版を事前に調べる。
- `python tools/check_ui_conventions.py --report` で作業ツリーのファイル・行・指紋を調べる。許可はパスと出現数を持つ。指紋は USS のセレクター・宣言または C# の文（代入先を含む）・波括弧の文脈・一致箇所から作る。USS の色はセレクター・属性で照合する。同じファイルの既存の色宣言は、値だけを差し替えても許可を使える。宣言を増やした分は止め、消した違反の許可は同じ差分で除く。
- 移動や分割で許可を移せるのは、同じ違反を元から除き、指紋と USS の色の値を保ったまま同数だけ移すとき。合流レビューの担当者がソース差分と `moved allowance` の元・先を確認し、同じ場所の同じ字面への差し替えも含めて、既存箇所と同じ責任の移動か確かめる。新しい共通定義や誤検出は主セッションが根拠と範囲を確かめて検査規則を直す。個別の新規許可は拒否する。
- pre-commit は対象ソースと許可を index から読んで HEAD と比べる。検査器・回帰試験・フックのいずれかを変えたコミットでは、index の検査器で index の回帰試験を必ず実行し、失敗なら止める。手元の試験は `python -B -m unittest discover -s tools -p test_check_ui_conventions.py`。
- 許可の追加（既存の違反を取り込む合流など）は、人の確認の課題（宛先は `UI_ALLOW_CONFIRM_ASSIGNEE`・置き場は `UI_ALLOW_TASKS_ROOT`）を `UI_ALLOW_CONFIRM=<ID>` で指したコミットだけ通る（置き場が無ければ許可の追加は常に止まる）。新しい直書きを許すのには使わない。
- 合流前は合流先の最新コミットを確定し、取り込むツリーを用意する。対象枝の HEAD がそのツリーなら、リポジトリの根から `python tools/check_ui_conventions.py --base <合流先のコミット>` を実行する。別の合流結果を検査するときは `--candidate <合流結果のコミット>`、結果が index にあれば `--staged` を併用する。検査器はレビュー済みの版を使う。旧形式の許可との比較は、合流先のソースと移行用の固定コミットに共通する検出だけを既存扱いにする。

## 言語と書体

元の言語は日本語で、アーリーアクセス版から 23 言語（`Common/L.cs` の `L.Languages`）。画面の字は `L.T`（文）・`L.F`（値を差し込む型。値の場所は `{0}`）で包み、日本語の原文をキーに Unity Localization の表 UI（元は `unity/CarrierMock/Localization/ui.csv`・`L10nSetup.Run` が作る）から引く。包むのは `tools/l10n-wrap`（何度流しても同じ・包まない字は `Localization/unwrapped.tsv`）。日本語・Editor の検査・unityroom 版は表を引かず原文を返す。字そのものを処理に使う所（比べる・切る・キー）は訳した字で比べないで、種類か原文で比べる。人の名前は `PersonNames`（ローマ字の表）、億・万の値は `Units` を通す。表示と機械用テキストのカルチャーは [数値の表示](format.md) に従う。画面固有の文は対応する UI、複数画面で共有する語と値の整形は `Common/` が持つ。Core からは値・状態・理由の型を受け、文にするのは UI。書体の同梱は [全画面共通の要件](../ui/README.md#全画面共通の要件)。日本語・半角数字に加え `＋ − △ — ▲ ▼ ◯ ↪ × %` と `pt` の字形を、使う同梱書体で確認する。ほかの言語の字は日本語の書体の代わりの列（Noto Sans・KR・TC・`MockBuilder.Setup`）から引き、`subset-fonts.py` が表の字で絞る。

## 更新と購読

画面は表示開始・入力・期更新の通知で必要な範囲だけ更新する。常時のフレーム更新はアニメーションや時間分割処理に限る。外部イベントは表示開始で購読し、閉じるか `DetachFromPanelEvent` で対になる解除・停止を行う。

長い `ListView` は行を仮想化する。一覧を作る側が購読の対を持つ。`makeItem` では行の寿命に属するクリックなどを一度だけ登録し、現在の対象 ID が結合されているときだけ処理する。`bindItem` は ID・内容・状態を更新し、データに属する購読を登録する。`unbindItem` は登録時のデリゲートでデータの購読を解除し、ID・参照・状態を消す。`destroyItem` は行の寿命に属する登録を解除する。画面を閉じるときも残る購読を解除する。再結合・スクロール・再表示の後、クリック 1 回で現在の対象だけが 1 回操作されることを確かめる。

出典は Unity 6.3 の [USS 変数](https://docs.unity3d.com/6000.3/Documentation/Manual/UIE-USS-variables.html)、[ListView の生成・結合・解除・破棄](https://docs.unity3d.com/6000.3/Documentation/Manual/UIE-create-list-view-complex.html)。
