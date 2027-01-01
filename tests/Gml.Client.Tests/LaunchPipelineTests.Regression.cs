using System.Net;
using System.Net.Sockets;
using System.Reactive.Concurrency;
using System.Security.Cryptography;
using System.Text;
using Gml.Client.Helpers;
using Gml.Client.Helpers.Files;
using Gml.Dto.Files;
using Gml.Web.Api.Domains.System;

namespace Gml.Client.Tests;

public partial class LaunchPipelineTests
{
    private const string Optional = ProfilePath + "/mods/extra-optional-mod.jar";

    internal sealed class LocalServer : IAsyncDisposable
    {
        private readonly TcpListener _server = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(15));
        private readonly Task _loop;
        public int Requests { get; private set; }
        public string Address => $"http://{_server.LocalEndpoint}/";

        public LocalServer(string body = "verified", int status = 200)
        {
            _server.Start();
            _loop = Serve(body, status);
        }

        private async Task Serve(string body, int status)
        {
            var bytes = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} Test\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
            while (!_stop.IsCancellationRequested)
            {
                using var socket = await _server.AcceptTcpClientAsync(_stop.Token);
                var stream = socket.GetStream();
                await stream.ReadAsync(new byte[4096], _stop.Token);
                Requests++;
                await stream.WriteAsync(bytes, _stop.Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _stop.Cancel();
            try { await _loop; }
            catch (OperationCanceledException) { }
            finally { _server.Stop(); _stop.Dispose(); }
        }
    }

    [TestCase("missing", "missing", 0)]
    [TestCase("missing", "invalid", 0)]
    [TestCase("missing", "valid", 0)]
    [TestCase("valid", "missing", 0)]
    [TestCase("valid", "invalid", 0)]
    [TestCase("valid", "valid", 0)]
    [TestCase("invalid", "missing", 1)]
    [TestCase("invalid", "valid", 1)]
    [TestCase("invalid", "invalid", 1)]
    public async Task OptionalVariantsArePreservedAndNotDownloadedAutomatically(
        string enabled, string disabled, int updates)
    {
        await using var server = new LocalServer();
        using var manager = new GmlClientManager(_root, server.Address, new GameLoader(), "test", OsType.Windows);
        var path = Path.Combine(_root, Optional);
        void Write(string file, string state)
        {
            if (state != "missing") File.WriteAllText(file, state == "valid" ? "verified" : "tampered");
        }
        void AssertState(string file, string state)
        {
            if (state == "missing")
                Assert.That(File.Exists(file), Is.False);
            else
                Assert.That(File.ReadAllText(file), Is.EqualTo(state == "valid" ? "verified" : "tampered"));
        }
        Write(path, enabled);
        Write(path + ".disabled", disabled);
        var profile = Profile(Entry(Optional));
        var plan = await new SystemIoProcedures(_root, OsType.Windows).ValidateFilesAsync(profile, _root);
        Assert.That(plan.ToUpdate, Has.Length.EqualTo(updates));
        Assert.That(plan.ToDelete, Is.Empty);

        await manager.DownloadNotInstalledFiles(profile);

        Assert.That(server.Requests, Is.Zero);
        if (updates == 0)
            Assert.DoesNotThrowAsync(() => manager.ValidateClientIntegrity(profile));
        else
            Assert.ThrowsAsync<FileLoadException>(() => manager.ValidateClientIntegrity(profile));
        AssertState(path, enabled);
        AssertState(path + ".disabled", disabled);
    }

    [Test]
    public async Task AutomaticDownloadSkipsMissingOptionalMod()
    {
        await using var server = new LocalServer();
        using var manager = new GmlClientManager(_root, server.Address, new GameLoader(), "test", OsType.Windows);
        var required = Entry();
        var optional = Entry(Optional);
        var profile = Profile(required, optional);

        await manager.DownloadNotInstalledFiles(profile);

        Assert.That(server.Requests, Is.EqualTo(1));
        Assert.That(File.ReadAllBytes(Path.Combine(_root, required.Directory)), Is.EqualTo(Payload));
        Assert.That(File.Exists(Path.Combine(_root, optional.Directory)), Is.False);
        Assert.That(File.Exists(Path.Combine(_root, optional.Directory + ".disabled")), Is.False);
        Assert.DoesNotThrowAsync(() => manager.ValidateClientIntegrity(profile));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DirectDownloadDoesNotReplaceExistingVariants(bool brokenEnabled)
    {
        var path = Path.Combine(_root, Optional);
        if (brokenEnabled) File.WriteAllText(path, "tampered");
        File.WriteAllBytes(path + ".disabled", Payload);
        var handler = new Handler(() => throw new AssertionException("Unexpected HTTP"));
        using var client = Client(handler);
        var api = new ApiProcedures(client, OsType.Windows);
        if (brokenEnabled)
            Assert.ThrowsAsync<InvalidDataException>(() => api.DownloadFiles(_root, [Entry(Optional)], 2));
        else
            Assert.DoesNotThrowAsync(() => api.DownloadFiles(_root, [Entry(Optional)], 2));
        Assert.That(handler.Attempts, Is.Zero);
        Assert.That(File.ReadAllBytes(path + ".disabled"), Is.EqualTo(Payload));
        Assert.That(File.Exists(path), Is.EqualTo(brokenEnabled));
        if (brokenEnabled) Assert.That(File.ReadAllText(path), Is.EqualTo("tampered"));
    }

    [Test]
    public void DirectDownloadDoesNotReplaceInvalidDisabled()
    {
        var path = Path.Combine(_root, Optional);
        File.WriteAllText(path + ".disabled", "tampered");
        var handler = new Handler(() => throw new AssertionException("Unexpected HTTP"));
        using var client = Client(handler);
        var api = new ApiProcedures(client, OsType.Windows);

        Assert.ThrowsAsync<InvalidDataException>(() => api.DownloadFiles(_root, [Entry(Optional)], 2));

        Assert.That(handler.Attempts, Is.Zero);
        Assert.That(File.ReadAllText(path + ".disabled"), Is.EqualTo("tampered"));
        Assert.That(File.Exists(path), Is.False);
    }

    [Test]
    public void DirectDownloadDoesNotReplaceOptionalFileCreatedDuringDownload()
    {
        var path = Path.Combine(_root, Optional);
        var handler = new Handler(() =>
        {
            File.WriteAllText(path + ".disabled", "tampered");
            return new HttpResponseMessage { Content = new ByteArrayContent(Payload) };
        });
        using var client = Client(handler);
        var api = new ApiProcedures(client, OsType.Windows);

        Assert.ThrowsAsync<InvalidDataException>(() => api.DownloadFiles(_root, [Entry(Optional)], 2));

        Assert.That(handler.Attempts, Is.EqualTo(1));
        Assert.That(File.ReadAllText(path + ".disabled"), Is.EqualTo("tampered"));
        Assert.That(Directory.GetFiles(_root, "*.part", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public async Task DirectDownloadInstallsMissingOptionalMod()
    {
        var path = Path.Combine(_root, Optional);
        var handler = new Handler(() => new HttpResponseMessage { Content = new ByteArrayContent(Payload) });
        using var client = Client(handler);

        await new ApiProcedures(client, OsType.Windows).DownloadFiles(_root, [Entry(Optional)], 2);

        Assert.That(handler.Attempts, Is.EqualTo(1));
        Assert.That(File.ReadAllBytes(path + ".disabled"), Is.EqualTo(Payload));
        Assert.That(File.Exists(path), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ToggleOptionalModValidatesDisabledFile(bool valid)
    {
        using var manager = new GmlClientManager(_root, "http://localhost/", new GameLoader(), "test", OsType.Windows);
        var path = Path.Combine(_root, Optional);
        var disabled = path + ".disabled";
        var content = valid ? "verified" : "tampered";
        File.WriteAllText(disabled, content);

        var result = manager.ToggleOptionalMod(disabled, true, Entry(Optional));

        Assert.That(result, Is.EqualTo(valid));
        Assert.That(File.Exists(path), Is.EqualTo(valid));
        Assert.That(File.Exists(disabled), Is.EqualTo(!valid));
        Assert.That(File.ReadAllText(valid ? path : disabled), Is.EqualTo(content));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ToggleOptionalModDoesNotOverwriteSecondCopy(bool enable)
    {
        using var manager = new GmlClientManager(_root, "http://localhost/", new GameLoader(), "test", OsType.Windows);
        var path = Path.Combine(_root, Optional);
        var disabled = path + ".disabled";
        File.WriteAllBytes(path, Payload);
        File.WriteAllBytes(disabled, Payload);

        var result = manager.ToggleOptionalMod(enable ? disabled : path, enable, Entry(Optional));

        Assert.That(result, Is.False);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(Payload));
        Assert.That(File.ReadAllBytes(disabled), Is.EqualTo(Payload));
    }

    [Test]
    public void ToggleOptionalModRequiresManifestToEnable()
    {
        using var manager = new GmlClientManager(_root, "http://localhost/", new GameLoader(), "test", OsType.Windows);
        var path = Path.Combine(_root, Optional);
        var disabled = path + ".disabled";
        File.WriteAllBytes(disabled, Payload);

        var result = manager.ToggleOptionalMod(disabled, true);

        Assert.That(result, Is.False);
        Assert.That(File.Exists(path), Is.False);
        Assert.That(File.ReadAllBytes(disabled), Is.EqualTo(Payload));
    }

    [Test]
    public void ToggleOptionalModRejectsNonOptionalFile()
    {
        using var manager = new GmlClientManager(_root, "http://localhost/", new GameLoader(), "test", OsType.Windows);
        var entry = Entry();
        var path = Path.Combine(_root, entry.Directory);
        var disabled = path + ".disabled";
        File.WriteAllBytes(disabled, Payload);

        var result = manager.ToggleOptionalMod(disabled, true, entry);

        Assert.That(result, Is.False);
        Assert.That(File.Exists(path), Is.False);
        Assert.That(File.ReadAllBytes(disabled), Is.EqualTo(Payload));
    }

    [Test]
    public void ToggleOptionalModRejectsMismatchedManifestEntry()
    {
        using var manager = new GmlClientManager(_root, "http://localhost/", new GameLoader(), "test", OsType.Windows);
        var path = Path.Combine(_root, Optional);
        var disabled = path + ".disabled";
        File.WriteAllBytes(disabled, Payload);

        var result = manager.ToggleOptionalMod(disabled, true, Entry());

        Assert.That(result, Is.False);
        Assert.That(File.Exists(path), Is.False);
        Assert.That(File.ReadAllBytes(disabled), Is.EqualTo(Payload));
    }

    [TestCase(0)]
    [TestCase(3)]
    [TestCase(24)]
    [Platform("Win")]
    public async Task VisibleProgressSurvivesQueuedStageChanges(int count)
    {
        await using var server = new LocalServer();
        var loader = new GameLoader();
        using var manager = new GmlClientManager(_root, server.Address, loader, "test", OsType.Windows);
        var profile = Profile(Enumerable.Range(0, count).Select(i => Entry($"{ProfilePath}/mods/{i}.jar")).ToArray());
        var scheduler = new HistoricalScheduler();
        var view = new LaunchProgress();
        var frames = new List<(LaunchStage? Stage, string? Count, int? Percent)>();
        var launched = false;
        loader.GameLaunched.Subscribe(_ => launched = true);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await view.RunAsync(manager, scheduler, state =>
        {
            if (state.IsProcessing)
            {
                if (state.Percentage == 100) Assert.That(state.VisiblePercentage, Is.EqualTo("100%"));
                frames.Add((state.Stage, state.VisibleCount, state.Percentage));
            }
        }, async () =>
        {
            await loader.StartGameAsync(new() { Data = profile }, true, timeout.Token);
            scheduler.Start();
        });
        var complete = frames.FindIndex(x => x == (LaunchStage.Downloading, $"{count}/{count}", 100));
        Assert.That(complete, Is.GreaterThanOrEqualTo(0));
        Assert.That(frames.FindIndex(x => x.Stage == LaunchStage.VerifyingDownload), Is.GreaterThan(complete));
        Assert.That(frames.Last(), Is.EqualTo((LaunchStage.Starting, $"{count}/{count}", 100)));
        Assert.That(launched, Is.True);
        Assert.That(view.IsProcessing, Is.False);
        Assert.That(view.Percentage, Is.Null);
        Assert.That(server.Requests, Is.EqualTo(count));
    }

    [Test, Platform("Win")]
    public async Task ReplacedAfterVerifiedHttpDownloadIsRejected()
    {
        await using var server = new LocalServer();
        var loader = new GameLoader();
        using var manager = new GmlClientManager(_root, server.Address, loader, "test", OsType.Windows);
        var path = Path.Combine(_root, Mod);
        var launched = false;
        var replaced = false;
        loader.GameLaunched.Subscribe(_ => launched = true);
        loader.StageChanged.Subscribe(stage =>
        {
            if (stage != LaunchStage.CreatingProcess) return;
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(Payload));
            File.WriteAllText(path, "tampered");
            replaced = true;
        });
        Assert.ThrowsAsync<FileLoadException>(() => loader.StartGameAsync(new() { Data = Profile(Entry()) }, true));
        Assert.That(replaced, Is.True);
        Assert.That(launched, Is.False);
        Assert.That(server.Requests, Is.EqualTo(1));
    }

    [Test, Platform("Win")]
    public void LockedExecutableAbortsWithinBound()
    {
        var loader = new GameLoader();
        using var manager = new GmlClientManager(_root, "http://localhost/", loader, "test", OsType.Windows);
        using var locked = File.Create(Path.Combine(_root, Mod));
        var launched = false;
        loader.GameLaunched.Subscribe(_ => launched = true);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.ThrowsAsync<LockedGameFileException>(() =>
            loader.StartGameAsync(new() { Data = Profile() }, true).WaitAsync(TimeSpan.FromSeconds(3)));
        TestContext.Progress.WriteLine($"LockedGameFileException after {watch.ElapsedMilliseconds} ms");
        Assert.That(launched, Is.False);
    }

    [TestCase(404, "")]
    [TestCase(200, "bad")]
    [TestCase(200, "tampered")]
    public async Task FailedLaunchResetsVisibleState(int status, string body)
    {
        await using var server = new LocalServer(body, status);
        var loader = new GameLoader();
        using var manager = new GmlClientManager(_root, server.Address, loader, "test", OsType.Windows);
        var path = Path.Combine(_root, Mod);
        File.WriteAllText(path, "original");
        var launched = false;
        loader.GameLaunched.Subscribe(_ => launched = true);
        var view = new LaunchProgress();
        var processing = false;
        var error = Assert.ThrowsAsync(status == 404 ? typeof(HttpRequestException) : typeof(InvalidDataException),
            () => view.RunAsync(manager, ImmediateScheduler.Instance, state => processing = state.IsProcessing,
                () => loader.StartGameAsync(new() { Data = Profile(Entry()) }, true)));
        Assert.That(error!.Message, Is.Not.Empty);
        Assert.That(launched || processing, Is.False);
        Assert.That(File.ReadAllText(path), Is.EqualTo("original"));
        Assert.That(Directory.GetFiles(_root, "*.part", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public async Task UnknownExecutableDtoReportsActualSize()
    {
        File.WriteAllBytes(Path.Combine(_root, Mod), Payload);
        var scan = await new SystemIoProcedures(_root, OsType.Windows).ValidateFilesAsync(Profile(), _root);
        Assert.That(scan.ToDelete.Single().Size, Is.EqualTo(Payload.Length));
    }

    [TestCase("../other/foreign.dll")]
    [TestCase("shared data/libraries/../../outside.jar")]
    [TestCase("C:/Windows/bad.dll")]
    [TestCase("/etc/bad.so")]
    [TestCase(@"\\server\share\bad.dll")]
    [TestCase("//server/share/bad.jar")]
    public void RejectsEscapesBeforeEnumerationOrWatcherSetup(string relative)
    {
        var io = new SystemIoProcedures(_root, OsType.Windows);
        var profile = Profile(Entry(relative));
        Assert.ThrowsAsync<InvalidDataException>(() => io.ValidateFilesAsync(profile, _root));
        profile.ReleativePath = relative;
        Assert.ThrowsAsync<InvalidDataException>(() => io.ValidateFilesAsync(profile, _root));
        Assert.Throws<InvalidDataException>(() => SystemIoProcedures.ResolveInstallationPath(_root, relative));
    }

    [TestCase("root")]
    [TestCase("directory")]
    [TestCase("file")]
    public void RejectsReparsePoints(string kind)
    {
        var root = Path.Combine(_root, "links");
        var target = Path.Combine(_root, "target");
        Directory.CreateDirectory(target);
        var file = Path.Combine(target, "foreign.jar");
        File.WriteAllBytes(file, Payload);
        if (kind == "root") Directory.CreateSymbolicLink(root, target);
        else Directory.CreateDirectory(root);
        if (kind == "directory") Directory.CreateSymbolicLink(Path.Combine(root, "mods"), target);
        if (kind == "file") File.CreateSymbolicLink(Path.Combine(root, "foreign.jar"), file);
        var key = kind == "directory" ? "mods/foreign.jar" : "foreign.jar";
        Assert.Throws<IOException>(() => SystemIoProcedures.ResolveInstallationPath(root, key));
        Assert.That(File.ReadAllBytes(file), Is.EqualTo(Payload));
    }

    [Test]
    public void GeneratedOutputsRequireExactVersionContentAndSource()
    {
        const string prefix = "game data/SVO-Trigger/";
        const string source = prefix + "mods/SVO-Flashback-1.21.1-0.39.10-svo-optional-mod.jar";
        const string output = prefix + ".cache/connector/Flashback-0.39.10-for-MC1.21.1_mapped_moj_1.21.1.jar";
        const string hash = "0869c21fef34d66375521e4e8b5f4deec318a56d6a86adaba752c02da52eafc8";
        var profile = Profile();
        profile.ProfileName = "SVO-Trigger";
        profile.ReleativePath = prefix.TrimEnd('/');
        profile.ClientVersion = "1.21.1";
        profile.LaunchVersion = "neoforge-21.1.268";
        var sources = new Dictionary<string, string> { [source] = "7b2c04c814001bed4accfccafe44b7e5a9ceb30d" };
        var accepted = new List<string>();
        void Scan(string digest) => GeneratedExecutables.AcceptVerified(profile, sources,
            [output, output + ".jar", prefix + "client/neoforge-21.1.268/natives/foreign.dll"], _ => digest, accepted.Add);
        Scan("wrong");
        Assert.That(accepted, Is.Empty);
        Scan(hash);
        Assert.That(accepted, Is.EqualTo(new[] { output }));
        accepted.Clear();
        profile.LaunchVersion = "different";
        Scan(hash);
        profile.LaunchVersion = "neoforge-21.1.268";
        sources.Clear();
        Scan(hash);
        Assert.That(accepted, Is.Empty);
    }

    [TestCase("../foreign.dll")]
    [TestCase("shared data/libraries/../../outside.jar")]
    [TestCase(@"\\server\share\foreign.dll")]
    [Platform("Win")]
    public void ProcessRejectsUnsafeWatcherDirectories(string path)
    {
        using var client = Client(new Handler(() => throw new AssertionException("Unexpected HTTP")));
        var api = new ApiProcedures(client, OsType.Windows);
        Assert.Throws<InvalidDataException>(() => { _ = api.GetProcess(Profile(Entry(path)), _root, OsType.Windows); });
    }

    [Test, Platform("Win")]
    public void LinkedWatcherAndScanRootAreRejected()
    {
        var path = Path.Combine(_root, ProfilePath, "libraries");
        var target = Directory.CreateDirectory(Path.Combine(_root, "external"));
        Directory.CreateSymbolicLink(path, target.FullName);
        using var client = Client(new Handler(() => throw new AssertionException("Unexpected HTTP")));
        var api = new ApiProcedures(client, OsType.Windows);
        Assert.Throws<IOException>(() => { _ = api.GetProcess(Profile(), _root, OsType.Windows); });
        var io = new SystemIoProcedures(_root, OsType.Windows);
        Assert.ThrowsAsync<IOException>(() => io.ValidateFilesAsync(Profile(), _root));
    }

    [Test]
    public async Task StartupFallsBackWithoutBlocking()
    {
        await using var primary = new LocalServer("", 503);
        await using var fallback = new LocalServer();
        using var manager = new GmlClientManager(_root, primary.Address, new GameLoader(), "test", OsType.Windows);
        Assert.That(await manager.SelectBackendAsync(fallback.Address), Is.True);
        Assert.That(manager.HostUri.AbsoluteUri, Is.EqualTo(fallback.Address));
        Assert.That(primary.Requests, Is.EqualTo(2));
        Assert.That(fallback.Requests, Is.EqualTo(1));
    }

    [Test]
    public async Task LauncherMetadataReadsPlatformDigest()
    {
        var digest = Convert.ToHexString(SHA256.HashData(Payload));
        using var client = Client(new Handler(() => new HttpResponseMessage
        {
            Content = new StringContent("{\"data\":{\"win-x64\":{\"sha256\":\"" + digest + "\"}}}")
        }));
        var api = new ApiProcedures(client, OsType.Windows);
        var version = await api.GetActualVersion(OsType.Windows, System.Runtime.InteropServices.Architecture.X64);
        Assert.That((version as LauncherRelease)?.Sha256, Is.EqualTo(digest));
    }

    [TestCase("missing")]
    [TestCase("wrong")]
    [TestCase("valid")]
    public async Task LauncherRequiresDigest(string mode)
    {
        var handler = new Handler(() => new HttpResponseMessage { Content = new ByteArrayContent(Payload) });
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
        var api = new ApiProcedures(client, OsType.Windows);
        var version = new LauncherRelease
        {
            Guid = "test", Sha256 = mode == "missing" ? null : mode == "wrong" ? new string('0', 64) :
                Convert.ToHexString(SHA256.HashData(Payload))
        };
        var target = Path.Combine(_root, "launcher.bin");
        Task Download() => api.DownloadLauncher(version, target, new System.Reactive.Subjects.Subject<int>(), default);
        if (mode == "valid") await Download();
        else Assert.ThrowsAsync<InvalidDataException>(Download);
        Assert.That(File.Exists(target), Is.EqualTo(mode == "valid"));
        Assert.That(File.Exists(target + ".part"), Is.False);
    }
}
