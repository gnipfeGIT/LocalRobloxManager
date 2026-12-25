using System.Diagnostics;
using LocalRobloxManager.Core;
using Microsoft.Win32.SafeHandles;

namespace LocalRobloxManager;

public sealed record WindowTarget(ClientIdentity Identity, IntPtr Handle);
internal sealed record WindowReading(WindowTarget Target, double? PrivateMb, double WorkingSetMb, string Cpu, TimeSpan Uptime, bool Minimized, bool OtherDesktop, string? DemoName = null);
internal sealed record AccountWindowLabel(ClientIdentity Identity, string Name, string Username, string Group, bool Main);
internal sealed record SavedWindowPlacement(WindowTarget Target, WindowNative.Placement Placement, PixelRect Bounds);

internal abstract class WindowBackend : IDisposable
{
    public abstract IReadOnlyList<WindowReading> Discover();
    public abstract IDisposable Verify(WindowTarget target);
    public virtual void Dispose() { }
    public bool Show(WindowTarget target)
    {
        using var guard = Verify(target);
        WindowNative.ShowWindowAsync(target.Handle, 9);
        return WindowNative.SetForegroundWindow(target.Handle);
    }
    public void Minimize(WindowTarget target)
    {
        using var guard = Verify(target);
        if (!WindowNative.ShowWindowAsync(target.Handle, 6)) throw new UserMessageException("Windows could not minimize this client. It may have closed.");
    }
    public SavedWindowPlacement Capture(WindowTarget target)
    {
        using var guard = Verify(target);
        var placement = WindowNative.Placement.Empty;
        if (!WindowNative.GetWindowPlacement(target.Handle, ref placement)) throw new UserMessageException("Windows could not read this client's position.");
        if (!WindowNative.GetWindowRect(target.Handle, out var rect)) throw new UserMessageException("Windows could not read this client's bounds.");
        return new(target, placement, rect.Pixels);
    }
    public async Task RestoreAsync(SavedWindowPlacement saved, CancellationToken cancellation = default)
    {
        // Restoring an ordinary rectangle needs no SetWindowPlacement: that API can enqueue
        // a later minimum-size correction after SetWindowPos, undoing compact sizing again.
        if (saved.Placement.ShowCommand is 0 or 1)
        {
            await MoveAsync(saved.Target, saved.Bounds, true, cancellation);
            return;
        }
        using var guard = Verify(saved.Target);
        var placement = saved.Placement; placement.Flags |= 4; // WPF_ASYNCWINDOWPLACEMENT; avoid waiting on a busy client thread.
        if (!WindowNative.SetWindowPlacement(saved.Target.Handle, ref placement)) throw new UserMessageException("Windows could not restore this client's previous layout.");
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(2))
        {
            cancellation.ThrowIfCancellationRequested();
            using var currentGuard = Verify(saved.Target);
            bool restored = placement.ShowCommand == 3 ? WindowNative.IsZoomed(saved.Target.Handle) : WindowNative.IsIconic(saved.Target.Handle);
            if (restored) return;
            await Task.Delay(50, cancellation);
        }
        throw new UserMessageException("The client's previous minimized/maximized state was not confirmed.");
    }
    public PixelRect Bounds(WindowTarget target)
    {
        using var guard = Verify(target);
        if (!WindowNative.GetWindowRect(target.Handle, out var rect)) throw new UserMessageException("Windows could not read this client's bounds.");
        return rect.Pixels;
    }
    public void Move(WindowTarget target, PixelRect area, bool compact = true)
    {
        if (area.Width <= 0 || area.Height <= 0) throw new UserMessageException("The requested window size is invalid.");
        using var guard = Verify(target);
        // NOSENDCHANGING skips the normal minimum tracking-size negotiation for this placement.
        // WM_SIZE / WM_WINDOWPOSCHANGED still reach the game; no styles, hooks or game files change.
        uint flags = 0x4000 | 0x10 | 0x4 | 0x200; // ASYNCWINDOWPOS | NOACTIVATE | NOZORDER | NOOWNERZORDER
        if (compact) flags |= 0x400;
        if (!WindowNative.SetWindowPos(target.Handle, IntPtr.Zero, area.X, area.Y, area.Width, area.Height, flags))
            throw new UserMessageException("Windows rejected this window placement. Switch Roblox to windowed mode and try again.");
    }
    public async Task MoveAsync(WindowTarget target, PixelRect area, bool compact = true, CancellationToken cancellation = default)
    {
        using (var guard = Verify(target))
        {
            if (WindowNative.IsIconic(target.Handle) || WindowNative.IsZoomed(target.Handle))
                WindowNative.ShowWindowAsync(target.Handle, 9);
        }
        var clock = Stopwatch.StartNew();
        while (WindowNative.IsIconic(target.Handle) || WindowNative.IsZoomed(target.Handle))
        {
            cancellation.ThrowIfCancellationRequested();
            using var guard = Verify(target);
            if (clock.Elapsed > TimeSpan.FromSeconds(2)) throw new UserMessageException("A client did not leave minimized/maximized mode. Switch it to windowed mode and try again.");
            await Task.Delay(40, cancellation);
        }
        cancellation.ThrowIfCancellationRequested();
        Move(target, area, compact);
        // SetWindowPos's asynchronous success means queued, not accepted. Require a stable exact
        // outer rectangle, including borders, before reporting success. No repeated resize loop.
        clock.Restart(); long? matchingSince = null;
        while (clock.Elapsed < TimeSpan.FromSeconds(3))
        {
            cancellation.ThrowIfCancellationRequested();
            if (Bounds(target) == area)
            {
                matchingSince ??= clock.ElapsedMilliseconds;
                if (clock.ElapsedMilliseconds - matchingSince >= 350) return;
            }
            else matchingSince = null;
            await Task.Delay(50, cancellation);
        }
        var actual = Bounds(target);
        throw new UserMessageException($"A client kept {actual.Width} × {actual.Height} instead of {area.Width} × {area.Height}. " +
            (compact ? "It may be fullscreen or enforcing its own size." : "Enable Compact sizing for smaller tiles."));
    }
    public async Task<List<SavedWindowPlacement>> ArrangeAsync(IReadOnlyList<WindowTarget> targets, IReadOnlyList<PixelRect> rectangles, bool compact, CancellationToken cancellation = default)
    {
        if (targets.Count != rectangles.Count || targets.Count is < 1 or > 256 || targets.Distinct().Count() != targets.Count)
            throw new UserMessageException("Refresh the selected windows before arranging them.");
        var original = targets.Select(Capture).ToList(); // All targets must verify before any change.
        try
        {
            await Task.WhenAll(targets.Select((target, i) => MoveAsync(target, rectangles[i], compact, cancellation)));
            for (int i = 0; i < targets.Count; i++)
                if (Bounds(targets[i]) != rectangles[i]) throw new UserMessageException("A client changed size while the layout was being checked.");
            return original;
        }
        catch (Exception error)
        {
            int restored = 0;
            await Task.WhenAll(original.Select(async saved => { try { await RestoreAsync(saved); Interlocked.Increment(ref restored); } catch (Exception) { } }));
            if (error is OperationCanceledException) throw;
            throw new UserMessageException(FriendlyErrors.Describe(error) + $" Previous placements restored for {restored} of {original.Count} windows; the layout was not applied.");
        }
    }
}

internal sealed class RobloxWindowBackend : WindowBackend
{
    private readonly Dictionary<ClientIdentity, (TimeSpan Cpu, long Time)> _cpu = [];
    public static SafeProcessHandle ValidateTarget(WindowTarget target)
    {
        var handle = VerifiedClientHandle.Open(target.Identity, false);
        try
        {
            if (!WindowNative.IsWindow(target.Handle) || WindowNative.GetAncestor(target.Handle, 2) != target.Handle ||
                WindowNative.GetWindowThreadProcessId(target.Handle, out uint pid) == 0 || pid != target.Identity.ProcessId)
                throw new UserMessageException("This Roblox window closed or changed. Refresh the overview; no other window was changed.");
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }
    public override IDisposable Verify(WindowTarget target) => ValidateTarget(target);
    public override IReadOnlyList<WindowReading> Discover()
    {
        var processes = Process.GetProcessesByName("RobloxPlayerBeta");
        var valid = new Dictionary<int, (ClientIdentity Identity, double? PrivateMb, double Ws, string Cpu)>();
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    var identity = new ClientIdentity(process.Id, process.StartTime.ToUniversalTime());
                    using var handle = VerifiedClientHandle.Open(identity, false);
                    MemoryMetrics memory;
                    try { memory = MemoryMetrics.Read(handle); }
                    catch (UserMessageException) { memory = new(process.WorkingSet64 / 1048576d, null, 0); }
                    TimeSpan cpu = process.TotalProcessorTime; long now = Stopwatch.GetTimestamp();
                    string percentage = "—";
                    if (_cpu.TryGetValue(identity, out var previous))
                    {
                        double elapsed = (now - previous.Time) / (double)Stopwatch.Frequency;
                        if (elapsed > 0) percentage = Math.Clamp((cpu - previous.Cpu).TotalSeconds / elapsed / Environment.ProcessorCount * 100, 0, 100).ToString("0.0") + "%";
                    }
                    _cpu[identity] = (cpu, now);
                    valid[identity.ProcessId] = (identity, memory.PrivateWorkingSetMb, memory.WorkingSetMb, percentage);
                }
                catch (Exception error) when (error is UserMessageException or System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException) { }
            }
        }
        finally { foreach (var process in processes) process.Dispose(); }
        foreach (var id in _cpu.Keys.Where(id => !valid.Values.Any(v => v.Identity == id)).ToArray()) _cpu.Remove(id);
        var result = new List<WindowReading>();
        WindowNative.EnumWindows((hwnd, _) =>
        {
            WindowNative.GetWindowThreadProcessId(hwnd, out uint pid);
            if (!valid.TryGetValue((int)pid, out var process) || !WindowNative.IsWindowVisible(hwnd)) return true;
            var target = new WindowTarget(process.Identity, hwnd);
            try
            {
                using var guard = Verify(target);
                WindowNative.DwmGetWindowAttribute(hwnd, 14, out int cloaked, 4);
                result.Add(new(target, process.PrivateMb, process.Ws, process.Cpu, DateTime.UtcNow - process.Identity.StartTimeUtc, WindowNative.IsIconic(hwnd), cloaked != 0));
            }
            catch (UserMessageException) { }
            return true;
        }, IntPtr.Zero);
        return result.OrderBy(r => r.Target.Identity.StartTimeUtc).ThenBy(r => r.Target.Handle).ToArray();
    }
}
