using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Gml.Dto.Files;

namespace Gml.Client.Helpers;

public class ProfileFileWatcher : IDisposable
{
    private readonly string _directory;
    private readonly FileSystemWatcher _fileSystemWatcher;
    private readonly bool _needKill;

    public ProfileFileWatcher(string directory, List<ProfileFileReadDto> allowedFiles, Process process,
        bool needKill = true,
        bool includeSubdirectories = false)
    {
        System.IO.Directory.CreateDirectory(directory);
        _directory = Path.GetFullPath(directory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _needKill = needKill;
        AllowFiles = allowedFiles;
        Process = process;
        _fileSystemWatcher = new FileSystemWatcher
        {
            Path = _directory,
            IncludeSubdirectories = includeSubdirectories,
            NotifyFilter = NotifyFilters.FileName |
                           NotifyFilters.DirectoryName |
                           NotifyFilters.Size |
                           NotifyFilters.LastWrite |
                           NotifyFilters.CreationTime,
            EnableRaisingEvents = true
        };

        _fileSystemWatcher.Created += OnFileCreated;
        _fileSystemWatcher.Changed += OnFileChanged;
        _fileSystemWatcher.Deleted += OnFileDeleted;
        _fileSystemWatcher.Renamed += OnFileRenamed;
    }

    public Process Process { get; set; }

    public List<ProfileFileReadDto> AllowFiles { get; set; }

    internal string Directory => _directory;

    internal event EventHandler<string>? FileAdded;


    private void OnFileCreated(object sender, FileSystemEventArgs e)
    {
        HandleFileChanged(e.FullPath);
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        HandleFileChanged(e.FullPath);
    }

    private void OnFileDeleted(object sender, FileSystemEventArgs e)
    {
        HandleFileChanged(e.FullPath);
    }

    private void OnFileRenamed(object sender, RenamedEventArgs e)
    {
        HandleFileChanged(e.OldFullPath);
        HandleFileChanged(e.FullPath);
    }

    private void HandleFileChanged(string fullPath)
    {
        if (!IsInsideWatchedDirectory(fullPath)) return;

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

    public void Dispose()
    {
        _fileSystemWatcher.Created -= OnFileCreated;
        _fileSystemWatcher.Changed -= OnFileChanged;
        _fileSystemWatcher.Deleted -= OnFileDeleted;
        _fileSystemWatcher.Renamed -= OnFileRenamed;
        _fileSystemWatcher.Dispose();
    }
}
