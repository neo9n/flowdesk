using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using SkiaSharp;

namespace FlowDesk.Controls;

/// <summary>A day's sessions as pearls, bigger for longer ones. They drop in when the calendar opens.</summary>
public sealed class DayPearls : SkiaControl
{
    public static readonly StyledProperty<IReadOnlyList<int>?> MinutesProperty =
        AvaloniaProperty.Register<DayPearls, IReadOnlyList<int>?>(nameof(Minutes));
    public static readonly StyledProperty<int> OrderProperty = AvaloniaProperty.Register<DayPearls, int>(nameof(Order));

    private double _age;

    static DayPearls() => AffectsRender<DayPearls>(MinutesProperty);

    public IReadOnlyList<int>? Minutes { get => GetValue(MinutesProperty); set => SetValue(MinutesProperty, value); }
    /// <summary>Position in the calendar; later days drop a little later.</summary>
    public int Order { get => GetValue(OrderProperty); set => SetValue(OrderProperty, value); }

    protected override double Overflow => 24;

    protected override bool Tick(double seconds)
    {
        _age += seconds;
        return _age < 2.4;
    }

    protected override Action<SKCanvas> Capture()
    {
        const float gap = 2;
        float width = (float)Bounds.Width, height = (float)Bounds.Height;
        var sizes = (Minutes ?? []).Select(m => Math.Min(24, 6 + MathF.Sqrt(m) * 1.7f)).ToList();
        while (sizes.Count > 0 && Rows(sizes, width).Sum(r => r.Max() + gap) > height + gap)
        {
            // A very busy day: shrink the pearls until they fit.
            for (var i = 0; i < sizes.Count; i++) sizes[i] *= .85f;
        }

        var rows = Rows(sizes, width);
        var age = RollingTime.ReduceMotion ? 10 : _age;
        var order = Order;
        return canvas =>
        {
            var y = (height - rows.Sum(r => r.Max() + gap) + gap) / 2;
            var index = 0;
            foreach (var row in rows)
            {
                var x = (width - row.Sum(s => s + gap) + gap) / 2;
                var tall = row.Max();
                foreach (var size in row)
                {
                    var t = (float)Math.Clamp((age - order * .03 - index++ * .02) / .6, 0, 1);
                    var e = 1 - MathF.Pow(1 - t, 4);
                    if (t > 0) PearlArt.Stamp(canvas, PearlKind.Copper, x + size / 2, y + tall / 2 - 22 * (1 - e), size / 2 * (.4f + .6f * e), e);
                    x += size + gap;
                }

                y += tall + gap;
            }
        };

        static List<List<float>> Rows(List<float> sizes, float width)
        {
            var rows = new List<List<float>>();
            foreach (var size in sizes)
            {
                if (rows.Count == 0 || rows[^1].Sum(s => s + gap) + size > width) rows.Add(new List<float>());
                rows[^1].Add(size);
            }

            return rows;
        }
    }
}
