# 音の出どころ

`Assets/Resources/Foley/<cue>/` と `Assets/Resources/Ambient/` の音は、freesound の CC0 の録音の試聴版（HQ ogg）を `scratch/dec097/sfx/foley.py` で切り出し・音量をそろえ、頭の無音を 5ms まで削った物（作り直すときもこの台本。削りは台本の後に掛けた）。作品情報（`TitleView.Credits`）には CC0 も含め全部の素材を出す（書式は [credits.md](credits.md)）。

| cue | 鳴らす所 | 録音（freesound） |
|---|---|---|
| paper（ランダム） | 稟議・回覧の紙を開く、取締役会の資料の頁をめくる | OnlyOz #828802・12beesinatrenchcoat #653954（1 枚ずつ切り出し・10 と 14 番は外す）・jakobhandersen #181055 |
| place（ランダム） | 回覧の紙を閉じて机に置く・× と幕で閉じる（小さめ） | _stubb #406586・Ferguido #272496 |
| stack（ランダム） | 紙をめくる画面（稟議・回覧・取締役会の資料）の × で紙を閉じる（小さめ・ほかの × は汎用の閉じる音） | Sheyvan #524752・DAVESTALKER #416416（1 打を切り出し） |
| stamp（ランダム） | 決裁・記録・確定の判子 | whammy #514486（テイクごとに切り出し） |
| door | 起案者が入る（ノックのあと）・差し戻しで起案者が入る | JL_barrett #152969 |
| knock | 起案者が稟議を持って来る | muhammadalmonajed #639114（5 回のうち後ろの 3 回と響き） |
| pen | 職務報告を議事録に記録する | growlerr #333028（書く音の濃い 1.5 秒・大きめ） |
| 環境音 office | 本社・支社の階を拡大して見ている間 | Chelly01 #541117（60 秒のループ・大きめ） |

操作音は `Assets/Resources/Sfx/` の 1 本ずつ（freesound の CC0・同じ台本の `ui`）: click＝押す（Qvantor #878237）・open＝窓を開く・場所を替えるタブ・先へ進む主ボタン（Qvantor #878238・紙や扉の音と同時なら鳴らさない）。ボタンの性質ごとの音は `Sfx.ButtonCues`（押した後に場面の音が続くボタンは鳴らさない）・chime＝新聞が届く・会議が始まる（Qvantor #878254）・deny＝押せない釦を押す・会議で選べない理由を出す（original_sound #366103・CC BY 3.0）・period＝期が替わる幕（Qvantor #878616）・gavel＝取締役会の採決（ScienceWitch #762733・CC BY 4.0）・achieve＝年度末の新聞で年度計画を達成していたとき chime の代わり（FunWithSound #456965）。CC BY の 2 本はタイトルの作品情報に作者名を出す（`TitleView.Credits`）。BGM は bart「Contemplation」（CC-BY 3.0・クレジットはタイトル画面の `TitleView.Credits`）の 2 曲で、タイトル・作品の一覧・オープニングの間（1 年度の画面になる前まで）は `Bgm/contemplation-menu`（ゲームの中より大きく流す・`Sfx.cs`）、序章の 1 年度の画面からゲームの中は `Bgm/contemplation`。ゲームの曲へはタイトル曲を 3 秒で下げ、8 割下がった所でゲーム曲を 0.5 秒で上げる。タイトルへ戻るときは即座に替える（Godot 版 AudioService と同じ）。既定は小さめで流し、設定の「BGM」で切れる。場面の曲（`Sfx.EnterSceneMusic`）: 解任の採決の演出は `Bgm/vote`＝allen yatsura「tension and distress」（OpenGameArt・CC0・音量を contemplation の RMS に合わせた）、敗北（去る画面・敗北の業績録）は `Bgm/gameover`＝extenz「Emotional piano loop」（CC0）、クリアは `Bgm/clear`＝Marcelo Fernández「Life Triumph」のループ版（CC-BY 4.0・`TitleView.Credits`）。2 曲とも `scratch/dec097/sfx/bgm_scene.py` で RMS を contemplation に合わせた。上場の式典は `Bgm/ipo`＝OwlishMedia「Happy Clappy Loop」（OpenGameArt・CC0・音量はそろえず元のまま・`IpoCeremonyMovie.MusicShare` で鳴らす割合を決める）。式典の鐘 `Sfx/ipo-bell` は On-Jin ～音人～ の「半鐘」（sei_ka_hansyou01）で、規約が素材として取り出せる形の公開を禁じるため、公開リポジトリには含めない（無ければ `IpoBellSound` が合成の鐘を鳴らす）。置くなら自分の音を `Sfx/ipo-bell.*` に置き、取り込みで最大音量にそろえる。効果音は重ねない（鳴り始めの 0.25 秒に来た音は、判子・扉など重い音だけが前の音を止めて鳴る）。

× と幕で閉じる音は place（紙を置く短い音・小さめ）。紙をめくる画面の × だけ stack。

スライダーの刻みの音 `Assets/Resources/Sfx/tick.ogg`（専決の割合のスライダーと＋－で 1 刻みごと）は Kenney Interface Sounds の tick_001（CC0）。
