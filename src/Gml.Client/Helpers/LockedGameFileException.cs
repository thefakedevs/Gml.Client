using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Gml.Client.Helpers;

/// <summary>
/// Thrown when a file that must be removed before launch cannot be deleted
/// (for example, it is locked by an already running game or another process).
/// Launch is aborted because unverified/locked executables are not allowed to remain.
/// </summary>
public class LockedGameFileException : IOException
{
    public LockedGameFileException(IReadOnlyCollection<string> lockedFiles)
        : base(BuildMessage(lockedFiles))
    {
        LockedFiles = lockedFiles;
    }

    public IReadOnlyCollection<string> LockedFiles { get; }

    private static string BuildMessage(IReadOnlyCollection<string> lockedFiles)
    {
        var files = string.Join(Environment.NewLine, lockedFiles.Select(Path.GetFileName));
        return "Не удалось удалить файлы перед запуском (возможно, игра уже запущена или файлы заняты другим процессом): "
               + $"{files}. Закройте игру и повторите попытку.";
    }
}
