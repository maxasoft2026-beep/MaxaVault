using System.Diagnostics;
using System.Security.Principal;
using MaxaVault.Core.Disk;
using MaxaVault.Core.Driver;
using MaxaVault.Core.Volume;
using Xunit.Abstractions;

namespace MaxaVault.Tests;

/// <summary>Б6 без админ права: защитата и копирането на преносимата версия.</summary>
public class FlashGuardTests
{
    [Fact]
    public void SystemDisk_IsRefused_BeforeAnything()
    {
        var sys = Disks.SystemDiskNumbers();
        Assert.NotEmpty(sys); // дискът с Windows се намира
        int n = sys.First();
        var d = Disks.Get(n);
        Assert.NotNull(d);
        Assert.True(d!.IsSystem);
        Assert.NotNull(FlashEncryptor.Refuse(d));
        Assert.NotNull(FlashEncryptor.Refuse(d, allowVirtual: true));
        Assert.NotNull(FlashEncryptor.Refuse(null));
        using var c = Credentials.From(VeraCryptFixture.Pw, VeraCryptFixture.Pim);
        Assert.Throws<InvalidOperationException>(() => FlashEncryptor.Create(n, null, c, fillRandom: false, allowVirtual: true));
    }

    [Fact]
    public void NonRemovable_IsRefused()
    {
        var d = new DiskInfo(99, "Proba", 10L << 30, BusType: 11 /* SATA */, RemovableMedia: false, [], IsSystem: false);
        Assert.NotNull(FlashEncryptor.Refuse(d));
        var usb = d with { BusType = DiskInfo.BusUsb };
        Assert.Null(FlashEncryptor.Refuse(usb));
        var vhd = d with { BusType = DiskInfo.BusFileBackedVirtual };
        Assert.NotNull(FlashEncryptor.Refuse(vhd));          // в програмата – никога
        Assert.Null(FlashEncryptor.Refuse(vhd, allowVirtual: true)); // само в тестовете
    }

    [Fact]
    public void CopyPortable_SkipsSettingsAndFfmpeg_AddsPortableTxt()
    {
        string src = Path.Combine(Path.GetTempPath(), "MaxaVaultTest_src_" + Guid.NewGuid().ToString("N")[..6]);
        string dst = Path.Combine(Path.GetTempPath(), "MaxaVaultTest_dst_" + Guid.NewGuid().ToString("N")[..6]);
        try
        {
            Directory.CreateDirectory(Path.Combine(src, "ffmpeg"));
            Directory.CreateDirectory(Path.Combine(src, "bg"));
            File.WriteAllText(Path.Combine(src, "MaxaVault.exe"), "x");
            File.WriteAllText(Path.Combine(src, "bg", "MaxaVault.resources.dll"), "x");
            File.WriteAllText(Path.Combine(src, "settings.json"), "{}");
            File.WriteAllText(Path.Combine(src, "language.txt"), "bg");
            File.WriteAllText(Path.Combine(src, "ffmpeg", "ffmpeg.exe"), "x");
            Directory.CreateDirectory(Path.Combine(src, "update", "previous"));
            File.WriteAllText(Path.Combine(src, "update", "previous", "MaxaVault.exe"), "x");
            FlashEncryptor.CopyPortable(src, dst);
            string mv = Path.Combine(dst, "MaxaVault");
            Assert.True(File.Exists(Path.Combine(mv, "MaxaVault.exe")));
            Assert.True(File.Exists(Path.Combine(mv, "bg", "MaxaVault.resources.dll")));
            Assert.True(File.Exists(Path.Combine(mv, "portable.txt")));
            Assert.False(File.Exists(Path.Combine(mv, "settings.json")));
            Assert.False(File.Exists(Path.Combine(mv, "language.txt")));
            Assert.False(Directory.Exists(Path.Combine(mv, "ffmpeg")));
            Assert.False(Directory.Exists(Path.Combine(mv, "update")));
        }
        finally
        {
            try { Directory.Delete(src, true); } catch { }
            try { Directory.Delete(dst, true); } catch { }
        }
    }
}

/// <summary>
/// Б6 с админ права – САМО върху виртуален диск (VHD, решение на Оги): създава се VHD, криптира се (с малък
/// дял и цял), отваря се през драйвера, пише се и се чете, после VHD-то се маха. Без права – прескача се.
/// </summary>
[Trait("Category", "Admin")]
public class FlashVhdTests(ITestOutputHelper log)
{
    private static bool IsAdmin => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    /// <summary>Скрит контейнер (40 %) + вградени ключове за възстановяване на флашка (цялата, без дялове).</summary>
    [Fact]
    public void Vhd_HiddenAndRecovery()
    {
        if (!IsAdmin) { log.WriteLine("ПРЕСКОЧЕН: няма админ права"); return; }
        string vhd = Path.Combine(Path.GetTempPath(), "MaxaVaultTest_flash_" + Guid.NewGuid().ToString("N")[..6] + ".vhd");
        try
        {
            FlashEncryptor.RunDiskpart($"""
                create vdisk file="{vhd}" maximum=600 type=fixed
                select vdisk file="{vhd}"
                attach vdisk
                """);
            var disk = Disks.List().Single(d => d.IsVirtual && d.Size >= 590L << 20 && d.Size <= 610L << 20 && !d.IsSystem);

            using var outer = Credentials.From(VeraCryptFixture.Pw, VeraCryptFixture.Pim);
            using var hidden = Credentials.From("Skrita-Fleshka-Parola-2026", VeraCryptFixture.Pim);
            string k1 = RecoveryKey.Generate(), k2 = RecoveryKey.Generate();
            using var rec = RecoveryKey.ToCredentials(k1);
            using var hrec = RecoveryKey.ToCredentials(k2);
            var sw = Stopwatch.StartNew();
            var r = FlashEncryptor.Create(disk.Number, null, outer, fillRandom: false,
                stage: s => log.WriteLine($"  {sw.ElapsedMilliseconds,6} ms – {s}"), allowVirtual: true,
                extras: new FlashExtras(hidden, 40, rec, hrec));

            var letter = VeraCryptDriver.FreeLetters().First();
            // Външната – със защита на скрития; пише се примамка.
            var m = VeraCryptDriver.MountFile(r.DevicePath, letter, outer, new MountOptions { ProtectHidden = hidden });
            Assert.True(m.Ok, m.ToString());
            try { File.WriteAllText($@"{letter}:\primamka.txt", "примамка"); }
            finally { VeraCryptDriver.Dismount(letter, true); }

            // Скритият – с неговата парола; около 40 % от размера.
            m = VeraCryptDriver.MountFile(r.DevicePath, letter, hidden);
            Assert.True(m.Ok, m.ToString());
            try
            {
                long total = new DriveInfo($"{letter}:\\").TotalSize;
                log.WriteLine($"Скрит: {total:N0} байта");
                Assert.InRange(total, 180L << 20, 260L << 20);
                File.WriteAllText($@"{letter}:\taino.txt", "истинско");
            }
            finally { VeraCryptDriver.Dismount(letter, true); }

            // „Забравена парола“: възстановяване с ключа от хартията → нова парола; данните са непокътнати.
            using var newOuter = Credentials.From("Nova-Parola-Sled-Klyucha-1", VeraCryptFixture.Pim);
            using var newHidden = Credentials.From("Nova-Skrita-Sled-Klyucha-2", VeraCryptFixture.Pim);
            Assert.True(Container.RestoreWithRecovery(r.DevicePath, rec, newOuter));
            Assert.True(Container.RestoreWithRecovery(r.DevicePath, hrec, newHidden));
            m = VeraCryptDriver.MountFile(r.DevicePath, letter, newOuter);
            Assert.True(m.Ok, m.ToString());
            try { Assert.Equal("примамка", File.ReadAllText($@"{letter}:\primamka.txt")); }
            finally { VeraCryptDriver.Dismount(letter, true); }
            m = VeraCryptDriver.MountFile(r.DevicePath, letter, newHidden);
            Assert.True(m.Ok, m.ToString());
            try { Assert.Equal("истинско", File.ReadAllText($@"{letter}:\taino.txt")); }
            finally { VeraCryptDriver.Dismount(letter, true); }
            // Старата парола вече не става.
            Assert.Equal(MountStatus.WrongPassword, VeraCryptDriver.MountFile(r.DevicePath, letter, outer).Status);
        }
        finally
        {
            try { FlashEncryptor.RunDiskpart($"select vdisk file=\"{vhd}\"\ndetach vdisk"); } catch { }
            try { File.Delete(vhd); } catch { }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Vhd_EncryptMountWriteRead(bool portable)
    {
        if (!IsAdmin) { log.WriteLine("ПРЕСКОЧЕН: няма админ права"); return; }
        string vhd = Path.Combine(Path.GetTempPath(), "MaxaVaultTest_flash_" + Guid.NewGuid().ToString("N")[..6] + ".vhd");
        string src = Path.Combine(Path.GetTempPath(), "MaxaVaultTest_port_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "MaxaVault.exe"), "proba");
        try
        {
            FlashEncryptor.RunDiskpart($"""
                create vdisk file="{vhd}" maximum=600 type=fixed
                select vdisk file="{vhd}"
                attach vdisk
                """);
            var disk = Disks.List().Single(d => d.IsVirtual && d.Size >= 590L << 20 && d.Size <= 610L << 20 && !d.IsSystem);
            log.WriteLine($"VHD: диск {disk.Number}, {disk.Model}, {disk.Size:N0} байта");

            using var c = Credentials.From(VeraCryptFixture.Pw, VeraCryptFixture.Pim);
            var sw = Stopwatch.StartNew();
            var r = FlashEncryptor.Create(disk.Number, portable ? src : null, c, fillRandom: false,
                stage: s => log.WriteLine($"  {sw.ElapsedMilliseconds,6} ms – {s}"), allowVirtual: true);
            log.WriteLine($"Криптирано за {sw.ElapsedMilliseconds} ms: {r.DevicePath}, преносим: {r.PortableLetter}");

            if (portable)
            {
                Assert.NotNull(r.PortableLetter);
                Assert.True(File.Exists($@"{r.PortableLetter}:\MaxaVault\MaxaVault.exe"));
                Assert.True(File.Exists($@"{r.PortableLetter}:\MaxaVault\portable.txt"));
                Assert.EndsWith(@"\Partition2", r.DevicePath);
            }
            else Assert.EndsWith(@"\Partition0", r.DevicePath);

            var letter = VeraCryptDriver.FreeLetters().First();
            var m = VeraCryptDriver.MountFile(r.DevicePath, letter, c);
            Assert.True(m.Ok, m.ToString());
            try
            {
                Assert.Equal("exFAT", new DriveInfo($"{letter}:\\").DriveFormat);
                File.WriteAllText($@"{letter}:\proba.txt", "пробен файл на флашката");
            }
            finally { VeraCryptDriver.Dismount(letter, true); }

            // Отново – файлът е там; грешна парола – не се отваря.
            using (var bad = Credentials.From("Greshna-Parola-12345", VeraCryptFixture.Pim))
                Assert.Equal(MountStatus.WrongPassword, VeraCryptDriver.MountFile(r.DevicePath, letter, bad).Status);
            m = VeraCryptDriver.MountFile(r.DevicePath, letter, c);
            Assert.True(m.Ok, m.ToString());
            try { Assert.Equal("пробен файл на флашката", File.ReadAllText($@"{letter}:\proba.txt")); }
            finally { VeraCryptDriver.Dismount(letter, true); }
        }
        finally
        {
            try { FlashEncryptor.RunDiskpart($"select vdisk file=\"{vhd}\"\ndetach vdisk"); } catch { }
            try { File.Delete(vhd); } catch { }
            try { Directory.Delete(src, true); } catch { }
        }
    }
}
