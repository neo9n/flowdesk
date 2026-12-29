using Avalonia;
using System;

namespace FlowDesk;

class Program
{
    public static int DemoStartSeconds;

    [STAThread]
    public static void Main(string[] args)
    {
        // Must come first: the installer and updater start the app with their own options.
        Velopack.VelopackApp.Build().Run();
        Services.Updater.StartArguments = args;

        if (Array.IndexOf(args, "--selftest") >= 0)
        {
            Environment.ExitCode = Services.SelfTest.Run();
            return;
        }

        if (Array.IndexOf(args, "--soundtest") >= 0)
        {
            foreach (var sound in Enum.GetValues<Services.Sound>())
            {
                Services.SoundEngine.Play(sound, preview: true);
                System.Threading.Thread.Sleep(1200);
            }

            System.Threading.Thread.Sleep(1500);
            return;
        }

        var verifyArg = Array.Find(args, a => a == "--verify" || a.StartsWith("--verify=", StringComparison.Ordinal));
        if (verifyArg != null)
        {
            var id = verifyArg.Contains("=") ? verifyArg.Split("=")[1] : null;
            Environment.ExitCode = Services.SelfTest.RunVerify(id);
            return;
        }

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--data" && i + 1 < args.Length)
            {
                Services.SessionStore.DefaultFolder = System.IO.Path.GetFullPath(args[++i]);
            }
            else if (args[i] == "--updates" && i + 1 < args.Length)
            {
                Services.Updater.Source = args[++i];
            }
            else if (args[i] == "--autostart" && i + 1 < args.Length && int.TryParse(args[i + 1], out var seconds))
            {
                DemoStartSeconds = seconds;
            }
            else if (args[i].StartsWith("--autostart=", StringComparison.Ordinal) && int.TryParse(args[i]["--autostart=".Length..], out var seconds2))
            {
                DemoStartSeconds = seconds2;
            }
        }

        // Demo sessions must never end up in the real history.
        if (DemoStartSeconds > 0 && Array.IndexOf(args, "--data") < 0)
        {
            Services.SessionStore.DefaultFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FlowDesk-demo");
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .LogToTrace();
}
