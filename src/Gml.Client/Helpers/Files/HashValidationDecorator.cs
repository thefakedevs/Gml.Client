using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Gml.Dto.Files;
using Gml.Dto.Profile;

namespace Gml.Client.Helpers.Files;

public class HashValidationDecorator : IFileUpdateHandler
{
    private readonly IFileUpdateHandler _handler;
    private readonly CancellationToken _cancellationToken;

    public HashValidationDecorator(IFileUpdateHandler handler, CancellationToken cancellationToken = default)
    {
        _handler = handler;
        _cancellationToken = cancellationToken;
    }

    public async Task<FileValidationResult> ValidateFilesAsync(ProfileReadInfoDto profileInfo, string rootDirectory)
    {
        var result = await _handler.ValidateFilesAsync(profileInfo, rootDirectory);
        var filesToUpdate = new ConcurrentBag<ProfileFileReadDto>();
        var filesToDelete = new ConcurrentDictionary<string, ProfileFileReadDto>(
            result.FilesToDelete
                .GroupBy(
                    f => SystemIoProcedures.NormalizePath(f.Directory),
                    NativeLibrarySecurity.PathComparer)
                .ToDictionary(
                    group => group.Key,
                    group => group.First()
                )
        );
        var files = result.FilesToUpdate.ToList();

        foreach (var serverFile in files)
        {
            _cancellationToken.ThrowIfCancellationRequested();

            filesToDelete.TryGetValue(SystemIoProcedures.NormalizePath(serverFile.Directory), out var localFile);

            if (localFile is null && IsOptionalMod(serverFile))
            {
                filesToDelete.TryGetValue(
                    SystemIoProcedures.NormalizePath($"{serverFile.Directory}.disabled"),
                    out localFile);
            }

            if (localFile is null)
            {
                var localPath = Path.Combine(rootDirectory, SystemIoProcedures.NormalizePath(serverFile.Directory));

                if (File.Exists(localPath))
                {
                    var fileInfo = new FileInfo(localPath);
                    // Сначала проверяем размер
                    if (fileInfo.Length == serverFile.Size)
                    {
                        // Размеры совпадают - проверяем хеш
                        localFile = new ProfileFileReadDto
                        {
                            Name = serverFile.Name,
                            Directory = serverFile.Directory,
                            Size = fileInfo.Length,
                        };
                    }
                    else
                    {
                        // Размеры не совпадают - сразу добавляем в список на обновление
                        filesToUpdate.Add(serverFile);
                        continue;
                    }
                }
            }

            if (localFile == null)
            {
                // Файла нет локально - нужно скачать
                filesToUpdate.Add(serverFile);
            }
            else if (localFile.Size == serverFile.Size)
            {
                // Размеры совпадают - проверяем хеш
                using var algorithm = SHA1.Create();
                var localPath = Path.Combine(rootDirectory, SystemIoProcedures.NormalizePath(localFile.Directory));
                if (!localPath.StartsWith(Path.Combine(rootDirectory, "assets")) &&
                    SystemHelper.CalculateFileHash(localPath, algorithm) != serverFile.Hash)
                {
                    filesToUpdate.Add(serverFile);
                    filesToDelete.TryRemove(SystemIoProcedures.NormalizePath(localFile.Directory), out _);
                }
                else
                {
                    // Файл актуален - исключаем из списка на удаление
                    filesToDelete.TryRemove(SystemIoProcedures.NormalizePath(localFile.Directory), out _);
                }
            }
            else
            {
                // Размеры не совпадают - нужно обновить
                filesToUpdate.Add(serverFile);
                filesToDelete.TryRemove(SystemIoProcedures.NormalizePath(localFile.Directory), out _);
            }
        }

        result.FilesToUpdate = filesToUpdate;
        result.FilesToDelete = filesToDelete.Values;
        return result;
    }

    private static bool IsOptionalMod(ProfileFileReadDto file)
    {
        return file.Directory.IndexOf("-optional-mod.jar", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
