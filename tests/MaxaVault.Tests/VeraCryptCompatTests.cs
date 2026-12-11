using MaxaVault.Core.Volume;

namespace MaxaVault.Tests;

/// <summary>
/// Пробни контейнери от истинския VeraCrypt (FAT) и декриптираните им образи –
/// създават се веднъж за всички тестове за съвместимост.
/// </summary>
public sealed class VeraCryptFixture : IDisposable
{
    public const string Pw = "ProbaTest-MaxaVault-2026";
    public const int Pim = 1;

    public string Dir { get; }
    public string Tpl5 { get; } = "";
    public string Tpl12 { get; } = "";
    public byte[] Image5 { get; } = [];
    public byte[] Image12 { get; } = [];
    public char Letter { get; }

    public VeraCryptFixture()
    {
        Dir = Path.Combine(SkeletonTests.FindRepoRoot(), "test-sandbox", "vc_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Dir);
        if (!VeraCryptCli.IsInstalled) return;

        Letter = VeraCryptCli.FreeLetter();
        Tpl5 = Path.Combine(Dir, "tpl5.hc");
        Tpl12 = Path.Combine(Dir, "tpl12.hc");
        if (!VeraCryptCli.Format(Tpl5, "5M", Pw, Pim) || !VeraCryptCli.Format(Tpl12, "12M", Pw, Pim))
            throw new InvalidOperationException("VeraCrypt Format не създаде пробните контейнери.");
        Image5 = DecryptAll(Tpl5);
        Image12 = DecryptAll(Tpl12);
    }

    private static byte[] DecryptAll(string path)
    {
        using var c = Credentials.From(Pw, Pim);
        using var o = Container.TryOpen(path, c) ?? throw new InvalidOperationException("Не се отвори " + path);
        return Container.ReadData(path, o.Fields, 0, (int)o.Fields.VolumeSize);
    }

    public void Dispose()
    {
        // Затваря само контейнерите от папката на този тест (никога чужди).
        if (VeraCryptCli.IsInstalled)
            foreach (var v in MaxaVault.Core.Driver.VeraCryptDriver.GetMounted())
                if (v.Path.StartsWith(Dir, StringComparison.OrdinalIgnoreCase))
                    MaxaVault.Core.Driver.VeraCryptDriver.Dismount(v.Letter, force: true);
        Directory.Delete(Dir, recursive: true); // само папката на този тест
    }
}

/// <summary>
/// Съвместимост с оригиналния VeraCrypt 1.26: контейнерите, създадени/променени от MaxaVault,
/// трябва да се монтират от VeraCrypt и обратно. Само пробни контейнери и пароли.
/// </summary>
[Trait("Category", "VeraCrypt")]
public class VeraCryptCompatTests(VeraCryptFixture fx) : IClassFixture<VeraCryptFixture>
{
    private const string Pw = VeraCryptFixture.Pw;
    private const string Pw2 = "DrugaProbna-Parola-2026!";
    private const string PwHidden = "SkritaProbna-Parola-2026";
    private const int Pim = VeraCryptFixture.Pim;

    private string P(string name) => Path.Combine(fx.Dir, name);

    private void AssertMountsAsFat(string path, string pw)
    {
        try
        {
            Assert.True(VeraCryptCli.Mount(path, fx.Letter, pw, Pim), "VeraCrypt не го монтира");
            Assert.StartsWith("FAT", VeraCryptCli.GetFileSystem(fx.Letter));
        }
        finally
        {
            VeraCryptCli.Dismount(fx.Letter);
        }
    }

    [Fact]
    public void VeraCryptContainer_IsReadByOurCode()
    {
        if (!VeraCryptCli.IsInstalled) return;
        // Първият сектор на данните е FAT boot сектор → завършва с 55 AA.
        Assert.Equal(0x55, fx.Image5[510]);
        Assert.Equal(0xAA, fx.Image5[511]);
    }

    [Fact]
    public void OurContainer_MountsInVeraCrypt()
    {
        if (!VeraCryptCli.IsInstalled) return;
        var path = P("ours.hc");
        using (var c = Credentials.From(Pw, Pim))
        {
            Container.Create(path, new CreateOptions { FileSize = new FileInfo(fx.Tpl5).Length }, c);
            using var o = Container.TryOpen(path, c)!;
            Container.WriteData(path, o.Fields, 0, fx.Image5); // FAT образът, криптиран от нашия код
        }
        AssertMountsAsFat(path, Pw);
    }

    [Fact]
    public void OurHiddenContainer_MountsInVeraCrypt_WithBothPasswords()
    {
        if (!VeraCryptCli.IsInstalled) return;
        var path = P("hidden.hc");
        long size = new FileInfo(fx.Tpl12).Length;
        using (var c = Credentials.From(Pw, Pim))
        using (var h = Credentials.From(PwHidden, Pim))
        {
            Container.Create(path, new CreateOptions { FileSize = size, HiddenSize = fx.Image5.Length }, c, h);
            using (var o = Container.TryOpen(path, c)!) Container.WriteData(path, o.Fields, 0, fx.Image12);
            using (var o = Container.TryOpen(path, h)!)
            {
                Assert.True(o.IsHiddenSlot);
                Container.WriteData(path, o.Fields, 0, fx.Image5);
            }
        }
        AssertMountsAsFat(path, Pw);
        AssertMountsAsFat(path, PwHidden);
    }

    [Fact]
    public void ChangePassword_OnVeraCryptContainer()
    {
        if (!VeraCryptCli.IsInstalled) return;
        var path = P("chg.hc");
        File.Copy(fx.Tpl5, path);
        using (var o = Credentials.From(Pw, Pim)) using (var n = Credentials.From(Pw2, Pim))
            Assert.True(Container.ChangePassword(path, o, n));

        Assert.False(VeraCryptCli.Mount(path, fx.Letter, Pw, Pim), "старата парола още работи");
        VeraCryptCli.Dismount(fx.Letter);
        AssertMountsAsFat(path, Pw2);
    }

    [Fact]
    public void Recovery_RestoresAccess_InVeraCrypt()
    {
        if (!VeraCryptCli.IsInstalled) return;
        var path = P("rec.hc");
        File.Copy(fx.Tpl5, path);
        var rk = RecoveryKey.Generate();
        using (var c = Credentials.From(Pw, Pim)) using (var r = RecoveryKey.ToCredentials(rk))
            Assert.True(Container.WriteEmbeddedRecovery(path, c, r));
        using (var o = Credentials.From(Pw, Pim)) using (var n = Credentials.From("Zabravena-Parola-123456789", Pim))
            Container.ChangePassword(path, o, n);

        using (var r = RecoveryKey.ToCredentials(rk)) using (var n = Credentials.From(Pw2, Pim))
            Assert.True(Container.RestoreWithRecovery(path, r, n));
        AssertMountsAsFat(path, Pw2); // вграденото копие не пречи на VeraCrypt
    }

    [Fact]
    public void Keyfile_SameResultAsVeraCrypt()
    {
        if (!VeraCryptCli.IsInstalled) return;
        var kf = P("keyfile.jpg");
        var fake = new byte[200_000];
        new Random(42).NextBytes(fake); // фалшив „снимка“-файл
        File.WriteAllBytes(kf, fake);

        var path = P("kf.hc");
        Assert.True(VeraCryptCli.Format(path, "5M", Pw, Pim, kf));

        using (var c = Credentials.From(Pw, Pim, keyfiles: [kf])) using (var o = Container.TryOpen(path, c))
            Assert.NotNull(o);
        using (var c = Credentials.From(Pw, Pim)) using (var o = Container.TryOpen(path, c))
            Assert.Null(o); // без ключовия файл – не
    }
}
