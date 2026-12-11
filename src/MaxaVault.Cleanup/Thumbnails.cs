using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MaxaVault.Cleanup;

/// <summary>Какво е било ПРЕДИ MaxaVault – за да се върне точно така.</summary>
public sealed class ThumbnailPolicyBefore
{
    public bool KeyExisted { get; set; }
    public int? NoThumbnailCache { get; set; }
    public int? DisableThumbnailCache { get; set; }
}

/// <summary>
/// Предпазване: докато има отворен контейнер, Windows НЕ записва миниатюри в кеша
/// (политиките NoThumbnailCache и DisableThumbnailCache в HKCU\...\Policies\Explorer).
/// Миниатюрите пак се виждат. Проверено (28.11.2026): нов процес спазва настройката веднага,
/// а работещият Explorer – след съобщението WM_SETTINGCHANGE „Policy“ (без рестарт).
/// Ключът е защитен – иска админ права. После всичко се връща както е било.
/// </summary>
public sealed class ThumbnailPolicy(RegistryKey? root = null,
    string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer")
{
    private readonly RegistryKey _root = root ?? Registry.CurrentUser;
    private const string NoCache = "NoThumbnailCache", DisableCache = "DisableThumbnailCache";

    public bool IsOn
    {
        get
        {
            using var k = _root.OpenSubKey(keyPath);
            return k?.GetValue(NoCache) is int v && v != 0;
        }
    }

    /// <summary>Включва и връща какво е било преди (за запазване).</summary>
    public ThumbnailPolicyBefore TurnOn()
    {
        var before = new ThumbnailPolicyBefore();
        using (var k = _root.OpenSubKey(keyPath))
        {
            before.KeyExisted = k != null;
            before.NoThumbnailCache = k?.GetValue(NoCache) as int?;
            before.DisableThumbnailCache = k?.GetValue(DisableCache) as int?;
        }
        using (var w = _root.CreateSubKey(keyPath, writable: true))
        {
            w.SetValue(NoCache, 1, RegistryValueKind.DWord);
            w.SetValue(DisableCache, 1, RegistryValueKind.DWord);
        }
        NotifyPolicyChanged();
        return before;
    }

    /// <summary>Връща точно предишното състояние (стойности и дали ключът е съществувал).</summary>
    public void Restore(ThumbnailPolicyBefore before)
    {
        using (var w = _root.OpenSubKey(keyPath, writable: true))
        {
            if (w != null)
            {
                SetOrDelete(w, NoCache, before.NoThumbnailCache);
                SetOrDelete(w, DisableCache, before.DisableThumbnailCache);
            }
        }
        if (!before.KeyExisted)
        {
            using var k = _root.OpenSubKey(keyPath);
            if (k != null && k.ValueCount == 0 && k.SubKeyCount == 0)
            {
                k.Close();
                _root.DeleteSubKey(keyPath, throwOnMissingSubKey: false);
            }
        }
        NotifyPolicyChanged();
    }

    private static void SetOrDelete(RegistryKey k, string name, int? value)
    {
        if (value is int v) k.SetValue(name, v, RegistryValueKind.DWord);
        else k.DeleteValue(name, throwOnMissingValue: false);
    }

    /// <summary>Казва на Explorer и другите програми, че политиките са сменени.</summary>
    public static void NotifyPolicyChanged() =>
        SendMessageTimeout(new IntPtr(0xFFFF), 0x001A /* WM_SETTINGCHANGE */, IntPtr.Zero, "Policy", 2 /* ABORTIFHUNG */, 3000, out _);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, string l, int flags, int timeout, out IntPtr result);
}

/// <summary>
/// Почистване (резерва): изтрива ЦЕЛИЯ кеш на миниатюрите и иконите на Windows
/// (thumbcache_*.db, iconcache_*.db – Windows си го прави наново). Файловете, които Explorer
/// държи, се маркират за изтриване при следващото пускане на Windows (иска админ права).
/// На SSD изтриването не е гарантирано – затова предпазването е по-важното.
/// </summary>
public static class ThumbnailCacheCleaner
{
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Explorer");

    public sealed record Result(int Deleted, int ScheduledForReboot, int Failed);

    public static Result Clean(string? folder = null)
    {
        folder ??= DefaultFolder;
        int deleted = 0, scheduled = 0, failed = 0;
        if (!Directory.Exists(folder)) return new Result(0, 0, 0);
        foreach (var f in Directory.EnumerateFiles(folder, "*.db")
                     .Where(p => { var n = Path.GetFileName(p); return n.StartsWith("thumbcache_", StringComparison.OrdinalIgnoreCase)
                                                                    || n.StartsWith("iconcache_", StringComparison.OrdinalIgnoreCase); }).ToList())
        {
            try { File.Delete(f); deleted++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (MoveFileEx(f, null, 0x4 /* MOVEFILE_DELAY_UNTIL_REBOOT */)) scheduled++;
                else failed++;
            }
        }
        return new Result(deleted, scheduled, failed);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool MoveFileEx(string existing, string? newName, int flags);
}
