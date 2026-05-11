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
