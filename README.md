# The Fourth Carrier (第４の通信キャリア)

*[English](#english) | [日本語](#日本語)*

Play: [unityroom（日本語版）](https://unityroom.com/games/the4thcarrier) / [itch.io（23 languages）](https://yukirle.itch.io/the-fourth-carrier) · Trailer: [English](https://youtu.be/0XPA6AiXiuQ) / [日本語](https://youtu.be/qUpeBgtrQqM)

---

## English

**The Fourth Carrier** is a business simulation about running a telecom carrier in a fictional country. Economics, politics and law really affect your profit and loss. You play the president: subordinates draft *ringi* proposals (Japanese-style approval documents), you read and decide, and the board meeting sets the weights for the next quarter. Quarter by quarter you read results (financials, subscribers, quality, competitors, regulation), decide, and confirm. Money (the three financial statements, financing, the stock market), elections, spectrum auctions and licensing are the main battlefield.

- Engine: Unity 6000.3 (UI Toolkit), WebGL 960x540, mouse or touch only
- Simulation core: C# (`Carrier.Core`, netstandard2.1) with no Unity dependency, deterministic from a seed
- 23 locale assets (see `unity/CarrierMock/Assets/Localization/`)
- Design documents: `docs/` (start at `docs/concept.md`)

### Third-party assets are not included

**This repository contains only material made for this project. No third-party font, music, sound effect, 3D model, icon or image is bundled.** The game still builds and runs without them (sounds are silent, buildings are plain boxes, icons are blank, and text uses the default font until the fonts are installed). To get the intended look and sound, install the assets by following [ASSETS.md](ASSETS.md), which lists every item with its name, author, license, source URL and the path to put it at.

### Repository layout

| Path | What |
|---|---|
| `src/Carrier.Core` | Simulation core (economy, market, politics, law, governance, people) |
| `src/Carrier.Persistence` | Save files |
| `src/Carrier.Tests`, `src/Carrier.Verification`, `src/Carrier.Play` | Tests, verification, headless auto-play |
| `unity/CarrierMock` | Unity project (the game UI) |
| `unity/CarrierMock/ArtSource` | Scripts and data that generate art and font subsets |
| `unity/cscheck`, `unity/cscheck-editor` | Type check of the Unity C# code outside the editor |
| `docs/` | Design and specifications |
| `tools/` | Checks (text width, code map, UI conventions) |

### Build

1. Build the simulation core and copy it into the Unity project. Unity reads the two DLLs from `unity/CarrierMock/Assets/Plugins/Carrier/`; they are build products and are not stored in the repository.

   ```sh
   dotnet build src/Carrier.Persistence/Carrier.Persistence.csproj -c Release -f netstandard2.1
   cp src/Carrier.Core/bin/Release/netstandard2.1/Carrier.Core.dll            unity/CarrierMock/Assets/Plugins/Carrier/
   cp src/Carrier.Persistence/bin/Release/netstandard2.1/Carrier.Persistence.dll unity/CarrierMock/Assets/Plugins/Carrier/
   ```

   (Windows: `copy` the same two files. Needs a .NET SDK that can build net8.0 and netstandard2.1.)
2. Run the tests (filter them; the full suite is slow): `dotnet test src/Carrier.Tests --filter <name>`
3. Install the third-party assets you want (fonts first) as described in [ASSETS.md](ASSETS.md).
4. Open `unity/CarrierMock` with Unity 6000.3.26f1 (WebGL module), run **Carrier Mock > Setup** once (it creates the font assets), then build for WebGL from the editor, or in batch mode with `-executeMethod MockBuilder.BuildWebGL` (output: `unity/CarrierMock/Build/WebGL`; the environment variable `CARRIER_TARGET` selects the variant, default `showcase`).
5. Only the `unityroom` build variant needs an HMAC key for the ranking, supplied at build time through `CARRIER_UNITYROOM_HMAC_FILE`; without it that variant does not build and the other variants have no ranking.

### Not included for other reasons

- IPO bell sound (`Assets/Resources/Sfx/ipo-bell.*`): the game plays a synthesized bell (`IpoBellSound` in `IpoCeremonyMovie.cs`).
- Office furniture models (`Assets/Resources/Room3D/office-shelf-wood`, `president-chair`): the president's room is built from simple procedural furniture instead.
- Intro clip `Assets/StreamingAssets/intro/office.mp4`: the intro ends after the hallway clip and goes straight to the headquarters screen.

Research notes, the Godot-era archive and the private issue tracker that the design documents and code comments refer to (`research-notes/`, `godot-edition/`, `knowhow/`, `scratch/`, task and issue IDs) are not part of this repository.

### License

The source code (C#, USS/UXML, shaders, Python and shell scripts) is licensed under the [Mozilla Public License 2.0](LICENSE). The art, text and documents made for this project (everything that is not source code, including `docs/`) are licensed under [Creative Commons Attribution-ShareAlike 4.0](LICENSE-ASSETS). Copyright (c) 2026 yukirle.

If you distribute a changed version of an MPL-licensed file, you must make that file's source available under the MPL 2.0; you may combine the files with other code, including proprietary code ([MPL 2.0 FAQ](https://www.mozilla.org/en-US/MPL/2.0/FAQ/)). Adapted art and documents must credit this project and be shared under CC BY-SA 4.0.

Third-party materials are not included (see above); they keep their own licenses when you install them, and neither the MPL 2.0 nor CC BY-SA 4.0 applies to them. [ASSETS.md](ASSETS.md) lists them with their licenses, and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) lists the third-party data and tools that this repository's content is derived from. Unity packages (Localization, Addressables, etc.) are referenced by `Packages/manifest.json` and fetched from Unity's registry under their own terms.

The faces of the people in the game were made from parts built from rough sketches drawn with AI (`Assets/Resources/FaceParts`).

---

## 日本語

**第４の通信キャリア**（英題 The Fourth Carrier）は、架空の国の通信キャリアを経営する本格経営シミュレーションです。経済・政治・法が本当に損益に効きます。プレイヤーは社長で、部下が起案した稟議を読んで決め、経営会議で次の期の重みを決めます。四半期ごとに、読む（決算・加入者・品質・競合・規制）→ 決める → 確定する、を繰り返します。財務三表・資金調達・株式市場、選挙、周波数オークション、免許が主戦場です。

- 動作環境: Unity 6000.3（UI Toolkit）・WebGL 960×540・マウスか指だけ
- 計算の層: C# の `Carrier.Core`（netstandard2.1・Unity に依存しない・シードで決定的）
- 画面の言語: 23 ロケール（`unity/CarrierMock/Assets/Localization/`）
- 設計: `docs/`（入口は `docs/concept.md`）

### 第三者の素材は同梱していません

**このリポジトリには、本作のために作った物だけが入っています。第三者の書体・音楽・効果音・3D モデル・アイコン・画像は同梱していません。** 無くてもビルドして動きます（音は鳴らず、建物は単純な箱、アイコンは空白、書体を入れるまで文字は既定の書体になります）。本来の見た目と音にするには、[ASSETS.md](ASSETS.md) の手順で素材を入れてください。素材ごとに名前・作者・ライセンス・取得先の URL・置くパスを並べてあります。

### 構成

| パス | 内容 |
|---|---|
| `src/Carrier.Core` | 計算の層（経済・市場・政治・法・統治・人） |
| `src/Carrier.Persistence` | セーブ |
| `src/Carrier.Tests`・`Carrier.Verification`・`Carrier.Play` | 試験・検証・自動プレイ |
| `unity/CarrierMock` | Unity のプロジェクト（ゲームの画面） |
| `unity/CarrierMock/ArtSource` | 絵と書体の絞り込みを作る台本・データ |
| `unity/cscheck`・`unity/cscheck-editor` | Unity の C# をエディタの外で型検査する |
| `docs/` | 設計と仕様 |
| `tools/` | 検査（字幅・コードの地図・UI 規約） |

### ビルド

1. 計算の層をビルドして Unity のプロジェクトへ置きます。Unity は `unity/CarrierMock/Assets/Plugins/Carrier/` の 2 つの DLL を読みます。DLL はビルドの生成物なのでリポジトリには入っていません。

   ```sh
   dotnet build src/Carrier.Persistence/Carrier.Persistence.csproj -c Release -f netstandard2.1
   cp src/Carrier.Core/bin/Release/netstandard2.1/Carrier.Core.dll            unity/CarrierMock/Assets/Plugins/Carrier/
   cp src/Carrier.Persistence/bin/Release/netstandard2.1/Carrier.Persistence.dll unity/CarrierMock/Assets/Plugins/Carrier/
   ```

   （Windows では同じ 2 ファイルを `copy` します。net8.0 と netstandard2.1 を作れる .NET SDK が要ります。）
2. 試験は絞って実行します（全件は遅い）: `dotnet test src/Carrier.Tests --filter <名前>`
3. 入れたい第三者の素材（まず書体）を [ASSETS.md](ASSETS.md) のとおりに入れます。
4. Unity 6000.3.26f1（WebGL モジュール）で `unity/CarrierMock` を開き、**Carrier Mock > Setup** を一度実行して（書体アセットが作られます）、エディタから WebGL をビルドします。バッチなら `-executeMethod MockBuilder.BuildWebGL`（出力は `unity/CarrierMock/Build/WebGL`・環境変数 `CARRIER_TARGET` で版を選ぶ・既定は `showcase`）。
5. ランキングの HMAC 鍵が要るのは `unityroom` の版だけです。ビルド時に `CARRIER_UNITYROOM_HMAC_FILE` で渡します。無いとその版はビルドできず、ほかの版にはランキングがありません。

### そのほかの入っていない物

- 上場の式典の鐘の音（`Assets/Resources/Sfx/ipo-bell.*`）: 合成した鐘を鳴らします（`IpoCeremonyMovie.cs` の `IpoBellSound`）。
- 事務所の家具のモデル（`Assets/Resources/Room3D/office-shelf-wood`・`president-chair`）: 社長室は手で組んだ簡素な家具になります。
- 序章の動画 `Assets/StreamingAssets/intro/office.mp4`: 序章は廊下の動画で終わり、そのまま本社の画面へ進みます。

設計の文書やコードのコメントが指す調べのノート・Godot 時代の保管・非公開の課題管理（`research-notes/`・`godot-edition/`・`knowhow/`・`scratch/`・課題とタスクの ID）もこのリポジトリには含みません。

### ライセンス

ソースコード（C#・USS/UXML・シェーダー・Python とシェルのスクリプト）は [Mozilla Public License 2.0](LICENSE)、本作のために作った絵・文・文書（ソースコード以外の全部・`docs/` を含む）は [クリエイティブ・コモンズ 表示-継承 4.0](LICENSE-ASSETS) です（Copyright (c) 2026 yukirle）。

MPL のファイルを変えて配るときは、そのファイルのソースを MPL 2.0 で公開してください。ほかのコード（閉じたコードを含む）と組み合わせて配ることはできます。絵と文書を改変して使うときは、本作の名前を示し、CC BY-SA 4.0 で公開してください。

第三者の素材は同梱していません。入れた素材はそれぞれのライセンスに従い、MPL 2.0 と CC BY-SA 4.0 は及びません。素材とライセンスは [ASSETS.md](ASSETS.md)、このリポジトリの内容の元になった第三者のデータ・道具は [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) にあります。Unity のパッケージ（Localization・Addressables など）は `Packages/manifest.json` が指し、Unity のレジストリから各自の規約で取得されます。

人の顔の絵は、AI で描いた下絵を部品にして作りました（`Assets/Resources/FaceParts`）。
