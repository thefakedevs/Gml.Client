using System;
using System.IO;

namespace Gml.Client.Helpers.Files;

internal static class OptionalMod
{
    // The enabled file defines the active state; never substitute a disabled sibling for it.
    // If only a disabled file exists, preserve it as disabled. Missing both defaults to disabled
    // for an explicit first download.
    internal static (string Path, bool Valid) Select(string enabled, Func<string, bool> matches)
    {
        var disabled = enabled + ".disabled";
        if (File.Exists(enabled)) return (enabled, matches(enabled));
        if (File.Exists(disabled)) return (disabled, matches(disabled));
        return (disabled, false);
    }
}
