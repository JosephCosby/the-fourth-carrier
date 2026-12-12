using System;
using UnityEngine;
using UnityEngine.UIElements;

// 起動画面（設計 docs/showcase/fullgame-flow.md「行き来の全体図」）。上の帯は出さない。
// 撮影の手順が押すボタンの中心（左の板の縦の並び）: 新しく始める (160,258)・続きから (160,312)・ロード (160,384)・
// 作品情報 (160,432)・設定 (160,480)・見本の一覧 (88,520)。unityroom の版（ロードが無く、続きからは端末に保存があるときだけ）は
// 保存が無いとき 作品情報 (160,312)・設定 (160,360)・見本の一覧 (88,400)。保存があるときは続きから (160,312) が入り、下が 1 段ずつ下がる。設定の紙の中（紙は動かしていない）:
// やさしい言葉 (480,226)・正式な業務の言葉 (480,306)・設定を閉じる (714,104)。
public sealed class TitleView
{
    // 題字（1 か所で直す）。改行はユーザーの答え（2026-11-10「第４の」で改行・通信キャリアを 2 行目に）
    // 場面は 7 秒動かし、前後を 0.4 秒の暗転で入れ替える。根拠: 虎の巻 title-motion-values.md（写真 1 枚の既定は 5 秒で作品に合わせて変える・寄りをゆっくり見せるため長めに取る／暗転の例は 250〜500ms）
    private const float SceneSeconds = 7f;
    private const float FadeSeconds = 0.4f;
    private const float CycleSeconds = SceneSeconds + 2 * FadeSeconds;
    // 撮影の口の 1 場面の長さ（撮影 1 枚ごとの遅れ（約 1.5 秒）を吸うため 30 秒）
    private const float StepSeconds = 30f;
    // 根拠: 発注書（積んだ高さ約 650px と窓 540px の差）・社内の画面の階の高さ 104px と屋上 24px
    private const float StackRise = 24f + 6 * 104f - 540f;
    // 根拠: なし（PM の値・背景の街は建物の動きの半分の速さ）
    private const float CityLag = StackRise / 2f;

    private readonly VisualElement _root;
    private readonly VisualElement _menu;
    private readonly Action _onGallery;
    private VisualElement _settings;
    private VisualElement _gallery;
    private TitleScene[] _scenes;
    private VisualElement _scrim;
    private float _started;
    private int _shown = -1;

    private sealed class TitleScene
    {
        public VisualElement Root;
        public VisualElement Art;
        public bool Ready = true;
        public Action<float> Move;
    }

    public VisualElement Root => _root;

    public TitleView(Action onContinue, Action onNew, Action onGallery)
    {
        _root = new VisualElement { name = "titleView" };
        ScreenTag.Mark(_root, 1, "タイトル");
        _root.AddToClassList("title");
        WoodGrain.Apply(_root);
        var sheet = Resources.Load<StyleSheet>("Title/Title");
        if (sheet == null) Debug.LogWarning("TitleView: Title.uss could not be loaded from Resources.");
        else _root.styleSheets.Add(sheet);

        // 根拠: 発注書（左 0〜320 の暗い板・右 320〜960 が場面の窓）・scratch/dec097/title/title-mocks.html 案 B
        _root.Add(Art("title__board"));
        _root.Add(BuildWindow());

        // 題字はロゴの絵（F1 マゼンタ／F3 深緑・ユーザーが選んだ 2 案・タスク 20261117-4c85c18b）。どちらを出すかは配色の設定（Theme）で USS が決める
        Theme.Apply(_root);
        // 日本語以外は英語の題字（The Fourth Carrier・20261201-775b866f）、繁体字は繁体字の題字（20261201-0545b074）。USS が .lang--other・.lang--zh-tw の下で絵を替える
        _root.AddToClassList(L.IsJapanese ? "lang--ja" : "lang--other");
        if (L.Code == "zh-TW") _root.AddToClassList("lang--zh-tw");
        _root.Add(Art("title__logo"));
#if EARLYACCESS
        // 関所が無いので「4年で終える」を約束しない（20261202-aac35fd8）。通常版は期限なしで全国キャリアを目指す（docs/showcase/normal-edition.md）
        _root.Add(Text(GameRun.Start.IsNormalEdition ? L.T("創業から全国キャリアへ") : L.T("上場を目指す最長10年"), "title__mode-name"));
#else
        _root.Add(Text(GameRun.Start.IsNormalEdition ? L.T("創業から全国キャリアへ") : L.T("上場を目指す4年・最長10年"), "title__mode-name"));
#endif

        _menu = new VisualElement { name = "titleMenu" };
        _menu.AddToClassList("title__menu");
        _root.Add(_menu);

        // 根拠: 虎の巻 title-screen-frames.md「共通して見えた型」5（主の項目だけ色で目立たせる）・発注書（主ボタンは金）
        AddMenuItem(_menu, Button(L.T("新しく始める"), () => { GameRun.NextStartFounding = false; onNew(); }, "title__btn--main"));
#if (EARLYACCESS || UNITY_EDITOR) && !NORMAL
        // アーリーアクセス版だけ（通常版は「新しく始める」が創業から）: IPO 直前の会社でなく、免許 1 枚と創業の資本から 1年度を始める（人の答え 20261208-3ceed3fa「創業期からでもできるようにする」・20261208-0bdcbdf0）
        AddMenuItem(_menu, Button(L.T("創業から始める"), () => { GameRun.NextStartFounding = true; onNew(); }, "title__btn--sub"));
#endif
        // 続きから: 進行中の世界か、期の始めに端末へ残した保存（AutoSave）に戻る。unityroom の版は保存があるときだけ出す（MockBuilder が UNITYROOM を付ける）
#if UNITYROOM
        if (AutoSave.Exists) AddMenuItem(_menu, Button("続きから", onContinue, "title__btn--sub"));
#else
        AddMenuItem(_menu, Button(L.T("続きから"), onContinue, "title__btn--sub"));
#endif
        // 根拠: fullgame-flow.md 表 86 行（作品情報）。並びの位置（設定の上）は実装の判断
        AddMenuItem(_menu, Button(L.T("作品情報"), OpenInfo, "title__info-open"));
#if !UNITYROOM || EARLYACCESS
        // 言語の切り替えはアーリーアクセス版から（20261201-d623f9db）。作品情報と同じ見た目で設定の上に置く
        AddMenuItem(_menu, Button(L.T("言語 / Language"), OpenLanguages, "title__info-open"));
#endif
        _onGallery = onGallery;
        // 根拠: 実装の判断（左の板の縦の並びの最後・見本の一覧はこの次）
        _settings = Button(L.T("設定"), OpenSettings, "title__settings-open");
        AddMenuItem(_menu, _settings);
        SyncGallery();
    }

    // 場面の窓（右 320〜960・640×540）。4 つの場面を最初に全部作り、表示を DisplayStyle で切り替える
    private VisualElement BuildWindow()
    {
        var window = Art("title__window");
        // 場面と並びはユーザーの答え（20261126-97d21506・20261126-d89db8ee・20261126-792681a0: 昼の本社・会議・誠実の掛け軸の寄り・地図・夜の社長室の順）。
        // 掛け軸と夜の社長室は本社の 3D の部屋を実行中に描いた止め絵で、描けるまで（描けなければずっと）飛ばす。
        // 会議の部屋も実行中の 3D（ラフ画の処理つき）を描いた止め絵に替え、描けるまでは書き出しの絵を出す
        _scrollScene = RoomStillScene("title__room-scroll", 1.05f, false);
        _nightRoomScene = RoomStillScene("title__room-night", 1.06f, false);
        _meetingScene = RoomStillScene("title__meeting", 1.06f, true);
        // 携帯ショップと鉄塔は実行中に組む外の場面（20261126-be165178 の答え）。昼の外から夕暮れ、夜の社長室へ移る並び
        _shopScene = RoomStillScene("title__outdoor", 1.05f, false);
        _towerScene = TowerScene();
        // 上場の会場の株価の帯（20261126-b5f50363 の答え）。式典と同じ会場と帯を実行中に組んで描く
        _tickerScene = RoomStillScene("title__outdoor", 1.05f, false);
        _scenes = new[] { HeadquartersScene(), _meetingScene, _scrollScene, MapScene(), _shopScene, _towerScene, _tickerScene, _nightRoomScene };
        foreach (var scene in _scenes) window.Add(scene.Root);
        RefreshActive();
        _scrim = Art("title__scrim");
        window.Add(_scrim);
        _started = MotionClock.Now;
        Tick();
        // 根拠: なし（実装の判断・約 30 回/秒）。動きは経過時間から計算する（呼び出しの回数では数えない）
        _root.schedule.Execute(Tick).Every(33);
        // 部屋を組むのは最初の絵が出てから（題字とボタンを先に出す）。0.5 秒は根拠: なし（PM の値）
        _root.schedule.Execute(PrepareRoomStills).StartingIn(500);
        _root.RegisterCallback<DetachFromPanelEvent>(_ => ReleaseRoomStills());
        return window;
    }

    private TitleScene _scrollScene;
    private TitleScene _nightRoomScene;
    private TitleScene _meetingScene;
    private RenderTexture _meetingStill;
    private TitleScene _shopScene;
    private TitleScene _towerScene;
    private RenderTexture _shopStill;
    private RenderTexture _towerStill;
    private TitleScene _tickerScene;
    private RenderTexture _tickerStill;
    private CeremonyText _tickerText;
    private IpoHall _tickerHall;
    private VisualElement[] _rings;
    private TitleScene[] _active;
    private RenderTexture _scrollStill;
    private RenderTexture _nightStill;

    private void RefreshActive()
    {
        _active = Array.FindAll(_scenes, s => s.Ready);
        _shown = -1;
    }

    // 本社の部屋（HqProposalView と同じ 1 つ）を組み、掛け軸の寄りとコマ 0 の 2 枚を描いて写す。部屋の置き場はすぐ放す（本社の画面が開くとき作り直す）
    // 止め絵は 1 段ずつ別のコマで作る（全部を 1 コマで作ると Editor で 2.7 秒、ボタンが効かなくなった）。段の間は根拠: なし（PM の値）
    private const long StepGapMs = 200;

    private void PrepareRoomStills()
    {
        // 本社の部屋は組むのが一番重い（Editor で約 1.8 秒）ので最後に回す
        // 株価の帯は字の絵ができるのを待つので、ほかの段の後に自分で続きを回す（PrepareTickerText）
        var steps = new Action[] { PrepareShopSign, PrepareMeeting, PrepareTower, PrepareShop, PrepareHq, PrepareTickerText };
        var next = 0;
        void Run()
        {
            if (_root.panel == null || next >= steps.Length) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var step = steps[next++];
            // 1 段が落ちても後の段は続ける（落ちた場面は Ready にならず飛ばされる）
            try { step(); }
            catch (Exception error) { Debug.LogWarning("TitleView: " + step.Method.Name + " が落ちた: " + error.Message); }
            RefreshActive();
            Debug.Log("[title3d] " + step.Method.Name + " ms=" + watch.ElapsedMilliseconds);
            _root.schedule.Execute(Run).StartingIn(StepGapMs);
        }
        Run();
    }

    private void PrepareMeeting()
    {
        _meetingStill = MeetingStill();
        Show(_meetingScene, _meetingStill);
    }

    private void PrepareHq()
    {
        if (!HqProposalView.EnsureRoom3D()) return;
        var view = HqProposalView.Room3D;
        try
        {
            // 根拠: なし（PM の値・掛け軸が縦の 8 割）
            _scrollStill = Still(view, view.PoseToward("scroll", 0.8f));
            _nightStill = Still(view, HqRoomView.CameraPoseAt(0, view.Motion));
        }
        catch (Exception error)
        {
            Debug.LogWarning("TitleView: 部屋の止め絵を描けない: " + error.Message);
        }
        HqProposalView.ReleaseRoom3DTargets();
        Show(_scrollScene, _scrollStill);
        Show(_nightRoomScene, _nightStill);
    }

    // 看板の店名の字の絵（印と社名・取締役会の奥の画面と同じ部品）。作ってから 2 コマ後に描けるので、店を組む段より前の段で作る
    private CeremonyText _shopSign;

    private void PrepareShopSign()
    {
        try { _shopSign = CeremonyText.BoardScreen(AppHeader.CompanyName, TitleSceneBuilder.SignWidth, TitleSceneBuilder.SignHeight, TitleSceneBuilder.SignGround); }
        catch (Exception error)
        {
            Debug.LogWarning("TitleView: 看板の字を作れない: " + error.Message);
        }
    }

    private void PrepareShop()
    {
        var sign = _shopSign;
        _shopSign = null;
        try
        {
            // 字の絵がまだ描けていなければ、看板は字の無い帯のまま組む
            _shopStill = TitleSceneBuilder.Shop(sign != null && sign.Ready ? sign.Screen : null).Picture;
        }
        catch (Exception error)
        {
            Debug.LogWarning("TitleView: ショップの場面を描けない: " + error.Message);
        }
        finally
        {
            sign?.Dispose();
        }
        Show(_shopScene, _shopStill);
    }

    private void PrepareTower()
    {
        try
        {
            var tower = TitleSceneBuilder.Tower();
            _towerStill = tower.Picture;
            PlaceRings(tower.Source);
        }
        catch (Exception error)
        {
            Debug.LogWarning("TitleView: 鉄塔の場面を描けない: " + error.Message);
        }
        Show(_towerScene, _towerStill);
    }

    // 帯の銘柄はゲームの前で市場が無いので、他社の名前に起動ごとの適当な騰落を付ける（ユーザーの答え: 特例として適当な値でよい）。幅は根拠: なし（PM の値・1 期の騰落の目安）
    private const double TickerSwing = 4.5;

    private void PrepareTickerText()
    {
        var random = new System.Random();
        var stocks = new System.Collections.Generic.List<string>();
        for (var c = 1; c < WorldNames.Companies.Length; c++)
            stocks.Add(IpoCeremonyMovie.StockLine(WorldNames.Company(c), Math.Round((random.NextDouble() * 2.0 - 1.0) * TickerSwing, 1)));
        try { _tickerText = new CeremonyText(AppHeader.CompanyName, stocks); }
        catch (Exception error)
        {
            Debug.LogWarning("TitleView: 株価の帯の字を作れない: " + error.Message);
            return;
        }
        WaitTickerText(0);
    }

    // 字の絵は作ってから 2 コマ後に描ける（CeremonyText.Ready）。100ms おきに 30 回・3 秒まで（根拠: なし（PM の値））
    private const int TickerWaitTries = 30;
    private const long TickerWaitMs = 100;

    private void WaitTickerText(int tries)
    {
        _root.schedule.Execute(() =>
        {
            if (_root.panel == null || _tickerText == null) return;
            if (!_tickerText.Ready && tries < TickerWaitTries)
            {
                WaitTickerText(tries + 1);
                return;
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            PrepareTickerHall();
            Debug.Log("[title3d] PrepareTickerHall ms=" + watch.ElapsedMilliseconds + " tries=" + tries);
            _root.schedule.Execute(() =>
            {
                if (_root.panel == null) return;
                var draw = System.Diagnostics.Stopwatch.StartNew();
                PrepareTicker();
                RefreshActive();
                Debug.Log("[title3d] PrepareTicker ms=" + draw.ElapsedMilliseconds);
            }).StartingIn(StepGapMs);
        }).StartingIn(100);
    }

    // 会場を組む（Editor で約 0.6 秒）。描くのは次の段
    private void PrepareTickerHall()
    {
        var text = _tickerText;
        if (text == null || !text.Ready)
        {
            text?.Dispose();
            _tickerText = null;
            return;
        }
        try
        {
            _tickerHall = IpoCeremonyBuilder.Build(text.Ticker, text.Screen, text.Backdrop, text.Podium, text.Booth, IpoCeremonyMovie.PlateOf, IpoCeremonyMovie.PhotoOrder);
            MeetingRoomBuilder.ExcludeLayerFromScene(_tickerHall.Root.transform, IpoCeremonyBuilder.RoomLayer);
        }
        catch (Exception error)
        {
            Debug.LogWarning("TitleView: 上場の会場を組めない: " + error.Message);
            if (_tickerHall != null) IpoCeremonyBuilder.Release(_tickerHall);
            _tickerHall = null;
        }
    }

    // ラフ画の処理を付けて帯の姿勢で 1 枚描き、会場と字の絵を放す（Editor で約 0.4 秒）
    private void PrepareTicker()
    {
        var text = _tickerText;
        var hall = _tickerHall;
        _tickerText = null;
        _tickerHall = null;
        IpoCeremonyView view = null;
        try
        {
            if (hall == null) return;
            view = new IpoCeremonyView(hall);
            hall = null;
            // 姿勢は式典の帯の場と同じ引き（東証の帯そのものを見せる・寄ると株価の字の表に見えた・ユーザーの v41 の指摘）
            if (view.Target != null && view.Draw(IpoShot.Ticker, true))
            {
                _tickerStill = new RenderTexture(view.Target.width, view.Target.height, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(view.Target, _tickerStill);
            }
        }
        catch (Exception error)
        {
            Debug.LogWarning("TitleView: 株価の帯の場面を描けない: " + error.Message);
        }
        finally
        {
            if (hall != null) IpoCeremonyBuilder.Release(hall);
            view?.Dispose();
            text?.Dispose();
        }
        Show(_tickerScene, _tickerStill);
    }

    // 経営会議の画面が起動のときに組んだ部屋（実行中に描いた本物の 3D・ラフ画つき）を写す。
    // タイトルで別に組むと、ラフ画の人の板の遮へいの検査が落ちて書き出しの絵に戻った（札を消した組・幅 960・既定の組のどれでも）
    private static RenderTexture MeetingStill()
    {
        var picture = MeetingController.Room3DPicture;
        if (picture == null || (picture is RenderTexture made && !made.IsCreated())) return null;
        var copy = new RenderTexture(HqRoomView.TargetWidth, HqRoomView.TargetWidth * 9 / 16, 0, RenderTextureFormat.ARGB32);
        Graphics.Blit(picture, copy);
        return copy;
    }

    private static RenderTexture Still(HqRoomView view, HqCameraPose pose)
    {
        if (!view.TryDrawPose(pose)) return null;
        var copy = new RenderTexture(view.Target.width, view.Target.height, 0, RenderTextureFormat.ARGB32);
        Graphics.Blit(view.Target, copy);
        return copy;
    }

    private static void Show(TitleScene scene, RenderTexture still)
    {
        if (still == null) return;
        scene.Art.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(still));
        scene.Ready = true;
    }

    private void ReleaseRoomStills()
    {
        _tickerText?.Dispose();
        _tickerText = null;
        _shopSign?.Dispose();
        _shopSign = null;
        if (_tickerHall != null) IpoCeremonyBuilder.Release(_tickerHall);
        _tickerHall = null;
        foreach (var rt in new[] { _scrollStill, _nightStill, _meetingStill, _shopStill, _towerStill, _tickerStill })
        {
            if (rt == null) continue;
            rt.Release();
            MeetingRoomBuilder.Kill(rt);
        }
        _scrollStill = null;
        _nightStill = null;
        _meetingStill = null;
        _shopStill = null;
        _towerStill = null;
        _tickerStill = null;
    }

    // 鉄塔の場面: 止め絵の上に、てっぺんから広がる電波の輪（楕円の枠）を重ねて動かす。輪の数と速さは根拠: なし（PM の値・muse の参考の絵の輪の重なり）
    private const int RingCount = 3;

    private TitleScene TowerScene()
    {
        var scene = RoomStillScene("title__outdoor", 1.04f, false);
        _rings = new VisualElement[RingCount];
        for (var i = 0; i < RingCount; i++)
        {
            _rings[i] = Art("title__ring");
            scene.Art.Add(_rings[i]);
        }
        var still = scene.Move;
        scene.Move = p =>
        {
            still(p);
            for (var i = 0; i < RingCount; i++)
            {
                var t = Mathf.Repeat(p * 2f + i / (float)RingCount, 1f);
                var w = Mathf.Lerp(40f, 480f, t);
                var ring = _rings[i].style;
                ring.width = w;
                ring.height = w * 0.32f;
                ring.marginLeft = -w / 2f;
                ring.marginTop = -w * 0.16f;
                // 外ほど細く薄く、窓の端に届く前に消える。根拠: なし（PM の値・muse の参考の絵の輪の減り方）
                ring.opacity = Mathf.Clamp01(1f - t * 1.25f);
                var bw = Mathf.Lerp(3f, 1f, t);
                ring.borderTopWidth = bw;
                ring.borderBottomWidth = bw;
                ring.borderLeftWidth = bw;
                ring.borderRightWidth = bw;
            }
        };
        return scene;
    }

    // 電波の出る点（絵の 0〜1・左下が原点）を窓の座標へ。絵は 960×540 を 640×540 の窓に cover で合わせ、左右 160px が切れる
    private void PlaceRings(Vector2 source)
    {
        foreach (var ring in _rings)
        {
            ring.style.left = source.x * 960f - 160f;
            ring.style.top = (1f - source.y) * 540f;
        }
    }

    // 部屋の止め絵の場面（ゆっくり寄る）。根拠: docs/showcase/ui-policy.md 原則 5（寄る）。倍率は根拠: なし（PM の値）。
    // ready: 止め絵の前から出す（USS の書き出しの絵を持つ場面）
    private static TitleScene RoomStillScene(string className, float zoom, bool ready)
    {
        var root = Art("title__scene");
        var art = Art("title__room-still");
        art.AddToClassList(className);
        root.Add(art);
        return new TitleScene
        {
            Root = root,
            Art = art,
            Ready = ready,
            Move = p =>
            {
                var s = Mathf.Lerp(1f, zoom, p);
                art.style.scale = new Scale(new Vector2(s, s));
            },
        };
    }

    // 根拠: 虎の巻 title-screen-frames.md Project Highrise（街のビル群が全面）・A列車で行こう Exp.（実行中にカメラが動く景色）。階の積み方そのものは出典なし
    private static TitleScene HeadquartersScene()
    {
        var root = Art("title__scene");
        // 根拠: 虎の巻 title-screen.md 問3（背景がゆっくり動く）。半分の速さは根拠: なし（PM の値）
        var city = Art("title__city");
        // 根拠: 発注書（本社ビルを屋上と 1〜6 階で積む）
        var stack = Art("title__stack");
        // 根拠: 発注書（屋上は 24px ほど）・社内の画面の屋上と同じ絵
        stack.Add(Art("title__roof"));
        for (var floor = 1; floor <= 6; floor++)
        {
            // 根拠: 発注書（1 階から 6 階を積む）・社内の画面と同じ縮め方（104px・1080×104 の絵）
            var element = Art("title__floor");
            element.AddToClassList("title__floor--" + floor);
            stack.Add(element);
        }
        root.Add(city);
        root.Add(stack);
        return new TitleScene
        {
            Root = root,
            Move = p =>
            {
                city.style.translate = new Translate(0f, Mathf.Lerp(-CityLag, 0f, p));
                stack.style.translate = new Translate(0f, Mathf.Lerp(-StackRise, 0f, p));
            },
        };
    }

    // 根拠: docs/showcase/ui-policy.md 原則 5（場所に入るのは寄る・同じ絵が大きくなる動き）
    private static TitleScene MapScene()
    {
        var root = Art("title__scene");
        // 根拠: 発注書（全国地図は base の上に deco）
        var map = Art("title__map");
        var baseLayer = Art("title__map-layer");
        baseLayer.AddToClassList("title__map-base");
        map.Add(baseLayer);
        var deco = Art("title__map-layer");
        deco.AddToClassList("title__map-deco");
        map.Add(deco);
        root.Add(map);
        return new TitleScene
        {
            Root = root,
            Move = p =>
            {
                // 根拠: なし（1.08 倍は PM の値・横へ流す 24px と向きは実装の判断）
                var s = Mathf.Lerp(1f, 1.08f, p);
                map.style.scale = new Scale(new Vector2(s, s));
                map.style.translate = new Translate(Mathf.Lerp(0f, -24f, p), 0f);
            },
        };
    }

    // 撮影の口（UNITYROOM で無効）: titlescene=<n> で n 番目の場面（全場面の並び・0 から）の動きの中ほどに止める。
    // titlescene=step は全場面を StepSeconds ごとに順に、どれも中ほどで止めて出す（1 回の起動で全部撮る）
    private int FixedScene()
    {
#if UNITYROOM
        return -1;
#else
        var value = LaunchOptions.Value("titlescene");
        if (value == "step") return (int)((MotionClock.Now - _started) / StepSeconds) % _scenes.Length;
        return value != null && int.TryParse(value, out var n) ? n : -1;
#endif
    }

    private void Tick()
    {
        var fixedScene = FixedScene();
        TitleScene scene;
        float s;
        if (fixedScene >= 0 && fixedScene < _scenes.Length)
        {
            scene = _scenes[fixedScene];
            s = FadeSeconds + SceneSeconds / 2f;
        }
        else
        {
            var elapsed = (MotionClock.Now - _started) % (CycleSeconds * _active.Length);
            var index = Mathf.Min((int)(elapsed / CycleSeconds), _active.Length - 1);
            s = elapsed - index * CycleSeconds;
            scene = _active[index];
        }
        var shown = Array.IndexOf(_scenes, scene);
        if (shown != _shown)
        {
            for (var i = 0; i < _scenes.Length; i++)
                _scenes[i].Root.style.display = i == shown ? DisplayStyle.Flex : DisplayStyle.None;
            _shown = shown;
        }
        scene.Move(Mathf.Clamp01((s - FadeSeconds) / SceneSeconds));
        // 根拠: docs/showcase/ui-policy.md 原則 5（別の系統へは暗転で移る）。0.4 秒の暗転は虎の巻 title-motion-values.md（例の 250〜500ms の中）
        _scrim.style.opacity = s < FadeSeconds ? 1f - s / FadeSeconds
            : s >= FadeSeconds + SceneSeconds ? (s - FadeSeconds - SceneSeconds) / FadeSeconds
            : 0f;
    }

    // 根拠: 実装の判断（左の板の縦の並び）。続きから・ロードが無い版でも空きを作らないよう、上から詰める
    private static void AddMenuItem(VisualElement menu, VisualElement item)
    {
        item.AddToClassList("title__menu-item");
        menu.Add(item);
    }

    private static VisualElement Art(string className)
    {
        var element = new VisualElement { pickingMode = PickingMode.Ignore };
        element.AddToClassList("title__abs");
        element.AddToClassList(className);
        return element;
    }

    private static Label Text(string value, string className)
    {
        var label = new Label(value) { pickingMode = PickingMode.Ignore };
        label.AddToClassList("title__abs");
        label.AddToClassList("title__label");
        label.AddToClassList(className);
        return label;
    }

    private static Button Button(string text, Action action, string className)
    {
        var button = new Button(action) { text = text };
        button.AddToClassList("title__abs");
        button.AddToClassList("title__btn");
        button.AddToClassList(className);
        return button;
    }

    // 根拠: なし（開発用）。デバッグ表示がオンのときだけ要素を作る。置き場は左の板の縦の並びで、設定の次
    private void SyncGallery()
    {
        _gallery?.RemoveFromHierarchy();
        _gallery = null;
#if !UNITYROOM
        if (!ScreenTag.Enabled) return;
        _gallery = Button(L.T("見本の一覧"), _onGallery, "title__gallery");
        _gallery.AddToClassList("title__menu-item");
        _menu.Insert(_menu.IndexOf(_settings) + 1, _gallery);
#endif
    }

#if !UNITYROOM
    private static string DebugLabel() => ScreenTag.Enabled ? L.T("デバッグ表示：オン") : L.T("デバッグ表示：オフ");
#endif

    private void OpenSettings() => OpenSettingsOn(_root, SyncGallery);

    // 言語の一覧（各言語の自分の言葉での名前・今の言語は Selected）。選ぶと表を読み直して場面ごと組み直す（L.Switch）
    private void OpenLanguages()
    {
        if (_root.Q("languageOverlay") != null) return;
        var overlay = new VisualElement { name = "languageOverlay" };
        overlay.AddToClassList("title__settings-overlay");
        overlay.RegisterCallback<ClickEvent>(evt => { if (evt.target == overlay) overlay.RemoveFromHierarchy(); });
        var paper = new VisualElement();
        paper.AddToClassList("title__lang-paper");
        paper.Add(Text(L.T("言語 / Language"), "title__lang-heading"));
        paper.Add(PaperClose.Create(() => overlay.RemoveFromHierarchy()));
        var grid = new VisualElement();
        grid.AddToClassList("title__lang-grid");
        foreach (var (code, name) in L.Languages)
        {
            var pick = Parts.MakeButton(name, () => L.Switch(code), Parts.Kind.Other);
            pick.AddToClassList("title__lang-pick");
            Parts.SetState(pick, code == L.Code ? Parts.State.Selected : Parts.State.Normal);
            grid.Add(pick);
        }
        paper.Add(grid);
        overlay.Add(paper);
        _root.Add(overlay);
        overlay.BringToFront();
    }

    // 設定の紙（画面の言葉）。タイトルと、ゲームの中の帯の社章（AppHeader）から開く。host は画面の根（言葉の置き換えもここに当てる）
    public static void OpenSettingsOn(VisualElement host, Action onDebugChanged = null, bool inGame = false)
    {
        if (host.Q("settingsOverlay") != null) return;
        var overlay = new VisualElement { name = "settingsOverlay" };
        var sheet = Resources.Load<StyleSheet>("Title/Title");
        if (sheet != null) overlay.styleSheets.Add(sheet);
        overlay.AddToClassList("title__settings-overlay");
        overlay.RegisterCallback<ClickEvent>(evt =>
        {
            if (evt.target == overlay) overlay.RemoveFromHierarchy();
        });

        var paper = new VisualElement { name = "settingsPaper" };
        paper.AddToClassList("title__settings-paper");
        paper.Add(Text(L.T("設定"), "title__settings-heading"));
        paper.Add(PaperClose.Create(() => overlay.RemoveFromHierarchy()));
        // やさしい言葉／正式な言葉の置き換え（Terms）は日本語の字だけに当たるので、ほかの言語では出さない
        if (L.IsJapanese) AddWording(paper, host);
        // ロゴと配色（F1 マゼンタ／F3 深緑）。選ぶとその場で画面の根の class を替える（タスク 20261118-e9a855f9）
        var themeLabel = Text(L.T("ロゴと配色"), "title__settings-label");
        themeLabel.AddToClassList("title__settings-label--theme");
        paper.Add(themeLabel);
        var magenta = ThemeChoice(L.T("マゼンタ"), true);
        var green = ThemeChoice(L.T("深緑"), false);
        void SelectTheme(bool useMagenta)
        {
            Theme.SetMagenta(useMagenta);
            magenta.Radio.SetValueWithoutNotify(useMagenta);
            green.Radio.SetValueWithoutNotify(!useMagenta);
            Theme.Apply(host);
            var tree = host.panel?.visualTree;
            if (tree != null && tree.childCount > 0) Theme.Apply(tree[0]);
        }
        magenta.Root.RegisterCallback<ClickEvent>(_ => SelectTheme(true));
        green.Root.RegisterCallback<ClickEvent>(_ => SelectTheme(false));
        magenta.Radio.SetValueWithoutNotify(Theme.Magenta);
        green.Radio.SetValueWithoutNotify(!Theme.Magenta);
        // RadioButton は同じ組（GroupBox が無ければ画面全体）で 1 つしか選べない。配色の 2 択を別の組にしないと、選ぶと言葉の丸が消えた
        var themeGroup = new GroupBox();
        themeGroup.style.position = Position.Absolute;
        themeGroup.style.left = 0f;
        themeGroup.style.top = 0f;
        themeGroup.style.marginLeft = 0f;
        themeGroup.style.marginTop = 0f;
        themeGroup.style.paddingLeft = 0f;
        themeGroup.style.paddingTop = 0f;
        themeGroup.pickingMode = PickingMode.Ignore;
        themeGroup.Add(magenta.Root);
        themeGroup.Add(green.Root);
        paper.Add(themeGroup);
        AddSound(paper);
#if !UNITYROOM
        // 根拠: なし（開発用の切り替え。出荷の既定はオフ）。言葉の選択の下に控えめに置く
        var debug = new Button { text = DebugLabel() };
        debug.AddToClassList("title__abs");
        debug.AddToClassList("title__settings-debug");
        debug.clicked += () =>
        {
            ScreenTag.SetEnabled(!ScreenTag.Enabled);
            debug.text = DebugLabel();
            onDebugChanged?.Invoke();
        };
        paper.Add(debug);
#endif
        if (inGame) AddRescue(paper, overlay);
        overlay.Add(paper);
        host.Add(overlay);
        overlay.BringToFront();
    }

    private static void AddWording(VisualElement paper, VisualElement host)
    {
        paper.Add(Text(L.T("画面の言葉"), "title__settings-label"));

        var friendly = Choice(L.T("やさしい言葉"), L.T("提案書・承認・判断待ち"), true);
        var formal = Choice(L.T("正式な業務の言葉"), L.T("稟議書・決裁・未決"), false);
        void Select(bool useFriendly)
        {
            Terms.SetUseFriendlyWords(useFriendly);
            friendly.Radio.SetValueWithoutNotify(useFriendly);
            formal.Radio.SetValueWithoutNotify(!useFriendly);
            Terms.Apply(host);
        }
        friendly.Root.RegisterCallback<ClickEvent>(_ => Select(true));
        formal.Root.RegisterCallback<ClickEvent>(_ => Select(false));
        Select(Terms.UseFriendlyWords);
        paper.Add(friendly.Root);
        paper.Add(formal.Root);
    }

    // 進行不能のときの逃げ道（最終確認 20261117-08de1504 の k45・k47）。立て直しは本社の画面を組み直す（上の帯の「本社」と同じ行き先）。
    // タイトルへは保存が無いので最初からになる（BoardMainInput.RestartGame）。続きが消えるので 2 回押させる
    private static void AddRescue(VisualElement paper, VisualElement overlay)
    {
        Parts.AttachStyle(paper);
        paper.AddToClassList("title__settings-paper--game");
        var heading = Text(L.T("困ったとき"), "title__settings-label");
        heading.AddToClassList("title__settings-label--rescue");
        paper.Add(heading);
        var note = Text(L.T("画面が動かないときは「画面を立て直す」"), "title__settings-rescue-note");
        var rebuild = Parts.MakeButton(L.T("画面を立て直す"), () =>
        {
            overlay.RemoveFromHierarchy();
            AppHeader.Navigate?.Invoke("hq");
        }, Parts.Kind.Other);
        rebuild.AddToClassList("title__settings-rescue");
        rebuild.AddToClassList("title__settings-rescue--rebuild");
        rebuild.SetEnabled(AppHeader.Navigate != null);
        var armed = false;
        Button toTitle = null;
        toTitle = Parts.MakeButton(L.T("タイトルへ戻る"), () =>
        {
            if (!armed)
            {
                armed = true;
#if UNITYROOM
                // 日本語は 3 つ並べた幅に収める（目安箱を足した分・20261201-68b336e4）。他の言語は 3 つに収まらないので目安箱を別の段に置き（下の --feedback-wide）、元の文を使う
                toTitle.text = L.Code == "ja" ? "もう一度押す" : L.T("もう一度押すと戻る");
#else
                toTitle.text = L.T("もう一度押すと戻る");
#endif
                // 保存が書けなかった・終わった対局の後は続きからが出ないので、前の言い方（最初から）に戻す
                note.text = AutoSave.Enabled && AutoSave.Exists ? L.T("続きからを押すと、この期の始めから遊べます") : L.T("この会社のデータは消え、最初から遊びます");
                return;
            }
            BoardMainInput.RestartGame();
        }, Parts.Kind.Other);
        toTitle.AddToClassList("title__settings-rescue");
        toTitle.AddToClassList("title__settings-rescue--title");
        paper.Add(rebuild);
        paper.Add(toTitle);
#if UNITYROOM
        // 目安箱（20261201-68b336e4）。止まった・おかしいと思った所で、そのときの期とシェアを添えて送れる
        paper.AddToClassList(L.Code == "ja" ? "title__settings-paper--feedback" : "title__settings-paper--feedback-wide");
        var feedback = Parts.MakeButton(L.T("ご意見を送る"), null, Parts.Kind.Other);
        feedback.AddToClassList("title__settings-rescue");
        feedback.AddToClassList("title__settings-rescue--feedback");
        FeedbackForm.Attach(feedback);
        paper.Add(feedback);
#endif
        paper.Add(note);
    }

    // 根拠: C16「音は全体音量、消音を表示。音量は数値と増減操作でも変更できる」（ui/README.md の部品表・MenuView.BuildSettings と同じ 10 刻み）・XAG 105「音楽と効果音を別々に」（BGM だけを切る）。
    // 値の持ち主は Sfx（Volume・Muted・MusicOn）。保存は無いので開き直すと同じ遊びの中の値を出す
    private static void AddSound(VisualElement paper)
    {
        Parts.AttachStyle(paper);
        paper.Add(Text(L.T("音"), "title__settings-sound-label"));
        var value = Text(Sfx.Volume.ToString(System.Globalization.CultureInfo.InvariantCulture), "title__settings-sound-value");
        void Adjust(int delta)
        {
            Sfx.Volume = Math.Max(0, Math.Min(100, Sfx.Volume + delta));
            value.text = Sfx.Volume.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Sfx.ApplyMusicVolume();
            Sfx.PlayTick();
        }
        var down = Parts.MakeButton(Delta.Minus, () => Adjust(-10));
        down.AddToClassList("title__settings-sound-step");
        down.AddToClassList("title__settings-sound-step--down");
        var up = Parts.MakeButton(Delta.Plus, () => Adjust(10));
        up.AddToClassList("title__settings-sound-step");
        up.AddToClassList("title__settings-sound-step--up");
        paper.Add(down);
        paper.Add(value);
        paper.Add(up);
        // 最初の入切が何の物か分からなかった（20261202-5c23c528 の B31）。効果音だけの入切にして「SE」と書く（消音はゲーム中の設定・音量 0）
        paper.Add(Text("SE", "title__settings-sound-se"));
        AddPair(paper, "mute", L.T("入", "音"), L.T("切", "音"), Sfx.SeOn, on => Sfx.SeOn = on);
        paper.Add(Text("BGM", "title__settings-sound-music"));
        AddPair(paper, "music", L.T("入", "音"), L.T("切", "音"), Sfx.MusicOn, on => Sfx.MusicOn = on);
    }

    // 2 択の押しボタン（選んだ方は Selected の見た目）。first を選ぶと set(true)
    private static void AddPair(VisualElement paper, string key, string first, string second, bool firstSelected, Action<bool> set)
    {
        Button a = null, b = null;
        void Select(bool on)
        {
            set(on);
            Sfx.ApplyMusicVolume();
            Parts.SetState(a, on ? Parts.State.Selected : Parts.State.Normal);
            Parts.SetState(b, on ? Parts.State.Normal : Parts.State.Selected);
        }
        a = Parts.MakeButton(first, () => Select(true));
        b = Parts.MakeButton(second, () => Select(false));
        foreach (var (button, side) in new[] { (a, "a"), (b, "b") })
        {
            button.AddToClassList("title__settings-sound-pick");
            button.AddToClassList("title__settings-sound-pick--" + key + "-" + side);
            paper.Add(button);
        }
        Parts.SetState(a, firstSelected ? Parts.State.Selected : Parts.State.Normal);
        Parts.SetState(b, firstSelected ? Parts.State.Normal : Parts.State.Selected);
    }

    private static (VisualElement Root, RadioButton Radio) ThemeChoice(string label, bool magenta)
    {
        var root = new VisualElement();
        root.AddToClassList("title__settings-choice");
        root.AddToClassList("title__settings-choice--theme");
        root.AddToClassList(magenta ? "title__settings-choice--magenta" : "title__settings-choice--green");
        var radio = new RadioButton { text = label };
        radio.AddToClassList("title__settings-radio");
        root.Add(radio);
        // 名前だけでは色が分からず選べないので、その配色の 2 色を札の右に色票で置く（20261202-5c23c528 の B34）
        var swatch = new VisualElement { pickingMode = PickingMode.Ignore };
        swatch.AddToClassList("title__settings-swatch");
        foreach (var part in new[] { "base", "accent" })
        {
            var chip = new VisualElement { pickingMode = PickingMode.Ignore };
            chip.AddToClassList("title__settings-swatch-chip");
            chip.AddToClassList("title__settings-swatch-chip--" + (magenta ? "f1-" : "f3-") + part);
            swatch.Add(chip);
        }
        root.Add(swatch);
        return (root, radio);
    }

    private static (VisualElement Root, RadioButton Radio) Choice(string label, string example, bool friendly)
    {
        var root = new VisualElement();
        root.AddToClassList("title__settings-choice");
        root.AddToClassList(friendly ? "title__settings-choice--friendly" : "title__settings-choice--formal");
        // 見出し（label）だと丸が字の右へ離れて置かれた（ビルド 107）。text なら丸の右に字が並ぶ
        var radio = new RadioButton { text = label };
        radio.AddToClassList("title__settings-radio");
        var sample = Text(L.F("見本：{0}", example), "title__settings-sample");
        sample.AddToClassList(Terms.NoConvertClass);
        root.Add(radio);
        root.Add(sample);
        return (root, radio);
    }

    // 根拠: fullgame-flow.md 表 86 行（作品情報）・H12 の作品名「The Fourth Carrier」（440 行）。素材は全部をライセンスの重い順に出す（タスク 20261119-e767ea10 の k14）
    private void OpenInfo()
    {
        Parts.Window window = null;
        window = Parts.MakeWindow(L.T("作品情報"), () => window.Overlay.RemoveFromHierarchy(), Parts.WindowWidth.Standard, Parts.ScrimSpan.Full);
        window.Overlay.name = "infoOverlay";
        window.Panel.name = "infoPaper";
        window.Panel.AddToClassList("title__info-window");
        _root.Add(window.Overlay);

        var scroll = new ScrollView(ScrollViewMode.Vertical);
        scroll.AddToClassList("parts-scroll");
        scroll.AddToClassList("title__info-scroll");
        window.Body.Add(scroll);
        scroll.Add(Line("The Fourth Carrier", "title__info-name"));
        // ビルドの版（MockBuilder がビルドの札を bundleVersion に書く）
        scroll.Add(Parts.MakeDefinition(L.T("版"), true, Application.version));
        scroll.Add(Parts.MakeDefinition(L.T("紹介"), true, L.T("通信会社を率いる経営シム。")));
        // 根拠: 20261104-cdca9d84（世界のシードを作品情報に出す・URL の seed で同じ世界を遊べる）。遊んでいる世界が無いときは出さない
        if (GameRun.World != null)
            scroll.Add(Parts.MakeDefinition(L.T("世界のシード"), true, GameRun.MasterSeed.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        // 書式は docs/ui/credits.md（区分ごと・1 作品 3 行・最後にライセンスの全文）
        scroll.Add(Line(L.T("クレジット"), "title__info-section"));
        foreach (var section in Credits)
        {
            scroll.Add(Line(L.T(section.Role), "title__info-role"));
            foreach (var item in section.Items)
            {
                var entry = Parts.MakeDefinition(L.F("「{0}」", item.Work), false, L.F("{0} ／ {1}", item.Author, item.Site), item.License + "　" + item.Url);
                entry.AddToClassList("title__info-credit");
                scroll.Add(entry);
            }
        }
        scroll.Add(Line(L.T("ライセンス"), "title__info-role"));
        foreach (var license in Licenses)
        {
            var entry = Parts.MakeDefinition(license.Name, false, license.Url);
            entry.AddToClassList("title__info-credit");
            scroll.Add(entry);
        }
    }
    public readonly struct CreditItem
    {
        public readonly string Work, Author, Site, License, Url;
        public CreditItem(string work, string author, string site, string license, string url) { Work = work; Author = author; Site = site; License = license; Url = url; }
    }

    const string Oga = "OpenGameArt.org", Fs = "Freesound";

    // Role は L で訳す。区分ごと、区分の中はライセンスの重い順（docs/ui/credits.md）。作品名・作者は作品のページ（各 URL）の表記のまま
    public static readonly (string Role, CreditItem[] Items)[] Credits =
    {
        (L.T("音楽"), new[]
        {
            new CreditItem("Life Triumph", L.T("Marcelo Fernández（marcelofg55）"), Oga, "CC BY 4.0", "https://opengameart.org/content/life-triumph"),
            new CreditItem("Contemplation", "bart", Oga, "CC BY 3.0", "https://opengameart.org/content/contemplation"),
            new CreditItem("Happy Clappy Loop", "OwlishMedia", Oga, "CC0", "https://opengameart.org/content/happy-clappy-loop"),
            new CreditItem("tension and distress", "allen yatsura", Oga, "CC0", "https://opengameart.org/content/tension-and-distress"),
            new CreditItem("Emotional piano loop", "extenz", Oga, "CC0", "https://opengameart.org/content/emotional-piano-loop"),
        }),
        (L.T("効果音"), new[]
        {
            new CreditItem("Gavel", "ScienceWitch", Fs, "CC BY 4.0", "https://freesound.org/s/762733/"),
            new CreditItem("Error Wooden", "original_sound", Fs, "CC BY 3.0", "https://freesound.org/s/366103/"),
            new CreditItem(L.T("半鐘"), L.T("On-Jin ～音人～"), L.T("On-Jin ～音人～"), L.T("音人の利用規約"), "https://on-jin.com/"),
            new CreditItem("Paper Page Flip", "OnlyOz", Fs, "CC0", "https://freesound.org/s/828802/"),
            new CreditItem("paper flipping.wav", "12beesinatrenchcoat", Fs, "CC0", "https://freesound.org/s/653954/"),
            new CreditItem("handle_paper_1.wav", "jakobhandersen", Fs, "CC0", "https://freesound.org/s/181055/"),
            new CreditItem("Picture Drop_Heavy Paper_Near_Mono", "_stubb", Fs, "CC0", "https://freesound.org/s/406586/"),
            new CreditItem("Slapping_Paper_Down_On_table_with_reverb.wav", "Ferguido", Fs, "CC0", "https://freesound.org/s/272496/"),
            new CreditItem("Dropping Paperstack", "Sheyvan", Fs, "CC0", "https://freesound.org/s/524752/"),
            new CreditItem("Drop Stack of Paper-whoomp.wav", "DAVESTALKER", Fs, "CC0", "https://freesound.org/s/416416/"),
            new CreditItem("Office stamp", "whammy", Fs, "CC0", "https://freesound.org/s/514486/"),
            new CreditItem("008_door_opening.wav", "JL_barrett", Fs, "CC0", "https://freesound.org/s/152969/"),
            new CreditItem("muhammadalmonajed_knocking on door_01.wav", "muhammadalmonajed", Fs, "CC0", "https://freesound.org/s/639114/"),
            new CreditItem("Pen_writing_on_paper_2.mp3", "growlerr", Fs, "CC0", "https://freesound.org/s/333028/"),
            new CreditItem("Office ambience.wav", "Chelly01", Fs, "CC0", "https://freesound.org/s/541117/"),
            new CreditItem("UI Click Soft Tap", "Qvantor", Fs, "CC0", "https://freesound.org/s/878237/"),
            new CreditItem("UI Click Wooden", "Qvantor", Fs, "CC0", "https://freesound.org/s/878238/"),
            new CreditItem("UI Toast Notification", "Qvantor", Fs, "CC0", "https://freesound.org/s/878254/"),
            new CreditItem("Item Get", "Qvantor", Fs, "CC0", "https://freesound.org/s/878616/"),
            new CreditItem("Short Success Sound Glockenspiel Treasure Video Game.mp3", "FunWithSound", Fs, "CC0", "https://freesound.org/s/456965/"),
            new CreditItem("Interface Sounds", "Kenney", "Kenney", "CC0", "https://kenney.nl/assets/interface-sounds"),
        }),
        (L.T("書体"), new[]
        {
            new CreditItem("Noto Sans JP", "© 2014-2021 Adobe", "Google Fonts", "SIL OFL 1.1", "https://fonts.google.com/noto/specimen/Noto+Sans+JP"),
            new CreditItem("Noto Serif JP", "© 2017-2024 Adobe", "Google Fonts", "SIL OFL 1.1", "https://fonts.google.com/noto/specimen/Noto+Serif+JP"),
            new CreditItem("Noto Sans", "© 2022 The Noto Project Authors", "Google Fonts", "SIL OFL 1.1", "https://fonts.google.com/noto/specimen/Noto+Sans"),
            new CreditItem("Noto Sans KR", "© 2014-2021 Adobe", "Google Fonts", "SIL OFL 1.1", "https://fonts.google.com/noto/specimen/Noto+Sans+KR"),
            new CreditItem("Noto Sans TC", "© 2014-2021 Adobe", "Google Fonts", "SIL OFL 1.1", "https://fonts.google.com/noto/specimen/Noto+Sans+TC"),
        }),
        (L.T("アイコン"), new[]
        {
            new CreditItem("Fluent UI System Icons", "Copyright (c) 2020 Microsoft Corporation", "GitHub", "MIT License", "https://github.com/microsoft/fluentui-system-icons"),
        }),
        (L.T("データ"), new[]
        {
            // 日本語以外の画面の人の名前（ArtSource/name-locale.py が faker/providers/person から作る）
            new CreditItem(L.T("各国の人名のデータ"), "Copyright (c) 2012 Daniele Faraglia", "GitHub", "MIT License", "https://github.com/joke2k/faker"),
        }),
    };

    public static readonly (string Name, string Url)[] Licenses =
    {
        ("SIL Open Font License 1.1", "https://openfontlicense.org/"),
        ("CC BY 4.0", "https://creativecommons.org/licenses/by/4.0/"),
        ("CC BY 3.0", "https://creativecommons.org/licenses/by/3.0/"),
        ("MIT License", "https://github.com/microsoft/fluentui-system-icons/blob/main/LICENSE"),
        (L.T("音人の利用規約"), "https://on-jin.com/kiyaku.php"),
        ("CC0 1.0", "https://creativecommons.org/publicdomain/zero/1.0/"),
    };
    private static Label Line(string value, string className)
    {
        var label = new Label(value) { pickingMode = PickingMode.Ignore };
        label.AddToClassList("title__label");
        label.AddToClassList(className);
        return label;
    }
}
