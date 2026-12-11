using System.Diagnostics;
using MaxaVault.Core.Driver;
using MaxaVault.Core.Volume;

// Тестовете с монтиране ползват една и съща буква – да вървят един след друг.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace MaxaVault.Tests;

/// <summary>Монтиране през драйвера на VeraCrypt от нашия код (без командния ред). Само пробни контейнери.</summary>
[Trait("Category", "VeraCrypt")]
public class DriverMountTests(VeraCryptFixture fx) : IClassFixture<VeraCryptFixture>
{
    private const string Pw = VeraCryptFixture.Pw;
    private const string Pw2 = "DrugaProbna-Parola-2026!";
    private const string PwHidden = "SkritaProbna-Parola-2026";
    private const int Pim = VeraCryptFixture.Pim;

    private string P(string name) => Path.Combine(fx.Dir, name);

    [Fact]
    public void StructSizes_MatchVeraCrypt_1_26()
    {
        Assert.Equal(982, VeraCryptDriver.Mount.Size);
        Assert.Equal(17424, VeraCryptDriver.MountListStructSize);
    }

    [Fact]
    public void FreeLetters_SkipNetworkDrives_AndSystemLetters()
    {
        var free = VeraCryptDriver.FreeLetters();
        foreach (var n in VeraCryptDriver.NetworkDriveLetters()) Assert.DoesNotContain(n, free);
        Assert.DoesNotContain('C', free);
        Assert.All(free, l => Assert.InRange(l, 'D', 'Z'));
    }

    [Fact]
    public void DriverVersion_IsSupported()
    {
        if (!VeraCryptCli.IsInstalled) return;
        Assert.Equal(VeraCryptDriver.SupportedVersion, VeraCryptDriver.GetDriverVersion());
    }

    [Fact]
    public void Mount_List_Dismount()
    {
        if (!VeraCryptCli.IsInstalled) return;
        var path = P("m1.hc");
        File.Copy(fx.Tpl5, path);
        var before = File.GetLastWriteTimeUtc(path);

        using (var bad = Credentials.From(Pw2, Pim))
            Assert.Equal(MountStatus.WrongPassword, VeraCryptDriver.MountFile(path, fx.Letter, bad).Status);

        using (var c = Credentials.From(Pw, Pim))
        {
            var r = VeraCryptDriver.MountFile(path, fx.Letter, c);
            Assert.True(r.Ok, r.ToString());
        }
        try
        {
            Assert.StartsWith("FAT", VeraCryptCli.GetFileSystem(fx.Letter));
            var m = VeraCryptDriver.GetMounted().Single(v => v.Letter == fx.Letter);
            Assert.Equal(path, m.Path, ignoreCase: true);
            Assert.False(m.IsHidden);

            // Запис на фалшив файл в контейнера
            File.WriteAllText($"{fx.Letter}:\\falshiv.txt", "пробен текст");
            Assert.Equal("пробен текст", File.ReadAllText($"{fx.Letter}:\\falshiv.txt"));

            using var c = Credentials.From(Pw, Pim);
            Assert.Equal(MountStatus.AlreadyMounted,
                VeraCryptDriver.MountFile(path, VeraCryptDriver.FreeLetters()[0], c).Status);
        }
        finally
        {
            Assert.Equal(0, VeraCryptDriver.Dismount(fx.Letter, force: false));
        }
        Assert.Null(VeraCryptCli.GetFileSystem(fx.Letter));
        Assert.DoesNotContain(VeraCryptDriver.GetMounted(), v => v.Letter == fx.Letter);
        Assert.Equal(before, File.GetLastWriteTimeUtc(path)); // датата на контейнера не издава ползване
    }

    [Fact]
    public void Dismount_WithOpenFile_NeedsForce()
    {
        if (!VeraCryptCli.IsInstalled) return;
        var path = P("m2.hc");
        File.Copy(fx.Tpl5, path);
        using (var c = Credentials.From(Pw, Pim)) Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, c).Ok);
        try
        {
            using var open = File.Open($"{fx.Letter}:\\otvoren.txt", FileMode.Create);
            Assert.Equal(6, VeraCryptDriver.Dismount(fx.Letter, force: false, retries: 2)); // ERR_FILES_OPEN
            Assert.ThrowsAny<IOException>(() => File.Delete(path)); // контейнерът не може да се изтрие, докато е отворен
            Assert.Equal(0, VeraCryptDriver.Dismount(fx.Letter, force: true));  // паника
        }
        finally
        {
            if (VeraCryptCli.GetFileSystem(fx.Letter) != null) VeraCryptDriver.Dismount(fx.Letter, true);
        }
    }

    [Fact]
    public void Hidden_MountsAsHidden_AndOuterWithProtection()
    {
        if (!VeraCryptCli.IsInstalled) return;
        var path = P("hid.hc");
        using var c = Credentials.From(Pw, Pim);
        using var h = Credentials.From(PwHidden, Pim);
        Container.Create(path, new CreateOptions { FileSize = new FileInfo(fx.Tpl12).Length, HiddenSize = fx.Image5.Length }, c, h);
        using (var o = Container.TryOpen(path, c)!) Container.WriteData(path, o.Fields, 0, fx.Image12);
        using (var o = Container.TryOpen(path, h)!) Container.WriteData(path, o.Fields, 0, fx.Image5);

        Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, h).Ok);
        try { Assert.True(VeraCryptDriver.GetMounted().Single(v => v.Letter == fx.Letter).IsHidden); }
        finally { VeraCryptDriver.Dismount(fx.Letter, true); }

        var r = VeraCryptDriver.MountFile(path, fx.Letter, c, new MountOptions { ProtectHidden = h });
        Assert.True(r.Ok, r.ToString());
        try { Assert.False(VeraCryptDriver.GetMounted().Single(v => v.Letter == fx.Letter).IsHidden); }
        finally { VeraCryptDriver.Dismount(fx.Letter, true); }
    }

    [Fact]
    public void CloseAll_ClosesEverything_EvenWithOpenFiles()
    {
        if (!VeraCryptCli.IsInstalled) return;
        // Само ако няма други отворени контейнери – тестът затваря ВСИЧКИ.
        if (VeraCryptDriver.GetMounted().Count > 0) return;
        var a = P("ca.hc"); var b = P("cb.hc");
        File.Copy(fx.Tpl5, a); File.Copy(fx.Tpl5, b);
        var second = VeraCryptDriver.FreeLetters().First(l => l != fx.Letter);
        using (var c = Credentials.From(Pw, Pim))
        {
            Assert.True(VeraCryptDriver.MountFile(a, fx.Letter, c).Ok);
            Assert.True(VeraCryptDriver.MountFile(b, second, c).Ok);
        }
        using (File.Open($"{fx.Letter}:\\otvoren.txt", FileMode.Create))
            Assert.Equal(0, ContainerGuard.CloseAll(notifyExplorer: false));
        Assert.Empty(VeraCryptDriver.GetMounted());
    }

    [Fact]
    public void ChangePassword_WhileMounted()
    {
        if (!VeraCryptCli.IsInstalled) return;
        var path = P("chm.hc");
        File.Copy(fx.Tpl5, path);
        using (var c = Credentials.From(Pw, Pim)) Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, c).Ok);
        try
        {
            File.WriteAllText($"{fx.Letter}:\\predi.txt", "1");
            using var o = Credentials.From(Pw, Pim);
            using var n = Credentials.From(Pw2, Pim);
            Assert.True(Container.ChangePassword(path, o, n));
            File.WriteAllText($"{fx.Letter}:\\sled.txt", "2"); // контейнерът продължава да работи
        }
        finally { Assert.Equal(0, VeraCryptDriver.Dismount(fx.Letter, false)); }

        using (var n = Credentials.From(Pw2, Pim)) Assert.True(VeraCryptDriver.MountFile(path, fx.Letter, n).Ok);
        try
        {
            Assert.Equal("1", File.ReadAllText($"{fx.Letter}:\\predi.txt"));
            Assert.Equal("2", File.ReadAllText($"{fx.Letter}:\\sled.txt"));
        }
        finally { VeraCryptDriver.Dismount(fx.Letter, true); }
    }
}
