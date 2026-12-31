using System;
using System.IO;

namespace Gml.Client.Helpers.Files;

internal static class OptionalMod
{
    // One manifest entry owns a single variant. A verified variant wins over a broken sibling.
    // Prefer enabled on a valid tie. If neither verifies, preserve a lone enabled installation,
    // otherwise default to disabled. The other variant remains visible to executable cleanup.
    internal static (string Path, bool Valid) Select(string enabled, Func<string, bool> matches)
    {
        var disabled = enabled + ".disabled";
        if (matches(enabled)) return (enabled, true);
        if (matches(disabled)) return (disabled, true);
        return (File.Exists(enabled) && !File.Exists(disabled) ? enabled : disabled, false);
    }
}
