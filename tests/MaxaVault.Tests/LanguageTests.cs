using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MaxaVault.Tests;

/// <summary>
/// Езиците на интерфейса (v1.1): всеки Strings.*.resx има точно ключовете на английския (Strings.resx),
/// без празни текстове и със същите {0}, {1}… (иначе string.Format пада или показва грешни числа).
/// Чете файловете направо от src (тестовият проект не зависи от WPF програмата).
/// </summary>
public class LanguageTests
{
    private static readonly string[] Codes = ["bg", "de", "fr", "es", "it", "pt", "pt-BR", "nl", "pl", "cs", "hu", "ro",
        "ru", "el", "tr", "sv", "ja", "ko", "zh-CN", "id"];

    private static string ResDir
    {
        get
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "MaxaVault.sln"))) d = d.Parent;
            Assert.NotNull(d);
            return Path.Combine(d!.FullName, "src", "MaxaVault.App", "Resources");
        }
    }

    private static Dictionary<string, string> Load(string file) =>
        XDocument.Load(Path.Combine(ResDir, file)).Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string?)e.Element("value") ?? "");

    private static string Placeholders(string s) =>
        string.Join(",", Regex.Matches(s, @"\{\d+\}").Select(m => m.Value).Distinct().Order());

    [Fact]
    public void AllLanguages_HaveAllKeys_AndSamePlaceholders()
    {
        var en = Load("Strings.resx");
        Assert.True(en.Count > 200);
        foreach (var code in Codes)
        {
            var tr = Load($"Strings.{code}.resx");
            Assert.Empty(en.Keys.Except(tr.Keys).Select(k => $"{code}: липсва {k}"));
            Assert.Empty(tr.Keys.Except(en.Keys).Select(k => $"{code}: излишен {k}"));
            foreach (var (k, v) in en)
            {
                Assert.False(string.IsNullOrWhiteSpace(tr[k]) && !string.IsNullOrWhiteSpace(v), $"{code}: празен {k}");
                Assert.True(Placeholders(v) == Placeholders(tr[k]), $"{code}: {k} – {{N}} не съвпадат");
            }
        }
    }

    [Fact]
    public void EveryHelpMark_HasItsOwnText()
    {
        // Б2: всяко (?) – собствено обяснение (не едно и също за различни опции).
        foreach (var file in new[] { "Strings.resx", "Strings.bg.resx" })
        {
            var dup = Load(file).Where(p => p.Key.StartsWith("Help_")).GroupBy(p => p.Value).Where(g => g.Count() > 1)
                .Select(g => string.Join("+", g.Select(p => p.Key)));
            Assert.Empty(dup);
        }
    }
}

public class LanguageDetectionTests
{
    [Theory]
    [InlineData("bg-BG", "bg")]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("pt-PT", "pt")]
    [InlineData("de-AT", "de")]
    [InlineData("zh-CN", "zh-CN")]
    [InlineData("zh-SG", "zh-CN")]
    [InlineData("zh-TW", "en")]
    [InlineData("zh-HK", "en")]
    [InlineData("uk-UA", "en")]
    [InlineData("ar-SA", "en")]
    public void WindowsLanguage(string windows, string expected) =>
        Assert.Equal(expected, MaxaVault.App.Localization.Loc.FromWindows(new System.Globalization.CultureInfo(windows)));

    [Theory]
    [InlineData("pt-br", "pt-BR")]
    [InlineData("ZH-cn", "zh-CN")]
    [InlineData("EN", "en")]
    [InlineData("uk", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void InstallerCode(string? code, string? expected) =>
        Assert.Equal(expected, MaxaVault.App.Localization.Loc.Canonical(code));

    [Fact]
    public void Exactly21Languages() => Assert.Equal(21, MaxaVault.App.Localization.Loc.Languages.Length);
}
