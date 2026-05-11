using Gml.Client.Helpers;
using Gml.Dto.Profile;
using Gml.Web.Api.Domains.System;

namespace Gml.Client.Tests;

public class JavaSecurityArgumentsTests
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
    public async Task GetProcess_AppendsAttachApiDisableArguments()
    {
        var javaPath = CreateJavaStub();
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(javaPath, "-Xmx1G -cp client.jar net.minecraft.client.Main");

        var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        Assert.That(process.StartInfo.Arguments, Does.Contain("-Djdk.attach.allowAttachSelf=false"));
        Assert.That(process.StartInfo.Arguments, Does.Contain("-XX:+DisableAttachMechanism"));
    }

    [Test]
    public async Task GetProcess_AppendsDisableAttachMechanismAfterProfileArguments()
    {
        var javaPath = CreateJavaStub();
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(javaPath, "-XX:-DisableAttachMechanism -cp client.jar net.minecraft.client.Main");

        var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        Assert.That(
            process.StartInfo.Arguments.LastIndexOf("-XX:+DisableAttachMechanism", StringComparison.Ordinal),
            Is.GreaterThan(process.StartInfo.Arguments.LastIndexOf("-XX:-DisableAttachMechanism", StringComparison.Ordinal)));
    }

    private string CreateJavaStub()
    {
        var javaPath = Path.Combine(_rootDirectory, "runtime", "bin", "java.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(javaPath)!);
        File.WriteAllText(javaPath, string.Empty);

        return javaPath;
    }

    private static ProfileReadInfoDto CreateProfile(string javaPath, string arguments)
    {
        return new ProfileReadInfoDto
        {
            ProfileName = "test",
            ReleativePath = "game data/test",
            JavaPath = javaPath,
            Arguments = arguments,
            Files = [],
            WhiteListFiles = [],
            WhiteListFolders = []
        };
    }
}
