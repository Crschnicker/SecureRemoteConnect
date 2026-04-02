using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace SecureRemoteConnect.Agent.Capture;

public sealed class DxgiScreenCapture : IScreenCapture
{
    private readonly ILogger<DxgiScreenCapture> _logger;

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDXGIOutputDuplication? _duplication;
    private ID3D11Texture2D? _stagingTexture;
    private int _monitorIndex;
    private bool _disposed;

    public int ScreenWidth { get; private set; }
    public int ScreenHeight { get; private set; }
    public int MonitorCount { get; private set; }

    public DxgiScreenCapture(ILogger<DxgiScreenCapture> logger)
    {
        _logger = logger;
    }

    public void Initialize(int monitorIndex = 0)
    {
        _monitorIndex = monitorIndex;
        ReleaseResources();
        CreateResources();
    }

    private void CreateResources()
    {
        D3D11.D3D11CreateDevice(
            null,
            DriverType.Hardware,
            DeviceCreationFlags.BgraSupport,
            null,
            out _device,
            out _context);

        if (_device is null || _context is null)
            throw new InvalidOperationException("Failed to create D3D11 device.");

        using var dxgiDevice = _device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDevice.GetAdapter();
        var adapter1 = adapter.QueryInterface<IDXGIAdapter1>();

        // Enumerate monitors
        MonitorCount = 0;
        for (int i = 0; adapter1.EnumOutputs(i, out var tempOutput).Success; i++)
        {
            tempOutput.Dispose();
            MonitorCount++;
        }

        if (_monitorIndex >= MonitorCount)
            throw new ArgumentOutOfRangeException(nameof(_monitorIndex),
                $"Monitor index {_monitorIndex} is out of range. Found {MonitorCount} monitor(s).");

        // Get selected output
        adapter1.EnumOutputs(_monitorIndex, out var output);
        using var output1 = output.QueryInterface<IDXGIOutput1>();
        output.Dispose();
        adapter1.Dispose();

        var outputDesc = output1.Description;
        var bounds = outputDesc.DesktopCoordinates;
        ScreenWidth = bounds.Right - bounds.Left;
        ScreenHeight = bounds.Bottom - bounds.Top;

        _logger.LogInformation(
            "DXGI capture initialized on monitor {Index} ({Width}x{Height})",
            _monitorIndex, ScreenWidth, ScreenHeight);

        // Create output duplication
        _duplication = output1.DuplicateOutput(_device);

        // Create staging texture for CPU read-back
        var stagingDesc = new Texture2DDescription
        {
            Width = ScreenWidth,
            Height = ScreenHeight,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            CPUAccessFlags = CpuAccessFlags.Read,
            BindFlags = BindFlags.None
        };
        _stagingTexture = _device.CreateTexture2D(stagingDesc);
    }

    public CaptureResult? CaptureFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_duplication is null || _context is null || _stagingTexture is null)
            throw new InvalidOperationException("Capture not initialized. Call Initialize() first.");

        var result = _duplication.AcquireNextFrame(100, out var frameInfo, out var desktopResource);

        if (result.Failure)
        {
            if (result == Vortice.DXGI.ResultCode.AccessLost)
            {
                _logger.LogWarning("DXGI access lost. Reinitializing capture.");
                Initialize(_monitorIndex);
            }

            return null;
        }

        try
        {
            using var desktopTexture = desktopResource!.QueryInterface<ID3D11Texture2D>();

            // Gather dirty rects
            var dirtyRects = GetDirtyRects(frameInfo);

            // Copy desktop texture to staging texture
            _context.CopyResource(_stagingTexture, desktopTexture);

            // Map the staging texture to read pixels
            var mapped = _context.Map(_stagingTexture, 0, MapMode.Read);
            try
            {
                var stride = mapped.RowPitch;
                var dataSize = stride * ScreenHeight;
                var frameData = new byte[dataSize];

                unsafe
                {
                    var srcPtr = (byte*)mapped.DataPointer;
                    Marshal.Copy((nint)srcPtr, frameData, 0, dataSize);
                }

                return new CaptureResult
                {
                    FrameData = frameData,
                    Width = ScreenWidth,
                    Height = ScreenHeight,
                    Stride = stride,
                    DirtyRects = dirtyRects,
                    IsFullFrame = dirtyRects.Count == 0
                };
            }
            finally
            {
                _context.Unmap(_stagingTexture, 0);
            }
        }
        finally
        {
            desktopResource?.Dispose();
            _duplication.ReleaseFrame();
        }
    }

    private List<CaptureRect> GetDirtyRects(OutduplFrameInfo frameInfo)
    {
        if (_duplication is null || frameInfo.TotalMetadataBufferSize == 0)
            return [];

        try
        {
            var bufferSize = frameInfo.TotalMetadataBufferSize;

            // Get dirty rects
            var dirtyBuffer = new Vortice.RawRect[bufferSize / Marshal.SizeOf<Vortice.RawRect>()];
            if (dirtyBuffer.Length == 0) return [];

            _duplication.GetFrameDirtyRects(dirtyBuffer.Length * Marshal.SizeOf<Vortice.RawRect>(),
                dirtyBuffer, out var dirtyCount);

            var numRects = dirtyCount / Marshal.SizeOf<Vortice.RawRect>();
            var rects = new List<CaptureRect>(numRects);
            for (var i = 0; i < numRects; i++)
            {
                var r = dirtyBuffer[i];
                rects.Add(new CaptureRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
            }

            return rects;
        }
        catch (SharpGen.Runtime.SharpGenException ex)
        {
            _logger.LogDebug(ex, "Failed to get dirty rects, treating as full frame");
            return [];
        }
    }

    private void ReleaseResources()
    {
        _duplication?.Dispose();
        _duplication = null;

        _stagingTexture?.Dispose();
        _stagingTexture = null;

        _context?.Dispose();
        _context = null;

        _device?.Dispose();
        _device = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseResources();
    }
}
