using System;
using UnityEngine;
using UnityEngine.UIElements;

// 会話場面の入力専有層。場面固有の進行と終了は呼び出し側が渡す。
public sealed class Presenter
{
    private readonly VisualElement _layer;
    private readonly Action _advance;
    private readonly Action _skip;
    private readonly Action _detached;
    private static int NextGeneration;
    // Esc で場面を飛ばしている間だけ true（同じフレームの MeetingController の Esc が紙を閉じないため・HqProposalView.BuildDeskPaper）
    public static bool SkippingByEscape { get; private set; }
    private int _pointerId = -1;
    private int _generation;
    private int _pointerGeneration = -1;
    private bool _busy;
    private bool _closed;

    public Presenter(VisualElement host, VisualElement content, Action advance, Action skip, Action detached = null)
    {
        _advance = advance;
        _skip = skip;
        _detached = detached;
        _generation = ++NextGeneration;
        _layer = new VisualElement { name = "ringiPresenter", pickingMode = PickingMode.Position, focusable = true };
        _layer.AddToClassList("ringi-presenter");
        Parts.AttachTokens(_layer);
        _layer.RegisterCallback<PointerDownEvent>(OnDown);
        _layer.RegisterCallback<PointerUpEvent>(OnUp);
        _layer.RegisterCallback<PointerCancelEvent>(_ => ClearPointer());
        _layer.RegisterCallback<KeyDownEvent>(OnKey, TrickleDown.TrickleDown);
        // 下のボタンへ焦点を移す移動は FocusController で無視させる。EventBase.PreventDefault は旧形式で警告が出る（UnityEngine.UIElementsModule.xml）
        _layer.RegisterCallback<NavigationMoveEvent>(evt => { evt.StopPropagation(); _layer.panel?.focusController?.IgnoreEvent(evt); }, TrickleDown.TrickleDown);
        _layer.RegisterCallback<DetachFromPanelEvent>(OnDetached);
        _layer.Add(content);
        host.Add(_layer);
        host.panel?.focusController?.focusedElement?.Blur();
        _layer.Focus();
    }

    public bool IsAttached => _layer.parent != null;

    public void BringToFront()
    {
        if (!_closed) _layer.BringToFront();
    }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        ClearPointer();
        _layer.Blur();
        _layer.RemoveFromHierarchy();
    }

    private void OnDown(PointerDownEvent evt)
    {
        if (_closed || _busy || _pointerId >= 0) { evt.StopPropagation(); return; }
        _pointerId = evt.pointerId;
        _pointerGeneration = _generation;
        _layer.CapturePointer(evt.pointerId);
        evt.StopPropagation();
    }
    private void OnUp(PointerUpEvent evt)
    {
        if (_closed || _pointerId != evt.pointerId || _pointerGeneration != _generation) { evt.StopPropagation(); return; }
        ClearPointer();
        evt.StopPropagation();
        if (_busy) return;
        _busy = true;
        // 同じ PointerUp が再送されても、この場面の世代では二度受けない。
        _generation++;
        _advance?.Invoke();
        _busy = false;
    }
    private void OnKey(KeyDownEvent evt)
    {
        evt.StopPropagation();
        if (evt.keyCode != KeyCode.Return && evt.keyCode != KeyCode.KeypadEnter && evt.keyCode != KeyCode.Space && evt.keyCode != KeyCode.Escape) return;
        if (_closed || _busy) return;
        _busy = true;
        SkippingByEscape = evt.keyCode == KeyCode.Escape;
        try { _skip?.Invoke(); }
        finally { SkippingByEscape = false; _busy = false; }
    }
    private void ClearPointer()
    {
        if (_pointerId >= 0 && _layer.HasPointerCapture(_pointerId)) _layer.ReleasePointer(_pointerId);
        _pointerId = -1;
        _pointerGeneration = -1;
    }

    private void OnDetached(DetachFromPanelEvent _)
    {
        ClearPointer();
        if (_closed) return;
        _closed = true;
        _detached?.Invoke();
    }
}
