#if NET8_0_OR_GREATER
using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Gml.Client.Helpers;

internal static class ProfileShaderPack
{
    private const int MaxBytes = 32 * 1024 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false });

    internal static async Task Install(string profileDirectory)
    {
        var manifest = Path.Combine(profileDirectory, "svo-profile", "launcher-assets.json");
        if (!File.Exists(manifest)) return;

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            if (new FileInfo(manifest).Length > 4096) throw new InvalidDataException("Manifest is too large");
            using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(manifest, timeout.Token));
            await Install(profileDirectory, json.RootElement, Client, timeout.Token);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or HttpRequestException or
                                      OperationCanceledException or JsonException or InvalidOperationException or
                                      FormatException or System.Collections.Generic.KeyNotFoundException)
        {
            // The profile can still run when the optional shader or its CDN is unavailable.
            Console.Error.WriteLine($"SvoLauncher: optional shader unavailable ({ex.GetType().Name}).");
        }
    }

    internal static async Task Install(string profileDirectory, JsonElement asset, HttpClient client,
        CancellationToken cancellationToken)
    {
        var path = asset.GetProperty("path").GetString();
        var size = asset.GetProperty("size").GetInt32();
        var url = asset.GetProperty("url").GetString();
        var hash = Convert.FromHexString(asset.GetProperty("sha256").GetString() ?? "");
        const string prefix = "shaderpacks/";
        if (path is null || !path.StartsWith(prefix, StringComparison.Ordinal) || size is <= 0 or > MaxBytes ||
            hash.Length != 32 || !Uri.TryCreate(url, UriKind.Absolute, out var source) ||
            source.Scheme != "https" || source.Host != "cdn.modrinth.com" || !source.IsDefaultPort ||
            source.UserInfo.Length != 0 || !source.AbsolutePath.StartsWith("/data/", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid profile shader manifest");

        var name = path[prefix.Length..];
        if (!name.EndsWith(".zip", StringComparison.Ordinal) || name.StartsWith('.') ||
            name.Contains("..") || !System.Text.RegularExpressions.Regex.IsMatch(name, @"\A[A-Za-z0-9._+\-]+\z") ||
            Uri.UnescapeDataString(source.AbsolutePath.Split('/')[^1]) != name)
            throw new InvalidDataException("Invalid shader archive name");

        var directory = Path.Combine(profileDirectory, "shaderpacks");
        var destination = Path.Combine(directory, name);
        if (File.Exists(destination)) return;

        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, ".svo-shader-" + Guid.NewGuid().ToString("N") + ".part");
        try
        {
            using var response = await client.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long length && length != size)
                throw new InvalidDataException("Unexpected shader archive size");

            await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[65536];
                int total = 0;
                int count;
                while ((count = await content.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    total += count;
                    if (total > size) throw new InvalidDataException("Oversized shader archive");
                    sha256.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                }
                if (total != size || !sha256.GetHashAndReset().AsSpan().SequenceEqual(hash))
                    throw new InvalidDataException("Invalid shader archive digest");
            }
            try { File.Move(temporary, destination); }
            catch (IOException) when (File.Exists(destination)) { }
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
#endif
