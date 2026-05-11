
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
            IsManagedModFile(profileInfo, file) ||
            !profileInfo.WhiteListFolders.Any(folder =>
                IsPathInWhiteListFolder(rootDirectory, file.Directory, profileInfo.ReleativePath, folder.Path))

            );

        result.FilesToUpdate = result.FilesToUpdate.Where(file =>
        {
            var fullPath = Path.Combine(rootDirectory, SystemIoProcedures.NormalizePath(file.Directory));

            return FileNotExists(fullPath) || IsManagedModFile(profileInfo, file) || NotExistsInWhiteList(profileInfo, file);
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
        var normalizedWhiteListPath = GetFullNormalizedPath(rootDirectory, Path.Combine(profilePath, whiteListFolder));

        return normalizedFilePath.Equals(normalizedWhiteListPath, StringComparison.OrdinalIgnoreCase) ||
               normalizedFilePath.StartsWith(
                   normalizedWhiteListPath + Path.DirectorySeparatorChar,
                   StringComparison.OrdinalIgnoreCase);
    }

    private static string GetFullNormalizedPath(string rootDirectory, string path)
    {
        return Path.GetFullPath(Path.Combine(rootDirectory, SystemIoProcedures.NormalizePath(path)))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static bool IsManagedModFile(ProfileReadInfoDto profileInfo, ProfileFileReadDto file)
    {
        var normalizedPath = SystemIoProcedures.NormalizePath(file.Directory);
        var modsPath = SystemIoProcedures.NormalizePath(Path.Combine(profileInfo.ReleativePath, "mods"));
        var isJar = normalizedPath.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                    normalizedPath.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase);

        return isJar &&
               (normalizedPath.Equals(modsPath, StringComparison.OrdinalIgnoreCase) ||
                normalizedPath.StartsWith(modsPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    private static bool FileNotExists(string fullPath)
    {
        return !File.Exists(fullPath);
    }
}
