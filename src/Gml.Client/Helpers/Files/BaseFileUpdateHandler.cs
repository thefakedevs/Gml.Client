
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gml.Dto.Files;
using Gml.Dto.Profile;

namespace Gml.Client.Helpers.Files;

public class BaseFileUpdateHandler(CancellationToken cancellationToken = default, bool managedOnly = false) : IFileUpdateHandler
{
    public virtual Task<FileValidationResult> ValidateFilesAsync(
        ProfileReadInfoDto profileInfo,
        string rootDirectory)
    {
        var localFiles = new List<ProfileFileReadDto>();
        var profilePath = SystemIoProcedures.ResolveInstallationPath(rootDirectory, profileInfo.ReleativePath);

        var roots = new[]
        {
            profilePath,
            SystemIoProcedures.ResolveInstallationPath(rootDirectory, "shared data/assets"),
            SystemIoProcedures.ResolveInstallationPath(rootDirectory, "shared data/runtime")
        };
        var seen = new HashSet<string>(NativeLibrarySecurity.PathComparer);
        void AddLocalFile(string path)
        {
            if (!seen.Add(path)) return;
            localFiles.Add(new ProfileFileReadDto
            {
                Name = Path.GetFileName(path),
                Size = new FileInfo(path).Length,
                Directory = Path.DirectorySeparatorChar + Path.GetRelativePath(rootDirectory, path)
            });
        }

        // EnumerateManagedExecutableFiles already checks every entry for reparse points.
        foreach (var path in roots.Where(Directory.Exists).SelectMany(EnumerateManagedExecutableFiles))
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddLocalFile(path);
        }

        var additionalPaths = GetCurrentProfileNativeLibraryFiles(profileInfo, rootDirectory)
            .Concat(GetCurrentProfileSharedLibraryExecutableFiles(profileInfo, rootDirectory));
        foreach (var path in additionalPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SystemIoProcedures.RejectLink(path);
            if (!ManagedGameFileSecurity.IsManagedExecutablePath(path)) continue;
            AddLocalFile(path);
        }

        var result = new FileValidationResult
        {
            FilesToDelete = localFiles,
            FilesToUpdate = managedOnly ? profileInfo.Files.Where(ManagedGameFileSecurity.IsManagedExecutable) : profileInfo.Files
        };

        return Task.FromResult(result);
    }

    private IEnumerable<string> EnumerateManagedExecutableFiles(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count != 0)
        {
            var directory = pending.Pop();
            foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Cannot scan linked profile entries.");
                if (entry is DirectoryInfo) pending.Push(entry.FullName);
                else if (ManagedGameFileSecurity.IsManagedExecutablePath(entry.FullName))
                    yield return entry.FullName;
            }
        }
    }

    private static IEnumerable<string> GetCurrentProfileNativeLibraryFiles(
        ProfileReadInfoDto profileInfo,
        string rootDirectory)
    {
        return profileInfo.Files
            .Where(file => NativeLibrarySecurity.IsNativeLibrary(file.Directory))
            .Select(file => Path.GetDirectoryName(
                SystemIoProcedures.ResolveInstallationPath(rootDirectory, file.Directory)))
            .Where(directory => !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
            .Select(directory => Path.GetFullPath(directory!))
            .Distinct(NativeLibrarySecurity.PathComparer)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly));
    }

    private static IEnumerable<string> GetCurrentProfileSharedLibraryExecutableFiles(
        ProfileReadInfoDto profileInfo,
        string rootDirectory)
    {
        var sharedLibraryDirectories = profileInfo.Files
            .Where(ManagedGameFileSecurity.IsSharedLibraryFile)
            .Select(file => Path.GetDirectoryName(
                SystemIoProcedures.ResolveInstallationPath(rootDirectory, file.Directory)))
            .Where(directory => !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
            .Select(directory => Path.GetFullPath(directory!));

        var sharedCustomDirectory = SystemIoProcedures.ResolveInstallationPath(rootDirectory, "shared data/libraries/custom");
        if (Directory.Exists(sharedCustomDirectory))
        {
            sharedLibraryDirectories = sharedLibraryDirectories.Append(Path.GetFullPath(sharedCustomDirectory));
        }

        return sharedLibraryDirectories
            .Distinct(NativeLibrarySecurity.PathComparer)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
            .Where(ManagedGameFileSecurity.IsManagedExecutablePath);
    }
}
