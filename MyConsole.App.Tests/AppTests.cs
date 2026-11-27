using MyConsole;

public class PaletteFilterTests
{
    private static readonly PaletteItem[] Items =
    [
        new("New Tab", "⌘T", () => { }),
        new("New Tab: zsh", "profile", () => { }),
        new("Split Pane Right", "⌘D", () => { }),
        new("Workspace: backend", "3 tabs", () => { }),
        new("Snippet: git log", "paste", () => { }),
    ];

    [Fact] public void EmptyQueryKeepsEverything() => Assert.Equal(5, PaletteFilter.Apply(Items, "").Count);
    [Fact] public void WordsMatchInAnyOrderAndCase() => Assert.Equal("Split Pane Right", Assert.Single(PaletteFilter.Apply(Items, "RIGHT split")).Title);
    [Fact] public void HintIsSearchable() => Assert.Equal("Workspace: backend", Assert.Single(PaletteFilter.Apply(Items, "3 tabs")).Title);
    [Fact] public void NoMatchGivesNothing() => Assert.Empty(PaletteFilter.Apply(Items, "zzz"));
    [Fact] public void TitleMatchesRankBeforeHintMatches() => Assert.Equal("New Tab", PaletteFilter.Apply(Items, "tab")[0].Title);
}

public class FileRefsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mc-refs").FullName;
    public FileRefsTests() { File.WriteAllText(Path.Combine(_dir, "Program.cs"), "x"); Directory.CreateDirectory(Path.Combine(_dir, "src")); }
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact] public void RelativeFileWithLineAndColumn() =>
        Assert.Equal(Path.Combine(_dir, "Program.cs") + ":12:5", FileRefs.Resolve("error at Program.cs:12:5 here", 12, _dir));
    [Fact] public void ParenthesisLineStyle() =>
        Assert.Equal(Path.Combine(_dir, "Program.cs") + ":7", FileRefs.Resolve("Program.cs(7) warning", 3, _dir));
    [Fact] public void FolderIsLinkable() => Assert.Equal(Path.Combine(_dir, "src"), FileRefs.Resolve("see ./src now", 7, _dir));
    [Fact] public void MissingFileIsNotALink() => Assert.Null(FileRefs.Resolve("nope.cs:3", 2, _dir));
    [Fact] public void PlainWordIsNotALink() => Assert.Null(FileRefs.Resolve("hello world", 2, _dir));
    [Fact] public void ColumnOutsideThePathGivesNothing() => Assert.Null(FileRefs.Resolve("x Program.cs y", 0, _dir));
    [Fact] public void AbsolutePath() => Assert.Equal(Path.Combine(_dir, "Program.cs"), FileRefs.Resolve($"open {_dir}{Path.DirectorySeparatorChar}Program.cs", 10, null));
}

public class LibraryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mc-lib").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact] public void WorkspaceRoundTripKeepsTabsAndCommands()
    {
        var path = Path.Combine(_dir, "workspaces.json");
        Library.Upsert(path, new Workspace("api", [new WorkspaceTab("zsh", "/tmp", "npm run dev")]), w => w.Name);
        Library.Upsert(path, new Workspace("api", [new WorkspaceTab("bash", null)]), w => w.Name);   // same name replaces
        var all = Library.Load<Workspace>(path);
        var ws = Assert.Single(all);
        Assert.Equal("bash", Assert.Single(ws.Tabs).Profile);
    }
    [Fact] public void MissingFileLoadsEmpty() => Assert.Empty(Library.Load<Snippet>(Path.Combine(_dir, "none.json")));
    [Fact] public void SeedSnippetsCreatesUsableList()
    {
        var path = Path.Combine(_dir, "snippets.json");
        Library.SeedSnippets(path);
        Assert.NotEmpty(Library.Load<Snippet>(path));
    }
}

public class NotificationTextTests
{
    [Fact] public void KeepsLastLinesInOrder() =>
        Assert.Equal("two · three · four", NotificationText.Tail("one\ntwo\nthree\nfour"));
    [Fact] public void SkipsPromptAndBlankLines() =>
        Assert.Equal("14 tests passed", NotificationText.Tail("14 tests passed\n\nmax@mac:~/proj$"));
    [Fact] public void SkipsBoxDrawingBorders() =>
        Assert.Equal("Done. Commit these changes? (y/n)", NotificationText.Tail("Done. Commit these changes? (y/n)\n╰──────────────╯"));
    [Fact] public void LongLinesAreShortened() =>
        Assert.True(NotificationText.Tail(new string('x', 300)).Length <= 90);
    [Fact] public void EmptyScreenGivesNothing() => Assert.Equal("", NotificationText.Tail("\n  \n"));
    [Fact] public void CommandThatEndsInDollarWithTextIsKept() =>
        Assert.Equal("price is 5$ today  ok$", NotificationText.Tail("price is 5$ today  ok$"));
}

public class ThemesTests
{
    [Fact] public void NamesAreUnique() => Assert.Equal(Themes.All.Count, Themes.All.Select(t => t.Name.ToLowerInvariant()).Distinct().Count());
    [Fact] public void EveryThemeHasSixteenValidColors()
    {
        foreach (var t in Themes.All)
        {
            Assert.Equal(16, t.Ansi.Length);
            Assert.All(t.Ansi.Append(t.Background).Append(t.Foreground).Append(t.Cursor), c => Assert.Matches("^#[0-9A-Fa-f]{6}$", c));
            Assert.Equal(16, t.AnsiColors.Length);
        }
    }
    [Fact] public void ForegroundContrastsWithBackground()
    {
        foreach (var t in Themes.All)
        {
            double L(string hex) { var c = Avalonia.Media.Color.Parse(hex); return 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B; }
            Assert.True(Math.Abs(L(t.Foreground) - L(t.Background)) > 90, t.Name);
        }
    }
    [Fact] public void FindIsCaseInsensitive() => Assert.NotNull(Themes.Find("rosé pine"));
}

public class RenderEffectsTests
{
    private static MyConsole.Profiles.Profile P(string? theme = null, string? effect = null, double? strength = null) =>
        new("t", "sh", [], Theme: theme, Effect: effect, EffectStrength: strength);

    private static IReadOnlyList<MyConsole.Rendering.IRenderEffect> Fx(MyConsole.Profiles.Profile p) => MyConsole.Rendering.RenderEffects.For(p);

    [Fact] public void NoEffectByDefault() => Assert.Empty(Fx(P()));
    [Fact] public void ThemeSuggestsItsEffect() => Assert.IsType<MyConsole.Rendering.NeonEffect>(Fx(P("Neon Nights"))[0]);
    [Fact] public void ProfileCanTurnThemeEffectOff() => Assert.Empty(Fx(P("Neon Nights", "none")));
    [Fact] public void ProfileEffectWorksOnAnyTheme() => Assert.IsType<MyConsole.Rendering.GlowEffect>(Fx(P("Dracula", "glow"))[0]);
    [Fact] public void ProfileCanReplaceThemeEffect() => Assert.IsType<MyConsole.Rendering.GlowEffect>(Fx(P("Neon Nights", "glow"))[0]);
    [Fact] public void ZeroStrengthMeansNoEffect() => Assert.Empty(Fx(P("Neon Nights", null, 0)));
    [Fact] public void UnknownEffectIsIgnored() => Assert.Empty(Fx(P(null, "does-not-exist")));
    [Fact] public void RainIsAnimatedEffect() => Assert.IsAssignableFrom<MyConsole.Rendering.IAnimatedEffect>(Fx(P(null, "rain"))[0]);
    [Fact] public void GrassIsAnimatedEffect() => Assert.IsAssignableFrom<MyConsole.Rendering.IAnimatedEffect>(Fx(P(null, "grass"))[0]);
    [Fact] public void OnlyFlickerAnimates()
    {
        static bool Animates(MyConsole.Rendering.IRenderEffect e) =>
            e is MyConsole.Rendering.IAnimatedEffect a && a.FrameInterval > TimeSpan.Zero && a.FrameInterval < TimeSpan.FromHours(1);
        Assert.False(Animates(Fx(P(null, "neon"))[0]));
        Assert.True(Animates(Fx(P(null, "neon-flicker"))[0]));
    }
}
