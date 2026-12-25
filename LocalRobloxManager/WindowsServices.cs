using System.Diagnostics;
using System.Management;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LocalRobloxManager.Core;
using Microsoft.Win32;

namespace LocalRobloxManager;

public sealed class WindowsSessionProtector : ISessionProtector
{
    private static readonly byte[] Context = Encoding.UTF8.GetBytes("LocalRobloxManager/session/v1");
    public string Protect(string session)
    {
        byte[] plain = Encoding.UTF8.GetBytes(session);
        try { return Convert.ToBase64String(ProtectedData.Protect(plain, Context, DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
    public string Unprotect(string protectedSession)
    {
        try
        {
            byte[] plain = ProtectedData.Unprotect(Convert.FromBase64String(protectedSession), Context, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(plain); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        { throw new UserMessageException("This saved session cannot be opened by this Windows account. Sign in again to replace it."); }
    }
}

public sealed record ClientIdentity(int ProcessId, DateTime StartTimeUtc);
public sealed record ClientSnapshot(MemoryMetrics Memory, TimeSpan Uptime, IntPtr WindowHandle);

public sealed class ClientProcesses
{
    public static bool RobloxIsRunning()
    {
        var clients = Process.GetProcessesByName("RobloxPlayerBeta");
        try { return clients.Any(p => p.SessionId == Process.GetCurrentProcess().SessionId); }
        finally { foreach (var client in clients) client.Dispose(); }
    }

    public async Task<ClientIdentity?> StartAsync(LaunchTarget target, string ticket, long tracker, CancellationToken cancellation)
    {
        using var protocol = Registry.ClassesRoot.OpenSubKey(@"roblox-player\shell\open\command");
        if (protocol?.GetValue(null) is not string command || string.IsNullOrWhiteSpace(command))
            throw new UserMessageException("Install Roblox Player from Roblox's website first, then try launching again.");
        cancellation.ThrowIfCancellationRequested();
        string uri = target.BuildPlayerUri(ticket, tracker, DateTimeOffset.UtcNow);
        try { using var launcher = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception)
        { throw new UserMessageException("Windows could not open Roblox Player. Open Roblox once from its website, then try again."); }
        // A ticket/launch URI is never logged, saved, or placed on the clipboard.
        var until = DateTime.UtcNow.AddSeconds(25);
        while (DateTime.UtcNow < until && !cancellation.IsCancellationRequested)
        {
            await Task.Delay(1200, CancellationToken.None);
            var identity = await Task.Run(() => FindTracker(tracker));
            if (identity is not null) return identity;
        }
        return null;
    }

    private static ClientIdentity? FindTracker(long tracker)
    {
        try
        {
            string digits = tracker.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var marker = new Regex(@"(?:-b\s+|browsertrackerid:)" + Regex.Escape(digits) + @"(?=[+\s""']|$)", RegexOptions.CultureInvariant);
            using var searcher = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'RobloxPlayerBeta.exe'");
            using var results = searcher.Get();
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    if (item["CommandLine"] is not string args || !marker.IsMatch(args)) continue;
                    using var process = Process.GetProcessById(Convert.ToInt32(item["ProcessId"]));
                    if (process.SessionId == Process.GetCurrentProcess().SessionId)
                        return new(process.Id, process.StartTime.ToUniversalTime());
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException) { }
        return null;
    }

    public static ClientSnapshot? Read(ClientIdentity identity)
    {
        try
        {
            using var process = Process.GetProcessById(identity.ProcessId);
            if (process.HasExited || process.ProcessName != "RobloxPlayerBeta" || process.StartTime.ToUniversalTime() != identity.StartTimeUtc ||
                process.SessionId != Process.GetCurrentProcess().SessionId) return null;
            MemoryMetrics memory;
            try
            {
                using var handle = VerifiedClientHandle.Open(identity, false);
                memory = MemoryMetrics.Read(handle);
            }
            catch (UserMessageException) { memory = new(process.WorkingSet64 / 1048576d, null, process.PrivateMemorySize64 / 1048576d); }
            return new(memory, DateTime.UtcNow - identity.StartTimeUtc, process.MainWindowHandle);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    public static void Close(ClientIdentity identity)
    {
        using var process = Process.GetProcessById(identity.ProcessId);
        if (process.HasExited || process.ProcessName != "RobloxPlayerBeta" || process.StartTime.ToUniversalTime() != identity.StartTimeUtc ||
            process.SessionId != Process.GetCurrentProcess().SessionId)
            throw new UserMessageException("That Roblox client has already closed. No other process was changed.");
        process.Kill(entireProcessTree: false);
    }
    public static bool StillExists(ClientIdentity identity)
    {
        Process process;
        try { process = Process.GetProcessById(identity.ProcessId); }
        catch (ArgumentException) { return false; }
        using (process)
        {
            if (process.HasExited) return false;
            using var guard = VerifiedClientHandle.Open(identity, false);
            return VerifiedClientHandle.IsAlive(guard);
        }
    }

    public static void BringForward(ClientIdentity identity)
    {
        if (Read(identity) is not { WindowHandle: var handle } || handle == IntPtr.Zero)
            throw new UserMessageException("This client does not have a visible window yet.");
        ShowWindow(handle, 9);
        SetForegroundWindow(handle);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr handle, int command);
}

// Optional legacy compatibility gate. No injection, handle-closing utility, or client-file changes.
public sealed class MultiClientCompatibility : IDisposable
{
    private Thread? _thread;
    private readonly ManualResetEventSlim _stop = new(false);
    public bool Enabled => _thread is not null;

    public async Task EnableAsync()
    {
        if (Enabled) return;
        if (ClientProcesses.RobloxIsRunning())
            throw new UserMessageException("Close Roblox before enabling multiple-client compatibility, then launch your accounts from here.");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _stop.Reset();
        var thread = new Thread(() =>
        {
            Mutex? mutex = null;
            bool owned = false;
            try
            {
                mutex = new Mutex(false, "ROBLOX_singletonMutex");
                try { owned = mutex.WaitOne(0); } catch (AbandonedMutexException) { owned = true; }
                if (!owned) throw new UserMessageException("Another program already owns Roblox's multiple-client compatibility lock. Close it and try again.");
                using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "ROBLOX_singletonEvent");
                started.SetResult();
                _stop.Wait();
            }
            catch (Exception ex) { started.TrySetException(ex); }
            finally { if (owned) mutex!.ReleaseMutex(); mutex?.Dispose(); }
        }) { IsBackground = true, Name = "Roblox compatibility gate" };
        thread.Start();
        try { await started.Task; _thread = thread; }
        catch { _stop.Set(); thread.Join(2000); throw; }
    }

    public void Disable()
    {
        _stop.Set();
        _thread?.Join(2000);
        _thread = null;
    }
    public void Dispose() { Disable(); _stop.Dispose(); }
}

public static class FriendlyErrors
{
    public static string Describe(Exception error) => error switch
    {
        UserMessageException => error.Message,
        OperationCanceledException => "The operation was cancelled or timed out.",
        HttpRequestException => "Could not reach Roblox. Check your connection and try again.",
        UnauthorizedAccessException => "Windows denied access to the local account file. No account data was deliberately removed.",
        IOException => "The local account file could not be written. Check free disk space and folder access.",
        _ => "This action could not be completed. Try again; your saved accounts have not been deliberately removed."
    };
}
