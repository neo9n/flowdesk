using System;
using Avalonia;
using SkiaSharp;

namespace FlowDesk.Controls;

/// <summary>A single small pearl, used as a legend mark.</summary>
public sealed class PearlDot : SkiaControl
{
    public static readonly StyledProperty<PearlKind> KindProperty = AvaloniaProperty.Register<PearlDot, PearlKind>(nameof(Kind));

    static PearlDot() => AffectsRender<PearlDot>(KindProperty);

    public PearlKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }

    protected override bool Tick(double seconds) => false;

    protected override Action<SKCanvas> Capture()
    {
        var (kind, r) = (Kind, (float)Bounds.Width / 2);
        return canvas => PearlArt.Stamp(canvas, kind, r, r, r, 1);
    }
}
