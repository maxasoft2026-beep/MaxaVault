using System.Diagnostics;
using MaxaVault.Cleanup;
using MaxaVault.Core.Driver;
using MaxaVault.Core.Volume;
using MaxaVault.Office;
using Xunit.Abstractions;

namespace MaxaVault.Tests;

/// <summary>Паника – само с пробни папки, пробно „кошче“ и пробни контейнери (истинското кошче не се пипа).</summary>
public class PanicTests(VeraCryptFixture fx, ITestOutputHelper log) : IClassFixture<VeraCryptFixture>
{
    private string NewDir(string name)
    {
        var d = Path.Combine(fx.Dir, name + "_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void OfficeTemp_OnlyCopiesOfContainerFiles()
    {
        var excel = NewDir("Excel");
        var word = NewDir("Word");
        Directory.CreateDirectory(Path.Combine(excel, "falshiv-otchet((Autorecovered-13377))"));
        File.WriteAllText(Path.Combine(excel, "falshiv-otchet((Autorecovered-13377))", "x.xlsb"), "копие");
        Directory.CreateDirectory(Path.Combine(excel, "XLSTART"));
        File.WriteAllText(Path.Combine(word, "AutoRecovery save of falshiv-pismo.asd"), "копие");
        File.WriteAllText(Path.Combine(word, "AutoRecovery save of moe-drugo.asd"), "чуждо");

        var names = new[] { "falshiv-otchet.xlsx", "falshiv-pismo.docx" };
        Assert.Equal(2, OfficeTempCleaner.Find(names, [excel, word]).Count);
        Assert.Equal(2, OfficeTempCleaner.Clean(names, secure: true, [excel, word]));
        Assert.True(Directory.Exists(Path.Combine(excel, "XLSTART")));
        Assert.True(File.Exists(Path.Combine(word, "AutoRecovery save of moe-drugo.asd")));
        Assert.False(File.Exists(Path.Combine(word, "AutoRecovery save of falshiv-pismo.asd")));
    }

    [Fact]
    public void RecycleBinWipe_FakeBin_OverwritesContentOnly()
    {
        var bin = NewDir("FakeRecycleBin");
        File.WriteAllText(Path.Combine(bin, "$RABC123.txt"), "изтрит фалшив файл");
        File.WriteAllText(Path.Combine(bin, "$IABC123.txt"), "описание");
        Directory.CreateDirectory(Path.Combine(bin, "$RDEF456"));
        File.WriteAllText(Path.Combine(bin, "$RDEF456", "a.txt"), "в папка");

        File.WriteAllText(Path.Combine(bin, "desktop.ini"), "[.ShellClassInfo]");
        Assert.Equal(2, RecycleBin.Wipe([bin]));
        Assert.False(File.Exists(Path.Combine(bin, "$RABC123.txt")));
        Assert.False(Directory.Exists(Path.Combine(bin, "$RDEF456")));
        // Описанието (име, път, дата) също се маха – иначе остава следа (открито при теста на живо).
        Assert.False(File.Exists(Path.Combine(bin, "$IABC123.txt")));
        Assert.True(File.Exists(Path.Combine(bin, "desktop.ini")));
    }

    [Fact]
    public void FileUsers_FindsAndKillsOnlyTheHolder()
    {
        if (!VeraCryptCli.IsInstalled) return;
        var path = Path.Combine(fx.Dir, "users.hc");
        File.Copy(fx.Tpl5, path);
        using (var c = Credentials.From(VeraCryptFixture.Pw, VeraCryptFixture.Pim))
            Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, c, new MountOptions { NotifyExplorer = false }).Ok);
        Process? holder = null;
        try
        {
            var f = $"{fx.Letter}:\\drzhan.txt";
            File.WriteAllText(f, "фалшив");
            // Отделен процес държи файла отворен (като програма с файл от контейнера).
            holder = Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -Command \"$h=[IO.File]::Open('{f}','Open','Read','Read'); Start-Sleep 120\"")
                { UseShellExecute = false, CreateNoWindow = true })!;
            List<FileUser> users = [];
            for (int i = 0; i < 20 && !users.Any(u => u.Pid == holder.Id); i++)
            {
                Thread.Sleep(500);
                users = FileUsers.Find([fx.Letter]);
            }
            log.WriteLine("Държат файлове: " + string.Join(", ", users.Select(u => $"{u.AppName}({u.Pid})")));
            Assert.Contains(users, u => u.Pid == holder.Id);

            var onlyHolder = users.Where(u => u.Pid == holder.Id).ToList();
            Assert.Equal(1, FileUsers.KillAll(onlyHolder));
            Assert.True(holder.WaitForExit(3000));
            Assert.Equal(0, VeraCryptDriver.Dismount(fx.Letter, force: false, notifyExplorer: false));
        }
        finally
        {
            try { if (holder is { HasExited: false }) holder.Kill(); } catch { }
            if (VeraCryptDriver.GetMounted().Any(m => m.Letter == fx.Letter)) VeraCryptDriver.Dismount(fx.Letter, true, false);
        }
    }

    [Trait("Category", "Office")]
    [Fact]
    public void PanicSave_SavesAndClosesContainerWorkbook_KeepsOthers()
    {
        if (!VeraCryptCli.IsInstalled) return;
        if (Process.GetProcessesByName("EXCEL").Length > 0) { log.WriteLine("ПРОПУСНАТ: Excel е отворен."); return; }
        var path = Path.Combine(fx.Dir, "panic.hc");
        File.Copy(fx.Tpl5, path);
        using (var c = Credentials.From(VeraCryptFixture.Pw, VeraCryptFixture.Pim))
            Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, c, new MountOptions { NotifyExplorer = false }).Ok);
        dynamic? excel = null;
        int excelPid = 0;
        try
        {
            excel = Activator.CreateInstance(Type.GetTypeFromProgID("Excel.Application", true)!)!;
            excel.DisplayAlerts = false;
            GetWindowThreadProcessId(new IntPtr((long)excel.Hwnd), out excelPid);
            dynamic wb = excel.Workbooks.Add();
            var xlsx = $"{fx.Letter}:\\panika.xlsx";
            wb.SaveAs(xlsx, 51);
            wb.Worksheets[1].Cells[1, 1].Value = "записано при паника";
            dynamic other = excel.Workbooks.Add(); // чужд, нов файл – не е от контейнера
            other.Worksheets[1].Cells[1, 1].Value = "друго";

            var sw = Stopwatch.StartNew();
            var r = OfficeAutomation.PanicSave(new HashSet<char> { fx.Letter }, TimeSpan.FromSeconds(5));
            log.WriteLine($"Паника: записани {r.Saved}, затворени {r.Closed}, {sw.ElapsedMilliseconds} ms");
            Assert.Equal(1, r.Saved);
            Assert.Equal(1, r.Closed);
            Assert.Contains("panika.xlsx", r.Names);
            Assert.Equal(1, (int)excel.Workbooks.Count); // чуждият остава отворен

            dynamic check = excel.Workbooks.Open(xlsx);
            Assert.Equal("записано при паника", (string)check.Worksheets[1].Cells[1, 1].Value);
            check.Close(false);
        }
        finally
        {
            try { if (excel != null) { foreach (dynamic w in excel.Workbooks) w.Close(false); excel.Quit(); } } catch { }
            excel = null;
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            if (excelPid != 0) try { using var p = Process.GetProcessById(excelPid); if (!p.WaitForExit(5000)) p.Kill(); } catch (ArgumentException) { }
            VeraCryptDriver.Dismount(fx.Letter, true, notifyExplorer: false);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);
}
