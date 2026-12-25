using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using LocalRobloxManager.Core;
using Microsoft.Win32.SafeHandles;

namespace LocalRobloxManager;

public sealed record WorkingSetBounds(nuint Minimum, nuint Maximum, uint Flags);

public sealed class WorkingSetCap : IDisposable
{
    private readonly SafeProcessHandle _process;
    private readonly WorkingSetBounds _original;
    private bool _restored;
    private readonly nuint _bytes;
    private DateTime _lastAdjustment = DateTime.MinValue;
    public string Status { get; private set; } = "Not checked";
    public WorkingSetCap(SafeProcessHandle process, int megabytes)
    {
        new ClientTuning { MemoryCapMb = megabytes }.Validate();
        if (megabytes == 0) throw new ArgumentOutOfRangeException(nameof(megabytes));
        _process = process;
        _original = Read(process);
        _bytes = checked((nuint)megabytes * 1024 * 1024);
        try { Ensure(); }
        catch { Restore(); throw; }
    }
    // Roblox or another tool may replace the policy after startup. Recheck on each monitor tick.
    public void Ensure()
    {
        if (_restored) return;
        try
        {
            var actual = Read(_process);
            bool drifted = actual.Maximum != _bytes || (actual.Flags & 4) == 0;
            double target = (double)_bytes / 1048576;
            bool above = MemoryMetrics.Read(_process).WorkingSetMb > target + 8;
            if (drifted || above && DateTime.UtcNow - _lastAdjustment > TimeSpan.FromSeconds(10))
            {
                if (!SetProcessWorkingSetSizeEx(_process, _original.Minimum < _bytes ? _original.Minimum : _bytes, _bytes, 2 | 4))
                    throw new UserMessageException("Windows denied the requested RAM policy");
                actual = Read(_process);
                _lastAdjustment = DateTime.UtcNow;
            }
            if (actual.Maximum != _bytes || (actual.Flags & 4) == 0)
                throw new UserMessageException("The RAM policy changed or was rejected");
            above = MemoryMetrics.Read(_process).WorkingSetMb > target + 8;
            Status = above ? "policy verified; resident WS above target" : drifted ? "policy verified / reapplied" : "policy verified";
        }
        catch { Status = "not enforced; retrying"; throw; }
    }
    public static WorkingSetBounds Read(SafeProcessHandle process)
    {
        if (!GetProcessWorkingSetSizeEx(process, out nuint min, out nuint max, out uint flags))
            throw new UserMessageException("Windows could not read this client's working-set limits.");
        return new(min, max, flags);
    }
    public void Restore()
    {
        if (_restored) return;
        if (!GetExitCodeProcess(_process, out uint code) || code != 259) { _restored = true; return; }
        // Explicit enable/disable flags are needed to undo a HARDWS_MAX_ENABLE change.
        uint flags = ((_original.Flags & 1) != 0 ? 1u : 2u) | ((_original.Flags & 4) != 0 ? 4u : 8u);
        if (!SetProcessWorkingSetSizeEx(_process, _original.Minimum, _original.Maximum, flags))
            throw new UserMessageException("Windows could not restore a client's original RAM limits. Restart that Roblox client to remove the cap.");
        _restored = true;
    }
    public void Dispose() => Restore();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessWorkingSetSizeEx(SafeProcessHandle process, out nuint min, out nuint max, out uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessWorkingSetSizeEx(SafeProcessHandle process, nuint min, nuint max, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);
}

public static class VerifiedClientHandle
{
    public static SafeProcessHandle Open(ClientIdentity identity, bool settingRam)
    {
        uint access = settingRam ? 0x0400u | 0x0100u : 0x1000u; // Query + set quota; otherwise query-limited.
        var handle = OpenProcess(access, false, identity.ProcessId);
        try
        {
            if (handle.IsInvalid || !GetProcessTimes(handle, out long created, out _, out _, out _) ||
                DateTime.FromFileTimeUtc(created) != identity.StartTimeUtc ||
                !ProcessIdToSessionId(identity.ProcessId, out uint session) || session != Process.GetCurrentProcess().SessionId)
                throw new UserMessageException("This tracked client is no longer available, or Windows denied resource controls.");
            var path = new StringBuilder(32768); int length = path.Capacity;
            if (!QueryFullProcessImageName(handle, 0, path, ref length) ||
                !Path.GetFileName(path.ToString()).Equals("RobloxPlayerBeta.exe", StringComparison.OrdinalIgnoreCase))
                throw new UserMessageException("Resource controls are restricted to the Roblox clients tracked by this manager.");
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }
    public static bool IsAlive(SafeProcessHandle handle) => GetExitCodeProcess(handle, out uint code) && code == 259;
    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool ProcessIdToSessionId(int pid, out uint session);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int length);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);
}

public sealed class BesLauncher
{
    public const string BundledSha256 = "E6261258A3C6956C52296B7AADDA39A1DC6B586A3A6B7D6B15681F04248A418B";
    public static string BundledPath => BundledDistribution.BesPath;
    public static string Resolve(string configured)
    {
        string path = string.IsNullOrWhiteSpace(configured) ? BundledPath : configured;
        if (!Path.IsPathFullyQualified(path) || path.Any(char.IsControl) ||
            !Path.GetFileName(path).Equals("BES.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            throw new UserMessageException("Choose a local BES.exe, or use the included BES tool.");
        path = Path.GetFullPath(path);
        if (path.Equals(Path.GetFullPath(BundledDistribution.ExpectedBesPath), StringComparison.OrdinalIgnoreCase))
        {
            using var stream = File.OpenRead(path);
            if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(BundledSha256, StringComparison.Ordinal))
                throw new UserMessageException("The bundled BES.exe does not match the verified release. Restore a fresh manager download and its bundled tool.");
        }
        return path;
    }
    public async Task SendAsync(string executable, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(executable)
        { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetDirectoryName(executable)! };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(info) ?? throw new UserMessageException("BES could not be started.");
            // A first BES instance stays in the tray; subsequent CLI requests usually exit after IPC.
            var finished = process.WaitForExitAsync();
            if (await Task.WhenAny(finished, Task.Delay(1500)) == finished && process.ExitCode != 0)
                throw new UserMessageException("BES did not accept the CPU request. Open BES to check its status and permissions.");
        }
        catch (Win32Exception)
        { throw new UserMessageException("Windows could not start BES without elevation. CPU reduction was not confirmed; check BES manually."); }
    }
    public static void OpenInterface(string configured)
    { using var process = Process.Start(new ProcessStartInfo(Resolve(configured)) { UseShellExecute = true }); }
}

public sealed class PerformanceController : IAsyncDisposable
{
    private sealed class Entry(ClientIdentity identity, SafeProcessHandle handle)
    {
        public ClientIdentity Identity { get; } = identity;
        public SafeProcessHandle Handle { get; } = handle;
        public WorkingSetCap? Ram;
        public int MemoryMb;
        public int CpuReduction;
        public string BesPath = "";
    }
    private readonly Dictionary<long, Entry> _entries = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly BesLauncher _bes = new();

    public string Describe(long id)
    {
        if (!_entries.TryGetValue(id, out var entry)) return "";
        var pieces = new List<string>();
        if (entry.MemoryMb != 0) pieces.Add($"WS {entry.MemoryMb} MB: {entry.Ram?.Status}");
        if (entry.CpuReduction != 0) pieces.Add($"BES −{entry.CpuReduction}% requested");
        return string.Join(" · ", pieces);
    }
    public async Task ApplyAsync(long id, ClientIdentity identity, ClientTuning tuning, string configuredBes, bool warmingUp = false)
    {
        tuning.Validate();
        string besPath = tuning.CpuReductionPercent == 0 ? "" : BesLauncher.Resolve(configuredBes);
        await _gate.WaitAsync();
        try
        {
            await ClearCoreAsync(id);
            if (!tuning.HasLimits) return;
            var entry = new Entry(identity, VerifiedClientHandle.Open(identity, tuning.MemoryCapMb != 0));
            _entries[id] = entry; // Retain the process handle until cleanup, including BES unlimit.
            try
            {
                if (tuning.MemoryCapMb != 0) { entry.Ram = new WorkingSetCap(entry.Handle, tuning.MemoryCapMb); entry.MemoryMb = tuning.MemoryCapMb; }
                if (tuning.CpuReductionPercent != 0)
                {
                    if (!VerifiedClientHandle.IsAlive(entry.Handle)) throw new UserMessageException("This Roblox client closed before the CPU request could be sent.");
                    entry.BesPath = besPath;
                    entry.CpuReduction = tuning.CpuReductionPercent;
                    await _bes.SendAsync(besPath, BesArguments.Limit(identity.ProcessId, tuning.CpuReductionPercent, warmingUp));
                }
            }
            catch
            {
                try { await ClearCoreAsync(id); } catch { /* Entry is kept when cleanup needs a retry. */ }
                throw;
            }
        }
        finally { _gate.Release(); }
    }
    public async Task ClearAsync(long id)
    { await _gate.WaitAsync(); try { await ClearCoreAsync(id); } finally { _gate.Release(); } }

    private async Task ClearCoreAsync(long id)
    {
        if (!_entries.TryGetValue(id, out var entry)) return;
        if (VerifiedClientHandle.IsAlive(entry.Handle))
        {
            Exception? failure = null;
            if (entry.CpuReduction != 0)
            {
                // Never use --exitnow, a wildcard, an executable-name target, or global Unlimit All.
                try { await _bes.SendAsync(entry.BesPath, BesArguments.Unlimit(entry.Identity.ProcessId)); entry.CpuReduction = 0; }
                catch (Exception error) { failure = error; }
            }
            try { entry.Ram?.Restore(); entry.Ram = null; entry.MemoryMb = 0; }
            catch (Exception error) { failure ??= error; }
            if (failure is not null) throw failure;
        }
        entry.Handle.Dispose(); _entries.Remove(id);
    }
    public void PruneExited()
    {
        if (!_gate.Wait(0)) return;
        try
        {
            foreach (var (id, entry) in _entries.ToArray())
            {
                if (VerifiedClientHandle.IsAlive(entry.Handle))
                {
                    try { entry.Ram?.Ensure(); } catch { /* Status records the failure; next tick retries. */ }
                    continue;
                }
                entry.Handle.Dispose(); _entries.Remove(id); // BES automatically releases a dead PID.
            }
        }
        finally { _gate.Release(); }
    }
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            bool failed = false;
            foreach (long id in _entries.Keys.ToArray())
            { try { await ClearCoreAsync(id); } catch { failed = true; } }
            if (failed) throw new UserMessageException("Some limits could not be cleared. Check BES for the affected clients and restart those Roblox clients to remove remaining RAM limits.");
        }
        finally { _gate.Release(); }
    }
}
