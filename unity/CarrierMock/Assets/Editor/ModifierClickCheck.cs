using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

// 修飾キーの付いた左押しを既定のボタンが捨てること（不具合の仕組み）と、ModifierClicks.Ensure の後は受けることを確かめる（タスク 20261118-4d2992b6）
// 出力: scratch/dec097/unityroom/modifier-click.txt
public static class ModifierClickCheck
{
    public static void Run()
    {
        var lines = new System.Collections.Generic.List<string>();
        var button = new Button();
        bool Accepts(EventModifiers modifiers)
        {
            var e = new Event { type = EventType.MouseDown, button = 0, modifiers = modifiers, clickCount = 1 };
            using (var down = PointerDownEvent.GetPooled(e))
                return button.clickable.activators.Any(f => f.Matches(down));
        }
        var before = Accepts(EventModifiers.Alt);
        var plainBefore = Accepts(EventModifiers.None);
        ModifierClicks.Ensure(button.clickable);
        var after = new[] { EventModifiers.Alt, EventModifiers.Control, EventModifiers.Shift, EventModifiers.Alt | EventModifiers.Control }.All(Accepts);
        var count = button.clickable.activators.Count;
        ModifierClicks.Ensure(button.clickable);
        lines.Add((plainBefore ? "OK" : "NG") + " 既定のボタンは修飾キー無しの押しを受ける");
        lines.Add((!before ? "OK" : "NG") + " 既定のボタンは Alt 付きの押しを捨てる（不具合の仕組み）");
        lines.Add((after ? "OK" : "NG") + " Ensure の後は Alt・Ctrl・Shift・Alt+Ctrl 付きの押しを受ける");
        lines.Add((button.clickable.activators.Count == count ? "OK" : "NG") + " Ensure を二度呼んでも受け口は増えない（" + count + "）");
        var ok = lines.Count(l => l.StartsWith("OK"));
        lines.Add("合計 " + (lines.Count) + " 件中 " + ok + " 件 OK");
        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../scratch/dec097/unityroom"));
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "modifier-click.txt"), lines);
    }
}
