using System;
using System.Reflection;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace FlowDesk.Services;

/// <summary>Finds, downloads and installs new versions from the project's GitHub releases.</summary>
public sealed class Updater
{
    public const string Repository = "https://github.com/neo9n/flowdesk";

    /// <summary>A repository address or a local folder. Changed with --updates when testing.</summary>
    public static string Source { get; set; } = Repository;
    /// <summary>The options the app was started with, so a restart keeps them.</summary>
    public static string[] StartArguments { get; set; } = [];

    private readonly UpdateManager? _manager;
    private UpdateInfo? _found;

    public Updater()
    {
        try
        {
            _manager = Source.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? new UpdateManager(new GithubSource(Source, null, false))
                : new UpdateManager(Source);
        }
        catch (Exception)
        {
            // Without a manager the app simply can't update itself; everything else works.
        }
    }

    /// <summary>False when run from a build folder instead of being installed.</summary>
    public bool CanUpdate => _manager is { IsInstalled: true };
    public string Version => _manager?.CurrentVersion?.ToString()
                             ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
    public string? NewVersion => _found?.TargetFullRelease.Version.ToString();

    /// <summary>Returns true when there is a newer version. Throws when the check itself fails.</summary>
    public async Task<bool> CheckAsync()
    {
        _found = CanUpdate ? await _manager!.CheckForUpdatesAsync() : null;
        return _found != null;
    }

    public Task DownloadAsync(Action<int> progress) => _manager!.DownloadUpdatesAsync(_found!, progress);

    /// <summary>Closes the app, installs the downloaded version and opens it again.</summary>
    public void InstallAndRestart() => _manager!.ApplyUpdatesAndRestart(_found!.TargetFullRelease, StartArguments);
}
