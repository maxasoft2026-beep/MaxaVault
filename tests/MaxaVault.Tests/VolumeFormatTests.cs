using System.Text;
using MaxaVault.Core.Crypto;
using MaxaVault.Core.Volume;

namespace MaxaVault.Tests;

/// <summary>Бързи тестове на формата (без VeraCrypt). Само пробни файлове в test-sandbox.</summary>
public class VolumeFormatTests : IDisposable
{
    // Пробни пароли (над 20 знака, за да е разрешен PIM 1 – бързи тестове).
    private const string Pw = "ProbaTest-MaxaVault-2026";
    private const string Pw2 = "DrugaProbna-Parola-2026!";
    private const string PwHidden = "SkritaProbna-Parola-2026";

    private readonly string _dir;

    public VolumeFormatTests()
    {
        _dir = Path.Combine(SkeletonTests.FindRepoRoot(), "test-sandbox", "unit_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
    }

    // Изтрива се само папката, създадена от този тест.
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static Credentials C(string pw, int pim = 1) => Credentials.From(pw, pim);
    private string P(string name) => Path.Combine(_dir, name);

    [Fact]
    public void Crc32_StandardVector() =>
        Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8));

    [Fact]
    public void Iterations_MatchVeraCrypt()
    {
        Assert.Equal(500_000, HeaderCodec.Iterations(Prf.Sha512, 0));
        Assert.Equal(16_000, HeaderCodec.Iterations(Prf.Sha512, 1));
        Assert.Equal(500_000, HeaderCodec.Iterations(Prf.Sha512, 485));
    }

    [Fact]
    public void ShortPassword_WithLowPim_IsRejected()
    {
        Assert.NotNull(HeaderCodec.ValidatePassword("kratka"u8, 1));
        Assert.Null(HeaderCodec.ValidatePassword("kratka"u8, 0));
        Assert.Null(HeaderCodec.ValidatePassword(Encoding.UTF8.GetBytes(Pw), 1));
    }

    [Fact]
    public void Header_RoundTrip_AndWrongPassword()
    {
        using var f = new HeaderFields
        {
            VolumeSize = 1 << 20, EncryptedAreaStart = 131072, EncryptedAreaLength = 1 << 20,
            MasterKeyData = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray(),
        };
        var pw = Encoding.UTF8.GetBytes(Pw);
        var enc = HeaderCodec.Encrypt(f, pw, Prf.Sha512, 1);
        Assert.Equal(512, enc.Length);

        using var d = HeaderCodec.TryDecrypt(enc, pw, Prf.Sha512, 1);
        Assert.NotNull(d);
        Assert.Equal(f.MasterKeyData, d!.MasterKeyData);
        Assert.Equal(131072ul, d.EncryptedAreaStart);
        Assert.Equal(256ul, d.FirstDataUnitNo);

        Assert.Null(HeaderCodec.TryDecrypt(enc, Encoding.UTF8.GetBytes(Pw2), Prf.Sha512, 1));
        Assert.Null(HeaderCodec.TryDecrypt(enc, pw, Prf.Sha512, 2));
        Assert.Null(HeaderCodec.TryDecrypt(enc, pw, Prf.Sha256, 1));
    }

    [Fact]
    public void Create_Open_ChangePassword()
    {
        var path = P("a.hc");
        using (var c = C(Pw)) Container.Create(path, new CreateOptions { FileSize = 2 << 20 }, c);
        Assert.Equal(2 << 20, new FileInfo(path).Length);

        using (var c = C(Pw)) using (var o = Container.TryOpen(path, c))
        {
            Assert.NotNull(o);
            Assert.False(o!.IsHiddenSlot);
            Assert.Equal((ulong)((2 << 20) - 262144), o.Fields.VolumeSize);
        }
        using (var c = C(Pw2)) Assert.Null(Container.TryOpen(path, c));

        using (var o = C(Pw)) using (var n = C(Pw2)) Assert.True(Container.ChangePassword(path, o, n));
        using (var c = C(Pw)) Assert.Null(Container.TryOpen(path, c));
        using (var c = C(Pw2)) using (var o = Container.TryOpen(path, c)) Assert.NotNull(o);
    }

    [Fact]
    public void Create_NeverOverwritesExistingFile()
    {
        var path = P("exists.hc");
        File.WriteAllText(path, "фалшив файл");
        using var c = C(Pw);
        Assert.Throws<IOException>(() => Container.Create(path, new CreateOptions { FileSize = 2 << 20 }, c));
        Assert.Equal("фалшив файл", File.ReadAllText(path));
    }

    [Fact]
    public void Hidden_BothPasswordsOpenTheirOwnVolume()
    {
        var path = P("h.hc");
        using (var c = C(Pw)) using (var h = C(PwHidden))
            Container.Create(path, new CreateOptions { FileSize = 4 << 20, HiddenSize = 1 << 20 }, c, h);

        using (var c = C(Pw)) using (var o = Container.TryOpen(path, c))
            Assert.False(o!.IsHiddenSlot);
        using (var c = C(PwHidden)) using (var o = Container.TryOpen(path, c))
        {
            Assert.True(o!.IsHiddenSlot);
            Assert.Equal((ulong)(1 << 20), o.Fields.VolumeSize);
            Assert.Equal((ulong)((4 << 20) - 131072 - (1 << 20)), o.Fields.EncryptedAreaStart);
        }
    }

    [Fact]
    public void Data_WriteRead_RoundTrip()
    {
        var path = P("d.hc");
        using var c = C(Pw);
        Container.Create(path, new CreateOptions { FileSize = 2 << 20 }, c);
        using var o = Container.TryOpen(path, c)!;
        var plain = Encoding.UTF8.GetBytes(new string('Ф', 512)).AsSpan(0, 1024).ToArray();
        Container.WriteData(path, o.Fields, 4096, plain);
        Assert.Equal(plain, Container.ReadData(path, o.Fields, 4096, 1024));
    }

    [Fact]
    public void Recovery_Embedded_SurvivesPasswordChange()
    {
        var path = P("r.hc");
        var rk = RecoveryKey.Generate();
        using (var c = C(Pw)) Container.Create(path, new CreateOptions { FileSize = 2 << 20 }, c);
        using (var c = C(Pw)) using (var r = RecoveryKey.ToCredentials(rk))
            Assert.True(Container.WriteEmbeddedRecovery(path, c, r));

        // Сменяме паролата и „забравяме“ новата.
        using (var o = C(Pw)) using (var n = C("Zabravena-Parola-123456789")) Container.ChangePassword(path, o, n);

        // Въведено от хартията с малки букви и интервали.
        var typed = rk.ToLowerInvariant().Replace("-", " ");
        using (var r = RecoveryKey.ToCredentials(typed)) using (var n = C(Pw2))
            Assert.True(Container.RestoreWithRecovery(path, r, n));
        using (var c = C(Pw2)) using (var o = Container.TryOpen(path, c)) Assert.NotNull(o);

        using (var r = RecoveryKey.ToCredentials(RecoveryKey.Generate())) using (var n = C(Pw))
            Assert.False(Container.RestoreWithRecovery(path, r, n));
    }

    [Fact]
    public void Recovery_ExportedFile()
    {
        var path = P("rx.hc");
        var rk = RecoveryKey.Generate();
        using (var c = C(Pw)) Container.Create(path, new CreateOptions { FileSize = 2 << 20 }, c);
        byte[] exported;
        using (var c = C(Pw)) using (var r = RecoveryKey.ToCredentials(rk))
            exported = Container.ExportRecoveryHeader(path, c, r)!;
        using (var r = RecoveryKey.ToCredentials(rk)) using (var n = C(Pw2))
            Assert.True(Container.RestoreWithRecovery(path, r, n, exported));
        using (var c = C(Pw2)) using (var o = Container.TryOpen(path, c)) Assert.NotNull(o);
    }

    [Fact]
    public void RecoveryKey_Format()
    {
        var k = RecoveryKey.Generate();
        Assert.Matches("^[A-Z2-9]{5}(-[A-Z2-9]{5}){5}$", k);
        Assert.DoesNotContain('O', k);
        Assert.Equal(30, RecoveryKey.Normalize(k).Length);
    }

    [Fact]
    public void Keyfiles_ChangeTheKey_AndEmptyIsRejected()
    {
        var kf = P("key.bin");
        Keyfiles.Generate(kf);
        var a = Keyfiles.Apply("abc"u8, [kf]);
        var b = Keyfiles.Apply("abc"u8, [kf]);
        Assert.Equal(64, a.Length);
        Assert.Equal(a, b);
        Assert.NotEqual(a, Keyfiles.Apply("abd"u8, [kf]));

        var empty = P("empty.bin");
        File.WriteAllBytes(empty, []);
        Assert.Throws<InvalidDataException>(() => Keyfiles.Apply("abc"u8, [empty]));
    }
}
