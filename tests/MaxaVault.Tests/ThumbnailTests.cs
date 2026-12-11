using MaxaVault.Cleanup;
using Microsoft.Win32;

namespace MaxaVault.Tests;

/// <summary>Миниатюри – с пробен ключ в регистъра и пробна папка (истинските настройки и кеш не се пипат).</summary>
public class ThumbnailTests : IDisposable
{
    private readonly string _reg = @"Software\MaxaVaultTest_" + Guid.NewGuid().ToString("N")[..8];
    private readonly string _dir = Path.Combine(SkeletonTests.FindRepoRoot(), "test-sandbox", "thumb_" + Guid.NewGuid().ToString("N")[..6]);

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_reg, false);
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private ThumbnailPolicy P => new(Registry.CurrentUser, $@"{_reg}\Policies\Explorer");

    [Fact]
    public void Policy_KeyDidNotExist_RestoreRemovesIt()
    {
        var before = P.TurnOn();
        Assert.False(before.KeyExisted);
        Assert.True(P.IsOn);
        P.Restore(before);
        Assert.False(P.IsOn);
        Assert.Null(Registry.CurrentUser.OpenSubKey($@"{_reg}\Policies\Explorer"));
    }

    [Fact]
    public void Policy_UserHadOtherValues_TheyStay()
    {
        using (var k = Registry.CurrentUser.CreateSubKey($@"{_reg}\Policies\Explorer")!)
        {
            k.SetValue("NoDriveTypeAutoRun", 145, RegistryValueKind.DWord); // чужда настройка
            k.SetValue("DisableThumbnailCache", 1, RegistryValueKind.DWord); // потребителят сам я е включил
        }
        var before = P.TurnOn();
        P.Restore(before);
        using var r = Registry.CurrentUser.OpenSubKey($@"{_reg}\Policies\Explorer")!;
        Assert.Equal(145, r.GetValue("NoDriveTypeAutoRun"));
        Assert.Equal(1, r.GetValue("DisableThumbnailCache")); // остава, както е било
        Assert.Null(r.GetValue("NoThumbnailCache"));
    }

    [Fact]
    public void CacheCleaner_DeletesOnlyThumbAndIconCache()
    {
        Directory.CreateDirectory(_dir);
        foreach (var n in new[] { "thumbcache_96.db", "thumbcache_idx.db", "iconcache_32.db", "drug-fail.db", "ExplorerStartupLog.etl" })
            File.WriteAllText(Path.Combine(_dir, n), "пробно");
        var r = ThumbnailCacheCleaner.Clean(_dir);
        Assert.Equal(3, r.Deleted);
        Assert.True(File.Exists(Path.Combine(_dir, "drug-fail.db")));
        Assert.True(File.Exists(Path.Combine(_dir, "ExplorerStartupLog.etl")));
        Assert.False(File.Exists(Path.Combine(_dir, "thumbcache_96.db")));
    }

    [Fact]
    public void CacheCleaner_LockedFile_IsNotLost()
    {
        Directory.CreateDirectory(_dir);
        var f = Path.Combine(_dir, "thumbcache_256.db");
        File.WriteAllText(f, "пробно");
        using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var r = ThumbnailCacheCleaner.Clean(_dir);
            Assert.Equal(0, r.Deleted);
            Assert.Equal(1, r.ScheduledForReboot + r.Failed); // без админ права – Failed; с админ права – за рестарт
        }
    }
}
