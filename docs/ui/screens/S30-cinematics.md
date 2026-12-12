# S30 演出（3D の場面・会見・式典）

この文書は今の作りの写しで、決め直しは別に行う。

写したコード: 096c9170

- コードの場所は `unity/CarrierMock/Assets/UI/` からの相対（例 `Ending/PressConferenceMovie.cs:46`）。Core は `src/Carrier.Core/` からの相対。
- 値は「定数名 値」で書く。式から出した値は「（算出）」と付ける。読めなかった所は「未確認」。
- 画面は 960×540 基準。吹き出しの位置は 960×540 の座標（左・上・幅）。
- 台詞は全文を写さず、行数・話し手・最初の 1 文だけ書く。
- 台詞の進め方は全演出で同じ（`Common/ScenePace.cs`）: 台詞は 1 字ずつ出す（`ScenePace.CharMilliseconds` 50ms）。出ている途中に押すと、その台詞が最後まで一度に出る（`FinishIfTyping`）。出終わったら右下に印（続きは「▶」・最後の台詞は「×」・`MakeMark`）が出て、押すと次の台詞へ進む（最後は閉じる）。押さない限り次へは進まない（時間では進めない）。印は出終わるまで見えない（場所は取る）。`BeatSeconds` 5 は、会見の前に秘書の返事を見せる間だけに使う。選ぶ物（来客への答え・16 期の分かれ道の窓・書面決議の窓）だけは選ぶまで待つ。
- 画面の ID は画面設計書の書式に合わせず、演出ごとの節にする（共通部品の見た目は部品設計書に従い、ここでは定義しない）。

## 1. 記者会見（自主公表）

### 出る条件
- 秘書を呼ぶ → 「数字の相談」→「自分から公表する」を選び、`Misconduct.Take(world, Disclose)` が成功したあと、秘書の返事を 5 秒（`ScenePace.BeatSeconds`）見せてから始まる（`Hq/SecretaryTalk.Misconduct.cs:112-113`・`:242-258`）。選択肢が出るかは Core の `Misconduct.Options` が決める（`:112` の `IsEnabled`）。出る条件の中身は未確認。
- 呼び出しは host に付けた 5 秒の予約から `PressConferenceMovie.Play(_host, onDone)`（`Hq/SecretaryTalk.Misconduct.cs:258`）。onDone は、秘書の会話の層が予約したときと同じなら `Close()`（秘書を閉じて机へ・`:257`・`:258`）。待つ間に秘書を閉じても会見は始まる（予約は秘書の吹き出しでなく host に付く・`:253`）。
- 撮影の口: 起動の語 `debugscene=press` がタイトルの上に会見を出し、終わったらタイトルへ（`Meeting/MeetingController.cs:254-258`）。
- 始めない条件: host が null・再生していない・`PressConferenceMovie.Busy`・`IpoCeremonyMovie.Busy` のいずれか（`Ending/PressConferenceMovie.cs:46`）。そのときは何も出さず done を呼ぶ。

### 遊ぶ人の最後の操作
- 秘書の会話で「自分から公表する」を押す（上の呼び出し元）。選ぶと秘書の返事（「承知しました。すべて止めて、記者会見の準備をさせます。」）だけが会話に出て（選べる物は出さず、「最初に戻る」も足さない・`_atRoot = true`・`:255-256`）、5 秒後にその上へ会見の層が重なる。ほかの手（公表以外）は従来どおり返事と「ほかの相談」を出す（`:246-250`）。

### 流れ（`Ending/PressConferenceMovie.cs`）
段の順は `Cover → Prepare → Reveal → Intro → Apology → Bow → Flash → BowHold → Question → Exit → Uncover`（`:27`）。

| 段 | 内容 | 進み方・秒数 |
|---|---|---|
| Cover | 暗転 | `FadeSeconds` 0.4。色の役 16 個（`--press-*`・`PressRoomPalette`）が読めるまで暗転のまま待ち、`PrepareTimeout` 5 を超えたら終了（`:121-129`） |
| Prepare | 社名の看板の絵（`CeremonyText.PressBackdrop(AppHeader.CompanyName, …)`）を作り、会場を組んで引きで 1 回描く | 絵が `Ready` になるまで待ち、`PrepareTimeout` 5 で終了（`:130-143`） |
| Reveal | 晴れる | `FadeSeconds` 0.4 |
| Intro | 司会 1 行「ただいまより、記者会見を始めます。」（2 行表示）。引き（`:147`） | 1 字ずつ出し、出終わった後の押しで次へ（`Press`・`Advance`）。印は「▶」 |
| Apology | 社長 1 行「このたびは、多大なご迷惑とご心配をおかけしました。」（3 行表示）。寄りへ切り替え（`:209`） | 同じく押しで次へ。印は「▶」 |
| Bow | 吹き出しを消し、二人（朝倉・水野）がお辞儀。寄りで毎コマ描き直す | `BowSeconds` 0.6（SmoothStep）。お辞儀の絵がある人は `bow >= BowSwap`（0.15）で絵を替える。無い人は `BowDegrees` -12 の傾きと `BowDrop` 0.32 の沈み（`:149-166`） |
| Flash | 全面の白い明滅 | `FlashCount` 2 回・`FlashInterval` 0.65・1 回の長さ `FlashSeconds` 0.09・濃さ `FlashOpacity` 0.12（`:167-173`）。字は出ない |
| BowHold | 頭を下げたまま止める | `BowHoldSeconds` 1.6 で記者の質問へ（`:179-182`）。待ちを縮める入力は無い |
| Question | 立ち姿に戻し、引きへ切り返して記者 1 行「いつから知っていたんですか。」（`:226-239`） | 1 字ずつ出し、出終わった後の押しで Exit へ。印は「×」。`QuestionMinSeconds` 0.6 の守りで、質問が出て 0.6 秒の間の押しでは閉じない（`Advance`） |
| Exit → Uncover | 暗転して会場を放し、晴れて終わり | `FadeSeconds` 0.4 ずつ |

- 台詞の間は遊ぶ人の押しで決まる。押さない間の動きの時間（算出: `BowSeconds` 0.6 + `FlashCount` × `FlashInterval` 1.3 + `BowHoldSeconds` 1.6（お辞儀のまま押せば待たずに記者の質問へ）+ `FadeSeconds` 0.4 × 2）は 4.3 秒。Cover・Prepare・Reveal は含めない。

- 台詞の話し手と文の出どころ: 3 行とも定数（`Intro`・`Apology`・`Question`・`:22-24`）。Core の値は読まない。話し手の名札は「司会」「記者」と `RestSceneScript.PresidentTag`（「朝倉 透｜社長（あなた）」）。
- 押しの受け: 全面の層の `PointerUpEvent` が `Press` を呼び（押しは下の画面へ通さない）、送り中なら最後まで出し、出終わっていれば `Advance` で進む。吹き出しの右下に印（Question は「×」・ほかは「▶」）を足し、出終わるまで隠す（`Speak`）。

### 会場の作り（`Room3D/PressRoomBuilder.cs`）
- 広間: `HallWidth` 10・`HallDepth` 11・`HallHeight` 3.8（m・試作用の寸法。寸法の規格は不明とコメントにある）。中心の床が原点で +Z が登壇者側。
- 登壇側: 背景パネル `BackdropWidth` 6 × `BackdropHeight` 2.8（`BackdropZ` 4.3・社名の絵を貼る）。長机 `TableWidth` 4.2・`TableHeight` 1.0・`TableDepth` 0.6（`TableZ` 3.45）。布を床まで垂らして腰から下を隠す。左に演台（`LecternX` -3.7）。
- 登壇者: 朝倉（x -0.85）と水野（x +0.85）の人の板（`meeting-person-asakura`・`meeting-person-mizuno`・`PersonX` 0.85・`PersonZ` 3.85）。板の縮尺 `PlateMeter` 0.0011・あごの行 `ChinRow` 470・`ChinY` 1.45。厚みは白い影絵を `BackLayers` 6 枚・`BackStep` 0.005 ずつ後ろへ重ねる。お辞儀の絵（`meeting-person-<鍵>-bow`）があれば使い、無ければ傾きに戻す（`:230-236`）。
- マイク: 一人の前に 5 本の束（`MicOffsets` 5 本・`MicPitch` 35・`MicConverge` 60）。局の札は 4 色（`--press-flag-a`〜`d`）。
- 記者席: 3 列 × 2 机 × 2 席（`Rows` 3・`DeskColumns` 2・`SeatsPerDesk` 2）。4 席に 1 席空ける（`EmptySeatEvery` 4）ので座る記者は 9 人。服の色は 3 色を順に回す。机にノート PC。
- テレビカメラ: 記者席の後ろの壁際の台（`RiserHeight` 0.3・`RiserZ` -3.5）に 5 台の三脚と撮り手（`CameraSpots` 5 か所）。
- 光: `LightPower` 1.05（影つき）・`FillPower` 0.5・`ShadowStrength` 0.45。
- 色: 役のトークン（`Tokens.uss` の `.paint-press-room`）から読む（`PressRoomPalette.Bind`・16 個）。
- 描き方: 960×540 の RenderTexture（`Room3D/PressRoomView.cs:7`・`PressRoomView.Width` は `IpoCeremonyView.Width` 960・Height 540）。`RoomRough`（`RoomRoughStyle.Ceremony`）の引き・寄りの 2 姿勢を LUT に取り、お辞儀の間だけ毎コマ描き直す（`PressRoomView.cs:17-38`・`:40-66`）。描画層は式典の `IpoCeremonyBuilder.RoomLayer` を借りる（式典と同時に出さない）。

### カメラの視点と画角
| 姿勢 | 位置 | 注視点 | 画角 | 使う段 |
|---|---|---|---|---|
| 引き `PressShot.Wide` | `WideEye` (-3.6, 2.2, -5.3) | `WideLook` (0.3, 1.3, 3.8) | `WideFov` 26 | 司会（Intro）・記者の質問（Question） |
| 寄り `PressShot.President` | `CloseEye` (0, 1.45, 1.0) | `CloseLook` (0, 1.5, 3.85) | `CloseFov` 34 | 社長の謝罪・お辞儀・明滅・BowHold |

- `Near` 0.05・`Far` 30（`PressRoomBuilder.cs:Aim`）。引きは後ろの左の隅から斜めに、左手前にカメラの列の端・奥に登壇者。寄りは正面の目の高さで二人を画面の高さの 6 割ほどに（コメント）。

### 吹き出しと名札の置き方（`PressConferenceMovie.cs:19-21`・`:241-275`）
- 社長の言葉: `BubbleLeft` 24・`BubbleTop` 330・`BubbleWidth` 360。尾なし（左下）。
- 司会・記者: `CaptionLeft` 584・`CaptionTop` 356・`BubbleWidth` 360。尾なし（右下の机の前）。
- 名札は吹き出しの上（`SpeechGap` 6）。部品は `hq3d-name-tag`・`hq3d-speech`・`hq3d-speech-text`（本社の場面と共通）。

### 飛ばし方・既読
- 右上の「スキップ」（`SkipLeft` 852・`SkipTop` 12・`SkipWidth` 92・`SkipHeight` 36）。最初の 1 言（`Speak`）から `Exit` まで出て、`PlayerPrefs` の `press-conference-seen`（`LaunchOptions.GetInt`）が 0 のあいだ（初回）は出ない（`:70`・`:273`・`:284`）。押すと暗転して終わる（`Exit`）。
- 既読: 記者の質問まで進んだとき（`_sawQuestion`）の終了処理で `press-conference-seen` を 1 にする（`:306`）。

### 終わった後の行き先（onDone）
- `Complete()` が層を外し、会場と字の絵を放して done を 1 回呼ぶ（`:296-310`）。ゲームからの呼び出しの done は、秘書の層が会見の前と同じなら `Close()` で秘書を閉じ、机へ戻る（`Hq/SecretaryTalk.Misconduct.cs:258`）。撮影の口では `OpenTitle`。

### 描けないときの代わり
- 層が外れた・例外・色が読めない・字の絵が作れない・会場が描けない・5 秒の待ちを超えた、のどれでも `Complete()` で会見を飛ばして done へ（`:102-111`・`:125-127`・`:133`・`:192`）。始められない例外のときも飛ばして done（`:58-63`）。
- お辞儀の絵が無い人は傾きと沈みで代用（`:155-162`）。ラフ画が組めない・描けないときは通常描画（`PressRoomView.cs:49-55`）。

### 根拠
- 会場: 虎の巻 `press-conference-venue.md`（`:6`）。カメラの列: https://eventspartner.com.sg/?p=58989 ・ https://videographynetwork.ce21.com/venue-instructions・ユーザーの答え 4c309223（`PressRoomBuilder.cs`）。引きと寄りの構図: 下絵 A・B・ユーザーの答え 06f2045b・657ea8c8（「人が小さすぎる」「下半身が無いのがバレる」「マイクが少ない」）。お辞儀の絵: ユーザーの答え 06f2045b。75b06bdc（「記者が雑」「ペラペラ」「マイクが雑」・ト書きを出さない）。マイクの向き: c7b0ae75・dab02724（Terra terra-v4・v6）。社長の吹き出しの位置: be6afc99。お辞儀の見せ方: Terra の検収 A-01（`:12`）。層の取り扱い: review.md P1-1・P1-2・P2-1（`:123`・`:136`・`:213`）。
- 根拠なし（コードに出典が無い）: 3 行の台詞の中身・秒数の定数（`FadeSeconds`・`BowSeconds`・`BowHoldSeconds`・`FlashOpacity` ほか）・スキップを初回に出さない決め。
- `docs/showcase/rationale.md`: 会見そのものの行は無い。台詞の進め方（会見を含む・1 字ずつ出して押すと進む）は 21 行「演出の台詞の進め方」。根拠は遊ぶ人の速さで進める資料（GAG・XAG 116）。1 字 0.05 秒を決める資料は無いと同じ行にある。

## 2. 本社の部屋の場面（人事の発令・敗北の去り際・上場の申請・年次表彰・故障や照会や是正命令の知らせ・競り）

台本は `Hq/RestSceneScript.cs`、流し手は `Hq/HqRoomScene.cs`。場面の種類は `Kind { Hire, Apply, Leave, Award, VisitBank, VisitOffer, VisitConsult, VisitWhistle, Incident, Auction }`（`RestSceneScript.cs:12`）。来客の 4 種は節 3。

### 出る条件
共通の止め方（`HqRoomScene.Play`・`Hq/HqRoomScene.cs:62-70`）: scene が null・`Busy`・host が null・再生していない・`ChairWarning.RequestedOff`（起動の語 `cutin=off`・`Common/ChairWarning.cs:16`）・場面の人の板が無い（`PersonReady`・`:92-98`）のどれかなら、何も出さず done を呼ぶ。

| 場面 | 出す条件（呼び出し元） | 1 期に 1 回 |
|---|---|---|
| 人事の発令 Hire | 閉じた期に実行された稟議の行（`GameRun.ProposalResults`）で `AppointeeKey` が有り、その人の板（`meeting-person-<鍵>`）がある最初の 1 人だけ（`RestSceneScript.cs:217-219`） | `Take(Kind.Hire, row.PeriodNumber)` |
| 上場の申請 Apply | 実行された行が `IsIpo` で、Core の `IpoApplyTick` が立っている（`:220-221`） | `Take(Kind.Apply, row.PeriodNumber)` |
| 故障・照会・是正命令の知らせ Incident | 閉じた期の出来事（`GameRun.LastEvents`）に `MinorEventRaised`（Failure・RegulatoryInquiry）か、自社の免許の `LawEvent.CorrectionOrder` がある（`:157-200`・`:202-203`）。同じ文は 1 回だけ | `Take(Kind.Incident, GameRun.LastResultPeriod)` |
| 競り Auction | 閉じた期の出来事に `AuctionEvent.AuctionResult` か `AuctionUnsold` がある（`:187-194`・`:204-205`） | `Take(Kind.Auction, GameRun.LastResultPeriod)` |
| 敗北の去り際 Leave | 解職が可決されて終わった（`GameRun.EndedBy == Dismissed`）とき（`Meeting/MeetingController.cs:546-549`） | なし（終わりは 1 回） |
| 年次表彰 Award | 新聞を開く前に、自社が受賞した年度末の号（`NewspaperView.SelfAwardsForScene()` が非 null）（`MeetingController.cs:1903-1905`・`RestSceneScript.cs:227-232`） | `Take(Kind.Award, GameRun.LastResultPeriod)` |

- Hire・Apply・Incident・Auction は期首にまとめて流す。順は「故障等の知らせ → 競り → 人事 → 上場の申請」（`AddNewsScenes` が Incident・Auction の順、続けて `AfterPeriod` が行ごとに Hire・Apply、`:210-224`）。呼び出しは `MeetingController.StartNextPeriodScreens`（`MeetingController.cs:497-505`・`GameRun.ScreensReset` が `:223`）で、期の切り替えの幕が止まるまで `PeriodTransition.RollDelaySeconds` 0.20 + `RollSeconds` 0.40 + `HoldSeconds` 0.25（算出 0.85 秒）待ってから `RestSceneScript.PlayAll`（`RestSceneScript.cs:344-352`）。
- 「その期は流した」は `PlayedPeriod`（種類ごとの期）に静的に覚え、開き直しても繰り返さない。保存はしない。ゲームのやり直しで消える（`GameRun.cs:318`・`RestSceneScript.cs:55-67`）。

### 遊ぶ人の最後の操作
- Hire・Apply・Incident・Auction: 取締役会の下の帯の主ボタン「N年度 第M四半期へ」を押し、期の切り替えの幕が出た後（`Board/BoardView.cs:1509-1531`・`Board/BoardMainInput.cs:22-26`）。
- Leave: 取締役会の「採決に入る」で解職が可決された後（節 5）。
- Award: 経営会議から新聞へ進む（`MeetingController.cs:153`・`OpenNewspaper`）。

### 流れ
`HqRoomScene` の共通（`Hq/HqRoomScene.cs`）:
1. 暗転（`FadeIn` 0.4。呼び元がすでに真っ暗な `fromBlack` のときは 0.05 秒待つだけ・期首の 4 場面と去り際が `fromBlack`）→ 暗い間に本社の部屋へ人の板を替えて 1 回描く（1〜2 秒かかるとコメント）→ 0.4 秒で晴れて 1 言目（`:127-147`）。
2. 1 言ごとに、出した所で `Sfx.Cue.Click` を鳴らし、台詞を 1 字ずつ出す（`ScenePace.Begin`）。層の押し（`Press`）は、送り中なら最後まで出し、出終わっていれば次の 1 言へ進む。最後の 1 言の後の押しで終わりへ移る（答えを並べる場面は下の「答え」へ）。
3. 話し手の人の板が替わるとき（`beat.PersonKey` が今と違う）は 0.4 秒で暗くし、描きの置き場を作り直して 0.4 秒で晴らす（`:197-211`）。
4. 最後の 1 言の後、`Door` が真の場面（Leave だけ）は扉の音（`Sfx.Cue.Door`）を鳴らし、`FadeOut` 0.4 で暗くして `Complete`（`End`・`:266-279`）。

場面ごとの台詞（話し手は `Beat.Tag`・文の出どころは Core の値のみ。額は言わない・`RestSceneScript.cs:5-9`）:

| 場面 | 行 | 話し手と最初の 1 文 | 文の出どころ |
|---|---|---|---|
| Hire | 2 | 社長「{名}さん、{部署}の課長を頼む。」（部長の増員は「{名}さん、部長を任せる。」）→ 本人の返事。本人は取締役でなければ役職を添えない | 実行された稟議の行（`AppointeeKey`・`AppointeeName`・`AppointeeDepartment`・`AppointeeExternal`）。人の名は `PersonRoster.NameOf` |
| Apply | 2 | 水野（取締役）「上場の申請書を、{取引所}へ出したよ。」→「審査の結果が出るまで、待とう。」 | 取引所の名は `CeremonyText.Exchange`（`MapRegions.Areas[0]` から） |
| Leave | 3 | 久世（議長）「{期}の取締役会は、君の解職を可決した。」→ 社長「…分かりました。荷物をまとめます。」→ 久世「これまでの歩みは、記録に残る。」 | 期の名は `GameRun.LabelOf(GameRun.EndPeriodNumber)` |
| Award | 2 | 榎本（取締役）「「{賞名}」を受賞したと、連絡が来たよ。」（複数なら「ほか N 件」）→ 社長の一言 | 賞の名と社長の一言は `NewspaperView.SelfAwardsForScene()` |
| Incident | 報せの数 + 1（報せごとに榎本 1 行）+ 社長 1 行 | 榎本「前の期、{地域}で自社の設備が故障しました。」／「{地域}について、当局から照会が来ています。」／「自社の免許について、当局から是正命令が出ています。」。続けて効き目の行（「このままだと、2四半期のうちに…」・是正命令は「猶予の{n}四半期のうちに直らなければ、過料が科されます。」）。最後に社長「分かった。知らせてくれてありがとう。」 | 地域名は `WorldNames.Market`・効き目は `NewsBriefs.Effect`（新聞の短信と同じ）・猶予は `CorrectionOrder.GraceTicks` |
| Auction | 4 | 榎本「周波数オークションの結果が出ました。」→ 落札・不成立・他社落札の 2 行（他社名は `WorldNames.Company`）→ 社長「落札できたか。よくやった。」／「そうか。分かった。」 | `AuctionResult`・`AuctionUnsold`（`Concentration.SlotOf`） |

### 部屋の作り・カメラ
- 場面の部屋は本社の部屋（`HqProposalView.Room3D`・`UI/Room3D/HqRoomView.cs`）。`HqProposalView.EnsureRoom3D()` が無ければ組む（`Hq/HqProposalView.cs:2479`）。各場面は専用の会場を作らず、本社の部屋の人の板を場面の人の板（`meeting-person-<鍵>`）に替える（鍵が null の場面は久世のまま・`HqRoomScene.cs:149-167`）。
- 絵は 54 コマの最後（`HqRoomView.FrameCount - 1`）を 1 枚だけ描く（`HqRoomScene.cs:160`）。コマ数は `CameraStartFrame` 26 + `MotionFrames` 24 + `YawDelayFrames` 4 = 54（`HqRoomView.cs:35-40`）。最後のコマのカメラは `HqPreset.P2`（`CamY` 1.3・`Pitch` 5・`Fov` 50・`HqRoomBuilder.cs:17`）に横向き `YawMaxDegrees` 6.5（`HqRoomView.Default` = `new HqMotion(38f, 6.5f)`・`HqRoomView.cs:72`・`:430-442`）。引きと寄りの切り替えは無い（1 場面 1 視点）。
- 部屋の中の物（机・窓・掛け軸ほか）の中身は未確認（`HqRoomBuilder.cs` を読んでいない）。

### 吹き出しと名札の置き方（`HqRoomScene.cs:212-257`）
- 話し手が絵の中にいる（`Beat.Tail` 真）: `Place(_bubble, 128, 140, 360)`（名札の下に吹き出し・尾つき・`:250`）。
- 社長（絵の外から話す・`Tail` 偽）: `Place(_bubble, 40, 350, 360)`（左下・尾なし・`:251`）。
- 台詞は `HqProposalView.Sentences` で文に分け、`WrapLinesFor` で幅 `DismissalSpeechTextWidth` 336・字 `DismissalSpeechFontPx` 23 に折る（`Hq/HqProposalView.cs:45-46`）。台詞の行は 1 吹き出し 4 行まで・1 行全角 12 字（`RestSceneScript.cs:9`）。
- 続きの印は台詞が出終わるまで隠し、出終わったら右下に「▶」（最後は「×」。答えを並べる場面の最後の 1 言は印なしで答えを並べる）。名札の字は `Beat.Tag`（取締役は「名前｜取締役」・議長は `ChairTag`「久世 修｜議長」・社長は `PresidentTag`）。

### 飛ばし方・既読
- 右上の「スキップ」（左 852・上 12・幅 92・高さ 36・`HqRoomScene.cs:118`）。`Scene.Skippable` が真のときだけ出る（`:253`）。押すと文字送りを止め、吹き出しを消し、`SkipFade` 0.3 で暗くして終える（`Skip`）。
- `Skippable` の値: Hire・Apply・Incident・Auction・Award は「このゲームで前に同じ種類を流したか」（`Take` の `seenBefore`・2 回目から出る）。Leave は常に真（`RestSceneScript.cs:114`）。
- スキップの押しは `StopPropagation` で下の層へ通さない（`:120-121`）。

### 終わった後の行き先（onDone）
- 期首の 4 場面: `RestSceneScript.PlayAll` の次の場面、全部済んだら `StartNextPeriodScreensNow`（次の期の本社を開く・`MeetingController.cs:507-`）。2 つ目からは前の場面の暗転から入る（`fromBlack` 真・`RestSceneScript.cs:351`）。
- Leave: `OpenLeaveAfterDismissal`（敗北の三択・`LeaveView`・`MeetingController.cs:549`・`:631-636`）。
- Award: `ShowNewspaper`（`MeetingController.cs:1905`）。
- `Complete` は暗いまま部屋を放し（人の板を久世に戻す・共有の部屋なら背景をコマ 0 へ・`ReleaseRoom` `:340-355`）、done を呼んでから 0.4 秒で晴らす。done は 1 回だけ（`:294-314`）。

### 描けないときの代わり
- 部屋が描けない・人の板が無い・例外は、その場面を出さず done へ（`:66-70`・`:139-143`・`:162-166`）。呼び元の代わりの 2D は来客だけが持つ（節 3）。ほかは場面なしでそのまま次へ進む。

### 根拠
- コードの出典: 吹き出しの部品は議長の場面と同じ・23px は判断 20261125-800b7382（`HqRoomScene.cs:212`）。社長を絵の外から話させる位置はユーザー指摘 2026-11-26（`:213`）。幕の秒の目安は `b3-transition-timing.md`（`:13`）。取締役に役職を添える: Terra の検収 A-08（`RestSceneScript.cs:74`）。榎本が授与を伝える: `characters.md`・`awards-ceremony.md`（`:117`）。競りの文: `auction.md` AUC-15・AUC-16・AUC-17・FR-205（`:138-139`）。放置の効き目の言い方: 新聞の短信（`NewsBriefs.Of`・`:148-150`）。
- 根拠なし（コードに出典が無い）: `HqRoomScene` の `FadeIn`・`FadeOut` 0.4 と吹き出しの座標（128,140）・（40,350）の値そのもの・Hire・Apply・Leave の台詞の中身。
- `docs/showcase/rationale.md`: 見出し「## 本社の部屋の場面 4 つ（人事の発令・敗北の去り際・上場の申請と審査・年次表彰の授与）」（`rationale.md:1034`・行 1039〜1045）。故障・照会・是正命令・競りの場面に当たる行は未確認（見出しは 4 場面のみ）。台詞の進め方（1 字ずつ出して押すと進む）は 21 行「演出の台詞の進め方」（本社の部屋の場面を含む）。

## 3. 来客（取引先や財務部長の誘い・営業部長の相談・内部通報）と銀行の担当

### 出る条件
- 秘書の最初の問いに「来客の用件」が足されるのは、`VisitLines`（受ける・断る・通報の扱い・隠し方の 10 行。銀行の担当は含まない）のどれかが `Misconduct.Options` で有効なとき（`Hq/SecretaryTalk.Misconduct.cs:87-93`）。
- 押した後 `Visit()` が、有効な選択肢から来客の種類を決める（`:136-160`・`VisitKindOf` `:163-170`）。優先順は 急な誘い（`TakeOffer`→`VisitOffer`）→ 部長の相談（`ConsultPush`→`VisitConsult`）→ 内部通報（`WhistleAccept`→`VisitWhistle`）。銀行の担当は秘書の来客の用件に出ない（下の「銀行の担当」）。どれも無い（疑いの知らせだけ）ときは場面にしない（`:141-145`・`:162`）。
- Core 側で来客が有効なのは、その期の `VisitKind` と `VisitTick` が一致しているとき（`Governance/Misconduct.cs:165`・`:168`）。来客の種類と詳細の決まり方（確率など）は未確認。
- 場面を出す共通の止め方は節 2 と同じ（`HqRoomScene.Play` の条件・来客の板は `SeatTable.OutsideKeys`）。

### 遊ぶ人の最後の操作
- 本社の机の右上の「秘書を呼ぶ」→「来客の用件」を押す（`Hq/SecretaryTalk.Misconduct.cs:91`）。撮影の入口は節 8。

### 流れ
- `RestSceneScript.Visit(kind, detail, skippable)`（`Hq/RestSceneScript.cs:268-316`）の台本を `HqRoomScene.Play(_host, scene, …, answers: answers)` で流す（`SecretaryTalk.Misconduct.cs:150-159`）。流し方は節 2 と同じ（暗転 → 部屋 → 1 字ずつ出して押すと進む・`fromBlack` なし・暗転は 0.4 秒）。最後の 1 言が出終わったら下の「答え」を並べる。
- `detail` は 銀行なら `Misconduct.BankReason`（1 格付けが上がった・2 報告の利益が伸びた）、急な誘いなら `Misconduct.OfferKind`（`SecretaryTalk.Misconduct.cs:149`）。

| 場面 | 行 | 話し手・最初の 1 文 | 文の出どころ |
|---|---|---|---|
| 急な誘い VisitOffer | 4（最後は社長） | 来客「社長、少しだけお時間を。」（財務部長・営業部長は「社長、今期の数字のことで、ご相談が。」）→「表に出せない話ですが、今期の数字が作れます。」→ 手の中身の 1 行（`OfferLine`・7 種＋既定）→ 社長「…話を聞こう。」 | `OfferKind`。来客は `OfferVisitor`: A1 前倒しは営業部長 `miyamoto`、A2 引当金・A3 資産計上・A7 損失移しは財務部長 `kobayashi`、そのほかは取引先 `visit-client`（`RestSceneScript.cs:242-248`） |
| 営業部長の相談 VisitConsult | 3（最後は社長） | 営業部長（`miyamoto`）「社長、今期の売上があと少し足りません。」→「まだ納めていない来期の売上を、今期に入れられませんか。」→ 社長「…どうするか考える。」 | 定数の台詞（Core の値は読まない） |
| 内部通報 VisitWhistle | 2 | 法務室長（`seo`）「社長、法務に社員から内部通報が届きました。」→「どう扱うか、ご判断ください。」。社長の返事は無い | 定数の台詞 |

### 銀行の担当（期の始めの場面）
- 秘書の来客の用件ではなく、設備の故障の知らせと同じ期の始めの場面（`RestSceneScript.AddBankScene`・`AfterPeriod` の最後・知らせ・人事・上場の申請の後）。取締役会の「次の四半期へ」→ 期の幕 → 場面 → 本社。Core の来訪（`MisconductVisit.Bank`）が有効なときだけ出る（裏の手の状態に関わらない・`misconduct.md` §10）。場面は期ごとに 1 回（`Take(Kind.VisitBank, 期)`）。
- 台本は `RestSceneScript.Visit(Kind.VisitBank, BankReason, …)`。銀行の担当（`visit-bank`）の 3 言・社長の返事は無い: 決算の良さと保証協会なしで借りられる額（受けた後の借入の稟議と同じ式の目安・「〇〇ドルほどまで」）を客の得として持ちかけ、ノルマは口に出さない。借りるなら「持ち帰って稟議にかけさせていただきます」と言う（銀行の中の格付けは客に言わないので、きっかけに関わらず決算の話から入る）
- 最後の 1 言の後に答えを 2 つ並べる（`Scene.Answers`・`PlayAll` が `HqRoomScene.Play` の `answers` へ渡す）: 「稟議にかけてもらう」（`BankAccept`）・「今は借りない」（`BankDecline`）。答えた後に秘書の会話は出さない。答えずに飛ばしたら何も選ばない（来訪は次の期に無効）。
- 根拠: rationale.md の銀行の担当の行（台詞の向きは虎の巻 `bank-loan-sales.md`・二次資料のみ。台詞の文は創作）。

- 来客の台詞は「受ける・断る」を決めない。選ぶのは場面の中の答え（下の「答え」・`VisitLines`）。
- 答えを並べる場面（ゲームからの呼び出し）は、終わりの社長の行（「…話を聞こう。」「…どうするか考える。」）を言わず、来客の最後の 1 言（頼み）を残したまま答えへ移る（`SpokenCount`・`HqRoomScene.cs:33-42`・`:182-193`）。答えを渡さない呼び出し（撮影の口 `debugscene`・`MeetingController.cs:257`）は社長の行まで言う。

### 答え（来客にその場で答える）
- 最後の 1 言（来客の頼み）が出終わったら、その吹き出しを残したまま、答えのボタンを下の右（`AnswerLeft` 560・`AnswerTop` 330・`AnswerWidth` 360・`:44`）に縦に並べる（`ShowAnswers`）。社長の吹き出しの置き場（下の左 40,350）と来客の吹き出し（人の左上 128,140）のどちらとも重ねない（`:31`）。
- ボタンは秘書の来客の選択肢と同じ（`LinesOf(world, VisitLines, Visit)`・`SecretaryTalk.Misconduct.cs:151-153`）。選ぶまで待つ（`ShowAnswers`）。ボタンの押しは下の層へ通さない（`:333`）。スキップが出る回は出たまま（`:269-273` が先に戻る）。
- 選ぶと答えを消し、0.4 秒で暗くして（`End`・`:266-279`）、`done` の後に選んだ物（`Choice.Go`）を呼ぶ（`:308`）。選んだ後の返事は秘書の会話で出る。`HqRoomScene.LastAnswered` が真になる（`:307`）。

### 会場・部屋・カメラ
- 節 2 の本社の部屋（最後のコマ・`P2`・画角 50）に来客の人の板を立てる。引きと寄りの切り替えは無い。
- 名札は `Guest`（`{名前}｜{役職}`・尾つき）と `Me`（社長・尾なし）。

### 吹き出しと名札の置き方
- 節 2 と同じ（来客は尾つき `Place(128, 140, 360)`・社長は `Place(40, 350, 360)`）。

### 飛ばし方・既読
- 「スキップ」は同じ種類の 2 回目から（期は問わない）出る（`RestSceneScript.SeenVisit(kind)`・`:69-70`）。流せた（吹き出しが 1 つでも出た）ときだけ `MarkVisit(kind)` で覚える（`SecretaryTalk.Misconduct.cs:157`）。

### 終わった後の行き先（onDone）
- 答えを選んだ（`HqRoomScene.LastAnswered` 真）: 選んだ物の続き（秘書の返事）へ進む。「どうなさいますか。」は出さない（`:158`）。
- 流せたが選ばずに飛ばした: 秘書の会話に「どうなさいますか。」と `VisitLines` の選択肢を出す（`:158`）。
- 流せなかった: 2D の前置き `VisitText(world)`（急な誘い・営業部長の相談・内部通報・疑いの順に今出ている 1 つ・`:172-184`）を同じ選択肢つきで出す（`:158`）。

### 描けないときの代わり
- 上の 2D の前置き（`:143`・`:158`）。

### 根拠
- コードの出典: 誰が持ち込むか — 財務部長・オリンパスの飛ばしは経営陣と財務の役員が主導（ユーザーの答え 13f812c9・`RestSceneScript.cs:239`）。来客の台本・場面の考え方 — `misconduct.md` §2・§8（`:252`）。タスク 20261125-31b37642（`SecretaryTalk.Misconduct.cs:5-6`）。
- 根拠なし（コードに出典が無い）: 内部通報と営業部長の相談の台詞の中身。
- `docs/showcase/rationale.md`: 行 1044「来客の場面（取引先の急な誘い・営業部長の相談・内部通報の知らせ）」（見出し「## 本社の部屋の場面 4 つ…」の中）と、銀行の担当の行「銀行の担当の来訪（期の始めの本社の部屋の場面…）」（`rationale.md:966`）。台詞の進め方（押さずに 5 秒・来客の答えは選ぶまで待つ）は 21 行「演出の台詞の進め方」。

## 4. 議長の場面（最終通知・年度の判定・発覚・16 期の分かれ道・中計の始まり）

台本は `Board/ChairSceneScript.cs`、出す条件は `Board/BoardMainInput.cs`、流し方は `Board/DismissalVoteMovie.cs`（節 5 と同じ部品）。場面の種類は `Kind { FinalNotice, YearVerdict, Gate, Detection, Midterm }`（`ChairSceneScript.cs:11`）。

### 出る条件
- 開いた直後の場面（最終通知・年度の判定・発覚・中計）: 取締役会を開く動き（`StartOpen`）が終わって `OpeningSceneDelay` 1.2 秒待った所で `TryPlayOpeningScene`（`Board/BoardView.cs:225-250`・待ち `:237`・`:242`）。待つ間に部屋と紙が見える（コメント `:236`）。止める条件（待った後に見る）: 閉じている・紙をめくっている・再生していない・すでに演出の層がある（`:247`）・部屋の絵が無い（`_room3DActive && _room3DPicture != null` でなければ `ChairSceneOf` が null・`:252-253`）。
- 場面の選び方（`BoardMainInput.OpeningScene`・`Board/BoardMainInput.cs:82-127`）。順に評価し最初に当たった 1 つだけ流す:
  1. 最後の期（`IsFinalTerm`）・`cutin=off` は流さない（`:85`）。
  2. 中計の始まり（`Midterm`）: `plan.IsMidterm` かつ `period == GameRun.ShortTermPeriods + 1`（17 期の最初の取締役会・`:95-99`）。
  3. 16 期より後（`period > GameRun.ShortTermPeriods`）はそれ以外を流さない（`:101`・「確かめていない」とコメント）。
  4. 発覚（`Detection`）: 閉じた期に Core が `MisconductEventCode.Detected` を記録し（`DetectedLastQuarter`・`:66-79`）、かつ解職の議案が理由「不正」で立つ期ではない（`:104-106`）。
  5. 最終通知（`FinalNotice`）: `plan.Stage == 3` かつ前の段が 3 未満かつ最後の期でない（`:108-111`）。
  6. 年度の判定（`YearVerdict`）: 閉じた年度の判定があり（`GameRun.ClosedYearPillarsOf(period) != null`）、解職の議案が立っていない（`plan.MotionPending` の期は採決の演出に任せる・`:113-125`）。
- 各場面は `ChairSceneScript.Take(kind, period)` で期ごとに 1 回（`ChairSceneScript.cs:37-43`・ゲームのやり直しで消える `GameRun.cs:317`・`:354`）。
- 16 期の分かれ道（`Gate`）: 取締役会の主ボタンで最終業績録へ進むとき、最後の期で `GameRun.AtGate`（関所）なら窓の前に流す（`BoardView.StartNextPeriod`・`BoardView.cs:1509-1519`・`BoardMainInput.ClosingScene`・`BoardMainInput.cs:129-138`）。待ちは無い。
- 開発用の強制: 起動の語 `debugchair=final|ok|near|miss|miss1|gate|detect|midterm`（`LaunchOptions.cs:140-157`）。期 1 にだけ効く（`forced`）。

### 遊ぶ人の最後の操作
- 開いた直後の 4 場面: 経営会議を開き、決めて、新聞・取締役会へ進み、取締役会が開く。開いて 1.2 秒後に議長の場面が始まる（節 8 の `chair-final` はこの入口）。
- 分かれ道: 16 期の取締役会で下の帯の主ボタン「最終業績録へ」を押す（`BoardView.cs:1509-1519`）。

### 流れ
共通は `DismissalVoteMovie`（節 5）。`Staging(music, 0.3, 0.5, scene.Skippable)`（`Board/BoardView.cs:255-264`）: 黒のまま置く 0.3 秒・最後の暗転 0.5 秒・曲は最終通知だけ `vote`。台詞は 1 字ずつ出して押すと進む（節 5）。

| 場面 | 行 | 話し手・最初の 1 文 | 文の出どころ |
|---|---|---|---|
| 最終通知 | 1〜2 | 久世（議長）「このままでは、年度末の判定で、解職が議題に上る。残りは1四半期だ。」→ 榎本が席にいれば「営業側で、立て直しの案を出します。」 | `goal-system.md` §1.3・§4.1。席の有無は `Room3DHits.ContainsKey` |
| 判定 達成 | 1〜2 | 久世「今年度の計画は、達成と判定する。」（予告が外れたら「先の予告は解除する。」を足す）→ 次の線があり水野が席にいれば水野「来年度の線は、今年より高くなります。」 | 判定は `FiscalPlanView.LastVerdict`（0 達成・1 ぎりぎり・2 未達）・語は `AppHeader.VerdictWord`・予告は `plan.Stage` |
| 判定 ぎりぎり | 1〜2 | 久世「今年度の計画は、ぎりぎりと判定する。未達には数えない。」→ 予告が立っていれば「予告は残る。解除は、達成だけだ。」 | 同上 |
| 判定 未達 | 1 | 久世「今年度の計画は、未達と判定する。」（1 年目は「1年目の未達は、解職の判断に数えない。」を足す） | `plan.LastClosedYearIndex == 0` |
| 発覚 | 3 | 水野が席にいれば水野「社長、例の件が外に出ました。今朝の新聞にも載っています。」→ 久世「朝倉君、誰が、いつから知っていたのか。」→「第三者委員会を置くべきだ。経緯は、包み隠さず出せ。」 | 罰と経路は新聞の短信に任せ言わない |
| 16 期の分かれ道 | 2〜3 | 久世「朝倉君、{年度}を終えた。ここで区切るか、続けるか。決めるのは君だ。」→（終えられるとき）「区切れば、結果は「{結果の語}」だ。」→「続ければ、{年度}から中期経営計画で評価する。上場の期限は{年度}末だ。」 | `GameRun.GateOutcomeWord`・`GameRun.LabelOf`・窓（`MeetingController.OpenGateChoice`）と同じ事実 |
| 中計の始まり | 1〜2 | 久世「中期経営計画が決まった。3年で、ここまで伸ばしてほしい。」→ 柱があれば「3年後の目標は、{柱 目標値}…だ。」 | `AppHeader.PillarsOf`（計画の紙と同じ字） |

- 台詞の口調: 議長は常体・ほかの取締役は敬体（`rationale.md` の行）。信任値と個別の票は言わない（`ChairSceneScript.cs:6`）。
- 台詞は 1 吹き出し 4 行まで・1 行全角 12 字（`:7`）。押して進む。

### 会場・部屋・カメラ（取締役会の部屋・引きと寄り）
- 絵は取締役会の部屋を 1 度描いた静止画（`BoardView._room3DPicture`）。カメラは固定（`MeetingRoomBuilder.cs:255`・`:322-328`）: 位置 (0, `CamY` 1.4, `CamZ` -1.5)・向き `CamPitch` 13.5（下向き）・画角 `CamFov` 36.8・縦横比 `ViewWidth` 1920 : `ViewHeight` 1080。席は 4 つ（左から `enomoto`・`mizuno`・`aihara`・`kuze`・`BoardView.cs:72-73`・`SeatLayout(2, 1, true, SeatAnchor.Front)`）。
- 寄りは 2D の拡大と移動（カメラは描き直さない・節 5）。部屋の物の細部は未確認。
- 取締役の名札は 3D の札の地に字が無いので、絵の子に名札を置いて一緒に拡大する（`Parts.RoomNameTags`・`DismissalVoteMovie.cs:92-93`）。

### 吹き出しと名札の置き方
- 名札 左 `SpeechLeft` 8・上 `SpeechTop` 245 − 26 = 219。吹き出し 左 8・上 `SpeechTop` 245・幅 360（`.hq3d-speech`）・尾つき（顔の左に尾が来る）（`DismissalVoteMovie.cs:42-43`・`:100-103`・尾 `:189-192`）。
- 字 23px・幅 336（`HqProposalView.DismissalSpeechTextWidth`・`DismissalSpeechFontPx`）。右下の印は出終わってから見える（`ScenePace.MakeMark`）。

### 飛ばし方・既読
- 右上の「スキップ」（左 852・上 12・幅 92・高さ 36・`DismissalVoteMovie.cs:113-119`）。`Skippable`: 最終通知・判定・中計は 2 回目から（`Take` の `seenBefore`）、発覚は常に偽（出さない）、分かれ道は常に真（`BoardMainInput.cs:106`・`:111`・`:125`・`:137`）。押すと `SkipFade` 0.3 で暗くして終える。

### 終わった後の行き先（onDone）
- 開いた直後の 4 場面: 最後の暗転が済んだ後 `reveal()` で晴れ、層を外して取締役会に残る（done は null・`BoardView.cs:249`・`:259-263`）。
- 分かれ道: 暗転が済んだ所で `FinishAtTermEnd`（`GameRun.CloseBoardAtTermEnd` → 関所の窓 `GateChoice`・`BoardView.cs:1533-1540`・`GameRun.cs:683-693`）。窓を出してから `reveal()`。窓の選びは選ぶまで待つ。

### 描けないときの代わり
- 部屋の絵が無い・再生していないときは場面を流さず紙だけで進む（`BoardView.cs:247`・`:252-253`・`:1515-1517`）。

### 根拠
- コードの出典: `goal-system.md` §1.2・§1.3・§4.1（`ChairSceneScript.cs:6`）。中計を告げる・選ばせない: ユーザーの答え 06f2045b（`:51`・`BoardMainInput.cs:94`）。発覚の議長の問い: 虎の巻 `misconduct-realism-check.md` 3-3・6-2（`:100-101`）・`misconduct.md` §7・§8。`fiscal-plan.md` 28 行（外因は Core が 0 固定）。慣らしの年: `fiscal-plan.md:24`（`ChairWarning.cs:21`）。
- 根拠なし（コードに出典が無い）: 水野の「来年度の線は…」「社長、例の件が…」の台詞の中身（`goal-system.md` §4.1 の文を直した旨のコメントは最終通知の榎本の一言だけにある）。
- `docs/showcase/rationale.md`: 見出し「## 議長の場面 3 つ（最終通知・年度計画の判定の講評・16 期の分かれ道）」（`rationale.md:1017`・行 1022〜1032）。中計の始まりに当たる行は未確認。台詞の進め方（1 字ずつ出して押すと進む）は 21 行「演出の台詞の進め方」（議長の場面を含む）。開いてから場面までの 1.2 秒（`OpeningSceneDelay`）は「決める資料は無い」とコードのコメントにある（`BoardView.cs:241`）。

## 5. 解職の採決

### 出る条件
- 取締役会の議題 03「代表取締役の解職」で、解職の議案が立っている（`plan.MotionPending`）とき、下の帯の主ボタン「採決に入る」が出る（`Board/BoardView.cs:617-623`・`:1650`）。
- 押すと `ResolveMotion`（`:572-590`）。止める条件: 閉じている・紙をめくっている・すでに演出の層がある。演出を流す条件: Core の票（`_in.MotionVotes(out passed)`）が非 null・計画が有り・部屋の絵が有る（`_room3DActive && _room3DPicture != null`）。そうでなければ演出なしで `ConfirmMotion()` へ（`:589`）。

### 遊ぶ人の最後の操作
- 取締役会で「採決に入る」を押す。

### 流れ
台本は `Board/DismissalVoteScript.cs:74-100`、流し方は `Board/DismissalVoteMovie.cs`。`Staging.Vote`（`:26`）= 曲 `vote`・`BlackHold` 1・`EndFade` 2・スキップなし。

| 段 | 話し手 | 内容 |
|---|---|---|
| 1 | 久世（議長） | 議案の理由（理由ごとに 4 通り＋開発用の強制議案。最初の 1 文は例えば「年度計画の未達が2回残った。」） |
| 2 | 久世 | 「これより議案第{N}号、代表取締役の解職について採決を取る。本人は議決に加わらない。」 |
| 3〜 | 取締役（議長を除く。画面の左から `VoteOrder`） | 1 人ずつ賛成・反対と一言（賛成の文は理由別に 3 通り・反対は 3 通りから `i % 3`） |
| 次 | 久世 | 議長の票（「私も賛成する。…」または「私は反対する。…」） |
| 結果 | 久世 | 「賛成{n}、反対{m}。本議案は可決された。」（否決のとき「否決」） |
| 結び | 久世 | 可決「朝倉君、これまでご苦労だった。…」・否決「今回は続投とする。…」 |

- 合計 2 + 取締役の人数（最大 3）+ 1 + 2 = 最大 8 行。台詞の時間は遊ぶ人の押しで決まる。
- 台詞の出どころ: 票と可決は Core の `DismissalVote.DirectorVotes`（規則を二か所に書かない・`DismissalVoteScript.cs:4`）。理由は議案の理由（Core の値）。数字は足さない。
- 秒数（`DismissalVoteMovie.cs:29-44`）: `FadeIn` 0.5・`FadeOut` 0.5・`CameraMove` 0.5・`SpeakDelay` 0.1・`SkipFade` 0.3。流れ: 0.5 秒で暗転 → 黒のまま `BlackHold`（1 秒）に紙を隠して部屋だけにする → 0.5 秒で晴れる → 1 行目の話し手へ 0.5 秒で寄る → 0.1 秒後に台詞（`:126-135`・`:144-169`）。1 言を出した所で 1 字ずつ出し始め（`Speak`）、層の押しで、送り中なら最後まで出し、出終わっていれば次の台詞へ進む（`Next` → `Advance`）。話し手が替わるとき吹き出しを消して 0.5 秒で寄り直し 0.1 秒後に話す。同じ話し手が続くときは動かない。結果の最初の行で `ResultZoom` 1.12 を足してやや引き気味に寄り、木槌の音（`Sfx.Cue.Gavel`）を鳴らす（`:158`・`:197`）。最後の台詞の後 `EndFade`（2 秒）で暗転して `onDark`（`:150-155`）。

### 会場・部屋・カメラ（引きと寄り）
- 絵は節 4 と同じ取締役会の部屋の静止画（固定カメラ・位置 (0, 1.4, -1.5)・`CamPitch` 13.5・`CamFov` 36.8）。部屋を毎回描き直さない（1 回 2 秒台かかり 0.5 秒の移動に間に合わないとコメント・`:7`）。
- 寄りは 2D の拡大と移動: 席の当たり（960×540）から、人の幅を `FramedWidth` 420 にそろえる拡大率（上限 `MaxZoom` 7・下限 1）を求め、顔（席の中心 x・席の上端 + 幅 × 0.45）を (`FaceX` 480, `FaceY` 270) に置く。移動は絵の外が見えないよう絵の内に収める（`:222-231`）。引きは拡大 1・移動 0。

### 吹き出しと名札の置き方
- 節 4 と同じ（名札 (8, 219)・吹き出し (8, 245)・幅 360・尾つき・字 23px・幅 336・続きの印は出終わってから）。名札の字は `Beat.Tag`（取締役「名前｜取締役」・議長「名前｜議長」）。

### 飛ばし方・既読
- 「スキップ」は出ない（`Staging.Vote` の `Skippable` 偽）。押して進む（出ている途中の押しは最後まで出す）。台詞ごとの効果音は無く、鳴るのは結果の最初の行の木槌だけ（`:197`）。既読は無い（毎回流す）。

### 終わった後の行き先（onDone）
- 最後の暗転が済むと `ConfirmMotion()`（`_in.ResolveDismissal()` → `GameRun.ResolveDismissal`・`BoardView.cs:582-586`・`:602-615`・`Common/GameRun.cs:667-678`）。
  - 可決: `EndedBy = Dismissed`・`Phase = Ended` で `GameEnded` が呼ばれる（`GameRun.cs:667-678`）。`MeetingController.OnGameEnded` が久世の去り際の場面（節 2 の Leave）を `fromBlack` で流し、済んだら `OpenLeaveAfterDismissal`（敗北の三択）へ（`MeetingController.cs:546-549`）。可決のとき `reveal()` は呼ばれない（`BoardView.cs:585` の `if (!_in.IsGameEnded) reveal()`）。採決の層を外す所は未確認。
  - 否決: `reveal()` で晴れ、層を外して取締役会に残る（期 16 で最後の議事なら記録の頁を開く・`:608-613`）。

### 描けないときの代わり
- 部屋の絵が無い・Core の票が無いときは演出なしで `ConfirmMotion()`（`BoardView.cs:589`）。

### 根拠
- コードの出典: タスク 20261119-eaed34cb のユーザーの手順 1〜7（`DismissalVoteMovie.cs:6`・`DismissalVoteScript.cs:5`）。個別の票を見せるのは GS:229 をユーザーの指示で変えた所（`DismissalVoteScript.cs:6`）。顔の位置: タスク 20261118-58597ec2（`:35`）。吹き出しの左端: Terra の検収 A-05（`:41`）。スキップの見た目: Terra の検収 A-06（`:79`）。幕の秒の目安: `b3-transition-timing.md`（`:33`）。台詞の改行: Terra の検収 A-01（`DismissalVoteScript.cs:31`）。
- 根拠なし（コードに出典が無い）: 反対・賛成の一言の中身・`FramedWidth`・`MaxZoom`・`ResultZoom` の値・`BlackHold` 1 と `EndFade` 2。
- `docs/showcase/rationale.md`: 採決の演出の流れそのものに当たる行は未確認。解職の議案の理由 4 の行（「解職の議案の理由 4「不正の発覚で信頼を失った」…」・見出し「## 裏の手の画面の残り（タスク 31b37642・発注書 7）」・`rationale.md:1013`）と、議長の場面の節の流し方の行（節 4 と同じ `DismissalVoteMovie` の部品）。台詞の進め方（1 字ずつ出して押すと進む・解職の採決を含む）は 21 行「演出の台詞の進め方」。

## 6. 上場の式典

### 出る条件
- 勝ちの終わり（`TermWon`・`Listed`）: 期 16 の取締役会の「業績録へ」で関所が閉じる、または 17〜40 期の途中で上場が成立したとき。`MeetingController.OnGameEnded` が `IpoCeremonyMovie.Play(_root, OpenEnding)`（`Meeting/MeetingController.cs:552`）。上場する版（`listed` 真・`continuing` 偽）。
- 準備の途中の終わり（`TermUnfinished`）: `IpoCeremonyMovie.Play(_root, OpenEnding, false)`（`:555`）。上場を見送る版（`listed` 偽）。最長枠の末の準備未了もこの版（`:553-554`）。
- 通常版（終わらない遊び）でその期に上場が成立したとき: 取締役会から次の期へ進む前に 1 回（`GameRun.TakeListedCeremony()`・`Board/BoardMainInput.cs:27-34`・`BoardView.cs:1522`）。`Play(host, onDone, true, true)`（`continuing` 真）。再生していないときは出さずそのまま次の期へ。
- 撮影の口: 起動の語 `debugipo`（`MeetingController.cs:255`）。
- 止める条件: すでに `Busy` なら何もせず onDone（`Ending/IpoCeremonyMovie.cs:122-128`）。

### 遊ぶ人の最後の操作
- 期 16 の取締役会の「最終業績録へ」→（分かれ道で終える場合は窓を選ぶ・節 4）。通常版は取締役会の主ボタンで次の期へ進むとき。

### 流れ（`Ending/IpoCeremonyMovie.cs`）
上場する版:
1. 本社の部屋に水野が現れて話す。0.5 秒（`FadeIn`）暗転 → 本社の部屋の最後のコマ（節 2 と同じ）に水野の板 → 0.5 秒で晴れる → 3 行を 1 行ずつ、1 字ずつ出して押すと進める（`ListedLines`: `RestSceneScript.ReviewPassedLine(取引所)`「{取引所}の上場審査が、通ったよ。」・`OfficeLines` 2 行「先ほど、蒼穹キャピタルから…」「君も賛成しているから…上場だ。」・`:148-166`・`:171-186`・`:220-247`）。1 行を出した所で文字送りを始め（`Speak`）、層の押し（`Press`）で、送り中なら最後まで出し、出終わっていれば次の行へ進む。最後の行の後の押しで窓（見送る版は暗転）へ移る。
2. 窓「株主総会の決議の省略（書面決議）」: 3 議案の行（`Resolutions`・「可決とみなす」）と会社法 319 条 1 項の文、ボタン「上場の式典へ」（`:274-287`・`Cover` へ）。この窓は押して決める物で、秒では進まない。
3. 暗転（`FadeIn` 0.5）→ 暗い間に字の絵と会場を作る（字の絵は待ちが 30 回まで・`WaitText`）→ `BlackHold` 1 秒置いて `Begin`（`:299-369`）。曲 `ipo`（割合 `IpoMusicShare` = 0.6 × 0.8 / 0.7）。
4. 時刻表（`Begin`・`ShotAt`・`CurtainAt`。実時間の差から毎回求める・`:370-390`）:

| 区間 | 定数 | 値 | 姿勢 |
|---|---|---|---|
| 暗転から晴れ | `FadeIn` | 0.5 | チッカー |
| チッカー | `TickerHold` | 3 | チッカー（字の帯が流れる・`TickerSpeed` 0.1） |
| 鐘の場へ | `ToBell` | 1 | → 鐘の場 |
| 鐘の順 | `BellOrder` kuze → enomoto → mizuno → aihara → asakura | 1 人 `Turn` 2.4・社長は `PresidentTurn` 4.8・人の間 `Gap` 0.5・社長の前 `PresidentGap` 1.5 | 鐘の場 |
| 打ちの拍 | `WindUp` / `StrikeAt` / `Recoil` | 0.5 / 0.68 / 1.1 | 打った瞬間に鐘が鳴り揺れる（揺れ幅は乱数: 取締役 7〜12°・社長 14〜18°） |
| 記念スクリーンへ | `ToScreenOut` / `ToScreenBlack` | 0.5 / 0.3 | 暗転して |
| 記念撮影 | `ScreenHold`（前に `FadeIn` 0.5） | 5 | 記念スクリーン（`PhotoOrder`: 水野・榎本・朝倉・久世・相原） |
| チッカーへ戻る | `CrossFade` | 1.2 | 記念撮影の絵を写して薄くしながらチッカーへ |
| クリアの言葉 | `ClearDelay` / `ClearFade` | 0.6 / 0.8 | チッカー |

- 算出: 鐘の終わり（`_end`）= 21.9 秒、記念スクリーンの入り 22.7、`CrossStart` 28.2、`ClearAt`（上場する版）30.0。
- 上場を見送る版: 水野 2 行（`PostponedLines`「主幹事の証券会社から、今年の上場の申請は見送るよう言われたよ。」…。最長枠の末は `LongLines`）→ 暗転 → 株価を流すチッカーだけ（書面決議・鐘・記念撮影は無い・`ShotAt` が常にチッカー）→ `ClearAt` = `FadeIn` + `TickerHold` + `ClearDelay` = 4.1 秒（算出）→ 最後の 2 行（`PostponedClearLines`）。
- 字幕: 最初のチッカーの間に紙の字幕（左 210・上 452・幅 540・高さ 44）「その後、{社名}は審査を経て、{取引所}に上場した。」。`continuing` か `Listed` で終わったときは「{社名}は、{取引所}に上場した。」（`:92-101`・`_caption` の表示は `t < FadeIn + TickerHold`）。
- クリアの言葉: 紙（左 190・上 340・幅 580・高さ 150）に 1 行（`ClearLines`「上場しても、経営は続く。」）。不正を隠し通して上場したときだけ 2 行の皮肉（`IronicClearLines`「おめでとう。これで君も上場企業の社長だ。」）。ボタンは「最終業績録へ」（`continuing` なら「経営を続ける」・`:564-582`）。

### 会場の作り（`Room3D/IpoCeremonyBuilder.cs`・`IpoCeremonyView.cs`）
- 内容（`docs/code-map.md:187`）: 内外 2 面のチッカー・柱とガラス・床の机とブース・記念スクリーン・鐘の場・人の板。寸法と材質の細部は未確認。
- 毎コマ `RoomRough`（`Ceremony` の型）で描く。動くコマだけ描き直す（`IpoCeremonyView`）。960×540。
- チッカー: 帯の字は他社の銘柄と前の期からの騰落率（`StockItems`・自社は出さない・上げは赤の ▲・下げは緑の ▼）。上場する版は帯の字を持たない（`null`）。

### カメラの視点と画角（`IpoCeremonyBuilder.PoseOf`・`:76-85`）
| 姿勢 | 位置 | 注視点 | 画角 |
|---|---|---|---|
| チッカー | (-4.5, 1.4, 6.5) | (-2.5, 4.6, -6) | 58 |
| 記念スクリーン | (-4, 1.95, 3.8) | (-4, 2.25, 11) | 27 |
| 鐘の場（寄り） | (3.95, 1.85, 7.6) | (3.95, 1.85, 11) | 22 |

### 吹き出しと名札の置き方
- 水野の場面: `Parts.MakeBubble(PersonRoster.NameOf("mizuno"), 文, rightSide: true)` を `Place(_bubble, 150, 170, 320)`（尾は右端・名前は左の壁の上に残す・`:220-241`）。台詞は `ScenePace.Begin` で 1 字ずつ出し（まだ出ていない字は透明で置き、吹き出しの背を変えない・`keepLayout`）、台詞の下の行に右寄せの印（「▶」・最後は「×」）を足して出終わってから見せる。

### 飛ばし方・既読
- 右上の「スキップ」（左 852・上 12・幅 92・高さ 36）。`Begin` から `ClearAt` まで出る。押すと `Finish`（0.5 秒の暗転 → 後始末 → onDone・`:630-`）。水野の台詞の間は出ない（`Begin` で出す・`:384`）。既読は無い（毎回流す）。

### 終わった後の行き先（onDone）
- ゲームの終わり: `OpenEnding`（最終業績録 `EndingView`・`MeetingController.cs:638-643`）。通常版: `BoardView.StartNextPeriod` に戻り次の期へ（`BoardMainInput.cs:27-34`・`BoardView.cs:1522`）。撮影の口: `OpenTitle`。

### 描けないときの代わり
- 水野の部屋が描けない: 台詞を飛ばして窓へ（`:176-180`）。字の絵が作れない・会場が組めない・毎コマの絵が描けない・例外のとき: `Finish` で式典を飛ばし onDone（行き止まりにしない・`:136-144`・`:206-215`）。

### 根拠
- コードの出典: 流れはユーザーの草案（タスク 20261119-e767ea10 の k2・k17・k20）。額・株数・期は出さない（20261119-fed6d009）。時刻を実時間の差から求める（20261118-4d2992b6）。曲の割合（20261119-22a131ed）。書面決議: 会社法 319 条 1 項・309 条 2 項。上場を見送る体: EY「IPOの基礎 2026 第10章」。皮肉の終わり: 判断 20261125-c6709933・虎の巻 `ethics-accounting-cases.md` §15。鐘の音: Rossing『The Science of Sound』の鐘の節（値は案）。鐘の場の画角 22°: タスク 20261116-c8e56420 の版 24 の確認・58597ec2。審査が通った行: C6（`RestSceneScript.cs:102`）。層の守り: rev-ipo の P1・rev-ipo2 の P1・P2（`:138`・`:181`・`:194`）。
- 根拠なし（コードに出典が無い）: `TickerSpeed` 0.1（「案」とコメント）・`ClearDelay`・`ClearFade`・`Gap`・揺れ幅の範囲。
- `docs/showcase/rationale.md`: 見出し「## 上場の式典（勝ちの終わり・タスク 20261119-e767ea10）」（`rationale.md:926`・行 929〜935）。水野の台詞の進め方（1 字ずつ出して押すと進む）は 21 行「演出の台詞の進め方」（上場の式典の水野を含む）と、行「本社に水野が現れて 2 行話す」。

## 7. 差し戻しの起案者の場面

### 出る条件
- 判断「差し戻し」の押印（確定）の後、結果の机に切り替わった所で呼ぶ（`Hq/HqProposalView.cs:3589-3604`・判の動きが終わった所 `FinishStamp`・`:3630-3640`）。判の動きの途中で組み直されたときは始めない（`:3634-3638`）。
- `ReturnSceneWanted`（`:2932-2938`）: 判断が差し戻し・序章の台本（`_script`）が無い・3D の部屋が有る・すでに起案者の場面が無い・説明の話し手（`_presenter`）が無い・姿勢が休み（`_poseFrame == 0`・動いていない・顔を上げていない）・起案者の顔の鍵があり板（`meeting-person-<鍵>`）がある。ほかの判断（承認・却下・保留・条件付き）は出さない。
- `BeginReturnScene`（`:2918-2929`）でさらに止める: 人物の名簿に無い・板を替えられない（姿勢が休みでない）。

### 遊ぶ人の最後の操作
- 稟議の判断の欄で「差し戻し」を選んで確定する（`PressCommitDecision`・`:3574-3586`）。

### 流れ
1. 扉の音（`Sfx.Cue.Door`）→ 部屋の人の板を起案者に替える → カメラが休みの姿勢から顔を上げる姿勢へ動く。動きは `ReturnPoseSpeed` 1.5 倍（`:198-199`・`:2397`）。コマ 54 を `BackdropFps` 48 で進めるので約 0.75 秒（算出）。机の物は動きの間と話す間は隠れて押せない（`ShownInPose`）。
2. Step 0: 社長の 1 言（`RingiSpeech.PresidentReturnRows(reasons)`。理由を 1 つだけ言い、額は言わない。理由は 規模・見込み・配分・対象・費用内訳・検証方法・それ以外で文が変わる。最初の 1 文の例「規模を八割に絞ってほしい。」・`Common/RingiSpeech.cs:83-93`）。姿勢が上がりきって話す層ができた所から 1 字ずつ出し始める（`UpdateDismissalPresenter`・`StartSpeechTyping`）。姿勢が上がる途中は出し始めない。出終わったら右下に「▶」。
3. 出終わった後の押しで Step 1: 起案者の返事（`ReplyReturnRows`: 「承知いたしました。」「承りました。」「かしこまりました。」のどれか＋選んだ理由を全部言い「…を直し、再提出いたします。」・3 行まで・`:96-`）。吹き出しを組み直す所（`RenderDismissalSpeech`）で文字送りを始め直す。出終わったら右下に「×」。
4. 出終わった後の押しで場面を終え、人が引いて机へ戻る（姿勢を逆に動かす・`AdvanceSpeech`）。机の姿勢に戻りきったら板を久世に戻す（`RestoreRoomPerson`・`:2407-2408`）。台詞の時間は遊ぶ人の押しで決まる。

### 部屋の作り・カメラ
- 本社の部屋（節 2 と同じ 3D の部屋の 54 コマ）。休みの姿勢（コマ 0）から顔を上げる姿勢（コマ 53）へ動く。コマ 0〜53 のカメラ（`HqRoomView.CameraPoseAt`・`:430-442`）: 高さ `HqPreset.P1.CamY` 1.2 → `P2.CamY` 1.3、俯角 `Pitch` 20 → 5、画角 `Fov` 50 のまま、横向きは 0 → `YawMaxDegrees` 6.5。コマ 26 から全体が動く（`CameraStartFrame` 26）。
- 人の板は起案者の `meeting-person-<鍵>`（板の寸法は `rationale.md` の行に 488×932 とあり、コードでは未確認）。絵の引き・寄りの切り替えは無い。

### 吹き出しと名札の置き方（`HqProposalView.cs:2819-2851`・`Hq/HqProposals.uss:1562-1580`・`:1649-1660`）
- 社長（Step 0）: 名札「朝倉 透｜社長（あなた）」（`PresidentTag`・`:52`）を左 40・上 304、吹き出しを左 40・上 330（`hq3d-speech--player`・尾なし `hq3d-speech--no-tail`）。
- 起案者（Step 1）: 名札 `名前｜肩書`（肩書が空なら名前だけ）を左 128・上 140、吹き出しを左 128・上 166（`.hq3d-speech` の既定）・幅 360・尾つき。
- 字: 幅 336・23px（`DismissalSpeechWrapWidth`・`hq3d-speech-text`）。

### 飛ばし方・既読
- 押し・Enter・Space は `PressSpeech`（全面の層 `Presenter` の進める口・`BeginPresenter(scene, PressSpeech, SkipSpeech, dismissal: true)`）: 送り中なら最後まで出し、出終わっていれば `AdvanceSpeech` で次へ進む。Esc は場面を丸ごと終え、机を組み直す（`SkipSpeech`・`:2900-2909`）。画面の「スキップ」ボタンは無い。既読は無い（差し戻しのたびに出る）。
- 本社の議長の警告（`_dismissalLine` の行・出す条件は未確認）と序章の台本の議長の行（`PlayChairLines`・`:2800-2813`）も、同じ吹き出しの箱・同じ文字送りと押しで進む。Esc は議長の行を 1 言進める（`SkipSpeech` → `AdvanceDismissalSpeech`・`:2902-2905`）。

### 終わった後の行き先（onDone）
- 机に戻る（`EndReturnScene` → `UpdatePose`）。結果の紙はそのまま残る。次の稟議は自動で開かない（`rationale.md` の行）。

### 描けないときの代わり
- 出す条件を満たさない・板が無い起案者・部屋が組めない: 場面なしで結果の紙だけ（`:2918-2923`・コード上の道）。場面の途中で部屋が描けず連番 JPG に落ちたら、場面を終えて机へ戻す（逆再生なし・`:2540-2551`）。

### 根拠
- コードの出典: 起案者の場面の向きの切り替えは議長の 1.5 倍の速さ（最終確認 20261117-08de1504・`:198`）。机へ戻りきるまでの保険の待ち: k46（`scratch/dec097/k46/fable/report.md` 2-4・`:2382`）。
- 根拠なし（コードに出典が無い）: `BeginReturnScene` の扉の音を鳴らすこと・社長の吹き出しの位置の値。
- `docs/showcase/rationale.md`: 見出し「## 稟議の起案者の場面（2026-11-11・タスク 20261110-7ad9b5f1・発注 scratch/dec097/unityroom/order-proposal-presenter.md）」（`rationale.md:819`）の行「差し戻しの押印の後、起案者が本社の部屋に右から現れ、社長の 1 言→起案者の返事 1 言」（`:831`）・「社長の行は同じ吹き出しの箱で尾を消す」（`:832`）・「社長は理由 1 つ・金額なし、起案者の返事で選んだ理由を全部言う」（`:833`）。台詞の進め方（1 字ずつ出して押すと進む・本社の議長の警告と起案者の場面を含む）は 21 行「演出の台詞の進め方」。

## 8. 演出の入口（開発版・開発用の画面一覧（GalleryView））

### 出る条件
- 開発版だけ。`UNITYROOM` の定義があるビルドでは無効（`Common/SceneEntry.cs:12-16`・`:44-49` の `Allowed`）。
- 入口の一覧 `SceneEntry.All` は 4 件（`:25-31`）:

| 名 | 一覧の字 | 始め方の文（`HowTo`） |
|---|---|---|
| `visit-bank` | 銀行の担当の来客 | 経営会議・新聞・取締役会と進め、次の四半期へ進む |
| `press` | 自主公表の記者会見 | 本社で「秘書を呼ぶ」→「数字の相談」→「自分から公表する」 |
| `incident` | 設備の故障の知らせ | 経営会議・新聞・取締役会と進め、次の四半期へ進む |
| `chair-final` | 議長の最終通知 | 経営会議を開いて決め、四半期末の新聞へ進む |

- 選ぶ道は 2 つ: タイトルの「開発用の画面一覧（GalleryView）」→「演出の入口」の一覧から押す（`Meeting/MeetingController.cs:645-649`・`Gallery/GalleryView.cs:107-124`）、または起動の語 `debugenter=<名>`（`SceneEntry.Current`・`:35-42`）。

### 遊ぶ人の最後の操作
- 一覧で入口を押す → `SceneEntry.Pick(name)` → `StartNewGame()`（`MeetingController.cs:649`）。そのあと一覧の「始め方」の文どおりの操作をすると、通常の呼び出し元（節 1〜4）を通して演出に入る。演出を直に流さない（直に流すのは撮影の口 `debugscene`・`LaunchOptions.cs:83-105`・`MeetingController.cs:254-258`）。

### 流れ（新しいゲームを演出の直前の状態にする）
- `SceneEntry.Prepare(world)`: 期 1 を開いた直後に呼ぶ（`Common/GameRun.cs:409`）。
  - `visit-bank`: `Misconduct.VisitKind = Bank`・`VisitTick` = 今の tick・`BankReason` 1（`Common/SceneEntry.cs:62-68`）。
  - `press`: 未発覚の手 A2（引当金）を 1 つ走らせ `UsedFraud` を真にする（秘書の「数字の相談」に「自分から公表する」が出る・`:69-75`）。
- `SceneEntry.AfterClose(events, period, tick)`: 期 1 を閉じた直後（`GameRun.cs:436`）。`incident` のとき、閉じた期の出来事に設備の故障（`MinorEventRaised`・Failure・地域 0）を足す。`AfterPeriod` が拾って節 2 の知らせを流す（`:78-84`）。
- `SceneEntry.ChairWord`: `chair-final` のとき `"final"`（`:53-54`）。`DebugChair.Value` が期 1 の最終通知を強制し（`LaunchOptions.cs:140-157`）、取締役会が開いた所で節 4 の通常の流れが流す。
- 入口を選ばずにタイトルへ戻る道・新規・続きから・序章は `SceneEntry.Pick(null)` で選びを消す（`MeetingController.cs:337`・`:422`）。

### 会場・部屋・吹き出し・飛ばし方・描けないときの代わり
- 入口そのものには演出を持たない。各演出の節（1・2・3・4）に従う。

### 終わった後の行き先（onDone）
- 各演出の節に従う。

### 開発用の画面一覧（GalleryView）の中身（コードの事実）
- `GalleryView`（`Gallery/GalleryView.cs`・画面タグ 30「開発用の画面一覧（GalleryView）」）の入口は `AddEntry` の 0〜17 の 18 件（役員の起案机・変更・訂正・事後の稟議書・中期経営計画の 3 案・社長室を去る・株主総会・最終業績録・情報・統計・集計中の通知・不成立を見る・社員の声・人事情報・共通メニュー・観戦制御・人事稟議の候補比較・条件プレビュー・差し戻し理由・保留確認・共通部品）と、`onSceneEntry` が渡されたときの 19 件目「演出の入口」（`:107-110`）。冒頭のコメントの「14 画面」と件数が合わない（コードの件数を優先して写した）。
- 2 列・1 列目左 24・2 列目左 492・幅 444・高さ 40・1 行目の上 62・行の間隔 46（`:11-16`）。

### 根拠
- コードの出典: ユーザーの答え 5323ae73「直前の動作から観れるように」（`SceneEntry.cs:8`・`GalleryView.cs:106`）。一覧の文は inventory（`scratch/entry/inventory.md`）の「遊ぶ人の最後の操作」から（`:24`）。一覧の見出し・列の寸法は根拠なし（コードに出典が無い・`GalleryView.cs` の各行に「根拠: なし（一通りの段・未裏取り）」の札）。
- 根拠なし（コードに出典が無い）: 入口の並び順・`debugenter` の語の選び方。
- `docs/showcase/rationale.md`: 演出の入口・開発用の画面一覧（GalleryView）に当たる行なし。台詞の進め方は各演出の節（21 行「演出の台詞の進め方」）（`GalleryView.cs` は `docs/showcase/fullgame-flow.md` を出典にしている）。
