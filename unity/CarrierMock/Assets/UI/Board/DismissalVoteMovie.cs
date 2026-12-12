using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 解職の採決の演出（タスク 20261119-eaed34cb のユーザーの手順 1〜7）。暗転の間に紙を隠し、描けている部屋の絵を拡大・移動して話し手に寄り、社長室の議長の予告と同じ吹き出し（hq3d-speech・1 字ずつ出して押すと進む・ScenePace）で話させる。
// カメラを描き直さないのは、部屋の描画が 1 回 2 秒台かかり 0.5 秒の移動に間に合わないため（[rt3d] board room の ms の実測）。最後の暗転が済んだら onDark を呼び、採決の確定は呼び手が行う
public sealed class DismissalVoteMovie
{
    // 採決の演出と議長の場面（ChairSceneScript）で違う所。曲（null は流さない）・黒のまま置く秒・最後の暗転の秒・右上の「スキップ」を出すか
    public readonly struct Staging
    {
        public readonly string Music;
        public readonly float BlackHold;
        public readonly float EndFade;
        public readonly bool Skippable;

        public Staging(string music, float blackHold, float endFade, bool skippable)
        {
            Music = music;
            BlackHold = blackHold;
            EndFade = endFade;
            Skippable = skippable;
        }

        public static Staging Vote => new Staging("vote", 1f, 2f, false);
    }

    private const float FadeIn = 0.5f;
    private const float FadeOut = 0.5f;
    private const float CameraMove = 0.5f;
    private const float SpeakDelay = 0.1f;
    // スキップは 0.3 秒で暗くして終える（幕の秒の目安 200〜500ms・b3-transition-timing.md）
    private const float SkipFade = 0.3f;
    // 寄ったときの人の幅（960×540 の画面で）と、顔を置く点（画面の中央・タスク 20261118-58597ec2 のユーザーの指摘）。吹き出しは顔の左で、尾が顔の高さに来る
    private const float FramedWidth = 420f;
    private const float MaxZoom = 7f;
    private const float FaceX = 480f;
    private const float FaceY = 270f;
    private const float ResultZoom = 1.12f;
    // 吹き出しの幅 360px の右端（尾）を顔（FaceX）の左に保つ。左端 24 では寄りの絵の取締役の顔の左端に掛かった（Terra の検収 A-05）
    private const float SpeechLeft = 8f;
    private const float SpeechTop = 245f;
    private const float SpeechWrap = HqProposalView.DismissalSpeechTextWidth;

    private readonly VisualElement _host;
    private readonly IReadOnlyDictionary<string, Rect> _seats;
    private readonly IReadOnlyList<DismissalVoteScript.Beat> _beats;
    private readonly Action<Action> _onDark;
    private readonly Staging _staging;
    private readonly Button _skip;
    private readonly VisualElement _layer;
    private readonly VisualElement _stage;
    private readonly VisualElement _picture;
    private readonly VisualElement _curtain;
    private readonly Label _nameTag;
    private readonly VisualElement _speech;
    private int _beat = -1;
    private ScenePace _typer;
    private bool _speaking;
    // 最後の暗転かスキップに入った。以後は予約済みの動きが来ても話を進めない
    private bool _ended;
    private string _framed;
    private float _zoom = 1f;
    private Vector2 _offset = Vector2.zero;

    public static string LayerName => "boardVoteMovie";

    // onDark は最後の暗転が済んだときに呼ばれ、渡された Action を呼ぶと暗転が晴れて演出が消える（可決で画面が替わるときは呼ばなくてよい）
    public DismissalVoteMovie(VisualElement host, Texture picture, IReadOnlyDictionary<string, Rect> seats, IReadOnlyList<DismissalVoteScript.Beat> beats, Action<Action> onDark, Staging? staging = null, IEnumerable<VisualElement> cardTags = null)
    {
        _staging = staging ?? Staging.Vote;
        _host = host;
        _seats = seats;
        _beats = beats;
        _onDark = onDark;
        _layer = Fill(new VisualElement());
        _layer.name = LayerName;
        // 取締役会の根には共通の部品の見た目（Parts.uss）が付かず、スキップが本社の場面と違う四角に見えた（Terra の検収 A-06）。層に付けて揃える
        var parts = Resources.Load<StyleSheet>("Common/Parts");
        if (parts != null) _layer.styleSheets.Add(parts);
        _layer.pickingMode = PickingMode.Position;
        _layer.RegisterCallback<PointerUpEvent>(_ => Next());
        _stage = Fill(new VisualElement());
        _stage.style.overflow = Overflow.Hidden;
        _stage.style.display = DisplayStyle.None;
        _stage.pickingMode = PickingMode.Ignore;
        _picture = Fill(new VisualElement());
        _picture.pickingMode = PickingMode.Ignore;
        _picture.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(picture as RenderTexture));
        _picture.style.transformOrigin = new TransformOrigin(0f, 0f);
        _stage.Add(_picture);
        // 3D の札の地には字が無い（名前は遊ぶたびに変わるので絵に焼かない）。寄ると空の札が大きく写るので、取締役会の画面と同じ名札を絵の子に置いて一緒に拡大する
        if (cardTags != null) foreach (var tag in cardTags) { tag.pickingMode = PickingMode.Ignore; _picture.Add(tag); }
        _nameTag = new Label();
        _nameTag.AddToClassList("hq3d-name-tag");
        _nameTag.pickingMode = PickingMode.Ignore;
        _speech = new VisualElement();
        _speech.AddToClassList("hq3d-speech");
        _speech.pickingMode = PickingMode.Ignore;
        _nameTag.style.left = SpeechLeft;
        _nameTag.style.top = SpeechTop - 26f;
        _speech.style.left = SpeechLeft;
        _speech.style.top = SpeechTop;
        ShowSpeech(false);
        _curtain = Fill(new VisualElement());
        _curtain.AddToClassList("parts-curtain");
        _curtain.style.opacity = 0f;
        _curtain.pickingMode = PickingMode.Ignore;
        _layer.Add(_stage);
        _layer.Add(_nameTag);
        _layer.Add(_speech);
        _layer.Add(_curtain);
        _skip = Parts.MakeButton(L.T("スキップ"), Skip);
        _skip.style.position = Position.Absolute;
        _skip.style.left = 852f;
        _skip.style.top = 12f;
        _skip.style.width = 92f;
        _skip.style.height = 36f;
        _skip.style.display = DisplayStyle.None;
        _layer.Add(_skip);
    }

    public VisualElement Layer => _layer;

    // 1. 0.5 秒で暗くなり、黒いまま 1 秒（その間に紙を隠して部屋だけにする）、0.5 秒で晴れる → 2. 議長へ 0.5 秒で寄る → 0.1 秒後に 1 枚目
    public void Play()
    {
        _host.Add(_layer);
        if (_staging.Music != null) Sfx.EnterSceneMusic(_staging.Music);
        Tween(FadeIn, t => _curtain.style.opacity = t, () =>
        {
            _stage.style.display = DisplayStyle.Flex;
            After(_staging.BlackHold, () => Tween(FadeOut, t => _curtain.style.opacity = 1f - t, () => Advance()));
        });
    }

    // 押し: 出ている途中は最後まで出す・出終わっていれば次の台詞へ
    private void Next()
    {
        if (_ended || !_speaking) return;
        if (_typer != null && _typer.FinishIfTyping()) return;
        Sfx.Play(Sfx.Cue.Click);
        Advance();
    }

    // 次の台詞へ。話し手が替わるときは吹き出しを消して 0.5 秒で寄り直し、0.1 秒後に話す。最後の台詞の後は 2 秒で暗くなって onDark
    private void Advance()
    {
        if (_ended) return;
        _speaking = false;
        ShowSpeech(false);
        _beat++;
        if (_beat >= _beats.Count)
        {
            _ended = true;
            _skip.style.display = DisplayStyle.None;
            Tween(_staging.EndFade, t => _curtain.style.opacity = t, () => _onDark(Dismiss));
            return;
        }
        var beat = _beats[_beat];
        var zoomIn = beat.Kind == DismissalVoteScript.BeatKind.Result && _beats[_beat - 1].Kind != DismissalVoteScript.BeatKind.Result;
        if (beat.Portrait == _framed && !zoomIn)
        {
            Speak(beat);
            return;
        }
        _framed = beat.Portrait;
        var (zoom, offset) = Framing(beat.Portrait, zoomIn ? ResultZoom : 1f);
        var fromZoom = _zoom;
        var fromOffset = _offset;
        Tween(CameraMove, t => Apply(Mathf.Lerp(fromZoom, zoom, t), Vector2.Lerp(fromOffset, offset, t)), () => After(SpeakDelay, () => Speak(beat)));
    }

    private void Speak(DismissalVoteScript.Beat beat)
    {
        if (_ended) return;
        if (_staging.Skippable) _skip.style.display = DisplayStyle.Flex;
        _nameTag.text = beat.Tag;
        _speech.Clear();
        var body = new VisualElement();
        body.AddToClassList("hq3d-speech-body");
        body.pickingMode = PickingMode.Ignore;
        var labels = new List<Label>();
        foreach (var sentence in HqProposalView.Sentences(beat.Text))
        foreach (var line in HqProposalView.WrapLinesFor(sentence, SpeechWrap, HqProposalView.DismissalSpeechFontPx))
        {
            var label = new Label(line);
            label.AddToClassList("hq3d-speech-text");
            label.pickingMode = PickingMode.Ignore;
            body.Add(label);
            labels.Add(label);
        }
        _speech.Add(body);
        var mark = ScenePace.MakeMark(_beat == _beats.Count - 1);
        _speech.Add(mark);
        var tail = new VisualElement();
        tail.AddToClassList("hq3d-speech-tail");
        tail.pickingMode = PickingMode.Ignore;
        _speech.Add(tail);
        ShowSpeech(true);
        _speaking = true;
        _typer?.Stop();
        _typer = ScenePace.Begin(_layer, labels, mark);
        // 結果の言い渡しで木槌
        if (beat.Kind == DismissalVoteScript.BeatKind.Result && _beats[_beat - 1].Kind != DismissalVoteScript.BeatKind.Result) Sfx.Play(Sfx.Cue.Gavel);
    }

    // 右上の「スキップ」。残りの台詞を飛ばし、0.3 秒で暗くして終える（最後の台詞の後と同じ onDark に入る）
    private void Skip()
    {
        _typer?.Stop();
        if (_ended) return;
        _ended = true;
        _speaking = false;
        _skip.style.display = DisplayStyle.None;
        ShowSpeech(false);
        Tween(SkipFade, t => _curtain.style.opacity = t, () => _onDark(Dismiss));
    }

    private void Dismiss()
    {
        Tween(FadeOut, t => _curtain.style.opacity = 1f - t, () => { _layer.RemoveFromHierarchy(); if (_staging.Music != null) Sfx.ExitSceneMusic(_staging.Music); });
    }

    // 席の当たり（人の板の天板より上・960×540）から、人の幅を FramedWidth に揃える拡大率と、顔を (FaceX, FaceY) に置く移動。絵の外が見えないように移動を絵の内に収める
    private (float Zoom, Vector2 Offset) Framing(string portrait, float extra)
    {
        if (!_seats.TryGetValue(portrait, out var seat) || seat.width <= 0f) return (1f, Vector2.zero);
        var zoom = Mathf.Clamp(FramedWidth / seat.width, 1f, MaxZoom) * extra;
        var face = new Vector2(seat.center.x, seat.y + seat.width * 0.45f);
        var offset = new Vector2(FaceX - face.x * zoom, FaceY - face.y * zoom);
        offset.x = Mathf.Clamp(offset.x, 960f - 960f * zoom, 0f);
        offset.y = Mathf.Clamp(offset.y, 540f - 540f * zoom, 0f);
        return (zoom, offset);
    }

    private void Apply(float zoom, Vector2 offset)
    {
        _zoom = zoom;
        _offset = offset;
        _picture.style.scale = new Scale(new Vector3(zoom, zoom, 1f));
        _picture.style.translate = new Translate(offset.x, offset.y);
    }

    private void ShowSpeech(bool shown)
    {
        var display = shown ? DisplayStyle.Flex : DisplayStyle.None;
        _nameTag.style.display = display;
        _speech.style.display = display;
    }

    private void Tween(float seconds, Action<float> step, Action done)
    {
        var start = Time.realtimeSinceStartup;
        IVisualElementScheduledItem item = null;
        item = _layer.schedule.Execute(() =>
        {
            var t = Mathf.Clamp01((Time.realtimeSinceStartup - start) / seconds);
            step(Mathf.SmoothStep(0f, 1f, t));
            if (t < 1f) return;
            item.Pause();
            done?.Invoke();
        }).Every(16);
    }

    private void After(float seconds, Action done) => _layer.schedule.Execute(done).StartingIn(Mathf.RoundToInt(seconds * 1000f));

    private static VisualElement Fill(VisualElement element)
    {
        element.style.position = Position.Absolute;
        element.style.left = 0f;
        element.style.top = 0f;
        element.style.width = 960f;
        element.style.height = 540f;
        return element;
    }
}
