using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using SkiaSharp;

namespace FlowDesk.Controls;

/// <summary>A clock face whose digits roll softly from one value to the next.</summary>
public sealed class RollingTime : SkiaControl
{
    public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<RollingTime, string>(nameof(Text), "");
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<RollingTime, double>(nameof(Size), 94);
    public static readonly StyledProperty<Color> InkProperty = AvaloniaProperty.Register<RollingTime, Color>(nameof(Ink), Colors.Black);
    public static bool ReduceMotion { get; set; }

    private const float Digit = .62f, Colon = .28f;
    private static readonly SKTypeface Face = SKTypeface.FromStream(AssetLoader.Open(new Uri("avares://FlowDesk/Assets/Fonts/Manrope-Light.ttf")));

    private readonly List<Cell> _cells = new();

    private struct Cell
    {
        public char Now, Before;
        public double Age;
    }

    static RollingTime()
    {
        AffectsMeasure<RollingTime>(TextProperty, SizeProperty);
        TextProperty.Changed.AddClassHandler<RollingTime>((c, e) => c.OnText((string?)e.OldValue ?? "", (string?)e.NewValue ?? ""));
    }

    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public Color Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }

    protected override double Overflow => 12;

    protected override Size MeasureOverride(Size available)
    {
        double width = 0;
        foreach (var c in Text) width += (c == ':' ? Colon : Digit) * Size;
        return new Size(width, Size * 1.08);
    }

    private void OnText(string before, string now)
    {
        // Line the two values up from the right, so 100:00 -> 99:59 rolls the matching places.
        var cells = new List<Cell>();
        for (var i = 0; i < now.Length; i++)
        {
            var old = i - now.Length + before.Length;
            var was = old >= 0 && old < before.Length ? before[old] : ' ';
            var previous = i - now.Length + _cells.Count;
            cells.Add(was != now[i] && !ReduceMotion
                ? new Cell { Now = now[i], Before = was, Age = 0 }
                : new Cell { Now = now[i], Before = ' ', Age = previous >= 0 && was == now[i] ? _cells[previous].Age : 1 });
        }

        _cells.Clear();
        _cells.AddRange(cells);
        Animate();
    }

    protected override bool Tick(double seconds)
    {
        var moving = false;
        for (var i = 0; i < _cells.Count; i++)
        {
            var cell = _cells[i];
            cell.Age = Math.Min(1, cell.Age + seconds / .48);
            moving |= cell.Age < 1;
            _cells[i] = cell;
        }

        return moving;
    }

    protected override Action<SKCanvas> Capture()
    {
        var cells = _cells.ToArray();
        var size = (float)Size;
        var ink = new SKColor(Ink.R, Ink.G, Ink.B, Ink.A);
        var middle = (float)Bounds.Height / 2;
        return canvas =>
        {
            using var font = new SKFont(Face, size) { Subpixel = true, Edging = SKFontEdging.Antialias };
            var baseline = middle + font.Metrics.CapHeight / 2;
            float x = 0;
            foreach (var cell in cells)
            {
                var width = (cell.Now == ':' ? Colon : Digit) * size;
                var centre = x + width / 2;
                var y = cell.Now == ':' ? baseline - size * .05f : baseline;
                x += width;
                var e = 1 - MathF.Pow(1 - (float)cell.Age, 4);
                var leave = Math.Min(1, (float)cell.Age * 1.6f);
                if (leave < 1 && cell.Before != ' ') Glyph(cell.Before, centre, y - size * .32f * leave, 1 - leave, leave);
                Glyph(cell.Now, centre, y + size * .32f * (1 - e), e, 1 - e);
            }

            void Glyph(char c, float at, float y, float alpha, float blur)
            {
                using var paint = new SKPaint { IsAntialias = true, Color = ink.WithAlpha((byte)(alpha * 255)) };
                if (blur > .03f) paint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blur * size * .06f);
                canvas.DrawText(c.ToString(), at, y, SKTextAlign.Center, font, paint);
            }
        };
    }
}
