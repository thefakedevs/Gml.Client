using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Gml.Client.Helpers;

internal static class NativeLibrarySecurity
{
    internal static StringComparison PathComparison =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    internal static StringComparer PathComparer =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    internal static bool IsNativeLibrary(string path)
    {
        var fileName = Path.GetFileName(path);

        return fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".jnilib", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".so", StringComparison.OrdinalIgnoreCase) ||
               fileName.IndexOf(".so.", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal static bool IsPathInsideRoot(string rootDirectory, string path, string? relativeBaseDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory) || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var fullRootPath = NormalizeFullPath(rootDirectory);
            var fullPath = NormalizeFullPath(ResolvePath(path, relativeBaseDirectory ?? rootDirectory));

            return fullPath.Equals(fullRootPath, PathComparison) ||
                   fullPath.StartsWith(fullRootPath + Path.DirectorySeparatorChar, PathComparison);
        }
        catch
        {
            return false;
        }
    }

    internal static string ResolvePath(string path, string relativeBaseDirectory)
    {
        return Path.IsPathRooted(path)
            ? Path.GetFullPath(path)
            : Path.GetFullPath(Path.Combine(relativeBaseDirectory, path));
    }

    internal static bool IsPathInsideDirectory(string directory, string path)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var fullDirectory = NormalizeFullPath(directory);
            var fullPath = NormalizeFullPath(path);

            return fullPath.Equals(fullDirectory, PathComparison) ||
                   fullPath.StartsWith(fullDirectory + Path.DirectorySeparatorChar, PathComparison);
        }
        catch
        {
            return false;
        }
    }

    private static string NormalizeFullPath(string path)
    {
        return Path.GetFullPath(path)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
