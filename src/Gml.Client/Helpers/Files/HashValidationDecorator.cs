using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Gml.Dto.Files;
using Gml.Dto.Profile;

namespace Gml.Client.Helpers.Files;

public class HashValidationDecorator : IFileUpdateHandler
{
    private const int MaxHashParallelism = 4;
    private readonly IFileUpdateHandler _handler;
    private readonly CancellationToken _cancellationToken;
    private readonly Action<int, int>? _progress;
    private readonly object _progressLock = new();

    public HashValidationDecorator(IFileUpdateHandler handler, CancellationToken cancellationToken = default,
        Action<int, int>? progress = null)
    {
        _handler = handler;
        _cancellationToken = cancellationToken;
        _progress = progress;
    }

    public async Task<FileValidationResult> ValidateFilesAsync(ProfileReadInfoDto profileInfo, string rootDirectory)
    {
        var result = await _handler.ValidateFilesAsync(profileInfo, rootDirectory);
        var files = result.FilesToUpdate as IList<ProfileFileReadDto> ?? result.FilesToUpdate.ToList();
        var outcomes = new FileOutcome[files.Count];
        var timer = System.Diagnostics.Stopwatch.StartNew();
        long bytes = 0;
        var hashed = 0;
        var completed = 0;
        _progress?.Invoke(0, files.Count);

        if (files.Count > 0)
        {
            var options = new ParallelOptions
            {
                CancellationToken = _cancellationToken,
                MaxDegreeOfParallelism = Math.Min(MaxHashParallelism, Math.Max(1, Environment.ProcessorCount))
            };

            try
            {
                Parallel.For(0, files.Count, options,
                    () => new HashWorker(),
                    (index, _, worker) =>
                    {
                        var file = files[index];
                        var path = SystemIoProcedures.ResolveInstallationPath(rootDirectory, file.Directory);

                        bool Matches(string candidate)
                        {
                            var info = new FileInfo(candidate);
                            if (!info.Exists || info.Length != file.Size) return false;
                            var hash = SystemHelper.CalculateFileHash(candidate, worker.Algorithm, worker.Buffer,
                                _cancellationToken);
                            worker.Hashed++;
                            worker.Bytes += info.Length;
                            return string.Equals(hash, file.Hash, StringComparison.OrdinalIgnoreCase);
                        }

                        var isOptionalMod = ApiProcedures.IsOptionalMod(path);
                        var (selected, valid) = isOptionalMod
                            ? OptionalMod.Select(path, Matches)
                            : (path, Matches(path));
                        outcomes[index] = new FileOutcome(
                            isOptionalMod, path, selected, valid, isOptionalMod && File.Exists(path));

                        if (_progress != null)
                        {
                            lock (_progressLock)
                                _progress(++completed, files.Count);
                        }

                        return worker;
                    },
                    worker =>
                    {
                        Interlocked.Add(ref hashed, worker.Hashed);
                        Interlocked.Add(ref bytes, worker.Bytes);
                        worker.Dispose();
                    });
            }
            catch (AggregateException exception) when (exception.InnerExceptions.Count > 0)
            {
                ExceptionDispatchInfo.Capture(exception.InnerExceptions[0]).Throw();
                throw;
            }
        }

        var sources = new Dictionary<string, string>(NativeLibrarySecurity.PathComparer);
        var filesToUpdate = new List<ProfileFileReadDto>();
        var unknown = result.FilesToDelete.ToDictionary(
            file => SystemIoProcedures.NormalizePath(file.Directory), NativeLibrarySecurity.PathComparer);

        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index];
            var outcome = outcomes[index];
            var path = outcome.Path;

            if (outcome.IsOptionalMod)
            {
                // Downloaded optional mods are user property: never clean up or replace either variant.
                unknown.Remove(Path.GetRelativePath(rootDirectory, path));
                unknown.Remove(Path.GetRelativePath(rootDirectory, path + ".disabled"));
                if (outcome.EnabledExists && !outcome.Valid)
                    filesToUpdate.Add(file);
                else if (outcome.Valid && path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                    sources[Path.GetRelativePath(rootDirectory, path).Replace('\\', '/')] = file.Hash;
                continue;
            }

            unknown.Remove(Path.GetRelativePath(rootDirectory, outcome.Selected));
            if (!outcome.Valid && !LocalWebServerConfig.ShouldKeep(profileInfo, rootDirectory, path))
                filesToUpdate.Add(file);
            else if (path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                sources[Path.GetRelativePath(rootDirectory, path).Replace('\\', '/')] = file.Hash;
        }

        using var sha256 = SHA256.Create();
        var acceptBuffer = new byte[81920];
        GeneratedExecutables.AcceptVerified(profileInfo, sources, unknown.Keys, key =>
        {
            var path = SystemIoProcedures.ResolveInstallationPath(rootDirectory, key);
            hashed++;
            bytes += unknown[key].Size;
            return SystemHelper.CalculateFileHash(path, sha256, acceptBuffer, _cancellationToken);
        }, key => unknown.Remove(key));

        System.Diagnostics.Trace.WriteLine($"Validation: hashes={hashed}, bytes={bytes}, ms={timer.ElapsedMilliseconds}");
        result.FilesToUpdate = filesToUpdate;
        result.FilesToDelete = unknown.Values;
        return result;
    }

    private readonly struct FileOutcome
    {
        public FileOutcome(bool isOptionalMod, string path, string selected, bool valid, bool enabledExists)
        {
            IsOptionalMod = isOptionalMod;
            Path = path;
            Selected = selected;
            Valid = valid;
            EnabledExists = enabledExists;
        }

        public bool IsOptionalMod { get; }
        public string Path { get; }
        public string Selected { get; }
        public bool Valid { get; }
        public bool EnabledExists { get; }
    }

    private sealed class HashWorker : IDisposable
    {
        public HashAlgorithm Algorithm { get; } = SHA1.Create();
        public byte[] Buffer { get; } = new byte[81920];
        public int Hashed;
        public long Bytes;

        public void Dispose() => Algorithm.Dispose();
    }
}
