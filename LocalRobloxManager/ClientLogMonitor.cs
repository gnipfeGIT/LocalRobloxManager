using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using LocalRobloxManager.Core;

namespace LocalRobloxManager;

internal static class LogFileOwner
{
    [StructLayout(LayoutKind.Sequential)] private struct UniqueProcess { public uint Id; public FILETIME Start; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct ProcessInfo
    {
        public UniqueProcess Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Service;
        public int Type; public uint Status, Session;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }
    public static bool Matches(string path, ClientIdentity identity)
    {
        var key = new StringBuilder(33);
        if (RmStartSession(out uint session, 0, key) != 0) return false;
        try
        {
            if (RmRegisterResources(session, 1, [path], 0, IntPtr.Zero, 0, IntPtr.Zero) != 0) return false;
            uint needed = 0, count = 0, reasons = 0;
            int result = RmGetList(session, out needed, ref count, null, ref reasons);
            if (result != 234 || needed == 0 || needed > 512) return false;
            var processes = new ProcessInfo[needed]; count = needed;
            if (RmGetList(session, out needed, ref count, processes, ref reasons) != 0) return false;
            return processes.Take((int)count).Any(p => p.Process.Id == identity.ProcessId &&
                ((long)p.Process.Start.dwHighDateTime << 32 | (uint)p.Process.Start.dwLowDateTime) == identity.StartTimeUtc.ToFileTimeUtc());
        }
        finally { RmEndSession(session); }
    }
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmStartSession(out uint session, int flags, StringBuilder key);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmRegisterResources(uint session, uint files, string[] paths, uint applications, IntPtr apps, uint services, IntPtr serviceNames);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] ProcessInfo[]? processes, ref uint reasons);
    [DllImport("rstrtmgr.dll")] private static extern int RmEndSession(uint session);
}

internal sealed class ClientLogMonitor(ClientIdentity identity) : IDisposable
{
    private FileStream? _file;
    private long _position;
    private string _partial = "";
    private DateTimeOffset _attachAfter;
    private int _searchOffset;
    public bool Attached => _file is not null;
    public bool NeedsAttach(DateTimeOffset now) => _file is null && now >= _attachAfter;
    public IReadOnlyList<ClientLogSignal> Poll(DateTimeOffset since, DateTimeOffset now)
    {
        try
        {
            if (_file is null && now >= _attachAfter)
            {
                _attachAfter = now.AddSeconds(15);
                string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");
                if (!Directory.Exists(directory)) return [];
                var candidates = new DirectoryInfo(directory).EnumerateFiles("*Player*.log")
                    .Where(f => f.CreationTimeUtc >= identity.StartTimeUtc.AddSeconds(-10) && f.CreationTimeUtc <= identity.StartTimeUtc.AddMinutes(2))
                    .OrderBy(f => Math.Abs((f.CreationTimeUtc - identity.StartTimeUtc).TotalSeconds)).Take(128).ToArray();
                if (_searchOffset >= candidates.Length) _searchOffset = 0;
                foreach (var candidate in candidates.Skip(_searchOffset).Take(2))
                {
                    // File names and timestamps alone are never used as proof of ownership.
                    if (!LogFileOwner.Matches(candidate.FullName, identity)) continue;
                    _file = new(candidate.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    _position = Math.Max(0, _file.Length - 65536); break;
                }
                _searchOffset += 2;
            }
            if (_file is null) return [];
            long length = _file.Length;
            if (length < _position) { _position = 0; _partial = ""; }
            bool skipped = length - _position > 65536;
            if (skipped) { _position = length - 65536; _partial = ""; }
            _file.Position = _position;
            byte[] bytes = new byte[(int)Math.Min(65536, Math.Max(0, length - _position))];
            int count = _file.Read(bytes); _position += count;
            string text = _partial + Encoding.UTF8.GetString(bytes, 0, count);
            var lines = text.Split('\n'); _partial = lines[^1].Length <= 8192 ? lines[^1] : "";
            var signals = new List<ClientLogSignal>();
            for (int i = skipped ? 1 : 0; i < lines.Length - 1; i++)
            {
                var signal = ClientLogSignals.Parse(lines[i].TrimEnd('\r'), since, DateTimeOffset.UtcNow);
                if (signal != ClientLogSignal.None) signals.Add(signal);
            }
            return signals;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or ObjectDisposedException)
        { Dispose(); _attachAfter = now.AddSeconds(30); return []; }
    }
    public void Dispose() { _file?.Dispose(); _file = null; _partial = ""; }
}
