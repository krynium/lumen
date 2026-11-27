namespace MyConsole.Media;

/// <summary>Plays a video file silently and in a loop, exposing the newest decoded frame as BGRA pixels.</summary>
public interface IVideoPlayer : IDisposable
{
    /// <summary>Raised on the decoder thread whenever a new frame is available (it carries no pixels).</summary>
    event Action? FrameReady;

    /// <summary>Set if the file could not be opened or decoded; no frames will arrive.</summary>
    string? Error { get; }

    /// <summary>
    /// Hands the newest frame to <paramref name="consume"/> (pixels, width, height) while holding the frame lock,
    /// so the decoder cannot overwrite it mid-copy. Returns false when there is no frame yet.
    /// </summary>
    bool TryReadFrame(FrameConsumer consume);

    /// <summary>Stops decoding (to save CPU while the tab is hidden); <see cref="Resume"/> continues.</summary>
    void Pause();
    void Resume();
}

public delegate void FrameConsumer(ReadOnlySpan<byte> bgra, int width, int height, int stride);

public static class VideoPlayer
{
    /// <summary>True when this platform has a video backend. Currently macOS only.</summary>
    public static bool IsSupported => OperatingSystem.IsMacOS();

    /// <param name="maxDimension">Frames are decoded no larger than this on their longer side (saves memory and CPU).</param>
    public static IVideoPlayer Create(string path, int maxDimension = 960) =>
        OperatingSystem.IsMacOS()
            ? new Mac.AvFoundationPlayer(path, maxDimension)
            : throw new PlatformNotSupportedException("Video backgrounds are only supported on macOS for now.");
}
