using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 本社の部屋（社長室）の場面の流し手（RestSceneScript の台本）。上場の式典の水野の場面（IpoCeremonyMovie.ShowOffice）と同じ作り:
// 暗い間に本社の部屋へ人の板を替えて 1 回だけ描き、その絵の上に吹き出しを出し、台詞を 1 字ずつ出して押すと進む（ScenePace）。部屋が描けない・板が無い・再生していないときは何も出さず、すぐ done を呼ぶ。
// 終わりは暗くして、done（次の画面を開く）を呼んでから晴らす。done は 1 回だけ。
public sealed class HqRoomScene
{
    private const float FadeIn = 0.4f;
    private const float FadeOut = 0.4f;
    // スキップは 0.3 秒で暗くして終える（幕の秒の目安 200〜500ms・b3-transition-timing.md）
    private const float SkipFade = 0.3f;
    private const string LayerName = "hqRoomScene";

    private readonly VisualElement _host;
    private readonly RestSceneScript.Scene _scene;
    private readonly Action _done;
    private readonly bool _fromBlack;
    private readonly VisualElement _layer;
    private readonly VisualElement _picture;
    private readonly VisualElement _curtain;
    private readonly Button _skip;
    private VisualElement _bubble;
    private int _beat = -1;
    private ScenePace _typer;
    private IReadOnlyList<KeyValuePair<string, Action>> _answers;
    private Action _picked;
    private VisualElement _answerBox;
    private float _answersAt;
    // 答えが並んでから押しを受けるまでの間。頼みを連打で飛ばした次の押しが、読む前の答えに当たらないようにする（review-reveal の返し 1）
    private const float AnswerGuardSeconds = 0.5f;
    // 答えの並び（下の右・幅 360）。社長の吹き出し（下の左 40,350）と来客の吹き出し（人の左上 128,140）のどちらとも重ねない（review4 の返し 1）
    // 答えを並べる場面は、終わりの社長の 1 言（「…話を聞こう。」など）を言わずに、来客の頼みのところで答えへ移る（社長の答えは選ぶ物なので・review の来客への答え A-02）
    private int SpokenCount
    {
        get
        {
            var count = _scene.Beats.Count;
            if (_answers == null || _answers.Count == 0) return count;
            while (count > 1 && _scene.Beats[count - 1].Tag == RestSceneScript.PresidentTag) count--;
            return count;
        }
    }

    private const float AnswerLeft = 560f, AnswerTop = 330f, AnswerWidth = 360f;
    private bool _speaking;
    private bool _ended;
    private bool _completed;
    private bool _roomUsed;
    private bool _spoke;
    private bool _shared;
    private string _personKey;

    public static bool Busy { get; private set; }

    // 直近の Play で吹き出しが 1 つでも出たか（done の中で読む。出ていなければ呼び手は場面の代わりの 2D を出す）
    public static bool LastShown { get; private set; }

    // fromBlack は呼び元がすでに真っ暗なとき（期の切り替えの幕・採決の最後の暗転）。そうでなければ 0.4 秒で暗くしてから入る
    // 最後の 1 言の後に出す答え（来客にその場で答える）。選ぶと暗くして、done の後に選んだ物を呼ぶ。選ばずに飛ばすと LastAnswered は偽
    public static bool LastAnswered { get; private set; }

    public static void Play(VisualElement host, RestSceneScript.Scene scene, Action done, bool fromBlack = false, IReadOnlyList<KeyValuePair<string, Action>> answers = null)
    {
        LastShown = false;
        LastAnswered = false;
        if (scene == null || Busy || host == null || !Application.isPlaying || ChairWarning.RequestedOff || !PersonReady(scene))
        {
            done?.Invoke();
            return;
        }
        HqRoomScene movie = null;
        try
        {
            Busy = true;
            movie = new HqRoomScene(host, scene, done, fromBlack);
            movie._answers = answers;
            movie.Start();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[hqscene] 場面を始められない。飛ばす: " + e.Message);
            if (movie != null) movie.Complete();
            else
            {
                Busy = false;
                done?.Invoke();
            }
        }
    }

    // 絵に立たせる人の板が無いときは場面を出さない（差し戻しの場面の ReturnSceneWanted と同じ）
    private static bool PersonReady(RestSceneScript.Scene scene)
    {
        if (scene.PersonKey != null && !HqRoomBuilder.HasRuntimeTag("meeting-person-" + scene.PersonKey)) return false;
        foreach (var beat in scene.Beats)
            if (beat.PersonKey != null && !HqRoomBuilder.HasRuntimeTag("meeting-person-" + beat.PersonKey)) return false;
        return true;
    }

    private HqRoomScene(VisualElement host, RestSceneScript.Scene scene, Action done, bool fromBlack)
    {
        _host = host;
        _scene = scene;
        _personKey = scene.PersonKey;
        _done = done;
        _fromBlack = fromBlack;
        _layer = Fill(new VisualElement());
        _layer.name = LayerName;
        Parts.AttachStyle(_layer);
        _layer.pickingMode = PickingMode.Position;
        _layer.RegisterCallback<PointerUpEvent>(_ => Press());
        _picture = Fill(new VisualElement());
        _picture.pickingMode = PickingMode.Ignore;
        _curtain = Fill(new VisualElement());
        _curtain.AddToClassList("parts-curtain");
        _curtain.style.opacity = fromBlack ? 1f : 0f;
        _curtain.pickingMode = PickingMode.Ignore;
        _skip = Parts.MakeButton(L.T("スキップ"), Skip);
        Place(_skip, 852f, 12f, 92f, 36f);
        _skip.style.display = DisplayStyle.None;
        // 「スキップ」を押した指が下の層の「次へ」にも届かないようにする
        _skip.RegisterCallback<PointerUpEvent>(e => e.StopPropagation());
        _layer.Add(_picture);
        _layer.Add(_curtain);
        _layer.Add(_skip);
    }

    private void Start()
    {
        _host.Add(_layer);
        if (_fromBlack) After(0.05f, Reveal);
        // 本社の部品は始まりの演出と同じ向きへすべり出させてから暗くする（人の最終確認 20261206-a26a7bc6）
        else
        {
            // すべり出しは本社の刻みで進むので、途中で本社が外れると終わりが来ない。場面の層でも待ち、先に来た方で 1 回だけ暗くする（レビュー review-a26 の P2-1）
            var dimmed = false;
            void Dim()
            {
                if (dimmed) return;
                dimmed = true;
                Tween(FadeIn, t => _curtain.style.opacity = t, Reveal);
            }
            HqProposalView.SlideOutLive(Dim);
            AfterMotion(HqProposalView.SlideSeconds + 0.2f, Dim);
        }
    }

    // 暗い間に部屋を描き（1〜2 秒かかる）、描けたら晴らして 1 言目へ。描けなければそのまま終える
    private void Reveal()
    {
        Guard(() =>
        {
            if (!DrawRoom())
            {
                Complete();
                return;
            }
            _picture.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(HqProposalView.Room3D.Target));
            Tween(FadeIn, t => _curtain.style.opacity = 1f - t, () => Guard(() => Speak(0)));
        });
    }

    private bool DrawRoom()
    {
        try
        {
            if (!HqProposalView.EnsureRoom3D() || HqProposalView.Room3D == null) return false;
            var room = HqProposalView.Room3D;
            // 板を替えたら、描けなくても戻す（IpoCeremonyMovie.DrawOffice と同じ）
            _roomUsed = true;
            _shared = HqProposalView.Room3DShared;
            if (_personKey != null) room.SetPerson(_personKey, HqRoomBuilder.LoadRuntimeTag("meeting-person-" + _personKey));
            else room.RestoreKuzePerson();
            return room.TrySetFrame(HqRoomView.FrameCount - 1) && room.Target != null;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[hqscene] 本社の部屋を描けない。場面を飛ばす: " + e.Message);
            return false;
        }
    }

    private void Guard(Action step)
    {
        try { step(); }
        catch (Exception e)
        {
            Debug.LogWarning("[hqscene] 場面を進められない。飛ばす: " + e.Message);
            Complete();
        }
    }

    private void Speak(int index)
    {
        if (_ended) return;
        // 答えを並べる場面は、最後の 1 言を残したまま答えへ移る（End → ShowAnswers）
        var holdLast = index >= SpokenCount && _answers != null && _answers.Count > 0 && _picked == null;
        if (!holdLast)
        {
            _bubble?.RemoveFromHierarchy();
            _bubble = null;
        }
        if (index >= SpokenCount)
        {
            End();
            return;
        }
        _beat = index;
        _spoke = true;
        var beat = _scene.Beats[index];
        if (beat.PersonKey != null && beat.PersonKey != _personKey)
        {
            _speaking = false;
            _skip.style.display = DisplayStyle.None;
            Tween(FadeOut, t => _curtain.style.opacity = t, () =>
            {
                _personKey = beat.PersonKey;
                // 同じカメラ姿勢の描画を再利用すると前の人物が残るため、描画の置き場も作り直す。
                HqProposalView.Room3D.ReleaseTargets();
                if (!DrawRoom()) { Complete(); return; }
                _picture.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(HqProposalView.Room3D.Target));
                Tween(FadeIn, t => _curtain.style.opacity = 1f - t, () => Speak(index));
            });
            return;
        }
        // 吹き出しは議長の場面（DismissalVoteMovie）と同じ部品: 名札・23px の台詞（判断 20261125-800b7382）・出終わってから右下の ▶／最後は ×（「閉じるじゃなくて×で」）・人の側の尾。
        // 社長は絵の外から話すので尾を付けず、社員の吹き出し（人の左上）と離して下の左に置く（どちらが話しているか分かるように・ユーザー指摘 2026-11-26）
        _bubble = new VisualElement();
        _bubble.pickingMode = PickingMode.Ignore;
        var tag = new Label(beat.Tag);
        tag.AddToClassList("hq3d-name-tag");
        tag.style.position = Position.Relative;
        tag.style.left = 0f;
        tag.style.top = 0f;
        tag.style.alignSelf = Align.FlexStart;
        tag.pickingMode = PickingMode.Ignore;
        _bubble.Add(tag);
        var speech = new VisualElement();
        speech.AddToClassList("hq3d-speech");
        speech.style.position = Position.Relative;
        speech.style.left = 0f;
        speech.style.top = 6f;
        speech.pickingMode = PickingMode.Ignore;
        var body = new VisualElement();
        body.AddToClassList("hq3d-speech-body");
        body.pickingMode = PickingMode.Ignore;
        var labels = new List<Label>();
        foreach (var sentence in HqProposalView.Sentences(beat.Text))
        foreach (var line in HqProposalView.WrapLinesFor(sentence, HqProposalView.DismissalSpeechTextWidth, HqProposalView.DismissalSpeechFontPx))
        {
            var label = new Label(line);
            label.AddToClassList("hq3d-speech-text");
            label.pickingMode = PickingMode.Ignore;
            body.Add(label);
            labels.Add(label);
        }
        speech.Add(body);
        // 答えを並べる場面の最後の 1 言は印を付けず、出終わったら答えを並べる（頼みを読み終えてから答える）
        var last = index == SpokenCount - 1;
        var answering = last && _answers != null && _answers.Count > 0 && _picked == null;
        var mark = answering ? null : ScenePace.MakeMark(last);
        if (mark != null) speech.Add(mark);
        if (beat.Tail)
        {
            var tail = new VisualElement();
            tail.AddToClassList("hq3d-speech-tail");
            tail.pickingMode = PickingMode.Ignore;
            speech.Add(tail);
        }
        _bubble.Add(speech);
        if (beat.Tail) Place(_bubble, 128f, 140f, 360f, -1f);
        else Place(_bubble, 40f, 350f, 360f, -1f);
        _layer.Insert(_layer.IndexOf(_curtain), _bubble);
        if (_scene.Skippable) _skip.style.display = DisplayStyle.Flex;
        _speaking = true;
        Sfx.Play(Sfx.Cue.Click);
        _typer?.Stop();
        _typer = ScenePace.Begin(_layer, labels, mark, answering ? () => Guard(ShowAnswers) : (Action)null);
    }

    // 押し: 出ている途中は最後まで出す・出終わっていれば次の台詞へ（最後は閉じる）
    private void Press()
    {
        if (_ended || !_speaking) return;
        if (_typer != null && _typer.FinishIfTyping()) return;
        Guard(() => Speak(_beat + 1));
    }

    // 最後の 1 言の後。去る場面は扉の音を鳴らし、0.4 秒で暗くして終える
    private void End()
    {
        _typer?.Stop();
        if (_answers != null && _answers.Count > 0 && _picked == null)
        {
            ShowAnswers();
            return;
        }
        _ended = true;
        _speaking = false;
        _skip.style.display = DisplayStyle.None;
        if (_scene.Door) Sfx.Play(Sfx.Cue.Door);
        Tween(FadeOut, t => _curtain.style.opacity = t, Complete);
    }

    private void Skip()
    {
        _typer?.Stop();
        if (_ended) return;
        _ended = true;
        _speaking = false;
        _skip.style.display = DisplayStyle.None;
        _bubble?.RemoveFromHierarchy();
        _bubble = null;
        Tween(SkipFade, t => _curtain.style.opacity = t, Complete);
    }

    // 暗いまま部屋を放して done（次の画面）を呼び、その上から 0.4 秒で晴らす。done が重ねた画面（敗北の画面）の上に幕を置き直す
    private void Complete()
    {
        if (_completed) return;
        _completed = true;
        _ended = true;
        _typer?.Stop();
        _curtain.style.opacity = 1f;
        _bubble?.RemoveFromHierarchy();
        _skip.style.display = DisplayStyle.None;
        ReleaseRoom();
        Busy = false;
        LastShown = _spoke;
        _answerBox?.RemoveFromHierarchy();
        _bubble?.RemoveFromHierarchy();
        LastAnswered = _picked != null;
        // 幕が晴れたとき本社の部品が出たまま見えないよう先に隠し、晴れたらすべり込ませる
        var hidden = HqProposalView.HideLive();
        try { _done?.Invoke(); _picked?.Invoke(); }
        catch (Exception e) { Debug.LogWarning("[hqscene] 終わりの処理で例外: " + e.Message); }
        _picture.style.display = DisplayStyle.None;
        _layer.pickingMode = PickingMode.Ignore;
        // 層が外れていると Tween が刻まれず、本社の部品が隠れたままの行き止まりになる。外れていればすぐ出す
        if (_layer.parent == null) { HqProposalView.SlideInLive(hidden); return; }
        _layer.BringToFront();
        Tween(FadeOut, t => _curtain.style.opacity = 1f - t, () =>
        {
            _layer.RemoveFromHierarchy();
            HqProposalView.SlideInLive(hidden);
        });
    }

    // 来客が部屋にいるまま答えを並べる。選ぶまで待つ（選ぶのは遊ぶ人の判断）
    private void ShowAnswers()
    {
        _speaking = false;
        // 来客の最後の 1 言（頼み）は残したまま答えを並べる（消すと何に答えるのか分からない・review-pace の P2）
        _answerBox = new VisualElement();
        _answersAt = MotionClock.Now;
        Place(_answerBox, AnswerLeft, AnswerTop, AnswerWidth, -1f);
        foreach (var answer in _answers)
        {
            var go = answer.Value;
            var button = Parts.MakeButton(answer.Key, () =>
            {
                if (_picked != null || MotionClock.Now - _answersAt < AnswerGuardSeconds) return;
                _picked = go;
                _answerBox.RemoveFromHierarchy();
                End();
            });
            // 秘書の会話の答えと同じ見た目と間隔（parts-choice・下に space-8）。並べただけだと間が空かなかった（ユーザーの一言 cc19844b）
            button.AddToClassList("parts-choice");
            button.AddToClassList("parts-choice--answer");
            button.RegisterCallback<PointerUpEvent>(e => e.StopPropagation());
            _answerBox.Add(button);
        }
        _layer.Insert(_layer.IndexOf(_curtain), _answerBox);
    }

    // 借りた分を戻す（人の板を久世に・置き場を放す。本社を開き直すと作り直す・IpoCeremonyMovie.ReleaseOffice と同じ）
    private void ReleaseRoom()
    {
        if (!_roomUsed) return;
        _roomUsed = false;
        try
        {
            HqProposalView.Room3D?.RestoreKuzePerson();
            // 本社の画面が同じ部屋を背景に使っているときは、置き場を放さず背景を休みのコマ（0）に戻す（本社の背景が消える・来客の人が残るのを防ぐ）
            if (_shared) HqProposalView.Room3D?.TrySetFrame(0);
            else HqProposalView.ReleaseRoom3DTargets();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[hqscene] 本社の部屋を戻せない: " + e.Message);
        }
    }

    private void Tween(float seconds, Action<float> step, Action done)
    {
        var start = MotionClock.Now;
        IVisualElementScheduledItem item = null;
        item = _layer.schedule.Execute(() =>
        {
            var t = Mathf.Clamp01((MotionClock.Now - start) / seconds);
            step(Mathf.SmoothStep(0f, 1f, t));
            if (t < 1f) return;
            item.Pause();
            Guard(() => done?.Invoke());
        }).Every(16);
    }

    private void After(float seconds, Action done) => _layer.schedule.Execute(() => Guard(done)).StartingIn(Mathf.RoundToInt(seconds * 1000f));

    // MotionClock で動く演出を待つ保険は MotionClock で数える（撮影中は実時間の予定表が先に鳴り、すべり出しの途中で暗くなった）
    private void AfterMotion(float seconds, Action done)
    {
        var due = MotionClock.Now + seconds;
        IVisualElementScheduledItem item = null;
        item = _layer.schedule.Execute(() =>
        {
            if (MotionClock.Now < due) return;
            item.Pause();
            Guard(done);
        }).StartingIn(Mathf.RoundToInt(seconds * 1000f)).Every(50);
    }

    private static void Place(VisualElement element, float left, float top, float width, float height)
    {
        element.style.position = Position.Absolute;
        element.style.left = left;
        element.style.top = top;
        if (width > 0f) element.style.width = width;
        if (height > 0f) element.style.height = height;
    }

    private static VisualElement Fill(VisualElement element)
    {
        Place(element, 0f, 0f, 960f, 540f);
        return element;
    }
}
