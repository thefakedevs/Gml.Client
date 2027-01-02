using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Gml.Client.Helpers.Files;
using Gml.Dto.Files;
using Gml.Dto.Profile;
using Gml.Web.Api.Domains.System;

namespace Gml.Client.Helpers;

public class SystemIoProcedures
{
    private const long OneHundredMb = 100 * 1024 * 1024;
    private readonly string _installationDirectory;
    private readonly OsType _osType;

    public SystemIoProcedures(string installationDirectory, OsType osType)
    {
        _installationDirectory = installationDirectory;
        _osType = osType;
    }

    public List<ProfileFileReadDto> FindErroneousFiles(
        ProfileReadInfoDto profileInfo,
        string installationDirectory)
    {
        // Кэширование списков файлов и белого списка
        var files = profileInfo.Files.ToList();
        var whiteListFiles = profileInfo.WhiteListFiles.ToHashSet();
        var errorFiles = new ConcurrentBag<ProfileFileReadDto>();

        Parallel.ForEach(files, downloadingFile =>
        {
            if (_osType == OsType.Windows)
                downloadingFile.Directory = downloadingFile.Directory.Replace('/', Path.DirectorySeparatorChar)
                    .TrimStart(Path.DirectorySeparatorChar);

            var localPath = Path.Combine(installationDirectory,
                downloadingFile.Directory.TrimStart('\\').TrimStart(Path.DirectorySeparatorChar));

            // Пропускаем файлы с расширением .jar.disabled
            if (localPath.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
                return;

            if (FileExists(localPath))
            {
                if (new FileInfo(localPath).Length >= OneHundredMb) return;

                var hashIsCorrect = SystemHelper.CalculateFileHash(localPath, SHA1.Create()) ==
                                                                              downloadingFile.Hash;
                if (hashIsCorrect) return;

                if (!whiteListFiles.Any(c => c.Directory.Contains(downloadingFile.Directory)))
                    errorFiles.Add(downloadingFile);
            }
            else
            {
                errorFiles.Add(downloadingFile);
            }
        });

        return errorFiles.OrderBy(c => c.Size).ToList();
    }

    private static bool FileExists(string path)
    {
        return File.Exists(path);
    }

    public Task<IReadOnlyList<string>> RemoveFiles(string rootDirectory, IEnumerable<ProfileFileReadDto> files,
        CancellationToken cancellationToken = default) =>
        ProcessFiles(rootDirectory, files, null, cancellationToken);

    internal Task<IReadOnlyList<string>> QuarantineFiles(string rootDirectory, IEnumerable<ProfileFileReadDto> files,
        CancellationToken cancellationToken) =>
        ProcessFiles(rootDirectory, files, Path.Combine(rootDirectory, "quarantine", Guid.NewGuid().ToString("N")),
            cancellationToken);

    private static async Task<IReadOnlyList<string>> ProcessFiles(string rootDirectory,
        IEnumerable<ProfileFileReadDto> files, string? quarantine, CancellationToken cancellationToken)
    {
        var failedFiles = new List<string>();

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = ResolveInstallationPath(rootDirectory, file.Directory);

            if (!File.Exists(path))
            {
                continue;
            }

            Exception? lastError = null;

            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (quarantine != null)
                    {
                        var destination = ResolveInstallationPath(quarantine, file.Directory) + ".quarantined";
                        CheckWritePath(rootDirectory, destination);
                        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                        File.Move(path, destination);
                    }
                    else
                    {
                        var attributes = File.GetAttributes(path);
                        if ((attributes & FileAttributes.ReadOnly) != 0)
                            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                        File.Delete(path);
                    }
                    lastError = null;
                    break;
                }
                catch (FileNotFoundException)
                {
                    lastError = null;
                    break;
                }
                catch (DirectoryNotFoundException)
                {
                    lastError = null;
                    break;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    lastError = e;
                    if (attempt < 2)
                    {
                        await Task.Delay(150, cancellationToken);
                    }
                }
            }

            if (lastError is not null)
            {
                failedFiles.Add(Path.GetFullPath(path));
                if (quarantine != null) break;
            }
        }

        return failedFiles;
    }

    [Obsolete(
        "Данный метод не рекомендуется к использованию. Используйте ValidateFilesAsync, который  вернет файлы для обновления и удаления")]

    public Task RemoveFiles(ProfileReadInfoDto profileInfo)
    {
        try
        {
            List<string> allowedPaths = [];

            allowedPaths.AddRange(profileInfo.WhiteListFolders.Select(path =>
                Path.GetFullPath(Path.Combine(_installationDirectory, "game data", profileInfo.ProfileName,
                    Path.Combine(path.Path.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)))))
            );

            var profilePath =
                Path.GetFullPath(Path.Combine(_installationDirectory, profileInfo.ReleativePath));

            var directoryInfo = new DirectoryInfo(profilePath);

            if (!directoryInfo.Exists) directoryInfo.Create();

            var localFiles = directoryInfo.GetFiles("*.*", SearchOption.AllDirectories);
            //
            // var hashSet = profileInfo.Files
            //     .Select(f => Path.GetFullPath(GetRealFilePath(_installationDirectory, f)))
            //     .Concat(profileInfo.WhiteListFiles
            //         .Select(wf => Path.GetFullPath(GetRealFilePath(_installationDirectory, wf))))
            //     .ToHashSet();

            bool IsNeedRemove(FileInfo fileInfo)
            {
                // Not remove allowed paths
                if (allowedPaths.Any(path => fileInfo.FullName.StartsWith(path)))
                {
                    return false;
                }

                // Remove empty files
                if (fileInfo.Length == 0)
                {
                    return true;
                }

                var filesByName = profileInfo.Files
                    .Where(c => c.Name == fileInfo.Name)
                    .ToArray();

                if (profileInfo.WhiteListFiles.Any(c => fileInfo.FullName.EndsWith(c.Directory)))
                {
                    return false;
                }

                if (filesByName.Any(c => c.Size != fileInfo.Length))
                {
                    return true;
                }

                return filesByName.Any(c => HasFileByHash(c, fileInfo)) == false;

            }

            foreach (var file in localFiles.Where(IsNeedRemove))
                try
                {
                    file.Delete();
                }
                catch (Exception exception)
                {
                    Console.WriteLine(exception);
                }
        }
        catch (Exception exception)
        {
            Console.WriteLine(exception);
        }

        return Task.CompletedTask;
    }

    private static bool HasFileByHash(ProfileFileReadDto profileFile, FileInfo fileInfo)
    {
        using var hash = SHA1.Create();

        return profileFile.Hash == SystemHelper.CalculateFileHash(fileInfo.FullName, hash);
    }

    public async Task<(ProfileFileReadDto[] ToUpdate, ProfileFileReadDto[] ToDelete)> ValidateFilesAsync(
        ProfileReadInfoDto profileInfo,
        string rootDirectory, CancellationToken cancellationToken = default, bool managedOnly = false,
        Action<int, int>? progress = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IFileUpdateHandler handler = new BaseFileUpdateHandler(cancellationToken, managedOnly);
        handler = new HashValidationDecorator(handler, cancellationToken, progress);
        handler = new WhiteListFileDecorator(handler);
        handler = new WhiteListFolderDecorator(handler);

        var result = await handler.ValidateFilesAsync(profileInfo, rootDirectory);

        return (result.FilesToUpdate.ToArray(), result.FilesToDelete.ToArray());
    }

    internal static string ResolveInstallationPath(string root, string relative)
    {
        var key = relative.Replace('\\', '/');
        // GML uses a single leading separator for installation-relative manifest entries.
        if (key.StartsWith("//", StringComparison.Ordinal) || key.Contains(':') ||
            key.Split('/').Any(part => part is "." or ".." || part.EndsWith(" ") || part.EndsWith(".")) ||
            (key.StartsWith("/", StringComparison.Ordinal) &&
             !key.StartsWith("/game data/", NativeLibrarySecurity.PathComparison) &&
             !key.StartsWith("/shared data/", NativeLibrarySecurity.PathComparison)))
            throw new InvalidDataException("Invalid installation-relative path.");

        var path = Path.GetFullPath(Path.Combine(root, NormalizePath(relative)));
        if (string.IsNullOrWhiteSpace(relative) || !NativeLibrarySecurity.IsPathInsideRoot(root, path))
            throw new InvalidDataException("Path outside installation directory.");
        CheckWritePath(root, path);
        return path;
    }

    internal static void CheckWritePath(string root, string path)
    {
        if (!NativeLibrarySecurity.IsPathInsideRoot(root, path))
            throw new InvalidDataException("Path outside installation directory.");
        var boundary = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        var current = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        while (true)
        {
            RejectLink(current);
            if (NativeLibrarySecurity.PathComparer.Equals(current, boundary)) return;
            current = Path.GetDirectoryName(current) ?? throw new InvalidDataException("Missing root.");
        }
    }

    internal static void RejectLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked installation paths are not supported.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    public static string NormalizePath(string path)
    {
        return path.Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace(Path.DirectorySeparatorChar == '\\' ? '/' : '\\', Path.DirectorySeparatorChar)
            .TrimStart('\\')
            .TrimStart(Path.DirectorySeparatorChar)
            .TrimStart('/');
    }
}
