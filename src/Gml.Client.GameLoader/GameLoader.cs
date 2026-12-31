using System;
using System.Diagnostics;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Gml.Client.Extensions;
using Gml.Client.Interfaces;
using Gml.Dto.Messages;
using Gml.Dto.Profile;
using Gml.Web.Api.Domains.System;
using static System.OperatingSystem;

namespace Gml.Client;

public class GameLoader : IGameLoader
{
    private readonly Subject<LaunchStage> _stages = new();
    public IObservable<LaunchStage> StageChanged => _stages.AsObservable();

    private void Report(LaunchStage stage)
    {
        Trace.WriteLine($"Launch: {stage}");
        _stages.OnNext(stage);
    }

    private ISubject<Process> _gameLaunched = new Subject<Process>();
    private Process? _process;
    private IDisposable? _processLifetimeGuard;
    public IObservable<Process> GameLaunched => _gameLaunched.AsObservable();

    public Task StartGameAsync(ResponseMessage<ProfileReadInfoDto?>? profileInfo, bool isOnline,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (profileInfo?.Data is null)
        {
            throw new ProfileNotLoadedException();
        }

        var osType = GetOsType();

        return InitializeAsync(profileInfo.Data!, osType, isOnline, cancellationToken);
    }

    public void ForceStop()
    {
        try
        {
            _process?.Kill();
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
        }
    }

    private OsType GetOsType()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return OsType.Windows;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            return OsType.Linux;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            return OsType.OsX;

        throw new PlatformNotSupportedException();
    }

    protected virtual async Task InitializeAsync(ProfileReadInfoDto profile,
        OsType osType,
        bool isOnline, CancellationToken cancellationToken)
    {
        if (isOnline)
        {
            await Manager.DownloadNotInstalledFiles(profile, cancellationToken, Report);
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var process = await Manager.GetProcess(profile, osType, !isOnline, cancellationToken, Report);
        // Never forward raw Java lines: they can contain credentials and launch arguments.
        process.OutputDataReceived += (_, e) => LogOutput("stdout", e.Data);
        process.ErrorDataReceived += (_, e) => LogOutput("stderr", e.Data);
        Report(LaunchStage.Starting);
        cancellationToken.ThrowIfCancellationRequested();
        process.Start();
        _process = process;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            _processLifetimeGuard = GameProcessLifetimeGuard.Attach(_process);
        }
        catch
        {
            TryKillProcess(_process);
            _process = null;
            throw;
        }

        try
        {
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
            Report(LaunchStage.Running);
            _gameLaunched.OnNext(_process);

#if NET8_0
            await _process.WaitForExitAsync();
#endif
            _process.WaitForExit();
        }
        finally
        {
            _processLifetimeGuard.Dispose();
            _processLifetimeGuard = null;
            _process = null;
        }
    }

    private static readonly string[] ErrorMarkers =
    [
        "OutOfMemoryError", "ClassNotFoundException", "UnsupportedClassVersionError",
        "NoClassDefFoundError", "UnsatisfiedLinkError", "Exception", "ERROR", "FATAL"
    ];

    private static void LogOutput(string channel, string? line)
    {
        if (string.IsNullOrEmpty(line)) return;
        foreach (var marker in ErrorMarkers)
        {
            if (!line.Contains(marker)) continue;
            Trace.WriteLine($"Java {channel}: {marker}");
            break;
        }
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    public IGmlClientManager Manager { get; set; }
}
