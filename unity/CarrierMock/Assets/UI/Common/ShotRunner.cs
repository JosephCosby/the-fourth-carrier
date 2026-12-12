using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.UIElements;

// Editor の撮影（Assets/Editor/UiShot.cs）。操作の決まりは shot-webgl.mjs・play-webgl.mjs の seq と揃える（撮り比べのため）。
// 座標は 960×540 のパネル座標。
public sealed class ShotRunner : MonoBehaviour
{
    private const int Width = 1920;
    private const int Height = 1080;
    // 開始（Start）からの秒。起動からの実時間で数えると、Editor の読み込み・コンパイルの分だけ縮む。
    // Editor の撮影は UiShot の余裕（90 秒）の内に収まる 240 秒
    private static float DefaultLimitSeconds => 240f;
    private const int StartWaitMs = 2500;
    private const int MoveToPressMs = 150;
    private const int PressHoldMs = 120;
    private const int AfterReleaseMs = 900;
    private const int KeyHoldMs = 80;
    private const int AfterKeyMs = 600;
    // play-webgl.mjs の KEYS と同じ名前。Escape の Text は無し（Unity の Event.character と揃えない）
    private static readonly Dictionary<string, (KeyCode Code, char Text)> NamedKeys = new Dictionary<string, (KeyCode, char)>
    {
        ["Enter"] = (KeyCode.Return, '\r'),
        ["Escape"] = (KeyCode.Escape, '\0'),
        ["Space"] = (KeyCode.Space, ' '),
        ["Tab"] = (KeyCode.Tab, '\t'),
        ["Backspace"] = (KeyCode.Backspace, '\b'),
        ["Delete"] = (KeyCode.Delete, '\u007f'),
        ["ArrowLeft"] = (KeyCode.LeftArrow, '\0'),
        ["ArrowUp"] = (KeyCode.UpArrow, '\0'),
        ["ArrowRight"] = (KeyCode.RightArrow, '\0'),
        ["ArrowDown"] = (KeyCode.DownArrow, '\0'),
        ["Home"] = (KeyCode.Home, '\0'),
        ["End"] = (KeyCode.End, '\0'),
        ["PageUp"] = (KeyCode.PageUp, '\0'),
        ["PageDown"] = (KeyCode.PageDown, '\0'),
    };

    private readonly StringBuilder _console = new StringBuilder();
    private string _output;
    private bool _isFolder;
    private int _shotNumber;
    private float _limitSeconds;
    private float _startedAt;
    private bool _finished;
    // r:<名前> から r. までを実時間のコマで撮る（予告動画・20261209-803d0a27）。コマは <out>/<名前>/NNNNN.jpg、各コマの表示の長さは frames.txt（ffmpeg の concat）
    private const float RecordInterval = 1f / 30f;
    private bool _recording;
    private string _recordDir;
    private Coroutine _recorder;
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _recordErrors = new System.Collections.Concurrent.ConcurrentQueue<string>();
    private readonly List<float> _recordTimes = new List<float>();
    private int _recordPending;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void StartWhenRequested()
    {
        if (!LaunchOptions.Shot) return;

        // 6 本を並べて撮るとき、フレームが上限無しだと CPU を取り合い、待ち時間が Web 版からずれる
        Application.targetFrameRate = 60;
        // 窓を出す撮り方に替えたとき、前に出ていない窓が止まらないように
        Application.runInBackground = true;
        var host = new GameObject("ShotRunner");
        DontDestroyOnLoad(host);
        host.AddComponent<ShotRunner>();
    }

    private void Awake()
    {
        Application.logMessageReceived += OnLog;
    }

    private void Start()
    {
        _startedAt = Time.realtimeSinceStartup;
        _limitSeconds = ParseLimit(LaunchOptions.CommandLineValue("-shotLimit"));
        var clicks = LaunchOptions.CommandLineValue("-shotClicks") ?? string.Empty;
        var scale = ParseScale(LaunchOptions.CommandLineValue("-shotWaitScale"));
        _output = LaunchOptions.CommandLineValue("-shotOut");
        if (string.IsNullOrEmpty(_output))
        {
            Debug.LogError("shot: -shotOut が無い");
            Finish();
            return;
        }

        _isFolder = !_output.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        Debug.Log("shot: 開始 起動から " + _startedAt.ToString("F1", CultureInfo.InvariantCulture) + " 秒・打ち切り " + _limitSeconds.ToString("F0", CultureInfo.InvariantCulture) + " 秒（開始から）");
        Debug.Log("shot: 台本 " + clicks);

        StartCoroutine(Limit());
        StartCoroutine(Run(clicks, scale));
    }

    private IEnumerator Run(string clicks, float scale)
    {
        while (Documents().Length == 0) yield return null;

        var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
        Attach(target);
        yield return Pause(StartWaitMs, scale);

        foreach (var token in clicks.Split(';'))
        {
            if (_finished) yield break;
            if (token.Length == 0 || token == "p") continue;

            if (token[0] == 'w')
            {
                yield return Pause(int.Parse(token.Substring(1), CultureInfo.InvariantCulture), scale);
            }
            else if (token[0] == 'm')
            {
                Post(ParsePoint(token.Substring(1)), EventType.MouseMove);
            }
            else if (token.StartsWith("f:", StringComparison.Ordinal))
            {
                var point = ParsePoint(token.Substring(2));
                Post(point, EventType.MouseMove);
                Post(point, EventType.MouseDown);
                Post(point, EventType.MouseUp);
            }
            else if (token.StartsWith("h:", StringComparison.Ordinal))
            {
                var parts = token.Substring(2).Split(':');
                PostWheel(ParsePoint(parts[0]), float.Parse(parts[1], CultureInfo.InvariantCulture));
                yield return Pause(AfterKeyMs, scale);
            }
            else if (token.StartsWith("k:", StringComparison.Ordinal))
            {
                var name = token.Substring(2);
                if (!TryKey(name, out var code, out var text))
                {
                    Debug.LogError("shot: ERROR 知らないキー " + name);
                    Finish();
                    yield break;
                }

                Debug.Log("shot: キー " + name);
                SendKey(code, text, true);
                yield return Pause(KeyHoldMs, scale);
                SendKey(code, text, false);
                yield return Pause(AfterKeyMs, scale);
            }
            else if (token.StartsWith("s:", StringComparison.Ordinal))
            {
                if (!_isFolder)
                {
                    Debug.LogError("shot: ERROR s: は -shotOut がフォルダのときだけ使える");
                    Finish();
                    yield break;
                }

                yield return Settle();
                Attach(target);
                Capture(target, NextShotPath(SafeLabel(token.Substring(2))));
            }
            else if (token.StartsWith("r:", StringComparison.Ordinal))
            {
                if (!_isFolder || _recording)
                {
                    Debug.LogError("shot: ERROR r: は -shotOut がフォルダで、撮っていないときだけ使える");
                    Finish();
                    yield break;
                }

                _recordDir = Path.Combine(_output, SafeLabel(token.Substring(2)));
                Directory.CreateDirectory(_recordDir);
                _recordTimes.Clear();
                _recording = true;
                _recorder = StartCoroutine(Record(target));
            }
            else if (token == "r.")
            {
                if (!_recording)
                {
                    Debug.LogError("shot: ERROR r. の前に r: が無い");
                    Finish();
                    yield break;
                }

                yield return StopRecording();
            }
            else if (token == "d:")
            {
                // 見えている字を全部書き出す（多言語の撮影で訳し残しの日本語を拾う・20261201-d623f9db）
                yield return Settle();
                foreach (var document in Documents())
                    document.rootVisualElement.Query<TextElement>().ForEach(t =>
                    {
                        if (t.resolvedStyle.display != DisplayStyle.None && t.resolvedStyle.visibility == Visibility.Visible && !string.IsNullOrEmpty(t.text))
                        {
                            Debug.Log("shot: 字 " + t.text.Replace("\n", "⏎"));
                            var over = Overflow(t);
                            if (over != null && IsShown(t, document.rootVisualElement)) Debug.Log("shot: 溢 " + over + " " + t.text.Replace("\n", "⏎"));
                        }
                    });
            }
            else if (token.StartsWith("t:", StringComparison.Ordinal))
            {
                var text = token.Substring(2);
                var matches = FindText(text);
                // 待ち画面（LoadingCurtain）の間は字がまだ無いので、0 件の間は最大 15 秒待つ
                for (var waited = 0; matches.Count == 0 && waited < 15000; waited += 100)
                {
                    yield return Pause(100, scale);
                    matches = FindText(text);
                }
                if (matches.Count != 1)
                {
                    // 撮ってから止める（エラーの出力で再生が止まる設定だと、後の撮影が抜けるため）
                    yield return Settle();
                    Attach(target);
                    Capture(target, _isFolder ? NextShotPath("FAIL-" + SafeFileText(text)) : _output);
                    Debug.LogError("shot: ERROR t:" + text + " 一致 " + matches.Count + " 件" + Describe(matches) + (matches.Count == 0 ? "・字を含む物: " + string.Join(" / ", ShownContaining(text)) : string.Empty));
                    Finish();
                    yield break;
                }

                yield return Click(matches[0].worldBound.center, scale);
            }
            else
            {
                yield return Click(ParsePoint(token), scale);
            }
        }

        if (_recording) yield return StopRecording();
        if (!_isFolder)
        {
            yield return Settle();
            Attach(target);
            Capture(target, _output);
        }

        Finish();
    }

    // 撮っている間は 1 フレームを遊びの時間 1/30 秒に固定し（Time.captureDeltaTime）、毎フレームの描き先を読んで別の糸で JPG に書く。
    // 実時間で撮るとバッチの Editor は 1 秒 4〜6 コマしか出ず動きが飛んだ。台本の待ちも撮っている間は遊びの時間で数える（Pause）。
    // 正しい速さで写るのは遊びの時間か MotionClock で動く演出だけ。UI の予定表（schedule の StartingIn・Every）と USS の遷移は実時間で進むので、動画の上で約 5 分の 1 に縮む
    private IEnumerator Record(RenderTexture target)
    {
        Recording = true;
        Time.captureDeltaTime = RecordInterval;
        MotionClock.SetFixed(true);
        var uiClock = UiClockToGameTime(true);
        var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
        var started = Time.realtimeSinceStartup;
        try
        {
        while (true)
        {
            // 軽い画面（本社の机など）は実時間の 1/30 秒より速くコマを撮り、実時間で進む UI の動き（判子の落ちる動き・予定表）が
            // 3〜4 コマに 1 回しか進まず段々に見えた（予告動画で人が「本社の動作が重い」と指摘・803d0a27 k13）。
            // 実時間が遊びの時間（コマ数×1/30 秒）に追いつくまで待つ。重い画面は待たないので今までどおり
            var wait = started + _recordTimes.Count * RecordInterval - Time.realtimeSinceStartup;
            if (wait > 0f) System.Threading.Thread.Sleep((int)(wait * 1000f));
            yield return null;
            if (!_recording) break;
            Attach(target);
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            RenderTexture.active = previous;
            var pixels = image.GetRawTextureData<byte>().ToArray();
            var path = Path.Combine(_recordDir, _recordTimes.Count.ToString("D5", CultureInfo.InvariantCulture) + ".jpg");
            _recordTimes.Add(_recordTimes.Count * RecordInterval);
            System.Threading.Interlocked.Increment(ref _recordPending);
            System.Threading.Tasks.Task.Run(() =>
            {
                try { File.WriteAllBytes(path, ImageConversion.EncodeArrayToJPG(pixels, GraphicsFormat.R8G8B8_SRGB, (uint)Width, (uint)Height, 0u, 92)); }
                catch (Exception e) { _recordErrors.Enqueue(path + " " + e.Message); }
                finally { System.Threading.Interlocked.Decrement(ref _recordPending); }
            });
        }
        }
        finally
        {
            // 途中の例外でも時計と 1 コマの長さを戻す（戻らないと台本の続きの待ちが遊びの時間のまま進む）
            Destroy(image);
            MotionClock.SetFixed(false);
            if (uiClock) UiClockToGameTime(false);
            Time.captureDeltaTime = 0f;
            Recording = false;
        }
    }

    // 撮っている間だけ UI Toolkit の時計（判子の落ちる動き・USS の遷移・予定表が読む Panel.TimeSinceStartup）を遊びの時間に替える。
    // 実時間のままだと、重い画面ではコマの間に実時間が余分に進み UI の動きが段々に写った（予告動画の「本社の動作が重い」・803d0a27 k13）。
    // 口が無い Unity の版では何もせず false を返す（今までどおり実時間）
    // 切り替えの瞬間に時刻が過去へ跳ぶと、それまでに予定した呼び出し（来客の登場など）が来なくなった（第 9 版の検収）。切り替えの時の差を持って続ける
    private static long _uiOffsetMs;
    private static long GameTimeMs() => (long)(Time.time * 1000f) + _uiOffsetMs;

    private static bool UiClockToGameTime(bool on)
    {
        var panel = typeof(VisualElement).Assembly.GetType("UnityEngine.UIElements.Panel");
        var prop = panel?.GetProperty("TimeSinceStartup", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        if (prop == null || !prop.CanWrite)
        {
            Debug.Log("shot: UI の時計を替える口が無い（実時間のまま撮る）");
            return false;
        }
        if (on) _uiOffsetMs = (long)(Time.realtimeSinceStartup * 1000f) - (long)(Time.time * 1000f);
        var clock = on ? Delegate.CreateDelegate(prop.PropertyType, typeof(ShotRunner).GetMethod(nameof(GameTimeMs), System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)) : null;
        prop.SetValue(null, clock);
        Debug.Log(on ? "shot: UI の時計を遊びの時間に替えた" : "shot: UI の時計を実時間に戻した");
        return true;
    }

    private IEnumerator StopRecording()
    {
        _recording = false;
        if (_recorder != null) yield return _recorder;
        _recorder = null;
        while (System.Threading.Volatile.Read(ref _recordPending) > 0) yield return null;
        // 別の糸の Log は console.txt に届かないので、書き出しの失敗はここで出す
        while (_recordErrors.TryDequeue(out var error)) Debug.LogError("shot: ERROR コマを書けない " + error);
        var list = new StringBuilder("ffconcat version 1.0\n");
        for (var i = 0; i < _recordTimes.Count; i++)
        {
            var duration = i + 1 < _recordTimes.Count ? _recordTimes[i + 1] - _recordTimes[i] : RecordInterval;
            list.Append("file ").Append(i.ToString("D5", CultureInfo.InvariantCulture)).Append(".jpg\nduration ").Append(duration.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        File.WriteAllText(Path.Combine(_recordDir, "frames.txt"), list.ToString(), new UTF8Encoding(false));
        Debug.Log("shot: 動画 " + _recordDir + " コマ " + _recordTimes.Count + "・" + (_recordTimes.Count > 0 ? _recordTimes[_recordTimes.Count - 1] : 0f).ToString(CultureInfo.InvariantCulture) + " 秒");
    }

    private static IEnumerator Click(Vector2 point, float scale)
    {
        Post(point, EventType.MouseMove);
        yield return Pause(MoveToPressMs, scale);
        Post(point, EventType.MouseDown);
        yield return Pause(PressHoldMs, scale);
        Post(point, EventType.MouseUp);
        yield return Pause(AfterReleaseMs, scale);
    }

    // 描画が 1 フレーム後に RT へ出るまで待つ
    private static IEnumerator Settle()
    {
        yield return null;
        yield return null;
    }

    private IEnumerator Limit()
    {
        while (!_finished && Time.realtimeSinceStartup - _startedAt < _limitSeconds) yield return null;
        if (_finished) yield break;

        Debug.LogError("shot: ERROR 時間切れ");
        Finish();
    }

    // 同じ PanelSettings を使う画面は、描く先の RT に入れて、毎フレーム消してから描かせる（消さないと半透明の幕が重なって暗く写る）
    private static void Attach(RenderTexture target)
    {
        var settings = new HashSet<PanelSettings>();
        foreach (var document in Documents())
        {
            if (document.panelSettings != null) settings.Add(document.panelSettings);
        }

        foreach (var panelSettings in settings)
        {
            panelSettings.targetTexture = target;
            panelSettings.clearColor = true;
            panelSettings.colorClearValue = Color.black;
        }
    }

    // 上に重なる画面から順に、最初に要素を返した所へ送る（実際の入力と同じく一番上の画面が受ける）
    private static void Post(Vector2 point, EventType type)
    {
        foreach (var document in Documents())
        {
            var panel = document.rootVisualElement.panel;
            var hit = panel.Pick(point);
            if (hit == null) continue;

            if (type == EventType.MouseDown)
            {
                Debug.Log("shot: 押す " + (int)point.x + "," + (int)point.y + " -> " + Identify(hit));
            }

            Send(hit, type, point);
            return;
        }

        if (type == EventType.MouseDown) Debug.Log("shot: 押す " + (int)point.x + "," + (int)point.y + " -> 受ける要素なし");
    }

    private static void PostWheel(Vector2 point, float dy)
    {
        foreach (var document in Documents())
        {
            var panel = document.rootVisualElement.panel;
            var hit = panel.Pick(point);
            if (hit == null) continue;

            Debug.Log("shot: ホイール " + (int)point.x + "," + (int)point.y + " dy=" + dy.ToString(CultureInfo.InvariantCulture) + " -> " + Identify(hit));
            var source = new Event { type = EventType.ScrollWheel, mousePosition = point, delta = new Vector2(0f, dy) };
            using (var evt = WheelEvent.GetPooled(source)) hit.SendEvent(evt);
            return;
        }
    }

    private static void Send(VisualElement destination, EventType type, Vector2 point)
    {
        var source = new Event { type = type, mousePosition = point, button = 0, clickCount = 1 };
        if (type == EventType.MouseDown)
        {
            using (var evt = PointerDownEvent.GetPooled(source)) destination.SendEvent(evt);
        }
        else if (type == EventType.MouseUp)
        {
            using (var evt = PointerUpEvent.GetPooled(source)) destination.SendEvent(evt);
        }
        else
        {
            using (var evt = PointerMoveEvent.GetPooled(source)) destination.SendEvent(evt);
        }
    }

    // キーはフォーカス中の要素へ、無ければ一番上の画面の根へ送る（UI Toolkit が実際の入力を送る先と同じ）
    private static void SendKey(KeyCode code, char text, bool down)
    {
        var target = KeyTarget();
        if (target == null) return;

        if (down)
        {
            using (var evt = KeyDownEvent.GetPooled(text, code, EventModifiers.None)) target.SendEvent(evt);
        }
        else
        {
            using (var evt = KeyUpEvent.GetPooled(text, code, EventModifiers.None)) target.SendEvent(evt);
        }
    }

    private static VisualElement KeyTarget()
    {
        VisualElement top = null;
        foreach (var document in Documents())
        {
            var panel = document.rootVisualElement.panel;
            top ??= panel.visualTree;
            if (panel.focusController.focusedElement is VisualElement focused) return focused;
        }

        return top;
    }

    private static bool TryKey(string name, out KeyCode code, out char text)
    {
        if (NamedKeys.TryGetValue(name, out var named))
        {
            code = named.Code;
            text = named.Text;
            return true;
        }

        code = KeyCode.None;
        text = '\0';
        if (name.Length != 1) return false;

        var upper = char.ToUpperInvariant(name[0]);
        if (upper >= 'A' && upper <= 'Z')
        {
            code = (KeyCode)Enum.Parse(typeof(KeyCode), upper.ToString());
        }
        else if (upper >= '0' && upper <= '9')
        {
            code = (KeyCode)Enum.Parse(typeof(KeyCode), "Alpha" + upper);
        }
        else
        {
            return false;
        }

        text = name[0];
        return true;
    }

    // 上の画面から順に、表示中の一致が出た最初の画面で数える（重なった下の画面の同じ字を押さないため）
    // 台本の字は日本語の原文で書く。今の言語の訳（L）で探し、無ければ書いたままの字で探す（言語の一覧の「Deutsch」など）
    private static List<VisualElement> FindText(string text)
    {
        var shown = L.T(text);
        var found = FindExact(shown);
        return found.Count == 0 && shown != text ? FindExact(text) : found;
    }

    private static List<VisualElement> FindExact(string text)
    {
        foreach (var document in Documents())
        {
            var root = document.rootVisualElement;
            if (root?.panel == null) continue;

            var matches = new List<VisualElement>();
            foreach (var element in root.Query<VisualElement>().ToList())
            {
                if ((element is Button || element is Label) && ((TextElement)element).text == text && IsShown(element, root))
                {
                    matches.Add(element);
                }
            }

            if (matches.Count > 0) return matches;
        }

        return new List<VisualElement>();
    }

    // 一致が 0 件のとき、台本を直す手掛かりに表示中のボタンの字を並べる（上の画面から）
    private static List<string> ShownButtons()
    {
        var texts = new List<string>();
        foreach (var document in Documents())
        {
            var root = document.rootVisualElement;
            if (root?.panel == null) continue;
            foreach (var button in root.Query<Button>().ToList())
                if (!string.IsNullOrEmpty(button.text) && IsShown(button, root)) texts.Add(button.text.Replace("\n", " "));
        }

        return texts;
    }

    // 一致が 0 件のとき、探した字を含む表示中のボタン・ラベルの字（完全一致の字を台本に写すため）
    private static List<string> ShownContaining(string text)
    {
        var texts = new List<string>();
        foreach (var document in Documents())
        {
            var root = document.rootVisualElement;
            if (root?.panel == null) continue;
            foreach (var element in root.Query<TextElement>().ToList())
                if ((element is Button || element is Label) && element.text != null && element.text.Contains(text) && IsShown(element, root)) texts.Add("「" + element.text + "」");
        }

        return texts;
    }

    // 字が自分の枠に入りきらないとき「横 字の幅/枠の幅」か「縦 字の高さ/枠の高さ」。入るときは null（多言語のはみ出しを数える）
    private static string Overflow(TextElement text)
    {
        var box = text.contentRect;
        if (box.width <= 0f || box.height <= 0f) return null;
        var wraps = text.resolvedStyle.whiteSpace == WhiteSpace.Normal;
        var size = wraps
            ? text.MeasureTextSize(text.text, box.width, VisualElement.MeasureMode.Exactly, 0f, VisualElement.MeasureMode.Undefined)
            : text.MeasureTextSize(text.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined);
        // 字の測りと枠の丸めの差（1〜2px）は数えない
        const float slack = 2f;
        if (!wraps && size.x > box.width + slack) return "横 " + Px(size.x) + "/" + Px(box.width);
        if (size.y > box.height + slack) return "縦 " + Px(size.y) + "/" + Px(box.height);
        return null;
    }

    private static string Px(float value) => Mathf.RoundToInt(value).ToString(CultureInfo.InvariantCulture);

    private static bool IsShown(VisualElement element, VisualElement root)
    {
        for (var current = element; current != null; current = current.parent)
        {
            var style = current.resolvedStyle;
            if (style.display == DisplayStyle.None || style.visibility == Visibility.Hidden || style.opacity <= 0f) return false;
            if (current == root) break;
        }

        var box = element.worldBound;
        return box.width > 0f && box.height > 0f && root.worldBound.Contains(box.center);
    }

    private static string Describe(List<VisualElement> matches)
    {
        if (matches.Count == 0) return "（表示中の画面に無い・見えているボタン: " + string.Join(" / ", ShownButtons()) + "）";

        var parts = new List<string>();
        foreach (var element in matches) parts.Add(Identify(element));
        return "（" + string.Join(" / ", parts) + "）";
    }

    private static string Identify(VisualElement element)
    {
        return element.GetType().Name + " name=" + element.name + " class=" + string.Join(" ", element.GetClasses());
    }

    private static void Capture(RenderTexture target, string path)
    {
        var previous = RenderTexture.active;
        RenderTexture.active = target;
        var image = new Texture2D(Width, Height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
        image.Apply(false);
        RenderTexture.active = previous;

        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, image.EncodeToPNG());
        Destroy(image);
    }

    private string NextShotPath(string label)
    {
        _shotNumber++;
        return Path.Combine(_output, _shotNumber.ToString("D3", CultureInfo.InvariantCulture) + "-" + label + ".png");
    }

    // play-webgl.mjs の label と同じ（英数字・- _ 以外は _）。空は seq
    private static string SafeLabel(string label)
    {
        if (label.Length == 0) return "seq";

        var builder = new StringBuilder(label.Length);
        foreach (var c in label)
        {
            var plain = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
            builder.Append(plain ? c : '_');
        }

        return builder.ToString();
    }

    // 字はファイル名に残す（日本語の字が見えるように）。Windows で使えない文字と空白だけ _ にする
    private static string SafeFileText(string text)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(Array.IndexOf(invalid, c) >= 0 || char.IsWhiteSpace(c) ? '_' : c);
        }

        return builder.ToString();
    }

    private void Finish()
    {
        if (_finished) return;
        _finished = true;
        if (!string.IsNullOrEmpty(_output))
        {
            var consolePath = _isFolder ? Path.Combine(_output, "console.txt") : _output + ".console.txt";
            Directory.CreateDirectory(_isFolder ? _output : Path.GetDirectoryName(_output));
            File.WriteAllText(consolePath, _console.ToString(), new UTF8Encoding(false));
        }

        Application.Quit();
    }

    private void OnLog(string condition, string stackTrace, LogType type)
    {
        _console.Append(type.ToString().ToLowerInvariant()).Append(": ").Append(condition).Append('\n');
        if (type == LogType.Exception) _console.Append(stackTrace).Append('\n');
    }

    private static UIDocument[] Documents()
    {
        var found = new List<UIDocument>();
        foreach (var document in FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
        {
            // 式典の字の絵（CeremonyText）は描き先が自前の RT。画面として拾うと描き先を奪って字が消える
            if (document.rootVisualElement?.panel != null && !CeremonyText.Owns(document)) found.Add(document);
        }

        found.Sort((a, b) => b.sortingOrder.CompareTo(a.sortingOrder));
        return found.ToArray();
    }

    // 撮っている間（Recording）は遊びの時間で待つ（1 フレーム 1/30 秒に固定してあるので、実時間で待つと動画の上で待ちが縮む）
    private static bool Recording;

    private static CustomYieldInstruction Pause(int milliseconds, float scale)
    {
        var seconds = milliseconds / 1000f * scale;
        if (Recording)
        {
            var until = Time.time + seconds;
            return new WaitUntil(() => Time.time >= until);
        }

        return new WaitForSecondsRealtime(seconds);
    }

    // Start の中で例外にしない（例外だと打ち切りも台本も動かず、console も残らない）
    private static float ParseScale(string text)
    {
        return ParseOr(text, 1f, "-shotWaitScale");
    }

    private static float ParseLimit(string text)
    {
        return ParseOr(text, DefaultLimitSeconds, "-shotLimit");
    }

    private static float ParseOr(string text, float fallback, string name)
    {
        if (string.IsNullOrEmpty(text)) return fallback;
        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return value;

        Debug.LogError("shot: ERROR " + name + " が数でない（" + text + "）・既定の " + fallback.ToString(CultureInfo.InvariantCulture) + " で続ける");
        return fallback;
    }

    private static Vector2 ParsePoint(string text)
    {
        var parts = text.Split(',');
        return new Vector2(
            float.Parse(parts[0], CultureInfo.InvariantCulture),
            float.Parse(parts[1], CultureInfo.InvariantCulture));
    }
}
