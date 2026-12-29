using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FlowDesk.Models;

namespace FlowDesk.Services;

/// <summary>Everything FlowDesk keeps on disk: session history, settings and the unfinished session.</summary>
public sealed class SessionStore
{
    public static string DefaultFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowDesk");

    private readonly string _path;
    private readonly string _settingsPath;
    private readonly string _unfinishedPath;
    private readonly List<SessionRecord> _sessions = new();
    private readonly bool _readOnly;

    public SessionStore(string? path = null)
    {
        _path = path ?? Path.Combine(DefaultFolder, "sessions.json");
        var folder = Path.GetDirectoryName(Path.GetFullPath(_path))!;
        _settingsPath = Path.Combine(folder, "settings.json");
        _unfinishedPath = Path.Combine(folder, "unfinished.json");

        try
        {
            var loaded = SafeFile.Read<List<SessionRecord>>(_path, out var restored);
            if (loaded != null) _sessions.AddRange(loaded.Where(s => s != null));
            if (restored)
            {
                Problem = "Your history file was damaged, so FlowDesk restored the backup.";
                SafeFile.Write(_path, _sessions);
            }
        }
        catch (IOException)
        {
            // The file is there but locked. Saving now would wipe it, so keep this run in memory only.
            _readOnly = true;
            Problem = "Your history file is in use by another program. New sessions won't be saved until you restart FlowDesk.";
        }
    }

    public IReadOnlyList<SessionRecord> Sessions => _sessions;

    /// <summary>The latest storage problem in words for the user, or null when all is well.</summary>
    public string? Problem { get; private set; }

    public int TodayMinutes => On(DateTime.Today).Sum(s => s.ActualMinutes);

    /// <summary>Sessions finished on a day, latest first.</summary>
    public List<SessionRecord> On(DateTime day) =>
        _sessions.Where(s => s.CompletedAt.Date == day.Date).OrderByDescending(s => s.CompletedAt).ToList();

    public void Add(SessionRecord session)
    {
        _sessions.Add(session);
        Save();
    }

    public void Remove(SessionRecord session)
    {
        _sessions.Remove(session);
        Save();
    }

    public void ClearToday()
    {
        _sessions.RemoveAll(s => s.CompletedAt.Date == DateTime.Today);
        Save();
    }

    public void Save()
    {
        if (_readOnly) return;
        Problem = SafeFile.Write(_path, _sessions)
            ? null
            : "FlowDesk couldn't save your history. Check that your disk isn't full; it will try again after the next session.";
    }

    public AppSettings LoadSettings()
    {
        try { return (SafeFile.Read<AppSettings>(_settingsPath, out _) ?? new AppSettings()).Clean(); }
        catch (IOException) { return new AppSettings(); }
    }

    public void SaveSettings(AppSettings settings) => SafeFile.Write(_settingsPath, settings);

    public UnfinishedSession? LoadUnfinished()
    {
        try
        {
            var found = SafeFile.Read<UnfinishedSession>(_unfinishedPath, out _);
            return found is { PlannedSeconds: > 0 and <= 180 * 60, ElapsedSeconds: >= 1 } && found.ElapsedSeconds < found.PlannedSeconds
                ? found
                : null;
        }
        catch (IOException) { return null; }
    }

    public void SaveUnfinished(UnfinishedSession session) => SafeFile.Write(_unfinishedPath, session);

    public void ClearUnfinished() => SafeFile.Delete(_unfinishedPath);

    /// <summary>All sessions as CSV, oldest first.</summary>
    public string ToCsv()
    {
        static string Quote(string text)
        {
            // Spreadsheets run cells that start like this as formulas, so mark them as text.
            if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        var csv = new StringBuilder("Date,Started,Finished,Task,Minutes,Planned,Stopped early\r\n");
        foreach (var s in _sessions.OrderBy(s => s.CompletedAt))
        {
            csv.Append(s.CompletedAt.ToString("yyyy-MM-dd")).Append(',')
                .Append(s.StartedAt?.ToString("HH:mm") ?? "").Append(',')
                .Append(s.CompletedAt.ToString("HH:mm")).Append(',')
                .Append(Quote(s.TaskName)).Append(',')
                .Append(s.ActualMinutes).Append(',')
                .Append(s.PlannedMinutes).Append(',')
                .Append(s.StoppedEarly ? "yes" : "no").Append("\r\n");
        }

        return csv.ToString();
    }
}
