using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MyConsole.Sessions;

namespace MyConsole;

/// <summary>A reusable prompt or command, pasted into the active terminal from the command palette.</summary>
public sealed record Snippet(string Name, string Text);

/// <summary>One tab of a workspace: which profile, where, and what to start running in it.</summary>
public sealed record WorkspaceTab(string Profile, string? Cwd = null, string? Command = null, PaneLayout? Layout = null, bool Selected = false, Guid? ProfileId = null, string? WorkspaceName = null);

/// <summary>A named set of tabs that can be reopened together (e.g. "api: server, tests, claude").</summary>
public sealed record Workspace(string Name, List<WorkspaceTab> Tabs);

/// <summary>User-editable JSON lists (snippets.json, workspaces.json) kept beside profiles.json.</summary>
public static class Library
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    private static string PathFor(string profilesFile, string name) =>
        Path.Combine(Path.GetDirectoryName(profilesFile) ?? ".", name);

    public static string SnippetsPath(string profilesFile) => PathFor(profilesFile, "snippets.json");
    public static string WorkspacesPath(string profilesFile) => PathFor(profilesFile, "workspaces.json");

    public static List<T> Load<T>(string path)
    {
        try { return JsonSerializer.Deserialize<List<T>>(File.ReadAllText(path), Json) ?? []; }
        catch (Exception) { return []; }
    }

    public static void Save<T>(string path, List<T> items)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(items, Json));
                File.Move(temp, path, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception) { /* a nicety; never break the app */ }
    }

    /// <summary>Adds or replaces (by name, case-insensitive) and saves.</summary>
    public static void Upsert<T>(string path, T item, Func<T, string> name)
    {
        var list = Load<T>(path);
        list.RemoveAll(x => string.Equals(name(x), name(item), StringComparison.OrdinalIgnoreCase));
        list.Add(item);
        Save(path, list.OrderBy(name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>Starter snippets written once so the feature is discoverable.</summary>
    public static void SeedSnippets(string path)
    {
        if (File.Exists(path)) return;
        Save(path, new List<Snippet>
        {
            new("Explain this error", "Explain this error and suggest the smallest fix:\n"),
            new("Review my changes", "Review the uncommitted changes in this repo for bugs and risky edits. Do not modify files."),
            new("Write tests", "Write tests for the code I just changed, following the existing test conventions."),
            new("Summarize repo", "Give me a short tour of this repository: layout, entry points, how to build and test."),
        });
    }
}
