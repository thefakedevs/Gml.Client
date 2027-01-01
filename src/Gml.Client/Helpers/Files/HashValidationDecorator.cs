using System.Collections.Generic;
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
        var sources = new Dictionary<string, string>(NativeLibrarySecurity.PathComparer);
        var filesToUpdate = new List<ProfileFileReadDto>();
        var unknown = result.FilesToDelete.ToDictionary(
            file => SystemIoProcedures.NormalizePath(file.Directory), NativeLibrarySecurity.PathComparer);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        long bytes = 0;
        var hashed = 0;
        using var algorithm = SHA1.Create();
        var buffer = new byte[81920];

        foreach (var file in result.FilesToUpdate)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var path = SystemIoProcedures.ResolveInstallationPath(rootDirectory, file.Directory);
            bool Matches(string candidate)
            {
                var info = new FileInfo(candidate);
                if (!info.Exists || info.Length != file.Size) return false;
                var hash = SystemHelper.CalculateFileHash(candidate, algorithm, buffer, _cancellationToken);
                hashed++;
                bytes += info.Length;
                return string.Equals(hash, file.Hash, System.StringComparison.OrdinalIgnoreCase);
            }

            var isOptionalMod = ApiProcedures.IsOptionalMod(path);
            var (selected, valid) = isOptionalMod
                ? OptionalMod.Select(path, Matches)
                : (path, Matches(path));
            if (isOptionalMod)
            {
                // Downloaded optional mods are user property: never clean up or replace either variant.
                unknown.Remove(Path.GetRelativePath(rootDirectory, path));
                unknown.Remove(Path.GetRelativePath(rootDirectory, path + ".disabled"));
                if (File.Exists(path) && !valid)
                    filesToUpdate.Add(file);
                else if (valid && path.EndsWith(".jar", System.StringComparison.OrdinalIgnoreCase))
                    sources[Path.GetRelativePath(rootDirectory, path).Replace('\\', '/')] = file.Hash;
                continue;
            }

            unknown.Remove(Path.GetRelativePath(rootDirectory, selected));
            if (!valid && !LocalWebServerConfig.ShouldKeep(profileInfo, rootDirectory, path))
                filesToUpdate.Add(file);
            else if (path.EndsWith(".jar", System.StringComparison.OrdinalIgnoreCase))
                sources[Path.GetRelativePath(rootDirectory, path).Replace('\\', '/')] = file.Hash;
        }

        using var sha256 = SHA256.Create();
        GeneratedExecutables.AcceptVerified(profileInfo, sources, unknown.Keys, key =>
        {
            var path = SystemIoProcedures.ResolveInstallationPath(rootDirectory, key);
            hashed++;
            bytes += unknown[key].Size;
            return SystemHelper.CalculateFileHash(path, sha256, buffer, _cancellationToken);
        }, key => unknown.Remove(key));

        System.Diagnostics.Trace.WriteLine($"Validation: hashes={hashed}, bytes={bytes}, ms={timer.ElapsedMilliseconds}");
        result.FilesToUpdate = filesToUpdate;
        result.FilesToDelete = unknown.Values;
        return result;
    }
}
