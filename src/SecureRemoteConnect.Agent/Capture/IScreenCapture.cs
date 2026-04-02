namespace SecureRemoteConnect.Agent.Capture;

public interface IScreenCapture : IDisposable
{
    int ScreenWidth { get; }
    int ScreenHeight { get; }
    int MonitorCount { get; }
    void Initialize(int monitorIndex = 0);
    CaptureResult? CaptureFrame();
}

public class CaptureResult
{
    public byte[] FrameData { get; init; } = Array.Empty<byte>();
    public int Width { get; init; }
    public int Height { get; init; }
    public int Stride { get; init; }
    public List<CaptureRect> DirtyRects { get; init; } = new();
    public bool IsFullFrame { get; init; }
}

public record CaptureRect(int X, int Y, int Width, int Height);
