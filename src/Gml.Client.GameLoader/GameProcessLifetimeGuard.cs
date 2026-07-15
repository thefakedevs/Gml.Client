using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Gml.Client;

internal static class GameProcessLifetimeGuard
{
    internal static IDisposable Attach(Process gameProcess)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return WindowsJobLifetimeGuard.Attach(gameProcess);
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ||
            RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            return UnixWatchdogLifetimeGuard.Attach(gameProcess);
        }

        throw new PlatformNotSupportedException("Game process lifetime guard is not supported on this platform.");
    }

    private sealed class WindowsJobLifetimeGuard : IDisposable
    {
        private const uint JobObjectLimitKillOnJobClose = 0x00002000;
        private const int JobObjectExtendedLimitInformationClass = 9;

        private IntPtr _jobHandle;

        private WindowsJobLifetimeGuard(IntPtr jobHandle)
        {
            _jobHandle = jobHandle;
        }

        internal static IDisposable Attach(Process gameProcess)
        {
            var jobHandle = CreateJobObject(IntPtr.Zero, null);
            if (jobHandle == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to create a game process job object.");
            }

            try
            {
                var information = new JobObjectExtendedLimitInformation
                {
                    BasicLimitInformation = new JobObjectBasicLimitInformation
                    {
                        LimitFlags = JobObjectLimitKillOnJobClose
                    }
                };

                var informationLength = Marshal.SizeOf<JobObjectExtendedLimitInformation>();
                var informationPointer = Marshal.AllocHGlobal(informationLength);

                try
                {
                    Marshal.StructureToPtr(information, informationPointer, false);

                    if (!SetInformationJobObject(
                            jobHandle,
                            JobObjectExtendedLimitInformationClass,
                            informationPointer,
                            (uint)informationLength))
                    {
                        throw new Win32Exception(
                            Marshal.GetLastWin32Error(),
                            "Failed to configure the game process job object.");
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(informationPointer);
                }

                if (!AssignProcessToJobObject(jobHandle, gameProcess.Handle))
                {
                    throw new Win32Exception(
                        Marshal.GetLastWin32Error(),
                        "Failed to attach the game process to the launcher job object.");
                }

                return new WindowsJobLifetimeGuard(jobHandle);
            }
            catch
            {
                CloseHandle(jobHandle);
                throw;
            }
        }

        public void Dispose()
        {
            var jobHandle = _jobHandle;
            _jobHandle = IntPtr.Zero;

            if (jobHandle != IntPtr.Zero)
            {
                CloseHandle(jobHandle);
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr jobAttributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetInformationJobObject(
            IntPtr jobHandle,
            int informationClass,
            IntPtr jobObjectInformation,
            uint jobObjectInformationLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(IntPtr jobHandle, IntPtr processHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        private struct JobObjectBasicLimitInformation
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JobObjectExtendedLimitInformation
        {
            public JobObjectBasicLimitInformation BasicLimitInformation;
            public IoCounters IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }
    }

    private sealed class UnixWatchdogLifetimeGuard : IDisposable
    {
        private const string WatchdogScript =
            "parent=\"$1\"; game=\"$2\"; " +
            "while kill -0 \"$parent\" 2>/dev/null && kill -0 \"$game\" 2>/dev/null; do sleep 1; done; " +
            "if ! kill -0 \"$parent\" 2>/dev/null; then kill -KILL \"$game\" 2>/dev/null; fi";

        private readonly Process _gameProcess;
        private readonly Process _watchdogProcess;
        private bool _disposed;

        private UnixWatchdogLifetimeGuard(Process gameProcess, Process watchdogProcess)
        {
            _gameProcess = gameProcess;
            _watchdogProcess = watchdogProcess;
        }

        internal static IDisposable Attach(Process gameProcess)
        {
            using var launcherProcess = Process.GetCurrentProcess();
            var startInfo = new ProcessStartInfo
            {
                FileName = "/bin/sh",
                UseShellExecute = false,
                CreateNoWindow = true
            };

            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add(WatchdogScript);
            startInfo.ArgumentList.Add("gml-game-watchdog");
            startInfo.ArgumentList.Add(launcherProcess.Id.ToString());
            startInfo.ArgumentList.Add(gameProcess.Id.ToString());

            var watchdogProcess = Process.Start(startInfo);
            if (watchdogProcess is null)
            {
                throw new InvalidOperationException("Failed to start the game process watchdog.");
            }

            return new UnixWatchdogLifetimeGuard(gameProcess, watchdogProcess);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            TryKill(_gameProcess);
            TryKill(_watchdogProcess);
            _watchdogProcess.Dispose();
        }

        private static void TryKill(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (InvalidOperationException)
            {
            }
            catch (Win32Exception)
            {
            }
        }
    }
}
