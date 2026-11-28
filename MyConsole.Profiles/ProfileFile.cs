using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MyConsole.Profiles;

/// <summary>
/// Result of reading a profiles file. <see cref="Set"/> is null when nothing usable was found;
/// <see cref="Messages"/> lists everything that was wrong or skipped (it can be non-empty even when Set is not).
/// </summary>
public sealed record ParseResult(ProfileSet? Set, IReadOnlyList<string> Messages);

/// <summary>Reads and writes the JSON profiles file, validating as it goes.</summary>
public static partial class ProfileFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();

    private sealed class FileDto
    {
        public string? DefaultProfile { get; set; }
        public Guid? DefaultProfileId { get; set; }
        public List<ProfileDto>? Profiles { get; set; }
    }

    private sealed class ProfileDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Command { get; set; }
        public List<string>? Args { get; set; }
        public string? Cwd { get; set; }
        public string? Accent { get; set; }
        public string? Background { get; set; }
        public string? Foreground { get; set; }
        public Dictionary<string, string>? Env { get; set; }
        public string? FontFamily { get; set; }
        public double? FontSize { get; set; }
        public bool? BoldIntenseText { get; set; }
        public string? CursorColor { get; set; }
        public string? Theme { get; set; }
        public string? Effect { get; set; }
        public double? EffectStrength { get; set; }
        public JsonElement? EffectSettings { get; set; }
        public bool? RetainCommandHistory { get; set; }
        public JsonElement? EffectStack { get; set; }
        public MediaDto? Image { get; set; }
        public MediaDto? Video { get; set; }
    }

    private sealed class MediaDto
    {
        public string? Path { get; set; }
        public double? Opacity { get; set; }
        public string? Fit { get; set; }
    }

    public static ParseResult Parse(string json)
    {
        FileDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<FileDto>(json, Options);
        }
        catch (JsonException e)
        {
            var where = e.LineNumber is { } line ? $" (line {line + 1})" : "";
            return new ParseResult(null, [$"Invalid JSON{where}: {e.Message.Split('.')[0]}"]);
        }

        if (dto?.Profiles is null)
            return new ParseResult(null, ["The file has no \"profiles\" list."]);

        var messages = new List<string>();
        var profiles = new List<Profile>();
        for (var i = 0; i < dto.Profiles.Count; i++)
        {
            var d = dto.Profiles[i];
            var label = string.IsNullOrWhiteSpace(d?.Name) ? $"profile #{i + 1}" : $"profile \"{d.Name}\"";

            if (d is null || string.IsNullOrWhiteSpace(d.Name)) { messages.Add($"Skipped {label}: missing \"name\"."); continue; }
            if (string.IsNullOrWhiteSpace(d.Command)) { messages.Add($"Skipped {label}: missing \"command\"."); continue; }
            if (profiles.Any(p => ProfileSet.Same(p.Name, d.Name))) { messages.Add($"Skipped {label}: duplicate name."); continue; }

            var id = Profile.LegacyId(d.Name);
            if (d.Id is not null && (!Guid.TryParse(d.Id, out id) || id == Guid.Empty || profiles.Any(p => p.Id == id)))
            {
                id = Profile.LegacyId(d.Name);
                messages.Add($"{label}: invalid or duplicate id; assigned a replacement.");
            }
            profiles.Add(new Profile(
                d.Name.Trim(),
                d.Command.Trim(),
                d.Args?.ToArray() ?? [],
                string.IsNullOrWhiteSpace(d.Cwd) ? null : d.Cwd,
                Color(d.Accent, "accent", label, messages) ?? Profile.DefaultAccent,
                Color(d.Background, "background", label, messages),
                Color(d.Foreground, "foreground", label, messages),
                d.Env,
                string.IsNullOrWhiteSpace(d.FontFamily) ? null : d.FontFamily.Trim(),
                FontSize(d.FontSize, label, messages),
                Color(d.CursorColor, "cursorColor", label, messages),
                Media(d.Image, "image", label, messages),
                Media(d.Video, "video", label, messages),
                string.IsNullOrWhiteSpace(d.Theme) ? null : d.Theme.Trim(),
                string.IsNullOrWhiteSpace(d.Effect) ? null : d.Effect.Trim(),
                d.EffectStrength is { } g ? Math.Clamp(g, 0, 1) : null,
                d.BoldIntenseText ?? true,
                ReadEffectSettings(d.EffectSettings, label, messages)) { Id = id, RetainCommandHistory = d.RetainCommandHistory == true, EffectStack = ReadLayers(d.EffectStack, label, messages) });
        }

        if (profiles.Count == 0)
        {
            messages.Add("No valid profiles found.");
            return new ParseResult(null, messages);
        }

        var chosen = profiles.FirstOrDefault(p => ProfileSet.Same(p.Name, dto.DefaultProfile ?? "")) ?? profiles.FirstOrDefault(p => p.Id == dto.DefaultProfileId);
        if (!string.IsNullOrWhiteSpace(dto.DefaultProfile) && chosen is null)
            messages.Add($"defaultProfile \"{dto.DefaultProfile}\" does not exist; using \"{profiles[0].Name}\".");

        return new ParseResult(new ProfileSet(profiles, chosen?.Name ?? ""), messages);
    }

    private static IReadOnlyList<EffectLayer>? ReadLayers(JsonElement? element, string label, List<string> messages)
    {
        if (element is null) return null;
        if (element.Value.ValueKind != JsonValueKind.Array)
        {
            messages.Add($"{label}: effectStack must be a list.");
            return null;
        }
        var layers = new List<EffectLayer>();
        foreach (var item in element.Value.EnumerateArray())
        {
            try
            {
                var layer = item.Deserialize<EffectLayer>(Options);
                if (layer is not null && !string.IsNullOrWhiteSpace(layer.Effect)) { layers.Add(layer); continue; }
            }
            catch (JsonException) { }
            messages.Add($"{label}: ignored an invalid effect layer.");
        }
        return layers;
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>? ReadEffectSettings(JsonElement? settings, string label, List<string> messages)
    {
        if (settings is null) return null;
        if (settings.Value.ValueKind != JsonValueKind.Object)
        {
            messages.Add($"{label}: effectSettings must be an object.");
            return null;
        }
        var result = new Dictionary<string, IReadOnlyDictionary<string, JsonElement>>(StringComparer.OrdinalIgnoreCase);
        foreach (var effect in settings.Value.EnumerateObject())
        {
            if (effect.Value.ValueKind != JsonValueKind.Object)
            {
                messages.Add($"{label}: ignored settings for {effect.Name}, expected an object.");
                continue;
            }
            var fields = new Dictionary<string, JsonElement>();
            foreach (var field in effect.Value.EnumerateObject()) fields[field.Name] = field.Value;
            result[effect.Name] = fields;
        }
        return result;
    }

    private static double FontSize(double? value, string label, List<string> messages)
    {
        if (value is null) return double.NaN;
        if (value is >= Profile.MinFontSize and <= Profile.MaxFontSize) return value.Value;
        messages.Add($"{label}: \"fontSize\" must be between {Profile.MinFontSize} and {Profile.MaxFontSize}; using {Profile.DefaultFontSize}.");
        return double.NaN;
    }

    private static BackgroundMedia? Media(MediaDto? d, string field, string label, List<string> messages)
    {
        if (d is null) return null;
        if (string.IsNullOrWhiteSpace(d.Path))
        {
            messages.Add($"{label}: \"{field}\" needs a \"path\"; ignored.");
            return null;
        }
        var opacity = d.Opacity ?? 0.35;
        if (opacity is < 0 or > 1)
        {
            messages.Add($"{label}: \"{field}.opacity\" must be between 0 and 1; using 0.35.");
            opacity = 0.35;
        }
        var fit = MediaFit.Cover;
        if (!string.IsNullOrWhiteSpace(d.Fit) && !Enum.TryParse(d.Fit, ignoreCase: true, out fit))
        {
            messages.Add($"{label}: \"{field}.fit\" must be cover, contain, stretch or center; using cover.");
            fit = MediaFit.Cover;
        }
        return new BackgroundMedia(d.Path, opacity, fit);
    }

    private static string? Color(string? value, string field, string label, List<string> messages)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (HexColor().IsMatch(value)) return value;
        messages.Add($"{label}: \"{field}\" must look like #RRGGBB, got \"{value}\"; ignored.");
        return null;
    }

    private static MediaDto? ToDto(BackgroundMedia? m) =>
        m is null ? null : new MediaDto { Path = m.Path, Opacity = m.Opacity, Fit = m.Fit.ToString().ToLowerInvariant() };

    public static string Serialize(ProfileSet set) => JsonSerializer.Serialize(new FileDto
    {
        DefaultProfile = set.Default.Name,
        DefaultProfileId = set.Default.Id,
        Profiles = set.Profiles.Select(p => new ProfileDto
        {
            Id = p.Id.ToString(),
            Name = p.Name,
            Command = p.Command,
            Args = [.. p.Args],
            Cwd = p.Cwd,
            Accent = p.Accent,
            Background = p.Background,
            Foreground = p.Foreground,
            Env = p.Env?.ToDictionary(kv => kv.Key, kv => kv.Value),
            FontFamily = p.FontFamily,
            FontSize = p.ConfiguredFontSize,
            BoldIntenseText = p.BoldIntenseText ? null : false,
            CursorColor = p.CursorColor,
            Image = ToDto(p.Image),
            Video = ToDto(p.Video),
            Theme = p.Theme,
            Effect = p.Effect,
            RetainCommandHistory = p.RetainCommandHistory ? true : null,
            EffectStack = p.EffectStack is null ? null : JsonSerializer.SerializeToElement(p.EffectStack, Options),
            EffectStrength = p.EffectStrength,
            EffectSettings = p.EffectSettings is null ? null : JsonSerializer.SerializeToElement(p.EffectSettings),
        }).ToList(),
    }, Options);
}
