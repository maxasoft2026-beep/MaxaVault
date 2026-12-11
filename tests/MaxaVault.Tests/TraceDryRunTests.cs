using MaxaVault.Cleanup;
using MaxaVault.Core.Driver;
using Xunit.Abstractions;

namespace MaxaVault.Tests;

/// <summary>
/// САМО ТЪРСЕНЕ на истинския компютър (Plan) – нищо не се трие. Пуска се ръчно:
/// dotnet test --filter Category=DryRun (с админ права, за да види Prefetch и HKLM).
/// </summary>
[Trait("Category", "DryRun")]
public class TraceDryRunTests(ITestOutputHelper log)
{
    [Fact]
    public void ListTracesOnThisComputer_ReadOnly()
    {
        var busyOther = VeraCryptDriver.UsedLetters();
        var mounted = VeraCryptDriver.GetMounted().Select(m => m.Letter).ToHashSet();
        busyOther.ExceptWith(mounted);
        var letters = MountPointsSource.LettersEverUsed().Where(l => !busyOther.Contains(l) && l > 'C').ToHashSet();
        letters.UnionWith(mounted);
        log.WriteLine("Букви на VeraCrypt (без заетите от други дискове): " + string.Join(",", letters.OrderBy(c => c)));
        log.WriteLine("Изключени като заети от други дискове/мрежа: " +
            string.Join(",", MountPointsSource.LettersEverUsed().Where(busyOther.Contains).OrderBy(c => c)));

        var ctx = new TraceContext { Letters = letters, MountedNow = mounted };
        var items = TraceCleaner.ForWindows().Plan(ctx); // само търсене
        foreach (var i in items)
            log.WriteLine($"{(i.ReportOnly ? "[само за сведение] " : "")}{i.Category} | {i.Detail} | {i.Location}");
        log.WriteLine($"ОБЩО: {items.Count}");
    }

    /// <summary>Само четене: как Prefetch записва пътищата към файлове от тестовите контейнери.</summary>
    [Fact]
    public void ShowHowPrefetchNamesContainerFiles_ReadOnly()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Prefetch");
        string[] files;
        try { files = Directory.GetFiles(dir, "*.pf"); }
        catch (UnauthorizedAccessException) { log.WriteLine("Без админ права – Prefetch не се чете."); return; }
        var needles = new[] { "FALSHIV", "OTVOREN", "PREDI.TXT", "VERACRYPT" };
        int shown = 0;
        foreach (var f in files)
        {
            byte[] d;
            try { d = Prefetch.ReadDecompressed(f); } catch { continue; }
            var text = System.Text.Encoding.Unicode.GetString(d);
            foreach (var n in needles)
            {
                int i = text.IndexOf(n, StringComparison.OrdinalIgnoreCase);
                if (i < 0) continue;
                int s = text.LastIndexOf('\0', i) + 1;
                int e = text.IndexOf('\0', i);
                log.WriteLine($"{Path.GetFileName(f)}: {text[s..(e < 0 ? Math.Min(text.Length, i + 100) : e)]}");
                if (++shown > 30) return;
                break;
            }
        }
        log.WriteLine($"Прегледани .pf: {files.Length}, намерени: {shown}");
    }
}
