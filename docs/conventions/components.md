# 共通部品

入口は `Assets/UI/Common/`。画面は用途に合う共通部品を使う。ボタン生成の機械検査と、UXML や他の共通部品の組み直しの確認は [UI 規約](ui.md#検査と許可)。部品 C01〜C17 の設計は [UI 目次](../ui/README.md)、関係するファイルは [コード地図](../code-map.md)。

| 用途 | 選ぶ部品 |
|---|---|
| 固定帯・画面切替 | `AppHeader`。画面で上帯を組まない。 |
| 紙と窓 | `Parts.MakePaper`（読む）、`Parts.MakeWindow`（閉じる操作のある窓）、`PaperClose`（独立の閉じる操作）、`Scrim`（背後を遮る）。 |
| 操作 | `Parts.MakeButton`（主・副の操作）、`Parts.MakeChoice`（進む・戻る）、`Parts.MakeTabs`（同じ面の切替）、`Parts.SetState`（部品の状態）。 |
| 状態と説明 | `Parts.MakeTag`・`MakeCountBadge`（状態・件数）、`MakeRow`（項目と値）、`MakeDefinition`（用語）、`MakeBubble`（発話）、`DecisionMark`（決裁）。 |
| 人と知らせ | `ClickablePortrait`・`PersonSheet`（人物への入口と詳細）、`Toast`（短い通知）。 |

## 数値表示の入口

| 用途 | 現行の入口と新規表示の条件 |
|---|---|
| 通知件数 | `Parts.MakeCountBadge(int)`。0 以下は非表示。表など、0 を表示する一般数量には別の整形口が要る。 |
| 一般数量・割合 | 汎用の共通口は未実装。新規表示や既存箇所の移行に先立ち、型・単位を受ける整形口を `Common/` に実装し、[表示契約の試験](format.md#試験) を通す。 |
| 金額・財務三表・その増減 | `Money.ShowCu`、`FinancialStatements.SignedOku`、`Million`、`ChangeText(DisplayedChange(row))`。[金額の表示契約](format.md#金額) |
| 数量・割合の増減 | 汎用の整形口と `DeltaLabel` は未実装。新規表示・移行は、上の整形口に加え、[表示結果と表示用評価](format.md#増減) を返す処理と、単位・比較期間を出す部品の実装を先に行う。[意味色](../ui/tokens.md#意味色) |
