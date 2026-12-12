# 画面の番号

デバッグ表示をオンにすると、画面の右下に「番号 名前」を出す（タイトル → 設定 → デバッグ表示。起動の語は `debugtag`）。既定はオフ。
番号は固定（足しても振り直さない）。表の並びは遊ぶ順で、足した番号（31）は並びの途中に入る。名前は `fullgame-flow.md`「主タブと奥の画面」の表の名前。

| 番号 | 画面の名前 | Unity の画面の型 | 設計書の S 番号 |
|---|---|---|---|
| 01 | タイトル | TitleView | — |
| 02 | はじめの紹介 | OpeningView | — |
| 31 | 序章 | PrologueView | — |
| 03 | 開始条件・開始の確認 | FoundingView | — |
| 04 | 稟議・未決箱 | HqProposalView | S01 |
| 05 | 条件プレビュー・差し戻し理由・保留確認 | JudgeView | — |
| 06 | 変更・訂正・事後の稟議書 | AmendView | — |
| 07 | 回覧（机のオーバーレイ） | CirculationView | — |
| 08 | 役員の起案机 | DraftView | — |
| 09 | 社内風景 | OfficeView | S04 |
| 10 | 社員の声・全件／詳細 | VoicesView | — |
| 11 | 人事情報 | HrInfoView | S19 |
| 12 | 人事情報・全社員一覧／個人詳細 | RosterView | — |
| 13 | 人事稟議の候補比較 | CompareView | — |
| 14 | 経営会議 | MeetingController（経営会議の頁） | S06 |
| 15 | 承認のルール | RulesView | — |
| 16 | 取締役会 | BoardView | S08 |
| 17 | 中期経営計画の3案 | PlanView | — |
| 18 | 株主総会 | ShareholdersView | — |
| 19 | 架空国家の地図 | MapView | — |
| 20 | サービスエリア拡大 | AreaView | — |
| 21 | 情報・統計 | InfoView | — |
| 22 | 記録（過去の新聞） | NewspaperView | S03 |
| 24 | 集計中・不成立の通知 | ProgressView | — |
| 26 | 社長室を去る・三択 | LeaveView | — |
| 27 | 最終業績録・エンディング | EndingView | — |
| 28 | 共通メニュー | MenuView | — |
| 29 | 観戦制御 | WatchView | — |
| 30 | 見本の一覧 | GalleryView | — |
