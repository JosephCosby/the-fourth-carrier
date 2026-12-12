# Third-party assets (not included) / 第三者の素材（同梱していません）

*[English](#english) | [日本語](#日本語)*

---

## English

This repository contains only material made for this project. **No third-party asset (font, music, sound effect, 3D model, icon, image) is bundled.** The game is built to run without them: missing sounds are silent, missing 3D building models are replaced by plain boxes, missing icons are blank, and missing fonts fall back to the default font (Japanese and some other scripts will not display until the fonts are installed). To get the intended look and sound, download the items below from their sources and put them at the listed paths.

All paths are relative to `unity/CarrierMock/`. Unity needs no `.meta` files from you; it creates them when it imports the files. The folders are listed in `.gitignore`, so installed assets are not committed by accident. If you redistribute a build that includes these assets, follow each license (attribution for CC BY works is in `THIRD_PARTY_NOTICES.md`; the game's credits screen lists them as well).

### 1. Fonts (SIL Open Font License 1.1)

Put the original font files in `ArtSource/fonts/`, then run `python ArtSource/subset-fonts.py` (needs `fonttools`). It writes the subset fonts to `Assets/Fonts/`. Then, in the Unity editor, run the menu **Carrier Mock > Setup**, which creates the font assets (`Assets/Fonts/*.asset`) that the USS files refer to. Alternatively copy the full fonts straight into `Assets/Fonts/` (larger WebGL build) and run **Carrier Mock > Setup**.

| File name | Font | Author / copyright | License | Source |
|---|---|---|---|---|
| `NotoSansJP-Regular.otf`, `NotoSansJP-Bold.otf` | Noto Sans JP | © 2014-2021 Adobe | OFL 1.1 | https://fonts.google.com/noto/specimen/Noto+Sans+JP |
| `NotoSerifJP-Regular.otf`, `NotoSerifJP-Bold.otf` | Noto Serif JP | © 2017-2024 Adobe | OFL 1.1 | https://fonts.google.com/noto/specimen/Noto+Serif+JP |
| `NotoSans-Regular.ttf`, `NotoSans-Bold.ttf` | Noto Sans | © 2022 The Noto Project Authors | OFL 1.1 | https://fonts.google.com/noto/specimen/Noto+Sans |
| `NotoSansKR-Regular.otf`, `NotoSansKR-Bold.otf` | Noto Sans KR | © 2014-2021 Adobe | OFL 1.1 | https://fonts.google.com/noto/specimen/Noto+Sans+KR |
| `NotoSansTC-Regular.otf`, `NotoSansTC-Bold.otf` | Noto Sans TC | © 2014-2021 Adobe | OFL 1.1 | https://fonts.google.com/noto/specimen/Noto+Sans+TC |
| `YujiSyuku-Regular.ttf` (only for `ArtSource/make-scroll.py`) | Yuji Syuku | The Yuji Project Authors | OFL 1.1 | https://fonts.google.com/specimen/Yuji+Syuku |

Use static (non-variable) font files with these names. OFL 1.1 text: https://openfontlicense.org/

### 2. Music (`Assets/Resources/Bgm/`)

| Place at | Work | Author | License | Source |
|---|---|---|---|---|
| `Assets/Resources/Bgm/clear.ogg` | "Life Triumph" (loop version) | Marcelo Fernández (marcelofg55) | CC BY 4.0 | https://opengameart.org/content/life-triumph |
| `Assets/Resources/Bgm/contemplation.ogg`, `contemplation-menu.ogg` (two tracks of the same work; the same file may be used for both) | "Contemplation" | bart | CC BY 3.0 | https://opengameart.org/content/contemplation |
| `Assets/Resources/Bgm/ipo.mp3` | "Happy Clappy Loop" | OwlishMedia | CC0 | https://opengameart.org/content/happy-clappy-loop |
| `Assets/Resources/Bgm/vote.ogg` | "tension and distress" | allen yatsura | CC0 | https://opengameart.org/content/tension-and-distress |
| `Assets/Resources/Bgm/gameover.ogg` | "Emotional piano loop" | extenz | CC0 | https://opengameart.org/content/emotional-piano-loop |

### 3. Sound effects (`Assets/Resources/Sfx/`, Freesound unless noted)

| Place at | Work | Author | License | Source |
|---|---|---|---|---|
| `Assets/Resources/Sfx/click.ogg` | "UI Click Soft Tap" | Qvantor | CC0 | https://freesound.org/s/878237/ |
| `Assets/Resources/Sfx/open.ogg` | "UI Click Wooden" | Qvantor | CC0 | https://freesound.org/s/878238/ |
| `Assets/Resources/Sfx/chime.ogg` | "UI Toast Notification" | Qvantor | CC0 | https://freesound.org/s/878254/ |
| `Assets/Resources/Sfx/period.ogg` | "Item Get" | Qvantor | CC0 | https://freesound.org/s/878616/ |
| `Assets/Resources/Sfx/achieve.ogg` | "Short Success Sound Glockenspiel Treasure Video Game.mp3" | FunWithSound | CC0 | https://freesound.org/s/456965/ |
| `Assets/Resources/Sfx/deny.ogg` | "Error Wooden" | original_sound | CC BY 3.0 | https://freesound.org/s/366103/ |
| `Assets/Resources/Sfx/gavel.ogg` | "Gavel" | ScienceWitch | CC BY 4.0 | https://freesound.org/s/762733/ |
| `Assets/Resources/Sfx/tick.ogg` | Interface Sounds, `Audio/tick_001.ogg` | Kenney | CC0 | https://kenney.nl/assets/interface-sounds |

### 4. Paper, door, stamp and pen sounds (`Assets/Resources/Foley/<cue>/`, `Assets/Resources/Ambient/`; Freesound, CC0)

The game picks one file at random from a cue folder (any file name, any number of files). The original files were cut from the samples and level-matched; any trimmed copy of the listed sample works.

| Place at | Work | Author | Source |
|---|---|---|---|
| `Foley/paper/OnlyOz-828802.ogg` | "Paper Page Flip" | OnlyOz | https://freesound.org/s/828802/ |
| `Foley/paper/12beesinatrenchcoat-653954-<n>.ogg` (single page flips cut from the sample) | "paper flipping.wav" | 12beesinatrenchcoat | https://freesound.org/s/653954/ |
| `Foley/paper/jakobhandersen-181055.ogg` | "handle_paper_1.wav" | jakobhandersen | https://freesound.org/s/181055/ |
| `Foley/place/stubb-406586.ogg` | "Picture Drop_Heavy Paper_Near_Mono" | _stubb | https://freesound.org/s/406586/ |
| `Foley/place/Ferguido-272496.ogg` | "Slapping_Paper_Down_On_table_with_reverb.wav" | Ferguido | https://freesound.org/s/272496/ |
| `Foley/stack/stack-sheyvan.ogg` | "Dropping Paperstack" | Sheyvan | https://freesound.org/s/524752/ |
| `Foley/stack/stack-davestalker.ogg` | "Drop Stack of Paper-whoomp.wav" | DAVESTALKER | https://freesound.org/s/416416/ |
| `Foley/stamp/whammy-514486-<n>.ogg` (single stamps cut from the sample) | "Office stamp" | whammy | https://freesound.org/s/514486/ |
| `Foley/door/JL_barrett-152969.ogg` | "008_door_opening.wav" | JL_barrett | https://freesound.org/s/152969/ |
| `Foley/knock/muhammadalmonajed-639114.ogg` | "muhammadalmonajed_knocking on door_01.wav" | muhammadalmonajed | https://freesound.org/s/639114/ |
| `Foley/pen/growlerr-333028.ogg` | "Pen_writing_on_paper_2.mp3" | growlerr | https://freesound.org/s/333028/ |
| `Ambient/office.ogg` (60 s loop) | "Office ambience.wav" | Chelly01 | https://freesound.org/s/541117/ |

(All paths in this table are under `Assets/Resources/`.)

### 5. 3D buildings (CC0; `Assets/Resources/AreaKenney/`, `Assets/Resources/TitleKenney/`)

Copy the pack's FBX files together with its `Textures/` folder (`colormap.png`) into the listed folder, and keep the pack's `License.txt` beside them. Without them the map screens draw plain boxes and the title scene omits the buildings.

| Place at | Pack | Author | License | Source | Files used by the game |
|---|---|---|---|---|---|
| `Assets/Resources/AreaKenney/commercial/` | City Kit (Commercial) 2.1 | Kenney | CC0 | https://kenney.nl/assets/city-kit-commercial | `building-a` to `-n`, `building-skyscraper-a` to `-e`, `low-detail-building-a` to `-n`, `low-detail-building-wide-a`, `-b` |
| `Assets/Resources/AreaKenney/suburban/` | City Kit (Suburban) 2.0 | Kenney | CC0 | https://kenney.nl/assets/city-kit-suburban | `building-type-a` to `-u`, `tree-large`, `tree-small` |
| `Assets/Resources/AreaKenney/modular/` | Modular Buildings 2.1 | Kenney | CC0 | https://kenney.nl/assets/modular-buildings | `building-sample-house-a` to `-c`, `building-sample-tower-a` to `-d` |
| `Assets/Resources/AreaKenney/quaternius/` | Ultimate Textured Building Pack (Dec 2019) | Quaternius | CC0 | https://opengameart.org/content/lowpoly-buildings-pack | the `*Story*.fbx` files (26) and `Textures/Texture_*.png` (12) |
| `Assets/Resources/TitleKenney/commercial/` | City Kit (Commercial) | Kenney | CC0 | https://kenney.nl/assets/city-kit-commercial | `building-a` to `-h`, `detail-awning`, `detail-awning-wide`, `low-detail-building-a` to `-d` |
| `Assets/Resources/TitleKenney/suburban/` | City Kit (Suburban) | Kenney | CC0 | https://kenney.nl/assets/city-kit-suburban | `building-type-a` to `-h`, `fence-1x3`, `planter`, `tree-large`, `tree-small` |
| `Assets/Resources/TitleKenney/roads/` | City Kit (Roads) 2.2 | Kenney | CC0 | https://kenney.nl/assets/city-kit-roads | `electricity-pole`, `electricity-wires`, `light-square`, `road-crossing`, `road-crossroad`, `road-intersection`, `road-straight`, `tile-low`, `traffic-light` |

### 6. Icons (MIT; `Assets/Art/Icons/`)

Fluent UI System Icons by Microsoft (Copyright (c) 2020 Microsoft Corporation), MIT License, https://github.com/microsoft/fluentui-system-icons. Download the SVG of the named icon and set its fill color to the value given. Without them the small icons in the header, the tabs and the secretary's bell are blank. Keep the MIT license text beside them as `Assets/Art/Icons/FluentSystemIcons-MIT.txt`.

| Place at (`Assets/Art/Icons/`) | Fluent icon | Fill |
|---|---|---|
| `alert-24-regular-ink.svg` | Alert 24 Regular | `#344F48` |
| `checkbox-checked-24-regular-ink.svg` | Checkbox Checked 24 Regular | `#344F48` |
| `checkbox-checked-24-regular-paper.svg` | Checkbox Checked 24 Regular | `#FFF9E9` |
| `checkmark-circle-16-filled-green.svg` | Checkmark Circle 16 Filled | `#2F7A4B` |
| `clock-24-regular-ink.svg` | Clock 24 Regular | `#344F48` |
| `clock-24-regular-paper.svg` | Clock 24 Regular | `#FFF9E9` |
| `dismiss-24-regular-red.svg` | Dismiss 24 Regular | `#B5483A` |
| `dismiss-circle-16-filled-red.svg` | Dismiss Circle 16 Filled | `#B5483A` |
| `settings-24-regular.svg` | Settings 24 Regular | `#F6F0DD` |
| `warning-16-filled-amber.svg` | Warning 16 Filled | `#B8860B` |

### 7. Emote images (CC0; `Assets/Art/Textures/`)

Kenney, Emotes Pack, https://kenney.nl/assets/emotes-pack (CC0). Without them the two speech-bubble marks in the office screen are blank.

| Place at | File in the pack |
|---|---|
| `Assets/Art/Textures/emote_dots3.png` | `PNG/Vector/Style 1/emote_dots3.png` |
| `Assets/Art/Textures/emote_exclamation.png` | `PNG/Vector/Style 1/emote_exclamation.png` |

### 8. Name tables for non-Japanese screens (generated; `Assets/UI/Common/Resources/Common/`)

Without these two files the people's names are shown in their Japanese form in every language.

| Place at | How to make it | Source data | License |
|---|---|---|---|
| `name-locale.txt` | `pip install --target <folder> faker`, then `python ArtSource/name-locale.py <folder>` | Faker (joke2k, Copyright (c) 2012 Daniele Faraglia), https://github.com/joke2k/faker | MIT |
| `name-romaji.txt` | with SudachiPy and SudachiDict installed: `python ArtSource/name-romaji.py` | SudachiPy / SudachiDict (Works Applications), https://github.com/WorksApplications/SudachiPy | Apache-2.0 |

### 9. Not available (not redistributable)

| Item | Place at | Without it |
|---|---|---|
| IPO bell sound "Hansho" by On-Jin (https://on-jin.com/) | `Assets/Resources/Sfx/ipo-bell.*` | a synthesized bell is played. Check the terms of use at https://on-jin.com/kiyaku.php before using it |
| Two office-furniture 3D models (a wooden shelf and a president's chair; 3D MODEL JAPAN free data, https://3dmodel.jp/) | `Assets/Resources/Room3D/office-shelf-wood.fbx`, `president-chair.3ds` | the president's room uses procedural furniture. Check the site's terms before using them |
| Intro clip `office.mp4` (renders of the president's room that show those models) | `Assets/StreamingAssets/intro/office.mp4` | the intro ends after the hallway clip and goes to the headquarters screen |

---

## 日本語

このリポジトリには、本作のために作った物だけが入っています。**第三者の素材（書体・音楽・効果音・3D モデル・アイコン・画像）は 1 つも同梱していません。** 無くても動くように作ってあります。無い音は鳴らず、無い 3D の建物は単純な箱になり、無いアイコンは空白になり、無い書体は既定の書体になります（日本語などは書体を入れるまで表示されません）。本来の見た目と音にするには、下の素材を取得先から入手し、書いたパスに置いてください。

パスはすべて `unity/CarrierMock/` からの相対です。`.meta` は置かなくて構いません（Unity が取り込むときに作ります）。置き場は `.gitignore` に入れてあるので、入れた素材を誤ってコミットすることはありません。素材を入れたビルドを配るときは、各ライセンスに従ってください（CC BY の表記の文は `THIRD_PARTY_NOTICES.md`、ゲームのクレジット画面にも同じ一覧があります）。

### 1. 書体（SIL Open Font License 1.1）

元の書体を `ArtSource/fonts/` に置き、`python ArtSource/subset-fonts.py`（`fonttools` が要る）を実行すると、絞り込んだ書体が `Assets/Fonts/` に作られます。そのあと Unity のメニュー **Carrier Mock > Setup** を実行すると、USS が指す書体アセット（`Assets/Fonts/*.asset`）が作られます。絞り込まずに、書体をそのまま `Assets/Fonts/` に置いて **Carrier Mock > Setup** を実行してもかまいません（WebGL のビルドは大きくなります）。

表は英語の節と同じです（ファイル名・書体・作者・ライセンス・取得先）。静的な書体ファイル（可変書体でない物）を表のファイル名で置いてください。OFL 1.1 の本文: https://openfontlicense.org/

### 2〜4. 音楽・効果音・紙や扉の音

音楽は `Assets/Resources/Bgm/`、効果音は `Assets/Resources/Sfx/`、紙・扉・判子・ペンの音は `Assets/Resources/Foley/<種類>/`、環境音は `Assets/Resources/Ambient/office.ogg` に置きます。作品名・作者・ライセンス・取得先・ファイル名の対応は英語の節の表 2〜4 のとおりです。Foley の種類のフォルダは、中のファイルからランダムに 1 本選ぶので、ファイル名も本数も自由です（元は標本を切り出して音量をそろえた物。載せた標本を切り出した物なら何でも使えます）。音が無ければ鳴りません。

### 5. 3D の建物（CC0）

Kenney・Quaternius の素材集の FBX と `Textures/`（`colormap.png`）を、英語の節の表 5 のフォルダに置き、素材集の `License.txt` も隣に置いてください。無ければ地図の画面は単純な箱で建物を描き、タイトルの場面は建物を出しません。

### 6. アイコン（MIT）

Microsoft の Fluent UI System Icons（https://github.com/microsoft/fluentui-system-icons・MIT）の SVG を取得し、表 6 の色で塗りを指定して `Assets/Art/Icons/` に置きます。MIT の本文は `Assets/Art/Icons/FluentSystemIcons-MIT.txt` として隣に置きます。無ければ上の帯・タブ・秘書の鈴の小さなアイコンは空白になります。

### 7. 吹き出しの印（CC0）

Kenney の Emotes Pack（https://kenney.nl/assets/emotes-pack）の `PNG/Vector/Style 1/emote_dots3.png` と `emote_exclamation.png` を `Assets/Art/Textures/` に置きます。無ければ事務所の画面の 2 つの印は空白です。

### 8. 日本語以外の画面の人名の表（生成）

`Assets/UI/Common/Resources/Common/name-locale.txt`（Faker・MIT から `ArtSource/name-locale.py` で作る）と `name-romaji.txt`（SudachiPy・SudachiDict・Apache-2.0 から `ArtSource/name-romaji.py` で作る）。無ければ、どの言語でも人名は日本語のまま出ます。手順は英語の節の表 8。

### 9. 入手できない物（再配布できない）

- 上場の鐘の音（On-Jin「半鐘」）: `Assets/Resources/Sfx/ipo-bell.*`。無ければ合成した鐘が鳴ります。使う前に https://on-jin.com/kiyaku.php の規約を確かめてください。
- 事務所の家具の 3D モデル 2 点（木の書棚・社長の椅子。3D MODEL JAPAN の無料データ）: `Assets/Resources/Room3D/office-shelf-wood.fbx`・`president-chair.3ds`。無ければ社長室は手で組んだ家具になります。サイトの規約を確かめてから使ってください。
- 序章の動画 `Assets/StreamingAssets/intro/office.mp4`（上のモデルが写る社長室の絵）: 無ければ序章は廊下の動画で終わり、そのまま本社の画面へ進みます。
