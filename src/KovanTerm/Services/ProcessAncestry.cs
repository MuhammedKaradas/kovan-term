using System.Runtime.InteropServices;

namespace KovanTerm.Services;

/// <summary>
/// Finds the terminal node a process runs in by walking up its parents to a node's root process (the one ConPTY
/// started). Lets an agent's integration report without knowing its node id: Kovan can't give each terminal its own
/// environment variables (the terminal control starts the process), so <c>KOVAN_NODE_ID</c> is only set where Kovan
/// controls the start (WSL, profiles with environment variables).
/// </summary>
public static class ProcessAncestry
{
    private const int MaxDepth = 64;

    /// <summary>
    /// The root that <paramref name="pid"/> runs under, and the root's child on the way (the agent, when the root is
    /// the shell it was started from; <c>null</c> when <paramref name="pid"/> is the root's child or the root itself).
    /// <c>null</c> if it isn't under any root.
    /// </summary>
    public static (int Root, int? RootChild)? Find(int pid, IReadOnlyDictionary<int, int> parents, IReadOnlySet<int> roots)
    {
        int? previous = null;
        var current = pid;
        var seen = new HashSet<int>();
        for (var i = 0; i < MaxDepth && seen.Add(current); i++)
        {
            if (roots.Contains(current)) return (current, previous);
            if (!parents.TryGetValue(current, out var parent) || parent == 0) return null;
            previous = current;
            current = parent;
        }
        return null;
    }

    /// <summary>Every running process's parent, from a Toolhelp snapshot (a few ms); empty if it fails.</summary>
    public static Dictionary<int, int> Parents()
    {
        var parents = new Dictionary<int, int>();
        var snapshot = CreateToolhelp32Snapshot(SnapProcess, 0);
        if (snapshot == InvalidHandle) return parents;
        try
        {
            var entry = new ProcessEntry { Size = Marshal.SizeOf<ProcessEntry>() };
            for (var ok = Process32FirstW(snapshot, ref entry); ok; ok = Process32NextW(snapshot, ref entry))
                parents[(int)entry.ProcessId] = (int)entry.ParentProcessId;
        }
        finally { CloseHandle(snapshot); }
        return parents;
    }

    private const uint SnapProcess = 0x2;
    private static readonly nint InvalidHandle = -1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public int Size;
        public uint Usage, ProcessId;
        public nint DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(nint snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
