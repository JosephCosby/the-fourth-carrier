using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 実行中の経営会議の部屋（MeetingRoomView・MeetingRoomBuilder）を、実行版と同じ道（Resources/Room3D の絵）で 1920×1080 に描いて PNG に書く。
// 起動: -executeMethod RuntimeMeetingCompare.Export          → scratch/dec097/mock-all/rt3d/meeting-runtime.png（見る用）
//       -executeMethod RuntimeMeetingCompare.ExportFallback  → Assets/Art/Textures/meeting-room-3d.png
// 代わりの絵（ExportFallback）は、実時間 3D が組めないときだけ使う。人の絵や部屋を変えたら作り直す（人の板をラフ画にした 2026-11-01 に、デフォルメ時代の絵を捨てて作り直した）。
public static class RuntimeMeetingCompare
{
    // 作業物の置き場。環境変数 CARRIER_SCRATCH_DIR で変える（既定はリポジトリ直下の scratch）
    static readonly string ScratchDir = System.Environment.GetEnvironmentVariable("CARRIER_SCRATCH_DIR") ?? Path.GetFullPath(Path.Combine(Application.dataPath, "../../../scratch"));
    static readonly string OutDir = ScratchDir + "/dec097/mock-all/rt3d";
    static readonly string Fallback = Application.dataPath + "/Art/Textures/meeting-room-3d.png";
    const int W = 1920, H = 1080;

    public static void Export()
    {
        RenderRuntime(OutDir + "/meeting-runtime.png");
    }

    public static void ExportFallback()
    {
        RenderRuntime(Fallback);
    }

    static void RenderRuntime(string path)
    {
        ShaderUtil.allowAsyncCompilation = false;
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        foreach (var g in scene.GetRootGameObjects()) Object.DestroyImmediate(g);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var view = new MeetingRoomView(MeetingRoomView.LoadRuntimeTexture, W);
        try
        {
            var shot = new Texture2D(W, H, TextureFormat.RGB24, false);
            shot.SetPixels32(ReadBack(view.Target));
            shot.Apply();
            File.WriteAllBytes(path, shot.EncodeToPNG());
            Object.DestroyImmediate(shot);
            Debug.Log("RuntimeMeetingCompare: wrote " + path);
        }
        finally
        {
            view.Dispose();
        }
    }

    static Color32[] ReadBack(RenderTexture rt)
    {
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var shot = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        shot.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        shot.Apply();
        RenderTexture.active = prev;
        var px = shot.GetPixels32();
        Object.DestroyImmediate(shot);
        return px;
    }
}
