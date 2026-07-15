using System.Diagnostics;
using System.Reflection;
using Gml.Client;

namespace Gml.Client.Tests;

public class GameProcessLifetimeGuardTests
{
    [Test]
    [Platform("Win")]
    public async Task WindowsGuard_KillsProcessTreeWhenJobHandleCloses()
    {
        var commandInterpreter = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
        using var gameProcess = Process.Start(new ProcessStartInfo
        {
            FileName = commandInterpreter,
            Arguments = "/d /c ping -t 127.0.0.1 > nul",
            UseShellExecute = false,
            CreateNoWindow = true
        });

        Assert.That(gameProcess, Is.Not.Null);

        var guardType = typeof(GameLoader).Assembly.GetType("Gml.Client.GameProcessLifetimeGuard");
        var attachMethod = guardType!.GetMethod("Attach", BindingFlags.Static | BindingFlags.NonPublic);
        var guard = (IDisposable)attachMethod!.Invoke(null, [gameProcess!])!;

        guard.Dispose();

        await gameProcess!.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(gameProcess.HasExited, Is.True);
    }
}
