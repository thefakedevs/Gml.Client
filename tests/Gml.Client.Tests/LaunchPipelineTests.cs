using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Gml.Client.Helpers;
using Gml.Dto.Files;
using Gml.Dto.Profile;
using Gml.Web.Api.Domains.System;

namespace Gml.Client.Tests;

public partial class LaunchPipelineTests
{
    private string _root = null!;
    private static readonly byte[] Payload = "verified"u8.ToArray();
    private const string ProfilePath = "game data/test";
    private const string Mod = ProfilePath + "/mods/test.jar";

    [SetUp]
    public void Setup()
    {
        _root = Directory.CreateTempSubdirectory("gml-test-").FullName;
        Directory.CreateDirectory(Path.Combine(_root, ProfilePath, "mods"));
    }

    [TearDown]
    public void Cleanup() => Directory.Delete(_root, true);

    private static ProfileFileReadDto Entry(string path = Mod) => new()
    {
        Name = Path.GetFileName(path), Directory = path,
        Size = Payload.Length, Hash = Convert.ToHexString(SHA1.HashData(Payload)).ToLowerInvariant()
    };

    private static ProfileReadInfoDto Profile(params ProfileFileReadDto[] files) => new()
    {
        Files = files.ToList(), ReleativePath = ProfilePath, ProfileName = "test",
        WhiteListFiles = [], WhiteListFolders = [], Arguments = "-version",
        JavaPath = Path.Combine(Environment.SystemDirectory, "whoami.exe")
    };

    private sealed class Handler(Func<HttpResponseMessage> response) : HttpMessageHandler
    {
        public int Attempts;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Attempts);
            await Task.Yield();
            return response();
        }
    }

    private static HttpClient Client(Handler handler) => new(handler) { BaseAddress = new Uri("http://localhost/") };

    [TestCase(404, "")]
    [TestCase(500, "")]
    [TestCase(200, "bad")]
    [TestCase(200, "tampered")]
    [TestCase(200, "excessive")]
    public void FailureKeepsOriginalAndProgress(int status, string body)
    {
        var path = Path.Combine(_root, Mod);
        File.WriteAllText(path, "old");
        var handler = new Handler(() => new HttpResponseMessage((HttpStatusCode)status)
            { Content = new StringContent(body) });
        using var client = Client(handler);
        var api = new ApiProcedures(client, OsType.Windows);
        var counts = new List<int>();
        api.LoadedFilesCount.Subscribe(counts.Add);
        Assert.ThrowsAsync(status == 200 ? typeof(InvalidDataException) : typeof(HttpRequestException),
            () => api.DownloadFiles(_root, [Entry()], 1));
        Assert.That(handler.Attempts, Is.EqualTo(status == 200 ? 1 : 3));
        Assert.That(File.ReadAllText(path), Is.EqualTo("old"));
        Assert.That(counts, Is.EqualTo(new[] { 0 }));
        Assert.That(Directory.GetFiles(_root, "*.part", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public async Task ParallelAndEmptyBatchesPublishExactCounts()
    {
        using var client = Client(new Handler(() => new HttpResponseMessage { Content = new ByteArrayContent(Payload) }));
        var api = new ApiProcedures(client, OsType.Windows);
        var counts = new List<int>();
        var progress = new List<int>();
        api.LoadedFilesCount.Subscribe(counts.Add);
        api.ProgressChanged.Subscribe(progress.Add);
        var files = Enumerable.Range(0, 100).Select(i => Entry($"mods/{i}.jar")).ToArray();
        Directory.CreateDirectory(Path.Combine(_root, "mods"));
        File.WriteAllText(Path.Combine(_root, "mods/0.jar"), "old");
        await api.DownloadFiles(_root, files, 20);
        Assert.That(counts, Is.EqualTo(Enumerable.Range(0, 101)));
        Assert.That(progress, Is.EqualTo(counts));
        Assert.That(File.ReadAllBytes(Path.Combine(_root, "mods/0.jar")), Is.EqualTo(Payload));
        await api.DownloadFiles(_root, [], 20);
        Assert.That(counts.Last(), Is.Zero);
        Assert.That(progress.Last(), Is.EqualTo(100));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task StalledBodyIsBoundedAndPartialIsRemoved(bool cancel)
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri($"http://{server.LocalEndpoint}/") };
        var api = new ApiProcedures(client, OsType.Windows) { ReadTimeout = TimeSpan.FromMilliseconds(150) };
        using var source = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var task = api.DownloadFiles(_root, [Entry()], 1, source.Token);
        for (var i = 0; i < (cancel ? 1 : 3); i++)
        {
            using var socket = await server.AcceptTcpClientAsync(source.Token);
            var stream = socket.GetStream();
            await stream.ReadAsync(new byte[4096], source.Token);
            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 8\r\n\r\nv"u8.ToArray(), source.Token);
            await Task.Delay(cancel ? 40 : 300);
            if (cancel) source.Cancel();
        }
        if (cancel)
            Assert.CatchAsync<OperationCanceledException>(() => task);
        else
            Assert.ThrowsAsync<TimeoutException>(() => task);
        Assert.That(File.Exists(Path.Combine(_root, Mod)), Is.False);
        Assert.That(Directory.GetFiles(_root, "*.part", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public async Task UpdatesPreserveGeneratedDataAndIsolateUnknownExecutables()
    {
        using var manager = new GmlClientManager(_root, "http://localhost/", new GameLoader(), "test", OsType.Windows);
        string[] paths = ["tacz/tacz_default_gun/model.json", "config/mod.toml", "options.txt", "saves/world/data",
            "logs/latest.log", ".cache/connector/data", "../other/mods/other.jar", "../../shared data/assets/index",
            "../../shared data/runtime/settings"];
        foreach (var path in paths)
        {
            var full = Path.Combine(_root, ProfilePath, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "keep");
        }
        File.WriteAllBytes(Path.Combine(_root, Mod), Payload);
        await manager.DownloadNotInstalledFiles(Profile());
        Assert.That(File.Exists(Path.Combine(_root, Mod)), Is.False);
        var isolated = Directory.GetFiles(_root, "*.quarantined", SearchOption.AllDirectories).Single();
        Assert.That(File.ReadAllBytes(isolated), Is.EqualTo(Payload));
        await manager.DownloadNotInstalledFiles(Profile());
        foreach (var path in paths)
            Assert.That(File.ReadAllText(Path.Combine(_root, ProfilePath, path)), Is.EqualTo("keep"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void UnsafeCleanupStopsBeforeMovingAnything(bool shared)
    {
        using var manager = new GmlClientManager(_root, "http://localhost/", new GameLoader(), "test", OsType.Windows);
        var directory = Path.Combine(_root, shared ? "shared data/runtime" : ProfilePath + "/mods");
        Directory.CreateDirectory(directory);
        for (var i = 0; i < (shared ? 1 : 51); i++)
            File.WriteAllBytes(Path.Combine(directory, $"{i}.dll"), Payload);
        Assert.ThrowsAsync<FileLoadException>(() => manager.DownloadNotInstalledFiles(Profile()));
        Assert.That(File.Exists(Path.Combine(directory, "0.dll")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(_root, "quarantine")), Is.False);
    }

    [Test]
    public async Task ManagedScanSkipsLockedDataAndAcceptsMixedSeparators()
    {
        using var manager = new GmlClientManager(_root, "http://localhost/", new GameLoader(), "test", OsType.Windows);
        File.WriteAllBytes(Path.Combine(_root, Mod), Payload);
        using var locked = File.Create(Path.Combine(_root, ProfilePath, "data.json"));
        locked.SetLength(Payload.Length);
        await manager.ValidateClientIntegrity(Profile(Entry(@"/game data\test/mods\test.jar"),
            Entry(ProfilePath + "/data.json")));
    }

    [Test]
    public void CancelDuringLargeFileHash()
    {
        var path = Path.Combine(_root, Mod);
        using (var stream = File.Create(path)) stream.SetLength(128 * 1024 * 1024);
        var entry = Entry();
        entry.Size = new FileInfo(path).Length;
        var io = new SystemIoProcedures(_root, OsType.Windows);
        using var source = new CancellationTokenSource(TimeSpan.FromMilliseconds(15));
        Assert.CatchAsync<OperationCanceledException>(() => io.ValidateFilesAsync(Profile(entry), _root, source.Token));
    }

    [TestCase(Mod)]
    [TestCase(ProfilePath + "/config/web_server.json")]
    public async Task HttpErrorStopsLaunchEvenForConfig(string path)
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var loader = new GameLoader();
        using var manager = new GmlClientManager(_root, $"http://{server.LocalEndpoint}/", loader, "test", OsType.Windows);
        var launched = false;
        loader.GameLaunched.Subscribe(_ => launched = true);
        using var source = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var launch = loader.StartGameAsync(new() { Data = Profile(Entry(path)) }, true, source.Token);
        for (var i = 0; i < 3; i++)
        {
            using var socket = await server.AcceptTcpClientAsync(source.Token);
            var stream = socket.GetStream();
            await stream.ReadAsync(new byte[4096], source.Token);
            await stream.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
        }
        Assert.ThrowsAsync<HttpRequestException>(() => launch);
        Assert.That(launched, Is.False);
        Assert.That(File.Exists(Path.Combine(_root, path)), Is.False);
    }

    [Test, Platform("Win")]
    public void CancelBeforeStartPreventsLaunch()
    {
        var loader = new GameLoader();
        using var manager = new GmlClientManager(_root, "http://localhost/", loader, "test", OsType.Windows);
        using var source = new CancellationTokenSource();
        var launched = false;
        loader.GameLaunched.Subscribe(_ => launched = true);
        loader.StageChanged.Subscribe(stage =>
        {
            if (stage == LaunchStage.Starting) source.Cancel();
        });
        Assert.CatchAsync<OperationCanceledException>(() =>
            loader.StartGameAsync(new() { Data = Profile() }, true, source.Token));
        Assert.That(launched, Is.False);
    }

    [Test, Platform("Win")]
    public void LockedUnknownJarBlocksLaunch()
    {
        using var manager = new GmlClientManager(_root, "http://localhost/", new GameLoader(), "test", OsType.Windows);
        using var locked = File.Create(Path.Combine(_root, Mod));
        Assert.ThrowsAsync<LockedGameFileException>(() => manager.DownloadNotInstalledFiles(Profile()));
    }

    [TestCase("test.jar")]
    [TestCase("extra.dll")]
    [Platform("Win")]
    public void FinalScanDetectsChangesAfterPreparation(string name)
    {
        var loader = new GameLoader();
        using var manager = new GmlClientManager(_root, "http://localhost/", loader, "test", OsType.Windows);
        File.WriteAllBytes(Path.Combine(_root, Mod), Payload);
        var launched = false;
        loader.GameLaunched.Subscribe(_ => launched = true);
        loader.StageChanged.Subscribe(stage =>
        {
            if (stage == LaunchStage.FinalIntegrityCheck)
                File.WriteAllText(Path.Combine(_root, ProfilePath, "mods", name), "tampered");
        });
        Assert.ThrowsAsync<FileLoadException>(() => loader.StartGameAsync(new() { Data = Profile(Entry()) }, true));
        Assert.That(launched, Is.False);
    }

    [Test, Platform("Win")]
    public async Task LocalHttpDownloadsRequiredModSkipsOptionalAndLaunchesStub()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var loader = new GameLoader();
        using var manager = new GmlClientManager(_root, $"http://{server.LocalEndpoint}/", loader, "test", OsType.Windows);
        var optional = Entry(ProfilePath + "/mods/b-optional-mod.jar");
        var profile = Profile(Entry(), optional);
        var launched = false;
        loader.GameLaunched.Subscribe(_ => launched = true);
        using var source = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var launch = loader.StartGameAsync(new() { Data = profile }, true, source.Token);
        using (var socket = await server.AcceptTcpClientAsync(source.Token))
        {
            var stream = socket.GetStream();
            await stream.ReadAsync(new byte[4096], source.Token);
            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 8\r\nConnection: close\r\n\r\nverified"u8.ToArray());
        }
        await launch.WaitAsync(source.Token);
        Assert.That(launched, Is.True);
        Assert.That(File.Exists(Path.Combine(_root, optional.Directory)), Is.False);
        Assert.That(File.Exists(Path.Combine(_root, optional.Directory + ".disabled")), Is.False);
        await manager.ValidateClientIntegrity(profile);
    }
}
