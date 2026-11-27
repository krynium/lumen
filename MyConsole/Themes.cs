using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;

namespace MyConsole;

/// <summary>A named color scheme: default text, background, cursor and the 16 ANSI colors.</summary>
public sealed record TerminalTheme(string Name, string Background, string Foreground, string Cursor, string[] Ansi)
{
    /// <summary>Id of a render effect (see <c>RenderEffects</c>) this theme suggests; a profile can override or disable it.</summary>
    public string? Effect { get; init; }

    /// <summary>Strength (0..1) for <see cref="Effect"/>; null uses the effect's own default.</summary>
    public double? EffectStrength { get; init; }

    private Color[]? _ansi;
    public Color[] AnsiColors => _ansi ??= Ansi.Select(Color.Parse).ToArray();
}

public static class Themes
{
    public static readonly TerminalTheme Default = new("Default", "#1E1E1E", "#D4D4D4", "#FFFFFF",
        ["#000000", "#CD3131", "#0DBC79", "#E5E510", "#2472C8", "#BC3FBC", "#11A8CD", "#E5E5E5",
         "#666666", "#F14C4C", "#23D18B", "#F5F543", "#3B8EEA", "#D670D6", "#29B8DB", "#FFFFFF"]);

    public static readonly IReadOnlyList<TerminalTheme> All =
    [
        Default,
        new("Neon Nights", "#08060F", "#E8E6FF", "#FF2EC4",
            ["#14102A", "#FF2E63", "#08FFC8", "#FFF01F", "#3D7BFF", "#FF2EC4", "#00E5FF", "#D9D6F5",
             "#4B4580", "#FF5C85", "#5CFFDB", "#FFF75C", "#7DA2FF", "#FF70D9", "#6BF0FF", "#FFFFFF"]) { Effect = "neon", EffectStrength = 0.7 },
        new("Dracula", "#282A36", "#F8F8F2", "#F8F8F2",
            ["#21222C", "#FF5555", "#50FA7B", "#F1FA8C", "#BD93F9", "#FF79C6", "#8BE9FD", "#F8F8F2",
             "#6272A4", "#FF6E6E", "#69FF94", "#FFFFA5", "#D6ACFF", "#FF92DF", "#A4FFFF", "#FFFFFF"]),
        new("Tokyo Night", "#1A1B26", "#C0CAF5", "#C0CAF5",
            ["#15161E", "#F7768E", "#9ECE6A", "#E0AF68", "#7AA2F7", "#BB9AF7", "#7DCFFF", "#A9B1D6",
             "#414868", "#F7768E", "#9ECE6A", "#E0AF68", "#7AA2F7", "#BB9AF7", "#7DCFFF", "#C0CAF5"]),
        new("Catppuccin Mocha", "#1E1E2E", "#CDD6F4", "#F5E0DC",
            ["#45475A", "#F38BA8", "#A6E3A1", "#F9E2AF", "#89B4FA", "#F5C2E7", "#94E2D5", "#BAC2DE",
             "#585B70", "#F38BA8", "#A6E3A1", "#F9E2AF", "#89B4FA", "#F5C2E7", "#94E2D5", "#A6ADC8"]),
        new("Nord", "#2E3440", "#D8DEE9", "#D8DEE9",
            ["#3B4252", "#BF616A", "#A3BE8C", "#EBCB8B", "#81A1C1", "#B48EAD", "#88C0D0", "#E5E9F0",
             "#4C566A", "#BF616A", "#A3BE8C", "#EBCB8B", "#81A1C1", "#B48EAD", "#8FBCBB", "#ECEFF4"]),
        new("Gruvbox Dark", "#282828", "#EBDBB2", "#EBDBB2",
            ["#282828", "#CC241D", "#98971A", "#D79921", "#458588", "#B16286", "#689D6A", "#A89984",
             "#928374", "#FB4934", "#B8BB26", "#FABD2F", "#83A598", "#D3869B", "#8EC07C", "#EBDBB2"]),
        new("One Half Dark", "#282C34", "#DCDFE4", "#FFFFFF",
            ["#282C34", "#E06C75", "#98C379", "#E5C07B", "#61AFEF", "#C678DD", "#56B6C2", "#DCDFE4",
             "#5A6374", "#E06C75", "#98C379", "#E5C07B", "#61AFEF", "#C678DD", "#56B6C2", "#DCDFE4"]),
        new("One Dark", "#282C34", "#ABB2BF", "#528BFF",
            ["#282C34", "#E06C75", "#98C379", "#E5C07B", "#61AFEF", "#C678DD", "#56B6C2", "#ABB2BF",
             "#5C6370", "#E06C75", "#98C379", "#E5C07B", "#61AFEF", "#C678DD", "#56B6C2", "#FFFFFF"]),
        new("Solarized Dark", "#002B36", "#839496", "#93A1A1",
            ["#073642", "#DC322F", "#859900", "#B58900", "#268BD2", "#D33682", "#2AA198", "#EEE8D5",
             "#586E75", "#CB4B16", "#586E75", "#657B83", "#839496", "#6C71C4", "#93A1A1", "#FDF6E3"]),
        new("Solarized Light", "#FDF6E3", "#657B83", "#586E75",
            ["#073642", "#DC322F", "#859900", "#B58900", "#268BD2", "#D33682", "#2AA198", "#EEE8D5",
             "#586E75", "#CB4B16", "#586E75", "#657B83", "#839496", "#6C71C4", "#93A1A1", "#FDF6E3"]),
        new("GitHub Light", "#FFFFFF", "#24292F", "#044289",
            ["#24292F", "#CF222E", "#116329", "#4D2D00", "#0969DA", "#8250DF", "#1B7C83", "#6E7781",
             "#57606A", "#A40E26", "#1A7F37", "#633C01", "#218BFF", "#A475F9", "#3192AA", "#8C959F"]),
        new("Catppuccin Macchiato", "#24273A", "#CAD3F5", "#F4DBD6",
            ["#494D64", "#ED8796", "#A6DA95", "#EED49F", "#8AADF4", "#F5BDE6", "#8BD5CA", "#B8C0E0",
             "#5B6078", "#ED8796", "#A6DA95", "#EED49F", "#8AADF4", "#F5BDE6", "#8BD5CA", "#A5ADCB"]),
        new("Catppuccin Frappé", "#303446", "#C6D0F5", "#F2D5CF",
            ["#51576D", "#E78284", "#A6D189", "#E5C890", "#8CAAEE", "#F4B8E4", "#81C8BE", "#B5BFE2",
             "#626880", "#E78284", "#A6D189", "#E5C890", "#8CAAEE", "#F4B8E4", "#81C8BE", "#A5ADCE"]),
        new("Catppuccin Latte", "#EFF1F5", "#4C4F69", "#DC8A78",
            ["#5C5F77", "#D20F39", "#40A02B", "#DF8E1D", "#1E66F5", "#EA76CB", "#179299", "#ACB0BE",
             "#6C6F85", "#D20F39", "#40A02B", "#DF8E1D", "#1E66F5", "#EA76CB", "#179299", "#BCC0CC"]),
        new("Rosé Pine", "#191724", "#E0DEF4", "#E0DEF4",
            ["#26233A", "#EB6F92", "#31748F", "#F6C177", "#9CCFD8", "#C4A7E7", "#EBBCBA", "#E0DEF4",
             "#6E6A86", "#EB6F92", "#31748F", "#F6C177", "#9CCFD8", "#C4A7E7", "#EBBCBA", "#E0DEF4"]),
        new("Rosé Pine Dawn", "#FAF4ED", "#575279", "#575279",
            ["#F2E9E1", "#B4637A", "#286983", "#EA9D34", "#56949F", "#907AA9", "#D7827E", "#575279",
             "#9893A5", "#B4637A", "#286983", "#EA9D34", "#56949F", "#907AA9", "#D7827E", "#575279"]),
        new("Everforest Dark", "#2D353B", "#D3C6AA", "#D3C6AA",
            ["#475258", "#E67E80", "#A7C080", "#DBBC7F", "#7FBBB3", "#D699B6", "#83C092", "#D3C6AA",
             "#475258", "#E67E80", "#A7C080", "#DBBC7F", "#7FBBB3", "#D699B6", "#83C092", "#D3C6AA"]),
        new("Kanagawa", "#1F1F28", "#DCD7BA", "#C8C093",
            ["#16161D", "#C34043", "#76946A", "#C0A36E", "#7E9CD8", "#957FB8", "#6A9589", "#C8C093",
             "#727169", "#E82424", "#98BB6C", "#E6C384", "#7FB4CA", "#938AA9", "#7AA89F", "#DCD7BA"]),
        new("Monokai", "#272822", "#F8F8F2", "#F8F8F0",
            ["#272822", "#F92672", "#A6E22E", "#F4BF75", "#66D9EF", "#AE81FF", "#A1EFE4", "#F8F8F2",
             "#75715E", "#F92672", "#A6E22E", "#F4BF75", "#66D9EF", "#AE81FF", "#A1EFE4", "#F9F8F5"]),
        new("Ayu Dark", "#0B0E14", "#BFBDB6", "#E6B450",
            ["#11151C", "#EA6C73", "#7FD962", "#F9AF4F", "#53BDFA", "#CDA1FA", "#90E1C6", "#C7C7C7",
             "#686868", "#F07178", "#AAD94C", "#FFB454", "#59C2FF", "#D2A6FF", "#95E6CB", "#FFFFFF"]),
        new("Night Owl", "#011627", "#D6DEEB", "#80A4C2",
            ["#011627", "#EF5350", "#22DA6E", "#C5E478", "#82AAFF", "#C792EA", "#21C7A8", "#FFFFFF",
             "#575656", "#EF5350", "#22DA6E", "#FFEB95", "#82AAFF", "#C792EA", "#7FDBCA", "#FFFFFF"]),
        new("GitHub Dark", "#0D1117", "#C9D1D9", "#58A6FF",
            ["#484F58", "#FF7B72", "#3FB950", "#D29922", "#58A6FF", "#BC8CFF", "#39C5CF", "#B1BAC4",
             "#6E7681", "#FFA198", "#56D364", "#E3B341", "#79C0FF", "#D2A8FF", "#56D4DD", "#F0F6FC"]),
        new("Gruvbox Light", "#FBF1C7", "#3C3836", "#3C3836",
            ["#FBF1C7", "#CC241D", "#98971A", "#D79921", "#458588", "#B16286", "#689D6A", "#7C6F64",
             "#928374", "#9D0006", "#79740E", "#B57614", "#076678", "#8F3F71", "#427B58", "#3C3836"]),
        new("One Light", "#FAFAFA", "#383A42", "#526FFF",
            ["#383A42", "#E45649", "#50A14F", "#C18401", "#4078F2", "#A626A4", "#0184BC", "#A0A1A7",
             "#4F525E", "#E06C75", "#98C379", "#E5C07B", "#61AFEF", "#C678DD", "#56B6C2", "#FFFFFF"]),
    ];

    public static TerminalTheme? Find(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : All.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
}
