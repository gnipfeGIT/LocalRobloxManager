using System.Windows;
using System.Windows.Interop;
using LocalRobloxManager.Core;

namespace LocalRobloxManager;

internal sealed class LiveThumbnail : IDisposable
{
    private IntPtr _thumbnail;
    public LiveThumbnail(Window destination, WindowTarget source, WindowBackend backend)
    {
        using var guard = backend.Verify(source);
        if (WindowNative.DwmRegisterThumbnail(new WindowInteropHelper(destination).Handle, source.Handle, out _thumbnail) != 0)
            throw new UserMessageException("Preview unavailable. Use Show to open the client.");
    }
    public void Update(Window destination, FrameworkElement preview, bool visible)
    {
        if (_thumbnail == IntPtr.Zero) return;
        var properties = new WindowNative.ThumbnailProperties { Flags = 1 | 4 | 8 | 16, Opacity = 255, Visible = visible, ClientOnly = false };
        if (visible)
        {
            if (WindowNative.DwmQueryThumbnailSourceSize(_thumbnail, out var source) != 0) throw new UserMessageException("Preview unavailable. The client may have closed.");
            var topLeft = preview.PointToScreen(new(0, 0)); var bottomRight = preview.PointToScreen(new(preview.ActualWidth, preview.ActualHeight));
            var point = new WindowNative.Point { X = (int)Math.Round(topLeft.X), Y = (int)Math.Round(topLeft.Y) };
            WindowNative.ScreenToClient(new WindowInteropHelper(destination).Handle, ref point);
            var fit = WindowLayouts.Fit(bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y, source.Width, source.Height);
            properties.Visible = fit.Width >= 1 && fit.Height >= 1;
            properties.Destination = new() { Left = point.X + (int)fit.X, Top = point.Y + (int)fit.Y, Right = point.X + (int)(fit.X + fit.Width), Bottom = point.Y + (int)(fit.Y + fit.Height) };
        }
        if (WindowNative.DwmUpdateThumbnailProperties(_thumbnail, ref properties) != 0)
            throw new UserMessageException("Windows could not update this preview. Use Show to open the client.");
    }
    public void Dispose()
    {
        if (_thumbnail == IntPtr.Zero) return;
        WindowNative.DwmUnregisterThumbnail(_thumbnail); _thumbnail = IntPtr.Zero;
    }
}
