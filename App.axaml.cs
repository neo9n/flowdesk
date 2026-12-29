using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using FlowDesk.Controls;
using FlowDesk.ViewModels;

namespace FlowDesk;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var model = new MainViewModel();
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            desktop.MainWindow = new MainWindow(model);
            if (Program.DemoStartSeconds > 0) StartDemo(model, Program.DemoStartSeconds);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Test hook: runs a short session and reports timer state and drawn frames twice a second.</summary>
    private static void StartDemo(MainViewModel model, int seconds)
    {
        model.StartDemo(seconds);
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "demo-state.txt");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) =>
        {
            var now = model.Read();
            var phase = now.Ready ? "Ready" : now.Break ? "Break" : "Work";
            try
            {
                System.IO.File.WriteAllText(path, FormattableString.Invariant(
                    $"{phase} {now.Duration - now.Elapsed:F1} {now.Running} {DateTime.Now:HH:mm:ss.fff} frames={PearlTimepiece.Frames}"));
            }
            catch (System.IO.IOException) { }
        };
        timer.Start();
    }
}
