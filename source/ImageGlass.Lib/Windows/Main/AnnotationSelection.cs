// LightView contributors. GPL-3.0
using Avalonia;
using Avalonia.Input;
using SkiaSharp;
using System;

namespace ImageGlass.Common.Windows;

public partial class MainWindowView
{
    private int _selectedSlot = -1;
    private Mark? SelectedMark => _document?.Layer(_selectedSlot);
    private IPointer? _markPointer;
    private SKPoint _dragOrigin;
    private int _dragHandle;
    private Mark? _draft;
    private Cursor? _moveCursor;
    private bool _panMoved;

    private float EditScale => (float)(EditImageRect().Width / _document!.Pixels.Width);
    private float HandlePadding => 5 / EditScale;
    private int FindMark(Point point, bool interior)
    {
        if (!EditImageRect().Contains(point)) return -1;
        return _document!.HitTest(MapPoint(point), 5 / EditScale, interior);
    }

    private void SelectMark(int slot)
    {
        _selectedSlot = slot;
        if (slot >= 0) _tool = null;
        _editor.EditConfirm.IsVisible = false;
        _editor.EditCanvas.Focus();
        UpdateTools();
        RenderEditor();
    }

    private void ChangeSelected(Mark? replacement)
    {
        _document!.Replace(_selectedSlot, replacement);
        SelectMark(replacement == null ? -1 : _selectedSlot);
    }

    private bool BeginSelection(Point point, IPointer pointer)
    {
        if (_spaceHeld || _editor.EditTextPanel.IsVisible || _tool is MarkTool.Eraser or MarkTool.Mosaic or MarkTool.Crop)
            return false;
        // When no mark or tool is selected, a drag pans even when it starts over
        // an annotation. A click without a drag is resolved on release.
        if (_selectedSlot < 0 && _tool == null) return false;
        int handle = -1;
        if (SelectedMark is { } selected)
        {
            var placement = _document!.Placement(_selectedSlot);
            var image = EditImageRect();
            var handles = MarkGeometry.Handles(selected, HandlePadding);
            double closest = 9;
            for (int i = 0; i < handles.Length; i++)
            {
                var p = placement.Image(handles[i]);
                Vector difference = point - new Point(image.X + p.X * EditScale, image.Y + p.Y * EditScale);
                var distance = difference.Length;
                if (distance <= closest) { handle = i; closest = distance; }
            }
        }
        if (handle < 0)
        {
            var slot = FindMark(point, _tool == null);
            if (slot != _selectedSlot) SelectMark(slot);
            if (slot < 0) return false;
        }
        _dragHandle = handle;
        _dragOrigin = _document!.Placement(_selectedSlot).Local(MapPoint(point));
        _markPointer = pointer;
        pointer.Capture(_editor.EditCanvas);
        return true;
    }

    private void DragSelection(Point point)
    {
        if (SelectedMark is not { } mark) return;
        var placement = _document!.Placement(_selectedSlot);
        var delta = placement.Local(MapPoint(point)) - _dragOrigin;
        if (delta.Length * EditScale < 2)
        {
            if (_draft != null) { _draft = null; _document.Replay(); QueueEditRender(); }
            return;
        }
        if (_draft == null) _document.Replay(_selectedSlot);
        _draft = _dragHandle < 0 ? MarkGeometry.Move(mark, delta) : MarkGeometry.Resize(mark, _dragHandle, delta);
        QueueEditRender();
    }

    private void EndSelection(bool commit)
    {
        var pointer = _markPointer;
        if (pointer == null) return;
        _markPointer = null;
        if (pointer.Captured == _editor.EditCanvas) pointer.Capture(null);
        var draft = _draft;
        _draft = null;
        if (draft == null) return;
        if (commit) ChangeSelected(draft);
        else
        {
            _document!.Replay();
            RenderEditor();
        }
    }

    // Overlay only. The working bitmap and PNG never contain the handles.
    private void DrawSelection(SKCanvas canvas)
    {
        if ((_draft ?? SelectedMark) is not { } mark) return;
        var t = _document!.Placement(_selectedSlot);
        canvas.Save();
        canvas.Translate(t.Dx, t.Dy);
        canvas.Scale(t.X, t.Y);
        if (_draft != null) _document.Draw(canvas, mark);
        var handles = MarkGeometry.Handles(mark, HandlePadding);
        float unit = 1 / EditScale;
        using var border = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke,
            Color = new SKColor(10, 36, 46, 225), StrokeWidth = 3 * unit };
        using var accent = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke,
            Color = new SKColor(63, 231, 213), StrokeWidth = 1.5f * unit };
        using var fill = new SKPaint { IsAntialias = true, Color = SKColors.White };
        if (handles.Length == 4)
        {
            var box = new SKRect(handles[0].X, handles[0].Y, handles[2].X, handles[2].Y);
            using var dash = SKPathEffect.CreateDash([5 * unit, 4 * unit], 0);
            border.PathEffect = accent.PathEffect = dash;
            canvas.DrawRect(box, border);
            canvas.DrawRect(box, accent);
            border.PathEffect = accent.PathEffect = null;
        }
        foreach (var p in handles)
        {
            canvas.DrawCircle(p, 5 * unit, border);
            canvas.DrawCircle(p, 5 * unit, fill);
            canvas.DrawCircle(p, 5 * unit, accent);
        }
        canvas.Restore();
    }
}
