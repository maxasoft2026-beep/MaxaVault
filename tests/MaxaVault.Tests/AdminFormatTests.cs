using System.Diagnostics;
using System.Security.Principal;
using MaxaVault.Core.Driver;
using MaxaVault.Core.Volume;
using Xunit.Abstractions;

namespace MaxaVault.Tests;

/// <summary>
/// Създаване на готов контейнер с файлова система – иска администраторски права.
/// Пуска се отделно (повишено). Без права тестовете само се прескачат.
/// </summary>
[Trait("Category", "Admin")]
public class AdminFormatTests(VeraCryptFixture fx, ITestOutputHelper log) : IClassFixture<VeraCryptFixture>
{
    private const string Pw = VeraCryptFixture.Pw;
    private const string PwHidden = "SkritaProbna-Parola-2026";

    private static bool IsAdmin => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    private string P(string name) => Path.Combine(fx.Dir, name);

    [Fact]
    public void NormalContainer_IsNtfs_AndUsable()
    {
        if (!IsAdmin || !VeraCryptCli.IsInstalled) { log.WriteLine("ПРЕСКОЧЕН: няма админ права"); return; }
        var path = P("ntfs.hc");
        using var c = Credentials.From(Pw, 1);
        var sw = Stopwatch.StartNew();
        Assert.Null(ContainerCreator.CreateFormatted(path, new CreateOptions { FileSize = 20 << 20 }, c));
        log.WriteLine($"Създаване 20 MB + NTFS: {sw.ElapsedMilliseconds} ms");

        var r = VeraCryptDriver.MountFile(path, fx.Letter, c);
        Assert.True(r.Ok, r.ToString());
        try
        {
            Assert.Equal("NTFS", new DriveInfo(fx.Letter.ToString()).DriveFormat);
            File.WriteAllText($"{fx.Letter}:\\falshiv-otchet.txt", "фалшив отчет");
            Assert.True(new DriveInfo(fx.Letter.ToString()).TotalSize > 15 << 20);
        }
        finally { VeraCryptDriver.Dismount(fx.Letter, true); }
    }

    [Fact]
    public void WizardPath_HiddenWithRecoveryKeys_AndDecoy()
    {
        if (!IsAdmin || !VeraCryptCli.IsInstalled) { log.WriteLine("ПРЕСКОЧЕН: няма админ права"); return; }
        var path = P("wizard.pak");
        long size = Core.Creation.CreationHelpers.NaturalSize(30L << 20);
        var k1 = RecoveryKey.Generate();
        var k2 = RecoveryKey.Generate();

        // Като съветника: истинският PIM на MaxaVault.
        using (var c = Credentials.From(Pw, VolumeDefaults.Pim))
        using (var h = Credentials.From(PwHidden, VolumeDefaults.Pim))
        {
            Assert.Null(ContainerCreator.CreateFormatted(path, new CreateOptions { FileSize = size, HiddenSize = 10 << 20 }, c, h));
            using (var r = RecoveryKey.ToCredentials(k1)) Assert.True(Container.WriteEmbeddedRecovery(path, c, r));
            using (var r = RecoveryKey.ToCredentials(k2)) Assert.True(Container.WriteEmbeddedRecovery(path, h, r));

            // Примамка със защита на скрития.
            Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, c, new MountOptions { ProtectHidden = h }).Ok);
            try { File.WriteAllText($"{fx.Letter}:\\snimki-primamka.txt", "фалшиви лични файлове"); }
            finally { VeraCryptDriver.Dismount(fx.Letter, true); }

            Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, h).Ok);
            try { File.WriteAllText($"{fx.Letter}:\\istinski-falshiv.txt", "скрит"); }
            finally { VeraCryptDriver.Dismount(fx.Letter, true); }
        }

        // „Забравена“ парола на скрития → ключът за скрития връща достъпа, без да пипа външната част.
        using (var r = RecoveryKey.ToCredentials(k2)) using (var n = Credentials.From("Nova-Skrita-Parola-2026", VolumeDefaults.Pim))
            Assert.True(Container.RestoreWithRecovery(path, r, n));
        using (var n = Credentials.From("Nova-Skrita-Parola-2026", VolumeDefaults.Pim))
        {
            Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, n).Ok);
            try { Assert.Equal("скрит", File.ReadAllText($"{fx.Letter}:\\istinski-falshiv.txt")); }
            finally { VeraCryptDriver.Dismount(fx.Letter, true); }
        }
        using (var c = Credentials.From(Pw, VolumeDefaults.Pim))
        {
            Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, c).Ok); // външната – непокътната
            try { Assert.True(File.Exists($"{fx.Letter}:\\snimki-primamka.txt")); }
            finally { VeraCryptDriver.Dismount(fx.Letter, true); }
        }
    }

    [Fact]
    public void OuterExFat_HiddenNtfs_BothUsable()
    {
        if (!IsAdmin || !VeraCryptCli.IsInstalled) { log.WriteLine("ПРЕСКОЧЕН: няма админ права"); return; }
        var path = P("outer-hidden.hc");
        using var c = Credentials.From(Pw, 1);
        using var h = Credentials.From(PwHidden, 1);
        Assert.Null(ContainerCreator.CreateFormatted(path,
            new CreateOptions { FileSize = 40 << 20, HiddenSize = 15 << 20 }, c, h));

        // Външният – exFAT, пишем в него със защита на скрития.
        Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, c, new MountOptions { ProtectHidden = h }).Ok);
        try
        {
            Assert.Equal("exFAT", new DriveInfo(fx.Letter.ToString()).DriveFormat);
            File.WriteAllBytes($"{fx.Letter}:\\primamka.bin", new byte[2 << 20]);
        }
        finally { VeraCryptDriver.Dismount(fx.Letter, true); }

        // Скритият – NTFS и непокътнат.
        Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, h).Ok);
        try
        {
            Assert.Equal("NTFS", new DriveInfo(fx.Letter.ToString()).DriveFormat);
            File.WriteAllText($"{fx.Letter}:\\taen-falshiv.txt", "скрит фалшив файл");
            Assert.True(VeraCryptDriver.GetMounted().Single(v => v.Letter == fx.Letter).IsHidden);
        }
        finally { VeraCryptDriver.Dismount(fx.Letter, true); }
    }
}
