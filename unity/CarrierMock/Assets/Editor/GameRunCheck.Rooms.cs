using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Carrier.Core.Governance;
using Carrier.Core.Politics;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class GameRunCheck
{
    // (z13) 部屋の色の組: 経営会議の既定（RoomPalette.Meeting）は今の 7 色と全項目一致し、取締役会の組（RoomPalette.Board）は壁・机・机の胴・床・椅子の 5 つとも既定と違い、取締役会の机の胴は取締役会の腰壁とも違う。今の色は検査に直書きする（既定を読んで比べると自分と比べることになる）。組んだ部屋の材質と光は CheckBuiltBoardRoom が読む
    private static bool CheckRoomPalettes()
    {
        var meeting = RoomPalette.Meeting;
        var now = new (string Part, Color Actual, string Value)[]
        {
            ("壁", meeting.Wall, "#EFE6CF"),
            ("腰壁", meeting.Wainscot, "#B08A5E"),
            ("机", meeting.Desk, "#6E4B34"),
            ("机の胴", meeting.DeskBody, "#B08A5E"),
            ("床", meeting.Floor, "#3E5A4E"),
            ("椅子", meeting.Chair, "#3A3C40"),
            ("光", meeting.Light, "#FFD3A0"),
        };
        foreach (var (part, actual, value) in now)
        {
            if (actual != MeetingRoomBuilder.Hex(value))
                return Fail("経営会議の既定の" + part + "が #" + ColorUtility.ToHtmlStringRGB(actual) + "（今の値は " + value + "）");
        }

        var board = RoomPalette.Board;
        var same = new List<string>();
        if (board.Wall == meeting.Wall) same.Add("壁");
        if (board.Desk == meeting.Desk) same.Add("机");
        if (board.DeskBody == meeting.DeskBody) same.Add("机の胴");
        if (board.Floor == meeting.Floor) same.Add("床");
        if (board.Chair == meeting.Chair) same.Add("椅子");
        if (same.Count > 0) return Fail("取締役会の組が既定と同じ: " + string.Join("・", same));
        if (board.DeskBody == board.Wainscot) return Fail("取締役会の机の胴が取締役会の腰壁と同じ色（#" + ColorUtility.ToHtmlStringRGB(board.DeskBody) + "）");

        var roomProblem = CheckBuiltBoardRoom(board);
        if (roomProblem != null) return Fail(roomProblem);

        _note = "経営会議の既定の 7 色が今の値と一致・取締役会の組は壁・机・机の胴・床・椅子が既定と違い、机の胴は腰壁とも違う・取締役会の組で組んだ部屋の材質と光が組の値と一致";
        return true;
    }

    // (z13) 取締役会の組で部屋を 1 回組み、床・壁・腰壁・机・机の胴・椅子の材質の平均の色と光の色を組の値と比べる。BuildInto が pal.* を読まず Hex の直書きに戻ると落ちる。部屋は一時の根の下で組み、検査のあとに壊す
    private static string CheckBuiltBoardRoom(RoomPalette board)
    {
        var meeting = RoomPalette.Meeting;
        var map = new Texture2D(MeetingRoomBuilder.MapWidth, MeetingRoomBuilder.MapHeight, TextureFormat.RGB24, false);
        var tempRoot = new GameObject("GameRunCheck room (z13)");
        MeetingRoom room = null;
        try
        {
            room = MeetingRoomBuilder.Build(name => map, 0, SeatLayout.Default, new string[SeatLayout.Default.Count], board);
            room.Root.transform.SetParent(tempRoot.transform, false);
            var parts = new (string Object, string Part, Color Expected, Color Meeting)[]
            {
                ("wall-left", "壁", board.Wall, meeting.Wall),
                ("wainscot-left", "腰壁", board.Wainscot, meeting.Wainscot),
                ("desk-top", "机", board.Desk, meeting.Desk),
                ("desk-body", "机の胴", board.DeskBody, meeting.DeskBody),
                ("floor-front", "床", board.Floor, meeting.Floor),
                ("chair-seat", "椅子", board.Chair, meeting.Chair),
            };
            foreach (var (objectName, part, expected, other) in parts)
            {
                var child = room.Root.transform.Find(objectName);
                var renderer = child == null ? null : child.GetComponent<Renderer>();
                var texture = renderer == null ? null : renderer.sharedMaterial.mainTexture as Texture2D;
                if (texture == null) return "組んだ部屋に「" + objectName + "」の材質が無い";
                var mean = MeanColor(texture);
                if (!NearColor(mean, expected, 0.03f))
                    return "組んだ部屋の" + part + "（" + objectName + "）が #" + ColorUtility.ToHtmlStringRGB(mean) + "（取締役会の組は #" + ColorUtility.ToHtmlStringRGB(expected) + "）";
                if (!NearColor(expected, other, 0.1f) && NearColor(mean, other, 0.03f))
                    return "組んだ部屋の" + part + "（" + objectName + "）が経営会議の色のまま（#" + ColorUtility.ToHtmlStringRGB(mean) + "）";
            }
            var sun = room.Root.transform.Find("Sun");
            var light = sun == null ? null : sun.GetComponent<Light>();
            if (light == null) return "組んだ部屋に光（Sun）が無い";
            if (light.color != board.Light)
                return "組んだ部屋の光が #" + ColorUtility.ToHtmlStringRGB(light.color) + "（取締役会の組は #" + ColorUtility.ToHtmlStringRGB(board.Light) + "）";
            return null;
        }
        finally
        {
            if (room != null) MeetingRoomBuilder.Release(room);
            UnityEngine.Object.DestroyImmediate(tempRoot);
            if (map != null) UnityEngine.Object.DestroyImmediate(map);
        }
    }

    private static Color MeanColor(Texture2D texture)
    {
        var pixels = texture.GetPixels32();
        double r = 0, g = 0, b = 0;
        foreach (var p in pixels)
        {
            r += p.r;
            g += p.g;
            b += p.b;
        }
        var n = pixels.Length * 255.0;
        return new Color((float)(r / n), (float)(g / n), (float)(b / n));
    }

    private static bool NearColor(Color a, Color b, float tolerance)
    {
        return Mathf.Abs(a.r - b.r) <= tolerance && Mathf.Abs(a.g - b.g) <= tolerance && Mathf.Abs(a.b - b.b) <= tolerance;
    }
}
