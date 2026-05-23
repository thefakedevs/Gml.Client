using System.Diagnostics;
using System.Reflection;
using Gml.Client.Helpers;
using Gml.Dto.Files;

namespace Gml.Client.Tests;

public class ProfileFileWatcherSecurityTests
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
    public async Task Watcher_ReportsAllowedJarDeletion()
    {
        var modPath = Path.Combine(_rootDirectory, "mods", "official.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(modPath)!);
        await File.WriteAllTextAsync(modPath, "official mod");

        using var watcher = new ProfileFileWatcher(
            Path.Combine(_rootDirectory, "mods"),
            [new ProfileFileReadDto { Directory = "game data/test/mods/official.jar" }],
            Process.GetCurrentProcess(),
            needKill: false,
            includeSubdirectories: true);

        var changedPath = ObserveIntegrityEvent(watcher);

        File.Delete(modPath);

        Assert.That(Normalize(await changedPath), Is.EqualTo(Normalize(modPath)));
    }

    [Test]
    public async Task Watcher_ReportsNestedLibraryJarChange()
    {
        var libraryPath = Path.Combine(_rootDirectory, "libraries", "custom", "official.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(libraryPath)!);
        await File.WriteAllTextAsync(libraryPath, "official library");

        using var watcher = new ProfileFileWatcher(
            Path.Combine(_rootDirectory, "libraries"),
            [new ProfileFileReadDto { Directory = "game data/test/libraries/custom/official.jar" }],
            Process.GetCurrentProcess(),
            needKill: false,
            includeSubdirectories: true);

        var changedPath = ObserveIntegrityEvent(watcher);

        await File.AppendAllTextAsync(libraryPath, " changed");

        Assert.That(
            Normalize(await changedPath),
            Does.StartWith(Normalize(Path.Combine(_rootDirectory, "libraries"))));
    }

    private static Task<string> ObserveIntegrityEvent(ProfileFileWatcher watcher)
    {
        var source = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var eventInfo = typeof(ProfileFileWatcher).GetEvent(
            "FileAdded",
            BindingFlags.Instance | BindingFlags.NonPublic);

        EventHandler<string> handler = (_, path) => source.TrySetResult(path);
        eventInfo!.GetAddMethod(nonPublic: true)!.Invoke(watcher, [handler]);

        return source.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static string Normalize(string path)
    {
        return Path.GetFullPath(path).Replace('\\', '/');
    }
}
