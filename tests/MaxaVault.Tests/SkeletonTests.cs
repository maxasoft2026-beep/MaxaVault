using System.Xml.Linq;
using MaxaVault.Core;

namespace MaxaVault.Tests;

public class SkeletonTests
{
    [Fact]
    public void Version_IsSet()
    {
        Assert.True(AppInfo.Version >= new Version(0, 1, 0));
        Assert.Equal("MaxaVault", AppInfo.Name);
        Assert.Equal("by MaxaSoft", AppInfo.Signature);
    }

    [Fact]
    public void EngineNotice_DoesNotUseVeraCryptAsOwnName()
    {
        // Лицензът на VeraCrypt: името на програмата не може да съдържа „VeraCrypt“.
        Assert.DoesNotContain("veracrypt", AppInfo.Name, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Apache License 2.0", AppInfo.EngineNotice);
    }

    [Fact]
    public void Resources_BgAndEn_HaveSameKeys_AndNoEmptyValues()
    {
        var dir = Path.Combine(FindRepoRoot(), "src", "MaxaVault.App", "Resources");
        var en = ReadResx(Path.Combine(dir, "Strings.resx"));
        var bg = ReadResx(Path.Combine(dir, "Strings.bg.resx"));

        Assert.NotEmpty(en);
        Assert.Equal(en.Keys.OrderBy(k => k), bg.Keys.OrderBy(k => k));
        Assert.All(en, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"EN празно: {kv.Key}"));
        Assert.All(bg, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"BG празно: {kv.Key}"));
    }

    private static Dictionary<string, string> ReadResx(string path) =>
        XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string?)e.Element("value") ?? "");

    internal static string FindRepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "MaxaVault.sln")))
            d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Не е намерен MaxaVault.sln");
    }
}
