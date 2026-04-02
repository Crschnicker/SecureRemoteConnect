using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;

namespace SecureRemoteConnect.Agent.Capture;

public sealed class GdiScreenCapture : IScreenCapture
{
    private readonly ILogger<GdiScreenCapture> _logger;

    private int _monitorIndex;
    private bool _disposed;

    public int ScreenWidth { get; private set; }
    public int ScreenHeight { get; private set; }
    public int MonitorCount => Screen.AllScreens.Length;

    public GdiScreenCapture(ILogger<GdiScreenCapture> logger)
    {
        _logger = logger;
    }

    public void Initialize(int monitorIndex = 0)
    {
        if (monitorIndex >= Screen.AllScreens.Length)
            throw new ArgumentOutOfRangeException(nameof(monitorIndex),
                $"Monitor index {monitorIndex} is out of range. Found {Screen.AllScreens.Length} monitor(s).");

        _monitorIndex = monitorIndex;

        var screen = Screen.AllScreens[_monitorIndex];
        ScreenWidth = screen.Bounds.Width;
        ScreenHeight = screen.Bounds.Height;

        _logger.LogInformation(
            "GDI capture initialized on monitor {Index} ({Width}x{Height})",
            _monitorIndex, ScreenWidth, ScreenHeight);
    }

    public CaptureResult? CaptureFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var screen = Screen.AllScreens[_monitorIndex];
        var bounds = screen.Bounds;

        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);

        try
        {
            graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _logger.LogWarning(ex, "GDI CopyFromScreen failed");
            return null;
        }

        var bitmapData = bitmap.LockBits(
            new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);

        try
        {
            var stride = bitmapData.Stride;
            var dataSize = stride * bitmap.Height;
            var frameData = new byte[dataSize];
            Marshal.Copy(bitmapData.Scan0, frameData, 0, dataSize);

            return new CaptureResult
            {
                FrameData = frameData,
                Width = bitmap.Width,
                Height = bitmap.Height,
                Stride = stride,
                DirtyRects = [],
                IsFullFrame = true
            };
        }
        finally
        {
            bitmap.UnlockBits(bitmapData);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
    }
}
