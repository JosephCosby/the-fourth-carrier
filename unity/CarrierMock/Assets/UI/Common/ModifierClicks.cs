using UnityEngine;
using UnityEngine.UIElements;

// 修飾キー（Alt・Ctrl・Shift・Command）が付いた左押しでもボタンを押せるようにする。
// UI Toolkit の Button（Clickable）の既定の受け口は「修飾キー無しの左押し」だけで、Alt+Tab で他のアプリへ行き来して Alt の離しを取りこぼすと、
// 以後の押しに修飾キーが付いて、押しの音（Sfx.Attach は PointerDown で鳴らす）は出るのに画面が変わらなくなった（タスク 20261118-4d2992b6）
public static class ModifierClicks
{
    // 根で押しを先に受け、押されたボタンに修飾キー付きの受け口を足してから、ボタン自身の処理へ渡す
    public static void Attach(VisualElement root)
    {
        root.RegisterCallback<PointerDownEvent>(e =>
        {
            for (var element = e.target as VisualElement; element != null; element = element.parent)
            {
                if (element is Button button)
                {
                    Ensure(button.clickable);
                    return;
                }
            }
        }, TrickleDown.TrickleDown);
    }

    public static void Ensure(Clickable clickable)
    {
        if (clickable == null) return;
        foreach (var filter in clickable.activators)
            if (filter.modifiers != EventModifiers.None) return;
        // 4 つの修飾キーの組み（修飾キー無しは既定にある）。ManipulatorActivationFilter は修飾キーが一致するときだけ受ける
        var keys = new[] { EventModifiers.Alt, EventModifiers.Control, EventModifiers.Shift, EventModifiers.Command };
        for (var mask = 1; mask < 16; mask++)
        {
            var modifiers = EventModifiers.None;
            for (var i = 0; i < keys.Length; i++)
                if ((mask & (1 << i)) != 0) modifiers |= keys[i];
            clickable.activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse, modifiers = modifiers });
        }
    }
}
