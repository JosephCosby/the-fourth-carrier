using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// 部屋を部品ごとに書き出す（部品ごとのラフ画の見本用・scratch/dec097/soft-room/make_parts.py の入力）。
// 部屋は取締役会（board）・経営会議（meeting）・本社（hq）を組み、Combine しない（結合すると部品の区切りが消える）。同じカメラで 1920×1080 の絵を 5 枚書く（<room> は board・meeting・hq）:
//   <room>-lit.png     光ありの絵
//   <room>-id.png      部品ごとに別の無光の色（MSAA なし。色は各チャンネル 32 刻みの 8 段階・背景は黒）。人の板・名札は除く
//   <room>-plates-m.png / <room>-plates-g.png  人の板と名札を、背景を桃色／緑にして描いたもの（2 枚の差から縁の透明度を出す）。
//                     部屋の部品は背景と同じ色の無光で描き、椅子・机に隠れる板の下半分を再現する
//   <room>-flat.png    ライトを切り、環境光を白一色にした絵（部品の元の色）
//   parts.tsv         部品の色（R G B）と名前
// 起動: -executeMethod RoomPartsExport.Run -room board|meeting|hq [-frame <N>] [-out <フォルダ>]。-out が無ければ scratch/dec097/soft-room/parts（hq は .../soft-room/hq）。根拠: ユーザー 2026-11-02「それぞれの部品をラフ画みたいな感じにしたい」。実行版には入れない見本の道具。
//   hq は本社の画面と同じ組み方と光で、コマ N の姿勢（HqRoomView.SetFrame）で書く。根拠: 発注書 scratch/dec097/soft-room/order-hq1-export.md（R-HQ1）。
public static class RoomPartsExport
{
    // 作業物の置き場。環境変数 CARRIER_SCRATCH_DIR で変える（既定はリポジトリ直下の scratch）
    static readonly string ScratchDir = System.Environment.GetEnvironmentVariable("CARRIER_SCRATCH_DIR") ?? Path.GetFullPath(Path.Combine(Application.dataPath, "../../../scratch"));
    static readonly string DefaultOutDir = ScratchDir + "/dec097/soft-room/parts";
    static readonly string HqDefaultOutDir = ScratchDir + "/dec097/soft-room/hq";
    static string OutDir;
    const int Layer = 29;
    const int W = 1920;
    const int H = 1080;

    public static void Run()
    {
        var kind = Arg("-room");
        if (kind != "board" && kind != "meeting" && kind != "hq") throw new InvalidOperationException("-room は board・meeting・hq のどれか（今: " + (kind ?? "無し") + "）");
        var frameArg = Arg("-frame");
        if (frameArg != null && kind != "hq") throw new InvalidOperationException("-frame は -room hq のときだけ使う");
        int frame = 0;
        if (frameArg != null && !(int.TryParse(frameArg, NumberStyles.Integer, CultureInfo.InvariantCulture, out frame) && frame >= 0 && frame < HqRoomView.FrameCount))
            throw new InvalidOperationException("-frame は 0 から " + (HqRoomView.FrameCount - 1) + "（今: " + frameArg + "）");
        OutDir = Path.GetFullPath(Arg("-out") ?? (kind == "hq" ? HqDefaultOutDir : DefaultOutDir));
        ShaderUtil.allowAsyncCompilation = false;
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        foreach (var g in scene.GetRootGameObjects()) UnityEngine.Object.DestroyImmediate(g);
        Directory.CreateDirectory(OutDir);

        MeetingRoom meetingRoom = null;
        HqRoom hqRoom = null;
        if (kind == "hq")
        {
            // 本社の画面と同じ組み方と既定（HqProposalView.TryEnableRoom3D）。結合はしない（StaticBatch を切る）
            HqRoomView.TargetWidth = W;
            HqRoomView.StaticBatch = false;
            HqRoomBuilder.ShareMaterials = true;
            HqRoomBuilder.FadeByShader = true;
            HqRoomBuilder.FillOff = false;
            hqRoom = HqRoomBuilder.Build(HqPreset.P2, HqRoomBuilder.RoomLayer, HqRoomBuilder.LoadRuntimeTag);
            // 書き出しの後は Unity ごと終わるので Dispose を呼ばない（HqRoomView.Dispose は編集モードの Destroy で警告が数百件出る）
            new HqRoomView(hqRoom).SetFrame(frame);
        }
        else
        {
            meetingRoom = kind == "board"
                ? MeetingRoomBuilder.Build(Load, Layer, new SeatLayout(2, 1, true, SeatAnchor.Front), new[] { "enomoto", "mizuno", "aihara", "kuze" })
                : MeetingRoomBuilder.Build(MeetingRoomView.LoadRuntimeTexture, MeetingRoomView.RoomLayer, SeatLayout.Default, MeetingRoomBuilder.PersonNames);
        }
        var cam = hqRoom != null ? hqRoom.Camera : meetingRoom.Camera;
        var roomRoot = hqRoom != null ? hqRoom.Root : meetingRoom.Root;
        var renderers = roomRoot.GetComponentsInChildren<MeshRenderer>(true);
        var original = new Material[renderers.Length][];
        for (int i = 0; i < renderers.Length; i++) original[i] = renderers[i].sharedMaterials;

        if (kind == "hq") HqRoomBuilder.ApplyEnvironment();
        else
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = MeetingRoomBuilder.Hex("#E8E2D6");
            RenderSettings.ambientEquatorColor = MeetingRoomBuilder.Hex("#C9BFAE");
            RenderSettings.ambientGroundColor = MeetingRoomBuilder.Hex("#6E6458");
        }
        var lit = cam.backgroundColor;

        Shoot(cam, 8, kind + "-lit.png");

        var idShader = Shader.Find("Unlit/Color");
        if (idShader == null) throw new InvalidOperationException("Unlit/Color が無い");
        var table = new StringBuilder("r\tg\tb\tname\n");
        int next = 1;
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (IsPlate(r.name)) { r.enabled = false; continue; }
            int id = next++;
            if (id >= 512) throw new InvalidOperationException("部品が 511 を超えた");
            var c = new Color32((byte)(((id >> 6) & 7) * 32), (byte)(((id >> 3) & 7) * 32), (byte)((id & 7) * 32), 255);
            var m = new Material(idShader) { color = c };
            var mats = new Material[r.sharedMaterials.Length];
            for (int k = 0; k < mats.Length; k++) mats[k] = m;
            r.sharedMaterials = mats;
            table.AppendFormat(CultureInfo.InvariantCulture, "{0}\t{1}\t{2}\t{3}\n", c.r, c.g, c.b, r.name);
        }
        cam.backgroundColor = Color.black;
        Shoot(cam, 1, kind + "-id.png");
        File.WriteAllText(OutDir + "/parts.tsv", table.ToString(), new UTF8Encoding(false));

        // 板の絵: 部屋の部品は背景と同じ色の無光で描き（板を隠す役だけ残す）、板と名札は元の材質で描く
        for (int i = 0; i < renderers.Length; i++)
        {
            renderers[i].enabled = true;
            if (IsPlate(renderers[i].name)) renderers[i].sharedMaterials = original[i];
        }
        PlateShot(cam, renderers, idShader, Color.magenta, kind + "-plates-m.png");
        PlateShot(cam, renderers, idShader, Color.green, kind + "-plates-g.png");

        for (int i = 0; i < renderers.Length; i++)
        {
            renderers[i].sharedMaterials = original[i];
            renderers[i].enabled = true;
        }
        cam.backgroundColor = lit;
        foreach (var light in roomRoot.GetComponentsInChildren<Light>(true)) light.enabled = false;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = Color.white;
        Shoot(cam, 8, kind + "-flat.png");

        Debug.Log("RoomPartsExport: wrote " + OutDir + " room=" + kind + (kind == "hq" ? " frame=" + frame : "") + " parts=" + (next - 1) + " renderers=" + renderers.Length);
        if (meetingRoom != null) MeetingRoomBuilder.Release(meetingRoom);
    }

    // コマンドライン引数（-room・-out）の次の値。無ければ null
    static string Arg(string name)
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i + 1 < args.Length; i++)
            if (args[i] == name) return args[i + 1];
        return null;
    }

    static void PlateShot(Camera cam, MeshRenderer[] renderers, Shader flat, Color background, string file)
    {
        var occluder = new Material(flat) { color = background };
        for (int i = 0; i < renderers.Length; i++)
        {
            if (IsPlate(renderers[i].name)) continue;
            var mats = new Material[renderers[i].sharedMaterials.Length];
            for (int k = 0; k < mats.Length; k++) mats[k] = occluder;
            renderers[i].sharedMaterials = mats;
        }
        cam.backgroundColor = background;
        Shoot(cam, 8, file);
    }

    // 人の板（表・裏）と名札の絵だけを板の組として扱う。名札立て（name-card-foot・name-card-post）は部屋の部品
    static bool IsPlate(string name)
    {
        return name.StartsWith("person-", StringComparison.Ordinal) || name == "name-card";
    }

    static Texture2D Load(string name)
    {
        var resource = name == MeetingRoomBuilder.MapName ? "board-wall" : name;
        var asset = Resources.Load<TextAsset>("Room3D/" + resource + ".png");
        if (asset == null) throw new InvalidOperationException("Resources に無い: Room3D/" + resource + ".png");
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, name != MeetingRoomBuilder.MapName);
        texture.LoadImage(asset.bytes);
        return texture;
    }

    static void Shoot(Camera cam, int antiAliasing, string file)
    {
        var msaa = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = antiAliasing };
        var resolved = new RenderTexture(W, H, 0, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
        var previous = RenderTexture.active;
        try
        {
            cam.targetTexture = msaa;
            cam.Render();
            Graphics.Blit(msaa, resolved);
            RenderTexture.active = resolved;
            var shot = new Texture2D(W, H, TextureFormat.RGB24, false);
            shot.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            shot.Apply();
            File.WriteAllBytes(OutDir + "/" + file, shot.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(shot);
        }
        finally
        {
            cam.targetTexture = null;
            RenderTexture.active = previous;
            msaa.Release();
            resolved.Release();
            UnityEngine.Object.DestroyImmediate(msaa);
            UnityEngine.Object.DestroyImmediate(resolved);
        }
    }
}
