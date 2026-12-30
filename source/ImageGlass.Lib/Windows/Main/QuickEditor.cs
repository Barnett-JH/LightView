// LightView contributors, 2026-12-29. GPL-3.0
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ImageGlass.Common.Photoing;
using ImageGlass.Common.Types;
using ImageGlass.UI.Windowing;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace ImageGlass.Common.Windows;

public partial class MainWindowView
{
    private MarkupDocument? _document;
    private MarkTool? _tool;
    private int _thickness;
    private SKColor _ink = SKColor.Parse("EF4141");
    private readonly Dictionary<MarkTool, Button> _tools = [];
    private readonly Dictionary<SKColor, Border> _swatches = [];
    private Button _undo = null!, _redo = null!;
    private Button _palette = null!;
    private MenuFlyout? _sizesMenu;
    private readonly List<SKPoint> _stroke = [];
    private IPointer? _pointer;
    private SKPoint _anchor;
    private WriteableBitmap? _preview;
    // Keep an independent view for each crop size so undo can restore the previous framing.
    private readonly Dictionary<PixelSize, Rect> _editViews = [];
    private PixelSize EditPixels => new(_document!.Pixels.Width, _document.Pixels.Height);
    private bool _spaceHeld;
    private IPointer? _panPointer;
    private Point _panStart;
    private Rect _panOrigin;
    private Cursor? _handCursor, _markCursor;
    private Rect _paintedImage;
    private Size _paintedViewport;
    private double _displayedZoom;
    private bool _exporting, _closingEditor, _refreshQueued;
    internal bool IsEditing => _document != null;

    private void RefreshEditStrip()
    {
        bool visible = IsEditing || ((!_floatingBars || _showBottom) && Core.Config.ShowToolbar && !Core.Config.EnableSlideshow &&
            PART_Viewer.Photo is { Error: null });
        if (visible && _tools.Count == 0) BuildEditStrip();
        PART_EditStrip.IsVisible = visible;
    }

    private void BuildEditStrip()
    {
        Button Icon(string name, string path, Action click)
        {
            var icon = new Avalonia.Controls.Shapes.Path
            {
                Data = StreamGeometry.Parse(path), Stroke = Brushes.White, StrokeThickness = 1.7,
                StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, Width = 24, Height = 24,
            };
            var button = new Button
            {
                Width = 32, Height = 36, Padding = new Thickness(0), BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, CornerRadius = new CornerRadius(6), Content = icon,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(button, name);
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) => click();
            EditTools.Children.Add(button);
            return button;
        }
        void Divider() => EditTools.Children.Add(new Border { Background = Brush.Parse("#48505C"),
            Width = 1, Height = 20, Margin = new Thickness(4, 0) });
        void Tool(MarkTool kind, string name, string path) =>
            _tools[kind] = Icon(name, path, () => SelectTool(kind));

        Tool(MarkTool.Rectangle, "矩形", "M3,5 H21 V19 H3 Z");
        Tool(MarkTool.Ellipse, "椭圆", "M2.5,12 A9.5,7 0 1 0 21.5,12 A9.5,7 0 1 0 2.5,12 Z");
        Tool(MarkTool.Line, "直线", "M4,20 L20,4");
        Tool(MarkTool.Arrow, "箭头", "M5,19 L19,5 M8,5 H19 V16");
        Tool(MarkTool.Pen, "画笔", "M3,21 L4,16 L16,4 Q18,2 20,4 Q22,6 20,8 L8,20 Z M14,6 L18,10");
        Tool(MarkTool.Mosaic, "马赛克 · 框选区域", "M3,3 H21 V21 H3 Z M9,3 V21 M15,3 V21 M3,9 H21 M3,15 H21");
        Tool(MarkTool.Text, "文字", "M4,7 V4 H20 V7 M12,4 V20 M8,20 H16");
        Tool(MarkTool.Number, "自动编号", "M2.5,12 A9.5,9.5 0 1 0 21.5,12 A9.5,9.5 0 1 0 2.5,12 Z M10,10 L12,8 V16 M10,16 H14");
        Tool(MarkTool.Eraser, "橡皮擦 · 擦除标注", "M9,20 L2,13 L13,2 L22,11 L13,20 H9 M7,8 L16,17 M13,20 H22");
        Divider();
        Tool(MarkTool.Crop, "裁剪 · 拖动选区后松开", "M6,2 V16 Q6,18 8,18 H22 M2,6 H16 Q18,6 18,8 V22");
        Tool(MarkTool.FlipX, "左右翻转", "M12,2 V5 M12,10 V14 M12,19 V22 M2,6 L8,12 L2,18 Z M22,6 L16,12 L22,18 Z");
        Tool(MarkTool.FlipY, "上下翻转", "M2,12 H5 M10,12 H14 M19,12 H22 M6,2 L12,8 L18,2 Z M6,22 L12,16 L18,22 Z");
        _undo = Icon("撤销  Ctrl+Z", "M3,4 V11 H10 M3,11 A9,9 0 1 1 5,18", () => History(false));
        _redo = Icon("重做  Ctrl+Y", "M21,4 V11 H14 M21,11 A9,9 0 1 0 19,18", () => History(true));
        var more = Icon("更多 · 预设粗细", "M3,12 h3 M10.5,12 h3 M18,12 h3", () => { });
        var sizes = _sizesMenu = new MenuFlyout();
        foreach (int width in new[] { 1, 3, 5, 8, 12, 20, 32, 48 })
        {
            var item = new MenuItem { Header = $"粗细   {width} px" };
            item.Click += (_, _) =>
            {
                if (IsEditing || SelectTool(MarkTool.Pen)) ResizePen(width - ActiveThickness);
            };
            sizes.Items.Add(item);
        }
        more.Flyout = sizes;
        Divider();
        foreach (string code in new[] { "EF4141", "FF871F", "FFCC28", "22B96A", "15B9C6", "298EFF", "9163F8", "FFFFFF", "93979F" })
        {
            var color = SKColor.Parse(code);
            var swatch = new Border { Width = 25, Height = 25, Background = Brush.Parse("#" + code),
                CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2) };
            var button = new Button { Width = 27, Height = 36, Padding = new Thickness(0), BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, Content = swatch };
            ToolTip.SetTip(button, "#" + code);
            AutomationProperties.SetName(button, "画笔颜色 #" + code);
            button.Click += (_, _) => SetInk(color);
            EditTools.Children.Add(button);
            _swatches[color] = swatch;
        }
        _palette = Icon("自定义颜色", "M12,2 C-1,2 -1,22 12,22 Q16,22 14,18 Q12,15 17,15 Q22,15 22,11 Q21,2 12,2 Z M7,10 h1 M11,6 h1 M16,8 h1 M7,15 h1", async () =>
        {
            var ink = SelectedMark?.Color ?? _ink;
            var picker = new PhColorPickerDialog(Color.FromArgb(ink.Alpha, ink.Red, ink.Green, ink.Blue),
                Color.Parse("#EF4141")) { Title = "自定义颜色" };
            if (await picker.ShowAsync(App.MainWindow) != DialogExitCode.OK) return;
            var color = picker.SelectedColor;
            SetInk(new SKColor(color.R, color.G, color.B, color.A));
        });
        PART_EditStrip.SizeChanged += (_, e) =>
        {
            var wide = e.NewSize.Width >= 975;
            foreach (var child in EditTools.Children)
                if (child is Button b)
                    b.Width = b.Content is Border ? (wide ? 34 : 27) : (wide ? 40 : 32);
        };
        UpdateTools();
    }

    // Create the text box, canvas and command buttons only for an editing session.
    private EditorSurface _editor = null!;
    private void EnsureEditor()
    {
        if (_editor != null) return;
        PART_EditLayer.Child = _editor = new EditorSurface();
        _editor.EditMinus.Click += (_, _) => ResizePen(-1);
        _editor.EditPlus.Click += (_, _) => ResizePen(1);
        _editor.EditBack.Click += (_, _) => ExitEditor();
        _editor.EditKeep.Click += (_, _) => { _editor.EditConfirm.IsVisible = false; _editor.EditCanvas.Focus(); };
        _editor.EditDiscard.Click += (_, _) =>
        {
            if (ExitEditor(discard: true) && _closingEditor) App.MainWindow.Close();
        };
        _editor.EditCopy.Click += async (_, _) => await OutputAsync(false);
        _editor.EditSave.Click += async (_, _) => await OutputAsync(true);
        _editor.EditApplyText.Click += (_, _) => FinishText();
        _editor.EditText.TextChanged += (_, _) => { if (_editor.EditTextPanel.IsVisible) RenderEditor(); };
        _editor.EditText.KeyDown += (_, e) => { if (e.Key == Key.Enter) { FinishText(); e.Handled = true; } };
        _editor.EditCanvas.PointerPressed += BeginMark;
        _editor.EditCanvas.PointerMoved += MoveMark;
        _editor.EditCanvas.PointerReleased += EndMark;
        _editor.EditCanvas.PointerWheelChanged += ZoomEditor;
        _editor.EditCanvas.PointerCaptureLost += (_, e) =>
        {
            if (e.Pointer == _panPointer) EndEditPan();
            if (e.Pointer == _markPointer) EndSelection(false);
            if (e.Pointer == _pointer) CancelStroke();
        };
        _markCursor = _editor.EditCanvas.Cursor;
    }

    private void UpdateEditViewport(object? sender, EventArgs e)
    {
        // A parent row can move after the canvas SizeChanged event (e.g. the tab bar
        // collapsing). Only paint the final transform after the layout pass settles.
        if (_document != null && (_paintedViewport != _editor.EditCanvas.Bounds.Size ||
            _paintedImage != EditImageRect())) RenderEditor();
    }

    private void SetInk(SKColor color)
    {
        if (_exporting || _markPointer != null) return;
        if (SelectedMark is { } selected)
        {
            if (color != selected.Color) ChangeSelected(selected with { Color = color });
            return;
        }
        _ink = color;
        UpdateTools();
        if (!IsEditing) return;
        if (_editor.EditTextPanel.IsVisible) _editor.EditText.Focus();
        else if (IsEditing) _editor.EditCanvas.Focus();
        RenderEditor();
    }

    private int ActiveThickness => SelectedMark is { } selected ? (int)Math.Round(selected.Width) : _thickness;

    private void ResizePen(int delta)
    {
        if (_exporting || _markPointer != null) return;
        if (SelectedMark is { } selected)
        {
            int width = Math.Clamp(ActiveThickness + delta, 1, 128);
            if (selected.Width != width) ChangeSelected(selected with { Width = width });
            return;
        }
        _thickness = Math.Clamp(_thickness + delta, 1, 128);
        UpdateTools();
        RenderEditor();
    }

    private bool SelectTool(MarkTool tool)
    {
        if (_exporting || _panPointer != null || _markPointer != null) return false;
        _selectedSlot = -1;
        if (_document == null)
        {
            var frame = PART_Viewer.CaptureImageState();
            if (frame?.Image == null || frame.IsPreview || frame.Photo.State != PhotoState.Loaded || frame.Photo.Error != null)
            {
                frame?.Dispose();
                _ = PART_Message.ShowAsync("请等待原图加载完成");
                return false;
            }
            try { _document = new MarkupDocument(frame); }
            catch (Exception ex)
            {
                frame.Dispose();
                _ = PART_Message.ShowAsync("无法打开编辑器：" + ex.Message);
                return false;
            }
            EnsureEditor();
            CaptureEditViewport(frame.Image.Width, frame.Image.Height);
            _paintedViewport = default;
            _editor.EditCanvas.LayoutUpdated += UpdateEditViewport;
            _thickness = Math.Clamp((int)Math.Round(Math.Max(frame.Image.Width, frame.Image.Height) / 240d), 2, 32);
            PART_Layout.IsEnabled = false;
            PART_EditLayer.IsVisible = true;
            RefreshViewMode();
        }
        CancelStroke();
        if (_editor.EditTextPanel.IsVisible) FinishText();
        _editor.EditConfirm.IsVisible = false;
        _editor.EditCanvas.Focus();
        if (tool is MarkTool.FlipX or MarkTool.FlipY)
            _document.Add(new Mark(tool, [], _ink, _thickness));
        else _tool = _tool == tool ? null : tool;
        UpdateTools();
        RenderEditor();
        return true;
    }

    private void UpdateTools()
    {
        foreach (var (kind, button) in _tools)
        {
            bool active = IsEditing && kind == _tool;
            button.Classes.Set("active", active);
            ((Avalonia.Controls.Shapes.Path)button.Content!).Stroke = active ? Brush.Parse("#50C6FF") : Brushes.White;
        }
        var ink = SelectedMark?.Color ?? _ink;
        foreach (var (color, swatch) in _swatches)
            swatch.BorderBrush = color == ink ? (color == SKColors.White ? Brushes.DeepSkyBlue : Brushes.White) : Brushes.Transparent;
        ((Avalonia.Controls.Shapes.Path)_palette.Content!).Stroke = _swatches.ContainsKey(ink)
            ? Brushes.White : new SolidColorBrush(Color.FromRgb(ink.Red, ink.Green, ink.Blue));
        _undo.IsEnabled = _document?.CanUndo == true;
        _redo.IsEnabled = _document?.CanRedo == true;
        if (_document == null) return;
        UpdateEditCursor();
        _editor.EditSize.Text = $"{ActiveThickness} px";
        if (SelectedMark != null)
        {
            _editor.EditHint.Text = "拖动移位 · 拖圆点缩放 · Delete 删除 · Esc 取消";
            return;
        }
        var hint = _tool switch
        {
            null => "单击选标注 · 拖动图片 · 滚轮缩放",
            MarkTool.Text => "点击文字起点，输入后按回车",
            MarkTool.Number => $"点击添加编号  {_document.NextNumber}",
            MarkTool.Eraser => "拖动恢复原图",
            MarkTool.Crop => "拖出保留区域，松开裁剪",
            MarkTool.Mosaic => "框选要打码的区域",
            MarkTool.Rectangle => "拖动画矩形",
            MarkTool.Ellipse => "拖动画椭圆",
            MarkTool.Line => "拖动画直线",
            MarkTool.Arrow => "拖动画箭头",
            _ => "拖动绘画",
        };
        _editor.EditHint.Text = $"{hint}   ·   {_document.Pixels.Width} × {_document.Pixels.Height}" +
            (_document.HasFrames ? "   ·   静态副本" : "");
    }

    private void CaptureEditViewport(int width, int height)
    {
        _editViews.Clear();
        var src = PART_Viewer.SrcRect;
        var dst = PART_Viewer.DestRect;
        if (src.Width <= 0 || src.Height <= 0 || dst.Width <= 0 || dst.Height <= 0) return;
        // SrcRect is clipped after zoom/pan. Reconstruct the origin of the full raster
        // from the visible pixels in the viewer, in device-independent coordinates.
        double sx = dst.Width / src.Width, sy = dst.Height / src.Height;
        var origin = new Point(dst.X - src.X * sx, dst.Y - src.Y * sy);
        if (PART_Viewer.TranslatePoint(origin, this) is not { } at) return;
        _editViews[new PixelSize(width, height)] = new Rect(at.X - Bounds.Width / 2, at.Y - Bounds.Height / 2,
            PART_Viewer.BitmapSize.Width * sx, PART_Viewer.BitmapSize.Height * sy);
    }

    private Rect EditImageRect()
    {
        var pixels = _document!.Pixels;
        var b = _editor.EditCanvas.Bounds;
        if (_editViews.TryGetValue(EditPixels, out var view) && view.Width > 0 &&
            this.TranslatePoint(new Point(Bounds.Width / 2, Bounds.Height / 2), _editor.EditCanvas) is { } center)
        {
            return new Rect(center.X + view.X, center.Y + view.Y, view.Width, view.Height);
        }
        // A completed crop changes the image dimensions. Undo restores the saved view.
        var scale = Math.Min(b.Width / pixels.Width, b.Height / pixels.Height);
        double w = scale * pixels.Width, h = scale * pixels.Height;
        return new Rect((b.Width - w) / 2, (b.Height - h) / 2, w, h);
    }

    private void SetEditView(Rect image, bool constrain = true)
    {
        if (_document == null || this.TranslatePoint(new Point(Bounds.Width / 2, Bounds.Height / 2),
                _editor.EditCanvas) is not { } center) return;
        var viewport = _editor.EditCanvas.Bounds.Size;
        // Leave a grip on the image even after a long drag outside the window.
        double Limit(double origin, double length, double extent)
        {
            var grip = Math.Min(32, Math.Min(length, extent) / 2);
            return constrain ? Math.Clamp(origin, grip - length, extent - grip) : origin;
        }
        _editViews[EditPixels] = new Rect(Limit(image.X, image.Width, viewport.Width) - center.X,
            Limit(image.Y, image.Height, viewport.Height) - center.Y, image.Width, image.Height);
        QueueEditRender();
    }

    private void ZoomEditor(object? sender, PointerWheelEventArgs e)
    {
        if (_document == null || e.Delta.Y == 0) return;
        e.Handled = true;
        if (_pointer != null || _panPointer != null || _markPointer != null || _exporting || _editor.EditConfirm.IsVisible) return;
        var r = EditImageRect();
        if (r.Width <= 0 || r.Height <= 0) return;
        var p = e.GetPosition(_editor.EditCanvas);
        var x = Math.Clamp(p.X, r.Left, r.Right);
        var y = Math.Clamp(p.Y, r.Top, r.Bottom);
        double zoom = r.Width * App.MainWindow.RenderScaling / EditPixels.Width;
        double next = PART_Viewer.GetSmoothZoomFactor(zoom, e.Delta.Y * Const.MOUSE_WHEEL_SCROLL_DELTA);
        if ((next - zoom) * e.Delta.Y <= 0) return;
        var scale = next / zoom;
        SetEditView(new Rect(x + (r.X - x) * scale, y + (r.Y - y) * scale, r.Width * scale, r.Height * scale));
    }

    private void UpdateEditCursor()
    {
        if (!_spaceHeld && SelectedMark != null)
        {
            _editor.EditCanvas.Cursor = _moveCursor ??= new Cursor(StandardCursorType.SizeAll);
            return;
        }
        _editor.EditCanvas.Cursor = _spaceHeld || _tool == null
            ? (_handCursor ??= new Cursor(StandardCursorType.Hand))
            : _markCursor;
    }

    internal void EditSpace(KeyEventArgs e, bool down)
    {
        if (down)
        {
            if (_exporting || _editor.EditConfirm.IsVisible || e.Source is TextBox ||
                _editor.EditText.IsKeyboardFocusWithin || e.KeyModifiers != KeyModifiers.None) return;
            if (!_spaceHeld && _pointer == null && _markPointer == null && _panPointer == null && (_tool != null || SelectedMark != null))
            {
                _spaceHeld = true;
                UpdateEditCursor();
            }
        }
        else if (_spaceHeld) ResetEditPan();
        else return;
        e.Handled = true;
    }

    internal void ResetEditPan()
    {
        EndSelection(false);
        if (!_spaceHeld && _panPointer == null) return;
        _spaceHeld = false;
        EndEditPan();
        UpdateEditCursor();
    }

    private void EndEditPan(bool cancel = false)
    {
        var pointer = _panPointer;
        if (pointer == null) return;
        _panPointer = null;
        if (cancel) SetEditView(_panOrigin, constrain: false);
        if (pointer.Captured == _editor.EditCanvas) pointer.Capture(null);
    }

    private SKPoint MapPoint(Point p)
    {
        var r = EditImageRect();
        var pixels = _document!.Pixels;
        return new((float)Math.Clamp((p.X - r.X) * pixels.Width / r.Width, 0, pixels.Width),
            (float)Math.Clamp((p.Y - r.Y) * pixels.Height / r.Height, 0, pixels.Height));
    }

    private void BeginMark(object? sender, PointerPressedEventArgs e)
    {
        if (_document == null || _pointer != null || _panPointer != null || _markPointer != null || _exporting ||
            !e.GetCurrentPoint(_editor.EditCanvas).Properties.IsLeftButtonPressed) return;
        var point = e.GetPosition(_editor.EditCanvas);
        if (BeginSelection(point, e.Pointer)) { e.Handled = true; return; }
        if (_spaceHeld || _tool is not { } tool)
        {
            _editor.EditCanvas.Focus();
            _panMoved = false;
            _panOrigin = EditImageRect();
            _panStart = point;
            _panPointer = e.Pointer;
            _panPointer.Capture(_editor.EditCanvas);
            e.Handled = true;
            return;
        }
        if (!EditImageRect().Contains(point)) return;
        _editor.EditConfirm.IsVisible = false;
        _editor.EditCanvas.Focus();
        if (_editor.EditTextPanel.IsVisible) FinishText();
        _anchor = MapPoint(point);
        if (tool == MarkTool.Text)
        {
            _editor.EditTextPanel.IsVisible = true;
            _editor.EditText.Focus();
            RenderEditor();
        }
        else if (tool == MarkTool.Number)
            CommitMark(new Mark(tool, [_anchor], _ink, _thickness));
        else
        {
            _stroke.Add(_anchor);
            _pointer = e.Pointer;
            _pointer.Capture(_editor.EditCanvas);
        }
        e.Handled = true;
    }

    private void MoveMark(object? sender, PointerEventArgs e)
    {
        if (_markPointer == e.Pointer)
        {
            DragSelection(e.GetPosition(_editor.EditCanvas));
            e.Handled = true;
            return;
        }
        if (_panPointer == e.Pointer)
        {
            Vector delta = e.GetPosition(_editor.EditCanvas) - _panStart;
            _panMoved |= delta.Length >= 3;
            if (_panMoved) SetEditView(_panOrigin.Translate(delta));
            e.Handled = true;
            return;
        }
        if (_pointer != e.Pointer) return;
        Extend(MapPoint(e.GetPosition(_editor.EditCanvas)));
        QueueEditRender();
    }

    private void QueueEditRender()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshQueued = false;
            if (_document != null) RenderEditor();
        }, DispatcherPriority.Render);
    }

    private void Extend(SKPoint point)
    {
        if (_tool is MarkTool.Pen or MarkTool.Eraser)
        {
            if (point != _stroke[^1]) _stroke.Add(point);
        }
        else if (_stroke.Count == 1) _stroke.Add(point);
        else _stroke[1] = point;
    }

    private void EndMark(object? sender, PointerReleasedEventArgs e)
    {
        if (_markPointer == e.Pointer)
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                DragSelection(e.GetPosition(_editor.EditCanvas));
                EndSelection(true);
            }
            e.Handled = true;
            return;
        }
        if (_panPointer == e.Pointer)
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                Vector delta = e.GetPosition(_editor.EditCanvas) - _panStart;
                bool click = !_panMoved && delta.Length < 3;
                if (!click) SetEditView(_panOrigin.Translate(delta));
                EndEditPan();
                if (click && !_spaceHeld)
                {
                    int hit = FindMark(_panStart, true);
                    if (hit >= 0) SelectMark(hit);
                }
            }
            e.Handled = true;
            return;
        }
        if (_pointer != e.Pointer || _tool is not { } tool) return;
        Extend(MapPoint(e.GetPosition(_editor.EditCanvas)));
        var mark = new Mark(tool, [.. _stroke], _ink, _thickness);
        bool empty = tool is MarkTool.Rectangle or MarkTool.Ellipse or MarkTool.Crop or MarkTool.Mosaic &&
            (mark.Bounds.Width < 1 || mark.Bounds.Height < 1);
        CancelStroke(refresh: empty);
        if (empty)
        {
            // Clicking the hollow middle selects the shape. Dragging there can still
            // draw a nested shape without first switching tools.
            if (tool is MarkTool.Rectangle or MarkTool.Ellipse && (mark.Points[^1] - mark.Points[0]).Length * EditScale < 3)
            {
                int hit = _document!.HitTest(mark.Points[0], 5 / EditScale, true);
                if (hit >= 0) SelectMark(hit);
            }
            return;
        }
        CommitMark(mark);
    }

    private void CancelStroke(bool refresh = true)
    {
        var pointer = _pointer;
        _pointer = null;
        _stroke.Clear();
        pointer?.Capture(null);
        if (refresh && pointer != null) RenderEditor();
    }

    private void FinishText()
    {
        string text = _editor.EditText.Text?.Trim() ?? "";
        _editor.EditTextPanel.IsVisible = false;
        _editor.EditText.Text = "";
        _editor.EditCanvas.Focus();
        if (text.Length > 0) CommitMark(new Mark(MarkTool.Text, [_anchor], _ink, _thickness, text));
        else RenderEditor();
    }

    private void CommitMark(Mark mark)
    {
        var before = EditPixels;
        _document!.Add(mark);
        if (mark.Tool == MarkTool.Crop && before != EditPixels) _editViews.Remove(EditPixels);
        UpdateTools();
        RenderEditor();
    }

    private void History(bool redo)
    {
        if (_document == null || _exporting) return;
        EndSelection(false);
        _selectedSlot = -1;
        CancelStroke();
        _editor.EditConfirm.IsVisible = false;
        if (_editor.EditTextPanel.IsVisible) FinishText();
        if (redo) _document.Redo();
        else _document.Undo();
        UpdateTools();
        RenderEditor();
        _editor.EditCanvas.Focus();
    }

    // Only the preview is scaled. Draw transient gestures directly into a reusable screen-sized buffer.
    private void RenderEditor()
    {
        if (_document == null) return;
        var r = EditImageRect();
        var viewport = _editor.EditCanvas.Bounds.Size;
        if (r.Width <= 0 || r.Height <= 0 || viewport.Width < 1 || viewport.Height < 1) return;
        var pixels = _document.Pixels;
        var zoom = r.Width * App.MainWindow.RenderScaling / pixels.Width;
        if (_displayedZoom != zoom)
        {
            _displayedZoom = zoom;
            _editor.EditZoom.Text = $"{zoom * 100:0.#}%";
        }
        // Keep the buffer bounded by the canvas even when the zoomed image spans many screens.
        var factor = Math.Min(App.MainWindow.RenderScaling, 2048 / Math.Max(viewport.Width, viewport.Height));
        var size = new PixelSize(Math.Max(1, (int)Math.Round(viewport.Width * factor)), Math.Max(1, (int)Math.Round(viewport.Height * factor)));
        if (_preview?.PixelSize != size)
        {
            var old = _preview;
            _preview = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            _editor.EditPreview.Source = _preview;
            old?.Dispose();
        }
        using (var fb = _preview.Lock())
        using (var surface = SKSurface.Create(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul),
            fb.Address, fb.RowBytes))
        {
            var canvas = surface.Canvas;
            canvas.Clear();
            canvas.Scale((float)(size.Width / viewport.Width), (float)(size.Height / viewport.Height));
            canvas.Translate((float)r.X, (float)r.Y);
            canvas.Scale((float)(r.Width / pixels.Width), (float)(r.Height / pixels.Height));
            canvas.ClipRect(new SKRect(0, 0, pixels.Width, pixels.Height));
            canvas.DrawBitmap(pixels, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
            DrawSelection(canvas);
            if (_stroke.Count > 0 && _tool is { } tool)
                _document.Draw(canvas, new Mark(tool, [.. _stroke], _ink, _thickness));
            if (_editor.EditTextPanel.IsVisible)
            {
                using var paint = new SKPaint { Color = _ink, StrokeWidth = Math.Max(1, _thickness / 2f) };
                canvas.DrawLine(_anchor.X, _anchor.Y - 3 * _thickness, _anchor.X, _anchor.Y + 3 * _thickness, paint);
                if (!string.IsNullOrEmpty(_editor.EditText.Text))
                    _document.Draw(canvas, new Mark(MarkTool.Text, [_anchor], _ink, _thickness, _editor.EditText.Text));
            }
            canvas.Flush();
        }
        _paintedImage = r;
        _paintedViewport = viewport;
        _editor.EditPreview.InvalidateVisual();
    }

    internal void EditorKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_exporting) return;
            if (_markPointer != null)
            {
                EndSelection(false);
                SelectMark(-1);
            }
            else if (_panPointer != null) EndEditPan(cancel: true);
            else if (_spaceHeld) ResetEditPan();
            else if (_editor.EditConfirm.IsVisible)
            {
                _closingEditor = false;
                _editor.EditConfirm.IsVisible = false;
                _editor.EditCanvas.Focus();
            }
            else if (_pointer != null) CancelStroke();
            else if (_editor.EditTextPanel.IsVisible) { _editor.EditText.Text = ""; FinishText(); }
            else if (SelectedMark != null) SelectMark(-1);
            else if (_tool != null)
            {
                _tool = null;
                UpdateTools();
                _editor.EditCanvas.Focus();
            }
            return;
        }
        if (_exporting || _panPointer != null || _markPointer != null) return;
        if (e.Key == Key.Delete && e.Source is not TextBox && SelectedMark != null && !_editor.EditConfirm.IsVisible)
        {
            e.Handled = true;
            ChangeSelected(null);
            return;
        }
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.Source is TextBox) return;
        switch (e.Key)
        {
            case Key.Z: History(e.KeyModifiers.HasFlag(KeyModifiers.Shift)); break;
            case Key.Y: History(true); break;
            case Key.C: _ = OutputAsync(false); break;
            case Key.S: _ = OutputAsync(true); break;
            default: return;
        }
        e.Handled = true;
    }

    private async Task OutputAsync(bool save)
    {
        var doc = _document;
        if (doc == null || _exporting || _pointer != null || _markPointer != null) return;
        if (_editor.EditTextPanel.IsVisible) FinishText();
        _exporting = true;
        _editor.EditConfirm.IsVisible = PART_EditStrip.IsEnabled = PART_EditLayer.IsEnabled = false;
        try
        {
            if (save)
            {
                var result = await App.MainWindow.StorageProvider.SaveFilePickerWithResultAsync(new FilePickerSaveOptions
                {
                    Title = "另存 PNG 副本（请使用新文件名）",
                    FileTypeChoices = [new FilePickerFileType("PNG") { Patterns = ["*.png"] }],
                    DefaultExtension = "png", ShowOverwritePrompt = false,
                    SuggestedFileName = Path.GetFileNameWithoutExtension(doc.FileName) + "-编辑.png",
                });
                var path = result.File?.TryGetLocalPath();
                if (string.IsNullOrEmpty(path)) return;
                _editor.EditHint.Text = "正在保存…";
                await Task.Run(() => doc.Export(path));
                _editor.EditHint.Text = "已保存  " + Path.GetFileName(path);
            }
            else
            {
                using var bitmap = SkiaCodec.ToWritableBitmap(doc.Pixels) ?? throw new IOException("无法复制图片");
                await App.MainWindow.Clipboard!.SetBitmapAsync(bitmap);
                _editor.EditHint.Text = "已复制到剪贴板";
            }
        }
        catch (Exception ex) { _editor.EditHint.Text = ex.Message; }
        finally
        {
            _exporting = false;
            PART_EditStrip.IsEnabled = PART_EditLayer.IsEnabled = true;
            _editor.EditCanvas.Focus();
        }
    }

    internal bool ExitEditor(bool closing = false, bool discard = false)
    {
        if (_exporting) return false;
        ResetEditPan();
        if (!discard && (_document?.Dirty == true || !string.IsNullOrWhiteSpace(_editor.EditText.Text)))
        {
            _closingEditor = closing;
            _editor.EditConfirm.IsVisible = true;
            _editor.EditKeep.Focus();
            return false;
        }
        CancelStroke();
        _editor.EditCanvas.LayoutUpdated -= UpdateEditViewport;
        _document?.Dispose();
        _document = null;
        _selectedSlot = -1;
        _tool = null;
        _editViews.Clear();
        _editor.EditPreview.Source = null;
        _preview?.Dispose();
        _preview = null;
        _editor.EditText.Text = "";
        _editor.EditTextPanel.IsVisible = _editor.EditConfirm.IsVisible = PART_EditLayer.IsVisible = false;
        PART_Layout.IsEnabled = true;
        UpdateTools();
        RefreshViewMode();
        PART_Viewer.Focus();
        return true;
    }
}
