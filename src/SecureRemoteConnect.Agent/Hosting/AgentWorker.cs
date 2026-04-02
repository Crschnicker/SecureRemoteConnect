using System.Diagnostics;
using SecureRemoteConnect.Agent.Capture;
using SecureRemoteConnect.Agent.Transport;

namespace SecureRemoteConnect.Agent.Hosting;

public class AgentWorker : BackgroundService
{
    private readonly IScreenCapture _capture;
    private readonly ConnectionManager _connectionManager;
    private readonly IConfiguration _config;
    private readonly ILogger<AgentWorker> _logger;

    private int _targetFps;
    private int _jpegQuality;
    private bool _useDirtyRects;
    private int _monitorIndex;

    public AgentWorker(
        IScreenCapture capture,
        ConnectionManager connectionManager,
        IConfiguration config,
        ILogger<AgentWorker> logger)
    {
        _capture = capture;
        _connectionManager = connectionManager;
        _config = config;
        _logger = logger;

        _targetFps = config.GetValue("Capture:TargetFps", 30);
        _jpegQuality = config.GetValue("Capture:JpegQuality", 60);
        _useDirtyRects = config.GetValue("Capture:UseDirtyRects", true);
        _monitorIndex = config.GetValue("Capture:MonitorIndex", 0);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("AgentWorker starting. Target FPS: {Fps}, Quality: {Quality}, Monitor: {Monitor}",
            _targetFps, _jpegQuality, _monitorIndex);

        // Initialize screen capture
        try
        {
            _capture.Initialize(_monitorIndex);
            _logger.LogInformation("Screen capture initialized: {Width}x{Height}, {MonitorCount} monitor(s)",
                _capture.ScreenWidth, _capture.ScreenHeight, _capture.MonitorCount);

            // Send monitor list to any connected clients
            SendMonitorList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize screen capture");
            return;
        }

        var frameInterval = TimeSpan.FromMilliseconds(1000.0 / _targetFps);
        var stopwatch = new Stopwatch();

        while (!stoppingToken.IsCancellationRequested)
        {
            stopwatch.Restart();

            try
            {
                // Only capture if there are active connections
                if (_connectionManager.HasActiveConnections())
                {
                    var result = _capture.CaptureFrame();
                    if (result != null)
                    {
                        await ProcessAndSendFrame(result, stoppingToken);
                    }
                }

                // Throttle to target FPS
                stopwatch.Stop();
                var elapsed = stopwatch.Elapsed;
                if (elapsed < frameInterval)
                {
                    await Task.Delay(frameInterval - elapsed, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in capture loop");

                // Try to reinitialize capture
                try
                {
                    _capture.Initialize(_monitorIndex);
                }
                catch
                {
                    // Wait before retrying
                    await Task.Delay(1000, stoppingToken);
                }
            }
        }

        _logger.LogInformation("AgentWorker stopping");
    }

    private async Task ProcessAndSendFrame(CaptureResult result, CancellationToken ct)
    {
        if (_useDirtyRects && !result.IsFullFrame && result.DirtyRects.Count > 0)
        {
            // Coalesce dirty rects
            var rects = DirtyRectTracker.CoalesceRects(result.DirtyRects,
                result.Width, result.Height);

            // Check if dirty area is too large - send full frame instead
            var totalArea = rects.Sum(r => r.Width * r.Height);
            var screenArea = result.Width * result.Height;

            if (totalArea > screenArea * 0.5)
            {
                await SendFullFrame(result, ct);
            }
            else
            {
                foreach (var rect in rects)
                {
                    var jpegData = FrameEncoder.EncodeDirtyRect(
                        result.FrameData, result.Width, result.Height,
                        result.Stride, rect, _jpegQuality);

                    var msg = MessageProtocol.SerializeDirtyRect(
                        rect.X, rect.Y, rect.Width, rect.Height, jpegData);

                    await _connectionManager.BroadcastAsync(msg, ct);
                }
            }
        }
        else
        {
            await SendFullFrame(result, ct);
        }
    }

    private async Task SendFullFrame(CaptureResult result, CancellationToken ct)
    {
        var jpegData = FrameEncoder.EncodeFullFrame(
            result.FrameData, result.Width, result.Height,
            result.Stride, _jpegQuality);

        var msg = MessageProtocol.SerializeFullFrame(
            result.Width, result.Height, jpegData);

        await _connectionManager.BroadcastAsync(msg, ct);
    }

    private void SendMonitorList()
    {
        var monitors = new List<MonitorInfo>();
        for (int i = 0; i < _capture.MonitorCount; i++)
        {
            var screen = System.Windows.Forms.Screen.AllScreens[i];
            monitors.Add(new MonitorInfo(
                screen.Bounds.Width,
                screen.Bounds.Height,
                screen.DeviceName));
        }

        var msg = MessageProtocol.SerializeMonitorList(monitors);
        _ = _connectionManager.BroadcastAsync(msg, CancellationToken.None);
    }

    public void ChangeMonitor(int monitorIndex)
    {
        if (monitorIndex >= 0 && monitorIndex < _capture.MonitorCount)
        {
            _monitorIndex = monitorIndex;
            _capture.Initialize(monitorIndex);
            _logger.LogInformation("Switched to monitor {Index}: {Width}x{Height}",
                monitorIndex, _capture.ScreenWidth, _capture.ScreenHeight);
        }
    }

    public void UpdateQuality(int quality)
    {
        _jpegQuality = Math.Clamp(quality, 10, 100);
    }
}
