using System.Diagnostics;
using MaxaVault.Core.Driver;
using MaxaVault.Core.Volume;
using MaxaVault.Office;
using Xunit.Abstractions;

namespace MaxaVault.Tests;

/// <summary>
/// Истински Excel и Word с ФАЛШИВИ файлове в пробен контейнер. Пуска се само ако Excel и Word
/// са затворени (за да не се пипат истинските файлове). Интервалът на AutoRecover на Word се връща.
/// </summary>
[Trait("Category", "Office")]
public class OfficeTests(VeraCryptFixture fx, ITestOutputHelper log) : IClassFixture<VeraCryptFixture>
{
    private static bool OfficeBusy =>
        Process.GetProcessesByName("EXCEL").Length > 0 || Process.GetProcessesByName("WINWORD").Length > 0;

    [Fact]
    public void VersionStore_KeepsLast3_InsideContainerFolder()
    {
        var dir = Path.Combine(fx.Dir, "vs");
        Directory.CreateDirectory(dir);
        var f = Path.Combine(dir, "otchet.txt");
        for (int i = 0; i < 5; i++)
        {
            File.WriteAllText(f, "версия " + i);
            VersionStore.Snapshot(f, new DateTime(2026, 11, 28, 12, 0, i));
        }
        var list = VersionStore.List(f);
        Assert.Equal(3, list.Count);
        Assert.Equal("версия 4", File.ReadAllText(list[0]));
        Assert.Equal("версия 2", File.ReadAllText(list[2]));
    }

    [Fact]
    public void Excel_And_Word_Autosave_Versions_AutoRecover()
    {
        if (!VeraCryptCli.IsInstalled) return;
        if (OfficeBusy) { log.WriteLine("ПРОПУСНАТ: Excel или Word е отворен."); return; }

        var path = Path.Combine(fx.Dir, "office.hc");
        File.Copy(fx.Tpl5, path);
        using (var c = Credentials.From(VeraCryptFixture.Pw, VeraCryptFixture.Pim))
            Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, c, new MountOptions { NotifyExplorer = false }).Ok);
        var letters = new HashSet<char> { fx.Letter };
        var state = Path.Combine(fx.Dir, "office_state.json");
        dynamic? excel = null, word = null;
        int? wordIntervalOriginal = null;
        try
        {
            // ---- Excel ----
            excel = Activator.CreateInstance(Type.GetTypeFromProgID("Excel.Application", true)!)!;
            excel.DisplayAlerts = false;
            dynamic wb = excel.Workbooks.Add();
            wb.Worksheets[1].Cells[1, 1].Value = "фалшиви данни 1";
            var xlsx = $"{fx.Letter}:\\falshiv-otchet.xlsx";
            wb.SaveAs(xlsx, 51);
            wb.Worksheets[1].Cells[1, 1].Value = "фалшиви данни 2";

            var docs = OfficeAutomation.FindContainerDocuments(letters);
            log.WriteLine("Намерени: " + string.Join(", ", docs.Select(d => $"{d.App}:{d.Path}")));
            Assert.Contains(docs, d => d.App == OfficeApp.Excel && d.Path.Equals(xlsx, StringComparison.OrdinalIgnoreCase));

            var r1 = OfficeAutomation.AutosaveRound(letters);
            Assert.Contains(r1, x => x.Outcome == SaveOutcome.Saved);
            Assert.True((bool)wb.Saved);
            Assert.Single(VersionStore.List(xlsx));
            Assert.Contains(OfficeAutomation.AutosaveRound(letters), x => x.Outcome == SaveOutcome.NothingToSave);

            // Нов, никога незаписан файл – не се автозаписва.
            dynamic wbNew = excel.Workbooks.Add();
            wbNew.Worksheets[1].Cells[1, 1].Value = "нов";
            Assert.DoesNotContain(OfficeAutomation.FindContainerDocuments(letters), d => d.Path.Contains("Book", StringComparison.OrdinalIgnoreCase));

            OfficeAutomation.EnforceAutoRecover(letters, state);
            Assert.False((bool)wb.EnableAutoRecover);

            // ---- Word ----
            word = Activator.CreateInstance(Type.GetTypeFromProgID("Word.Application", true)!)!;
            wordIntervalOriginal = (int)word.Options.SaveInterval;
            dynamic doc = word.Documents.Add();
            doc.Content.Text = "фалшив документ 1";
            var docx = $"{fx.Letter}:\\falshiv-pismo.docx";
            doc.SaveAs2(docx, 16);
            doc.Content.Text = "фалшив документ 2";

            Assert.Contains(OfficeAutomation.AutosaveRound(letters), x => x.Path.Equals(docx, StringComparison.OrdinalIgnoreCase) && x.Outcome == SaveOutcome.Saved);
            Assert.Single(VersionStore.List(docx));

            OfficeAutomation.EnforceAutoRecover(letters, state);
            log.WriteLine($"Word AutoRecover: преди {wordIntervalOriginal}, сега {(int)word.Options.SaveInterval}");
            if (wordIntervalOriginal > 0) Assert.Equal(0, (int)word.Options.SaveInterval);

            doc.Close(0);
            OfficeAutomation.EnforceAutoRecover(letters, state); // няма файлове от контейнера → връща
            Assert.Equal(wordIntervalOriginal!.Value, (int)word!.Options.SaveInterval);
        }
        finally
        {
            int orig = wordIntervalOriginal ?? -1;
            try { if (orig >= 0 && word != null) word!.Options.SaveInterval = orig; } catch { }
            int? excelPid = ExcelPid(excel);
            try { word?.Quit(0); } catch { }
            try { if (excel != null) { foreach (dynamic w in excel.Workbooks) w.Close(false); excel.Quit(); } } catch { }
            excel = null; word = null;
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            // Невидимият Excel на теста понякога остава заради COM връзките – спира се само той.
            if (excelPid is int pid)
                try { using var p = Process.GetProcessById(pid); if (!p.WaitForExit(5000)) p.Kill(); } catch (ArgumentException) { }
            VeraCryptDriver.Dismount(fx.Letter, true, notifyExplorer: false);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);

    private static int? ExcelPid(dynamic? excel)
    {
        try { GetWindowThreadProcessId(new IntPtr((long)excel!.Hwnd), out int pid); return pid; }
        catch { return null; }
    }
}
