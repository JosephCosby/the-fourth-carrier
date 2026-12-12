using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 始まりの演出の連番（タスク 20261202-16cf1f0a）。実行中と同じ IntroCinema を 1/fps 秒ずつ進めて 960×540 の PNG に書く。
// 字幕・Loading・暗転・帯の出は撮影の後に scratch/intro-skip/compose.py が重ねる（ゲームでは画面の UI で出す）。
// 起動: -executeMethod IntroMovieShot.Run -out <フォルダ> [-fps 24]。書くもの: f0000.png… と frames.tsv（コマ・場面・カメラの位置・向き・画角）
// 秘書の板は撮らず、廊下の動画（make_clips.py の hall の場面）のコマごとの秘書と朝倉の板の四隅を Resources/Intro/hall-plates.txt に書く（ゲームが種の顔の秘書を重ねる・20261207-d0ff0b64）
public static class IntroMovieShot
{
    const int W = IntroCinema.Width, H = IntroCinema.Height;
    static int _fps = 24;
    // 廊下を歩く長さ（動画は台詞を読む間ずっと歩くので、廊下の終わり近くまで撮る。IntroMovie の動画の長さと同じ）
    public const float WalkSeconds = 34f;
    static string _out;
    static int _index;
    static readonly StringBuilder Log = new StringBuilder();
    static readonly StringBuilder Plates = new StringBuilder();
    // make_clips.py の hall の動画に入る場面
    static readonly string[] HallScenes = { "exit", "secretary-joins", "walk-loop" };
    const string PlatesPath = "Assets/UI/Intro/Resources/Intro/hall-plates.txt";
    static IntroCinema _cinema;

    public static void Run()
    {
        _out = Path.GetFullPath(Arg("-out") ?? throw new InvalidOperationException("-out <フォルダ> が無い"));
        if (int.TryParse(Arg("-fps"), out var fps)) _fps = fps;
        Directory.CreateDirectory(_out);
        foreach (var old in Directory.GetFiles(_out, "f*.png")) File.Delete(old);
        ShaderUtil.allowAsyncCompilation = false;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        _index = 0;
        Log.Clear();
        Plates.Clear();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var dt = 1f / _fps;
        using (var cinema = new IntroCinema())
        {
            // 朝倉は本社の 3D と同じ立ち姿の板（胸から下まで描いた 488×932。ラフ画の板は腰の上で切れていた・20261207-00decd54）
            var asakura = MeetingRoomView.LoadRuntimeTexture("meeting-person-asakura");
            var secretary = IntroCinema.SketchPlate("miura");
            var ok = cinema.BuildHall(asakura, secretary);
            UnityEngine.Object.DestroyImmediate(asakura);
            UnityEngine.Object.DestroyImmediate(secretary);
            if (!ok) throw new InvalidOperationException(cinema.FailReason);
            cinema.HideSecretaryPlate();
            _cinema = cinema;
            Shoot(cinema, IntroCinema.CarLoop, dt, "car-loop");
            cinema.Begin(IntroCinema.Part.Exit);
            Shoot(cinema, IntroCinema.ExitSeconds, dt, "exit");
            Shoot(cinema, IntroMovieShot.WalkSeconds, dt, null);
            // 暗転（0.5 秒）
            var black = new Texture2D(W, H, TextureFormat.RGB24, false);
            black.SetPixels32(new Color32[W * H]);
            black.Apply();
            for (var i = 0; i < Frames(0.5f); i++) SaveTexture(black, "dark", null);
            UnityEngine.Object.DestroyImmediate(black);
            if (!cinema.BuildOffice()) throw new InvalidOperationException(cinema.FailReason);
            Shoot(cinema, cinema.OfficeWalkSeconds + IntroCinema.SitSeconds + 1.2f, dt, null);
        }
        _cinema = null;
        File.WriteAllText(Path.Combine(_out, "frames.tsv"), Log.ToString(), new UTF8Encoding(false));
        File.WriteAllText(PlatesPath, Plates.ToString(), new UTF8Encoding(false));
        AssetDatabase.ImportAsset(PlatesPath);
        Debug.Log("IntroMovieShot: " + _index + " コマ " + watch.ElapsedMilliseconds + "ms → " + _out);
    }

    // seconds 秒ぶんを撮る。scene が null なら場面の名は IntroCinema の今の場面（歩きは秘書が追いつくまで secretary-joins）
    static void Shoot(IntroCinema cinema, float seconds, float dt, string scene)
    {
        for (var i = 0; i < Frames(seconds); i++)
        {
            if (i > 0) cinema.Step(dt);
            if (!cinema.Draw()) throw new InvalidOperationException(cinema.FailReason);
            var name = scene ?? (cinema.Current == IntroCinema.Part.Walk ? (cinema.SecretaryJoined ? "walk-loop" : "secretary-joins") : PartName(cinema.Current));
            var previous = RenderTexture.active;
            RenderTexture.active = cinema.Target;
            var t = new Texture2D(W, H, TextureFormat.RGB24, false);
            t.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            t.Apply();
            RenderTexture.active = previous;
            SaveTexture(t, name, cinema.Camera);
            UnityEngine.Object.DestroyImmediate(t);
        }
        cinema.Step(dt);
    }

    static string PartName(IntroCinema.Part part) => part == IntroCinema.Part.OfficeWalk ? "office-walk" : part.ToString().ToLowerInvariant();

    static int Frames(float seconds) => Mathf.RoundToInt(seconds * _fps);

    static void SaveTexture(Texture2D t, string scene, Camera cam)
    {
        File.WriteAllBytes(Path.Combine(_out, "f" + _index.ToString("0000", CultureInfo.InvariantCulture) + ".png"), t.EncodeToPNG());
        Log.Append(_index.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(scene).Append("\trough");
        // カメラの位置・向き・画角（跳びを数で確かめる・scratch/intro-skip/camera_check.py）。暗転のコマは書かない
        if (cam != null)
        {
            var cp = cam.transform.position;
            var cf = cam.transform.forward;
            foreach (var v in new[] { cp.x, cp.y, cp.z, cf.x, cf.y, cf.z, cam.fieldOfView })
                Log.Append('\t').Append(v.ToString("F4", CultureInfo.InvariantCulture));
        }
        Log.Append('\n');
        if (_cinema != null && Array.IndexOf(HallScenes, scene) >= 0) AppendPlates(_cinema);
        _index++;
    }

    // 1 行 1 コマ: 秘書の濃さ、秘書の板の四隅（8 つ・無ければ -）、朝倉の板の四隅（8 つ・無ければ -）。空白で区切る
    static void AppendPlates(IntroCinema cinema)
    {
        var corners = new Vector2[4];
        Plates.Append(cinema.SecretaryReveal.ToString("F3", CultureInfo.InvariantCulture));
        foreach (var secretary in new[] { true, false })
        {
            if (!cinema.PlateCorners(secretary, corners)) { Plates.Append(" -"); continue; }
            foreach (var c in corners) Plates.Append(' ').Append(c.x.ToString("F1", CultureInfo.InvariantCulture)).Append(' ').Append(c.y.ToString("F1", CultureInfo.InvariantCulture));
        }
        Plates.Append('\n');
    }

    static string Arg(string name)
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
        return null;
    }
}
