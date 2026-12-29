using System;
using System.Collections.Generic;
using FlowDesk.Services;
using SkiaSharp;

namespace FlowDesk.Controls;

public enum PearlKind { Copper, Sapphire, Silver }

/// <summary>One drawn pearl, already placed in the 540 x 600 scene.</summary>
public readonly record struct PearlSpot(float X, float Y, float R, bool Break, float Spent, bool Next);

public sealed class PearlFrame
{
    public required PearlSpot[] Pearls { get; init; }
    public float Angle, Progress, MinuteFraction, LightX, LightY;
    public int Minutes;
    public bool Ready;
}

/// <summary>Paints the timepiece: metal ring, collar, glass globes and pearls. Render thread only.</summary>
public static class PearlArt
{
    public const float Width = 540, Height = 600, Cx = 266, Cy = 296;
    private const float Ring = 238, Globe = (float)PearlSim.Globe, Offset = (float)PearlSim.Offset;
    private const float Tau = MathF.PI * 2;

    private static readonly int[] SpriteSizes = { 160, 80, 40, 20 };
    private static readonly Dictionary<PearlKind, SKImage[]> Sprites = new()
    {
        [PearlKind.Copper] = Sprite("ffe2c8", "e9a076", "a4522f", "5a2413", C("ffc79c", .4)),
        [PearlKind.Sapphire] = Sprite("e6f3ff", "7fb2ec", "2f68b8", "173a75", C("bfe0ff", .4)),
        [PearlKind.Silver] = Sprite("ffffff", "eef3fa", "a9bbd4", "7088a9", C("ffdfe6", .53))
    };

    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear);
    private static readonly SKPaint Image = new() { IsAntialias = true };
    private static readonly SKPicture Frame = Record(PaintFrame);
    private static readonly SKPicture GlassBack = Record(PaintGlassBack);
    private static readonly SKPicture GlassRim = Record(PaintGlassRim);
    private static readonly SKPicture GlassLight = Record(PaintGlassLight);
    private static readonly SKPicture GlassGlint = Record(PaintGlassGlint);
    private static readonly SKPicture Collar = Record(PaintCollar);
    private static readonly SKPaint SpentEdge = Line(C("8ea9cb"), 7), SpentRing = Line(C("dfe9f6"), 4);
    private static readonly SKPaint MinuteArc = Line(C("fff6ec"), 2.4f);
    private static readonly SKPaint Fine = Line(C("a85f3c"), 1), Bold = Line(C("a85f3c"), 1.8f);
    private static readonly SKPaint FineSpent = Line(C("8aa3c4"), 1), BoldSpent = Line(C("8aa3c4"), 1.8f);
    private static readonly SKPaint PearlShadow = new()
    {
        IsAntialias = true,
        Shader = Radial(0, 0, .43f, 1, (0, C("23406e", .38)), (1, C("23406e", 0)))
    };

    public static SKColor C(string rgb, double alpha = 1) => SKColor.Parse(rgb).WithAlpha((byte)Math.Round(alpha * 255));

    public static void Paint(SKCanvas canvas, PearlFrame f)
    {
        canvas.DrawPicture(Frame);
        PaintProgress(canvas, f);

        float cos = MathF.Cos(f.Angle), sin = MathF.Sin(f.Angle);
        Span<SKPoint> globes = stackalloc SKPoint[]
        {
            new(Cx + Offset * sin, Cy - Offset * cos), new(Cx - Offset * sin, Cy + Offset * cos)
        };
        foreach (var g in globes) canvas.DrawPicture(GlassBack, g.X, g.Y);
        foreach (var p in f.Pearls) PaintPearl(canvas, p, f);
        foreach (var g in globes)
        {
            canvas.DrawPicture(GlassRim, g.X, g.Y);
            canvas.DrawPicture(GlassLight, g.X + f.LightX * 5, g.Y + f.LightY * 5);
            canvas.DrawPicture(GlassGlint, g.X + f.LightX * 3, g.Y + f.LightY * 3);
        }

        canvas.Save();
        canvas.Translate(Cx, Cy);
        canvas.RotateRadians(f.Angle);
        canvas.DrawPicture(Collar);
        canvas.Restore();
    }

    private static void PaintProgress(SKCanvas canvas, PearlFrame f)
    {
        var every = f.Minutes > 60 ? 15 : 5;
        for (var i = 0; i < f.Minutes; i++)
        {
            var a = (float)i / f.Minutes * Tau - MathF.PI / 2;
            float c = MathF.Cos(a), s = MathF.Sin(a), length = i % every == 0 ? 10 : 5;
            var spent = !f.Ready && i < f.Progress * f.Minutes;
            var paint = i % every == 0 ? (spent ? BoldSpent : Bold) : spent ? FineSpent : Fine;
            canvas.DrawLine(Cx + c * (Ring - 8), Cy + s * (Ring - 8), Cx + c * (Ring - 8 - length), Cy + s * (Ring - 8 - length), paint);
        }

        if (f.Ready || f.Progress <= .001f) return;
        var box = new SKRect(Cx - Ring, Cy - Ring, Cx + Ring, Cy + Ring);
        canvas.DrawArc(box, -90, f.Progress * 360, false, SpentEdge);
        canvas.DrawArc(box, -90, f.Progress * 360, false, SpentRing);
        var end = f.Progress * Tau - MathF.PI / 2;
        Stamp(canvas, PearlKind.Silver, Cx + MathF.Cos(end) * Ring, Cy + MathF.Sin(end) * Ring, 10, 1);
    }

    private static void PaintPearl(SKCanvas canvas, PearlSpot p, PearlFrame f)
    {
        if (p.R < .6f) return;
        canvas.Save();
        canvas.Translate(p.X + p.R * .14f, p.Y + p.R * .3f);
        canvas.Scale(p.R * 1.28f);
        canvas.DrawCircle(0, 0, 1, PearlShadow);
        canvas.Restore();

        if (p.Spent < .99f) Stamp(canvas, p.Break ? PearlKind.Sapphire : PearlKind.Copper, p.X, p.Y, p.R, 1);
        if (p.Spent > .01f) Stamp(canvas, PearlKind.Silver, p.X, p.Y, p.R, Math.Min(1, p.Spent));
        if (!p.Next || p.R < 5) return;
        var r = p.R - 2;
        canvas.DrawArc(new SKRect(p.X - r, p.Y - r, p.X + r, p.Y + r), -90, f.MinuteFraction * 360, false, MinuteArc);
    }

    /// <summary>Draws a ready-made pearl. Picking the nearest size keeps small ones crisp.</summary>
    public static void Stamp(SKCanvas canvas, PearlKind kind, float x, float y, float r, float alpha)
    {
        var pixels = r * 2 * Math.Abs(canvas.TotalMatrix.ScaleX);
        var pick = 0;
        while (pick < SpriteSizes.Length - 1 && SpriteSizes[pick + 1] >= pixels) pick++;
        Image.Color = SKColors.White.WithAlpha((byte)(Math.Clamp(alpha, 0, 1) * 255));
        canvas.DrawImage(Sprites[kind][pick], new SKRect(x - r, y - r, x + r, y + r), Smooth, Image);
    }

    private static SKImage[] Sprite(string high, string mid, string low, string rim, SKColor glow)
    {
        var images = new SKImage[SpriteSizes.Length];
        for (var i = 0; i < images.Length; i++)
        {
            var size = SpriteSizes[i];
            using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
            var canvas = surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(size / 160f);
            using var circle = new SKPath();
            circle.AddCircle(80, 80, 78);

            void Layer(SKShader shader)
            {
                using var paint = new SKPaint { IsAntialias = true, Shader = shader };
                canvas.DrawPath(circle, paint);
                shader.Dispose();
            }

            Layer(SKShader.CreateTwoPointConicalGradient(new(58, 50), 4, new(84, 88), 84,
                new[] { C(high), C(mid), C(low), C(rim) }, new[] { 0, .42f, .82f, 1 }, SKShaderTileMode.Clamp));
            Layer(Radial(98, 118, 2, 52, (0, glow), (1, glow.WithAlpha(0))));
            Layer(Radial(80, 80, 60, 79, (0, C("ffffff", 0)), (.8f, C("ffffff", 0)), (1, C("ffffff", .25))));
            Layer(Radial(56, 46, 0, 26, (0, C("ffffff", .93)), (.35f, C("ffffff", .6)), (1, C("ffffff", 0))));
            using var spot = new SKPaint { IsAntialias = true, Color = C("ffffff", .82) };
            canvas.RotateDegrees(-34, 53, 42);
            canvas.DrawOval(53, 42, 10, 6.5f, spot);
            images[i] = surface.Snapshot();
        }

        return images;
    }

    private static void PaintFrame(SKCanvas canvas)
    {
        // Hairlines tie each globe to its number on the right.
        foreach (var (y, k) in new[] { (-110f, 0f), (82f, 28f) })
        {
            var x = Cx + MathF.Sqrt(Globe * Globe - k * k) + 6;
            using var leader = Line(SKColors.White, 1);
            leader.Shader = SKShader.CreateLinearGradient(new(x, 0), new(536, 0),
                new[] { C("6f93bf", 0), C("6f93bf", .75), C("6f93bf", .75) }, new[] { 0, .3f, 1 }, SKShaderTileMode.Clamp);
            canvas.DrawLine(x, Cy + y, 536, Cy + y, leader);
        }

        using var shadow = Line(C("2f558a", .15), 8);
        canvas.DrawCircle(Cx + 3, Cy + 8, Ring, shadow);
        using var ring = Line(SKColors.White, 5);
        ring.Shader = Metal(Cx - Ring, Cy - Ring, Cx + Ring, Cy + Ring);
        canvas.DrawCircle(Cx, Cy, Ring, ring);

        using var axleShadow = new SKPaint { IsAntialias = true, Color = C("2f558a", .13) };
        canvas.DrawRect(Cx - Ring + 4, Cy + 6, Ring * 2 - 8, 4, axleShadow);
        using var axle = new SKPaint { IsAntialias = true, Shader = Metal(0, Cy - 3, 0, Cy + 3) };
        canvas.DrawRect(Cx - Ring + 2, Cy - 2.5f, Ring * 2 - 4, 5, axle);
        foreach (var side in new[] { -1, 1 })
        {
            using var pin = new SKPaint { IsAntialias = true, Shader = Metal(Cx + side * Ring - 7, Cy - 9, Cx + side * Ring + 7, Cy + 9) };
            canvas.DrawCircle(Cx + side * Ring, Cy, 8, pin);
        }
    }

    // The glass pieces are recorded around (0, 0), the centre of a globe.
    private static void PaintGlassBack(SKCanvas canvas)
    {
        void Disc(float r, SKShader shader)
        {
            using var paint = new SKPaint { IsAntialias = true, Shader = shader };
            canvas.DrawCircle(0, 0, r, paint);
        }

        Disc(Globe * 1.5f, Radial(8, 22, Globe * .7f, Globe * 1.16f, (0, C("3a68a8", 0)), (.5f, C("3a68a8", .22)), (1, C("3a68a8", 0))));
        Disc(Globe, Radial(0, 0, Globe * .2f, Globe, (0, C("e9f3fe", .44)), (.7f, C("d3e5f8", .5)), (.92f, C("a9c9ec", .56)), (1, C("dcebfb", .69))));
        Disc(Globe - 1, Radial(20, Globe * .72f, 2, Globe * .62f, (0, C("fff6ee", .72)), (1, C("fff6ee", 0))));
    }

    private static void PaintGlassRim(SKCanvas canvas)
    {
        using var rim = Line(SKColors.White, 1.6f);
        rim.Shader = SKShader.CreateLinearGradient(new(-Globe, -Globe), new(Globe, Globe),
            new[] { C("8fb2db"), C("6d95c6", .69), C("7ea3d0", .56), C("5f89bd") }, new[] { 0, .35f, .62f, 1 }, SKShaderTileMode.Clamp);
        canvas.DrawCircle(0, 0, Globe - .8f, rim);
    }

    private static void PaintGlassLight(SKCanvas canvas)
    {
        using var shape = new SKPath();
        float outer = Globe - 11, inner = Globe - 31;
        shape.AddArc(new SKRect(-outer, -outer, outer, outer), 191, 65);
        shape.ArcTo(new SKRect(6 - inner, 7 - inner, 6 + inner, 7 + inner), 252, -58, false);
        shape.Close();
        using var light = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateLinearGradient(new(-70, -90), new(-20, -10), new[] { C("ffffff", .9), C("ffffff", .19) }, SKShaderTileMode.Clamp)
        };
        canvas.DrawPath(shape, light);
    }

    private static void PaintGlassGlint(SKCanvas canvas)
    {
        using var wide = Line(C("ffffff", .82), 3);
        using var thin = Line(C("ffffff", .56), 1.5f);
        float a = Globe - 10, b = Globe - 17;
        canvas.DrawArc(new SKRect(-a, -a, a, a), 22, 43, false, wide);
        canvas.DrawArc(new SKRect(-b, -b, b, b), 29, 25, false, thin);
    }

    private static void PaintCollar(SKCanvas canvas)
    {
        const float w = 36;
        using var shadow = new SKPaint { IsAntialias = true, Color = C("2f558a", .25) };
        canvas.DrawRoundRect(-w + 2, -9, w * 2, 26, 9, 9, shadow);
        foreach (var (half, height, corner) in new[] { (w, 12f, 6f), (w - 7, 20f, 4f) })
        {
            using var band = new SKPaint
            {
                IsAntialias = true,
                Shader = SKShader.CreateLinearGradient(new(-half, 0), new(half, 0),
                    new[] { C("5e2d1b"), C("d58b62"), C("fff0e2"), C("c67b53"), C("8f4c2f"), C("eab38f"), C("5e2d1b") },
                    new[] { 0, .14f, .3f, .42f, .7f, .88f, 1 }, SKShaderTileMode.Clamp)
            };
            canvas.DrawRoundRect(-half, -height / 2, half * 2, height, corner, corner, band);
        }

        using var groove = new SKPaint { Color = C("4a2010", .67) };
        canvas.DrawRect(-w + 7, -4.5f, w * 2 - 14, 1, groove);
        canvas.DrawRect(-w + 7, 3.5f, w * 2 - 14, 1, groove);
    }

    private static SKPicture Record(Action<SKCanvas> paint)
    {
        using var recorder = new SKPictureRecorder();
        paint(recorder.BeginRecording(new SKRect(-600, -600, 1200, 1200)));
        return recorder.EndRecording();
    }

    private static SKPaint Line(SKColor color, float width) => new()
    {
        IsAntialias = true, Color = color, StrokeWidth = width, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round
    };

    // A radial gradient whose first stop sits at the inner radius, like a canvas gradient on the web.
    private static SKShader Radial(float x, float y, float inner, float outer, params (float At, SKColor Color)[] stops) =>
        SKShader.CreateRadialGradient(new(x, y), outer, Array.ConvertAll(stops, s => s.Color),
            Array.ConvertAll(stops, s => (inner + (outer - inner) * s.At) / outer), SKShaderTileMode.Clamp);

    private static SKShader Metal(float x0, float y0, float x1, float y1) =>
        SKShader.CreateLinearGradient(new(x0, y0), new(x1, y1),
            new[] { C("7c4229"), C("f7cfae"), C("b56e48"), C("ffe9d6"), C("a65f3b"), C("5e2d1b") },
            new[] { 0, .18f, .34f, .55f, .72f, 1 }, SKShaderTileMode.Clamp);
}
