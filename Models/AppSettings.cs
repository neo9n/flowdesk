using System;

namespace FlowDesk.Models;

public sealed class AppSettings
{
    public int WorkMinutes { get; set; } = 25;
    public int BreakMinutes { get; set; } = 5;
    public int GoalMinutes { get; set; } = 120;
    public bool SessionSounds { get; set; } = true;
    public bool ClickSounds { get; set; } = true;
    /// <summary>Sounds in the middle of a session: pearls each minute and the last-minute cue. Off by default, so focus stays silent. (1.0.0 stored this as PearlSounds, on.)</summary>
    public bool FocusSounds { get; set; }
    public double Volume { get; set; } = 0.6;
    public bool AlwaysOnTop { get; set; }
    public bool ReduceMotion { get; set; }
    /// <summary>Look for a new version when the app opens.</summary>
    public bool UpdateChecks { get; set; } = true;
    public int? MiniX { get; set; }
    public int? MiniY { get; set; }

    /// <summary>A hand-edited or damaged file must never give the timer impossible values.</summary>
    public AppSettings Clean()
    {
        WorkMinutes = Math.Clamp(WorkMinutes, 1, 180);
        BreakMinutes = Math.Clamp(BreakMinutes, 1, 60);
        GoalMinutes = Math.Clamp(GoalMinutes, 1, 1440);
        Volume = double.IsFinite(Volume) ? Math.Clamp(Volume, 0, 1) : 0.6;
        return this;
    }
}

/// <summary>A focus session that has started but not finished, so it survives a restart.</summary>
public sealed class UnfinishedSession
{
    public string TaskName { get; set; } = "";
    public double PlannedSeconds { get; set; }
    public double ElapsedSeconds { get; set; }
    public DateTime StartedAt { get; set; }
}
