// LightView contributors, 2026-12-29. GPL-3.0
using ImageGlass.UI.Viewer;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.IO;

namespace ImageGlass.Common.Windows;

internal enum MarkTool { Rectangle, Ellipse, Line, Arrow, Pen, Mosaic, Text, Number, Eraser, Crop, FlipX, FlipY }

internal sealed record Mark(MarkTool Tool, SKPoint[] Points, SKColor Color, float Width, string Text = "", int Number = 0)
{
    internal bool Selectable => Tool is MarkTool.Rectangle or MarkTool.Ellipse or MarkTool.Arrow or MarkTool.Line
        or MarkTool.Pen or MarkTool.Text or MarkTool.Number;
    internal string Label => Tool == MarkTool.Number ? Number.ToString() : Text;
    internal float FontSize => Width * (Tool == MarkTool.Number ? 4.5f : 6);
    internal float BadgeRadius(SKFont font) => Math.Max(Width * 3.6f, font.MeasureText(Label) / 2 + Width);
    internal SKPoint Wing(float offset)
    {
        var a = Points[0];
        var b = Points[^1];
        float angle = MathF.Atan2(b.Y - a.Y, b.X - a.X) + offset;
        float length = Math.Min(Width * 5, (b - a).Length * .55f);
        return new(b.X - length * MathF.Cos(angle), b.Y - length * MathF.Sin(angle));
    }
    public SKRect Bounds => new(Math.Min(Points[0].X, Points[^1].X), Math.Min(Points[0].Y, Points[^1].Y),
        Math.Max(Points[0].X, Points[^1].X), Math.Max(Points[0].Y, Points[^1].Y));
    public SKRectI Region => new((int)Bounds.Left, (int)Bounds.Top,
        (int)MathF.Ceiling(Bounds.Right), (int)MathF.Ceiling(Bounds.Bottom));
}

// Retain the viewer's immutable frame and one working raster. History contains commands only.
internal sealed class MarkupDocument : IDisposable
{
    private readonly ViewerImageState _frame;
    // A revision replaces an existing slot, keeping the original paint order and coordinate space.
    private readonly record struct Change(int Slot, Mark? Value, SKMatrix Space);
    private readonly List<Change> _history = [];
    private readonly List<Mark?> _layers = [];
    private int _position;
    private int _saved;
    private SKMatrix _sourceTransform;
    private SKImage Source => _frame.Image!;
    internal SKBitmap Pixels { get; private set; }
    internal string FileName => _frame.Photo.FilePath;
    internal bool HasFrames => _frame.IsAnimated || _frame.IsVector;
    internal bool CanUndo => _position > 0;
    internal bool CanRedo => _position < _history.Count;
    internal bool Dirty => _saved != _position;
    internal int NextNumber { get; private set; } = 1;

    internal MarkupDocument(ViewerImageState frame)
    {
        _frame = frame;
        Pixels = Original();
    }

    private SKBitmap Original(SKBitmap? reuse = null)
    {
        if (reuse != null && (reuse.Width != Source.Width || reuse.Height != Source.Height))
        {
            reuse.Dispose();
            reuse = null;
        }
        var bmp = reuse ?? new SKBitmap(Source.Width, Source.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear();
        canvas.DrawImage(Source, 0, 0, SKSamplingOptions.Default);
        _sourceTransform = SKMatrix.Identity;
        NextNumber = 1;
        return bmp;
    }

    internal void Add(Mark mark)
    {
        if (mark.Tool == MarkTool.Number) mark = mark with { Number = NextNumber };
        var space = _sourceTransform;
        Apply(mark);
        Record(new Change(_position, mark, space));
    }

    private void Record(Change change)
    {
        if (_saved > _position) _saved = -1;
        _history.RemoveRange(_position, _history.Count - _position);
        _history.Add(change);
        _layers.Add(null);
        _layers[change.Slot] = change.Value;
        _position++;
    }

    internal Mark? Layer(int index) => index >= 0 && index < _layers.Count ? _layers[index] : null;

    internal void Replace(int index, Mark? mark)
    {
        if (Layer(index) is not { Selectable: true } old || (mark != null && mark.Tool != old.Tool))
            throw new InvalidOperationException("标注已失效");
        Record(new Change(index, mark, _history[index].Space));
        Replay();
    }

    internal MarkPlacement Placement(int index)
    {
        var then = _history[index].Space;
        var now = _sourceTransform;
        float sx = now.ScaleX * then.ScaleX, sy = now.ScaleY * then.ScaleY;
        return new MarkPlacement(sx, sy, now.TransX - sx * then.TransX, now.TransY - sy * then.TransY);
    }

    internal int HitTest(SKPoint point, float tolerance, bool includeInterior)
    {
        int inside = -1;
        for (int i = _layers.Count - 1; i >= 0; i--)
        {
            if (_layers[i] is not { Selectable: true } mark) continue;
            var local = Placement(i).Local(point);
            if (MarkGeometry.Hit(mark, local, tolerance)) return i;
            if (includeInterior && inside < 0 && MarkGeometry.Inside(mark, local)) inside = i;
        }
        return inside;
    }

    // During a drag, omit the original once and draw the moving mark on the screen buffer.
    internal void Replay(int omit = -1)
    {
        Pixels = Original(Pixels);
        for (int i = 0; i < _layers.Count; i++)
            if (i != omit && _layers[i] is { } mark) Apply(mark);
    }

    internal void Undo()
    {
        if (!CanUndo) return;
        _position--;
        _layers.Clear();
        for (int i = 0; i < _position; i++)
        {
            _layers.Add(null);
            _layers[_history[i].Slot] = _history[i].Value;
        }
        Replay();
    }

    internal void Redo()
    {
        if (!CanRedo) return;
        var change = _history[_position];
        _layers.Add(null);
        _layers[change.Slot] = change.Value;
        if (change.Slot == _position) Apply(change.Value!);
        else Replay();
        _position++;
    }

    private void Apply(Mark m)
    {
        if (m.Tool is MarkTool.Crop or MarkTool.FlipX or MarkTool.FlipY)
        {
            var crop = m.Tool == MarkTool.Crop;
            var r = crop ? m.Region : SKRectI.Create(Pixels.Width, Pixels.Height);
            if (r.Width < 1 || r.Height < 1 || r.Left < 0 || r.Top < 0 || r.Right > Pixels.Width || r.Bottom > Pixels.Height)
                throw new ArgumentException("裁剪范围无效");
            int sx = m.Tool == MarkTool.FlipX ? -1 : 1, sy = m.Tool == MarkTool.FlipY ? -1 : 1;
            int dx = sx < 0 ? r.Width : -r.Left, dy = sy < 0 ? r.Height : -r.Top;
            var next = new SKBitmap(r.Width, r.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var canvas = new SKCanvas(next))
            {
                canvas.Clear();
                canvas.Translate(dx, dy);
                canvas.Scale(sx, sy);
                canvas.DrawBitmap(Pixels, 0, 0, SKSamplingOptions.Default);
            }
            var t = _sourceTransform;
            _sourceTransform = SKMatrix.CreateScaleTranslation(sx * t.ScaleX, sy * t.ScaleY,
                sx * t.TransX + dx, sy * t.TransY + dy);
            Pixels.Dispose();
            Pixels = next;
            return;
        }

        using var target = new SKCanvas(Pixels);
        if (m.Tool == MarkTool.Mosaic)
        {
            var r = m.Region;
            if (r.Width < 1 || r.Height < 1) return;
            float block = Math.Max(4, m.Width * 3);
            using var small = new SKBitmap(Math.Max(1, (int)(r.Width / block)), Math.Max(1, (int)(r.Height / block)));
            using (var sample = new SKCanvas(small))
            {
                sample.Clear();
                sample.DrawBitmap(Pixels, r, SKRect.Create(small.Width, small.Height), new SKSamplingOptions(SKFilterMode.Linear));
            }
            using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
            using var tiles = SKImage.FromBitmap(small);
            target.DrawImage(tiles, r, new SKSamplingOptions(SKFilterMode.Nearest), paint);
            return;
        }
        Draw(target, m);
        if (m.Tool == MarkTool.Number) NextNumber = Math.Max(NextNumber, m.Number + 1);
    }

    internal void Draw(SKCanvas c, Mark m)
    {
        var a = m.Points[0];
        var b = m.Points[^1];
        float w = m.Width;
        using var p = new SKPaint { Color = m.Color, IsAntialias = true, Style = SKPaintStyle.Stroke,
            StrokeWidth = w, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        switch (m.Tool)
        {
            case MarkTool.Rectangle: c.DrawRect(m.Bounds, p); break;
            case MarkTool.Ellipse: c.DrawOval(m.Bounds, p); break;
            case MarkTool.Line: c.DrawLine(a, b, p); break;
            case MarkTool.Arrow:
                c.DrawLine(a, b, p);
                c.DrawLine(b, m.Wing(.52f), p);
                c.DrawLine(b, m.Wing(-.52f), p);
                break;
            case MarkTool.Pen:
            case MarkTool.Eraser:
                using (var shader = m.Tool == MarkTool.Eraser ? Source.ToShader(SKShaderTileMode.Clamp,
                    SKShaderTileMode.Clamp, SKSamplingOptions.Default, _sourceTransform) : null)
                {
                    if (shader != null)
                    {
                        p.StrokeWidth = 5 * w;
                        p.Color = SKColors.White;
                        p.Shader = shader;
                        p.BlendMode = SKBlendMode.Src;
                    }
                    if (m.Points.Length == 1) c.DrawPoint(a, p);
                    else c.DrawPoints(SKPointMode.Polygon, m.Points, p);
                }
                break;
            case MarkTool.Text:
            case MarkTool.Number:
                var badge = m.Tool == MarkTool.Number;
                var label = m.Label;
                p.Style = SKPaintStyle.Fill;
                using (var face = SKTypeface.FromFamilyName("Microsoft YaHei UI", SKFontStyle.Bold))
                using (var font = new SKFont(face, m.FontSize))
                {
                    var metrics = font.Metrics;
                    if (badge)
                    {
                        var radius = m.BadgeRadius(font);
                        c.DrawCircle(a, radius, p);
                        p.Color = (m.Color.Red * 299 + m.Color.Green * 587 + m.Color.Blue * 114) > 155000
                            ? SKColors.Black : SKColors.White;
                    }
                    c.DrawText(label, a.X, a.Y - (metrics.Ascent + metrics.Descent) / 2,
                        badge ? SKTextAlign.Center : SKTextAlign.Left, font, p);
                }
                break;
            case MarkTool.Mosaic:
            case MarkTool.Crop:
                p.Style = SKPaintStyle.Fill;
                if (m.Tool == MarkTool.Crop)
                {
                    c.Save();
                    c.ClipRect(m.Bounds, SKClipOperation.Difference);
                    c.DrawColor(new SKColor(0, 0, 0, 155));
                    c.Restore();
                }
                else
                {
                    p.Color = new SKColor(50, 66, 86, 180);
                    c.DrawRect(m.Bounds, p);
                }
                p.Style = SKPaintStyle.Stroke;
                p.StrokeWidth = Math.Max(1, Pixels.Width / 800f);
                p.Color = SKColors.White;
                c.DrawRect(m.Bounds, p);
                break;
        }
    }

    // Use a new path even if a different filename is an alias for the source.
    internal void Export(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
            throw new IOException("请使用 .png 扩展名");
        if (File.Exists(path)) throw new IOException("文件已存在，请使用新文件名，避免覆盖原图");
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.tmp");
        using var image = SKImage.FromBitmap(Pixels);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100) ?? throw new IOException("PNG 编码失败");
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                data.SaveTo(file);
            File.Move(temp, path);
            _saved = _position;
        }
        finally { File.Delete(temp); }
    }

    public void Dispose()
    {
        Pixels.Dispose();
        _frame.Dispose();
    }
}
