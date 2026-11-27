using System;
using System.Diagnostics;

namespace MyConsole;

/// <summary>Shows desktop notifications through the platform's own tools (no extra dependencies).</summary>
public static class Notifier
{
    public static void Show(string title, string body)
    {
        try
        {
            ProcessStartInfo? psi = null;
            if (OperatingSystem.IsMacOS())
            {
                psi = new ProcessStartInfo("osascript") { UseShellExecute = false, RedirectStandardError = true };
                psi.ArgumentList.Add("-e");
                psi.ArgumentList.Add($"display notification \"{Escape(body)}\" with title \"{Escape(title)}\"");
            }
            else if (OperatingSystem.IsLinux())
            {
                psi = new ProcessStartInfo("notify-send") { UseShellExecute = false };
                psi.ArgumentList.Add(title);
                psi.ArgumentList.Add(body);
            }
            if (psi is not null) Process.Start(psi);
        }
        catch (Exception) { /* no notification tool available: the tab badge still shows */ }
    }

    // Terminal output is untrusted: keep it from breaking out of the AppleScript string.
    private static string Escape(string s)
    {
        s = s.Length > 260 ? s[..260] : s;
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
    }
}
