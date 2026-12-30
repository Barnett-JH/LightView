// LightView contributors. GPL-3.0
using SkiaSharp;
using System;

namespace ImageGlass.Common.Windows;

// A mark lives in the coordinate system in which it was created. Crops translate
// that system and flips reverse an axis, including the lettering of a flipped label.
internal readonly record struct MarkPlacement(float X, float Y, float Dx, float Dy)
{
    internal SKPoint Local(SKPoint p) => new((p.X - Dx) * X, (p.Y - Dy) * Y);
    internal SKPoint Image(SKPoint p) => new(p.X * X + Dx, p.Y * Y + Dy);
}

internal static class MarkGeometry
{
    internal static SKRect Box(Mark m)
    {
        var a = m.Points[0];
        if (m.Tool is MarkTool.Text or MarkTool.Number)
        {
            using var face = SKTypeface.FromFamilyName("Microsoft YaHei UI", SKFontStyle.Bold);
            using var font = new SKFont(face, m.FontSize);
            if (m.Tool == MarkTool.Number)
            {
                float radius = m.BadgeRadius(font);
                return new(a.X - radius, a.Y - radius, a.X + radius, a.Y + radius);
            }
            var half = (font.Metrics.Descent - font.Metrics.Ascent) * .5f;
            return new(a.X, a.Y - half, a.X + font.MeasureText(m.Text), a.Y + half);
        }
        if (m.Tool != MarkTool.Pen) return m.Bounds;
        float left = a.X, top = a.Y, right = a.X, bottom = a.Y;
        foreach (var p in m.Points)
        {
            left = Math.Min(left, p.X);
            top = Math.Min(top, p.Y);
            right = Math.Max(right, p.X);
            bottom = Math.Max(bottom, p.Y);
        }
        return new(left, top, right, bottom);
    }

    internal static SKPoint[] Handles(Mark m, float padding = 0)
    {
        if (m.Tool is MarkTool.Line or MarkTool.Arrow) return [m.Points[0], m.Points[^1]];
        var r = Box(m);
        r.Inflate(padding, padding);
        return [new(r.Left, r.Top), new(r.Right, r.Top), new(r.Right, r.Bottom), new(r.Left, r.Bottom)];
    }

    private static float SegmentDistance(SKPoint p, SKPoint a, SKPoint b)
    {
        var d = b - a;
        var t = Math.Clamp(((p.X - a.X) * d.X + (p.Y - a.Y) * d.Y) /
            Math.Max(.0001f, d.X * d.X + d.Y * d.Y), 0, 1);
        return (p - new SKPoint(a.X + t * d.X, a.Y + t * d.Y)).Length;
    }

    private static float EllipseRadius(SKRect r, SKPoint p)
    {
        float dx = (p.X - r.MidX) * 2 / Math.Max(.01f, r.Width);
        float dy = (p.Y - r.MidY) * 2 / Math.Max(.01f, r.Height);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    internal static bool Inside(Mark m, SKPoint p) => m.Tool switch
    {
        MarkTool.Rectangle => m.Bounds.Contains(p.X, p.Y),
        MarkTool.Ellipse => EllipseRadius(m.Bounds, p) <= 1,
        _ => false
    };

    internal static bool Hit(Mark m, SKPoint p, float tolerance)
    {
        var r = Box(m);
        var radius = tolerance + m.Width / 2;
        if (m.Tool == MarkTool.Arrow && (SegmentDistance(p, m.Points[^1], m.Wing(.52f)) <= radius ||
            SegmentDistance(p, m.Points[^1], m.Wing(-.52f)) <= radius)) return true;
        if (p.X < r.Left - radius || p.X > r.Right + radius || p.Y < r.Top - radius || p.Y > r.Bottom + radius) return false;
        switch (m.Tool)
        {
            case MarkTool.Text: return true;
            case MarkTool.Number: return (p - m.Points[0]).Length <= r.Width / 2 + tolerance;
            case MarkTool.Rectangle:
                return Math.Abs(p.X - r.MidX) >= r.Width / 2 - radius || Math.Abs(p.Y - r.MidY) >= r.Height / 2 - radius;
            case MarkTool.Ellipse:
                var outer = r;
                outer.Inflate(radius, radius);
                r.Inflate(-radius, -radius);
                return EllipseRadius(outer, p) <= 1 && (r.Width <= 0 || r.Height <= 0 || EllipseRadius(r, p) >= 1);
            default:
                if (m.Points.Length == 1) return (p - m.Points[0]).Length <= radius;
                for (int i = 1; i < m.Points.Length; i++)
                    if (SegmentDistance(p, m.Points[i-1], m.Points[i]) <= radius) return true;
                return false;
        }
    }

    internal static Mark Move(Mark m, SKPoint delta) =>
        m with { Points = Array.ConvertAll(m.Points, p => p + delta) };

    internal static Mark Resize(Mark m, int handle, SKPoint delta)
    {
        var corners = Handles(m);
        if (corners.Length == 2)
        {
            corners[handle] += delta;
            return m with { Points = corners };
        }
        var pivot = corners[(handle + 2) % 4];
        var v = corners[handle] - pivot;
        var next = v + delta;
        if (m.Tool is MarkTool.Text or MarkTool.Number)
        {
            // Scale uniformly around the opposite corner to preserve glyph proportions.
            var factor = (v.X * next.X + v.Y * next.Y) / Math.Max(.01f, v.X * v.X + v.Y * v.Y);
            var width = Math.Clamp(m.Width * factor, 1, 128);
            var resized = m with { Width = width };
            return Move(resized, pivot - Handles(resized)[(handle + 2) % 4]);
        }
        static float Ratio(float initial, float final) =>
            Math.Abs(initial) < .01f ? 1 : Math.Max(1 / Math.Abs(initial), final / initial);
        float sx = Ratio(v.X, next.X), sy = Ratio(v.Y, next.Y);
        return m with { Points = Array.ConvertAll(m.Points, p =>
            new SKPoint(pivot.X + (p.X - pivot.X) * sx, pivot.Y + (p.Y - pivot.Y) * sy)) };
    }
}
