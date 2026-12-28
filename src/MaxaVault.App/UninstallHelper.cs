using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using MaxaVault.App.Settings;
using MaxaVault.Cleanup;
using MaxaVault.Core.Driver;

namespace MaxaVault.App;

/// <summary>
/// Чисто деинсталиране (от 1.6.1). Деинсталаторът пуска „MaxaVault.exe --krai“: работещата програма от същата
/// папка се затваря сама, а ако не може – насила. При отворен контейнер НИЩО не се затваря (код 4).
/// </summary>
internal static class UninstallHelper
{
    public const int Ready = 0, ContainersOpen = 4, StillRunning = 5;

    // Името зависи от папката: преносимо копие другаде не се затваря.
    private static string EventName => @"Local\MaxaVault.Krai." + Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory.TrimEnd('\\').ToLowerInvariant())))[..16];

    private static EventWaitHandle? _signal;

    /// <summary>Работещата програма слуша за молбата да се затвори.</summary>
    public static void Listen(Application app, Action exit)
    {
        try
        {
            _signal = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
            ThreadPool.RegisterWaitForSingleObject(_signal, (_, _) => app.Dispatcher.BeginInvoke(() =>
            {
                if (!AnyMounted()) exit();
            }), null, Timeout.Infinite, executeOnlyOnce: false);
        }
        catch { /* без това деинсталаторът пак може да я спре */ }
    }

    public static int CloseRunning()
    {
        // Програмата не работи и драйверът не е наш – отворените дискове са на отделен VeraCrypt и не пречат.
        if (Others().Count == 0 && !DriverService.InstalledByUs) return Ready;
        if (AnyMounted()) return ContainersOpen;
        for (int i = 0; i < 20 && Others().Count > 0; i++)
        {
            // Повтаря се: програма, която тъкмо тръгва, още не слуша.
            if (i % 6 == 0 && EventWaitHandle.TryOpenExisting(EventName, out var h)) using (h) h.Set();
            Thread.Sleep(500);
        }
        if (Others().Count > 0)
        {
            if (AnyMounted()) return ContainersOpen;
            foreach (var p in Others())
                try { p.Kill(); p.WaitForExit(5000); } catch { }
        }
        return Others().Count == 0 ? Ready : StillRunning;
    }

    /// <summary>Връща настройките на Windows, които програмата е сменила, и маха своите настройки.</summary>
    public static void RestoreWindows()
    {
        if (AppSettings.IsPortable || !AppSettings.Exists) return;
        try
        {
            var s = AppSettings.Load();
            if (s.PagefileClearWasOnBefore is bool before) MaxaVault.Core.SystemSettings.PagefileSetting.System.Apply(false, before);
            if (s.ThumbPolicyBefore is { } thumb) new ThumbnailPolicy().Restore(thumb);
        }
        catch { return; } // настройките остават – в тях е записано какво да се върне
        try
        {
            File.Delete(AppSettings.FilePath);
            Directory.Delete(Path.GetDirectoryName(AppSettings.FilePath)!); // само ако е празна
        }
        catch { }
    }

    private static bool AnyMounted()
    {
        try { return VeraCryptDriver.IsAvailable && VeraCryptDriver.GetMounted().Count > 0; }
        catch { return true; } // няма сигурен отговор от драйвера – приема се, че има отворен
    }

    private static List<Process> Others()
    {
        string dir = AppContext.BaseDirectory.TrimEnd('\\') + "\\";
        return Process.GetProcesses().Where(p =>
        {
            if (p.Id == Environment.ProcessId || !p.ProcessName.StartsWith("MaxaVault", StringComparison.OrdinalIgnoreCase)) return false;
            try { return p.MainModule?.FileName.StartsWith(dir, StringComparison.OrdinalIgnoreCase) == true; }
            catch { return false; }
        }).ToList();
    }
}
