using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LinkSteer.Engine;

/// <summary>Caches process executable paths and parent PIDs for rule matching without blocking packet loops.</summary>
internal sealed class ProcessTracker
{
    private readonly ConcurrentDictionary<uint, (string ExePath, uint ParentPid)> _processes = new();
    private long _lastSnapshotTicks;

    public IReadOnlyDictionary<uint, (string ExePath, uint ParentPid)> Snapshot => _processes;

    /// <summary>Gets or resolves process info for a PID.</summary>
    public bool TryGetProcess(uint pid, out (string ExePath, uint ParentPid) info)
    {
        if (pid == 0)
        {
            info = default;
            return false;
        }

        if (_processes.TryGetValue(pid, out info))
        {
            return true;
        }

        RefreshIfStale();
        if (_processes.TryGetValue(pid, out info))
        {
            return true;
        }

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            string exe = proc.MainModule?.FileName ?? (proc.ProcessName + ".exe");
            info = (exe, 0);
            _processes[pid] = info;
            return true;
        }
        catch
        {
            info = default;
            return false;
        }
    }

    public void Remove(uint pid) => _processes.TryRemove(pid, out _);

    public void Clear() => _processes.Clear();

    public void RefreshIfStale()
    {
        long now = Environment.TickCount64;
        long prev = Interlocked.Read(ref _lastSnapshotTicks);
        if (now - prev < 1500)
        {
            return;
        }
        if (Interlocked.CompareExchange(ref _lastSnapshotTicks, now, prev) != prev)
        {
            return;
        }

        RefreshFromToolhelp();
    }

    private void RefreshFromToolhelp()
    {
        const uint th32csSnapProcess = 0x00000002;
        nint snap = CreateToolhelp32Snapshot(th32csSnapProcess, 0);
        if (snap == -1 || snap == 0)
        {
            return;
        }

        try
        {
            var entry = new ProcessEntry32 { dwSize = (uint)Marshal.SizeOf<ProcessEntry32>() };
            if (!Process32First(snap, ref entry))
            {
                return;
            }

            var seen = new HashSet<uint>();
            do
            {
                uint pid = entry.th32ProcessID;
                seen.Add(pid);
                if (!_processes.TryGetValue(pid, out var existing) || string.IsNullOrEmpty(existing.ExePath))
                {
                    string exe = TryGetFullPath(pid) ?? entry.szExeFile;
                    _processes[pid] = (exe, entry.th32ParentProcessID);
                }
                else if (existing.ParentPid == 0 && entry.th32ParentProcessID != 0)
                {
                    _processes[pid] = (existing.ExePath, entry.th32ParentProcessID);
                }
            } while (Process32Next(snap, ref entry));

            foreach (uint pid in _processes.Keys)
            {
                if (!seen.Contains(pid))
                {
                    _processes.TryRemove(pid, out _);
                }
            }
        }
        finally
        {
            CloseHandle(snap);
        }
    }

    private static string? TryGetFullPath(uint pid)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return p.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(nint hSnapshot, ref ProcessEntry32 lppe);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(nint hSnapshot, ref ProcessEntry32 lppe);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint hObject);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public nuint th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }
}
