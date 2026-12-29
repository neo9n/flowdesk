using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace FlowDesk.Controls;

/// <summary>
/// Base for controls drawn directly with Skia. Drawing happens on the render thread, so
/// <see cref="Capture"/> hands over an immutable snapshot of what to draw.
/// </summary>
public abstract class SkiaControl : Control
{
    private bool _looping;
    private TimeSpan? _last;

    /// <summary>Returns the drawing for the current state. It must not touch the control later.</summary>
    protected abstract Action<SKCanvas> Capture();

    /// <summary>Advances the animation; returns false when it can stop until the next <see cref="Animate"/>.</summary>
    protected abstract bool Tick(double seconds);

    /// <summary>Starts the animation loop if it isn't already running.</summary>
    protected void Animate()
    {
        if (_looping || TopLevel.GetTopLevel(this) is not { } top) return;
        _looping = true;
        _last = null;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan time)
    {
        var seconds = _last is { } last ? Math.Clamp((time - last).TotalSeconds, 0, .05) : 1.0 / 60;
        _last = time;
        var more = Tick(seconds);
        InvalidateVisual();
        if (more && TopLevel.GetTopLevel(this) is { } top) top.RequestAnimationFrame(OnFrame);
        else _looping = false;
    }

    public override void Render(DrawingContext context) =>
        context.Custom(new Operation(new Rect(Bounds.Size).Inflate(Overflow), Capture()));

    /// <summary>How far the drawing may reach outside the control's own box.</summary>
    protected virtual double Overflow => 0;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Animate();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _looping = false;
    }

    private sealed class Operation(Rect bounds, Action<SKCanvas> draw) : ICustomDrawOperation
    {
        public Rect Bounds { get; } = bounds;
        public bool HitTest(Point p) => Bounds.Contains(p);
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            lease.SkCanvas.Save();
            draw(lease.SkCanvas);
            lease.SkCanvas.Restore();
        }
    }
}
