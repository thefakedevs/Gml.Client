using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Gml.Dto.Files;

namespace Gml.Client.Helpers;

public class ProfileFileWatcher : IDisposable
{
    private readonly string _directory;
    private readonly FileSystemWatcher _fileSystemWatcher;
    private readonly bool _needKill;

    public ProfileFileWatcher(string directory, List<ProfileFileReadDto> allowedFiles, Process process,
        bool needKill = true)
    {
        Directory.CreateDirectory(directory);
        _directory = Path.GetFullPath(directory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _needKill = needKill;
        AllowFiles = allowedFiles;
        Process = process;
        _fileSystemWatcher = new FileSystemWatcher
        {
            Path = _directory,
            IncludeSubdirectories = false,
            EnableRaisingEvents = true
        };

        _fileSystemWatcher.Created += OnNewFileCreated;
        _fileSystemWatcher.Renamed += OnNewFileRenamed;
    }

    public Process Process { get; set; }

    public List<ProfileFileReadDto> AllowFiles { get; set; }

    internal event EventHandler<string>? FileAdded;


    private void OnNewFileCreated(object sender, FileSystemEventArgs e)
    {
        HandleFileAdded(e.FullPath);
    }

    private void OnNewFileRenamed(object sender, RenamedEventArgs e)
    {
        HandleFileAdded(e.FullPath);
    }

    private void HandleFileAdded(string fullPath)
    {
        if (!IsInsideWatchedDirectory(fullPath) || IsAllowedFile(fullPath)) return;

        FileAdded?.Invoke(this, fullPath);

        if (_needKill)
            try
            {
                Process.Kill();
            }
            catch (InvalidOperationException)
            {
                // Ignore
            }
    }

    private bool IsInsideWatchedDirectory(string fullPath)
    {
        return NativeLibrarySecurity.IsPathInsideDirectory(_directory, fullPath);
    }

    private bool IsAllowedFile(string fullPath)
    {
        var normalizedPath = Path.GetFullPath(fullPath);

        return AllowFiles.Any(c => normalizedPath.Equals(
            Path.Combine(_directory, Path.GetFileName(SystemIoProcedures.NormalizePath(c.Directory))),
            NativeLibrarySecurity.PathComparison));
    }

    public void Dispose()
    {
        _fileSystemWatcher.Created -= OnNewFileCreated;
        _fileSystemWatcher.Renamed -= OnNewFileRenamed;
        _fileSystemWatcher.Dispose();
    }
}
