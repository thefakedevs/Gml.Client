using System;
using System.IO;
using System.Threading;
using System.Security.Cryptography;

namespace Gml.Client.Helpers;

public class SystemHelper
{
    internal static string CalculateFileHash(string filePath, HashAlgorithm algorithm, byte[] buffer,
        CancellationToken cancellationToken)
    {
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
            FileOptions.SequentialScan);
        algorithm.Initialize();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = stream.Read(buffer, 0, buffer.Length);
            if (read == 0) break;
            algorithm.TransformBlock(buffer, 0, read, null, 0);
        }
        algorithm.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return BitConverter.ToString(algorithm.Hash!).Replace("-", "");
    }

    public static string CalculateFileHash(string filePath, HashAlgorithm algorithm)
    {
        using var fileStream = File.OpenRead(filePath);
        var hashBytes = algorithm.ComputeHash(fileStream);

        return BitConverter.ToString(hashBytes).Replace("-", "").ToLower();
    }
}
