using System;
using System.Linq;
using Avalonia;
using Avalonia.Input;
using Avalonia.Threading;
using FlowDesk.Services;
using SkiaSharp;

namespace FlowDesk.Controls;

/// <summary>
/// The centrepiece. It runs at full frame rate only while something moves; between minutes it
/// redraws a few times a second, and not at all when the timer is stopped.
/// </summary>
public sealed class PearlTimepiece : SkiaControl
{
    private readonly DispatcherTimer _slow = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private double _shown, _lightX, _lightY, _aimX, _aimY;
    private PearlInput _input = new(true, false, 0, 1500, false);

    public PearlTimepiece()
    {
        Width = PearlArt.Width;
        Height = PearlArt.Height;
        _slow.Tick += (_, _) => { if (IsEffectivelyVisible) Animate(); };
        Sim.Clinked += speed => SoundEngine.Clink(speed);
        Sim.MinutePassed += () => SoundEngine.Play(Sound.Pearl);
        Sim.Turned += () => SoundEngine.Play(Sound.Turn);
    }

    public PearlSim Sim { get; } = new();

    /// <summary>Where the timepiece reads the timer from.</summary>
    public Func<PearlInput>? Source { get; set; }

    /// <summary>Frames drawn so far, so smoothness can be measured.</summary>
    public static long Frames { get; private set; }

    /// <summary>Call when the timer changes state, so the piece reacts at once.</summary>
    public void Refresh()
    {
        if (Source?.Invoke().Running == true) _slow.Start();
        else _slow.Stop();
        Animate();
    }

    protected override bool Tick(double seconds)
    {
        Frames++;
        _input = Source?.Invoke() ?? _input;
        Sim.Update(seconds, _input);

        var target = _input.Ready ? 0 : _input.Elapsed;
        _shown = Math.Min(_shown, _input.Duration);
        _shown += (target - _shown) * Pull(seconds, 5);
        if (Math.Abs(_shown - target) < .5) _shown = target;
        _lightX += (_aimX - _lightX) * Pull(seconds, 4);
        _lightY += (_aimY - _lightY) * Pull(seconds, 4);

        return !Sim.Asleep || Sim.Turning || _shown != target
               || Math.Abs(_aimX - _lightX) + Math.Abs(_aimY - _lightY) > .01;
    }

    private double Pull(double seconds, double speed) => Sim.ReduceMotion ? 1 : 1 - Math.Exp(-seconds * speed);

    protected override Action<SKCanvas> Capture()
    {
        double cos = Math.Cos(Sim.Angle), sin = Math.Sin(Sim.Angle);
        var next = Sim.Turning || _input.Ready
            ? null
            : Sim.Pearls.Where(p => p.Side < 0 && !p.Leaving && p.Passing == null).MaxBy(p => p.Y);
        var frame = new PearlFrame
        {
            Pearls = Sim.Pearls.Select(p => new PearlSpot(
                (float)(PearlArt.Cx + p.X * cos - p.Y * sin), (float)(PearlArt.Cy + p.X * sin + p.Y * cos),
                (float)(p.R * p.Size), p.Break, (float)p.Spent, p == next)).ToArray(),
            Angle = (float)Sim.Angle,
            Progress = (float)Math.Clamp(_shown / _input.Duration, 0, 1),
            MinuteFraction = (float)(_input.Elapsed % 60 / 60),
            LightX = (float)_lightX,
            LightY = (float)_lightY,
            Minutes = PearlSim.CountFor(_input.Duration),
            Ready = _input.Ready
        };
        return canvas => PearlArt.Paint(canvas, frame);
    }

    /// <summary>Moves the reflections with the pointer; -1..1 across the window.</summary>
    public void Light(double x, double y)
    {
        if (Sim.ReduceMotion) return;
        (_aimX, _aimY) = (x, y);
        Animate();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        if (Sim.Tap(at.X - PearlArt.Cx, at.Y - PearlArt.Cy)) Animate();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _slow.Stop();
    }
}
