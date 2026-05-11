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
    public async Task GetProcess_InsertsAttachApiDisableArgumentsBeforeMainClass()
    {
        var javaPath = CreateJavaStub();
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(
            javaPath,
            "-Xmx1G -cp client.jar cpw.mods.bootstraplauncher.BootstrapLauncher --username player --launchTarget forgeclient");

        var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        Assert.That(
            process.StartInfo.Arguments.IndexOf("-Djdk.attach.allowAttachSelf=false", StringComparison.Ordinal),
            Is.LessThan(process.StartInfo.Arguments.IndexOf("cpw.mods.bootstraplauncher.BootstrapLauncher", StringComparison.Ordinal)));
        Assert.That(
            process.StartInfo.Arguments.IndexOf("-XX:+DisableAttachMechanism", StringComparison.Ordinal),
            Is.LessThan(process.StartInfo.Arguments.IndexOf("cpw.mods.bootstraplauncher.BootstrapLauncher", StringComparison.Ordinal)));
        Assert.That(
            process.StartInfo.Arguments.IndexOf("-XX:+DisableAttachMechanism", StringComparison.Ordinal),
            Is.GreaterThan(process.StartInfo.Arguments.IndexOf("client.jar", StringComparison.Ordinal)));
    }

    [Test]
    public async Task GetProcess_InsertsAttachApiDisableArgumentsBeforeJarLauncher()
    {
        var javaPath = CreateJavaStub();
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(javaPath, "-Xmx1G -jar server.jar --nogui");

        var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        Assert.That(
            process.StartInfo.Arguments.IndexOf("-XX:+DisableAttachMechanism", StringComparison.Ordinal),
            Is.LessThan(process.StartInfo.Arguments.IndexOf("-jar server.jar", StringComparison.Ordinal)));
    }

    [Test]
    public async Task GetProcess_AppendsDisableAttachMechanismAfterUnsafeEnableArgument()
    {
        var javaPath = CreateJavaStub();
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(javaPath, "-XX:-DisableAttachMechanism -cp client.jar net.minecraft.client.Main");

        var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        Assert.That(
            process.StartInfo.Arguments.LastIndexOf("-XX:+DisableAttachMechanism", StringComparison.Ordinal),
            Is.GreaterThan(process.StartInfo.Arguments.LastIndexOf("-XX:-DisableAttachMechanism", StringComparison.Ordinal)));
    }

    [Test]
    public async Task GetProcess_RemovesNativeInjectionArguments()
    {
        var javaPath = CreateJavaStub();
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(
            javaPath,
            "-agentpath:C:\\temp\\inject.dll -agentlib:jdwp -Xrunjdwp -Djava.library.path=C:\\temp -cp client.jar net.minecraft.client.Main");

        var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        Assert.That(process.StartInfo.Arguments, Does.Not.Contain("-agentpath:"));
        Assert.That(process.StartInfo.Arguments, Does.Not.Contain("-agentlib:"));
        Assert.That(process.StartInfo.Arguments, Does.Not.Contain("-Xrun"));
        Assert.That(process.StartInfo.Arguments, Does.Not.Contain("-Djava.library.path="));
        Assert.That(process.StartInfo.Arguments, Does.Contain("-cp client.jar"));
        Assert.That(
            process.StartInfo.Arguments.IndexOf("-XX:+DisableAttachMechanism", StringComparison.Ordinal),
            Is.LessThan(process.StartInfo.Arguments.IndexOf("net.minecraft.client.Main", StringComparison.Ordinal)));
    }

    [Test]
    public async Task GetProcess_KeepsNativeLibraryPathInsideInstallationDirectory()
    {
        var javaPath = CreateJavaStub();
        var nativesPath = Path.Combine(_rootDirectory, "game data", "test", "natives");
        Directory.CreateDirectory(nativesPath);
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(
            javaPath,
            $"-Djava.library.path=\"{nativesPath}\" -cp client.jar net.minecraft.client.Main");

        var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        Assert.That(process.StartInfo.Arguments, Does.Contain("-Djava.library.path="));
        Assert.That(process.StartInfo.Arguments, Does.Contain(nativesPath));
    }

    [Test]
    public async Task GetProcess_ResolvesRelativeNativeLibraryPathFromProfileDirectory()
    {
        var javaPath = CreateJavaStub();
        var profileNativesPath = Path.Combine(_rootDirectory, "game data", "test", "natives");
        Directory.CreateDirectory(profileNativesPath);
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(
            javaPath,
            "-Djava.library.path=natives -cp client.jar net.minecraft.client.Main");

        var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        Assert.That(process.StartInfo.Arguments, Does.Contain(profileNativesPath));
    }

    [Test]
    public async Task GetProcess_DoesNotCreateKillWatcherForRuntimeNativeExtractionDirectory()
    {
        var javaPath = CreateJavaStub();
        var profileNativesPath = Path.Combine(_rootDirectory, "game data", "test", "natives");
        Directory.CreateDirectory(profileNativesPath);
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(
            javaPath,
            "-Djava.library.path=natives -Dorg.lwjgl.system.SharedLibraryExtractPath=natives -cp client.jar net.minecraft.client.Main");

        await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        var watchersField = typeof(ApiProcedures).GetField(
            "_fileWatchers",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var watchers = (System.Collections.IDictionary)watchersField!.GetValue(api)!;
        var profileWatchers = (System.Collections.ICollection)watchers["test"]!;

        Assert.That(profileWatchers.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task GetProcess_RemovesUnsafeNativeLibraryPathEntries()
    {
        var javaPath = CreateJavaStub();
        var safeNativesPath = Path.Combine(_rootDirectory, "game data", "test", "natives");
        Directory.CreateDirectory(safeNativesPath);
        var unsafeNativesPath = Path.Combine(Path.GetTempPath(), "inject");
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(
            javaPath,
            $"-Djava.library.path=\"{safeNativesPath}{Path.PathSeparator}{unsafeNativesPath}\" -cp client.jar net.minecraft.client.Main");

        var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        Assert.That(process.StartInfo.Arguments, Does.Contain(safeNativesPath));
        Assert.That(process.StartInfo.Arguments, Does.Not.Contain(unsafeNativesPath));
    }

    [Test]
    public async Task GetProcess_KeepsJava21NativeAccessArgument()
    {
        var javaPath = CreateJavaStub();
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(
            javaPath,
            "--enable-native-access=ALL-UNNAMED -cp client.jar net.minecraft.client.Main");

        var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        Assert.That(process.StartInfo.Arguments, Does.Contain("--enable-native-access=ALL-UNNAMED"));
    }

    [Test]
    public async Task GetProcess_DoesNotRewriteUntouchedQuotedArguments()
    {
        var javaPath = CreateJavaStub();
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(
            javaPath,
            "-Dcustom.path=\"folder with spaces\" -cp \"client jar.jar\" net.minecraft.client.Main");

        var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        Assert.That(process.StartInfo.Arguments, Does.Contain("-Dcustom.path=\"folder with spaces\""));
        Assert.That(process.StartInfo.Arguments, Does.Contain("-cp \"client jar.jar\""));
    }

    [Test]
    public async Task GetProcess_RemovesUntrustedJavaAgentButKeepsAuthlibInjector()
    {
        var javaPath = CreateJavaStub();
        var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
        var profile = CreateProfile(
            javaPath,
            "-javaagent:C:\\temp\\evil.jar -javaagent:{localPath}\\clients\\authlib-injector.jar=https://example.com -cp client.jar net.minecraft.client.Main");

        var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

        Assert.That(process.StartInfo.Arguments, Does.Not.Contain("evil.jar"));
        Assert.That(process.StartInfo.Arguments, Does.Contain("authlib-injector.jar"));
    }

    [Test]
    public async Task GetProcess_RemovesDangerousEnvironmentVariables()
    {
        Environment.SetEnvironmentVariable("JAVA_TOOL_OPTIONS", "-agentpath:C:\\temp\\inject.dll");
        Environment.SetEnvironmentVariable("LD_PRELOAD", "/tmp/inject.so");
        Environment.SetEnvironmentVariable("DYLD_INSERT_LIBRARIES", "/tmp/inject.dylib");

        try
        {
            var javaPath = CreateJavaStub();
            var api = new ApiProcedures(new HttpClient { BaseAddress = new Uri("https://example.com") }, OsType.Windows);
            var profile = CreateProfile(javaPath, "-cp client.jar net.minecraft.client.Main");

            var process = await api.GetProcess(profile, _rootDirectory, OsType.Windows);

            Assert.That(process.StartInfo.Environment.ContainsKey("JAVA_TOOL_OPTIONS"), Is.False);
            Assert.That(process.StartInfo.Environment.ContainsKey("LD_PRELOAD"), Is.False);
            Assert.That(process.StartInfo.Environment.ContainsKey("DYLD_INSERT_LIBRARIES"), Is.False);
            Assert.That(process.StartInfo.Environment["PATH"], Does.StartWith(Path.GetDirectoryName(javaPath)!));
        }
        finally
        {
            Environment.SetEnvironmentVariable("JAVA_TOOL_OPTIONS", null);
            Environment.SetEnvironmentVariable("LD_PRELOAD", null);
            Environment.SetEnvironmentVariable("DYLD_INSERT_LIBRARIES", null);
        }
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
