using System;
using System.Diagnostics;
using System.Threading;
using FlowDesk.Models;

namespace FlowDesk.Services;

public enum TimerPhase
{
    Idle,
    Work,
    Break
}

public sealed class SessionCompletedEventArgs : EventArgs
{
    public required SessionRecord Session { get; init; }
}

/// <summary>
/// Wall-clock accurate focus timer. The clock runs on a thread-pool timer and a
/// Stopwatch, so it keeps counting while the window is minimized or the UI thread
/// is busy. UI code subscribes to the events and marshals to the dispatcher.
/// </summary>
public sealed class FocusTimerEngine : IDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(200);

    private readonly System.Threading.Timer _timer;
    private readonly object _gate = new();
    private readonly Stopwatch _stopwatch = new();

    private TimeSpan _elapsedBeforePause = TimeSpan.Zero;
    private TimeSpan _phaseDuration = TimeSpan.FromMinutes(25);
    private string _taskName = "";
    private bool _disposed;
    private DateTime _startedAt;

    public FocusTimerEngine()
    {
        _timer = new System.Threading.Timer(OnTick, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public TimerPhase Phase { get; private set; } = TimerPhase.Idle;
    public bool IsRunning { get; private set; }
    public bool BreaksEnabled { get; set; } = true;
    private TimeSpan _workDuration = TimeSpan.FromMinutes(25);

    public TimeSpan WorkDuration
    {
        get => _workDuration;
        set
        {
            _workDuration = value;
            lock (_gate)
            {
                if (Phase == TimerPhase.Idle) _phaseDuration = value;
            }
        }
    }
    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromMinutes(5);
    public string TaskName
    {
        get => _taskName;
        set => _taskName = value ?? "";
    }

    public TimeSpan Remaining
    {
        get
        {
            lock (_gate)
            {
                return ComputeRemaining();
            }
        }
    }


    public TimeSpan CurrentPhaseDuration
    {
        get
        {
            lock (_gate)
            {
                return _phaseDuration;
            }
        }
    }

    public TimeSpan Elapsed
    {
        get
        {
            lock (_gate)
            {
                return Phase == TimerPhase.Idle ? TimeSpan.Zero : _phaseDuration - ComputeRemaining();
            }
        }
    }

    public DateTime StartedAt
    {
        get { lock (_gate) return _startedAt; }
    }

    public event EventHandler? StateChanged;
    public event EventHandler? Tick;
    public event EventHandler<SessionCompletedEventArgs>? SessionCompleted;

    public void Start()
    {
        lock (_gate)
        {
            if (Phase == TimerPhase.Idle && WorkDuration <= TimeSpan.Zero)
            {
                return;
            }

            if (Phase == TimerPhase.Idle)
            {
                _phaseDuration = WorkDuration;
                Phase = TimerPhase.Work;
                _elapsedBeforePause = TimeSpan.Zero;
            }

            if (IsRunning) return;

            if (Phase == TimerPhase.Work && _elapsedBeforePause == TimeSpan.Zero) _startedAt = DateTime.Now;
            _stopwatch.Restart();
            IsRunning = true;
            _timer.Change(TickInterval, TickInterval);
        }

        RaiseStateChanged();
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (!IsRunning) return;
            _elapsedBeforePause += _stopwatch.Elapsed;
            _stopwatch.Reset();
            IsRunning = false;
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        RaiseStateChanged();
    }

    public void Toggle()
    {
        if (IsRunning) Pause();
        else Start();
    }

    public void Reset()
    {
        lock (_gate)
        {
            _stopwatch.Reset();
            _elapsedBeforePause = TimeSpan.Zero;
            IsRunning = false;
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            Phase = TimerPhase.Idle;
            _phaseDuration = WorkDuration;
        }

        RaiseStateChanged();
    }

    /// <summary>
    /// Ends a focus session before its time and returns to idle. Returns what was done so far,
    /// or null when less than a minute has passed or no focus session is open.
    /// </summary>
    public SessionRecord? StopEarly()
    {
        SessionRecord? partial = null;
        lock (_gate)
        {
            var minutes = (int)ElapsedInPhaseTotal().TotalMinutes;
            if (Phase == TimerPhase.Work && minutes >= 1)
            {
                partial = Record(minutes);
                partial.StoppedEarly = true;
            }
        }

        Reset();
        return partial;
    }

    /// <summary>Reopens an unfinished focus session, paused where it was left.</summary>
    public void Restore(TimeSpan duration, TimeSpan elapsed, DateTime startedAt)
    {
        lock (_gate)
        {
            if (Phase != TimerPhase.Idle || duration <= TimeSpan.Zero || elapsed < TimeSpan.Zero || elapsed >= duration) return;
            Phase = TimerPhase.Work;
            _phaseDuration = duration;
            _elapsedBeforePause = elapsed;
            _startedAt = startedAt;
        }

        RaiseStateChanged();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Dispose();
        _stopwatch.Stop();
    }

    private TimeSpan ComputeRemaining()
    {
        if (Phase == TimerPhase.Idle) return _phaseDuration;

        var elapsed = _elapsedBeforePause;
        if (IsRunning) elapsed += _stopwatch.Elapsed;

        var remaining = _phaseDuration - elapsed;
        return remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
    }

    private void OnTick(object? state)
    {
        bool completed = false;
        lock (_gate)
        {
            if (!IsRunning || _disposed) return;

            var remaining = ComputeRemaining();
            if (remaining > TimeSpan.Zero)
            {
                Tick?.Invoke(this, EventArgs.Empty);
                return;
            }

            completed = true;
            CompletePhaseLocked();
        }

        if (completed)
        {
            RaiseStateChanged();
        }
    }

    private void CompletePhaseLocked()
    {
        if (Phase == TimerPhase.Work)
        {
            var actual = ElapsedInPhaseTotal();
            var session = Record(Math.Max(1, (int)Math.Round(actual.TotalMinutes)));
            _stopwatch.Reset();
            _elapsedBeforePause = TimeSpan.Zero;

            if (BreaksEnabled)
            {
                Phase = TimerPhase.Break;
                _phaseDuration = BreakDuration;
                _stopwatch.Restart();
            }
            else
            {
                Phase = TimerPhase.Idle;
                _phaseDuration = WorkDuration;
                IsRunning = false;
                _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }

            SessionCompleted?.Invoke(this, new SessionCompletedEventArgs { Session = session });
            return;
        }

        if (Phase == TimerPhase.Break)
        {
            _stopwatch.Reset();
            _elapsedBeforePause = TimeSpan.Zero;
            Phase = TimerPhase.Work;
            _phaseDuration = WorkDuration;
            IsRunning = false;
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }
    }

    private SessionRecord Record(int minutes) => new()
    {
        TaskName = string.IsNullOrWhiteSpace(_taskName) ? "Focus session" : _taskName.Trim(),
        PlannedMinutes = Math.Max(1, (int)Math.Round(_phaseDuration.TotalMinutes)),
        ActualMinutes = minutes,
        StartedAt = _startedAt,
        CompletedAt = DateTime.Now
    };

    private TimeSpan ElapsedInPhaseTotal()
    {
        var elapsed = _elapsedBeforePause;
        if (IsRunning) elapsed += _stopwatch.Elapsed;
        return elapsed;
    }

    private void RaiseStateChanged()
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
