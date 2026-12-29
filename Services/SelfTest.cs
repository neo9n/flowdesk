using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using FlowDesk.Models;

namespace FlowDesk.Services;

/// <summary>
/// Headless engine checks, run with `FlowDesk.exe --selftest`. Writes PASS/FAIL
/// per scenario to selftest-result.txt next to the exe and exits non-zero on any
/// failure. No UI involved.
/// </summary>
public static class SelfTest
{
    private static readonly StringBuilder Output = new();
    private static readonly List<(string Name, Action Body)> Pending = new();
    private static int _failures;

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    public static int Run()
    {
        try { AttachConsole(-1); } catch { }

        Test("work completes into break and back to work, one session logged",
            () =>
            {
                using var engine = new FocusTimerEngine
                {
                    WorkDuration = TimeSpan.FromSeconds(2),
                    BreakDuration = TimeSpan.FromSeconds(1),
                    BreaksEnabled = true,
                    TaskName = "selftest"
                };

                SessionRecord? completed = null;
                var completions = 0;
                engine.SessionCompleted += (_, e) =>
                {
                    completions++;
                    completed = e.Session;
                };

                engine.Start();
                WaitUntil(() => engine.Phase == TimerPhase.Break, TimeSpan.FromSeconds(5));
                Check(engine.Phase == TimerPhase.Break, $"expected break, got {engine.Phase}");
                Check(completions == 1, $"expected 1 completion, got {completions}");
                Check(completed != null && completed.TaskName == "selftest", "session task name wrong");

                WaitUntil(() => engine.Phase == TimerPhase.Work, TimeSpan.FromSeconds(5));
                Check(engine.Phase == TimerPhase.Work, $"expected work after break, got {engine.Phase}");
                Check(!engine.IsRunning, "work auto-started after break without user action");
                Check(completions == 1, $"expected still 1 completion, got {completions}");
            });

        Test("pause freezes the clock, resume continues without drift",
            () =>
            {
                using var engine = new FocusTimerEngine
                {
                    WorkDuration = TimeSpan.FromSeconds(10),
                    BreaksEnabled = false
                };

                engine.Start();
                Thread.Sleep(3000);
                engine.Pause();
                var pausedRemaining = engine.Remaining;
                Thread.Sleep(2000);
                Check(engine.Remaining == pausedRemaining, "remaining changed while paused");

                engine.Start();
                Thread.Sleep(3000);
                engine.Pause();

                var expected = TimeSpan.FromSeconds(10) - TimeSpan.FromSeconds(6);
                var actual = engine.Remaining;
                var drift = (actual - expected).Duration();
                Check(drift < TimeSpan.FromMilliseconds(800), $"drift {drift.TotalMilliseconds} ms, remaining {actual}");
            });

        Test("reset returns to idle with full duration",
            () =>
            {
                using var engine = new FocusTimerEngine
                {
                    WorkDuration = TimeSpan.FromSeconds(30),
                    BreaksEnabled = false
                };

                engine.Start();
                Thread.Sleep(1000);
                engine.Reset();
                Check(engine.Phase == TimerPhase.Idle, $"expected idle, got {engine.Phase}");
                Check(!engine.IsRunning, "still running after reset");
                Check(engine.Remaining == TimeSpan.FromSeconds(30), $"remaining {engine.Remaining}");
            });

        Test("session store saves and reloads, today total sums actual minutes",
            () =>
            {
                var dir = Path.Combine(Path.GetTempPath(), "flowdesk-selftest-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    var path = Path.Combine(dir, "sessions.json");
                    var store = new SessionStore(path);
                    store.Add(new SessionRecord { TaskName = "a", PlannedMinutes = 25, ActualMinutes = 25, CompletedAt = DateTime.Now });
                    store.Add(new SessionRecord { TaskName = "b", PlannedMinutes = 25, ActualMinutes = 5, CompletedAt = DateTime.Now });
                    store.Add(new SessionRecord { TaskName = "old", PlannedMinutes = 25, ActualMinutes = 50, CompletedAt = DateTime.Now.AddDays(-1) });

                    var reloaded = new SessionStore(path);
                    Check(reloaded.Sessions.Count == 3, $"expected 3 sessions, got {reloaded.Sessions.Count}");
                    Check(reloaded.TodayMinutes == 30, $"expected 30 today, got {reloaded.TodayMinutes}");
                }
                finally
                {
                    Directory.Delete(dir, true);
                }
            });

        Test("every sound is audible, doesn't clip and is always the same",
            () =>
            {
                foreach (var sound in Enum.GetValues<Sound>())
                {
                    var samples = SoundEngine.RenderOffline(sound, 2, 1);
                    var peak = samples.Max(s => Math.Abs((int)s)) / 32768.0;
                    Check(peak is > .01 and < .99, $"{sound} peak {peak:F3}");
                    Check(SoundEngine.Build(sound).SequenceEqual(SoundEngine.Build(sound)), $"{sound} differs between builds");
                }

                Check(SoundEngine.RenderOffline(Sound.Start, 1, 0).All(s => s == 0), "zero volume is not silent");
            });

        Test("files from the previous version load unchanged",
            () => InFolder(dir =>
            {
                var path = Path.Combine(dir, "sessions.json");
                File.WriteAllText(path, """[{"TaskName":"old","PlannedMinutes":25,"ActualMinutes":25,"CompletedAt":"2026-07-01T10:00:00+05:30"}]""");
                var store = new SessionStore(path);
                Check(store.Sessions.Count == 1 && store.Sessions[0].TaskName == "old" && store.Problem == null, "old file not read");
                Check(store.Sessions[0].StartedAt == null && !store.Sessions[0].StoppedEarly, "new fields have wrong defaults");
            }));

        Test("a damaged history file is set aside and the backup is used",
            () => InFolder(dir =>
            {
                var path = Path.Combine(dir, "sessions.json");
                var store = new SessionStore(path);
                store.Add(Session("one"));
                store.Add(Session("two"));
                File.WriteAllText(path, "[{ broken");
                var recovered = new SessionStore(path);
                Check(recovered.Sessions.Count == 1 && recovered.Sessions[0].TaskName == "one", $"recovered {recovered.Sessions.Count}");
                Check(recovered.Problem != null, "the user isn't told");
                Check(Directory.GetFiles(dir, "*.damaged-*").Length == 1, "the damaged file was not kept");
            }));

        Test("settings are remembered and nonsense is corrected",
            () => InFolder(dir =>
            {
                var path = Path.Combine(dir, "sessions.json");
                new SessionStore(path).SaveSettings(new AppSettings { WorkMinutes = 50, Volume = .25, FocusSounds = true });
                var read = new SessionStore(path).LoadSettings();
                Check(read is { WorkMinutes: 50, Volume: .25, FocusSounds: true }, "settings lost");
                File.WriteAllText(Path.Combine(dir, "settings.json"), """{"PearlSounds":true,"WorkMinutes":50}""");
                read = new SessionStore(path).LoadSettings();
                Check(read is { WorkMinutes: 50, FocusSounds: false }, "focus sounds must start off after updating from 1.0.0");
                Check(!SoundEngine.IsOn(Sound.Pearl) && !SoundEngine.IsOn(Sound.OneMinuteLeft), "a focus session isn't silent by default");
                Check(SoundEngine.IsOn(Sound.Start) && SoundEngine.IsOn(Sound.SessionDone) && SoundEngine.IsOn(Sound.BreakOver), "start and finish should be heard");
                File.WriteAllText(Path.Combine(dir, "settings.json"), """{"WorkMinutes":-4,"BreakMinutes":9999,"Volume":7}""");
                read = new SessionStore(path).LoadSettings();
                Check(read.WorkMinutes is >= 1 and <= 180 && read.BreakMinutes is >= 1 and <= 60 && read.Volume is >= 0 and <= 1, "out of range kept");
            }));

        Test("an unfinished session comes back paused at the same point",
            () => InFolder(dir =>
            {
                var path = Path.Combine(dir, "sessions.json");
                new SessionStore(path).SaveUnfinished(new UnfinishedSession { TaskName = "x", PlannedSeconds = 1500, ElapsedSeconds = 600, StartedAt = DateTime.Now });
                var saved = new SessionStore(path).LoadUnfinished();
                Check(saved is { TaskName: "x", ElapsedSeconds: 600 }, "not saved");
                using var engine = new FocusTimerEngine();
                engine.Restore(TimeSpan.FromSeconds(1500), TimeSpan.FromSeconds(600), DateTime.Now);
                Check(engine.Phase == TimerPhase.Work && !engine.IsRunning, "not paused");
                Check(engine.Remaining == TimeSpan.FromMinutes(15), $"remaining {engine.Remaining}");
                var done = engine.StopEarly();
                Check(done is { ActualMinutes: 10, PlannedMinutes: 25, StoppedEarly: true }, "stopping early logged the wrong minutes");
                Check(engine.Phase == TimerPhase.Idle, "still active after stopping");
                engine.Restore(TimeSpan.FromSeconds(1500), TimeSpan.FromSeconds(30), DateTime.Now);
                Check(engine.StopEarly() == null, "under a minute should not be logged");
            }));

        Test("CSV export quotes names and keeps every session",
            () => InFolder(dir =>
            {
                var store = new SessionStore(Path.Combine(dir, "sessions.json"));
                store.Add(Session("Say \"hi\", twice"));
                store.Add(Session("Plain"));
                var csv = store.ToCsv();
                Check(csv.Contains("\"Say \"\"hi\"\", twice\""), "quotes not escaped");
                Check(csv.Trim().Split('\n').Length == 3, "row count");
            }));

        Test("there is one pearl per minute and each lands on the right side",
            () =>
            {
                foreach (var minutes in new[] { 1, 15, 25, 50, 120, 180 })
                {
                    var sim = new PearlSim();
                    var input = new PearlInput(true, false, 0, minutes * 60, false);
                    Simulate(sim, 6, input);
                    Check(sim.LeftCount == minutes && sim.SpentCount == 0, $"{minutes} min: {sim.LeftCount} left, {sim.SpentCount} spent");
                    var spent = minutes / 3;
                    Simulate(sim, spent * .1 + 3, input with { Ready = false, Elapsed = spent * 60 + 5, Running = true });
                    Check(sim.LeftCount == minutes - spent && sim.SpentCount == spent, $"{minutes} min split {sim.LeftCount}/{sim.SpentCount}");
                    Check(sim.Pearls.All(p => double.IsFinite(p.X + p.Y) && Math.Sqrt(p.X * p.X + Math.Pow(p.Y - p.Side * PearlSim.Offset, 2)) <= PearlSim.Globe), "a pearl left the glass");
                }
            });

        Test("the timepiece turns over for a break and then comes to rest",
            () =>
            {
                var sim = new PearlSim();
                var turns = 0;
                sim.Turned += () => turns++;
                Simulate(sim, 4, new PearlInput(true, false, 0, 1500, false));
                Simulate(sim, 4, new PearlInput(false, false, 1499.5, 1500, true));
                Simulate(sim, 8, new PearlInput(false, true, 1, 300, true));
                Check(turns == 1, $"{turns} turns");
                Check(sim is { LeftCount: 5, SpentCount: 0 } && sim.Pearls.All(p => p.Break), $"break shows {sim.LeftCount}/{sim.SpentCount}");
                Simulate(sim, 7, new PearlInput(false, true, 2, 300, false));
                Check(sim.Asleep, "still moving");
            });

        RunAll();
        Output.AppendLine(_failures == 0 ? "SELFTEST PASS" : $"SELFTEST FAIL ({_failures})");
        var text = Output.ToString();
        try { Console.Out.Write(text); } catch { }
        try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "selftest-result.txt"), text); } catch { }
        return _failures == 0 ? 0 : 1;
    }

    public static int RunVerify(string? only)
    {
        _failures = 0;
        Output.Clear();

        Verify("P1-state", "phase is always valid, remaining never negative, running implies not idle",
            () =>
            {
                using var engine = new FocusTimerEngine { WorkDuration = TimeSpan.FromSeconds(1), BreaksEnabled = false };
                Check(engine.Phase == TimerPhase.Idle, "starts idle");
                engine.Start();
                Check(engine.Phase == TimerPhase.Work && engine.IsRunning, "work running");
                for (var i = 0; i < 15; i++)
                {
                    Check(engine.Remaining >= TimeSpan.Zero, "remaining negative while running");
                    Check(!engine.IsRunning || engine.Phase != TimerPhase.Idle, "running while idle");
                    Thread.Sleep(100);
                }

                engine.Pause();
                Check(engine.Remaining >= TimeSpan.Zero, "remaining negative while paused");
                engine.Start();
                engine.Reset();
                Check(engine.Phase == TimerPhase.Idle && !engine.IsRunning, "reset to idle");
                Check(engine.Remaining >= TimeSpan.Zero, "remaining negative after reset");
            }, only);

        Verify("P2-transitions", "idle->work->break->work paused->idle on reset",
            () =>
            {
                using var engine = new FocusTimerEngine
                {
                    WorkDuration = TimeSpan.FromSeconds(1),
                    BreakDuration = TimeSpan.FromSeconds(1),
                    BreaksEnabled = true
                };
                engine.Start();
                Check(engine.Phase == TimerPhase.Work, "start enters work");
                WaitUntil(() => engine.Phase == TimerPhase.Break, TimeSpan.FromSeconds(4));
                Check(engine.Phase == TimerPhase.Break && engine.IsRunning, "work completion enters running break");
                WaitUntil(() => engine.Phase == TimerPhase.Work, TimeSpan.FromSeconds(4));
                Check(engine.Phase == TimerPhase.Work && !engine.IsRunning, "break completion enters paused work");
                engine.Reset();
                Check(engine.Phase == TimerPhase.Idle, "reset enters idle");
            }, only);

        Verify("P3-preconditions", "start refused with non-positive work duration",
            () =>
            {
                using var engine = new FocusTimerEngine { WorkDuration = TimeSpan.Zero, BreaksEnabled = false };
                engine.Start();
                Check(engine.Phase == TimerPhase.Idle && !engine.IsRunning, "zero duration started anyway");
                engine.WorkDuration = TimeSpan.FromSeconds(-5);
                engine.Start();
                Check(engine.Phase == TimerPhase.Idle && !engine.IsRunning, "negative duration started anyway");
            }, only);

        Verify("P4-postconditions", "exactly one session per completed work phase, today total is the sum",
            () =>
            {
                using var engine = new FocusTimerEngine
                {
                    WorkDuration = TimeSpan.FromSeconds(1),
                    BreakDuration = TimeSpan.FromSeconds(30),
                    BreaksEnabled = true,
                    TaskName = "verify"
                };
                var completions = 0;
                var sessions = new System.Collections.Generic.List<SessionRecord>();
                engine.SessionCompleted += (_, e) =>
                {
                    completions++;
                    sessions.Add(e.Session);
                };
                engine.Start();
                WaitUntil(() => engine.Phase == TimerPhase.Break, TimeSpan.FromSeconds(4));
                Check(completions == 1, $"expected 1 completion, got {completions}");
                engine.Reset();
                engine.Start();
                WaitUntil(() => engine.Phase == TimerPhase.Break, TimeSpan.FromSeconds(4));
                Check(completions == 2, $"expected 2 completions, got {completions}");

                var storePath = Path.Combine(Path.GetTempPath(), $"flowdesk-verify-{Guid.NewGuid():N}.json");
                var store = new SessionStore(storePath);
                foreach (var session in sessions) store.Add(session);
                Check(store.TodayMinutes == sessions.Sum(s => s.ActualMinutes),
                    $"today total {store.TodayMinutes} != sum {sessions.Sum(s => s.ActualMinutes)}");
                try { File.Delete(storePath); } catch { }
            }, only);

        Verify("P5-invariants", "remaining never negative across pause/resume/reset, no duplicate sessions",
            () =>
            {
                using var engine = new FocusTimerEngine { WorkDuration = TimeSpan.FromSeconds(1), BreaksEnabled = false };
                var seen = new System.Collections.Generic.HashSet<SessionRecord>();
                engine.SessionCompleted += (_, e) => Check(seen.Add(e.Session), "duplicate session record");
                engine.Start();
                for (var i = 0; i < 15; i++)
                {
                    Check(engine.Remaining >= TimeSpan.Zero, "remaining negative during run");
                    Thread.Sleep(100);
                }

                engine.Pause();
                engine.Start();
                engine.Reset();
                Check(engine.Remaining >= TimeSpan.Zero, "remaining negative after reset");
            }, only);

        Verify("P6-liveness", "a running timer reaches zero in wall-clock time",
            () =>
            {
                using var engine = new FocusTimerEngine { WorkDuration = TimeSpan.FromSeconds(2), BreaksEnabled = false };
                engine.Start();
                WaitUntil(() => engine.Phase == TimerPhase.Idle, TimeSpan.FromSeconds(6));
                Check(engine.Phase == TimerPhase.Idle, $"timer did not finish, phase {engine.Phase}");
            }, only);
        Verify("P7-duration-idle", "changing work duration while idle updates remaining",
            () =>
            {
                using var engine = new FocusTimerEngine { WorkDuration = TimeSpan.FromMinutes(25), BreaksEnabled = false };
                Check(engine.Remaining == TimeSpan.FromMinutes(25), $"initial remaining {engine.Remaining}");
                engine.WorkDuration = TimeSpan.FromMinutes(50);
                Check(engine.Remaining == TimeSpan.FromMinutes(50), $"remaining after preset change is {engine.Remaining}");
            }, only);

        Verify("P8-cue-sounds", "the finish and break sounds are audible and deterministic",
            () =>
            {
                foreach (var sound in new[] { Sound.SessionDone, Sound.BreakOver })
                {
                    Check(SoundEngine.Build(sound).Any(v => Math.Abs(v) > .01f), $"{sound} is silent");
                    Check(SoundEngine.Build(sound).SequenceEqual(SoundEngine.Build(sound)), $"{sound} not deterministic");
                }
            }, only);

        Verify("P9-cue-disabled", "with sounds off, playing never throws",
            () =>
            {
                (SoundEngine.SessionSounds, SoundEngine.ClickSounds, SoundEngine.FocusSounds) = (false, false, false);
                foreach (var sound in Enum.GetValues<Sound>()) SoundEngine.Play(sound);
                SoundEngine.Clink(500);
                (SoundEngine.SessionSounds, SoundEngine.ClickSounds, SoundEngine.FocusSounds) = (true, true, true);
            }, only);

        Verify("P10-session-cue-once", "one work completion fires SessionCompleted exactly once (the cue trigger)",
            () =>
            {
                using var engine = new FocusTimerEngine
                {
                    WorkDuration = TimeSpan.FromSeconds(1),
                    BreakDuration = TimeSpan.FromSeconds(30),
                    BreaksEnabled = true,
                    TaskName = "cue"
                };
                var completions = 0;
                engine.SessionCompleted += (_, _) => completions++;
                engine.Start();
                WaitUntil(() => engine.Phase == TimerPhase.Break, TimeSpan.FromSeconds(4));
                Check(completions == 1, $"expected 1 completion, got {completions}");
                engine.Reset();
            }, only);

        Verify("P11-break-cue-once", "one break completion raises StateChanged to paused work exactly once (the break cue trigger)",
            () =>
            {
                using var engine = new FocusTimerEngine
                {
                    WorkDuration = TimeSpan.FromSeconds(1),
                    BreakDuration = TimeSpan.FromSeconds(1),
                    BreaksEnabled = true
                };
                var pausedWorkEvents = 0;
                engine.StateChanged += (_, _) =>
                {
                    if (engine.Phase == TimerPhase.Work && !engine.IsRunning) pausedWorkEvents++;
                };
                engine.Start();
                WaitUntil(() => engine.Phase == TimerPhase.Break, TimeSpan.FromSeconds(4));
                WaitUntil(() => engine.Phase == TimerPhase.Work && !engine.IsRunning, TimeSpan.FromSeconds(4));
                Thread.Sleep(300);
                Check(pausedWorkEvents == 1, $"expected 1 paused-work state event, got {pausedWorkEvents}");
                engine.Reset();
            }, only);

        RunAll();
        var text = Output.ToString();
        try { Console.Out.Write(text); } catch { }
        try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "verify-result.txt"), text); } catch { }
        return _failures == 0 ? 0 : 1;
    }

    private static void Verify(string id, string name, Action body, string? only)
    {
        if (only == null || only == id) Test($"{id} {name}", body);
    }

    private static void Test(string name, Action body) => Pending.Add((name, body));

    // The checks are independent and mostly wait for real time to pass, so they run side by side.
    private static void RunAll()
    {
        var results = new string[Pending.Count];
        var threads = Pending.Select((test, i) => new Thread(() =>
        {
            try
            {
                test.Body();
                results[i] = $"PASS {test.Name}";
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref _failures);
                results[i] = $"FAIL {test.Name}: {ex.Message}";
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        foreach (var line in results) Output.AppendLine(line);
        Pending.Clear();
    }

    private static SessionRecord Session(string name) =>
        new() { TaskName = name, PlannedMinutes = 25, ActualMinutes = 25, CompletedAt = DateTime.Now };

    private static void InFolder(Action<string> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "flowdesk-selftest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { body(dir); }
        finally { Directory.Delete(dir, true); }
    }

    private static void Simulate(PearlSim sim, double seconds, PearlInput input)
    {
        for (var t = 0.0; t < seconds; t += 1.0 / 60) sim.Update(1.0 / 60, input);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void WaitUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return;
            Thread.Sleep(50);
        }

        throw new TimeoutException("condition not met in time");
    }
}
