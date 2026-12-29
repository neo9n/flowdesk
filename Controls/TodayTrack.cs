using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace FlowDesk.Controls;

/// <summary>Today's sessions laid end to end against the daily goal, with the current one growing.</summary>
public sealed class TodayTrack : Control
{
    public static readonly StyledProperty<IReadOnlyList<int>?> SessionsProperty =
        AvaloniaProperty.Register<TodayTrack, IReadOnlyList<int>?>(nameof(Sessions));
    public static readonly StyledProperty<double> LiveProperty = AvaloniaProperty.Register<TodayTrack, double>(nameof(Live));
    public static readonly StyledProperty<int> GoalProperty = AvaloniaProperty.Register<TodayTrack, int>(nameof(Goal), 120);

    private static readonly IBrush Rest = new SolidColorBrush(Color.Parse("#1C12294A")).ToImmutable();
    private static readonly IBrush Done = new SolidColorBrush(Color.Parse("#5F86BA")).ToImmutable();
    private static readonly IBrush Now = new SolidColorBrush(Color.Parse("#D98B60")).ToImmutable();

    static TodayTrack() => AffectsRender<TodayTrack>(SessionsProperty, LiveProperty, GoalProperty);

    public IReadOnlyList<int>? Sessions { get => GetValue(SessionsProperty); set => SetValue(SessionsProperty, value); }
    /// <summary>Minutes of the session in progress.</summary>
    public double Live { get => GetValue(LiveProperty); set => SetValue(LiveProperty, value); }
    public int Goal { get => GetValue(GoalProperty); set => SetValue(GoalProperty, value); }

    public override void Render(DrawingContext context)
    {
        double width = Bounds.Width, height = Bounds.Height;
        using var clip = context.PushClip(new RoundedRect(new Rect(Bounds.Size), 4));
        context.FillRectangle(Rest, new Rect(Bounds.Size));
        var sessions = Sessions ?? [];
        var scale = width / Math.Max(1, Math.Max(Goal, sessions.Sum() + Live));
        double x = 0;
        foreach (var minutes in sessions)
        {
            context.FillRectangle(Done, new Rect(x, 0, Math.Max(1, minutes * scale - 3), height), 3);
            x += minutes * scale;
        }

        if (Live > 0) context.FillRectangle(Now, new Rect(x, 0, Live * scale, height), 3);
    }
}
