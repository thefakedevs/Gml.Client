
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gml.Dto.Files;
using Gml.Dto.Profile;

namespace Gml.Client.Helpers.Files;

public class BaseFileUpdateHandler(CancellationToken cancellationToken = default) : IFileUpdateHandler
{
    public virtual async Task<FileValidationResult> ValidateFilesAsync(
        ProfileReadInfoDto profileInfo,
        string rootDirectory)
    {
        var localFiles = new List<ProfileFileReadDto>();
        var profilePath = Path.Combine(rootDirectory, profileInfo.ReleativePath);

        var files = Directory.Exists(profilePath)
            ? Directory.GetFiles(profilePath, "*.*", SearchOption.AllDirectories)
            : [];

        var assetsPath = Path.Combine(rootDirectory, "shared data", "assets");
        var assetsFiles = Directory.Exists(assetsPath)
            ? Directory.GetFiles(assetsPath, "*.*", SearchOption.AllDirectories)
            : [];

        var runtimePath = Path.Combine(rootDirectory, "shared data", "runtime");
        var runtimeFiles = Directory.Exists(runtimePath)
            ? Directory.GetFiles(runtimePath, "*.*", SearchOption.AllDirectories)
            : [];

        var libraryFiles = GetCurrentProfileNativeLibraryFiles(profileInfo, rootDirectory)
            .Concat(GetCurrentProfileSharedLibraryExecutableFiles(profileInfo, rootDirectory));

        foreach (var filePath in files
                     .Concat(assetsFiles)
                     .Concat(runtimeFiles)
                     .Concat(libraryFiles)
                     .Distinct(NativeLibrarySecurity.PathComparer))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relativePath = Path.GetRelativePath(rootDirectory, filePath);
            var fileInfo = new FileInfo(filePath);
            // Используем Path.DirectorySeparatorChar для нормализации пути

            var directory = Path.Combine(
                Path.GetDirectoryName(relativePath)?.Replace('\\', Path.DirectorySeparatorChar)
                    .Replace('/', Path.DirectorySeparatorChar)
                ?? string.Empty,
                fileInfo.Name);

            localFiles.Add(new ProfileFileReadDto
            {
                Name = fileInfo.Name,
                Directory = Path.DirectorySeparatorChar + SystemIoProcedures.NormalizePath(directory),
                Size = fileInfo.Length,
            });
        }

        var result = new FileValidationResult
        {
            FilesToDelete = localFiles,
            FilesToUpdate = profileInfo.Files
        };

        return result;
    }

    private static IEnumerable<string> GetCurrentProfileNativeLibraryFiles(
        ProfileReadInfoDto profileInfo,
        string rootDirectory)
    {
        return profileInfo.Files
            .Where(file => NativeLibrarySecurity.IsNativeLibrary(file.Directory))
            .Select(file => Path.GetDirectoryName(
                Path.Combine(rootDirectory, SystemIoProcedures.NormalizePath(file.Directory))))
            .Where(directory => !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
            .Select(directory => Path.GetFullPath(directory!))
            .Distinct(NativeLibrarySecurity.PathComparer)
            .SelectMany(directory => Directory.GetFiles(directory, "*.*", SearchOption.TopDirectoryOnly));
    }

    private static IEnumerable<string> GetCurrentProfileSharedLibraryExecutableFiles(
        ProfileReadInfoDto profileInfo,
        string rootDirectory)
    {
        var sharedLibraryDirectories = profileInfo.Files
            .Where(ManagedGameFileSecurity.IsSharedLibraryFile)
            .Select(file => Path.GetDirectoryName(
                Path.Combine(rootDirectory, SystemIoProcedures.NormalizePath(file.Directory))))
            .Where(directory => !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
            .Select(directory => Path.GetFullPath(directory!));

        var sharedCustomDirectory = Path.Combine(rootDirectory, "shared data", "libraries", "custom");
        if (Directory.Exists(sharedCustomDirectory))
        {
            sharedLibraryDirectories = sharedLibraryDirectories.Append(Path.GetFullPath(sharedCustomDirectory));
        }

        return sharedLibraryDirectories
            .Distinct(NativeLibrarySecurity.PathComparer)
            .SelectMany(directory => Directory.GetFiles(directory, "*.*", SearchOption.TopDirectoryOnly))
            .Where(ManagedGameFileSecurity.IsManagedExecutablePath);
    }
}
