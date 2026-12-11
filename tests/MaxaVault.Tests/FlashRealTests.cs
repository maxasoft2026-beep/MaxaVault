using System.Diagnostics;
using System.Security.Principal;
using MaxaVault.Core.Disk;
using MaxaVault.Core.Driver;
using MaxaVault.Core.Volume;
using Xunit.Abstractions;

namespace MaxaVault.Tests;

/// <summary>
/// Б6 върху ИСТИНСКА флашка (30.11.2026, с „давай“ от Оги). ТРИЕ ЦЯЛАТА ФЛАШКА.
/// Пуска се само през tools\test-real-flash.ps1 с админ права. Флашката се посочва точно в
/// MAXAVAULT_REAL_FLASH = "номер|модел|размер в байтове" – при каквото и да е несъответствие тестът спира,
/// преди да пипне диска. Без променливата или без админ права – прескача се.
/// 1) Цялата флашка, без дял, с пълнене със случайни данни (както е по подразбиране в програмата).
/// 2) С малък некриптиран дял (преносимата версия от publish\MaxaVault), скрит контейнер 40 % и ключове
///    за възстановяване. Флашката остава в това състояние – за проба с програмата.
/// </summary>
[Trait("Category", "Admin")]
public class FlashRealTests(ITestOutputHelper log)
{
    // Паролите на пробната флашка НЕ са в кода: подават се през MAXAVAULT_REAL_FLASH_OUTER_PW и
    // MAXAVAULT_REAL_FLASH_HIDDEN_PW (tools\test-real-flash.ps1 ги пита). Без тях тестът се прескача.
    public static string OuterPw => Environment.GetEnvironmentVariable("MAXAVAULT_REAL_FLASH_OUTER_PW") ?? "";
    public static string HiddenPw => Environment.GetEnvironmentVariable("MAXAVAULT_REAL_FLASH_HIDDEN_PW") ?? "";

    private static bool IsAdmin => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    /// <summary>Всеки ред – и в изхода на теста, и веднага във файл (xUnit показва изхода чак накрая).</summary>
    private void L(string s)
    {
        log.WriteLine(s);
        var f = Environment.GetEnvironmentVariable("MAXAVAULT_REAL_FLASH_PROGRESS");
        if (!string.IsNullOrEmpty(f)) try { File.AppendAllText(f, $"{DateTime.Now:HH:mm:ss} {s}{Environment.NewLine}"); } catch { }
    }

    private static string Phase => Environment.GetEnvironmentVariable("MAXAVAULT_REAL_FLASH_PHASE") ?? "all";
    private static bool Fill => Environment.GetEnvironmentVariable("MAXAVAULT_REAL_FLASH_FILL") == "1";
    private static string PortableDir =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\..\publish\MaxaVault"));

    /// <summary>Като преносимия MaxaVault: ако няма драйвер – временно зареждане от publish\MaxaVault\driver.</summary>
    private void WithDriver(Action body)
    {
        var r = DriverService.LoadTemporary(PortableDir);
        L($"Драйвер: {r} (временно: {DriverService.LoadedTemporarily})");
        Assert.True(VeraCryptDriver.IsAvailable, "Драйверът на VeraCrypt не е зареден: " + r);
        try { body(); }
        finally
        {
            if (DriverService.LoadedTemporarily) L($"Махане на временния драйвер: {DriverService.UnloadTemporary()}");
        }
    }

    /// <summary>Бърза проверка: флашката вече е криптирана цялата (Partition0) – само отваряне, без ново криптиране.</summary>
    [Fact]
    public void RealFlash_CheckExisting()
    {
        if (Phase != "check") return;
        var d = Target();
        if (d == null) return;
        WithDriver(() => Check(d));
    }

    private void Check(DiskInfo d)
    {
        string dev = DiskInfo.DevicePath(d.Number, 0);
        var letter = VeraCryptDriver.FreeLetters().First();
        L($"Проверка: {dev}, буква {letter}:");
        using var c = Credentials.From(OuterPw, VolumeDefaults.Pim);
        var m = VeraCryptDriver.MountFile(dev, letter, c);
        L($"Отваряне: {m}");
        if (!m.Ok) return;
        try
        {
            var di = new DriveInfo($"{letter}:\\");
            L($"Готов: {di.IsReady}, {(di.IsReady ? di.DriveFormat + ", " + di.TotalSize.ToString("N0") + " байта" : "-")}");
            if (di.IsReady) L("Файлове: " + string.Join(", ", Directory.GetFileSystemEntries($"{letter}:\\").Select(Path.GetFileName)));
        }
        catch (Exception ex) { L("Грешка при четене: " + ex.Message); }
        finally { VeraCryptDriver.Dismount(letter, true); L("Затворено."); }
    }

    private DiskInfo? Target()
    {
        var spec = Environment.GetEnvironmentVariable("MAXAVAULT_REAL_FLASH");
        if (string.IsNullOrWhiteSpace(spec) || !IsAdmin) { L("ПРЕСКОЧЕН: няма MAXAVAULT_REAL_FLASH или админ права"); return null; }
        if (string.IsNullOrEmpty(OuterPw) || string.IsNullOrEmpty(HiddenPw)) { L("ПРЕСКОЧЕН: няма паролите на пробната флашка (MAXAVAULT_REAL_FLASH_OUTER_PW / _HIDDEN_PW)"); return null; }
        var p = spec.Split('|');
        int n = int.Parse(p[0]); long size = long.Parse(p[2]);
        var d = Disks.Get(n);
        Assert.NotNull(d);
        L($"Диск {d!.Number}: {d.Model}, {d.Size:N0} байта, USB/сменяем: {d.IsRemovable}, системен: {d.IsSystem}");
        Assert.Contains(p[1], d.Model);
        Assert.Equal(size, d.Size);
        Assert.True(d.IsRemovable);
        Assert.False(d.IsSystem);
        Assert.Null(FlashEncryptor.Refuse(d));
        return d;
    }

    [Fact]
    public void RealFlash_WholeThenPortableHidden()
    {
        if (Phase != "all") return;
        try
        {
            var d = Target();
            if (d == null) return;
            WithDriver(() => RunAll(d));
        }
        catch (Exception ex) { L("ГРЕШКА: " + ex); throw; }
    }

    private void RunAll(DiskInfo d)
    {
        int n = d.Number;
        bool oFree = !VeraCryptDriver.UsedLetters().Contains('O');

        // ---- 1) Цялата флашка, без дял, със случайни данни ----
        using var c = Credentials.From(OuterPw, VolumeDefaults.Pim);
        var sw = Stopwatch.StartNew();
        L($"1) Цяла флашка, пълнене със случайни данни: {(Fill ? "да" : "не (бързо)")}");
        var r = FlashEncryptor.Create(n, null, c, fillRandom: Fill,
            stage: s => L($"  {sw.Elapsed:mm\\:ss} – {s}"));
        L($"1) Цяла флашка: {sw.Elapsed:mm\\:ss}, {r.DevicePath}");
        Assert.EndsWith(@"\Partition0", r.DevicePath);

        var letter = VeraCryptDriver.FreeLetters().First();
        L($"   Буква: {letter}:");
        if (oFree) Assert.Equal('O', letter);
        var t = Stopwatch.StartNew();
        var m = VeraCryptDriver.MountFile(r.DevicePath, letter, c);
        L($"   Отваряне: {t.ElapsedMilliseconds} ms – {m}");
        Assert.True(m.Ok, m.ToString());
        try
        {
            var di = new DriveInfo($"{letter}:\\");
            L($"   {di.DriveFormat}, {di.TotalSize:N0} байта");
            Assert.Equal("exFAT", di.DriveFormat);
            var big = new byte[50 << 20]; Random.Shared.NextBytes(big);
            t.Restart(); File.WriteAllBytes($@"{letter}:\proba-50MB.bin", big);
            L($"   Запис 50 МБ: {t.ElapsedMilliseconds} ms");
            File.WriteAllText($@"{letter}:\proba.txt", "пробен файл на истинската флашка");
        }
        finally { VeraCryptDriver.Dismount(letter, true); }

        using (var bad = Credentials.From("Greshna-Parola-12345", VolumeDefaults.Pim))
            Assert.Equal(MountStatus.WrongPassword, VeraCryptDriver.MountFile(r.DevicePath, letter, bad).Status);
        m = VeraCryptDriver.MountFile(r.DevicePath, letter, c);
        Assert.True(m.Ok, m.ToString());
        try
        {
            Assert.Equal("пробен файл на истинската флашка", File.ReadAllText($@"{letter}:\proba.txt"));
            Assert.Equal(50L << 20, new FileInfo($@"{letter}:\proba-50MB.bin").Length);
        }
        finally { VeraCryptDriver.Dismount(letter, true); }
        L("1) ОК: запис, четене, грешна парола");

        // ---- 2) Малък дял с преносимата версия + скрит 40 % + ключове за възстановяване ----
        string port = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\..\..\..\publish\MaxaVault"));
        Assert.True(File.Exists(Path.Combine(port, "MaxaVault.exe")), "Няма " + port);
        using var hidden = Credentials.From(HiddenPw, VolumeDefaults.Pim);
        string k1 = RecoveryKey.Generate(), k2 = RecoveryKey.Generate();
        using var rec = RecoveryKey.ToCredentials(k1);
        using var hrec = RecoveryKey.ToCredentials(k2);
        sw.Restart();
        r = FlashEncryptor.Create(n, port, c, fillRandom: false,
            stage: s => L($"  {sw.Elapsed:mm\\:ss} – {s}"), extras: new FlashExtras(hidden, 40, rec, hrec));
        L($"2) С дял + скрит: {sw.Elapsed:mm\\:ss}, {r.DevicePath}, преносим на {r.PortableLetter}:");
        Assert.NotNull(r.PortableLetter);
        Assert.True(File.Exists($@"{r.PortableLetter}:\MaxaVault\MaxaVault.exe"));
        Assert.True(File.Exists($@"{r.PortableLetter}:\MaxaVault\portable.txt"));
        var pv = FlashEncryptor.PortableVersion(r.PortableLetter!.Value);
        L($"   Преносима версия на флашката: {pv}");
        Assert.NotNull(pv);

        letter = VeraCryptDriver.FreeLetters().First();
        L($"   Буква: {letter}:");
        m = VeraCryptDriver.MountFile(r.DevicePath, letter, c, new MountOptions { ProtectHidden = hidden });
        Assert.True(m.Ok, m.ToString());
        try { File.WriteAllText($@"{letter}:\primamka.txt", "примамка"); }
        finally { VeraCryptDriver.Dismount(letter, true); }

        m = VeraCryptDriver.MountFile(r.DevicePath, letter, hidden);
        Assert.True(m.Ok, m.ToString());
        try
        {
            long total = new DriveInfo($"{letter}:\\").TotalSize;
            L($"   Скрит: {total:N0} байта");
            File.WriteAllText($@"{letter}:\taino.txt", "истинско");
        }
        finally { VeraCryptDriver.Dismount(letter, true); }

        // Ключът от хартията връща достъпа (тук – към същата парола, за да остане флашката за проба).
        Assert.True(Container.RestoreWithRecovery(r.DevicePath, rec, c));
        Assert.True(Container.RestoreWithRecovery(r.DevicePath, hrec, hidden));
        m = VeraCryptDriver.MountFile(r.DevicePath, letter, c);
        Assert.True(m.Ok, m.ToString());
        try { Assert.Equal("примамка", File.ReadAllText($@"{letter}:\primamka.txt")); }
        finally { VeraCryptDriver.Dismount(letter, true); }
        m = VeraCryptDriver.MountFile(r.DevicePath, letter, hidden);
        Assert.True(m.Ok, m.ToString());
        try { Assert.Equal("истинско", File.ReadAllText($@"{letter}:\taino.txt")); }
        finally { VeraCryptDriver.Dismount(letter, true); }
        L("2) ОК: преносим дял, примамка, скрит, възстановяване с ключа");
    }
}
