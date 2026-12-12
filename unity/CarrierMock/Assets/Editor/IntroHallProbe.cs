using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 始まりの演出の廊下の写し方の測り（人の書き足し 20261207-00decd54: 字幕の帯で隠さず、人の板の下端を画面の外へ出す中で一番引いた写し方・IntroCinema.Frame）。
// 降りる・歩きの全コマで、画面の左右の中にいる朝倉と秘書の板の下端と頭の上端の画面の y（上から）と画角を数える。絵は描かない。
// 起動: -executeMethod IntroHallProbe.Run。書くもの: scratch/intro-frame/probe.txt（終わりの行が 判定: OK か NG）
public static class IntroHallProbe
{
    public static void Run()
    {
        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../scratch/intro-frame"));
        Directory.CreateDirectory(dir);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var lines = new StringBuilder();
        float bottomMin = float.MaxValue, headMin = float.MaxValue, headMax = float.MinValue, fovMin = float.MaxValue, fovMax = float.MinValue;
        // 朝倉の頭の 1 コマの動きの最大（写し方が跳ぶと大きくなる）
        float lastHead = float.NaN, jump = 0f, jumpAt = 0f;
        int inside = 0, cut = 0, frames;
        using (var cinema = new IntroCinema())
        {
            var asakura = MeetingRoomView.LoadRuntimeTexture("meeting-person-asakura");
            var secretary = IntroCinema.SketchPlate("miura");
            if (!cinema.BuildHall(asakura, secretary)) throw new InvalidOperationException(cinema.FailReason);
            var corners = new Vector2[4];
            const float dt = 1f / 24f;
            cinema.Begin(IntroCinema.Part.Exit);
            frames = Mathf.RoundToInt((IntroCinema.ExitSeconds + IntroMovieShot.WalkSeconds) / dt);
            for (var i = 0; i < frames; i++)
            {
                if (i > 0) cinema.Step(dt);
                var fov = cinema.Camera.fieldOfView;
                fovMin = Mathf.Min(fovMin, fov);
                fovMax = Mathf.Max(fovMax, fov);
                foreach (var isSecretary in new[] { false, true })
                {
                    if (!cinema.PlateCorners(isSecretary, corners)) continue;
                    var top = (corners[2].y + corners[3].y) / 2f;
                    var bottom = (corners[0].y + corners[1].y) / 2f;
                    var midX = (corners[0].x + corners[1].x) / 2f;
                    if (midX < 0f || midX > IntroCinema.Width) continue;
                    var head = top + (bottom - top) * IntroCinema.HeadRow;
                    bottomMin = Mathf.Min(bottomMin, bottom);
                    headMin = Mathf.Min(headMin, head);
                    headMax = Mathf.Max(headMax, head);
                    if (!isSecretary)
                    {
                        if (!float.IsNaN(lastHead) && Mathf.Abs(head - lastHead) > jump) { jump = Mathf.Abs(head - lastHead); jumpAt = i; }
                        lastHead = head;
                    }
                    if (bottom < IntroCinema.Height)
                    {
                        inside++;
                        lines.Append(string.Format(CultureInfo.InvariantCulture, "下端が画面の中: {0} {1:0.00} 秒 {2} 下端 {3:0} 画角 {4:0.0} 中心 x {5:0}\n", cinema.Current, cinema.PartTime, isSecretary ? "秘書" : "朝倉", bottom, fov, midX));
                    }
                    if (head < 0f) cut++;
                }
            }
            UnityEngine.Object.DestroyImmediate(asakura);
            UnityEngine.Object.DestroyImmediate(secretary);
        }
        lines.Append(string.Format(CultureInfo.InvariantCulture, "コマ {0}・板の下端の最小 y {1:0}・頭の上端の y {2:0}〜{3:0}・画角 {4:0.0}〜{5:0.0}・下端が画面の中 {6} 件・頭が上で切れる {7} 件・朝倉の頭の 1 コマの動きの最大 {8:0.0}px（コマ {9:0}）\n", frames, bottomMin, headMin, headMax, fovMin, fovMax, inside, cut, jump, jumpAt));
        lines.Append(inside == 0 && cut == 0 ? "判定: OK\n" : "判定: NG\n");
        File.WriteAllText(Path.Combine(dir, "probe.txt"), lines.ToString(), new UTF8Encoding(false));
        Debug.Log("IntroHallProbe: " + dir);
    }
}
