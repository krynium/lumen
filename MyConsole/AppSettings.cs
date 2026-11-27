using System;
using System.IO;
using System.Text.Json;

namespace MyConsole;

/// <summary>App-wide preferences (not per profile), kept in settings.json next to profiles.json.</summary>
public sealed class AppSettings
{
    /// <summary>Show a desktop notification when a background tab needs attention.</summary>
    public bool Notifications { get; set; } = true;

    /// <summary>Include the last lines of output in desktop notifications.</summary>
    public bool NotificationPreview { get; set; } = true;

    /// <summary>Only report "finished" for work that ran at least this many seconds.</summary>
    public int NotifyAfterSeconds { get; set; } = 8;

    /// <summary>Ask before pasting text that has several lines into a shell that cannot tell it is a paste.</summary>
    public bool ConfirmMultilinePaste { get; set; } = true;

    /// <summary>Reopen the tabs (profile and folder) that were open when the app was last closed.</summary>
    public bool RestoreSession { get; set; } = true;

    /// <summary>Space between the terminal text and the pane edge, in pixels.</summary>
    public int TerminalPadding { get; set; } = 8;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string PathFor(string profilesFile) =>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(profilesFile) ?? ".", "settings.json");

    public static AppSettings Load(string profilesFile)
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(PathFor(profilesFile))) ?? new(); }
        catch (Exception) { return new(); }
    }

    public void Save(string profilesFile)
    {
        try
        {
            var path = PathFor(profilesFile);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception) { /* preferences are a nicety; failing to save must not break the app */ }
    }
}
