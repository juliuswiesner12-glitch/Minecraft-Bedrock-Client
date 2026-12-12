using System.Text.RegularExpressions;
using BedrockClient.Core.Localization;
using BedrockClient.Core.Theming;

namespace BedrockClient.Core.Tests.Localization;

public sealed partial class LocTests
{
    [Fact]
    public void DefaultLanguage_IsEnglish()
    {
        Assert.Equal(AppLanguage.English, new Core.Settings.AppSettings().Language);
    }

    [Theory]
    [InlineData(AppLanguage.English)]
    [InlineData(AppLanguage.German)]
    public void EveryLanguage_HasTheSameKeysAsEnglish(AppLanguage language)
    {
        var english = Loc.KeysOf(AppLanguage.English).ToHashSet();
        var other = Loc.KeysOf(language).ToHashSet();

        Assert.NotEmpty(english);
        Assert.Empty(english.Except(other)); // fehlt in der Sprache
        Assert.Empty(other.Except(english)); // gibt es nur in der Sprache (Tippfehler?)
    }

    [Fact]
    public void Get_ReturnsTextInRequestedLanguage()
    {
        Assert.Equal("Settings", Loc.Get("Settings.Title", AppLanguage.English));
        Assert.Equal("Einstellungen", Loc.Get("Settings.Title", AppLanguage.German));
    }

    [Fact]
    public void Get_UnknownKey_ReturnsKeyInsteadOfCrashing()
    {
        Assert.Equal("Does.Not.Exist", Loc.Get("Does.Not.Exist", AppLanguage.German));
    }

    [Fact]
    public void Placeholders_MatchBetweenLanguages()
    {
        foreach (var key in Loc.KeysOf(AppLanguage.English))
        {
            var expected = Placeholder().Matches(Loc.Get(key, AppLanguage.English)).Select(m => m.Value).Order();
            var actual = Placeholder().Matches(Loc.Get(key, AppLanguage.German)).Select(m => m.Value).Order();
            Assert.True(expected.SequenceEqual(actual), $"Platzhalter in '{key}' passen nicht zusammen.");
        }
    }

    [Fact]
    public void EnumBasedKeys_ExistForAllValues()
    {
        // Diese Schlüssel werden im Code zusammengesetzt ($"Theme.{theme}.Name"), deshalb hier einzeln prüfen.
        var keys = Loc.KeysOf(AppLanguage.English);
        foreach (var theme in Enum.GetValues<ThemeKind>())
        {
            Assert.Contains($"Theme.{theme}.Name", keys);
            Assert.Contains($"Theme.{theme}.Description", keys);
        }

        foreach (var language in Enum.GetValues<AppLanguage>())
        {
            Assert.Contains($"Language.{language}", keys);
        }
    }

    [Fact]
    public void AllKeysUsedInSourceCode_Exist()
    {
        // Findet Loc.Get("…"), Loc.Format("…") und {loc:Tr …} in allen .cs- und .xaml-Dateien unter src/.
        var srcFolder = FindRepositoryFolder("src");
        var keys = Loc.KeysOf(AppLanguage.English);
        var missing = new List<string>();

        foreach (var file in Directory.EnumerateFiles(srcFolder, "*.*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            foreach (Match match in UsedKey().Matches(text))
            {
                var key = match.Groups["key"].Success ? match.Groups["key"].Value : match.Groups["xkey"].Value;
                if (!keys.Contains(key))
                {
                    missing.Add($"{Path.GetFileName(file)}: {key}");
                }
            }
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void SetLanguage_SwitchesTextsAndRaisesEvent()
    {
        var raised = 0;
        void OnChanged(object? sender, EventArgs e) => raised++;

        Loc.LanguageChanged += OnChanged;
        try
        {
            Loc.SetLanguage(AppLanguage.German);
            Assert.Equal("Einstellungen", Loc.Get("Settings.Title"));
            Assert.Equal("Einstellungen", Loc.Strings["Settings.Title"]);
            Assert.Equal("Dunkel", ThemeKind.Dark.GetDisplayName());

            Loc.SetLanguage(AppLanguage.German); // gleiche Sprache: kein zweites Ereignis
            Assert.Equal(1, raised);
        }
        finally
        {
            Loc.LanguageChanged -= OnChanged;
            Loc.SetLanguage(AppLanguage.English);
        }

        Assert.Equal("Settings", Loc.Get("Settings.Title"));

    }

    private static string FindRepositoryFolder(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BedrockClient.sln")))
            {
                return Path.Combine(dir.FullName, name);
            }
        }

        throw new DirectoryNotFoundException("Repository-Ordner (mit BedrockClient.sln) nicht gefunden.");
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"Loc\.(?:Get|Format)\(""(?<key>[A-Za-z0-9.]+)""|\{loc:Tr (?<xkey>[A-Za-z0-9.]+)\}")]
    private static partial Regex UsedKey();
}
