using System.Diagnostics;
using System.Reactive.Subjects;
using Gml.Client;
using Gml.Client.Interfaces;
using Gml.Dto.Files;
using Gml.Dto.Messages;
using Gml.Dto.Profile;
using Gml.Web.Api.Domains.System;

namespace Gml.Client.Tests;

public class ClientLaunchIntegrityTests
{
    private string _rootDirectory = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _rootDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_rootDirectory);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_rootDirectory))
        {
            Directory.Delete(_rootDirectory, true);
        }
    }

    [Test]
    public void GetProcess_BlocksLaunchWhenManifestModIsMissing()
    {
        var javaPath = Path.Combine(_rootDirectory, "runtime", "bin", "java.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(javaPath)!);
        File.WriteAllText(javaPath, string.Empty);

        var manager = new GmlClientManager(
            _rootDirectory,
            "https://example.com",
            new TestGameLoader(),
            "test",
            OsType.Windows);

        var profile = new ProfileReadInfoDto
        {
            ProfileName = "test",
            ReleativePath = "game data/test",
            JavaPath = javaPath,
            Arguments = "-cp client.jar net.minecraft.client.Main",
            Files =
            [
                new ProfileFileReadDto
                {
                    Name = "official.jar",
                    Directory = "game data/test/mods/official.jar",
                    Size = 10,
                    Hash = "missing"
                }
            ],
            WhiteListFiles = [],
            WhiteListFolders = []
        };

        Assert.ThrowsAsync<FileLoadException>(async () => await manager.GetProcess(profile, OsType.Windows));
    }

    [Test]
    public void StartGameAsync_CancelsPreparationAndAllowsAnotherLaunch()
    {
        var loader = new CancellableGameLoader();
        using var source = new CancellationTokenSource();
        var profile = new ResponseMessage<ProfileReadInfoDto?> { Data = new ProfileReadInfoDto() };

        var launch = loader.StartGameAsync(profile, true, source.Token);
        source.Cancel();

        Assert.That(launch.IsCanceled, Is.True);
        Assert.That(loader.StartGameAsync(profile, false).IsCompletedSuccessfully, Is.True);
    }

    private sealed class CancellableGameLoader : GameLoader
    {
        protected override Task InitializeAsync(ProfileReadInfoDto profile, OsType osType, bool isOnline,
            CancellationToken cancellationToken)
        {
            return isOnline ? Task.Delay(Timeout.Infinite, cancellationToken) : Task.CompletedTask;
        }
    }

    private sealed class TestGameLoader : IGameLoader
    {
        private readonly Subject<Process> _gameLaunched = new();

        public IGmlClientManager Manager { get; set; } = null!;

        public IObservable<LaunchStage> StageChanged { get; } = new Subject<LaunchStage>();
        public IObservable<Process> GameLaunched => _gameLaunched;

        public Task ValidateClientIntegrity(ProfileReadInfoDto profileInfo)
        {
            return Task.CompletedTask;
        }

        public Task StartGameAsync(ResponseMessage<ProfileReadInfoDto?>? profileInfo, bool isOnline,
            CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public void ForceStop()
        {
        }
    }
}
