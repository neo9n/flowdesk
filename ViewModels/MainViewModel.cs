using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowDesk.Controls;
using FlowDesk.Models;
using FlowDesk.Services;

namespace FlowDesk.ViewModels;

public enum OpenPanel { None, History, Settings }

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private const int CalendarDays = 35;
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    private readonly FocusTimerEngine _engine = new();
    private readonly SessionStore _store;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly DispatcherTimer _clearTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private TimerPhase _lastPhase = TimerPhase.Idle;
    private double _lastRemaining;
    private DateTime _today = DateTime.Today;
    private DateTime _selectedDay = DateTime.Today;
    private DateTime _savedUnfinished;
    private SessionRecord? _deleted;
    private string? _note;

    [ObservableProperty] private string _taskName = "";
    [ObservableProperty] private string _timeText = "";
    [ObservableProperty] private string _spentText = "0:00";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _primaryText = "Start focus";
    [ObservableProperty] private string _secondaryText = "End session";
    [ObservableProperty] private string _miniText = "";
    [ObservableProperty] private bool _isReady = true;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isBreak;
    [ObservableProperty] private double _timeSize = 94;
    [ObservableProperty] private double _liveMinutes;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private PearlKind _leftKind = PearlKind.Copper;

    [ObservableProperty] private int _workMinutes;
    [ObservableProperty] private int _breakMinutes;
    [ObservableProperty] private int _goalMinutes;
    [ObservableProperty] private string _customWork = "";
    [ObservableProperty] private string _customBreak = "";
    [ObservableProperty] private bool _sessionSounds;
    [ObservableProperty] private bool _clickSounds;
    [ObservableProperty] private bool _focusSounds;
    [ObservableProperty] private double _volume;
    [ObservableProperty] private bool _alwaysOnTop;
    [ObservableProperty] private bool _reduceMotion;

    [ObservableProperty] private OpenPanel _panel;
    [ObservableProperty] private bool _isLengthOpen;
    [ObservableProperty] private bool _isRecentOpen;

    [ObservableProperty] private string _todayText = "";
    [ObservableProperty] private string _goalText = "";
    [ObservableProperty] private IReadOnlyList<int> _todaySessions = [];
    [ObservableProperty] private string _summaryText = "";
    [ObservableProperty] private string _dayTitle = "";
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private bool _canClearToday;
    [ObservableProperty] private string _clearText = "Clear today";
    [ObservableProperty] private bool _canUndo;
    [ObservableProperty] private string? _problem;

    public MainViewModel(SessionStore? store = null)
    {
        _store = store ?? new SessionStore();
        _settings = _store.LoadSettings();
        WorkMinutes = _settings.WorkMinutes;
        BreakMinutes = _settings.BreakMinutes;
        GoalMinutes = _settings.GoalMinutes;
        SessionSounds = _settings.SessionSounds;
        ClickSounds = _settings.ClickSounds;
        FocusSounds = _settings.FocusSounds;
        Volume = _settings.Volume * 100;
        AlwaysOnTop = _settings.AlwaysOnTop;
        ReduceMotion = _settings.ReduceMotion;
        UpdateChecks = _settings.UpdateChecks;
        ApplySettings();
        PropertyChanged += (_, e) => { if (SettingNames.Contains(e.PropertyName)) SaveSettings(); };

        _engine.StateChanged += (_, _) => Dispatcher.UIThread.Post(OnStateChanged);
        _engine.Tick += (_, _) => Dispatcher.UIThread.Post(RefreshClock);
        _engine.SessionCompleted += (_, e) => Dispatcher.UIThread.Post(() => OnCompleted(e.Session));
        _undoTimer.Tick += (_, _) => ForgetDeleted();
        _clearTimer.Tick += (_, _) => DisarmClear();

        if (_store.LoadUnfinished() is { } unfinished)
        {
            TaskName = unfinished.TaskName;
            _note = "Picked up where you left off";
            _engine.Restore(TimeSpan.FromSeconds(unfinished.PlannedSeconds), TimeSpan.FromSeconds(unfinished.ElapsedSeconds), unfinished.StartedAt);
            _lastPhase = _engine.Phase;
        }

        RefreshHistory();
        RefreshClock();
    }

    private static readonly HashSet<string?> SettingNames =
    [
        nameof(WorkMinutes), nameof(BreakMinutes), nameof(GoalMinutes), nameof(SessionSounds), nameof(ClickSounds),
        nameof(FocusSounds), nameof(Volume), nameof(AlwaysOnTop), nameof(ReduceMotion), nameof(UpdateChecks)
    ];

    /// <summary>Raised on the UI thread when the timer starts, stops or changes phase or length.</summary>
    public event Action? TimerChanged;

    public ObservableCollection<DayCell> Days { get; } = new();
    public ObservableCollection<SessionRow> DaySessions { get; } = new();
    public ObservableCollection<TaskTotal> TaskTotals { get; } = new();
    public ObservableCollection<string> RecentTasks { get; } = new();
    public AppSettings Settings => _settings;
    public string DataFolder => SessionStore.DefaultFolder;
    public string Csv() => _store.ToCsv();

    // After a break the engine waits in a paused, untouched focus phase. To the user that is simply "ready".
    private bool Ready => _engine.Phase == TimerPhase.Idle
                          || (_engine.Phase == TimerPhase.Work && !_engine.IsRunning && _engine.Elapsed == TimeSpan.Zero);

    /// <summary>The timer as the timepiece sees it, read fresh for every frame.</summary>
    public PearlInput Read()
    {
        var ready = Ready;
        return new PearlInput(ready, _engine.Phase == TimerPhase.Break, _engine.Elapsed.TotalSeconds,
            Math.Max(1, (ready ? _engine.WorkDuration : _engine.CurrentPhaseDuration).TotalSeconds), _engine.IsRunning);
    }

    // ---- timer ----

    [RelayCommand]
    private void Toggle()
    {
        ClosePopups();
        if (!_engine.IsRunning) _note = null;
        _engine.Toggle();
        SoundEngine.Play(_engine.IsRunning ? Sound.Start : Sound.Pause);
        SaveUnfinished();
    }

    /// <summary>Ends a focus session early, keeping the minutes done, or skips a break.</summary>
    [RelayCommand]
    private void End()
    {
        var done = _engine.StopEarly();
        _store.ClearUnfinished();
        _note = done == null ? null : $"Stopped early. {done.ActualMinutes} min saved.";
        if (done != null) AddSession(done);
        SoundEngine.Play(Sound.Pause);
    }

    private void OnStateChanged()
    {
        var phase = _engine.Phase;
        if (_lastPhase == TimerPhase.Break && phase == TimerPhase.Work && !_engine.IsRunning)
        {
            _note = "Break over. Ready when you are.";
            SoundEngine.Play(Sound.BreakOver);
            _lastPhase = TimerPhase.Idle;
            _engine.Reset();
            return;
        }

        _lastPhase = phase;
        RefreshClock();
        TimerChanged?.Invoke();
    }

    private void OnCompleted(SessionRecord session)
    {
        _store.ClearUnfinished();
        _note = $"{session.ActualMinutes} min logged. Take a break.";
        SoundEngine.Play(Sound.SessionDone);
        AddSession(session);
        RefreshClock();
    }

    private void AddSession(SessionRecord session)
    {
        _store.Add(session);
        RefreshHistory();
    }

    private void RefreshClock()
    {
        if (_today != DateTime.Today)
        {
            if (_selectedDay == _today) _selectedDay = DateTime.Today;
            _today = DateTime.Today;
            RefreshHistory();
        }

        var now = Read();
        IsReady = now.Ready;
        IsRunning = now.Running;
        IsBreak = now.Break;
        LeftKind = now.Break ? PearlKind.Sapphire : PearlKind.Copper;

        var elapsed = now.Ready ? 0 : now.Elapsed;
        var total = (int)Math.Round(now.Duration);
        var left = Math.Clamp((int)Math.Ceiling(now.Duration - elapsed - 1e-6), 0, total);
        TimeText = $"{left / 60:00}:{left % 60:00}";
        SpentText = $"{(total - left) / 60}:{(total - left) % 60:00}";
        TimeSize = left >= 6000 ? 78 : 94;
        Progress = Math.Clamp(elapsed / now.Duration, 0, 1);
        LiveMinutes = !now.Ready && !now.Break ? elapsed / 60 : 0;

        PrimaryText = now.Ready ? "Start focus" : now.Running ? "Pause" : "Resume";
        if (!now.Ready) SecondaryText = now.Break ? "Skip break" : "End session";
        StatusText = now.Ready ? _note ?? $"{BreakMinutes} min break after"
            : now.Break ? now.Running ? _note ?? "Break" : "Break paused"
            : now.Running ? "Focusing" : _note ?? "Paused";
        MiniText = now.Break ? "Break" : string.IsNullOrWhiteSpace(TaskName) ? "Focus session" : TaskName;

        var remaining = now.Duration - elapsed;
        if (now is { Running: true, Break: false, Duration: > 120 } && _lastRemaining > 60 && remaining <= 60) SoundEngine.Play(Sound.OneMinuteLeft);
        _lastRemaining = now is { Ready: false, Break: false } ? remaining : 0;
        if (now.Running && (DateTime.UtcNow - _savedUnfinished).TotalSeconds > 15) SaveUnfinished();
    }

    /// <summary>Remembers an open focus session so that closing the app, or a crash, doesn't lose it.</summary>
    public void SaveUnfinished()
    {
        _savedUnfinished = DateTime.UtcNow;
        if (_engine.Phase != TimerPhase.Work || _engine.Elapsed < TimeSpan.FromSeconds(1)) return;
        _store.SaveUnfinished(new UnfinishedSession
        {
            TaskName = TaskName ?? "",
            PlannedSeconds = _engine.CurrentPhaseDuration.TotalSeconds,
            ElapsedSeconds = _engine.Elapsed.TotalSeconds,
            StartedAt = _engine.StartedAt
        });
    }

    public void StartDemo(int seconds)
    {
        _engine.WorkDuration = TimeSpan.FromSeconds(seconds);
        TaskName = "Demo";
        _engine.Start();
    }

    partial void OnTaskNameChanged(string value)
    {
        value ??= ""; // an emptied text box can hand over null
        _engine.TaskName = value;
        IsRecentOpen = IsRecentOpen && value.Length == 0;
    }

    // ---- settings ----

    partial void OnWorkMinutesChanged(int value)
    {
        CustomWork = value.ToString(CultureInfo.InvariantCulture);
        _engine.WorkDuration = TimeSpan.FromMinutes(value);
        _note = null;
        RefreshClock();
        TimerChanged?.Invoke();
    }

    partial void OnBreakMinutesChanged(int value)
    {
        CustomBreak = value.ToString(CultureInfo.InvariantCulture);
        _engine.BreakDuration = TimeSpan.FromMinutes(value);
        _note = null;
        RefreshClock();
    }

    partial void OnCustomWorkChanged(string value)
    {
        if (int.TryParse(value, out var minutes) && minutes > 0) WorkMinutes = Math.Min(minutes, 180);
    }

    partial void OnCustomBreakChanged(string value)
    {
        if (int.TryParse(value, out var minutes) && minutes > 0) BreakMinutes = Math.Min(minutes, 60);
    }

    /// <summary>Puts the real lengths back when a custom box was left empty or out of range.</summary>
    public void TidyCustomLengths()
    {
        CustomWork = WorkMinutes.ToString(CultureInfo.InvariantCulture);
        CustomBreak = BreakMinutes.ToString(CultureInfo.InvariantCulture);
    }

    partial void OnGoalMinutesChanged(int value) => RefreshHistory();

    private void ApplySettings()
    {
        SoundEngine.SessionSounds = SessionSounds;
        SoundEngine.ClickSounds = ClickSounds;
        SoundEngine.FocusSounds = FocusSounds;
        SoundEngine.Volume = Volume / 100;
        RollingTime.ReduceMotion = ReduceMotion;
    }

    private void SaveSettings()
    {
        ApplySettings();
        _settings.WorkMinutes = WorkMinutes;
        _settings.BreakMinutes = BreakMinutes;
        _settings.GoalMinutes = GoalMinutes;
        _settings.SessionSounds = SessionSounds;
        _settings.ClickSounds = ClickSounds;
        _settings.FocusSounds = FocusSounds;
        _settings.Volume = Volume / 100;
        _settings.AlwaysOnTop = AlwaysOnTop;
        _settings.ReduceMotion = ReduceMotion;
        _settings.UpdateChecks = UpdateChecks;
        _store.SaveSettings(_settings);
    }

    public void RememberMiniPosition(int x, int y)
    {
        (_settings.MiniX, _settings.MiniY) = (x, y);
        _store.SaveSettings(_settings);
    }

    [RelayCommand]
    private void Preview(string sound) => SoundEngine.Play(Enum.Parse<Sound>(sound), preview: true);

    // ---- panels ----

    [RelayCommand]
    private void ShowHistory()
    {
        ClosePopups();
        _selectedDay = DateTime.Today;
        Days.Clear(); // fresh squares, so the pearls drop in each time
        RefreshHistory();
        Panel = OpenPanel.History;
    }

    [RelayCommand]
    private void ShowSettings()
    {
        ClosePopups();
        Panel = Panel == OpenPanel.Settings ? OpenPanel.None : OpenPanel.Settings;
    }

    [RelayCommand]
    private void ToggleLength()
    {
        if (!Ready) return;
        IsRecentOpen = false;
        IsLengthOpen = !IsLengthOpen;
    }

    [RelayCommand]
    private void PickTask(string name)
    {
        TaskName = name;
        IsRecentOpen = false;
    }

    public void OfferRecentTasks()
    {
        IsLengthOpen = false;
        IsRecentOpen = Ready && string.IsNullOrEmpty(TaskName) && RecentTasks.Count > 0;
    }

    [RelayCommand]
    public void Close()
    {
        ClosePopups();
        Panel = OpenPanel.None;
    }

    public void ClosePopups() => IsLengthOpen = IsRecentOpen = false;

    // ---- history ----

    [RelayCommand]
    private void SelectDay(DayCell day)
    {
        _selectedDay = day.Date;
        foreach (var cell in Days) cell.IsSelected = cell == day;
        RefreshDay();
    }

    [RelayCommand]
    private void Delete(SessionRow row)
    {
        _deleted = row.Record;
        _store.Remove(row.Record);
        CanUndo = true;
        _undoTimer.Stop();
        _undoTimer.Start();
        RefreshHistory();
    }

    [RelayCommand]
    private void Undo()
    {
        if (_deleted != null) _store.Add(_deleted);
        ForgetDeleted();
        RefreshHistory();
    }

    private void ForgetDeleted()
    {
        _undoTimer.Stop();
        _deleted = null;
        CanUndo = false;
    }

    [RelayCommand]
    private void ClearToday()
    {
        if (!_clearTimer.IsEnabled)
        {
            ClearText = "Click again to clear";
            _clearTimer.Start();
            return;
        }

        DisarmClear();
        ForgetDeleted();
        _store.ClearToday();
        RefreshHistory();
    }

    private void DisarmClear()
    {
        _clearTimer.Stop();
        ClearText = "Clear today";
    }

    private void RefreshHistory()
    {
        var today = DateTime.Today;
        var first = today.AddDays(-(((int)today.DayOfWeek + 6) % 7) - (CalendarDays - 7));
        var byDay = _store.Sessions.Where(s => s.CompletedAt >= first).GroupBy(s => s.CompletedAt.Date)
            .ToDictionary(g => g.Key, g => g.OrderBy(s => s.CompletedAt).ToList());

        var cells = new List<DayCell>();
        for (var i = 0; i < CalendarDays; i++)
        {
            var date = first.AddDays(i);
            var minutes = byDay.TryGetValue(date, out var list) ? list.Select(s => s.ActualMinutes).ToList() : [];
            cells.Add(new DayCell
            {
                Date = date, Order = i, Minutes = minutes, GoalMet = minutes.Count > 0 && minutes.Sum() >= GoalMinutes,
                IsSelected = date == _selectedDay,
                Description = $"{date.ToString("dddd d MMMM", English)}, {minutes.Sum()} minutes"
            });
        }

        // Replace only the squares that changed, so pearls already on screen don't drop in again.
        for (var i = 0; i < cells.Count; i++)
        {
            if (i >= Days.Count) Days.Add(cells[i]);
            else if (Days[i].Date != cells[i].Date || Days[i].GoalMet != cells[i].GoalMet || !Days[i].Minutes.SequenceEqual(cells[i].Minutes)) Days[i] = cells[i];
            else Days[i].IsSelected = cells[i].IsSelected;
        }

        var met = cells.Count(c => c.GoalMet);
        var recent = byDay.Values.SelectMany(l => l).ToList();
        SummaryText = $"{Hours(recent.Sum(s => s.ActualMinutes))} of focus in 5 weeks. Goal reached on {met} {(met == 1 ? "day" : "days")}.";

        var totals = recent.GroupBy(s => s.TaskName).Select(g => (Name: g.Key, Minutes: g.Sum(s => s.ActualMinutes)))
            .OrderByDescending(t => t.Minutes).Take(4).ToList();
        Replace(TaskTotals, totals.Select(t => new TaskTotal(t.Name, Hours(t.Minutes), (double)t.Minutes / Math.Max(1, totals[0].Minutes))));
        Replace(RecentTasks, _store.Sessions.OrderByDescending(s => s.CompletedAt).Select(s => s.TaskName)
            .Where(n => n != "Focus session").Distinct().Take(4));

        TodaySessions = byDay.TryGetValue(today, out var now) ? now.Select(s => s.ActualMinutes).ToList() : [];
        TodayText = $"{_store.TodayMinutes} min today";
        GoalText = $"Goal {GoalMinutes} min";
        Problem = _store.Problem;
        RefreshDay();
    }

    private void RefreshDay()
    {
        var sessions = _store.On(_selectedDay);
        var isToday = _selectedDay == DateTime.Today;
        Replace(DaySessions, sessions.Select(s => new SessionRow(s, () => { _store.Save(); RefreshHistory(); })));
        DayTitle = $"{(isToday ? "Today" : _selectedDay.ToString("ddd d MMM", English))}, {Hours(sessions.Sum(s => s.ActualMinutes))}";
        EmptyText = sessions.Count > 0 ? "" : isToday ? "No sessions yet. Finish a focus session and it appears here." : "No sessions this day.";
        CanClearToday = isToday && sessions.Count > 0;
    }

    private static string Hours(int minutes) =>
        minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        var next = items.ToList();
        if (target.SequenceEqual(next)) return;
        target.Clear();
        foreach (var item in next) target.Add(item);
    }

    public void Dispose()
    {
        if (_engine.IsRunning) _engine.Pause();
        SaveUnfinished();
        _undoTimer.Stop();
        _clearTimer.Stop();
        _engine.Dispose();
    }
}
