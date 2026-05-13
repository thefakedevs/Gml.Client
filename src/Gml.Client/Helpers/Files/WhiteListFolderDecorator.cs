
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Gml.Dto.Files;
using Gml.Dto.Profile;

namespace Gml.Client.Helpers.Files;

public class WhiteListFolderDecorator : IFileUpdateHandler
{
    private readonly IFileUpdateHandler _handler;

    public WhiteListFolderDecorator(IFileUpdateHandler handler)
    {
        _handler = handler;
    }

    public async Task<FileValidationResult> ValidateFilesAsync(ProfileReadInfoDto profileInfo, string rootDirectory)
    {
        var result = await _handler.ValidateFilesAsync(profileInfo, rootDirectory);

        result.FilesToDelete = result.FilesToDelete.Where(file =>
            IsManagedGameBinary(profileInfo, file) ||
            !profileInfo.WhiteListFolders.Any(folder =>
                IsPathInWhiteListFolder(rootDirectory, file.Directory, profileInfo.ReleativePath, folder.Path))

            );

        result.FilesToUpdate = result.FilesToUpdate.Where(file =>
        {
            var fullPath = Path.Combine(rootDirectory, SystemIoProcedures.NormalizePath(file.Directory));

            return FileNotExists(fullPath) || IsManagedGameBinary(profileInfo, file) || NotExistsInWhiteList(profileInfo, file);
        });

        return result;
    }

    private static bool NotExistsInWhiteList(ProfileReadInfoDto profileInfo, ProfileFileReadDto file)
    {
        return !profileInfo.WhiteListFolders.Any(folder =>
            IsPathInWhiteListFolder(string.Empty, file.Directory, profileInfo.ReleativePath, folder.Path));
    }

    private static bool IsPathInWhiteListFolder(
        string rootDirectory,
        string filePath,
        string profilePath,
        string whiteListFolder)
    {
        var normalizedFilePath = GetFullNormalizedPath(rootDirectory, filePath);
        var normalizedWhiteListPath = GetFullNormalizedPath(
            rootDirectory,
            ResolveWhiteListFolderPath(profilePath, whiteListFolder));

        return normalizedFilePath.Equals(normalizedWhiteListPath, NativeLibrarySecurity.PathComparison) ||
               normalizedFilePath.StartsWith(
                   normalizedWhiteListPath + Path.DirectorySeparatorChar,
                   NativeLibrarySecurity.PathComparison);
    }

    private static string ResolveWhiteListFolderPath(string profilePath, string whiteListFolder)
    {
        var normalizedProfilePath = SystemIoProcedures.NormalizePath(profilePath);
        var normalizedWhiteListFolder = SystemIoProcedures.NormalizePath(whiteListFolder);

        if (normalizedWhiteListFolder.Equals(normalizedProfilePath, NativeLibrarySecurity.PathComparison) ||
            normalizedWhiteListFolder.StartsWith(
                normalizedProfilePath + Path.DirectorySeparatorChar,
                NativeLibrarySecurity.PathComparison))
        {
            return normalizedWhiteListFolder;
        }

        return Path.Combine(normalizedProfilePath, normalizedWhiteListFolder);
    }

    private static string GetFullNormalizedPath(string rootDirectory, string path)
    {
        return Path.GetFullPath(Path.Combine(rootDirectory, SystemIoProcedures.NormalizePath(path)))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static bool IsManagedGameBinary(ProfileReadInfoDto profileInfo, ProfileFileReadDto file)
    {
        var normalizedPath = SystemIoProcedures.NormalizePath(file.Directory);
        var modsPath = SystemIoProcedures.NormalizePath(Path.Combine(profileInfo.ReleativePath, "mods"));
        var isJar = normalizedPath.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                    normalizedPath.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase);

        return NativeLibrarySecurity.IsNativeLibrary(normalizedPath) ||
                (isJar &&
                (normalizedPath.Equals(modsPath, NativeLibrarySecurity.PathComparison) ||
                 normalizedPath.StartsWith(modsPath + Path.DirectorySeparatorChar, NativeLibrarySecurity.PathComparison)));
    }

    private static bool FileNotExists(string fullPath)
    {
        return !File.Exists(fullPath);
    }
}
