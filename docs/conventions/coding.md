# C# と値の置き場

- 型・メソッド・プロパティ・定数は `PascalCase`、引数・ローカルは `camelCase`、非公開フィールドは `_camelCase`、インターフェースは `I` 始まり。型・単位・向きが分かる名を使う（`currentBalanceCu`）。既存名を一律に変えない。
- 主型とファイル名を揃え、関心ごとに置く（`Tick` は進行、`Ledger` は仕訳、`Model` は値と状態）。分割するなら `型.責任.cs`。配置と責任は [コード地図](../code-map.md)。コメントには理由・根拠 ID・非自明な前提だけを書く。
- Core は nullable 有効。欠損を許す契約だけ `?`、境界で検査して `!` で隠さない。Unity ではシーン・UXML・リソースの参照を入口で検査する。通常の不成立は `Try…` や結果型、契約違反は `ArgumentException` など。回復・変換できる境界だけで捕まえ、握りつぶさない。
- Core は計算・状態・型を持ち、Unity 参照・ファイル I/O・表示文字列を持たない。Unity は入力を Core の命令にし、結果を画面で整形する（[表示の規約](format.md)）。Unity 向け Core は `netstandard2.1`／C# 9。`[GameState]` と保存型は指示なしに変えない。

| 値 | 持ち主 |
|---|---|
| プレイヤー設定・シードで変わる値 | 状態の公開口から読む。例: `AppHeader.CompanyName`。固定文字に写さない（`tools/check_hardcode.py` の `VALUES` も更新）。 |
| バランス・制度の調整値 | Core の領域別 `*Params`（例: `EconParams`）。設定で変える必要があれば Core に型付き設定を渡し、読み込みは外側。既定値・単位・有効範囲を型の持ち主に置く。 |
| UI 設定・外観・書式 | プレイヤー設定は `LaunchOptions` 経由。Inspector から差し替えるアセット設定は Unity に置く。外観は [トークン](../ui/tokens.md)、書式は [共通の整形口](format.md)。 |
| 不変の定義・局所的な値 | 単位換算は持ち主の定数。ループ起点や値比較の `0` 等は局所リテラルでよい。設定を読み直す場所や同じ値の定義を増やさない。 |

## 状態と保存

- Unity の進行と世界の所有者は `GameRun`。画面は `ReadWorld` を読み、入力は進行・決裁の入口へ渡す。Core の領域が担当する状態だけを命令の入口で更新する。[状態変更の契約](../core/architecture.md#42-コマンドによる状態変更の一本化)
- 開始時の `MasterSeed` を保持し、Core の乱数は期・対象 ID・用途ごとのキーから導出する。同じ版・種・初期状態・命令列は同じ結果にし、画面の表示順で乱数系列を動かさない。[乱数ストリーム](../core/architecture.md#54-乱数ストリームの管理)
- `Carrier.Persistence.SaveFile` がファイル形式版と状態スキーマ版を持つ。互換範囲の旧版は順に `PostLoadFixups` を通す。破損・未対応版・I/O 失敗は状態を差し替える前に読み込み失敗として返し、元の保存を保持する。UI は理由と戻り先を示す。[保存形式](../core/architecture.md#6-セーブシステム)

### 保存の公開と永続化

- 現行の `SaveFile.WriteAtomic` は同じディレクトリの `.sav.tmp` に全体を書き、`Flush(flushToDisk: true)` して閉じる。上書きは `File.Copy(sav, bak, overwrite: true)` で元の `.sav` を残して `.sav.bak` を作り、`File.Replace(tmp, sav, null, ignoreMetadataErrors: true)` で公開する。新規は `File.Move(tmp, sav)`。原子的に公開する範囲は `.sav` の差し替えで、現行のバックアップのコピーは別操作。失敗は例外で呼び元へ伝わる。`SaveSlots` の通常一覧と読み込みの対象は `.sav`。
- 規約上の要件。書き込みは `SaveFile.WriteAtomic` に集約し、保存要求を直列に処理する。公開まで既存の `.sav` を残す。上書きは同じディレクトリで `File.Replace(tmp, sav, bak, ignoreMetadataErrors: true)` の第 3 引数にバックアップ先を渡し、成功時の `.bak` に直前の完全な保存を保持する。置換が途中で失敗し `.sav` が使えない場合は、検証した `.bak` から復旧できるようにする。対象環境で置換を使えない場合も、既存保存を先に移動・削除する方式は禁止。失敗時は既存世代を保持し、`.tmp` は通常の読み込みや一覧から外す。ネイティブの成功通知とオートセーブの世代整理は公開成功後に行う。
- Unity の対局保存は未実装。`MeetingController.ContinueGame` は同一起動中の `GameRun` に戻る。WebGL の `CarrierPageReload` は予告の既読設定を消した後の再読み込み用で、同期エラーや時間切れでも再読み込みする。
- WebGL の規約上の要件。保存先を `Application.persistentDataPath`（IDBFS）とし、ファイルを公開して閉じてから `FS.syncfs(false, callback)` で IndexedDB へ反映する。エラーなしのコールバックを受けて「保存しました」と表示し、既存世代の整理を許す。整理結果も同期する。同期中は「保存中」、エラー・利用不可は「保存できませんでした」、時間切れは「保存の完了を確認できませんでした」と表示する。プレイ中の状態と既存世代を保持し、理由と再試行・プレイへ戻る操作を示す。同期は重ねず、失敗した公開内容を別の同期に混ぜない。

出典は [File.Replace](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.replace)、[Windows の置換エラー](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-replacefilew)、[Unity 6.3 の persistentDataPath](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/Application-persistentDataPath.html)、[Emscripten の FS.syncfs](https://emscripten.org/docs/api_reference/Filesystem-API.html#FS.syncfs)。

## ログと試験

- 回復・利用者向けの結果への変換を引き受ける境界が、例外と処理名を一度だけ記録する。下位層はエラーを伝え、同じ例外の二重記録やフレームごとのログは避ける。
- 整形口の変更は [数値表示の試験](format.md#試験) に従う。保存の変更は往復、読める旧版の移行、破損・未対応版の拒否も試験する。
- 保存の試験では `crashAfterTmpWrite` で公開前の中断を再現し、書き込み・フラッシュ・置換に容量不足相当の `IOException` を注入する。公開前は `.sav` のバイト列と読み込み結果が同じで、置換失敗時も直前の保存を復旧でき、失敗が伝わり、既存世代が残ることを確かめる。新規失敗では一覧が増えず、再試行で完全な `.sav` を読めること、上書き成功では `.bak` が直前の保存と一致することも見る。
- WebGL の対局保存を実装したら、同じブラウザー・配信 URL で完了表示直後に再読み込みし、新規・上書きの保存を開いて期・シード・状態の一致を確かめる。IndexedDB の書き込みエラーと同期の時間切れを注入し、失敗表示、成功表示が出ず世代整理も行われないこと、既存保存を再読み込み後に開けること、再試行の成功を確かめる。
- 画面変更は [テーマと文字倍率の検収手順](../ui/tokens.md#合否) に従う。閉じて再表示し、購読や押下が二重にならず、一覧に前の行の状態が残らないことを見る。

出典は Microsoft Learn の [識別子](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/identifier-names)、[EditorConfig の命名検査](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/style-rules/naming-rules)、[nullable](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/null-safety/nullable-reference-types)、[例外](https://learn.microsoft.com/en-us/dotnet/standard/exceptions/best-practices-for-exceptions)。
