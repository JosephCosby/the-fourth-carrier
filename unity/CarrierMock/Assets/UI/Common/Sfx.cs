using UnityEngine;
using UnityEngine.UIElements;

// 効果音・環境音・BGM。物音は freesound の CC0 の録音（Resources/Foley/<cue>/ と Ambient/・出どころは docs/ui/audio-credits.md）、
// 操作音は freesound の CC0（Resources/Sfx・出どころは docs/ui/audio-credits.md）、BGM は bart「Contemplation」（CC-BY 3.0・クレジットは TitleView.Credits）。
// 1 つの cue に複数の録音があれば毎回ランダムに選ぶ（直前と同じ物は避ける）。Foley に無い cue は Sfx/<名> の 1 本を鳴らす。
// 押せる物（Button）を押した音は根に 1 か所で掛ける（× は閉じる音・押せない釦は無効の音）。ほかは鳴らす所から Play を呼ぶ。音量と消音は設定（MenuView）が書く
public static class Sfx
{
    public enum Cue { Click, Stamp, Paper, Chime, Place, Door, Knock, Pen, Open, Close, Deny, Period, Gavel, Achieve, Stack, Tick }

    public enum Ambient { Office }

    // × と幕で閉じる音は紙を置く短い音（Foley/place・小さめ）。ユーザーが × の音に選んだ「ペチッ」で、合成音は使わない（20261117-08de1504・58597ec2）。
    // 紙をめくる画面（稟議・回覧・取締役会の資料）の × だけ紙の束を置く音（stack・2 本をランダム。最終確認 20261117-08de1504 の k22・20261118-25889b09）
    private static readonly string[] Names = { "click", "stamp", "paper", "chime", "place", "door", "knock", "pen", "open", "place", "deny", "period", "gavel", "achieve", "stack", "tick" };
    // cue ごとの音量の係数（頻繁な物は小さく・判子は重さの中心）
    private static readonly float[] Gains = { 0.6f, 1f, 0.7f, 0.9f, 0.45f, 0.7f, 0.8f, 0.8f, 0.6f, 0.45f, 0.7f, 0.8f, 0.9f, 0.9f, 0.45f, 1f };
    // 効果音を重ねない。鳴っている間に来た音は、重い（数の大きい）物だけが前の音を止めて鳴る。押した音 0・紙と書く音 1・場面の音 2
    private static readonly int[] Ranks = { 0, 2, 1, 2, 1, 2, 2, 1, 0, 0, 0, 2, 2, 2, 1, 0 };
    // 重ねないとみなす間（秒）。録音の尾は長いので、頭のこの間だけを守る
    private const float Exclusive = 0.25f;
    private static readonly string[] AmbientNames = { "office" };
    private static readonly float[] AmbientGains = { 0.4f };

    // 0〜100（設定の音量の既定 70 と同じ）
    public static int Volume = 70;
    public static bool Muted;
    // BGM だけの入切（設定の「BGM」）。効果音・環境音は残す
    public static bool MusicOn = true;
    // 効果音だけの入切（タイトルの設定の「SE」・20261202-5c23c528 の B31）。BGM・環境音は残す
    public static bool SeOn = true;

    private static AudioSource _source;
    private static AudioSource _menuMusic;
    private static AudioSource _playMusic;
    private static AudioSource _ambient;
    private static AudioClip[][] _clips;
    private static int[] _last;
    private static float _lastSceneSound = -1f;
    private static float _busyUntil = -1f;
    private static int _busyRank = -1;
    private static readonly bool[] _ambientOn = new bool[1];
    private static readonly AudioClip[] _ambientClips = new AudioClip[1];

    // BGM は効果音より下げる（効果音の手応えを消さない）
    // 既定で小さめに流す（音楽は消さずに下げる・設定の BGM で切れる）
    private const float MusicShare = 0.25f;
    // タイトルの曲はゲームの中より大きく流す（小さいと、次に鳴る効果音に驚く）
    private const float MenuMusicShare = 0.5f;
    // ゲームの中の曲の割合。場面の曲は EnterSceneMusic で替えられ、ゲームの曲へ戻るときに MusicShare へ戻す
    private static float _playShare = MusicShare;

    // タイトル（作品の一覧を含む）とゲームの中で曲を分ける（Godot 版 AudioService と同じ）。タイトル → ゲームは、タイトル曲を
    // 3 秒かけて下げ、8 割まで下がった所でゲーム曲を 0.5 秒で上げる（抜けは徐々に・入りは急に）。ゲーム → タイトルは即座に替える
    private const float MenuFadeOutSeconds = 3f;
    private const float PlayFadeInSeconds = 0.5f;
    private const float FadeInTriggerFraction = 0.8f;
    private static float _menuMix = 1f;
    private static float _playMix;
    private static float _fadeElapsed = -1f;
    private static bool _inGame;

    // タイトルの曲を流す（起動・タイトルへ戻る）。WebGL はブラウザの決まりで、最初に押すまで鳴らない
    public static void EnterMenuMusic()
    {
        if (!Application.isPlaying) return;
        Source();
        _inGame = false;
        _fadeElapsed = -1f;
        _playMusic.Stop();
        _menuMix = 1f;
        _playMix = 0f;
        _menuMusic.clip ??= Resources.Load<AudioClip>("Bgm/contemplation-menu");
        ApplyMusicVolume();
        if (_menuMusic.clip != null && !_menuMusic.isPlaying) _menuMusic.Play();
    }

    // ゲームの曲へ移る（序章・続きから）。もうゲームの曲なら何もしない
    public static void EnterPlayMusic()
    {
        if (!Application.isPlaying || _inGame) return;
        Source();
        _inGame = true;
        _playShare = MusicShare;
        // 場面の曲（EnterSceneMusic）の後の新しいゲームでも、ゲームの曲へ戻す
        var main = Resources.Load<AudioClip>("Bgm/contemplation");
        if (_playMusic.clip != main)
        {
            _playMusic.Stop();
            _playMusic.clip = main;
        }
        // タイトルの曲が鳴っていなければ（WebGL でまだ押していない・BGM 切）、下げる物が無いのですぐ上げる
        _fadeElapsed = _menuMusic.isPlaying ? 0f : MenuFadeOutSeconds * FadeInTriggerFraction;
        if (!_menuMusic.isPlaying) _menuMix = 0f;
        ApplyMusicVolume();
    }

    // 場面の曲（解任の採決 vote・敗北 gameover・クリア clear・上場の式典 ipo）へすぐ替える。Resources/Bgm に曲が無ければ今の曲のまま。
    public static void EnterSceneMusic(string name, float share = MusicShare)
    {
        if (!Application.isPlaying) return;
        var clip = Resources.Load<AudioClip>("Bgm/" + name);
        if (clip == null) return;
        Source();
        _inGame = true;
        _fadeElapsed = -1f;
        _menuMusic.Stop();
        _menuMix = 0f;
        _playMix = 1f;
        _playShare = share;
        ApplyMusicVolume();
        if (_playMusic.clip == clip && _playMusic.isPlaying) return;
        _playMusic.Stop();
        _playMusic.clip = clip;
        ApplyMusicVolume();
        _playMusic.Play();
    }

    // 場面の曲 name がまだ鳴っていればゲームの曲へ戻す（採決が否決でゲームが続くとき。後の画面が別の場面の曲へ替えていれば何もしない）
    public static void ExitSceneMusic(string name)
    {
        if (!Application.isPlaying || _playMusic == null || _playMusic.clip == null || _playMusic.clip.name != name) return;
        _playMusic.Stop();
        _playMusic.clip = Resources.Load<AudioClip>("Bgm/contemplation");
        _playShare = MusicShare;
        ApplyMusicVolume();
        if (_playMusic.clip != null) _playMusic.Play();
    }

    // 毎フレーム（SfxTicker）。フェードの途中だけ音量を動かす
    internal static void Tick(float delta)
    {
        if (_fadeElapsed < 0f || _menuMusic == null) return;
        _fadeElapsed += delta;
        var outProgress = Mathf.Clamp01(_fadeElapsed / MenuFadeOutSeconds);
        _menuMix = Mathf.Min(_menuMix, 1f - outProgress);
        var triggerAt = MenuFadeOutSeconds * FadeInTriggerFraction;
        var inProgress = 0f;
        if (_fadeElapsed >= triggerAt)
        {
            if (!_playMusic.isPlaying && _playMusic.clip != null) _playMusic.Play();
            inProgress = Mathf.Clamp01((_fadeElapsed - triggerAt) / PlayFadeInSeconds);
            _playMix = inProgress;
        }
        if (outProgress >= 1f && inProgress >= 1f)
        {
            _menuMusic.Stop();
            _menuMix = 0f;
            _fadeElapsed = -1f;
        }
        ApplyMusicVolume();
    }

    // 設定の音量・消音を BGM と環境音にも当てる
    public static void ApplyMusicVolume()
    {
        var music = Muted || !MusicOn ? 0f : Volume / 100f;
        if (_menuMusic != null) _menuMusic.volume = music * MenuMusicShare * _menuMix;
        if (_playMusic != null) _playMusic.volume = music * _playShare * _playMix;
        RefreshAmbient();
    }

    public static void Play(Cue cue) => PlayClip(cue);

    // スライダーの 1 刻みの音（Kenney Interface Sounds の tick_001・CC0）。速く動かしても刻みごとに鳴らすので、重ねない仕組み（_busyUntil）を通さない（タスク 20261118-11f110f2）
    public static void PlayTick()
    {
        if (Muted || !SeOn || Volume <= 0 || !Application.isPlaying) return;
        var source = Source();
        var clip = Pick(Cue.Tick);
        if (source == null || clip == null) return;
        source.PlayOneShot(clip, Volume / 100f * Gains[(int)Cue.Tick]);
    }

    // 窓を開く音。同じ瞬間に紙・扉など場面の音が鳴っていれば重ねない（Scrim が 1 拍遅らせて呼ぶ）
    public static void PlayOpen()
    {
        if (Time.unscaledTime - _lastSceneSound > 0.2f) Play(Cue.Open);
    }

    // 実行中に作った音（上場の鐘・IpoBellSound）を重ねて鳴らす。ほかの効果音の順位（_busyUntil）は通さない（余韻が重なるのが鐘の音）
    public static void PlayMade(AudioClip clip, float gain)
    {
        if (Muted || !SeOn || Volume <= 0 || !Application.isPlaying || clip == null) return;
        Source()?.PlayOneShot(clip, Volume / 100f * gain);
    }

    // 鳴らした録音の長さ（秒）。続けて別の音を鳴らす間合いに使う。鳴らなければ 0
    public static float PlayClip(Cue cue)
    {
        if (Muted || !SeOn || Volume <= 0 || !Application.isPlaying) return 0f;
        var source = Source();
        var rank = Ranks[(int)cue];
        var now = Time.unscaledTime;
        if (now < _busyUntil)
        {
            if (rank <= _busyRank) return 0f;
            source.Stop();
        }
        var clip = Pick(cue);
        if (source == null || clip == null) return 0f;
        if (cue != Cue.Click && cue != Cue.Close && cue != Cue.Deny) _lastSceneSound = now;
        _busyUntil = now + Mathf.Min(clip.length, Exclusive);
        _busyRank = rank;
        source.PlayOneShot(clip, Volume / 100f * Gains[(int)cue]);
        return clip.length;
    }

    // first が鳴り終わってから second を鳴らす（ノックのあとに扉など）。時計は host の UI の予定に掛ける
    public static void PlayThen(VisualElement host, Cue first, Cue second, float gapSeconds = 0.15f)
    {
        var length = PlayClip(first);
        if (length <= 0f) return;
        host.schedule.Execute(() => Play(second)).StartingIn((long)((length + gapSeconds) * 1000f));
    }

    public static void SetAmbient(Ambient ambient, bool on)
    {
        if (_ambientOn[(int)ambient] == on) return;
        _ambientOn[(int)ambient] = on;
        RefreshAmbient();
    }

    // 押した音を鳴らさないボタン（押した後に場面の音が続く物。1 つの押しに音は 1 つ）
    public const string SilentClass = "sfx--silent";
    // 閉じる × の音（PaperClose.Track が付ける）と、紙をめくる画面の × の音（PaperClose.MarkSheet）
    public const string CloseClass = "sfx-close";
    public const string SheetCloseClass = "sfx-close--sheet";

    // ボタンの性質ごとの押した音（クラス → 音・音の相談の Artifact CYUnxUx7YBwoxEtwKvLr4D の答え）。表に無いボタンは汎用の click
    private static readonly (string Class, Cue? Cue)[] ButtonCues =
    {
        (SilentClass, null),
        (SheetCloseClass, Cue.Stack),
        (CloseClass, Cue.Close),
        // 上の帯・第 2 帯のタブ（場所を替える）
        ("ah__main", Cue.Open),
        ("ah__sub", Cue.Open),
        // 紙の頁送り（紙をめくる音・ランダム）
        ("hq__desk-pager", Cue.Paper),
        // 紙を開く（開いた紙が紙の音を鳴らす）・取締役会の主ボタン（採決・記録・次の期の音が続く）
        ("hq__proposal-cover-open", null),
        ("board__footer-primary", null),
        // 先へ進む主ボタン
        ("hq__footer-main", Cue.Open),
        ("newspaper__primary-action", Cue.Open),
        ("meeting-confirm", Cue.Open),
        ("hq__table-primary", Cue.Open),
        ("parts-button--primary", Cue.Open),
        ("title__btn--main", Cue.Open),
        ("founding__btn--main", Cue.Open),
        ("founding__btn--emblem-confirm", Cue.Open),
        ("opening__next", Cue.Open),
        ("menu__button--primary", Cue.Open),
    };

    // 押した音は離したときだけ鳴らす（押したボタンの上で離したとき・1 つの押しに音は 1 つ・タスク 20261118-11f110f2）。無効のボタンはエラー音。
    // ボタン（Clickable）は押した時に指を捕まえるので、離した出来事は根に届かない（根で離しを受けていた間、ほとんどのボタンが鳴らなかった・20261121）。
    // 押した時に根で受けて、そのボタンの clicked（同じボタンの上で離したときだけ来る）に鳴らす処理を 1 度だけ足す。
    // ボタン自身の処理が先に走り、同じ押しで重い音（紙・判子など・順位が上）を鳴らしていれば、押した音は順位で鳴らない（1 つの押しに音は 1 つ）
    private const string HookedClass = "sfx-hooked";
    private static VisualElement _pressed;

    public static void Attach(VisualElement root)
    {
        root.RegisterCallback<PointerDownEvent>(e =>
        {
            _pressed = ButtonOf(e.target as VisualElement);
            if (_pressed is Button button && button.enabledInHierarchy && !button.ClassListContains(HookedClass))
            {
                button.AddToClassList(HookedClass);
                button.clicked += () => { if (CueOfButton(button) is Cue cue) Play(cue); };
            }
        }, TrickleDown.TrickleDown);
        // 無効のボタンは指を捕まえないので、離しは根に届く
        root.RegisterCallback<PointerUpEvent>(e =>
        {
            var button = ButtonOf(e.target as VisualElement);
            var pressed = _pressed;
            _pressed = null;
            if (button != null && button == pressed && !button.enabledInHierarchy) Play(Cue.Deny);
        }, TrickleDown.TrickleDown);
    }

    private static VisualElement ButtonOf(VisualElement element)
    {
        for (; element != null; element = element.parent)
            if (element is Button) return element;
        return null;
    }

    private static Cue? CueOfButton(VisualElement button)
    {
        foreach (var (name, cue) in ButtonCues)
            if (button.ClassListContains(name)) return cue;
        return Cue.Click;
    }

    private static void RefreshAmbient()
    {
        if (!Application.isPlaying) return;
        var want = -1;
        for (var i = _ambientOn.Length - 1; i >= 0; i--)
            if (_ambientOn[i]) { want = i; break; }
        if (want < 0 || Muted || Volume <= 0)
        {
            if (_ambient != null && _ambient.isPlaying) _ambient.Stop();
            return;
        }
        Source();
        _ambientClips[want] ??= Resources.Load<AudioClip>("Ambient/" + AmbientNames[want]);
        var clip = _ambientClips[want];
        if (clip == null) return;
        _ambient.volume = Volume / 100f * AmbientGains[want];
        if (_ambient.clip == clip && _ambient.isPlaying) return;
        _ambient.clip = clip;
        _ambient.Play();
    }

    private static AudioClip Pick(Cue cue)
    {
        _clips ??= new AudioClip[Names.Length][];
        _last ??= new int[Names.Length];
        var index = (int)cue;
        if (_clips[index] == null)
        {
            var set = Resources.LoadAll<AudioClip>("Foley/" + Names[index]);
            if (set.Length == 0)
            {
                var single = Resources.Load<AudioClip>("Sfx/" + Names[index]);
                set = single != null ? new[] { single } : new AudioClip[0];
            }
            _clips[index] = set;
            _last[index] = -1;
        }
        var clips = _clips[index];
        if (clips.Length == 0) return null;
        var pick = Random.Range(0, clips.Length);
        if (clips.Length > 1 && pick == _last[index]) pick = (pick + 1 + Random.Range(0, clips.Length - 1)) % clips.Length;
        _last[index] = pick;
        return clips[pick];
    }

    private static AudioSource Source()
    {
        if (_source != null) return _source;
        var host = new GameObject("Sfx");
        Object.DontDestroyOnLoad(host);
        if (Object.FindAnyObjectByType<AudioListener>() == null) host.AddComponent<AudioListener>();
        host.AddComponent<SfxTicker>();
        _source = host.AddComponent<AudioSource>();
        _source.playOnAwake = false;
        _source.spatialBlend = 0f;
        _menuMusic = Music(host);
        _playMusic = Music(host);
        _ambient = host.AddComponent<AudioSource>();
        _ambient.playOnAwake = false;
        _ambient.loop = true;
        _ambient.spatialBlend = 0f;
        return _source;
    }

    private static AudioSource Music(GameObject host)
    {
        var music = host.AddComponent<AudioSource>();
        music.playOnAwake = false;
        music.loop = true;
        music.spatialBlend = 0f;
        return music;
    }
}
