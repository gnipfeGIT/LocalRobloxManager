using System.Runtime.InteropServices;
using LocalRobloxManager.Core;

namespace LocalRobloxManager;

internal sealed class CameraZoomInput
{
    private readonly PhysicalIdleClock _idle = new();
    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Time; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Type; public MouseInput Mouse; }
    public TimeSpan Idle
    {
        get { var last = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() }; return GetLastInputInfo(ref last) ? _idle.Observe(unchecked((uint)Environment.TickCount), last.Time) : TimeSpan.Zero; }
    }
    public async Task<string> ZoomAsync(WindowTarget target, AccountAutomation options, Func<bool> enabled, CancellationToken cancellation)
    {
        using var guard = RobloxWindowBackend.ValidateTarget(target);
        if (!enabled()) return "Zoom paused";
        if (!GetClientRect(target.Handle, out var rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top) return "No client viewport available";
        var center = new WindowNative.Point { X = (rect.Right - rect.Left) / 2, Y = (rect.Bottom - rect.Top) / 2 };
        if (!ClientToScreen(target.Handle, ref center)) return "No client viewport available";
        if (options.ZoomMode == ZoomInputMode.Background)
        {
            if (center.X is < short.MinValue or > short.MaxValue || center.Y is < short.MinValue or > short.MaxValue) return "Background zoom coordinates unavailable";
            IntPtr position = new(unchecked((int)((ushort)center.X | ((uint)(ushort)center.Y << 16))));
            bool first = PostMessage(target.Handle, 0x020A, new IntPtr(120 << 16), position);
            await Task.Delay(100, cancellation);
            if (!enabled() || !VerifiedClientHandle.IsAlive(guard)) return "Background zoom interrupted";
            bool second = PostMessage(target.Handle, 0x020A, new IntPtr(unchecked((int)((uint)(ushort)-120 << 16))), position);
            return first && second ? "Background zoom pair requested (unverified)" : "Windows rejected background zoom";
        }
        if (Idle < TimeSpan.FromSeconds(options.IdleSeconds)) return "Waiting for the PC to be idle";
        IntPtr previous = GetForegroundWindow(); GetWindowThreadProcessId(previous, out uint previousPid);
        GetCursorPos(out var cursor); bool minimized = WindowNative.IsIconic(target.Handle), ownFocus = false;
        try
        {
            if (minimized) { WindowNative.ShowWindowAsync(target.Handle, 9); await Task.Delay(150, cancellation); }
            if (!enabled() || Idle < TimeSpan.FromSeconds(options.IdleSeconds)) return "Zoom postponed by user activity";
            if (!WindowNative.SetForegroundWindow(target.Handle)) return "Windows blocked focus; zoom not sent";
            await Task.Delay(75, cancellation);
            if (!enabled() || GetForegroundWindow() != target.Handle || Idle < TimeSpan.FromSeconds(options.IdleSeconds)) return "Focus was not confirmed; zoom not sent";
            ownFocus = true;
            if (!GetClientRect(target.Handle, out rect)) return "Client viewport unavailable";
            center = new() { X = (rect.Right - rect.Left) / 2, Y = (rect.Bottom - rect.Top) / 2 }; ClientToScreen(target.Handle, ref center);
            if (WindowNative.GetAncestor(WindowFromPoint(center), 2) != target.Handle) return "Client viewport is covered; zoom not sent";
            SendMove(center); SendWheel(120);
            await Task.Delay(100, cancellation);
            if (!enabled() || !VerifiedClientHandle.IsAlive(guard) || GetForegroundWindow() != target.Handle || Idle < TimeSpan.FromSeconds(options.IdleSeconds))
                return "Zoom interrupted by activity; camera may have moved one step";
            SendWheel(-120);
            return "Camera zoom pair sent (idle prevention unverified)";
        }
        finally
        {
            bool quiet = Idle >= TimeSpan.FromSeconds(options.IdleSeconds);
            if (ownFocus && GetForegroundWindow() == target.Handle && quiet)
            {
                SendMove(cursor);
                if (minimized && VerifiedClientHandle.IsAlive(guard)) WindowNative.ShowWindowAsync(target.Handle, 6);
                GetWindowThreadProcessId(previous, out uint currentPid);
                if (currentPid == previousPid && WindowNative.IsWindow(previous)) WindowNative.SetForegroundWindow(previous);
            }
            else if (!ownFocus && minimized && quiet && VerifiedClientHandle.IsAlive(guard)) WindowNative.ShowWindowAsync(target.Handle, 6);
        }
    }
    private void SendWheel(int delta) => Send(new MouseInput { Data = unchecked((uint)delta), Flags = 0x0800 });
    private void SendMove(WindowNative.Point point)
    {
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77), width = GetSystemMetrics(78), height = GetSystemMetrics(79);
        if (width <= 1 || height <= 1) return;
        Send(new MouseInput { X = (int)Math.Clamp((long)(point.X - left) * 65535 / (width - 1), 0, 65535), Y = (int)Math.Clamp((long)(point.Y - top) * 65535 / (height - 1), 0, 65535), Flags = 0x8000 | 0x4000 | 1 });
    }
    private void Send(MouseInput mouse)
    {
        mouse.Time = unchecked((uint)Environment.TickCount); _idle.RecordInjection(mouse.Time);
        if (SendInput(1, [new Input { Type = 0, Mouse = mouse }], Marshal.SizeOf<Input>()) != 1) throw new UserMessageException("Windows rejected the camera input. No elevation was requested.");
    }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput input);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out WindowNative.Point point);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out WindowNative.Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref WindowNative.Point point);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(WindowNative.Point point);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam);
}
