using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Gml.Client.Helpers;

internal static class JavaLaunchSecurity
{
    internal const string DisableAttachMechanismArgument = "-XX:+DisableAttachMechanism";
    internal const string DisableSelfAttachArgument = "-Djdk.attach.allowAttachSelf=false";

    private static readonly string[] DangerousExactArguments =
    [
        "-XX:-DisableAttachMechanism",
        "-Xdebug"
    ];

    private static readonly string[] DangerousArgumentPrefixes =
    [
        "-agentpath",
        "-agentlib",
        "-javaagent:",
        "-Xrun"
    ];

    private static readonly string[] NativePathArgumentPrefixes =
    [
        "-Djava.library.path=",
        "-Djna.library.path=",
        "-Dorg.lwjgl.librarypath=",
        "-Dnet.java.games.input.librarypath="
    ];

    private static readonly string[] DangerousEnvironmentVariables =
    [
        "JAVA_TOOL_OPTIONS",
        "_JAVA_OPTIONS",
        "JDK_JAVA_OPTIONS",
        "CLASSPATH",
        "LD_PRELOAD",
        "LD_LIBRARY_PATH",
        "DYLD_INSERT_LIBRARIES",
        "DYLD_LIBRARY_PATH",
        "DYLD_FALLBACK_LIBRARY_PATH"
    ];

    internal static string HardenArguments(string arguments, string installationDirectory, string workingDirectory)
    {
        var sanitizedArguments = Tokenize(arguments)
            .Select(argument => SanitizeArgument(argument, installationDirectory, workingDirectory))
            .Where(argument => argument is not null)
            .Select(argument => argument!)
            .ToList();

        InsertJavaSecurityArguments(sanitizedArguments);

        return string.Join(" ", sanitizedArguments.Select(argument => argument.Original));
    }

    internal static void HardenEnvironment(ProcessStartInfo startInfo, string installationDirectory)
    {
        RemoveDangerousEnvironmentVariables(startInfo);

        var javaDirectory = Path.GetDirectoryName(startInfo.FileName);
        if (string.IsNullOrWhiteSpace(javaDirectory))
        {
            return;
        }

        SetEnvironmentVariable(startInfo, "PATH", BuildSafePath(javaDirectory, installationDirectory, startInfo.Environment));
    }

    private static void InsertJavaSecurityArguments(List<CommandLineArgument> arguments)
    {
        var insertIndex = GetApplicationArgumentIndex(arguments);

        arguments.Insert(insertIndex, new CommandLineArgument(DisableSelfAttachArgument, DisableSelfAttachArgument));
        arguments.Insert(insertIndex + 1, new CommandLineArgument(DisableAttachMechanismArgument, DisableAttachMechanismArgument));
    }

    private static int GetApplicationArgumentIndex(IReadOnlyList<CommandLineArgument> arguments)
    {
        var skipNext = false;

        for (var index = 0; index < arguments.Count; index++)
        {
            var value = arguments[index].Value;

            if (skipNext)
            {
                skipNext = false;
                continue;
            }

            if (IsApplicationLauncherOption(value) || value.StartsWith("@", StringComparison.Ordinal))
            {
                return index;
            }

            if (IsJavaOptionWithSeparateValue(value))
            {
                skipNext = true;
                continue;
            }

            if (value.StartsWith("-", StringComparison.Ordinal))
            {
                continue;
            }

            return index;
        }

        return arguments.Count;
    }

    private static bool IsApplicationLauncherOption(string argument)
    {
        return argument.Equals("-jar", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("-m", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("--module", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsJavaOptionWithSeparateValue(string argument)
    {
        return argument.Equals("-cp", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("-classpath", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("--class-path", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("-p", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("--module-path", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("--upgrade-module-path", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("--add-modules", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("--limit-modules", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("--add-exports", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("--add-opens", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("--add-reads", StringComparison.OrdinalIgnoreCase) ||
               argument.Equals("--patch-module", StringComparison.OrdinalIgnoreCase);
    }

    private static CommandLineArgument? SanitizeArgument(CommandLineArgument argument, string installationDirectory, string workingDirectory)
    {
        if (DangerousExactArguments.Any(item => item.Equals(argument.Value, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        if (TrySanitizeNativePathArgument(argument.Value, installationDirectory, workingDirectory, out var sanitizedNativePathArgument))
        {
            return sanitizedNativePathArgument is null
                ? null
                : new CommandLineArgument(QuoteArgument(sanitizedNativePathArgument), sanitizedNativePathArgument);
        }

        if (DangerousArgumentPrefixes.Any(prefix => argument.Value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            return IsAllowedJavaAgent(argument.Value, installationDirectory, workingDirectory) ? argument : null;
        }

        return argument;
    }

    private static bool IsAllowedJavaAgent(string argument, string installationDirectory, string workingDirectory)
    {
        if (!argument.StartsWith("-javaagent:", StringComparison.OrdinalIgnoreCase) ||
            argument.IndexOf("authlib-injector", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return false;
        }

        var agentPath = argument.Substring("-javaagent:".Length);
        var optionSeparatorIndex = agentPath.IndexOf('=');

        if (optionSeparatorIndex >= 0)
        {
            agentPath = agentPath.Substring(0, optionSeparatorIndex);
        }

        return NativeLibrarySecurity.IsPathInsideRoot(installationDirectory, agentPath, workingDirectory);
    }

    private static bool TrySanitizeNativePathArgument(
        string argument,
        string installationDirectory,
        string workingDirectory,
        out string? sanitizedArgument)
    {
        sanitizedArgument = null;
        var prefix = NativePathArgumentPrefixes.FirstOrDefault(item =>
            argument.StartsWith(item, StringComparison.OrdinalIgnoreCase));

        if (prefix is null)
        {
            return false;
        }

        var safePaths = GetSafeNativePaths(argument, installationDirectory, workingDirectory).ToArray();

        if (safePaths.Length == 0)
        {
            return true;
        }

        sanitizedArgument = prefix + string.Join(Path.PathSeparator.ToString(), safePaths);
        return true;
    }

    private static IEnumerable<string> GetSafeNativePaths(
        string argument,
        string installationDirectory,
        string workingDirectory)
    {
        var prefix = NativePathArgumentPrefixes.FirstOrDefault(item =>
            argument.StartsWith(item, StringComparison.OrdinalIgnoreCase));

        if (prefix is null)
        {
            yield break;
        }

        var value = argument.Substring(prefix.Length);

        foreach (var path in value.Split(Path.PathSeparator))
        {
            if (NativeLibrarySecurity.IsPathInsideRoot(installationDirectory, path, workingDirectory))
            {
                var resolved = NativeLibrarySecurity.ResolvePath(path, workingDirectory);
                SystemIoProcedures.CheckWritePath(installationDirectory, resolved);
                yield return resolved;
            }
        }
    }

    private static void RemoveDangerousEnvironmentVariables(ProcessStartInfo startInfo)
    {
        foreach (var variable in DangerousEnvironmentVariables)
        {
            var key = startInfo.Environment.Keys
                .Cast<string>()
                .FirstOrDefault(candidate => candidate.Equals(variable, StringComparison.OrdinalIgnoreCase));

            if (key is not null)
            {
                startInfo.Environment.Remove(key);
            }
        }
    }

    private static string BuildSafePath(
        string javaDirectory,
        string installationDirectory,
        IDictionary<string, string?> environment)
    {
        var entries = new List<string> { javaDirectory };

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

            if (!string.IsNullOrWhiteSpace(windowsDirectory))
            {
                entries.Add(Path.Combine(windowsDirectory, "System32"));
                entries.Add(windowsDirectory);
            }
        }
        else
        {
            entries.AddRange(["/usr/local/bin", "/usr/bin", "/bin", "/usr/sbin", "/sbin"]);
        }

        var pathKey = environment.Keys
            .FirstOrDefault(candidate => candidate.Equals("PATH", StringComparison.OrdinalIgnoreCase));

        if (pathKey is not null &&
            environment.TryGetValue(pathKey, out var existingPath) &&
            !string.IsNullOrWhiteSpace(existingPath))
        {
            entries.AddRange(existingPath
                .Split(Path.PathSeparator)
                .Where(path => NativeLibrarySecurity.IsPathInsideRoot(installationDirectory, path)));
        }

        return string.Join(Path.PathSeparator, entries.Distinct(NativeLibrarySecurity.PathComparer));
    }

    private static void SetEnvironmentVariable(ProcessStartInfo startInfo, string variable, string value)
    {
        var key = startInfo.Environment.Keys
            .Cast<string>()
            .FirstOrDefault(candidate => candidate.Equals(variable, StringComparison.OrdinalIgnoreCase));

        if (key is not null)
        {
            startInfo.Environment[key] = value;
            return;
        }

        startInfo.Environment[variable] = value;
    }

    private static IEnumerable<CommandLineArgument> Tokenize(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            yield break;
        }

        var original = new StringBuilder();
        var value = new StringBuilder();
        var inDoubleQuotes = false;
        var inSingleQuotes = false;

        for (var index = 0; index < arguments.Length; index++)
        {
            var character = arguments[index];

            if (character == '\\' && index + 1 < arguments.Length &&
                (arguments[index + 1] == '"' || arguments[index + 1] == '\''))
            {
                original.Append(character);
                original.Append(arguments[index + 1]);
                value.Append(arguments[index + 1]);
                index++;
                continue;
            }

            if (character == '"' && !inSingleQuotes)
            {
                original.Append(character);
                inDoubleQuotes = !inDoubleQuotes;
                continue;
            }

            if (character == '\'' && !inDoubleQuotes)
            {
                original.Append(character);
                inSingleQuotes = !inSingleQuotes;
                continue;
            }

            if (char.IsWhiteSpace(character) && !inDoubleQuotes && !inSingleQuotes)
            {
                if (original.Length > 0)
                {
                    yield return new CommandLineArgument(original.ToString(), value.ToString());
                    original.Clear();
                    value.Clear();
                }

                continue;
            }

            original.Append(character);
            value.Append(character);
        }

        if (original.Length > 0)
        {
            yield return new CommandLineArgument(original.ToString(), value.ToString());
        }
    }

    private static string QuoteArgument(string argument)
    {
        if (argument.Length == 0)
        {
            return "\"\"";
        }

        if (!argument.Any(char.IsWhiteSpace) && !argument.Contains('"'))
        {
            return argument;
        }

        return $"\"{argument.Replace("\"", "\\\"")}\"";
    }

    private sealed class CommandLineArgument
    {
        internal CommandLineArgument(string original, string value)
        {
            Original = original;
            Value = value;
        }

        internal string Original { get; }

        internal string Value { get; }
    }
}
