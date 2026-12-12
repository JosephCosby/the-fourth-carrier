# DEC-097 作業 3 詳細設計：合議・決裁・専決

対象は第1段の3型（地域獲得、混雑緩和、資金繰り防衛）の合議、社長4判断、専決、回覧、および取締役会待ちへの接続契約である。束の実行器は作業5（α の範囲は `CommandBundleExecutor`・`GovernanceFlow.RunQuarter` として実装済み。docs/governance/core-proposal-generator.md「α」。専決は `ProposalDelegation.Process`（`GovernanceFlow` が期首に呼び、承認は期末の `RunQuarter` で実行する）で動く。`ProposalDelegatedDecision.Process` は無効のまま、取締役会の投票は後続作業）、取締役会の投票実装は後続作業とする。本書は `docs/governance/ringi-spec.md` を正本とする。未接続機能は有効にしない。

## 境界と共通規則

- 初期規程を生成するときだけ action から影響部署を求める。実行時の合議・中間承認・決裁経路は、現在有効な規程版の編集済み経路だけから解決する。法定確認と機械検証は別タグであり解除不可、任意社内合議は削除可能である。初期規程の「自部署以外」は起案部署を除く規則であり、起案者本人の印を数えない規則とは別に扱う。
- 欠員は同格代替を ID 順に尽くしてから上位を探す。直列・並列・中間承認段を処理し、循環、決裁者欠落、自己決裁、取締役会を代替する経路は拒否する。同格内の専決順位は人物ID昇順（ringi-spec §5.1）で、`GovernanceConstants.SameGradeDelegateOrder = OfficerIdAscending` の一か所だけに置く。
- 混合束の判定額 `D` は束全体の4期正の追加支出・値下げ減収・借入元本・処分簿価を重複なく合算する。全 action 種別の各限度に同じ `D` を比較し、売却・借入収入、値上げ、節約で相殺しない。系列の過去4期分も合算する。
- 取締役会事項なら、社長・専決者の承認だけでは実行許可を作らず `WaitingBoard` にする。重要性基準と取締役会実装が未定・未接続の間は、借入・国債処分を含む資金繰り防衛を保守的に `WaitingBoard` に送り実行不可とする。取締役会待ちは期進行可能である。
- 規程発効、条件確定、期末実行の直前に、現行規程・資格・権限・取締役会要否を再判定する。承認済み未実行案件が取締役会事項になれば停止する。作業5は決議で固定した `(ProposalId, Version, AuthorityAmount, ConditionDigest, AppliedRuleId)` と実行対象を一致照合する。

## 保存モデル

すべて `Carrier.Core.Model`、ブロック名前空間、public field とする。`record struct`、file-scoped namespace、.NET 5以降のAPIは使わない。`GovernanceState` 内へ追加し、`WorldState` のトップレベル field は追加しない。

|型|主な保存内容・不変条件|
|---|---|
|`ProposalDecisionKind`|`None, Approved, ConditionallyApproved, Returned, Rejected, Held, WaitingBoard`。数値は保存契約、追加は末尾だけ。|
|`ProposalDecisionState`|`ProposalId, Version, Kind, DeciderOfficerId, AuthorityAmount, AppliedRuleId, DecidedTick, ReviewPointsSpent, ReasonTemplateId, HardViolationKey, ConditionBaseVersion, BoardApprovalId`。`(ProposalId,Version)` 一意。専決の成立履歴は実行成功まで作らない。|
|`ProposalConsultationSnapshot`|`OfficerId, Error, EffectiveAnalysis, PolicyAlignment, Risk, EmpathyOtherMorale, Score`。人物×系列で初参加時に一度だけ確定し、以後の改訂・再合議で再使用する。|
|`OfficerReviewCapacity`|`OfficerId, Quarter, UsedPoints, MandatoryDebt`。合議・中間承認・決裁・義務的再審査を共通台帳へ計上する。借越は翌期能力から返済する。|
|`ProposalReviewReceipt`|`ProposalId, Version, OfficerId, ReviewStage, Points, IsMandatory`。`(ProposalId,Version,OfficerId,ReviewStage)` 一意で、再送・保存再開の二重課金を防ぐ。|
|`ProposalRevisionState`|`SeriesId, Quarter, ReturnedCount, HeldSinceQuarter, HoldReasonId, HoldMoraleAppliedQuarter, OriginalProposalId`。回数は系列×四半期で3まで。条件反映・分割・改名ではリセットしない。|
|`ConditionSelection`|`ProposalId, Version, ActionId, TargetId, Tenths, Verb`。対象は当該版の実在 action/target に結び、`Tenths` は1..9。|
|`ProposalRewriteResult`|変更束、後続候補、差分、不可理由、基数、`ConditionDigest`。プレビューは保存状態を変更しない。|
|`BoardApprovalState`|`ProposalId, Version, AuthorityAmount, ConditionDigest, AppliedRuleId, Status`。決議固定値と実行対象照合に使う。|
|`CirculationState` / `OpinionState`|閲覧期、異議期限、未閲綴じ、意見の本人・同種・次期1期限定・最新1件・最大±5を保存する。|
|`OfficerCirculationIdle`|`OfficerId, IdleQuarters, LastEvaluatedQuarter`。現行仕様§5.2の `L`。役職者ごとに1件。四半期の境目（期末確定）に前期を一度だけ評価し、閲覧可能な自分の回覧に閲が1件でもあれば0、対象文書なしは据置き、それ以外は+1。`LastEvaluatedQuarter` で再送・保存再開の重複更新を防ぐ。初期値0。`B` は次期からこの値で求める。|
|`ProposalState` への追加|`ConsultationSnapshots, ActionKinds, BaselineVersion, SubjectiveCompanyScore, OriginalProposalId, RevisionStateId, ConditionSelections`。原案・承認版を破壊しない。|

既存 `ConsultationState` は部署別の表示済み印・根拠として残す。上記 snapshot は人物別の固定誤差であり混ぜない。却下時は予約を解除し、同一起因を4期抑止する `RejectionSuppression`（必要度+20、新しい法定期限、方針変更だけ解除）を保存する。

## サービスと入口契約

`ProposalDecisionService` は静的 service とし、入口は `CompleteConsultations`、`DecideByPresident`、`ProcessDelegated`、`PreviewCondition`、`CommitCondition`、`HoldAfterReturnLimit`、`ResumeHeldProposals` とする。全判断入力は `ProposalDecisionRequest` に `ProposalId, ExpectedVersion, ActorEmployeeId, ExpectedOfficerId, ExpectedRole, ExpectedRuleVersion` を持たせ、不一致・現資格なしを拒否する。専決は `ProposalDelegation.Process` が成立させ、専決・社長承認とも実行は期末の `GovernanceFlow.RunQuarter` で行う。

`CompleteConsultations` は有効規程の段を解決し、保存済み snapshot と§3の式で印を作る。各段の初回成功時に必要審査点 `1+floor((Actions.Count-1)/4)` を receipt と能力台帳へ一度だけ記録する。改訂では変更 action・KPI・前提に依存する印だけ失効し、費用・資金変更は財務を必須にする。義務的改訂・再審査は能力不足でも借越して当期内に完了し、通常案件の能力超過とは区別する。

`ProcessDelegated`（現行の専決は `ProposalDelegation.Process`。`ProposalDelegatedDecision.Process` は無効のまま）は依存関係、期限昇順（なしは最後）、改訂優先、案件ID順で処理する。各経路の中間承認者は専決式、合議者は合議式を実行する。`B=min(4,L)*clip(0,3,floor((攻め+野心-慎重)/50))` を `OfficerCirculationIdle.IdleQuarters`（`L`）から求め、専決得点（`ProposalDelegation.Score`）へ足す。限度内の判定は、得点 `< -10` で却下、`>= 0` で承認、ほかは社長へ差し戻し（`ProposalDelegation.Judge`。合議の懸念は判定の条件にしない）。承認は社長承認と同じく期末の `RunQuarter` で実行し、失敗は再決裁へ戻す。回覧はQ+2期開始で未閲を綴じ、正式異議は同一期の変更稟議であり巻戻しではない。

`DecideByPresident`（`Requested` 未指定のときの社長版の判定。専決の限度内の判定は上の `ProposalDelegation.Judge`）は必須合議未完了なら未確定、得点 `< -10` なら却下、ハード違反なら差し戻し、懸念なしで `>=10` なら承認、懸念ありで `>=30` かつ `攻め+B>=70` なら承認、それ以外は差し戻しの順で判定する。留保は懸念に数えない。4回目は条件付き承認・差し戻しを拒否し、承認・却下・明示保留だけを許す。

## 差し戻し・保留・条件

差し戻しは当期中の同期改訂で、理由を実在操作へ変換できなければ無効にする。1回につき1,800起案点を使い、義務的不足は借越する。新版は同じ系列・起因・期限・候補集合・誤差・方針 snapshot を継承し、同じ画面へ新版又は成立案なしを返す。当期の系列回数は社長・専決を合算して3回までである。4回目は自動翌期送りにせず明示保留を選べる。保留は無予約・未実行で期進行可能、翌期は回数0から現在単価・金利・残高・需要で更新し、期限失効、差分、失効印を示す。外部待ち以外は規定の士気低下を一度だけ適用する。

条件は `ConditionSelection(TargetId,Tenths,Verb)` を保存し、`TryRewrite` を純粋関数とする。常に `BaselineVersion` から変換し、束・後続候補・原案/変更後/差分・不可理由を返す。変更量／保有残高／配分を対象ごとに基数として固定し、既存取引単位へ丸める。丸め無変更、空束、最小単位割れ、不可分性、安全・期限違反、全社広告への地域限定を拒否する。広告は増減額を変換し設定値自体を割合倍しない。国債「残して」は保有残高から売却上限を出し、借入への振替は同一束に借入があるときだけ行う。後続候補は今回の予約・自動実行に含めない。第1段の3型について、設備後続非承認、広告減額幅、国債残高、調達不足も検査する。

確定時は現在Stateで再検証し、差分確認後にだけ新版を作る。束又は合議体制が変わる条件確定は1,800点を課金し、再合議・権限・競合・取締役会要否へ送る。プレビュー、選び直し、表示は無料で版、ID、予約、能力、RNGを変えない。

## 規程・取締役会・RNG・保存

規程改定は改定案、取締役会決議結果、発効期、適用版を分離する。保存だけで発効させず、取締役会承認後の次期開始でのみ有効にする。発効時には未決案件を再検証し、新必須段を省略しない。H7試走は保存済み4期候補と固定 snapshot を使い、再生成・実行・乱数消費をしない。同一人物の並列段は同じ能力枠を共有する。後続の取締役会作業の受入検査は、定足数、出席者過半数、利益相反除外、同数否決、同案再抽選禁止を含める。

組織の乱数は既存の `Rng.Draw`（カウンタ方式・`StreamId.Governance`）で、保存する可変 `Rng` は持たない。候補・合議の固定枠は未使用分も導出する。初参加者の誤差は人物×系列で固定枠から一度だけ生成し snapshot に保存する。プレビュー、候補探索、規程試走、保存読込、再送では乱数を消費しない。既存CoreのRNG列を変更しない検査を置く。

旧版は未公開なので、ユーザー裁定により旧セーブの読込・既定値補完・分岐・PostLoadFixup・旧版fixtureは追加しない。Schema 20 と `MinReadableSchemaVersion=20` へ同時に上げる。版20内の `Legacy` は従来どおり #126/#127 を省略して往復・正準ハッシュ不変とする。`Serializer` は全リスト、状態、能力 receipt、改訂・条件、取締役会、回覧、抑止を決定的順序で書読みし、`ValidateFormat` で一意性、参照、遷移、回数、決議固定値を検証する。

## 分割実装と完了の検査

|作業|対象ファイル・上限（1行1メンバー）|完了の検査|
|---|---|---|
|3a 保存契約|`GovernanceState.cs` 180、`Serializer.cs` 130、`SaveFile.cs` 4、保存/状態テスト 80（計394）|schema 20、決裁・回数・receipt・条件・取締役会・回覧・`OfficerCirculationIdle`・抑止の往復と正準バイト列。旧版読込なし、同版Legacy不変。|
|3b 規程・合議|`ProposalDecisionService.cs` 220、`ProposalDecisionServiceTests.cs` 165（計385）|編集済み経路、自部署除外と自己印禁止、同格代替、中間/並列、循環拒否、発効時再検証、合議課金・借越・再送二重課金なし。合議評点の −10／10 の境界で期待する印（賛成・懸念・留保）を固定した検査。|
|3c 判断・条件|`ProposalDecisionService.cs` 170、`ProposalRewrite.cs` 180、テスト 45（計395）|期待版/人物/役職/規程版拒否、1～9割、基数・丸め・空束・全社操作・後続除外、当期3回、4回目拒否、保留翌期復活、却下4期抑止。社長判断の得点 −11／−10、9／10、懸念ありの 29／30 で期待する判断を固定した検査。|
|3d 専決接続|`ProposalDecisionService.cs` 130、`CirculationService.cs` 110、テスト 145（計385）|同格探索、専決の得点境界（−10・0）、`L` の期末評価（閲あり0・対象なし据置き・それ以外+1・重複更新なし）と保存再開後の `L`・`B`・判断の一致、即時実行失敗で履歴なし、回覧Q+2、異議非巻戻し、意見最新1件、取締役会待ち・決議固定値不一致停止。|

共通の受入検査として、列挙順変更・再送・プレビュー反復・改訂中保存再開・複数期進行の前後で、束、履歴、回数、点数、規程版、RNG、正準バイト列を比較する。最終統合では現行仕様§15の20期保存再開リプレイを実行する。

**完了は2段で数える。** 未定値のために入口を止めたまま各作業の検査が通った状態を「無効化状態での完了」、止めた入口を解除して実際に通した状態を「接続完了」とする。最終統合（3d の後）の接続完了には、20期リプレイの中で対象3型それぞれの到達件数が1件以上あり、専決成功・専決の実行失敗・条件改訂・保留からの復活・取締役会待ちの5つを実際に通過したことを検査で確かめることを必須とする。下の「未定値と無効化」の各入口は、解除条件（どの裁定・どの作業で解除するか）と組にして管理する。

## 未定値と無効化

- 未定値の仮置きは `GovernanceConstants` の一か所にだけ置く。`HeadquartersAuthorityLimit=0`（本部長専決なし）、`BoardMaterialityThreshold=0`（資金繰り防衛の借入・国債処分は全件取締役会待ち）とし、裁定時に同所だけを調整する。仮値をモデル、service、テストへ複製しない。
- `U` の保存位置・参照期、TickIndexの四半期境界、対象3型の全 `CommandId`／管轄／依存マッピング、依存順・循環検出の既存接続、取締役会決議接続、完全な非数量差し戻し再構成は未定である。値を推測せず、必要な入口を無効化する。
- 対象3型に必要な未解決事項と、残る19型・22型共通のマッピングは分離して管理する。後者の未定によって第1段3型の検査範囲を偽って広げない。
