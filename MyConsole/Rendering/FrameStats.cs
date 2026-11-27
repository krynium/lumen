using System;
using System.Diagnostics;

namespace MyConsole.Rendering;

/// <summary>
/// Hidden frame-time counter. Measures the time the UI thread spends recording draw commands in the
/// terminal's render callbacks (not GPU raster time), as a rolling average and worst case over the
/// last <see cref="Window"/> calls, plus how many calls happen per second. Toggle from the command palette.
/// </summary>
public static class FrameStats
{
    private const int Window = 240;
    private static readonly double[] Samples = new double[Window];
    private static int _next, _filled;
    private static long _secondStart = Stopwatch.GetTimestamp();
    private static int _callsThisSecond, _callsPerSecond;

    public static bool Enabled { get; set; }

    /// <summary>Starts a measurement; dispose (or call <see cref="End"/>) when the draw callback finishes.</summary>
    public static long Begin() => Enabled ? Stopwatch.GetTimestamp() : 0;

    public static void End(long start)
    {
        if (start == 0) return;
        var now = Stopwatch.GetTimestamp();
        Samples[_next] = (now - start) * 1000.0 / Stopwatch.Frequency;
        _next = (_next + 1) % Window;
        if (_filled < Window) _filled++;
        _callsThisSecond++;
        if (now - _secondStart >= Stopwatch.Frequency)
        {
            _callsPerSecond = _callsThisSecond;
            _callsThisSecond = 0;
            _secondStart = now;
        }
    }

    /// <summary>One line for the overlay, e.g. "draw avg 0.7 ms · worst 3.9 ms · 41 calls/s".</summary>
    public static string Summary()
    {
        if (_filled == 0) return "draw: no samples yet";
        double sum = 0, worst = 0;
        for (var i = 0; i < _filled; i++) { sum += Samples[i]; worst = Math.Max(worst, Samples[i]); }
        return $"draw avg {sum / _filled:0.00} ms · worst {worst:0.0} ms · {_callsPerSecond} calls/s";
    }
}
