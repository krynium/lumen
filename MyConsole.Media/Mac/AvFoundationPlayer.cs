using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MyConsole.Media.Mac;

/// <summary>
/// Decodes a video with AVAssetReader (hardware accelerated, no extra libraries) on a background thread,
/// paces frames to the video's own timestamps, and loops forever. Audio is never decoded.
/// </summary>
internal sealed unsafe class AvFoundationPlayer : IVideoPlayer
{
    private const uint PixelFormatBgra = 0x42475241;       // 'BGRA'
    private const nint ReaderStatusCompleted = 2, ReaderStatusFailed = 3;

    private readonly string _path;
    private readonly int _maxDimension;
    private readonly object _frameLock = new();
    private readonly ManualResetEventSlim _running = new(true);
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _thread;
    private byte[] _frame = [];
    private int _width, _height, _stride;
    private bool _hasFrame;

    public AvFoundationPlayer(string path, int maxDimension)
    {
        _path = path;
        _maxDimension = Math.Max(64, maxDimension);
        if (!File.Exists(path)) { Error = $"File not found: {path}"; _thread = new Thread(() => { }); return; }

        try { ObjC.LoadFrameworks(); }
        catch (Exception e) { Error = $"AVFoundation is unavailable: {e.Message}"; _thread = new Thread(() => { }); return; }

        _thread = new Thread(DecodeLoop) { IsBackground = true, Name = "video-decode" };
        _thread.Start();
    }

    public event Action? FrameReady;
    public string? Error { get; private set; }

    public bool TryReadFrame(FrameConsumer consume)
    {
        lock (_frameLock)
        {
            if (!_hasFrame) return false;
            consume(_frame.AsSpan(0, _stride * _height), _width, _height, _stride);
            return true;
        }
    }

    public void Pause() => _running.Reset();
    public void Resume() => _running.Set();

    private void DecodeLoop()
    {
        try
        {
            var ct = _cts.Token;
            while (!ct.IsCancellationRequested)
            {
                if (!PlayOnce(ct)) break;       // false = could not read at all: do not spin
            }
        }
        catch (Exception e) when (!_cts.IsCancellationRequested)
        {
            Error = $"Video playback failed: {e.Message}";
        }
    }

    /// <summary>Plays the file once from the start. Returns false if it could not be opened.</summary>
    private bool PlayOnce(CancellationToken ct)
    {
        var pool = ObjC.objc_autoreleasePoolPush();
        IntPtr reader = IntPtr.Zero, output = IntPtr.Zero;
        try
        {
            var url = ObjC.Msg(ObjC.Class("NSURL"), ObjC.Sel("fileURLWithPath:"), ObjC.NSString(_path));
            var asset = ObjC.Msg(ObjC.Class("AVAsset"), ObjC.Sel("assetWithURL:"), url);
            var tracks = ObjC.Msg(asset, ObjC.Sel("tracksWithMediaType:"), ObjC.NSString("vide"));
            if (ObjC.MsgCount(tracks, ObjC.Sel("count")) == 0) { Error = "The file has no video track."; return false; }
            var track = ObjC.MsgIndex(tracks, ObjC.Sel("objectAtIndex:"), 0);

            var size = ObjC.MsgSize(track, ObjC.Sel("naturalSize"));
            var scale = Math.Min(1.0, _maxDimension / Math.Max(size.Width, size.Height));
            var settings = size.Width > 0 && size.Height > 0
                ? ObjC.NSDictionary(("PixelFormatType", (int)PixelFormatBgra),
                                    ("Width", Math.Max(2, (int)(size.Width * scale) & ~1)),
                                    ("Height", Math.Max(2, (int)(size.Height * scale) & ~1)))
                : ObjC.NSDictionary(("PixelFormatType", (int)PixelFormatBgra));

            reader = ObjC.Msg(ObjC.Class("AVAssetReader"), ObjC.Sel("assetReaderWithAsset:error:"), asset, IntPtr.Zero);
            output = ObjC.Msg(ObjC.Class("AVAssetReaderTrackOutput"), ObjC.Sel("assetReaderTrackOutputWithTrack:outputSettings:"), track, settings);
            if (reader == IntPtr.Zero || output == IntPtr.Zero) { Error = "Could not open the video."; reader = output = IntPtr.Zero; return false; }

            // These are autoreleased: keep them alive past this pool, and release them when playback ends.
            ObjC.Msg(reader, ObjC.Sel("retain"));
            ObjC.Msg(output, ObjC.Sel("retain"));

            ObjC.Msg(reader, ObjC.Sel("addOutput:"), output);
            if (ObjC.MsgBool(reader, ObjC.Sel("startReading")) == 0)
            {
                Error = "Could not start reading the video (unsupported format?).";
                ReleaseReader(reader, output);
                return false;
            }
        }
        finally { ObjC.objc_autoreleasePoolPop(pool); }

        var clock = Stopwatch.StartNew();
        double? firstPts = null;
        var framesThisPass = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (!_running.IsSet)
                {
                    clock.Stop();
                    _running.Wait(ct);          // paused: resume without fast-forwarding to catch up
                    clock.Start();
                }

                var framePool = ObjC.objc_autoreleasePoolPush();
                try
                {
                    var sample = ObjC.Msg(output, ObjC.Sel("copyNextSampleBuffer"));
                    if (sample == IntPtr.Zero)
                    {
                        var status = ObjC.MsgInteger(reader, ObjC.Sel("status"));
                        if (status == ReaderStatusFailed && framesThisPass == 0) { Error = "The video could not be decoded."; return false; }
                        return true;            // end of file: caller loops
                    }
                    try
                    {
                        var pts = ObjC.CMSampleBufferGetPresentationTimeStamp(sample);
                        var seconds = pts.Timescale > 0 ? (double)pts.Value / pts.Timescale : 0;
                        firstPts ??= seconds;
                        var due = seconds - firstPts.Value;
                        var wait = due - clock.Elapsed.TotalSeconds;
                        if (wait > 0.002) ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(Math.Min(wait, 1)));

                        Store(sample);
                        framesThisPass++;
                    }
                    finally { ObjC.CFRelease(sample); }
                }
                finally { ObjC.objc_autoreleasePoolPop(framePool); }
            }
        }
        finally
        {
            ObjC.Msg(reader, ObjC.Sel("cancelReading"));
            ReleaseReader(reader, output);
        }
        return true;
    }

    private static void ReleaseReader(IntPtr reader, IntPtr output)
    {
        ObjC.Msg(output, ObjC.Sel("release"));
        ObjC.Msg(reader, ObjC.Sel("release"));
    }

    private void Store(IntPtr sample)
    {
        var image = ObjC.CMSampleBufferGetImageBuffer(sample);
        if (image == IntPtr.Zero) return;
        ObjC.CVPixelBufferLockBaseAddress(image, 1);          // 1 = read-only
        try
        {
            var w = (int)ObjC.CVPixelBufferGetWidth(image);
            var h = (int)ObjC.CVPixelBufferGetHeight(image);
            var stride = (int)ObjC.CVPixelBufferGetBytesPerRow(image);
            var src = (byte*)ObjC.CVPixelBufferGetBaseAddress(image);
            if (src == null || w <= 0 || h <= 0) return;

            lock (_frameLock)
            {
                if (_frame.Length < stride * h) _frame = new byte[stride * h];
                Marshal.Copy((IntPtr)src, _frame, 0, stride * h);
                _width = w; _height = h; _stride = stride; _hasFrame = true;
            }
        }
        finally { ObjC.CVPixelBufferUnlockBaseAddress(image, 1); }
        FrameReady?.Invoke();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _running.Set();
        if (_thread.IsAlive) _thread.Join(2000);
        _running.Dispose();
        _cts.Dispose();
    }
}
