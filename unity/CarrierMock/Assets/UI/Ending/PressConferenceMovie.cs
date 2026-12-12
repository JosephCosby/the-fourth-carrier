using System.Collections.Generic;
using System;
using UnityEngine;
using UnityEngine.UIElements;

// 自主公表（docs/governance/misconduct.md §6）の会見。罰や発覚の計算は呼び元に任せる。
// 会場: research-notes/press-conference-venue.md。吹き出しと 1 字ずつ出して押すと進む形（ScenePace）は HqRoomScene と共通。
public sealed class PressConferenceMovie
{
    public const string LayerName = "pressConference";
    const string SeenKey = "press-conference-seen";
    const float FadeSeconds = 0.4f, PrepareTimeout = 5f;
    // 平らな人の板は傾けても正面からは縮むか横に倒れて見える（Terra の検収 A-01）。頭が机の高さへ沈む形でお辞儀を見せ、傾きは浅く添える
    const float BowDegrees = -12f, BowDrop = 0.32f, BowSwap = 0.15f, BowHoldSeconds = 1.6f, QuestionMinSeconds = 0.6f;
    // 全面の明滅は薄く、間を空けた 2 回だけ。連打や時刻の遅れで回数を増やさない。
    const float FlashOpacity = 0.12f, FlashSeconds = 0.09f, FlashInterval = 0.65f;
    const int FlashCount = 2;
    const long FrameMilliseconds = 16;
    const float SkipLeft = 852f, SkipTop = 12f, SkipWidth = 92f, SkipHeight = 36f;
    // 社長の言葉は本社の場面と同じく左下に尾なしで置き、正面の寄りで社長の顔を隠さない（be6afc99）。司会・記者・ト書きは画面の外の声なので、右下の机の前に置く（右上は社名の看板と同席者の頭に重なった）
    const float BubbleLeft = 24f, BubbleTop = 330f, BubbleWidth = 360f, SpeechGap = 6f;
    const float CaptionLeft = 584f, CaptionTop = 356f;
    const string Intro = "ただいまより、\n記者会見を始めます。";
    const string Apology = "このたびは、\n多大なご迷惑とご心配を\nおかけしました。";
    const string Question = "いつから知っていたんですか。";
    // お辞儀の間のト書き（名札は出さない・静止画でも何をしているか分かるように）。押すと記者の質問へ

    enum Phase { Cover, Prepare, Reveal, Intro, Apology, Bow, Flash, BowHold, Question, Exit, Uncover }
    readonly VisualElement _host, _layer, _picture, _curtain, _flash, _dissolve;
    // 引き・寄り・お辞儀の切り替わりは、前の画を重ねて 1 秒で薄くする（動きの省略・ユーザーの一言 cc19844b「フェード的な感じで1秒で場面転換の明転」）
    const float DissolveSeconds = 1f;
    RenderTexture _snap;
    float _dissolveAt = -1f;
    readonly Button _skip;
    readonly Action _done;
    readonly bool _skippable;
    VisualElement _words;
    ScenePace _typer;
    CeremonyText _text;
    // 会場の色は役のトークン（Tokens.uss の .paint-press-room）から読む。読み終わるまで暗転のまま待つ
    readonly PressRoomPalette _palette = new PressRoomPalette();
    PressRoomView _view;
    float _standY;
    IVisualElementScheduledItem _tick;
    Phase _phase;
    float _phaseAt;
    bool _finished, _released, _sawQuestion;
    public static bool Busy { get; private set; }

    public static void Play(VisualElement host, Action done)
    {
        if (host == null || !Application.isPlaying || Busy || IpoCeremonyMovie.Busy)
        {
            done?.Invoke();
            return;
        }
        PressConferenceMovie movie = null;
        try
        {
            movie = new PressConferenceMovie(host, done);
            Busy = true;
            movie.Start();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[press] 会見を始められない。飛ばす: " + e.Message);
            if (movie != null) movie.Complete();
            else { Busy = false; done?.Invoke(); }
        }
    }

    PressConferenceMovie(VisualElement host, Action done)
    {
        _host = host;
        _done = done;
        _skippable = LaunchOptions.GetInt(SeenKey, 0) != 0;
        _layer = Fill(new VisualElement { name = LayerName });
        Parts.AttachStyle(_layer);
        _palette.Bind(_layer);
        // 押し: 出ている途中は最後まで出す・出終わっていれば次へ。押しは下の画面へ通さない
        _layer.RegisterCallback<PointerUpEvent>(e => { Press(); e.StopPropagation(); });
        _layer.RegisterCallback<DetachFromPanelEvent>(_ => Complete());
        _picture = Fill(new VisualElement { pickingMode = PickingMode.Ignore });
        _dissolve = Fill(new VisualElement { pickingMode = PickingMode.Ignore });
        _dissolve.style.display = DisplayStyle.None;
        _curtain = Fill(new VisualElement { pickingMode = PickingMode.Ignore });
        _curtain.AddToClassList("parts-curtain");
        _curtain.style.opacity = 0f;
        _flash = Fill(new VisualElement { pickingMode = PickingMode.Ignore });
        _flash.style.backgroundImage = new StyleBackground(Texture2D.whiteTexture);
        _flash.style.opacity = 0f;
        _skip = Parts.MakeButton(L.T("スキップ"), () => Guard(Exit));
        _skip.name = "pressConferenceSkip";
        Place(_skip, SkipLeft, SkipTop, SkipWidth, SkipHeight);
        _skip.style.display = DisplayStyle.None;
        _skip.RegisterCallback<PointerUpEvent>(e => e.StopPropagation());
        _layer.Add(_picture);
        _layer.Add(_dissolve);
        _layer.Add(_flash);
        _layer.Add(_curtain);
        _layer.Add(_skip);
    }

    void Start()
    {
        _host.Add(_layer);
        SetPhase(Phase.Cover);
        _tick = _layer.schedule.Execute(() => Guard(Step)).Every(FrameMilliseconds);
    }

    void Guard(Action action)
    {
        if (_finished) return;
        try { action(); }
        catch (Exception e)
        {
            Debug.LogWarning("[press] 会見を進められない。飛ばす: " + e.Message);
            Complete();
        }
    }

    void SetPhase(Phase phase) { _phase = phase; _phaseAt = Time.realtimeSinceStartup; }

    // 今の画を写し取って上に重ね、draw で次の画を描いてから、重ねた画を 1 秒で薄くする
    bool Dissolve(System.Func<bool> draw)
    {
        EndDissolve();
        var target = _view?.Target;
        if (target != null)
        {
            _snap = new RenderTexture(target.descriptor);
            Graphics.Blit(target, _snap);
            _dissolve.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_snap));
            _dissolve.style.opacity = 1f;
            _dissolve.style.display = DisplayStyle.Flex;
            _dissolveAt = Time.realtimeSinceStartup;
        }
        return draw();
    }

    void StepDissolve()
    {
        if (_dissolveAt < 0f) return;
        var t = (Time.realtimeSinceStartup - _dissolveAt) / DissolveSeconds;
        if (t >= 1f) { EndDissolve(); return; }
        _dissolve.style.opacity = 1f - t;
    }

    void EndDissolve()
    {
        _dissolveAt = -1f;
        _dissolve.style.display = DisplayStyle.None;
        _dissolve.style.backgroundImage = StyleKeyword.None;
        if (_snap != null) { _snap.Release(); UnityEngine.Object.Destroy(_snap); _snap = null; }
    }

    // お辞儀の姿勢（bow 0 = 立つ・1 = 下げきる）
    void PoseBow(float bow)
    {
        var hall = _view.Hall;
        for (var i = 0; i < hall.People.Count; i++)
        {
            var person = hall.People[i];
            // お辞儀の絵がある人は絵を替える（平らな板を傾けても、お辞儀に見えなかった）
            if (hall.Bowing[i] != null)
            {
                hall.Pose(i, bow >= BowSwap);
                continue;
            }
            person.localRotation = Quaternion.Euler(BowDegrees * bow, 0f, 0f);
            person.localPosition = new Vector3(person.localPosition.x, _standY - BowDrop * bow, person.localPosition.z);
        }
    }

    void Step()
    {
        StepDissolve();
        var elapsed = Time.realtimeSinceStartup - _phaseAt;
        var fade = Mathf.Clamp01(elapsed / FadeSeconds);
        switch (_phase)
        {
            case Phase.Cover:
                _curtain.style.opacity = fade;
                if (fade < 1f) return;
                // 色の役が読めないまま待つと、全面の層が押しを奪って暗転で止まる（review.md P1-1）。準備と同じ期限で飛ばす
                if (!_palette.Ready) { if (elapsed >= PrepareTimeout) Complete(); return; }
                _text = CeremonyText.PressBackdrop(AppHeader.CompanyName, _palette.Backdrop);
                if (!_text.Ok) { Complete(); return; }
                SetPhase(Phase.Prepare);
                break;
            case Phase.Prepare:
                if (!_text.Ready)
                {
                    if (elapsed >= PrepareTimeout) Complete();
                    return;
                }
                _view = new PressRoomView(PressRoomBuilder.Build(_text.Screen, _palette));
                // 式典と同じく、借りた描画層を画面側のカメラと光から外す（review.md P1-2）
                MeetingRoomBuilder.ExcludeLayerFromScene(_view.Hall.Root.transform, PressRoomBuilder.RoomLayer);
                _standY = _view.Hall.People.Count > 0 ? _view.Hall.People[0].localPosition.y : 0f;
                if (!Draw(PressShot.Wide)) return;
                _picture.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_view.Target));
                SetPhase(Phase.Reveal);
                break;
            case Phase.Reveal:
                _curtain.style.opacity = 1f - fade;
                if (fade < 1f) return;
                Speak(Phase.Intro, L.T("司会"), Intro, false);
                break;
            case Phase.Bow:
                // お辞儀は動かさず、下げきった姿勢へ 1 秒で溶かして替える（Advance の Apology で描いた）
                if (elapsed >= DissolveSeconds) SetPhase(Phase.Flash);
                break;
            case Phase.Flash:
                var pulse = elapsed % FlashInterval;
                _flash.style.opacity = elapsed < FlashCount * FlashInterval && pulse < FlashSeconds
                    ? FlashOpacity * (1f - pulse / FlashSeconds) : 0f;
                if (elapsed < FlashCount * FlashInterval) return;
                SetPhase(Phase.BowHold);
                break;
            case Phase.BowHold:
                // ト書きは出さない（見れば分かる・75b06bdc）。頭を下げたまま少し止めてから記者の質問へ。押せば待たずに進む
                if (elapsed >= BowHoldSeconds) RiseAndAsk();
                break;
            case Phase.Exit:
                _curtain.style.opacity = fade;
                if (fade < 1f) return;
                _picture.style.backgroundImage = StyleKeyword.None;
                Release();
                SetPhase(Phase.Uncover);
                break;
            case Phase.Uncover:
                _curtain.style.opacity = 1f - fade;
                if (fade >= 1f) Complete();
                break;
        }
    }

    bool Draw(PressShot shot, bool moving = false)
    {
        if (!_view.Draw(shot, moving)) { Complete(); return false; }
        _picture.MarkDirtyRepaint();
        return true;
    }

    void Press()
    {
        if (_typer != null && _typer.FinishIfTyping()) return;
        Advance();
    }

    void Advance() => Guard(() =>
    {
        switch (_phase)
        {
            case Phase.Intro:
                if (Dissolve(() => Draw(PressShot.President))) Speak(Phase.Apology, RestSceneScript.PresidentTag, Apology, false, true);
                break;
            case Phase.Apology:
                ClearWords();
                if (!Dissolve(() => { PoseBow(1f); return Draw(PressShot.President, true); })) break;
                SetPhase(Phase.Bow);
                break;
            case Phase.BowHold:
                RiseAndAsk();
                break;
            case Phase.Question:
                // 質問が出た直後の二度押し・遅れたタップで、質問を読まずに閉じない（review.md P2-1）
                if (Time.realtimeSinceStartup - _phaseAt < QuestionMinSeconds) break;
                Exit();
                break;
        }
    });

    void RiseAndAsk()
    {
        // 記者の質問は記者席の見える引きへ切り返す（寄りのままだと質問が登壇者の言葉に見えた）。立ち姿に戻すのも同じ 1 秒の溶かしの中
        if (!Dissolve(() => { PoseBow(0f); return Draw(PressShot.Wide, true); })) return;
        _sawQuestion = true;
        Speak(Phase.Question, L.T("記者"), Question, false);
    }

    void Speak(Phase phase, string who, string text, bool tail, bool president = false)
    {
        ClearWords();
        _words = new VisualElement { pickingMode = PickingMode.Ignore };
        var tag = new Label(who) { pickingMode = PickingMode.Ignore };
        tag.AddToClassList("hq3d-name-tag");
        Relative(tag);
        tag.style.alignSelf = Align.FlexStart;
        if (string.IsNullOrEmpty(who)) tag.style.visibility = Visibility.Hidden;
        _words.Add(tag);
        var bubble = new VisualElement { pickingMode = PickingMode.Ignore };
        bubble.AddToClassList("hq3d-speech");
        Relative(bubble);
        bubble.style.top = SpeechGap;
        var body = new VisualElement { pickingMode = PickingMode.Ignore };
        body.AddToClassList("hq3d-speech-body");
        var labels = new List<Label>();
        foreach (var line in text.Split('\n'))
        {
            var label = new Label(line) { pickingMode = PickingMode.Ignore };
            label.AddToClassList("hq3d-speech-text");
            body.Add(label);
            labels.Add(label);
        }
        bubble.Add(body);
        var mark = ScenePace.MakeMark(phase == Phase.Question);
        bubble.Add(mark);
        if (tail)
        {
            var point = new VisualElement { pickingMode = PickingMode.Ignore };
            point.AddToClassList("hq3d-speech-tail");
            bubble.Add(point);
        }
        _words.Add(bubble);
        Place(_words, president ? BubbleLeft : CaptionLeft, president ? BubbleTop : CaptionTop, BubbleWidth, 0f);
        _layer.Insert(_layer.IndexOf(_flash), _words);
        _skip.style.display = _skippable ? DisplayStyle.Flex : DisplayStyle.None;
        SetPhase(phase);
        _typer = ScenePace.Begin(_layer, labels, mark);
    }

    void ClearWords() { _typer?.Stop(); _typer = null; _words?.RemoveFromHierarchy(); _words = null; }

    void Exit()
    {
        if (_phase == Phase.Exit || _phase == Phase.Uncover) return;
        ClearWords();
        _flash.style.opacity = 0f;
        _skip.style.display = DisplayStyle.None;
        SetPhase(Phase.Exit);
    }

    void Release()
    {
        if (_released) return;
        _released = true;
        EndDissolve();
        try { _view?.Dispose(); }
        finally { _text?.Dispose(); }
    }

    void Complete()
    {
        if (_finished) return;
        _finished = true;
        _tick?.Pause();
        _typer?.Stop();
        Busy = false;
        _layer.RemoveFromHierarchy();
        try
        {
            Release();
            if (_sawQuestion) LaunchOptions.SetInt(SeenKey, 1);
        }
        catch (Exception e) { Debug.LogWarning("[press] 会見の片付け: " + e.Message); }
        finally { _done?.Invoke(); }
    }

    static void Relative(VisualElement element)
    {
        element.style.position = Position.Relative;
        element.style.left = 0f;
        element.style.top = 0f;
    }

    static void Place(VisualElement element, float x, float y, float width, float height)
    {
        element.style.position = Position.Absolute;
        element.style.left = x;
        element.style.top = y;
        element.style.width = width;
        if (height > 0f) element.style.height = height;
    }

    static VisualElement Fill(VisualElement element)
    {
        Place(element, 0f, 0f, PressRoomView.Width, PressRoomView.Height);
        return element;
    }
}
