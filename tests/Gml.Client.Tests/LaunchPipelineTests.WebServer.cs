using System.Security.Cryptography;
using System.Text;
using Gml.Client.Helpers;
using Gml.Web.Api.Domains.System;

namespace Gml.Client.Tests;

public partial class LaunchPipelineTests
{
    private const string WebConfig = "game data/SVO-Trigger/kubejs/config/web_server.json";
    private const string Template = """{"enabled":false,"port":8080,"public_address":"","auth":"fixture"}""";

    [TestCase(null)]
    [TestCase("")]
    [TestCase("{")]
    [TestCase("{}")]
    [TestCase("""{"enabled":true,"port":80,"public_address":"","auth":""}""")]
    public async Task WebConfigRepairsOnceAndPreservesRotatedAuth(string? initial)
    {
        await using var server = new LocalServer(Template);
        using var manager = new GmlClientManager(_root, server.Address, new GameLoader(), "test", OsType.Windows);
        var file = Entry("/" + WebConfig);
        file.Size = Encoding.UTF8.GetByteCount(Template);
        file.Hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(Template)));
        var profile = Profile(file);
        profile.ProfileName = "SVO-Trigger";
        profile.ReleativePath = "game data/SVO-Trigger";
        var path = Path.Combine(_root, WebConfig);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (initial != null) File.WriteAllText(path, initial);

        await manager.DownloadNotInstalledFiles(profile);
        Assert.That(File.ReadAllText(path), Is.EqualTo(Template));
        var rotated = Template.Replace("fixture", "local-generated-value");
        File.WriteAllText(path, rotated);
        var counts = new List<int>();
        manager.MaxFileCount.Subscribe(counts.Add);
        await manager.DownloadNotInstalledFiles(profile);
        Assert.That(File.ReadAllText(path), Is.EqualTo(rotated));
        Assert.That(server.Requests, Is.EqualTo(1));
        Assert.That(counts, Is.EqualTo(new[] { 0 }));
    }

    [TestCase("game data/SVO-Trigger/kubejs/config/web_server.json", "SVO-Trigger", true)]
    [TestCase(@"\game data\SVO-Trigger\kubejs\config\web_server.json", "SVO-Trigger", true)]
    [TestCase("game data/SVO-Trigger/kubejs/config2/web_server.json", "SVO-Trigger", false)]
    [TestCase("game data/test/kubejs/config/web_server.json", "test", false)]
    [TestCase("game data/SVO-Trigger/kubejs/config/web_server.json.jar", "SVO-Trigger", false)]
    public async Task LocalWebConfigPolicyIsExact(string relative, string name, bool local)
    {
        var file = Entry(relative);
        var profile = Profile(file);
        profile.ProfileName = name;
        profile.ReleativePath = "game data/" + name;
        var path = Path.Combine(_root, SystemIoProcedures.NormalizePath(relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Template);
        var result = await new SystemIoProcedures(_root, OsType.Windows).ValidateFilesAsync(profile, _root);
        Assert.That(result.ToUpdate.Length, Is.EqualTo(local ? 0 : 1));
    }
}
