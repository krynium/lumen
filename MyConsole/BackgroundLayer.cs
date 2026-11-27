using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using MyConsole.Media;
using MyConsole.Profiles;

namespace MyConsole;

/// <summary>
/// Owns a profile's background picture and video: loads them, plays the video, and paints them behind the
/// terminal text. Keeps working (and says why) when a file is missing or unsupported.
/// </summary>
public sealed class BackgroundLayer : IDisposable
{
    private Bitmap? _image;
    private BackgroundMedia? _imageConfig;
    private IVideoPlayer? _video;
    private BackgroundMedia? _videoConfig;
    private WriteableBitmap? _videoBitmap;
    private int _newFrame;
    private bool _active = true;

    /// <summary>Raised (on any thread) when a new video frame is ready and the control should repaint.</summary>
    public event Action? Invalidated;

    public bool HasMedia => _image is not null || _video is not null;

    /// <summary>Why a configured image or video is not showing, or null.</summary>
    public string? Problem => _imageProblem ?? (_video?.Error is { } error ? $"Background video: {error}" : _videoProblem);
    private string? _imageProblem, _videoProblem;

    public void Apply(Profile profile)
    {
        // ---- image ----
        if (profile.Image?.Path != _imageConfig?.Path || (_imageProblem is not null && File.Exists(profile.Image?.Path)))
        {
            _imageProblem = null;
            _image?.Dispose();
            _image = null;
            if (profile.Image is { } img)
            {
                try { _image = new Bitmap(img.Path); }
                catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
                {
                    _imageProblem = $"Background image: {(File.Exists(img.Path) ? "unsupported or unreadable file" : "file not found")} ({img.Path})";
                }
            }
        }
        _imageConfig = profile.Image;

        // ---- video ----
        if (profile.Video?.Path != _videoConfig?.Path)
        {
            StopVideo();
            _videoProblem = null;
            if (profile.Video is { } vid)
            {
                if (!VideoPlayer.IsSupported) _videoProblem = "Background video is only supported on macOS for now.";
                else
                {
                    var player = VideoPlayer.Create(vid.Path);
                    player.FrameReady += OnFrame;
                    _video = player;
                    if (!_active) player.Pause();
                }
            }
        }
        _videoConfig = profile.Video;
    }

    private void OnFrame()
    {
        Interlocked.Exchange(ref _newFrame, 1);
        Invalidated?.Invoke();
    }

    /// <summary>Pauses the video while the tab is hidden so it costs nothing.</summary>
    public void SetActive(bool active)
    {
        _active = active;
        if (_video is null) return;
        if (active) _video.Resume(); else _video.Pause();
    }

    public void Draw(DrawingContext ctx, Rect bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        using (ctx.PushClip(bounds))
        {
            if (_image is not null && _imageConfig is { } ic)
                DrawFitted(ctx, _image, new Rect(_image.Size), bounds, ic);

            if (_video is not null && _videoConfig is { } vc)
            {
                UploadFrame();
                if (_videoBitmap is not null)
                    DrawFitted(ctx, _videoBitmap, new Rect(_videoBitmap.Size), bounds, vc);
            }
        }
    }

    private unsafe void UploadFrame()
    {
        if (_video is null || Interlocked.Exchange(ref _newFrame, 0) == 0) return;
        _video.TryReadFrame((pixels, w, h, stride) =>
        {
            if (_videoBitmap is null || _videoBitmap.PixelSize.Width != w || _videoBitmap.PixelSize.Height != h)
            {
                _videoBitmap?.Dispose();
                _videoBitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            }
            using var fb = _videoBitmap.Lock();
            var rowBytes = Math.Min(stride, fb.RowBytes);
            for (var y = 0; y < h; y++)
            {
                var row = pixels.Slice(y * stride, rowBytes);
                row.CopyTo(new Span<byte>((byte*)fb.Address + (long)y * fb.RowBytes, rowBytes));
            }
        });
    }

    private static void DrawFitted(DrawingContext ctx, IImage image, Rect source, Rect bounds, BackgroundMedia media)
    {
        Rect dest = media.Fit switch
        {
            MediaFit.Stretch => bounds,
            MediaFit.Center => Centered(bounds, source.Width, source.Height),
            MediaFit.Contain => Centered(bounds, source.Width * Math.Min(bounds.Width / source.Width, bounds.Height / source.Height),
                                                 source.Height * Math.Min(bounds.Width / source.Width, bounds.Height / source.Height)),
            _ /* Cover */ => Centered(bounds, source.Width * Math.Max(bounds.Width / source.Width, bounds.Height / source.Height),
                                              source.Height * Math.Max(bounds.Width / source.Width, bounds.Height / source.Height)),
        };
        using (ctx.PushOpacity(media.Opacity))
            ctx.DrawImage(image, source, dest);
    }

    private static Rect Centered(Rect bounds, double w, double h) =>
        new(bounds.X + (bounds.Width - w) / 2, bounds.Y + (bounds.Height - h) / 2, w, h);

    private void StopVideo()
    {
        if (_video is null) return;
        _video.FrameReady -= OnFrame;
        _video.Dispose();
        _video = null;
        _videoBitmap?.Dispose();
        _videoBitmap = null;
    }

    public void Dispose()
    {
        StopVideo();
        _image?.Dispose();
        _image = null;
    }
}
