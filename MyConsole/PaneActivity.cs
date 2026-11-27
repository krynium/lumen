using System;
using System.Text.RegularExpressions;

namespace MyConsole;

public sealed class PaneActivity
{
    private static readonly Regex NeedsAnswer = new(
        @"\(y/n\)|\[y/n\]|\[yes/no\]|\(yes/no\)|do you want to|would you like to|allow (this|once|always)|proceed\?|continue\?|press enter|❯\s*1\.\s*yes|^\s*1\.\s*yes\b|approve",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.Compiled);

    private DateTime? _busySince;
    private DateTime _lastOutput;
    public string? Attention { get; set; }
    public bool Unread { get; set; }

    public void Output(DateTime now)
    {
        if (_busySince is null || now - _lastOutput > TimeSpan.FromSeconds(3)) _busySince = now;
        _lastOutput = now;
    }

    public bool IsBusy(DateTime now) => _busySince is { } start &&
        now - _lastOutput < TimeSpan.FromSeconds(1.2) && _lastOutput - start >= TimeSpan.FromSeconds(1.5);

    public string? OnQuiet(DateTime now, int thresholdSeconds, Func<string> tail)
    {
        if (_busySince is not { } start || now - _lastOutput < TimeSpan.FromSeconds(2.5)) return null;
        _busySince = null;
        var seconds = (_lastOutput - start).TotalSeconds;
        if (seconds >= 1.5 && NeedsAnswer.IsMatch(tail())) return "may be waiting for your answer";
        return seconds >= thresholdSeconds ? "has gone quiet" : null;
    }

    public void EndBurst() => _busySince = null;

    public void Acknowledge()
    {
        Attention = null;
        Unread = false;
    }
}
