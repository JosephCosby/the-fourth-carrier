# DEC-097 作業 2 詳細設計：決定的な起案

対象は DEC-097 第1段の起案だけである。生成する型は `CoreRegionAcquisition` (1)、`CongestionRelief` (7)、`LiquidityDefense` (15) の3種に限る。合議、社長決裁、専決、Tickへの束実行、社員増減、残り19型はここでは実装しない。

## 追加する型と責務

追加先はすべて `src/Carrier.Core/Governance/`、ブロック名前空間 `Carrier.Core.Governance` とする。既存の `Carrier.Core.Model.GovernanceState.cs` は変更しない。`ProposalState` など保存モデルは作業1のものをそのまま使う。

|ファイル / 型|メンバー|不変条件・責務|
|---|---|---|
|`ProposalGenerator.cs` / `public static class ProposalGenerator`|`ShareTargetBp=1500`・`ShareCeilingBp=2500`（二段の目標・`ShareNeed`）; フィールド以外は `public static void Generate(WorldState state)`|`GovernanceMode.Ringi` 以外では何もしない。`state.Tick <= GeneratedThroughTick` なら何も作らない。第1段では方針札に目標bpを持たないため、型1の必要度は ringi-spec §2.4 の二段の目標（15%・上限25%）の式による。成功時だけ全生成結果を追加し、最後に `GeneratedThroughTick=state.Tick` とする。|
|同 / `internal struct ProposalCandidate`|`int DepartmentId`, `ProposalKind Kind`, `int RegionId`, `int SegmentId`, `int CauseId`, `int Need`, `int DrafterOfficerId`, `int SubjectiveScore`, `Money StandardSize`, `ProposalAction[] Actions`, `ProposalForecast Forecast`, `int DistortionKind`, `int ReservedSeriesId`|保存しない作業用値。キーは `(DepartmentId, Kind, RegionId, SegmentId, CauseId)` で一意、`Need` は0..100、`Actions` は空でない。`ReservedSeriesId` は列挙済み有効候補に固定する。配列は生成直後だけ使い、`ProposalState.Actions` には `List<ProposalAction>` へコピーする。|
|同 / `private static class GovernanceDrawPurpose`|`const int TargetMisread=1`, `ScaleOversize=2`, `BadMix=3`, `Deference=4`, `ForecastError=5`, `ForecastBias=6`|purpose値は一度定めたら変更・再利用しない。候補が不採用でも各purposeの1 drawを必ず導出する。|
|`StarterTemplates.cs` / `internal static class StarterTemplates`|フィールドなし。`public static bool TryBuild(WorldState state, ProposalCandidate candidate, out ProposalState proposal)`|3型の標準束作成だけを持つ。未実装 `ICommand`、最小発注額未満、法的不能は `false`。採算不良だけでは `false` にしない。|
|同 / `private static class CommandIds`|`const int PlaceCapex=1`, `SetPlanPrice=3`, `SetAdBudget=4`, `DrawOrRepayLoan=8`, `TradeGovBond=12`|`Commands.cs` の `ICommand.CommandId` と同値。列挙値のキャストや `GetHashCode()` で代用しない。|

`ProposalCandidate` は公開APIにも保存形式にも入れない。公開するのは生成済み `GovernanceState.Proposals` だけであり、後続の作業3・5はそこで束と抽選済み予測を読む。

## §1データモデルとの対応

作業2が新設する永続フィールドはない。基本設計 §1 の全項目は作業1の次の正本に置かれ、生成器は太字の項目を書き込む。

|§1項目|型・フィールド|作業2での扱い|
|---|---|---|
|部署（ID、種別、地域、責任者、人数、士気、作業、起案点、予算）|`DepartmentState` の該当全フィールド|**`EmployeeCount`、`Morale`、`ProposalWorkPoints`、`BudgetGuide` を読む。起案ごとに1800点を引く。**|
|役職者、能力、専門性、性格|`OfficerState` の能力・専門性・性格フィールド|**起案者選択、歪み確率、主観得点、予測誤差に使う。**|
|社員の声、顧客信号|`EmployeeVoice`、`CustomerSignal`|第1段では顧客信号の `Congestion` だけを型7の根拠に使う。`IsKnown=false` は候補を作らない。声は作業4まで候補化しない。|
|稟議、施策束、費用・見込み、合議、決裁経路、状態|`ProposalState`、`ProposalAction`、`ProposalForecast`、`ConsultationState`|**型1/7/15の `ProposalState` を `Drafted` で追加する。合議・経路は空のままで作業3が設定する。**|
|権限規程、方針札|`AuthorityRule`、`PolicyCard`、`MeetingState.ConfirmedPolicies`|方針札は選択得点と歪み率の方針圧だけに読む。権限判定は作業3。|
|履歴、予約、生成済み期、会議、ID、ルール版|`DecisionHistory`、`BudgetReservation`、`GeneratedThroughTick`、`MeetingState`、`Next*Id`、`RuleVersion`|**`GeneratedThroughTick`、`NextProposalId`、`NextProposalSeriesId` を更新する。他は変更しない。**|
|組織RNG|`Rng.Draw` の `StreamId.Governance` と `MasterSeed`|保存する可変RNGは存在しない。採用済みの束・予測値を `ProposalState` に保存する。|

## 生成手順

`Generate` は `Ringi` でのみ次の順に実行する。入力は開始時点の `WorldState` のスナップショットであり、候補生成中に新しい提案を根拠として読まない。

1. 各部署に `EmployeeCount * (50 + Morale)` を加算する。繰越上限はこの加算値の2期分。借入・期限案件は第1段に無いため実装しない。
2. 全候補を、部署ID、型ID、地域ID、セグメントID、起因IDの昇順に列挙する。既存の未終結提案と同じ5要素キーは除く。
3. 型ごとに `n` を計算する。型1は全地域・全セグメントを候補にし、地域・セグメントごとの `clip(0,100,(2500-現在シェアbp)/20)` を使う。型7は既知の `CustomerSignal(Congestion).Weakness` を持つ全地域を候補にする。型15は全国候補1件だけで、安全資金不足を `clip(0,100,100*(必要安全資金-使用可能現金)/必要安全資金)` で使う。必要安全資金は営業費用1期分（既存 `AuctionBidding.CashOpexPerTick(state, player)`。1期＝1四半期。年度計画の安全条件と解職経路Cの現金閾値は0.75期分で別・`docs/core/fiscal-plan.md`）、使用可能現金はプレイヤー現金から未実行 `BudgetReservation.Cash` 合計を引いた額の正部分とする。0の候補は作らない。型内の必要度同点は地域ID、次にセグメントIDの小さい順とする。
4. 管轄部署の役職者から、`専門性 + Execution - 現在の起案負荷*10` 最大、同点は役職者ID最小を起案者とする。第1段の負荷はこの呼出しで確定した同役職者の先行候補数であり、列挙順以外に依存しない。
5. `K=max(1, ProposalWorkPoints/1800)`、`X=floor(BudgetGuide*n/(100*K))` を計算し、各コマンドの既存最小単位へ下げる。`d=1+floor(4*n/100)`。標準束を作り、機械的に不可能な候補だけを捨てる。
6. 有効候補には列挙順で `NextProposalSeriesId` から仮の `ReservedSeriesId` を予約する。各候補の固定draw枠から歪み有無・種類・予測誤差を導出し、標準束へ1回だけ適用する。歪み種類の比率は対象誤認30%、規模過大30%、組合せ不良20%、忖度20%とする。3型で該当しない変形はdrawを消費した扱いで束を変えない。
7. 作業点が1800以上ある部署の候補に予測器を掛け（表示の見込み＝`ProposalEstimator.Subjective`。真の予測に ringi-spec §2.4 の b の乗率と ε）、ringi-spec §2.4 の起案得点を付ける（`ProposalGenerator.DraftScore`）。起案得点の降順、同点は候補キー昇順で並べる。残点1800以上の候補を起案し、1件ごとに点を引く。得点の符号では除かない。画面件数で間引かない。採らずに全候補と得点を見る口は `ProposalGenerator.Drafts`。
8. 各採用候補を `ProposalState` へコピーする。`Id=NextProposalId++`、`SeriesId=ReservedSeriesId`、`Version=1`、`DraftedTick=state.Tick`、`Status=Drafted` とする。未採用の予約も消費し、`NextProposalSeriesId` は予約済み候補数だけ進める。生成を終えたら `GeneratedThroughTick` を更新する。

### 第1段の3テンプレート

|型|主管 / 対象|`ProposalAction` の順序|根拠・除外|
|---|---|---|---|
|1 `CoreRegionAcquisition`|営業 / シェア不足の全地域・セグメント|0: `SetPlanPrice`（対象プランを `d`%下げる）、1: `PlaceCapex`（地域・現行世代へ）、2: `SetAdBudget`（全社設定）。設備 rX、広告は既存bpから `a(0.03(1−r)X)` 増（設備と広告の増分の金額換算の和が X）。r は {25,50,75}% を 4 期の真の会社得点で比べて選ぶ（25 と 75 は両方作れるときだけ・同点は 50→75→25・予測器が無いときは 50）。X は広告の最も多い 25% の配分でも増分が 50bp（`MaxAdStepBp`）に収まる大きさまで縮める（型 8 と同じ。売上の小さい序盤にどの配分も 50bp を超え、1 件も組めなかった）|価格、設備、広告がいずれも既存の受理範囲にあるときだけ。広告が全社設定であることは保存済み `Actions` の `SetAdBudget` から表示側が復元する。|
|7 `CongestionRelief`|技術 / 既知の混雑弱さ40以上の全地域|0: `PlaceCapex`（地域・現行世代へX）、1: `SetAdBudget`（全社設定。既存bpから `a(0.03X)` 減）|設備額が最小額以上で、広告が0未満になる候補は作らない。全社広告であることは保存済み `Actions` から復元する。料金による需要抑制の別候補は後続型拡張まで作らない。|
|15 `LiquidityDefense`|財務 / 全国 (`RegionId=-1`, `SegmentId=-1`)|0: `TradeGovBond(IsBuy=false)`（安全資金との差額まで、保有国債額以下）、1: `DrawOrRepayLoan(IsRepay=false)`（残額だけ）|安全資金不足（満了まで 4 期以内の更新料を足した水準で数える。候補の条件と額で同じ）があり、売却又は借入の少なくとも一方が既存上限内で正額。借入が借入枠の残りを超えるときは枠の残りの分だけ借りる（案ごと捨てると、更新料を払えない期に借入の案が出ず免許を失った・通常版の通し s4-a）。この水準（`StarterTemplates.SafeCashLevel`＝営業費用×安全の期数＋更新料）は、候補の条件・額・書き直し（条件付き承認・差し戻し）の資金の検査・社長の頼み（資金）の要否と銀行の話の判定で同じものを使う。借入可能額は既存検証に従い、起案時に確約しない。部署（財務）の作業点が 1 件分に足りなくても起案し、足りない分は次の期以降の作業点から返す（22 型と同じ必須対応。財務の作業点が足りない期が続くと、現金が安全の水準を割ったまま借入の案が出ず、更新料を払えず免許を失って倒産した。設備を伴う稟議（網の獲得・混雑の解消・圏外・価値向上・解約の防止）の額は設備の発注上限までで、実行のときに同時承認の規則 (e) が安全の線までしか現金を使わせないが、営業赤字や返済で割った現金を戻せるのはこの型だけ）。|

`ProposalAction` は既存 `ICommand` を格納しない。第1段の引数符号化は固定する。`PlaceCapex` (1) は `Target0=Market`、`Target1=Gen`、`Amount`、`SetPlanPrice` (3) は `Target0=Market`、`Target1=Segment`、`Amount=Price`、`SetAdBudget` (4) は `RateBp=RevenueBps`、`TradeGovBond` (12) は `Target0=0`（売却）、`Amount`、`DrawOrRepayLoan` (8) は `Target0=0`（借入）、`Amount` とする。`RateBp` は `int` の保存モデルなので、既存広告上限が `Int32.MaxValue` を超えるなら候補を機械的に除外する。作業5の実行器がこの規約から `ICommand` を復元するまで、生成器は `Tick` のコマンドキューを変更しない。

## 歪み、予測、決定性

### 固定計算規約

`X=floor(BudgetGuide.Raw*n/(100*K))` は通貨最小単位で切捨てる。広告の金額換算は `a=floor(3000*X/1000000)` bp、価格幅は `d=1+floor(4*n/100)` % とする。主観得点は `Need*100 + Execution + 専門性 + 方針圧*10/3 - 歪み種別*5` とする（符号付き。Need≥1 なので現行の式では負にならず、負の案は予測器の値を使う得点に替えたときに出る）。この式は第1段の仮で、起案得点の正は ringi-spec §2.4 の式（予測器の値を使い、採算不良の案は得点が負になる）。粗い予測は、`CurrentQuarterSpend=全Action.Amountの正額和`、`FourQuarterSpend=CurrentQuarterSpend*4`、`CapitalLocked=PlaceCapex額和`、`RevenueLoss=0`、`AuthorityAmount=CurrentQuarterSpend`、`ShareDeltaBp=Need/2`、`QualityDelta=CongestionReliefならNeed/4、それ以外0`、`ProfitMarginDeltaBp=-Need/5`、`Width=(100-A)/4` とする。誤差drawは `e=draw%(2*Width+1)-Width`、偏りは `b=(100-A)*(Optimism-50)/100 + Loyalty*policyPressure/(5*3)` を加えて各予測の `ShareDeltaBp` と `ProfitMarginDeltaBp` に反対符号で適用する。整数除算はすべて0方向切捨て、適用後の率は `[-10000,10000]` にクリップする。

### 歪み枠と変形

purpose 1 は発生判定、2 は規模過大、3 は組合せ不良、4 は忖度、5 は予測誤差（下位 1 ビットで ε の向き z＝±1）、6 は予測偏り、7 は欠番（負の案の抽選を廃止）とし、各purposeは必ずdrawIndex 0だけを使う。種類drawは purpose 1 の下位100値で決め、0--29を対象誤認、30--59を規模過大、60--79を組合せ不良、80--99を忖度とする。対象誤認は同種候補を `Need` 昇順、地域ID昇順、セグメントID昇順に並べた下位半分の先頭へ対象を替える。規模過大は設備額・広告bpを150%、価格幅を200%へ切捨て拡大する。組合せ不良は広告の行の設定を標準の設定＋100bp にし（1 件の幅 50bp を組合せ不良に限り超える）、型15では国債売却を先にせず借入額を全額にする。忖度は一致する方針の得点を倍、それ以外の必要度寄与を半減する。型に該当しない変形は抽選済みの無変更とする。変形後に既存コマンド制約を再検証し、不成立なら標準束へ戻す。系列予約と全draw枠は戻さない。

実効分析能力は `A=(2*Analysis+専門性)/3`。方針圧 `policyPressure` は候補に一致する `Meeting.ConfirmedPolicies` の最大 `Strength`（上限3、該当なしは0）。0〜1の割合を3分の1単位の整数（0〜3）で持ち、式の中で3で割る（強さ1・2が0に丸められない）。歪み発生率を整数百分率で、次式を0..100へ丸めずに `clip(5,55, ...)` する。

```text
5 + 30*(100-A)/100 + 15*Optimism/100 + 10*Ambition/100
  + 20*Loyalty*policyPressure/(100*3) - 15*Caution/100
```

発生時は1本の種類drawで30/30/20/20へ振り分ける。規模過大は投資・広告150%、価格幅200%、対象誤認は適用可能対象の下位半分から固定drawで選ぶ。忖度は声・弱点優先を半減、方針一致を倍にする。`Forecast` は既存の副作用なし予測接続口が作業2時点で使える範囲だけを呼び、なければ第1段3型の既存状態から決まる固定の粗い値に限定する。未来Tick・未来RNGを読まない。誤差は `[-(100-A)/4, +(100-A)/4]` の整数範囲から取り、偏り `b=(100-A)*(Optimism-50)/100 + Loyalty*policyPressure/(5*3)` を反映した値と幅を保存する。

すべての乱数は次で導出する。

```text
Rng.Draw((ulong)state.MasterSeed, StreamId.Governance,
         candidate.ReservedSeriesId, state.Tick.Value, (int)candidate.Kind,
         purposeId, drawIndex)
```

`ReservedSeriesId` は採用後の提案IDではなく、5要素キー順で列挙した有効候補に予約した安定な系列IDである。`GetHashCode()`、時刻、Dictionary/HashSetの列挙順は使わない。候補が不採用・歪み非発生でもpurposeごとに同じ固定slotを導出するため、得点での採否が別候補の抽選をずらさない。既存の0..12ストリームを呼ばず、既存ストリームの値も呼出し順も変えない。これを期待draw値との照合に加え、生成器ソースからコメント・文字列を除いた `StreamId.` 参照が `StreamId.Governance` の1件だけである静的検査で固定する。

## 分割実行

期首の起案は `GovernanceFlow.BeginOpenPeriod` が返す仕事の `Step` で小刻みに進められる（WebGL で 1 フレームのメインスレッド占有を約 4ms にする。PL 裁定）。`ProposalGenerationJob` が世界の写しで試しの起案をして予測の要る束を集め、束の予測を `ProposalEstimator.Session` で Tick.Run 1 回ずつ進めて覚え、そろったら本番の `Generate` を覚えた予測で回す。予測は束ごとに独立（同じ写し・同じ派生シード・命令なしの 4 期は共有）なので、作られる稟議は一括と同じ（`ProposalGenerationJobTests`）。世界は最後の 1 歩まで変えない。予測期間の短縮・候補の事前選抜・稟議の間引きはしない。Unity は会議の確定で始め（`GameRun.BeginPendingOpen`）、`GameRunJobRunner` が毎フレーム約 4ms 進め、結果が要る所（`GameRun.OpenPendingPeriod`）で残りを一度に済ませる。

## WorldState・保存・状態ハッシュ

作業2では `WorldState`、`GovernanceState`、`Serializer.cs`、`SaveFile.cs`、`Rng.cs` を変更しない。作業1が末尾に追加済みの `[Field(126)] GovernanceMode` と `[Field(127)] Governance`、schema 19、`StreamId.Governance=13` を前提とする。

- Ringiでは、生成後に変わる `Governance.Departments[*].ProposalWorkPoints`、`Governance.Proposals`、`GeneratedThroughTick`、`NextProposalId`、`NextProposalSeriesId` を既存 `WriteGovernance` が書く。順序は作業1の `Departments`、`Officers`、`Voices`、`CustomerSignals`、`Proposals`、`AuthorityRules`、`Policies`、`Decisions`、`Reservations`、生成期、会議、採番、ルール版のままである。
- 読込は同じ順に `ReadGovernance` が復元し、生成器は既に保存された提案を再抽選しない。`GeneratedThroughTick` が同一Tickの二重起案を防ぐ。
- Legacyでは既存の serializer が126/127を省略する。`Generate` は即時returnするため、正準バイト列、保存MAC、リプレイ、既存RNG列を変えない。
- 作業2でschema版、fixup、旧ペイロードの分岐、移行コードは追加しない。旧版は未公開という前提のためである。作業1の既存Legacy保存読込テストは、旧モードが変化しない退行検査として維持する。
- 状態ハッシュは新設しない。既存の `Serializer.ToCanonicalBytes(WorldState)` がRingiのfield 126/127を含むため、提案束・予測・残作業点・生成済み期の差が既存の同一比較経路で検出される。

## 完了検査

追加テストは `src/Carrier.Tests/ProposalGeneratorTests.cs`（約150行）に置く。フィクスチャは作業1の `GovernanceFixture` を使い、必要な価格・設備・国債・現金だけを明示設定する。各テストは同一seed・同一初期状態を新しく作る。既存 `GovernanceStateTests.cs` のLegacy検査は変更せず実行対象に含める。

|テスト名|主張|
|---|---|
|`ProposalGenerator_GeneratesCoreRegionCongestionAndLiquidityDefenseBundles`|各型が1件ずつ生成され、型1は価格・設備・広告、型7は設備・広告、型15は国債売却・借入の順序付き束になる。未実装操作、無変更コマンド、空束がない。|
|`ProposalGenerator_SameSeedAndState_ProducesSameCanonicalProposalBundle`|同一のseedと状態から2回生成した提案のIDを含む全フィールド、アクション順、予測、残点、正準バイト列が一致する。|
|`ProposalGenerator_UsesGovernanceStream_WithoutChangingExistingStreamValues`|生成前後で既存13ストリームの固定鍵のdraw値が同じ。生成の歪み・誤差はGovernanceだけから導かれ、表示順を変えたフィクスチャでも同じ束になる。|
|`ProposalGenerator_MoreEmployees_CreateMoreProposals_WhenCandidatesRemain`|同じ候補集合で営業部署を18人から90人へ増やすと、追加の有効候補がある限り起案数が増え、点計算が `N*(50+M)` と1800消費に一致する。固定件数上限で間引かれない。|
|`ProposalGenerator_DoesNotDuplicateCandidateKeyOrGenerateTwiceInSameTick`|同一の部署×型×地域×セグメント×起因IDは1件だけで、同じTickの再呼出しでは提案・点・採番が変わらない。|
|`ProposalGenerator_UnknownCongestionSignal_IsNotProposalEvidence`|`IsKnown=false` の混雑信号は候補を作らず、既知の弱さ40未満も型7を作らない。|
|`ProposalGenerator_SkipsMechanicalInvalidButKeepsUnprofitableCandidate`|最小額未満又は既存コマンド制約違反は除外し、予測利益が負だけの候補は残す。|
|`ProposalGenerator_DistortionRate_ByAbilityAndPersonality_OverTenThousandCandidates`|各性格型について、1候補だけを持つ1万通りの `MasterSeed` fixture を生成し、有能・慎重型が10〜15%、標準型が20〜30%、低能力・楽観・忠誠型が40〜55%の歪み抽選率に入ることを検査する。実際の悪案率はここで主張しない。|
|`ProposalGenerator_SavesAndReloadsWithoutRerollingGeneratedProposals`|生成後に `SaveFile.Encode/Decode` して提案束、`Forecast`、残点、生成期、採番と正準バイト列が一致し、再呼出しでも二重起案・再抽選しない。|
|`ProposalGenerator_DescriptionRebuildsFromSavedActionsAfterReload`|型1・7の全社広告説明を `Actions` だけから復元し、保存前後で同じ文字列になる。新しい文章引数保存項目は使わない。|
|`ProposalGenerator_UsesOnlyGovernanceStreamInSource`|コメントと文字列を除去した `ProposalGenerator.cs` の `StreamId.` 参照が `StreamId.Governance` の1件だけである。|
|`LegacyMode_SaveLoad_RemainsByteStableAcrossGovernanceAddition`|既存 `GovernanceStateTests` の同名検査を維持する。Legacyで生成器を呼んでもfield 126/127を含まない正準バイト列と保存読込結果が変わらない。|

率検査の分母は「生成された件数」ではなく、テストが直接作る1万件の安定候補キーである。これにより作業点・候補除外・同一キー除外が分母を偏らせない。境界値をまたぐ浮動小数点は使わず、整数比較だけで判定する。

## 言語・規模

`Carrier.Core` は netstandard2.1 / C# 9で書く。ブロック名前空間、明示型、`new List<T>()` を使い、`record struct`、file-scoped namespace、`required`、target-typed `new`、`Math.Clamp`、.NET 5以降専用APIは使わない。1行1メンバー・Allman形式とし、型やフィールドを詰め書きしない。

|ファイル|追加・変更見積り|
|---|---:|
|`src/Carrier.Core/Governance/ProposalGenerator.cs`|185行|
|`src/Carrier.Core/Governance/StarterTemplates.cs`|85行|
|`src/Carrier.Tests/ProposalGeneratorTests.cs`|150行|
|既存テスト／fixtureの最小差分|25行|
|合計|445行|

400行目安を超えるため、実装は2コミットに分ける。第1コミットは `ProposalGenerator.cs`、`StarterTemplates.cs` と3型・決定性の基本テスト（約290行）。第2コミットは歪み率1万候補、保存再開、Legacy不変の回帰テスト（約155行）。作業2の完了判定は両方が揃った時だけ行う。

## α: 本番の世界で稟議を回す（種類の追加・予測器・束実行器・四半期の確定）

`Tick.Run` は Governance を読まない。稟議は `GovernanceFlow`（Governance/GovernanceFlow.cs）が `Tick.Run` の外側で回す。保存形式（`Serializer`）と `[GameState]` は変えていない。

### 足した種類（`ProposalKind` に 6、合計 9。人事の 4 種 `Hire`・`Training`・`Renewal`・`Promotion` は ringi-spec §12 で後から足して 13。さらに `ExternalHire`（21・ringi-spec §12.1）と下の 18（配当の部分）・22〜28 を足し、`ProposalKind` は全部で 22。27・28 は社長の頼みでだけ起案する・ringi-spec §2.5）

選んだ基準: 標準束が既存の命令（`PlaceCapex`・`SetPlanPrice`・`SetAdBudget`・`TradeGovBond`・`DrawOrRepayLoan`・`ExecuteIpo`）だけで書ける／ringi-spec §2.3 に標準値がある／Unity の見本 8 件と連続する／どの束にも得る物と失う物がある。免許を持たない最小の世界（試験用）では足した種類を候補にしない（`StarterTemplates.IsFullWorld`）。

|Kind|主管|候補と Need|標準束（`ProposalAction` の順序）|
|---|---|---|---|
|2 `LowPriceService`|営業|セグメント 0 のセル。自社料金が競合の平均より `g`%（≥1）高い。Need=min(100, 8g)|0: `SetPlanPrice`（−d%）、1: `SetAdBudget`（`a(0.03X)`）|
|3 `ValueUpgrade`|営業|セグメント 1 のセル。市場の品質が 55 以上 80 未満。Need=min(100, 2(Q−50))|0: `SetPlanPrice`（+d%）、1: `PlaceCapex`（X）|
|4 `CompetitorCounter`|営業|セグメント 2 のセル。自社料金が競合の平均より g%（≥2）高い。Need=min(100, 6g)|0: `SetPlanPrice`（差の半分・上限 5%）、1: `SetAdBudget`（`a(0.03X)`）|
|8 `OutOfCoverageExpansion`|技術|市場の被覆が 80% 未満。Need=100−被覆%（≥20）|0: `PlaceCapex`、1: `SetAdBudget`。配分は型 1 と同じ。X は広告の最も多い 25% でも 50bp に収まる大きさまで縮め（満額の世界で X≤50R÷225・R は前期売上）、設備の枠の 1% の下限は置かない|
|10 `ChurnPrevention`|顧客対応|市場の品質が 70 未満。Need=min(100, 3(70−Q))（≥10）。セグメントは市場内でシェアが最も低い所|0: `SetPlanPrice`（−min(d,2)%）、1: `PlaceCapex`（X）|
|22 `RegulatoryCompliance`|技術（企画法務・財務と合議）|制度対応の設備の部分（ringi-spec §2.3 の 22 型。主管の企画法務の執行役員が決めるので、設備の部分は網を建てる技術が起案する。ロビー活動の部分は通常版の N2）。次のどちらかのとき 1 件。① 有効な免許に、期限まで 8 期以内のまだ満たしていない被覆の義務があり、全国の被覆が目標に届かない ② ユニバーサルサービス指定の地域で義務者になっていて、最低被覆（60%）に余裕 3pt を足した被覆を割った（割ってから起案すると違反まで 2 期・設備の到着も 2 期で間に合わない）。Need=100|0..n: `PlaceCapex`（地域ごと）。額は ① 目標の全国被覆に届く局から今の局と未着の分割を引いた不足（`AiFunds.BaseNeeds` と同じ式）を、指定の地域で義務者でない所を除いた地域に人口の多い順に当て、期限までの残りの期数（未着の 2 期を引き 1 以上）で割る。指定の地域を除くと目標に届かない（更新の後の 90% の段など）ときは、全地域を目標の被覆にそろえ、指定の地域は 63% 以上で入れる ② その地域の 63% に届く不足。敷設停止（制裁の第 4 段）の間は、直すのに要る分（`DeploymentHalt.RemainingCureCapacity`）まで。合計は使用可能現金から、これから払う物（下の箇条・ticks=3。自分の前の発注の残り 3 割・2 割を含む）と安全の線を引いた額まで。前の発注の残りを引かないと、続けて起案した期に 2 件目が 1 件目の未払いを使い、現金が 2 件目の額だけ解職の線を割る（法定の義務は 1 期分の安全資金より先に払う。1 期分を引くと更新の前の期に義務の網が 0 になり、被覆が 60% を割って USO 違反→制裁→次の更新が拒まれた）。立ち上げ期の案の大きさの絞りは当てない。机では先頭に置き、札に義務の期限と目標を書く。部署の作業点が 1 件分に足りなくても起案し、足りない分は次の期以降の作業点から返す（法定の必須対応は削れない・ringi-spec §2.3 の 22）|
|23 `SpectrumAcquisition`|技術（企画法務・財務と合議）|周波数確保（ringi-spec §2.3 の 20 型）。通常の競りで、自社が入札資格を持つロット（`AuctionBidding.IsEligible`）について 2 段で起案する。① 上限: 告知（決済の 8 期前）から決済の 2 期前まで、自社の入札上限 B̄ がそのロットの最低価格に届かないか、告知の次の期（ロットが見える最初の期・決済の 7 期前）に B̄ が推奨上限より低い（前の競りで置いた上限が残っている）とき、推奨上限 B̄*（`AuctionBidding.RecommendedCap`・V̂ は AI と同じ私的価値の式 `AiBidPolicy.PrivateValue` を自社に当てた既定値）が最低価格以上のとき ② 入札: 入札の期（決済の 1 期前）に B̄ が最低価格以上で、まだ入札していないとき。Need=100|① `SetBidCap`（B̄*）② `SubmitBid`（ロット・額＝min(B̄, 入札余力−K_duty, 払える現金)。払える現金＝使用可能現金−これから払う物（下の箇条・ticks=2・同じ期の 22 型の額を含む・営業赤字を数える）−安全の線。決済は入札の期の期末の現金と自分の保証金で払う（現金は期の終わりにしか動かない）。自社は決済の期に命令なしでは借りない（auction.md AUC-8c）ので、入札の期に出ていく分を残さないと決済不能で保証金を失う。決済の期の分割まで数えるのは落札の期の期末に現金を負にしないため、安全の線を残すのは落札で安全条件を割ると年度が未達になり経路 C の議案に進むため（goal-system.md）。払える現金が最低価格を割ると入札の案は出ない（上場の後は 24 型が不足を埋める））。上限と入札を分けるのは、同じ期の命令は期の初めの上限で検査されるため（auction.md AUC-13・AUC-3）。駆け引きは上限を作る 8 期に置き、入札額は正直に上限まで入れる（AUC-14 の注）|
|24 `CapitalIncrease`|財務（企画法務と合議）|増資（stock-market.md §9.2・§9.3）。上場の後、告知中の競りで自社が入札資格を持ち私的価値が最低価格を超えるロット（`SpectrumGap` が数える物）について、入札余力が最低価格＋K_duty（auction.md §2.7.4）に届かないか、払える現金（23 の行）が最低価格に届かないとき（入札上限 B̄ の有無は問わない）、2 段で起案する。① 発行承認枠の付議（有効な枠が無く、ブラックアウトの外）② 枠が効いている間の増資の実行。Need=100|① `ProposeAuthorizedCapital`（株数＝発行済の g_max）② `IssueEquity`（株数＝残枠）。借入は現金と借入枠の和を変えないので入札余力を増やさない。増やせるのは増資と営業 CF だけ（auction.md AUC-31・AUC-14 の注の「増資すれば C_player は増えるが希薄化する」）|
|18 `ShareholderReturn`|財務（企画法務と合議）|配当（ringi-spec §2.3 の 18 型の配当の部分・economy.md §8.1 S4・stock-market.md §8.4・会社法 461 条）。通常版（創業から始めた短縮モードでない世界）だけ。次のすべてのとき、年度の 3 期目の初め（経過 2 期・年度に 1 回。毎期出すと新しい定型になり、期 41 以降の机が値上げの定型になった型の二の舞になる。3 期目がブラックアウトなら、ブラックアウトの外の 4 期目に回す）に 1 件。① 上場の後で、ブラックアウトの外 ② 直近 1 期の純利益が正で、配当の命令が受ける最大額 M（INV-E1 の利回りの上限・分配可能額・現金の最も小さい額。`BusinessEconomy.DividendCapInvE1`・`DistributableAmount`）が正 ③ 払える現金（23 型の行と同じ `PayableCash`）が、設備の発注上限（`Tick.CapexCap`）と配当の額の和以上で、使用可能現金から配当を引いても安全の水準（`SafeCashLevel`・15 型の起案の線）を割らない（払った後も、設備の枠と安全の線が残り、資金繰りの防衛が続けて出ない） ④ 24 型（増資）を今期出さず、競りの入札の期（`SpectrumStep`＝2）でない（競りの入札余力が足りなくて増資するのに、同じ期に配当を払う案は出さない。同時承認の入札の検査は設備の分割しか数えない）。Need=50（法定・競りの 100 より後）|0: `DeclareDividend`（額）。3 案: **配当を出す**＝直近 1 期の純利益×30%（参照プレイ方針 economy.md §10 の R7 の配当性向）と M の小さい額／**増配**＝払える現金が発注上限の 3 倍以上（現金が使われずに貯まっている）のときの案で、額は M（INV-E1 と分配可能額の許す最大）／**温存**＝却下（何も出ない。現金は設備・競り・安全の線に残る）。起案が出すのは前 2 つのどちらか 1 件で（配当の行の `RateBp` の目印で区別）、条件付き承認で額を絞れる（`ProposalRewrite` の削る・残す）。社長が決める（専決にしない・`PresidentReserved`）。額が M を超える稟議は実行しない（Tick が黙って減らす分を、待たせた稟議が書いた額より少なく払わない・`NotExecutableReason`）。見込みの表は、得る物に ROE（払った後の ROE − 今の ROE。直近 4 期の純利益 ÷ 自己資本・年度計画の柱 3 と同じ式。純利益が正なら自己資本が減って上がる。直近 4 期が赤字なら下がり不利。表に「0.1 ポイント未満」と出る 5bp 未満は中立・実測 4〜16bp）、払う物に配当の額（`CapitalLocked` に入れて、設備と同じく 1 年の正味の現金を減らす不利）、内訳に配当の支払い（今期の支出）・配当後の現金・株価（配当落ち）を出す。ROE・配当後の現金・株価は保存の型に持たず、決裁を待つ間（払った後・断った後の稟議は付けない）だけ今の世界から当てる（`ForecastReading.Rows`・`StarterTemplates.ReadDividend`）。株価は価格形成の式が配当を入力に持たない（stock-market.md §3.2・FR-715）ので、払った現金の分だけ自己資本の価値が減って公開ファンダメンタル指標が下がる目安（−配当額÷時価総額）で、配当で株価が上がるとは言わない。自社株買い（買戻し）の部分は起案しない DEFER(D-85)（最低流通比率と上場後ガードの食い違いが先）|
|25 `PriceRevision`|営業|料金の見直し（値上げ）。創業から始めた短縮モードでない世界（通常版）だけ。市場×区分で自社の料金が他社の平均より g%（≥3）低く、加入者がいる所。Need=min(100, 6g)。運用費は物価（GDPI）で上がり、他社は相場 p_ref＝ARPU_base×GDPI に寄せるのに、自社の料金は稟議でしか動かず、長い世界で物価 +55% の間に自社 −8%・他社 +46% となって利益の柱を落とした（通常版の関門・seed 1 p）|0: `SetPlanPrice`（+min(5, ceil(g/2))%）|
|26 `CostReview`|営業（財務と合議）|費用の見直し（広告）。創業から始めた短縮モードでない世界（通常版）だけ。今年度の計画に EBITDA の柱があり、年度の 2 期目の初め（経過 1 期）に、その 1 期を年換算した EBITDA が目標に届かず、広告の率が他社（動いている AI）の広告の率の平均より高いとき（年度に 1 回。毎期出すと、机に出ない部下の決裁で毎期半分ずつ下がり、広告が 0 になった）。Need＝max(20, 100−EBITDA の柱の達成度)。広告費は売上×広告の率で、上げる稟議（1・2・4・8 型）は多いのに下げるのは 7 型だけ（ringi-spec §2.3 の 5 型は起案されない）で、長い世界で広告の売上比が上がり続けた通しほど EBITDA の柱を落として解職された（通常版の関門 pl-f20: 期 120 まで残った 2 通しは 10〜13%・解職された 14 通しのうち 13 は 15〜25%）|0: `SetAdBudget`（率を下げる。幅＝不足を埋める率（年換算の EBITDA の不足÷年換算の売上）と、今の率と他社の平均の差の小さい方（競合並みより下げない。AI は既定の 4% のまま動かさず、自社は上げる稟議で 15〜25% まで上がっていた）、50bp 以上）。見込みはほかの型と同じく予測器の 4 期の差で、広告費の節約と、ブランド（economy.md §4.3）が下がって減る加入者・売上を含む（下げればシェアは下がる）。床を競合並みの率に置くのは、ブランドが 1 に張り付く額（economy.md §4.3）に自社が届かず（7 通しの推定で A/Ā は最大 2.0）、張り付きの上だけを削る床では 26 型が出ないため|
|27 `AdIncrease`|営業（営業・財務と合議）|社長の頼みだけ（ringi-spec §2.5）。期首の候補にしない|0: `SetAdBudget`（＋⌊50×規模÷150⌋bp・`AdBudgetMaxBps` まで）|
|28 `LoanRepayment`|財務|社長の頼みだけ（ringi-spec §2.5）。借入残高が正で、使える現金が安全の水準を上回るとき|0: `DrawOrRepayLoan`（返済。額＝min(借入残高, 使える現金−`SafeCashLevel`)）|
|17 `CapitalRaise`|財務|未上場・申請中でない・営業 CF の 4 期合計が正・`IpoWiring.Propose` が受理する。株数=`MinPublicShares`+1000|0: `ExecuteIpo`（`Quantity`=株数）|

- `d=1+floor(4*Need/100)`。`X=BudgetGuide*Need/(100*K)`（K は起案可能件数）。実装は `StarterTemplates.BuildAlpha`・`BuildCapitalRaise`、候補は `ProposalGenerator.Alpha.cs`。
- ringi-spec §2.3 との差: 広告は §2.3 の `a(0.3X)`（#1・#7）／`a(X)`（#2・#4）／`a(0.2X)`（#8）を、`a(0.03X)`（#1・#7・#2・#4）・`a(0.02X)`（#8）にした。広告は全社の永続設定で、`0.3X` だと 1 件で売上の 10% を超え、承認を重ねると営業 CF が負になって `CapexCap` が尽きる（8 期の承認・却下の交互操作で実測）。1 件の増減は `StarterTemplates.MaxAdStepBp`（50bp）で頭打ちにする。#2 の「品質不足なら設備案必須」は品質不足の信号が Core に無いので置かない。#3 の「低所得向けの誤選択」は歪みの対象誤認が担う。
- 足した種類は地域ごとに起案し、地域だけ違う似た案は `BundleSimilar` が 1 件の束にまとめる（基準は ringi-spec §2.2）。束の候補は `ProposalCandidate.Members` に地域ごとの候補を持ち、`StarterTemplates.BuildBundle` が地域ごとの標準の命令をつなぐ。束の地域は命令から `ProposalGenerator.BundleRegions` で読む（保存の型は変えない）。同じ種類・同じ地域・同じ客層の未終結案がある地域は起案しない。期末の実行（`GovernanceFlow.RunQuarter`）は、命令が 1 本でも拒否された稟議を外して期を回し直す（束ごと全部か無し）。
- 広告の増減は `a(Y)=floor(10000Y/前期売上)` bp（`StarterTemplates.AdDelta`）。前期売上が読めない世界は従来の `3000bp/百万` の換算。広告の `ProposalAction.Quantity` に起案時点の広告予算を残す（同時承認の合算に使う）。
- 22 型は同時承認の中で先に設備の枠を取る（`GovernanceFlow.BuildPlan`・economy.md の規則 CS-3）。
- これから払う物（`StarterTemplates.DueWithin`）は、今の期から ticks 期のうちに出ていく現金。発注済みの設備の分割（50/30/20%）、同じ期に一緒に出る設備の分割、借入の返済予定（借入残高まで）、営業 CF の赤字（直近 1 期 × ticks。数える型だけ）、入札済みで決済の前の落札代金（入札額 − 拘束済みの保証金）、不正の罰（返金・制裁金・期末の現金から取られる）を足す。承認済みで未実行の稟議は予約として使用可能現金が引くので含めない。安全の線（`StarterTemplates.SafetyLine`）は解職の線（営業費用の 0.75 期分・goal-system.md の安全条件）と更新料の取り置きの和。営業費用は年度の判定（AnnualReview の経路 C）と同じ直近 1 期の実績（`Sr.C6`）で数え、実績の無い始まりの期だけ見込みの単位費用（`CashOpexPerTick`）で数える（見込みは実績より 2〜3 割高く、払える現金が最低価格をわずかに割って入札の案が出ない期があった・scratch/normal-handover/audit-1209.md の k35）。22 型は ticks=3（自分の前の発注を払い切るまで・営業赤字は数えない。赤字の穴埋めは 15 型の借入の仕事）、23・24 型は ticks=2（決済の期の分割まで・営業赤字を数える・同じ期の 22 型の額を含む）で数える。
- 満了まで 4 期以内の自社の免許の更新料（LIC-6・`StarterTemplates.RenewalReserve`）は安全資金に足す（資金繰りの防衛の起案と 22 型の額の上限。22 型・23 型・24 型と同時承認の規則 (e) は 0.75 期分の線に足す）。更新は満了のティックに審査され、現金が更新料に届かないと断られて免許を失う。
- 案の `PlaceCapex` の世代は、今の世代から下へ、自社が敷設できる免許を持つ最も新しい世代（AI と同じ・`economy.md` §8.1.2 の 2・`StarterTemplates.CapexGen`）。今の世代で作ると、世代交代の後に新しい世代の免許を持たない自社の設備の案が全部「機械的に不可」になり、机が空になった。
- ユニバーサルサービス指定の地域（`UsoRules.Designate`）で被覆が 5% 未満の間は、22 型のほかの案（1・3・8・10 型）に、その地域の設備を入れない。5% を超えると REG-7 の義務者になり、60% に届かないまま 2 期で違反になって制裁が進む（創業の会社は網の案が少しずつ地方に入り、期 5 に違反した）。指定の地域に入るのは、その地域の 60% に届く額を出す 22 型か、通常版の N2 で足す参入の案だけ。
- 足さなかった型と理由: #5・#6（屋内・地下の評判。信号は CustomerSignalAdapter が作るが、詳細品質が無く 100−品質の推定しか無い）／#9・#13・#14（組織施策 `Org:` が Core に無い・世代切替）／#11・#12（`SetWageIndex` と組織）／#16 の国債売却の部分・#19・#21（優先度が低い・法定順序が要る。#16 の返済の部分は 28 型）／#18 の自社株買いの部分（買戻しの 4 期 2% 上限と増資との往復の拒否・最低流通比率の食い違いが先・DEFER(D-85)。配当の部分は上の 18 型）／#22 のロビー活動の部分（選挙の時機が要る）。#7 混雑緩和は `CustomerSignalAdapter` の混雑の信号（弱さ 40 以上）で候補が出る。#17 は未上場の IPO だけ（`IssueEquity` は β）。Unity の旧い固定の稟議 006（#11）・008（#9）は Core に無い施策を含むので落とした。

### 機械的に不可の判定

`StarterTemplates.IsMechanicallyValid` は、`Tick.Run` が実際に拒否する条件を命令ごとに写す（免許の無い最小の世界では従来の判定だけ）。

|命令|受理条件（出典）|
|---|---|
|`PlaceCapex`|対象世代の免許があり敷設停止（第 4 段）でない（`Licensing.CanDeployGeneration`・Tick.cs:288-294）／額 ≤ `CapexCap`（Tick.cs:297）。`NotExecutableReason` は、有効な免許があるのに敷設を許されない物を `Halt`、免許が無い物を `License`、上限超えを `CapexCap` と分ける（取り下げの理由と画面の文が事実と合うように・ringi-spec §4.4）|
|`SetPlanPrice`|価格 > 0／V セグ（セグメント 2）は `PriceCapRules.IsPriceAllowed`（現行価格がすでに上限を越え、変更後も越える案は不可。Tick.cs:586-600）／#4 は現行価格からの変化が ±5% 以内|
|`SetAdBudget`|0 ≤ 率 ≤ `AdBudgetMaxBps`（Tick.cs:295）|
|`DrawOrRepayLoan`|借入: 0 < 額 ≤ `Undrawn`／金融資産 ≤ `CovenantCap`（Tick.cs:485-500）。返済（28 型）: 0 < 額 ≤ 借入残高|
|`TradeGovBond`（売却）|額 ≤ 国債簿価（Tick.cs:502）|
|`ExecuteIpo`|`IpoWiring.Propose` が `Accepted`（IPO-2・ブラックアウト外・申請中でない。IPO-1 は上場期に検査される）|

検証は 4 か所: 標準束の作成時・歪み後（不正なら標準束へ戻す）・`ProposalRewrite` の改訂後・`GovernanceFlow` の実行直前（世界が変わって無効になった古い稟議は `Returned`・理由 `ReasonNotExecutable`）。#4 の ±5% は歪み（規模過大の値下げ幅 2 倍）の後でも守られ、守れない歪みは標準束へ戻る。

### 予測器（`ProposalEstimator`・`IProposalEstimator`）

- 方式: `MasterSeed` を派生値（`ForecastSeed`）に替えた世界の写しで、束を実行した場合としない場合の 4 期（`Horizon`）先の差を取る。両方とも同じ派生シードなので差は束の効果だけになる。通常のシードで実際に起きる将来（選挙・規制・事件）は漏れない。ringi-spec §2.4 の「固定外生条件」からの変更は、別の乱数列での先読みである。予測器の中心は、同じ派生シードの世界でその束だけを実行した 4 期の結果と一致し、通常のシードの将来とは一致しない（`Estimator_IsPure_Deterministic_AndMatchesDerivedSeedRun`）。
- 呼ぶのは歪みの適用後・採用の前（`ProposalGenerator.Generate(state, estimator)` が作業点のある部署の全候補に掛け、その見込みで得点を付ける）と `ProposalRewrite.TryRewrite`。歪みの抽選は予測器から切り離してある。重さは 1 期 約 16 候補で 200〜490ms（.NET 8・デスクトップ。採用分だけだった頃は 60〜137ms）。ベースライン（命令なし）の 4 期は 1 回の `Estimate` で全提案が共有する。
- 返す欄（新しい欄は足していない）:

|`ProposalForecast` の欄|予測器の値|向き|
|---|---|---|
|`ShareDeltaBp`|束の範囲（地域・セグメントが決まっていればそのセル、無ければ全社）の自社シェアの 4 期後の差（bp）|正が有利|
|`QualityDelta`|同じ範囲の品質指数の差（点・四捨五入）|正が有利|
|`ProfitMarginDeltaBp`|4 期の営業利益 / 営業収益の差（bp）|正が有利|
|`CashFlowDelta`|4 期の営業 CF の合計の差|正が有利|
|`RevenueLoss`|ベースラインの 4 期の営業収益 − 束の 4 期の営業収益（正が減収）|負が有利|
|`CostDelta`|4 期の営業費用の合計の差|負が有利|
|`FixedCostDelta`|4 期末の（現金 + 未使用借入枠）の差（現金余力。名称と違う転用）|正が有利|
|`MoraleDelta`|人事の稟議（採用・研修・職場の更新）だけ: 期の確定と同じ順で部署の期ごとの変化（`OrganizationStep`）も 4 期回し、対象部署の士気の差（点）。ほかの型は 0（54 点の 102）|正が有利|

負債・資本の変化は欄が無いので出さない（取れなかった）。支出（`CurrentQuarterSpend` ほか）は束から従来どおり。
- 机の表の行は `ForecastReading` が欄から作る（ringi-spec §2.4 の末尾）。`FixedCostDelta` は起案得点に使い、机には出さない。人事の稟議の得る物（採用の人数・研修・職場の更新）は表の行 `PeopleGain` で出す。
- 型の行に見込みの式は書かない。机に出る見込みは予測器の値で、束に付ける `BaseForecast` は予測器の無い世界の粗い値（作業点の無い部署の候補は起案されない）。
- 表示する見込みは、予測器の値に起案者の誤差と偏り（`Forecast` の `e+b`）を足した物（`ProposalEstimator.Shown`）。`Width` は起案者の分析能力で決まる。単独の見込みは「他の案を実行しない場合」の値で、同時承認の合算の再予測は β の範囲。
- 条件付き承認・差し戻しの後は、新しい束の真の予測に、原案の「表示 − 真」の差を足す（`Reforecast`。誤差と偏りは再抽選しない）。プレビュー・失敗した確定は世界を変えない。
- 性能（Release）: 提案 N 件で `Tick.Run` は 4+4N 回。N=5 のとき 1 回 0.61ms・期首の起案（目安額の更新＋起案＋予測）は中央値 15.5ms・最大 25.7ms（目安 300ms 以内）。WebGL は 3〜5 倍遅い見込みでブラウザでの受入は Unity の発注で行う。

### 一長一短

種類ごとの便益と負担（真の予測の欄）:

|Kind|便益（正の欄）|負担|
|---|---|---|
|1|シェア|支出（設備・広告）・利益率|
|2|シェア|支出（広告）・利益率・現金余力|
|3|品質（設備）|シェアの減（値上げ）・支出・利益率|
|4|シェア|支出（広告）・利益率|
|7|品質|支出・利益率|
|8|シェア・品質|支出・利益率・現金余力|
|10|シェア・品質|支出・現金余力|
|15|現金余力|利息（利益率・営業 CF）|
|17|現金余力|費用（IPO 費用）|

検査（人事の稟議〈採用・研修・職場の更新〉は得る物が部署の人数・研修・老朽で 5 軸の外なので①②の外）: ① 採用した提案の真の予測に、有利な欄（シェア・品質・営業 CF・現金余力・利益率のどれかが正）が 1 つ以上あり、不利な欄（いずれかが負、または支出が正）が 1 つ以上ある。② 同じ期に出る提案のペアで、一方が他方を全指標で上回るペアの比率。指標の有利方向は正（シェア・品質・営業 CF・現金余力・利益率）、許容幅 ε 以内は同値、比較期間は 4 期、ε は 1 点相当（ringi-spec §2.4 の 10 点相当の 1/10: シェア 5bp・品質 1・営業 CF と現金余力は前期売上の 0.1%・利益率 10bp）。分母は期ごとのペア数の合計。

### 束実行器と四半期の確定

- `CommandBundleExecutor`（`IProposalBundleExecutor`）: `ProposalAction.CommandId` と引数から具象の `ICommand` を束全体で先に復元し、全部できたときだけ待ち行列に積む。`TryExecute` が true でも `Status` は変えない。CommandId の対応表は `GovernanceConstants.CommandId*` の 1 か所。引数の符号化: `PlaceCapex`＝Target0 市場・Target1 世代・Amount／`SetPlanPrice`＝Target0 市場・Target1 セグメント・Amount／`SetAdBudget`＝RateBp（Quantity は起案時点の広告予算）／`DrawOrRepayLoan`＝Amount（借入）／`TradeGovBond`＝Amount（売却）／`ExecuteIpo`＝Quantity（公開株数）。
- `GovernanceFlow.OpenPeriod(s)`: 起案の目安額を現在の `CapexCap` から取り直し（`GovernanceBootstrap.RefreshBudgetGuides`）、予測器つきで `ProposalGenerator.Generate` を呼ぶ。ゲームの始まりと、助走の後の期首に呼ぶ。
- `GovernanceFlow.RunQuarter(s, extraCommands) → TickResult`: `s` は変えない。(1) 決裁が `Approved`（取締役会待ちでない）の稟議を承認の順（決裁の期・案件 ID）に命令へ変え、(2) 同時承認の規則で採否を決め、(3) `Tick.Run(s, 命令 + extraCommands)`、(4) 拒否された命令を含む稟議は `Returned`（`ReturnReasonCardId` に理由）、全部受理されれば `Executed`、(5) 予約を解放し `Decisions` に履歴を足し、(6) 返す世界（`Next`）に次の期の稟議を作る。保存してよいのは `RunQuarter` の前か後。途中で例外が出ても `s` は変わらない。
- 同時承認の規則: (a) 承認の順に設備を足し、累計が `CapexCap` を越える稟議だけを実行しない（`ReasonBudgetExceeded`。後の小さい稟議は収まれば実行する）／(b) `SetAdBudget` は各稟議の「起案時点からの差」（`RateBp − Quantity`）を現在の広告予算に足した 1 本にまとめる／(c) 同じ（市場, セグメント）の `SetPlanPrice` は最初の 1 本だけ（`ReasonConflict`）／(d) 入札（`SubmitBid`）を実行する期は、22 型の後に 22 型以外の設備を承認の順に足し、払える現金（この期に実行する設備を同じ期の設備として数え直し、使用可能現金の代わりに、この期の承認に入っていない稟議（取締役会待ちなど）の予約だけを引いた現金で数える）が入札額を割る稟議は実行しない（`ReasonKeptCashForBid`=8「入札の資金を残し見送った」）。22 型を実行した後の払える現金が入札額を割るときは入札を実行しない（`ReasonBidUnfunded`=9「入札額に現金が足りなかった」。払えない入札で保証金を失い 20 期の資格停止を受けるより、その競りを見送る。割る元は 22 型のほか、承認に入っていない稟議の予約・これから払う物・安全の線もある）。入札が払えるかは、実際に実行する 22 型の額で決める（承認した 22 型が予算超過で戻る期に、払える入札まで落とさない）。実行する稟議の予約は全部外す（設備は同じ期の設備として数え直す。設備以外の予約は広告などの営業費用の見込みで、営業 CF と二重になり入札を落とした）。(e) 立ち上げ期（CS-1 の期・`FoundingStart.InLaunchGrace`）の外で 22 型以外の設備を足すたびに、現金（規則 (d) と同じく、この期の承認に入っていない稟議の予約だけを引く）から、これから払う物（ticks=3・この期に実行する設備の累計を同じ期の設備として数え、3 回の分割を払い切るまで・営業赤字を数える）と安全の線（満了まで 4 期以内の更新料を含む）を引いた額が負になる稟議は実行しない（`ReasonBudgetExceeded`。`CapexCap` は営業 CF の 2 倍だけで現金を見ず、借入枠が尽きた期に承認した設備が現金を負にして倒産した・seed 5・23・25 m。22 型は額を起案のときに同じ線で縮めているので外す）。立ち上げ期は `CapexCap` が現金と借入枠の和なので当てない。実行前の問い合わせは `GovernanceFlow.PreviewQuarter(s)`（稟議ごとの実行される／されない＋理由）。
- 理由コード（`ReasonNotExecutable`=4、`ReasonRejectedByTick`=3、`ReasonBoardRejected`=5 ほか）で `Returned` になった稟議は、同じ種類・場所の再起案を妨げない。
- 取締役会待ち: `GovernanceFlow.ResolveBoard(s, proposalId, approved)`。対象は決裁の種別が `WaitingBoard` の稟議だけ。出る現金は社長の承認（`ProposalPresidentDecision.Approve`）の時点で予約する（借入・国債売却は入る現金なので予約しない）。`true` は `Approved` に戻す（実行は次の `RunQuarter`。予約が無いときだけ足す）、`false` は `Returned`（`ReasonBoardRejected`）にして予約を取り消す。対象でない稟議・無い案件・2 回目の呼び出しは世界を変えず `DecisionOutcome.InvalidStatus`／`NotFound` を返す。`Tick` は進めない。まだ `WaitingBoard` の稟議は `RunQuarter` が実行せず次期へ持ち越す。議決の履歴・投票は作らない。
- 決裁の入口は既存の `ProposalDecisionService.DecideByPresident`（`ProposalDecisionRequest.Requested` に `Approved`・`Rejected`・`Returned`）。条件付き承認は `CommitCondition` の 1 札（`ConditionSelection`: `ActionId`・`TargetId`・`Tenths` 1〜9・`Verb`）。動詞は `Keep`（n/10 に絞る）・`Cut`（n/10 を減らす）・`Postpone`/`Advance`（設備を 2 期に分ける）・`Narrow`（全社操作への地域限定は不可）・`KeepHoldings`（国債を残して借入に振り替える）。Unity が出す条件との対応は Unity の発注で決める。

### 測定（`scratch/dec097/unityroom/gov-alpha/`）

固定の操作シナリオ（各期、出た提案を奇数番目は承認・偶数番目は却下）で 50 シード × 8 期（400 期）:

|項目|結果|
|---|---|
|新規に起案される件数 / 期|最小 4・中央 5・最大 6（平均 5.15）。4 件 67 期・5 件 207 期・6 件 126 期|
|画面に残る未終結件数 / 期首|新規と同じ（前の期の案は全部終結している）|
|種類の内訳（2059 件）|1:459・2:400・3:392・4:199・8:400・10:209（7・15・17 は出なかった）|
|真の予測に便益の欄が無い提案|1 件 / 2059|
|同じ期のペアで他方を全指標で上回る比率|313 / 4362 = 7.2%|
|標準の額が `CapexCap` に占める割合（設備を含む提案の中央値）|#3 20%・#8 9%・#1 5%・#10 5%（倍率 3 の狙いは 10〜35% だが届いたのは #3 だけ。目安額の倍率を上げると承認の積み上げで `CapexCap` が尽きる。8 部署への組み直しと起案得点の変更より前の測定なので、50 シード × 16 期で取り直す）|
