using System;
using System.IO;
using Gml.Dto.Files;

namespace Gml.Client.Helpers.Files;

internal static class ManagedGameFileSecurity
{
    internal static bool IsManagedExecutable(ProfileFileReadDto file)
    {
        return IsManagedExecutablePath(file.Directory);
    }

    internal static bool IsManagedExecutablePath(string path)
    {
        var normalizedPath = SystemIoProcedures.NormalizePath(path);
        var fileName = Path.GetFileName(normalizedPath);

        return fileName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase) ||
               fileName.EndsWith(".class", StringComparison.OrdinalIgnoreCase) ||
               NativeLibrarySecurity.IsNativeLibrary(normalizedPath);
    }

    internal static bool IsSharedLibraryFile(ProfileFileReadDto file)
    {
        var normalizedPath = SystemIoProcedures.NormalizePath(file.Directory);
        var sharedLibrariesPath = SystemIoProcedures.NormalizePath(Path.Combine("shared data", "libraries"));

        return normalizedPath.Equals(sharedLibrariesPath, NativeLibrarySecurity.PathComparison) ||
               normalizedPath.StartsWith(
                   sharedLibrariesPath + Path.DirectorySeparatorChar,
                   NativeLibrarySecurity.PathComparison);
    }

}
