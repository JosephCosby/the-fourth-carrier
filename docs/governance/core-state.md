# DEC-097 作業 1 詳細設計：保存可能な組織状態

対象は DEC-097 の第1段（固定の6部署、役職者、3稟議型の土台）だけである。生成、合議、決裁、Tick への束実行は後続作業が書き手となる。本書の状態は、期中で保存しても同じ稟議・会議・ID・乱数結果を復元するための正本である。

## 配置と型

追加ファイルは `src/Carrier.Core/Model/GovernanceState.cs` とする。既存モデルと同じ `Carrier.Core.Model` 名前空間、ブロック名前空間を使う。このファイルには次の public enum / struct / sealed class を置く。すべて public field を使い、プロパティ、`record struct`、file-scoped namespace は使わない。

|型|フィールド（型）|不変条件|
|---|---|---|
|`GovernanceMode`|`Legacy=0`, `Ringi=1`|旧セーブは `Legacy`。`Ringi` だけが `Governance` を読む。|
|`DepartmentKind`|`Sales=0`, `Network=1`, `CustomerCare=2`, `HumanResources=3`, `Finance=4`, `StrategyLegal=5`|第1段は各種別ちょうど1部署。値の並びは固定し、追加は末尾のみ。|
|`OfficerRank`|`SectionChief=0`, `Director=1`, `ExecutiveOfficer=2`|役職はこの3段階だけ。|
|`ProposalStatus`|`Drafted`, `Consulted`, `WaitingPresident`, `WaitingDelegated`, `Approved`, `Executed`, `ReviseAfterCondition`, `Returned`, `Rejected`, `WaitingReDecision`|状態遷移は DEC-097 §1 の図だけを許す。保留・取締役会待ちは決裁の状態（`ProposalDecisionKind` の `Held`・`WaitingBoard`・`core-decision-service.md`）で持ち、`ProposalStatus` には無い。|
|`VoiceKind`|`Overwork`, `Understaffed`, `WorkplaceAging`, `TrainingGap`, `ComplaintFatigue`|同じ部署・拠点・種別の未解決声は1件以下。|
|`SignalKind`|`Indoor`, `Underground`, `Congestion`, `NoService`|`Known=false` の信号は起案根拠にできない。|
|`ProposalKind`|`CoreRegionAcquisition=1`, `LowPriceService=2`, `ValueUpgrade=3`, `CompetitorCounter=4`, `CongestionRelief=7`, `OutOfCoverageExpansion=8`, `ChurnPrevention=10`, `Hire=12`, `Training=13`, `Renewal=14`, `LiquidityDefense=15`, `CapitalRaise=17`, `Promotion=20`|番号は ringi-spec §2.3 の22型番号を保存上も用いる。現行の値は `GovernanceState.cs` が正。|
|`OrganizationEffectKind`|`None=0`, `Hire=1`, `Train=2`, `Appoint=3`, `ChangeAuthority=4`, `Renew=5`|永続形式は後続追加に備える。|
|`DepartmentState`|`int Id`; `DepartmentKind Kind`; `int RegionId`; `int ParentDepartmentId`; `int LeaderOfficerId`; `int EmployeeCount`; `int Morale`; `int RequiredWork`; `int TrainingCoverage`; `int WorkplaceAging`; `int ProposalWorkPoints`; `Money BudgetGuide`|IDは正、地域は全国を `-1`、それ以外は `[0, Dim.Markets)`。`ParentDepartmentId` は0（親なし）または実在部署。評価値は0..100、人数・必要作業・起案点は0以上。|
|`OfficerState`|`int Id`; `int DepartmentId`; `OfficerRank Rank`; `int Analysis`; `int Execution`; `int Coordination`; `int Management`; `int Listening`; `int SalesExpertise`; `int NetworkExpertise`; `int CustomerCareExpertise`; `int HumanResourcesExpertise`; `int FinanceExpertise`; `int StrategyLegalExpertise`; `int Boldness`; `int Optimism`; `int Empathy`; `int Caution`; `int Loyalty`; `int Ambition`; `int Honesty`; `int Diligence`|所属部署は実在、全能力・専門性・性格は0..100。第1段では部署責任者IDの役職者が一意に対応する。|
|`EmployeeVoice`|`int Id`; `int DepartmentId`; `int RegionId`; `VoiceKind Kind`; `TickIndex RaisedTick`; `int Strength`; `int DurationQuarters`; `int UnaddressedQuarters`; `TickIndex AgendaUntilTick`; `int RelatedProposalId`; `int TextTemplateId`|強度0..100、期間は0以上。`AgendaUntilTick.Value==0` は未掲載、`RelatedProposalId==0` は未関連。|
|`CustomerSignal`|`int RegionId`; `SignalKind Kind`; `int Weakness`; `int PreviousDelta`; `int EvidenceKind`; `bool IsEstimated`; `bool IsKnown`|地域は範囲内、弱さ0..100。`IsKnown=false` なら `Weakness=0` とし、`IsEstimated` は表示用に保存する。各地域・種別は1件。|
|`ProposalAction`|`int Sequence`; `int CommandId`; `int Target0`; `int Target1`; `long Quantity`; `Money Amount`; `int RateBp`; `OrganizationEffectKind OrganizationEffect`; `int OrganizationTargetId`|`Sequence` は0から連番。`CommandId==0` は組織施策だけ、`OrganizationEffect==None` は既存コマンドだけ。双方なしは禁止。既存 `ICommand` 自体は格納しない。|
|`ProposalForecast`|`Money CurrentQuarterSpend`; `Money FourQuarterSpend`; `Money FixedCostDelta`; `Money RevenueLoss`; `Money CapitalLocked`; `Money AuthorityAmount`; `int ProfitMarginDeltaBp`; `int ShareDeltaBp`; `int QualityDelta`; `Money CostDelta`; `Money CashFlowDelta`; `int MoraleDelta`; `int Width`; `int AssumptionTemplateId`|金額は符号付き（費用・減収は正の負担額）。幅は0以上。予測値・幅・前提は抽選済みの値を保存し、読込時に再計算しない。|
|`ConsultationState`|`int DepartmentId`; `int OfficerId`; `int Score`; `int Verdict`; `int ConcernTemplateId`; `int EvidenceKey`|部署・役職者は実在。起案者自身の印は入れない。後続の再合議でも同じ観測誤差を使うため、評点を保存する。|
|`ProposalState`|`int Id`; `int SeriesId`; `int Version`; `TickIndex DraftedTick`; `int DrafterOfficerId`; `int LeadDepartmentId`; `List<int> RelatedDepartmentIds`; `ProposalKind Kind`; `int TitleTemplateId`; `int ReasonTemplateId`; `List<int> VoiceIds`; `List<int> ReputationIds`; `int RegionId`; `int SegmentId`; `TickIndex DueTick`; `List<ProposalAction> Actions`; `ProposalForecast Forecast`; `List<ConsultationState> Consultations`; `List<int> ApprovalRouteOfficerIds`; `ProposalStatus Status`; `int ConditionCardId`; `int ReturnReasonCardId`; `int DeciderOfficerId`; `int DecisionReasonTemplateId`; `TickIndex DecidedTick`|ID・系列ID・版は正。関連部署、声、評判、合議、経路はID昇順（ただし `Actions` は `Sequence` 順）。状態に応じて決裁者・決裁期・条件札・差戻し札の有無を検証する。本文は保存しない。|
|`AuthorityRule`|`int Id`; `ProposalKind Kind`; `OfficerRank Rank`; `Money Limit`; `DepartmentKind Jurisdiction`; `int RequiredConsultationMask`; `bool PresidentReserved`; `TickIndex EffectiveFrom`; `TickIndex EffectiveUntil`|IDは正で不変。限度額は0以上、開始<=終了（終了0は無期限）。同じ種別・役職・管轄・有効期が重複しない。|
|`PolicyCard`|`int Id`; `int PolicyKind`; `int RegionId`; `int Strength`; `TickIndex EffectiveTick`; `TickIndex ExpiresTick`|地域は全国 `-1` または範囲内、強さ1..3、発効<=失効。次回生成後は失効させる。|
|`BudgetReservation`|`int ProposalId`; `Money Cash`; `Money Procurement`; `Money DisposalBookValue`; `long ShareAuthorization`|各値は0以上、`ProposalId` は承認済み・未実行の稟議を指す。|
|`DecisionHistory`|`int ProposalId`; `int Version`; `ProposalStatus FinalStatus`; `int DeciderOfficerId`; `Money AuthorityAmount`; `int AuthorityRuleId`; `int ReasonTemplateId`; `TickIndex Tick`; `int ExecutionResult`|履歴は `(ProposalId, Version)` 一意。規程は不変IDで参照し、決裁・実行結果を上書きしない。|
|`MeetingState`|`bool IsConfirmed`; `TickIndex MeetingTick`; `List<int> AgendaVoiceIds`; `List<PolicyCard> ConfirmedPolicies`|`IsConfirmed` のときだけ次回生成に使う。議題IDは昇順、方針強さの合計は6以下。|
|`GovernanceState`|`List<DepartmentState> Departments`; `List<OfficerState> Officers`; `List<EmployeeVoice> Voices`; `List<CustomerSignal> CustomerSignals`; `List<ProposalState> Proposals`; `List<AuthorityRule> AuthorityRules`; `List<PolicyCard> Policies`; `List<DecisionHistory> Decisions`; `List<BudgetReservation> Reservations`; `TickIndex GeneratedThroughTick`; `MeetingState Meeting`; `int NextDepartmentId`; `int NextOfficerId`; `int NextVoiceId`; `int NextProposalId`; `int NextProposalSeriesId`; `int RuleVersion`|全リストはIDまたは定義順に正規化して書く。`tick <= GeneratedThroughTick` の候補生成はスキップし、生成を状態へ反映した直後に同カーソルを更新する。次IDは各集合の最大IDより大きい。`RuleVersion>=1`。|

`RelatedDepartmentIds`、`VoiceIds`、`ReputationIds`、`ApprovalRouteOfficerIds` は保存時に昇順へ正規化する。画面順序を状態・実行順に混入させない。`AuthorityRules` は `Id` 昇順、履歴は `AuthorityRuleId` で参照するため正規化・挿入・削除で参照先を変えない。`ProposalAction.Actions` だけは施策束の意味を持つため `Sequence` 昇順を保つ。

### §1 との対応

|基本設計 §1 の項目|保存先|
|---|---|
|部署（ID、種別、地域、上位、責任者、人数、士気、作業、研修、老朽、起案点、予算）|`DepartmentState` の全フィールド|
|役職者、能力、部署別専門性、性格|`OfficerState` の能力・専門性・性格フィールド|
|社員の声|`EmployeeVoice`|
|顧客信号|`CustomerSignal`|
|稟議、施策束、費用・見込み、合議、決裁経路、状態|`ProposalState`、`ProposalAction`、`ProposalForecast`、`ConsultationState`|
|権限規程|`AuthorityRule`|
|方針札|`PolicyCard` と `MeetingState.ConfirmedPolicies`|
|専決・決裁履歴、予算予約、生成済み期、会議確定、ID採番、ルール版|`DecisionHistory`、`BudgetReservation`、`GeneratedThroughTick`、`MeetingState`、`Next*Id`、`RuleVersion`|
|組織用Rng状態|後述のとおり保存フィールドなし。既存の stateless `Rng.Draw` の入力（`WorldState.MasterSeed`、稟議ID、起案期、purpose、drawIndex）から再現する。|

`ProposalAction` は `ICommand` の閉集合を変更せず、保存可能な命令記述子として置く。後続の束実行器だけが `CommandId` と引数から既存の具象 `ICommand` を復元する。未対応 `CommandId`、未対応 `OrganizationEffect` は生成時に拒否し、読込時に黙って捨てない。

## WorldState、複製、版

`WorldState` には末尾にだけ次の2フィールドを追加する。既存 #1..#125 と欠番 #89 は変更しない。

```csharp
[Field(126, "governance_mode")] public GovernanceMode GovernanceMode;
[Field(127, "governance")] public GovernanceState Governance = new GovernanceState();
```

`WorldState.Clone()` は `Governance.Clone()` を呼ぶ。各 `List<T>` を新規リストにし、入れ子の `ProposalState`、`MeetingState`、各可変 `List<T>` も複製する。値型であっても配列・リスト参照を共有してはならない。

`CreateMinimal` と既存の `Harness_WorldInitProxy` は既定の `Legacy` と空の `GovernanceState` を保つ。新規 Ringi キャンペーンの6部署・役職者初期化は作業2以降の新規ゲーム初期化責務であり、旧モード作成経路に混ぜない。

この追加は既存正準ペイロード末尾への soft 追加。セーブ版は `SaveFile.SchemaVersion`（現在24）で、`MinReadableSchemaVersion` は同値のため旧版は読まない（ユーザー裁定・`core-decision-service.md`）。`PostLoadFixups` は版の範囲ごとに no-op を置く。

## 保存・読込の接続

`src/Carrier.Persistence/Serializer.cs` の `BuildCodecs()` に ID 126、127 を昇順で追加する。126 は `int`、127 は `WriteGovernance` / `ReadGovernance` とする。ただし **Legacy では両セグメントを正準バイト列・field segment から完全に省略する**。従って追加前の Legacy 世界と `ToCanonicalBytes` の出力およびそのハッシュは完全一致し、既存テスト・リプレイ・ゴールデン値を変更しない。`Ringi` だけが両セグメントを出力する。正準順序は次のとおり。

1. `GovernanceMode` を `int` として書く。
2. `GovernanceState` のリストを `Departments`、`Officers`、`Voices`、`CustomerSignals`、`Proposals`、`AuthorityRules`、`Policies`、`Decisions`、`Reservations` の順に書く。各リストは件数 `int`、上記のキー順に正規化した要素を続ける。
3. `GeneratedThroughTick`、`MeetingState`、5本の `Next*Id`、`RuleVersion` を書く。
4. `ProposalState` 内は固定スカラー、IDリスト、`Actions`（`Sequence`順）、`Forecast`、`Consultations`（部署ID順）、承認経路、状態・決裁情報の順とする。
5. `ReadGovernance` は同じ順で空の既定リストへ追加し、最後に形式検証（負の件数、重複ID、列挙値外、範囲外評価値）を行う。参照先・6部署一意性など Ringi 専用の組織構成検証は mode 読込後に `Ringi` のときだけ行う。Legacy の空状態は現行版で Encode/Decode して受け入れる。

`src/Carrier.Persistence/SaveFile.cs` は `SchemaVersion=19`、`PostLoadFixups[19]` を追加する。`src/Carrier.Tests/ManifestAndSerializationTests.cs` のフィールド数・末尾ID・凍結配列（126/127を含む）を更新する。`src/Carrier.Tests/SerializationCoverageTests.cs` の版19レイアウト指紋と `RecordedFingerprints[19]` を更新する。指紋値は実装後に同テストが出力したものを貼り、手計算しない。

`SaveSlots.cs` は `SaveFile.Encode/Decode` を通すだけなので変更しない。セーブヘッダ、圧縮、MAC、原子的書込の形式も変更しない。

## 乱数の分離

既存 `Carrier.Core.Rng.Rng` は可変状態を保存する RNG ではない。`Rng.Draw(masterSeed, stream, key0, key1, key2, purposeId, drawIndex)` のカウンタ方式であり、既存13ストリームの呼出順による「消費」は存在しない。したがって別インスタンスや Rng 状態を `GovernanceState` に持つと既存規約と二重管理になる。

`StreamId` の末尾に `Governance = 13` を追加する。既存0..12の数値・名称・各呼出しは一切変更しない。起案用の鍵は固定する。

```text
stream    = Governance
key0      = proposal series ID
key1      = drafted tick
key2      = proposal kind
purposeId = purpose の固定定数（対象誤認、規模、組合せ、忖度、予測誤差、合議観測等）
drawIndex = 候補内の固定スロット（DrawBelow の再試行だけは既存 Rng が使用）
```

候補列挙は部署ID→型ID→地域→セグメント→起因ID、合議は役職者ID順とする。条件変更・画面の開閉・並び替え・方針札プレビューは `Rng.Draw` を呼ばない。抽選済みの予測値、合議評点、採用済みの対象・施策束は `GovernanceState` に保存するため、読込後に同じ稟議を再抽選しない。これが §1 の「組織用Rng状態」の実現方法である。

## 状態ハッシュ

このリポジトリの状態等価比較は `Serializer.ToCanonicalBytes(WorldState)` で行う。Legacy は #126/#127 を出力しないため既存の保存MAC、`CP-10` 往復比較、`CP-6` clone比較、リプレイ比較とゴールデン値を完全維持する。Ringi は #126/#127 を含むため組織状態も同じ既存比較経路に含まれる。別のハッシュ実装は増やさない。

実装時は `SerializationCoverageTests.CP14_ChangingTheLayout_WithoutBumpingSchemaVersion_Fails` の版19指紋を更新する。さらに専用テストで、同一世界の `Governance.Proposals[0].Version`、`Forecast.Width`、`Meeting.IsConfirmed` のどれかを1つだけ変えると `ToCanonicalBytes` が変わることを確認する。これにより空のcodecや表示専用のハッシュを防ぐ。

## 完了検査

追加先は `src/Carrier.Tests/GovernanceStateTests.cs` とする（既存保存テストの更新は上記のとおり）。テスト名と主張は以下で固定する。

|テスト名|主張|
|---|---|
|`GovernanceState_RoundTrip_MidQuarter_PreservesIdentityVersionAndMeeting`|Ringi状態に非既定の部署、役職者、声、提案（版2）、予約、会議、ID採番を入れ、`SaveFile.Encode/Decode` 後に全値と正準バイト列が一致する。|
|`GovernanceState_RoundTrip_PreservesGovernanceDrawResults`|非既定の `Forecast`、合議評点、施策束を保存読込して一致させる。乱数の再実行を前提にしない。|
|`GovernanceState_Clone_DoesNotShareNestedMutableCollections`|複製側の提案アクション・合議・会議方針を変更しても元の状態が変わらず、clone前後の正準バイト列も当初は同一。|
|`GovernanceState_CanonicalBytes_ChangeForProposalMeetingAndForecast`|稟議版、予測幅、会議確定の各単独変更が別々に正準バイト列へ反映される。|
|`GovernanceState_Serializer_NormalizesUnorderedIdCollections`|異なる挿入順のID集合が同じ正準バイト列になり、施策束だけは `Sequence` 順で保持される。|
|`GovernanceState_InvalidReferenceOrRange_IsRejected`|重複ID、未知部署/役職者参照、評価101、負の件数、壊れた列挙値を読込で拒否する。|
|`GovernanceState_RngKeys_AreIsolatedFromExistingStreams`|追加前後で固定入力の既存 `WorldGen`..`AiBehavior` 13ストリームの値が同一、同じ Governance 鍵は同値、鍵を変えれば別目的として扱われる。|
|`GovernanceState_RngDoesNotDependOnViewOrderOrConditionPreview`|同一の候補を異なる表示順・プレビュー回数で処理しても保存される抽選結果と正準バイト列が一致する。|
|`LegacyMode_SaveLoad_RemainsByteStableAcrossGovernanceAddition`|Legacy世界の正準バイト列全体・ハッシュと、保存読込後の既存ゲーム状態が追加前と同値であることを確認する。Legacy では#126/#127を出力しない。|

既存 `RngTests.Streams_DoNotCollide` の13本固定期待は14本へ更新し、旧13本の明示値が不変である検査を追加する。`CP10`、`CP11`、`CP14`、`CP17`、`CP18`、`SER3`、`CP1`、`CP6` が全て組織状態を母集団へ含めることも、実装時の対象範囲にする。

## 互換言語と規模

`Carrier.Core` の `netstandard2.1` / C# 9 を守る。`record struct`、file-scoped namespace、`required`、target-typed `new`、`ArgumentNullException.ThrowIfNull`、`Math.Clamp`、.NET 5以降専用APIは使用しない。`List<T>`、`Array.Sort`、`BinaryReader` / `BinaryWriter`、明示的な `new List<T>()` を使う。

|ファイル|追加・変更見積り|
|---|---:|
|`src/Carrier.Core/Model/GovernanceState.cs`|190行|
|`src/Carrier.Core/Model/WorldState.cs`|20行|
|`src/Carrier.Core/Rng/Rng.cs`|2行|
|`src/Carrier.Persistence/Serializer.cs`|95行|
|`src/Carrier.Persistence/SaveFile.cs`|3行|
|`src/Carrier.Tests/GovernanceStateTests.cs`|120行|
|既存テスト3ファイル|45行|
|合計|475行|

400行目安を超えるため、実装は2コミットに分割する。第一コミットは Core状態・Clone・Serializer/SaveFile・既存保存テスト（310行以内）、第二コミットは `GovernanceStateTests.cs` とRNG検査（165行以内）。ただし両方が揃うまで作業1は完了扱いにしない。
