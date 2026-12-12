# 置き換え箇所

| 対象 | 置き換え先・着手条件 |
|---|---|
| 新聞の `NewspaperView.cs`・`Newspaper.uss` の増減と棒の数値、情報統計の `InfoView.cs` の割合 | 金額は [金額の共通口](format.md#金額)。数量・割合とその増減は [共通口の実装](components.md#数値表示の入口) を先に行う。それまでは既存の表示を維持する。 |
| 稟議の `ProposalBridge.cs` と情報統計の `InfoView.cs` の金額 | [金額の共通口](format.md#金額) を用途に応じて選ぶ。 |
| `Money.cs` と `FinancialStatements.cs` | `Money` の半角負号と、それを見て符号を作る `SignedOku` を同時に直す。既存の表示カルチャー指定も [表示の規約](format.md) に揃える。 |
| `Info.uss` の利益・損失の背景色、`ThemeF1.uss` の画面別の色、稟議の画面別の意味色 | [テーマとトークン](ui.md) に揃える。F1 の白字は `#E0479A` 上で 3.79:1、`#F0087F` 上で 4.16:1。対象の置換時は [許可する文字色](../ui/tokens.md#背景ごとに使える文字色) を使う。 |
