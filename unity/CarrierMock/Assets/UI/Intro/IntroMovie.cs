using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Video;

// unityroom 版の始まり（タスク 20261202-16cf1f0a・人の答え: 案 A）。タイトルの「新しく始める」→ 社名の窓 → 演出（IntroCinema）→ 本社。
// オープニング・序章・会社設立の画面は出さない。演出は毎回出す（見た・飛ばしたを覚えない）。演出の間に対局の用意（prepare の段）を 1 段ずつ進め、
// 読み込みの画面は出さない。台詞の後に押したとき用意が済んでいなければ、暗転した黒の上に Loading を出す。スキップは最初から押せ、残りの段は待ち画面で進める。
// 字は 1 字ずつ「秘書を呼ぶ」と同じ速さ（SecretaryTalk の 12ms・人の答え）で出し、押すと最後まで、出終わってから押すと次へ。
// 絵は撮影済みの動画（StreamingAssets/intro の 3 本・IntroMovieShot の連番から作る）を流す。実行中に 3D を描くと WebGL で 1 秒 1.3 コマだった（8840HS の Chrome）。
// 動画を読めない・流せないときは待ち画面へ落ちる（行き止まりにしない）
public sealed class IntroMovie
{
    const long CharMilliseconds = 12;
    // 暗転の秒数（廊下 → 社長室）
    const float FadeOut = 0.5f;
    const float FadeIn = 0.4f;
    // 社長室の動画（扉から椅子まで歩いて座る・約 11 秒）を速めて流す（人の指示 20261205-b6cb1b10「座るまでが長いから短縮、スピード感の向上をして」）
    const float OfficeSpeed = 1.8f;
    // 本社が部品を止めて待つ所まで組めなかったときに、待たずに社長室へ進むまでの秒数（行き止まりにしない）
    const float HqWaitSeconds = 3f;
    // 動画の中の時刻（IntroMovieShot と同じ: 降りる 5 秒の後、歩き始めて 2.6 秒で秘書が追いつく）
    const double JoinAt = IntroCinema.ExitSeconds + IntroCinema.JoinSeconds;
    const string CarClip = "intro/car.mp4", HallClip = "intro/hall.mp4", OfficeClip = "intro/office.mp4";
    // 歩きと社長室は動画の進みを待って次へ進むので、この秒数だけ動画の時刻が進まなければ待ち画面へ落ちる（準備されずエラーも出ない時の出口）
    const float StallSeconds = 15f;

    static readonly (string Speaker, string Text)[] WalkLines =
    {
        (L.T("秘書"), L.T("おはようございます、社長。\n書類仕事が溜まっています。ご判断をお願いします。")),
        (L.T("秘書"), L.T("また、書面開催の株主総会でファンドから目標が示されました。\nご確認ください。")),
        (L.T("朝倉"), L.T("わかった。ありがとう。")),
    };

    static string Narration => L.F("私は{0}の社長、朝倉 透。\n上場を目指す第4の通信キャリアの創業者だ。", AppHeader.CompanyName);

    enum Phase { Car, Exit, Talk, Waiting, Building, Dark, Office, Leaving, Done }

    readonly VisualElement _host;
    readonly Func<IEnumerable<string>> _prepare;
    readonly int _stageCount;
    readonly Action _finish;
    readonly Action _back;
    VisualElement _layer;
    VisualElement _picture;
    VisualElement _band;
    Label _speaker;
    Label _text;
    Label _mark;
    Label _loading;
    Label _hint;
    bool _dark;
    VisualElement _curtain;
    ScenePace _typer;
    GameObject _videoHost;
    VideoPlayer _video;
    RenderTexture _videoTarget;
    string _clip;
    bool _clipEnded;
    bool _carShown;
    bool _hqOpened;
    float _builtAt;
    float _enteredAt;
    double _seenTime;
    float _seenAt;
    IEnumerator<string> _steps;
    bool _prepared;
    Phase _phase;
    int _line = -1;
    IVisualElementScheduledItem _tick;
    // 廊下の動画に重ねる秘書（対局の種の顔・HallPlates・20261207-d0ff0b64）
    HallPlates _plates;
    Texture2D _secretaryPlate;
    // 秘書の席（PersonRoster の秘書室の 1 人。本編の「秘書を呼ぶ」と同じ人）
    const string SecretaryKey = "miura";

    IntroMovie(VisualElement host, Func<IEnumerable<string>> prepare, int stageCount, Action finish, Action back)
    {
        _host = host;
        _prepare = prepare;
        _stageCount = stageCount;
        _finish = finish;
        _back = back;
    }

    // 社名の窓を出す。確定で演出（流せないときは待ち画面）へ進み、用意の段を全部回してから finish を呼ぶ。× は back（タイトルへ）
    public static void Play(VisualElement host, Func<IEnumerable<string>> prepare, int stageCount, Action finish, Action back)
    {
        new IntroMovie(host, prepare, stageCount, finish, back).AskName();
    }

    // ---- 社名の窓

    // かごの動画は社名の窓を出している間に読んでおく（人の指示 20261205-b6cb1b10「エレベーターのシーンは事前に読み込んどいて。真っ暗なのは困る」）
    void AskName()
    {
        if (CreatePlayer())
        {
            _video.url = Url(CarClip);
            _video.isLooping = true;
            _video.Prepare();
        }
        Parts.Window window = null;
        window = Parts.MakeWindow(L.T("会社名を決めてください"), () => { window.Overlay.RemoveFromHierarchy(); ReleaseVideo(); _back?.Invoke(); }, Parts.WindowWidth.Narrow, Parts.ScrimSpan.Full);
        window.Overlay.name = "introNameWindow";
        var sheet = Resources.Load<StyleSheet>("Intro/IntroMovie");
        if (sheet != null) window.Overlay.styleSheets.Add(sheet);
        var label = Text(L.T("会社名（変えられます）"), "intro__name-label");
        var note = Text(L.T("かな・英数字・よく使う漢字で、10字までです。"), "parts__text");
        var input = new TextField { value = AppHeader.DefaultCompanyName, maxLength = CompanyNameRule.MaxLength, multiline = false, name = "introCompanyName" };
        input.AddToClassList("parts-input");
        input.AddToClassList("intro__name-input");
        input.RegisterValueChangedCallback(change =>
        {
            var kept = new System.Text.StringBuilder();
            foreach (var c in change.newValue) if (CompanyNameRule.Allowed(c)) kept.Append(c);
            if (kept.Length != change.newValue.Length) input.SetValueWithoutNotify(kept.ToString());
        });
        input.RegisterCallback<FocusOutEvent>(_ => { if (input.value.Trim().Length == 0) input.SetValueWithoutNotify(AppHeader.DefaultCompanyName); });
        var confirm = Parts.MakeButton(L.T("確定"), () =>
        {
            AppHeader.CompanyName = CompanyNameRule.Clean(input.value);
            window.Overlay.RemoveFromHierarchy();
            Start();
        }, Parts.Kind.Primary);
        confirm.name = "introConfirm";
        window.Body.Add(label);
        window.Body.Add(input);
        window.Body.Add(note);
        window.Body.Add(confirm);
        _host.Add(window.Overlay);
    }

    // ---- 演出

    void Start()
    {
        if (!TryStartCinema())
        {
            LoadingCurtain.Run(_host, L.F("{0}年度を始めます", GameRun.StartingYear), _prepare(), _stageCount, _finish);
        }
    }

    bool CreatePlayer()
    {
        try
        {
            _videoTarget = new RenderTexture(IntroCinema.Width, IntroCinema.Height, 0, RenderTextureFormat.ARGB32) { name = "intro-video" };
            if (!_videoTarget.Create()) { ReleaseVideo(); return false; }
            _videoHost = new GameObject("IntroVideo");
            _video = _videoHost.AddComponent<VideoPlayer>();
            _video.playOnAwake = false;
            _video.source = VideoSource.Url;
            _video.renderMode = VideoRenderMode.RenderTexture;
            _video.targetTexture = _videoTarget;
            _video.audioOutputMode = VideoAudioOutputMode.None;
            _video.skipOnDrop = true;
            _video.waitForFirstFrame = true;
            _video.errorReceived += (_, message) => GiveUp(L.F("動画を流せない: {0}", message));
            _video.loopPointReached += _ => _clipEnded = true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[intro] 演出を始められない。待ち画面で始める: " + e.Message);
            ReleaseVideo();
            return false;
        }
        return true;
    }

    // かごの絵が出てから語りを出し、用意の段を進め始める（Tick）。絵が出るまでは黒の地のまま
    bool TryStartCinema()
    {
        if (_video == null) return false;
        try
        {
            BuildLayer();
            _steps = _prepare().GetEnumerator();
            Enter(Phase.Car);
            Play(CarClip, true);
            _band.style.display = DisplayStyle.None;
            _tick = _layer.schedule.Execute(Tick).Every(16);
            return true;
        }
        catch (Exception e)
        {
            // 用意の段はまだ 1 段も進めていない（段を進めるのは Tick）ので、捨てて待ち画面で始めから回す
            Debug.LogWarning("[intro] 演出を始められない。待ち画面で始める: " + e.Message);
            _steps?.Dispose();
            _steps = null;
            Close();
            return false;
        }
    }

    static string Url(string file)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        return Application.streamingAssetsPath + "/" + file;
#else
        return "file://" + Application.streamingAssetsPath + "/" + file;
#endif
    }

    void Play(string clip, bool loop)
    {
        _clip = clip;
        _clipEnded = false;
        _seenTime = -1d;
        _seenAt = Time.realtimeSinceStartup;
        _video.isLooping = loop;
        _video.playbackSpeed = clip == OfficeClip ? OfficeSpeed : 1f;
        if (_video.url != Url(clip)) _video.url = Url(clip);
        _video.Play();
    }

    void BuildLayer()
    {
        _layer = Fill(new VisualElement());
        _layer.name = "introMovie";
        Parts.AttachStyle(_layer);
        var sheet = Resources.Load<StyleSheet>("Intro/IntroMovie");
        if (sheet != null) _layer.styleSheets.Add(sheet);
        _layer.pickingMode = PickingMode.Position;
        // 絵が出るまでの地は幕と同じ黒
        _layer.AddToClassList("parts-curtain");
        _picture = Fill(new VisualElement());
        _picture.pickingMode = PickingMode.Ignore;
        _picture.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_videoTarget));
        _band = Parts.MakePaper();
        _band.AddToClassList("intro__band");
        _band.pickingMode = PickingMode.Ignore;
        Place(_band, 40f, 396f, 880f, 128f);
        _speaker = Text(string.Empty, "intro__speaker");
        _text = Text(string.Empty, "intro__speech");
        _mark = ScenePace.MakeMark(false);
        Place(_mark, 840f, 92f, 24f, 24f);
        _band.Add(_speaker);
        _band.Add(_text);
        _hint = Text(L.T("タップで次へ"), "intro__hint");
        Place(_hint, 712f, 92f, 120f, 24f);
        _band.Add(_mark);
        _band.Add(_hint);
        _loading = Text("Loading...", "intro__loading");
        Place(_loading, 800f, 492f, 140f, 32f);
        _loading.style.display = DisplayStyle.None;
        _curtain = Fill(new VisualElement());
        _curtain.AddToClassList("parts-curtain");
        _curtain.style.opacity = 0f;
        _curtain.pickingMode = PickingMode.Ignore;
        var skip = Parts.MakeButton(L.T("スキップ"), Skip);
        skip.name = "introSkip";
        Place(skip, 852f, 12f, 92f, 36f);
        _layer.Add(_picture);
        _layer.Add(_band);
        _layer.Add(_curtain);
        _layer.Add(_loading);
        _layer.Add(skip);
        _layer.RegisterCallback<PointerUpEvent>(_ => Guard(Press));
        _host.Add(_layer);
    }

    void Tick()
    {
        if (_phase == Phase.Done) return;
        Guard(() =>
        {
            // 語りを打ち終えたら、かごの動画を止めてから重い組み立て（秘書の板・用意の段）に入る。流したまま 1 コマが 2〜3 秒止まると、動画が追いつこうと速く流れて「止まったり高速になったり」に見えた（人の書き足し 20261207-ec84099e・WebGL の測り 20261207-d4d198db）
            if (_phase == Phase.Car && _carShown && _typer != null && !_typer.Typing && _video.isPlaying) _video.Pause();
            // 秘書の板の合成は重いので、用意の段と同じく、かごの語りを打ち終えた後の 1 コマで組む
            if (_plates == null && _phase == Phase.Car && _carShown && _typer != null && !_typer.Typing) { MakePlates(); return; }
            StepPrepare();
            if (_phase == Phase.Done) return;
            var time = _video.isPrepared ? _video.time : 0d;
            if (_plates != null)
            {
                var hall = _clip == HallClip;
                _plates.visible = hall;
                if (hall) _plates.Show(time);
            }
            CheckStall(time);
            if (_phase == Phase.Done) return;
            if (_phase == Phase.Car && !_carShown && Shown()) { _carShown = true; Say(null, Narration); }
            if (_phase == Phase.Exit && _clip == HallClip && time >= JoinAt) { Enter(Phase.Talk); Speak(0); }
            if (_phase == Phase.Waiting && _dark && _prepared) OpenHq();
            if (_phase == Phase.Building && (HqProposalView.EntryHeld || Time.realtimeSinceStartup - _builtAt > HqWaitSeconds)) OpenOffice();
            if (_phase == Phase.Dark && Shown()) ShowOffice();
            if (_phase == Phase.Office && _clipEnded) Leave();
        });
    }

    // 今の動画の絵が描かれ始めた。WebGL で frame が進むかは確かめていないので、ビルドで使ってきた時刻の進み（JoinAt・CheckStall と同じ）で見る
    bool Shown() => _video.isPrepared && _video.time > 0d;

    void CheckStall(double time)
    {
        // かごと社長室の絵が出ないまま、または本社が組めないまま止まったときも待ち画面へ落ちる
        if ((_phase == Phase.Car && !_carShown) || _phase == Phase.Dark)
        {
            if (Time.realtimeSinceStartup - _enteredAt > StallSeconds) GiveUp(L.F("動画の絵が {0} 秒出ない: {1}", StallSeconds, _clip));
            return;
        }
        if (_phase != Phase.Exit && _phase != Phase.Office) return;
        if (_clipEnded) return;
        var now = Time.realtimeSinceStartup;
        if (time != _seenTime) { _seenTime = time; _seenAt = now; return; }
        if (now - _seenAt > StallSeconds) GiveUp(L.F("動画が {0} 秒進まない: {1}", StallSeconds, _clip));
    }

    // 用意の段を 1 回に 1 段（WebGL は主スレッドだけなので、段の間でコマを返す）。
    // 1 段で描画が 1 秒近く止まる（エディタの測り）ので、進めるのは絵がほぼ止まっているかごの場面の語りを打ち終えた後と、台詞の後の Loading の間だけ
    // （語りの途中で進めると「私は…朝倉」の所で字送りが止まって見えた・人の最終確認 20261206-a26a7bc6）
    void StepPrepare()
    {
        if (_prepared || _steps == null) return;
        if (!(_phase == Phase.Car && _carShown && _typer != null && !_typer.Typing) && !(_phase == Phase.Waiting && _dark)) return;
        if (_steps.MoveNext()) return;
        _prepared = true;
        _steps.Dispose();
        _steps = null;
    }

    void Press()
    {
        if (_typer != null && _typer.FinishIfTyping()) return;
        // 廊下は押しても送らない（WebGL で時刻の代入が 0 へ戻ることがあり、頭から 4 倍で流れて「止まったり高速になったり」に見えた・人の書き足し 20261207-ec84099e・WebGL の測り 20261207-d4d198db）
        if (_typer == null || _band.style.display == DisplayStyle.None) return;
        if (_phase == Phase.Car)
        {
            // 字幕の帯は話している間だけ（出しっぱなしは違和感があった・人の書き足し 20261207-00decd54。胸から下の無い所はカメラの写し方で画面の外へ出す・IntroCinema.Frame）
            HideBand();
            if (_plates == null) { _video.Pause(); MakePlates(); }
            Enter(Phase.Exit);
            Play(HallClip, false);
            return;
        }
        if (_phase != Phase.Talk) return;
        if (_line < WalkLines.Length - 1)
        {
            Speak(_line + 1);
            return;
        }
        HideBand();
        GoDark();
    }

    // 秘書は本編の 3D の部屋と同じ、紙の切り抜きの縁つきの種の顔の板（動画の朝倉の板 meeting-person-asakura も縁つき。縁なしで重ねると同じ画面で秘書だけ板が無く見えた・桜井さんの「タッチを合わせる」・人の書き足し 20261207-3a772719・20261208-e42b0eae）。
    // 顔の合成を使えないときは席のラフ画
    void MakePlates()
    {
        var data = Resources.Load<TextAsset>("Intro/hall-plates");
        _secretaryPlate = HallPlates.Whitened(FaceArt.PlateOf(SecretaryKey) ?? IntroCinema.SketchPlate(SecretaryKey));
        _plates = new HallPlates(data == null ? string.Empty : data.text, _secretaryPlate) { visible = false };
        _layer.Insert(_layer.IndexOf(_band), _plates);
    }

    void Speak(int line)
    {
        _line = line;
        Say(WalkLines[line].Speaker, WalkLines[line].Text);
    }

    void Say(string speaker, string text)
    {
        _speaker.text = speaker ?? string.Empty;
        _speaker.style.display = string.IsNullOrEmpty(speaker) ? DisplayStyle.None : DisplayStyle.Flex;
        _text.text = text;
        _band.style.display = DisplayStyle.Flex;
        _typer?.Stop();
        _hint.style.display = DisplayStyle.None;
        // 押せることの添え書きは最初の台詞（かごの中の語り）だけ
        var first = _phase == Phase.Car;
        _typer = ScenePace.Begin(_layer, new[] { _text }, _mark, () => { if (first) _hint.style.display = DisplayStyle.Flex; }, charMilliseconds: CharMilliseconds);
        Sfx.Play(Sfx.Cue.Click);
    }

    void HideBand()
    {
        _typer?.Stop();
        _typer = null;
        _band.style.display = DisplayStyle.None;
    }

    // 台詞の後すぐ暗転し、用意が済んでいなければ黒の上に Loading を出して待つ（段は暗転の後にだけ進める）
    void GoDark()
    {
        Enter(Phase.Waiting);
        Tween(FadeOut, t => _curtain.style.opacity = t, () => Guard(() =>
        {
            _dark = true;
            // 本社を組む間（エディタで 10 秒余り・会議室の人の顔を組む）も止まって見えないよう、組み始める前のコマで出しておく
            _loading.style.display = DisplayStyle.Flex;
        }));
    }

    // 暗転の間に本社を組み、部品を止めたまま演出の裏に置く。座る動画は本社が待つ所まで組めてから流す
    void OpenHq()
    {
        Enter(Phase.Building);
        HqProposalView.HoldEntry = true;
        _hqOpened = true;
        _finish?.Invoke();
        // 本社を開くと画面を閉じる処理（CloseAllScreens）が重ねた層も外すので、演出の層を一番上に戻し、止まった刻みを掛け直す
        if (_layer.parent != _host) _host.Add(_layer);
        _layer.BringToFront();
        _tick?.Pause();
        _tick = _layer.schedule.Execute(Tick).Every(16);
        _builtAt = Time.realtimeSinceStartup;
    }

    void OpenOffice()
    {
        Enter(Phase.Dark);
        Play(OfficeClip, false);
    }

    // 社長室の動画の絵が出てから明ける
    void ShowOffice()
    {
        _loading.style.display = DisplayStyle.None;
        Enter(Phase.Office);
        Tween(FadeIn, t => _curtain.style.opacity = 1f - t, null);
    }

    // 座り終わったら、演出の絵を SlideSeconds で消し、消えてから本社の部品を IntroSlideSeconds かけて四方からすべり込ませる
    void Leave()
    {
        Enter(Phase.Leaving);
        _layer.pickingMode = PickingMode.Ignore;
        // 薄くなる間にスキップの釦が上の帯に重なって透けた（Sol の検収 20261206）
        var skip = _layer.Q("introSkip");
        if (skip != null) skip.style.display = DisplayStyle.None;
        // 絵が消えきってから部品を出す（絵の下をすべると部品が薄く浮かび上がって見えた・Sol の検収 a26）
        Tween(HqProposalView.SlideSeconds, t => _layer.style.opacity = 1f - t, () =>
        {
            // Close が投げても本社の部品は必ず出す（隠れたまま残ると行き止まり・レビュー review-a26 の P2-2）
            try { Close(); }
            finally { HqProposalView.ReleaseEntry(); }
        });
    }

    // スキップ: 演出を閉じ、残りの用意を待ち画面で進めてから本社へ
    void Skip()
    {
        if (_phase == Phase.Leaving || _phase == Phase.Done) return;
        var rest = _steps;
        var prepared = _prepared;
        _steps = null;
        Close();
        if (_hqOpened) { HqProposalView.ReleaseEntry(); return; }
        if (prepared || rest == null) _finish?.Invoke();
        else LoadingCurtain.Run(_host, L.F("{0}年度を始めます", GameRun.StartingYear), Rest(rest), _stageCount, _finish);
    }

    static IEnumerable<string> Rest(IEnumerator<string> steps)
    {
        using (steps) while (steps.MoveNext()) yield return steps.Current;
    }

    void Close()
    {
        if (_phase == Phase.Done) return;
        _phase = Phase.Done;
        _tick?.Pause();
        _typer?.Stop();
        _layer?.RemoveFromHierarchy();
        ReleaseVideo();
        if (_secretaryPlate != null) UnityEngine.Object.Destroy(_secretaryPlate);
        _secretaryPlate = null;
    }

    void ReleaseVideo()
    {
        if (_video != null) _video.Stop();
        if (_videoHost != null) UnityEngine.Object.Destroy(_videoHost);
        _videoHost = null;
        _video = null;
        if (_videoTarget != null) { _videoTarget.Release(); UnityEngine.Object.Destroy(_videoTarget); }
        _videoTarget = null;
    }

    void Enter(Phase phase)
    {
        _phase = phase;
        _enteredAt = Time.realtimeSinceStartup;
    }

    // 進める途中で投げたら演出を閉じ、残りの用意を待ち画面で進める（行き止まりにしない）。
    // 本番の WebGL は例外を拾えず投げた所で止まるので、ここに頼るのは Editor だけ。分かっている失敗は投げずに GiveUp を呼ぶ
    void Guard(Action step)
    {
        try { step(); }
        catch (Exception e)
        {
            GiveUp(e.Message);
        }
    }

    void GiveUp(string why)
    {
        if (_phase == Phase.Done) return;
        Debug.LogWarning("[intro] 演出を進められない。待ち画面で始める: " + why);
        if (_phase == Phase.Leaving) { HqProposalView.ReleaseEntry(); Close(); return; }
        // 社名の窓の間（かごの動画の先読み）に動画が失敗したら、動画だけ捨てる。演出の層がまだ無いのに Skip すると、対局を作る前に本社を開いてしまう（確定で待ち画面の道へ進む）
        if (_layer == null) { ReleaseVideo(); return; }
        Skip();
    }

    void Tween(float seconds, Action<float> step, Action done)
    {
        var start = Time.realtimeSinceStartup;
        IVisualElementScheduledItem item = null;
        item = _host.schedule.Execute(() =>
        {
            var t = Mathf.Clamp01((Time.realtimeSinceStartup - start) / seconds);
            step(t);
            if (t < 1f) return;
            item.Pause();
            done?.Invoke();
        }).Every(16);
    }

    static Label Text(string text, string className)
    {
        var label = new Label(text) { pickingMode = PickingMode.Ignore };
        label.AddToClassList(className);
        return label;
    }

    static void Place(VisualElement element, float left, float top, float width, float height)
    {
        element.style.position = Position.Absolute;
        element.style.left = left;
        element.style.top = top;
        if (width > 0f) element.style.width = width;
        if (height > 0f) element.style.height = height;
    }

    static VisualElement Fill(VisualElement element)
    {
        Place(element, 0f, 0f, 960f, 540f);
        return element;
    }
}
