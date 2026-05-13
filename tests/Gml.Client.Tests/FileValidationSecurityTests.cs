using System.Security.Cryptography;
using Gml.Client.Helpers;
using Gml.Dto.Files;
using Gml.Dto.Profile;
using Gml.Web.Api.Domains.System;

namespace Gml.Client.Tests;

public class FileValidationSecurityTests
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
    public async Task ValidateFilesAsync_DeletesUnknownDisabledJar()
    {
        var localPath = Path.Combine(_rootDirectory, "game data", "test", "mods", "foreign.jar.disabled");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, "foreign mod");

        var profile = CreateProfile();
        var procedures = new SystemIoProcedures(_rootDirectory, OsType.Windows);

        var result = await procedures.ValidateFilesAsync(profile, _rootDirectory);

        Assert.That(result.ToDelete.Select(file => Normalize(file.Directory)), Does.Contain("game data/test/mods/foreign.jar.disabled"));
    }

    [Test]
    public async Task ValidateFilesAsync_KeepsValidDisabledOptionalMod()
    {
        const string content = "official optional mod";
        var localPath = Path.Combine(_rootDirectory, "game data", "test", "mods", "extra-optional-mod.jar.disabled");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, content);

        var profile = CreateProfile(new ProfileFileReadDto
        {
            Name = "extra-optional-mod.jar",
            Directory = "game data/test/mods/extra-optional-mod.jar",
            Size = content.Length,
            Hash = Sha1(localPath)
        });
        var procedures = new SystemIoProcedures(_rootDirectory, OsType.Windows);

        var result = await procedures.ValidateFilesAsync(profile, _rootDirectory);

        Assert.That(result.ToDelete.Select(file => Normalize(file.Directory)), Does.Not.Contain("game data/test/mods/extra-optional-mod.jar.disabled"));
        Assert.That(result.ToUpdate.Select(file => Normalize(file.Directory)), Does.Not.Contain("game data/test/mods/extra-optional-mod.jar"));
    }

    [Test]
    public async Task ValidateFilesAsync_DoesNotWhitelistSiblingFolderByPrefix()
    {
        var localPath = Path.Combine(_rootDirectory, "game data", "test", "mods2", "foreign.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, "foreign mod");

        var profile = CreateProfile();
        profile.WhiteListFolders = [new ProfileFolderReadDto { Path = "mods" }];
        var procedures = new SystemIoProcedures(_rootDirectory, OsType.Windows);

        var result = await procedures.ValidateFilesAsync(profile, _rootDirectory);

        Assert.That(result.ToDelete.Select(file => Normalize(file.Directory)), Does.Contain("game data/test/mods2/foreign.jar"));
    }

    [Test]
    public async Task ValidateFilesAsync_KeepsFilesInRootRelativeWhiteListFolder()
    {
        var localPath = Path.Combine(_rootDirectory, "game data", "test", "logs", "latest.log");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, "local log");

        var profile = CreateProfile();
        profile.WhiteListFolders = [new ProfileFolderReadDto { Path = "game data/test/logs" }];
        var procedures = new SystemIoProcedures(_rootDirectory, OsType.Windows);

        var result = await procedures.ValidateFilesAsync(profile, _rootDirectory);

        Assert.That(result.ToDelete.Select(file => Normalize(file.Directory)), Does.Not.Contain("game data/test/logs/latest.log"));
    }

    [Test]
    public async Task ValidateFilesAsync_KeepsFilesInProfileRelativeWhiteListFolder()
    {
        var localPath = Path.Combine(_rootDirectory, "game data", "test", "logs", "latest.log");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, "local log");

        var profile = CreateProfile();
        profile.WhiteListFolders = [new ProfileFolderReadDto { Path = "logs" }];
        var procedures = new SystemIoProcedures(_rootDirectory, OsType.Windows);

        var result = await procedures.ValidateFilesAsync(profile, _rootDirectory);

        Assert.That(result.ToDelete.Select(file => Normalize(file.Directory)), Does.Not.Contain("game data/test/logs/latest.log"));
    }

    [Test]
    public async Task ValidateFilesAsync_DoesNotKeepUnknownJarWhenModsFolderIsWhitelisted()
    {
        var localPath = Path.Combine(_rootDirectory, "game data", "test", "mods", "foreign.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, "foreign mod");

        var profile = CreateProfile();
        profile.WhiteListFolders = [new ProfileFolderReadDto { Path = "mods" }];
        var procedures = new SystemIoProcedures(_rootDirectory, OsType.Windows);

        var result = await procedures.ValidateFilesAsync(profile, _rootDirectory);

        Assert.That(result.ToDelete.Select(file => Normalize(file.Directory)), Does.Contain("game data/test/mods/foreign.jar"));
    }

    [Test]
    public async Task ValidateFilesAsync_DoesNotKeepUnknownNativeLibraryWhenFolderIsWhitelisted()
    {
        var localPath = Path.Combine(_rootDirectory, "game data", "test", "natives", "inject.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, "native payload");

        var profile = CreateProfile();
        profile.WhiteListFolders = [new ProfileFolderReadDto { Path = "natives" }];
        var procedures = new SystemIoProcedures(_rootDirectory, OsType.Windows);

        var result = await procedures.ValidateFilesAsync(profile, _rootDirectory);

        Assert.That(result.ToDelete.Select(file => Normalize(file.Directory)), Does.Contain("game data/test/natives/inject.dll"));
    }

    [Test]
    public async Task ValidateFilesAsync_KeepsManifestNativeLibraryWithValidHash()
    {
        const string content = "official native library";
        var localPath = Path.Combine(_rootDirectory, "shared data", "libraries", "org", "lwjgl", "lwjgl.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, content);

        var profile = CreateProfile(new ProfileFileReadDto
        {
            Name = "lwjgl.dll",
            Directory = "shared data/libraries/org/lwjgl/lwjgl.dll",
            Size = content.Length,
            Hash = Sha1(localPath)
        });
        var procedures = new SystemIoProcedures(_rootDirectory, OsType.Windows);

        var result = await procedures.ValidateFilesAsync(profile, _rootDirectory);

        Assert.That(result.ToDelete.Select(file => Normalize(file.Directory)), Does.Not.Contain("shared data/libraries/org/lwjgl/lwjgl.dll"));
        Assert.That(result.ToUpdate.Select(file => Normalize(file.Directory)), Does.Not.Contain("shared data/libraries/org/lwjgl/lwjgl.dll"));
    }

    [Test]
    public async Task ValidateFilesAsync_DeletesUnknownSharedNativeLibrary()
    {
        var localPath = Path.Combine(_rootDirectory, "shared data", "libraries", "org", "lwjgl", "inject.so");
        var officialPath = Path.Combine(_rootDirectory, "shared data", "libraries", "org", "lwjgl", "liblwjgl.so");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, "native payload");
        await File.WriteAllTextAsync(officialPath, "official native");

        var profile = CreateProfile(new ProfileFileReadDto
        {
            Name = "liblwjgl.so",
            Directory = "shared data/libraries/org/lwjgl/liblwjgl.so",
            Size = "official native".Length,
            Hash = Sha1(officialPath)
        });
        var procedures = new SystemIoProcedures(_rootDirectory, OsType.Linux);

        var result = await procedures.ValidateFilesAsync(profile, _rootDirectory);

        Assert.That(result.ToDelete.Select(file => Normalize(file.Directory)), Does.Contain("shared data/libraries/org/lwjgl/inject.so"));
    }

    [Test]
    public async Task ValidateFilesAsync_DoesNotDeleteNativeLibraryFromAnotherSharedLibraryDirectory()
    {
        var localPath = Path.Combine(_rootDirectory, "shared data", "libraries", "other", "mod", "libother.so");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, "other profile native");

        var profile = CreateProfile(new ProfileFileReadDto
        {
            Name = "liblwjgl.so",
            Directory = "shared data/libraries/org/lwjgl/liblwjgl.so",
            Size = 0,
            Hash = string.Empty
        });
        var procedures = new SystemIoProcedures(_rootDirectory, OsType.Linux);

        var result = await procedures.ValidateFilesAsync(profile, _rootDirectory);

        Assert.That(result.ToDelete.Select(file => Normalize(file.Directory)), Does.Not.Contain("shared data/libraries/other/mod/libother.so"));
    }

    [Test]
    public async Task ValidateFilesAsync_DoesNotFailWhenManifestNativeLibraryIsAlreadyCoveredByRuntimeScan()
    {
        const string content = "runtime native";
        var localPath = Path.Combine(
            _rootDirectory,
            "shared data",
            "runtime",
            "windows-x64",
            "java-runtime-gamma",
            "bin",
            "api-ms-win-core-console-l1-1-0.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        await File.WriteAllTextAsync(localPath, content);

        var profile = CreateProfile(new ProfileFileReadDto
        {
            Name = "api-ms-win-core-console-l1-1-0.dll",
            Directory = "shared data/runtime/windows-x64/java-runtime-gamma/bin/api-ms-win-core-console-l1-1-0.dll",
            Size = content.Length,
            Hash = Sha1(localPath)
        });
        var procedures = new SystemIoProcedures(_rootDirectory, OsType.Windows);

        var result = await procedures.ValidateFilesAsync(profile, _rootDirectory);

        Assert.That(result.ToDelete.Select(file => Normalize(file.Directory)), Does.Not.Contain(
            "shared data/runtime/windows-x64/java-runtime-gamma/bin/api-ms-win-core-console-l1-1-0.dll"));
        Assert.That(result.ToUpdate.Select(file => Normalize(file.Directory)), Does.Not.Contain(
            "shared data/runtime/windows-x64/java-runtime-gamma/bin/api-ms-win-core-console-l1-1-0.dll"));
    }

    private static ProfileReadInfoDto CreateProfile(params ProfileFileReadDto[] files)
    {
        return new ProfileReadInfoDto
        {
            ProfileName = "test",
            ReleativePath = "game data/test",
            Files = files.ToList(),
            WhiteListFiles = [],
            WhiteListFolders = []
        };
    }

    private static string Sha1(string path)
    {
        using var algorithm = SHA1.Create();
        return SystemHelper.CalculateFileHash(path, algorithm);
    }

    private static string Normalize(string path)
    {
        return SystemIoProcedures.NormalizePath(path).Replace(Path.DirectorySeparatorChar, '/');
    }
}
