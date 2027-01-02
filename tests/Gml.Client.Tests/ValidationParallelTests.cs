using System.Security.Cryptography;
using Gml.Client.Helpers;
using Gml.Dto.Files;
using Gml.Dto.Profile;
using Gml.Web.Api.Domains.System;

namespace Gml.Client.Tests;

public class ValidationParallelTests
{
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Directory.CreateTempSubdirectory("gml-validation-").FullName;
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_root, true);

    [Test]
    public async Task ParallelValidationReportsProgressAndKeepsTamperDetection()
    {
        const int count = 10;
        var mods = Path.Combine(_root, "game data", "test", "mods");
        Directory.CreateDirectory(mods);
        var files = new List<ProfileFileReadDto>();
        var expectedUpdates = new HashSet<string>();
        var payload = new byte[64 * 1024];

        for (var i = 0; i < count; i++)
        {
            var name = $"mod{i}.jar";
            var local = Path.Combine(mods, name);
            var content = (byte[])payload.Clone();
            BitConverter.GetBytes(i + 1).CopyTo(content, 0);
            File.WriteAllBytes(local, content);

            var expected = (byte[])content.Clone();
            if (i % 2 == 1)
            {
                expected[^1] ^= 0xFF;
                expectedUpdates.Add($"game data/test/mods/{name}");
            }

            files.Add(new ProfileFileReadDto
            {
                Name = name,
                Directory = $"game data/test/mods/{name}",
                Size = content.Length,
                Hash = Convert.ToHexString(SHA1.HashData(expected)).ToLowerInvariant()
            });
        }

        File.WriteAllBytes(Path.Combine(mods, "foreign.jar"), payload);
        var profile = new ProfileReadInfoDto
        {
            ProfileName = "test",
            ReleativePath = "game data/test",
            Files = files,
            WhiteListFiles = [],
            WhiteListFolders = []
        };
        var progress = new List<(int Loaded, int Total)>();
        var procedures = new SystemIoProcedures(_root, OsType.Windows);

        var result = await procedures.ValidateFilesAsync(profile, _root,
            progress: (loaded, total) =>
            {
                lock (progress)
                    progress.Add((loaded, total));
            });

        Assert.That(result.ToUpdate.Select(file => Normalize(file.Directory)), Is.EquivalentTo(expectedUpdates));
        Assert.That(result.ToDelete.Select(file => Normalize(file.Directory)), Does.Contain("game data/test/mods/foreign.jar"));
        Assert.That(progress, Has.Count.EqualTo(count + 1));
        Assert.That(progress.Select(item => item.Loaded), Is.EqualTo(Enumerable.Range(0, count + 1)));
        Assert.That(progress.Select(item => item.Total), Is.All.EqualTo(count));
    }

    private static string Normalize(string path) =>
        SystemIoProcedures.NormalizePath(path).Replace(Path.DirectorySeparatorChar, '/');
}
