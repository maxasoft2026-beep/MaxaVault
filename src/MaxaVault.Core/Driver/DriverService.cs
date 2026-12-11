using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace MaxaVault.Core.Driver;

public enum DriverSetupResult
{
    Ok,
    /// <summary>Драйверът вече е зареден/инсталиран (напр. от отделен VeraCrypt) – не го пипаме.</summary>
    AlreadyPresent,
    /// <summary>Файлът до програмата липсва или контролната му сума не е на известния драйвер.</summary>
    BadDriverFile,
    /// <summary>Има отворени контейнери – драйверът не може да се махне.</summary>
    VolumesMounted,
    /// <summary>Драйверът не е наш (не е сложен от MaxaVault) – не го пипаме.</summary>
    NotOurs,
    Failed,
}

/// <summary>
/// Драйверът на VeraCrypt (veracrypt.sys, подписан от Microsoft) за MaxaVault:
/// • преносим режим – временно зареждане от папката на програмата и махане при изход;
/// • инсталатор – постоянна инсталация (само ако на компютъра няма VeraCrypt) и деинсталиране
///   (само ако драйверът е сложен от MaxaVault).
/// Името на услугата е „veracrypt“ – както при самия VeraCrypt (съвместимост).
/// </summary>
public static class DriverService
{
    public const string ServiceName = "veracrypt";
    public const string DriverVersionText = "1.26.31";

    /// <summary>SHA-256 на veracrypt.sys 1.26.31 (x64, подпис „Microsoft Windows Hardware Compatibility Publisher“).</summary>
    public const string KnownSha256 = "7745B5194E5B4659CF3F8DD57096A18EE4C810899DAD69081168D43E3683501E";

    private const string MarkerKey = @"SOFTWARE\MaxaVault";
    private const string MarkerValue = "InstalledDriver";

    /// <summary>true – ако в тази сесия MaxaVault е заредил драйвера временно (и трябва да го махне).</summary>
    public static bool LoadedTemporarily { get; private set; }
    private static bool _createdService;

    public static string BundledPath(string baseDir) => Path.Combine(baseDir, "driver", "veracrypt.sys");

    public static bool VerifyFile(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(fs)) == KnownSha256;
        }
        catch { return false; }
    }

    // ---------------- Преносим режим ----------------

    /// <summary>Зарежда драйвера от папката на програмата (нужни са админ права). Нищо не прави, ако вече е зареден.</summary>
    public static DriverSetupResult LoadTemporary(string baseDir)
    {
        if (VeraCryptDriver.IsAvailable) return DriverSetupResult.AlreadyPresent;
        var sys = BundledPath(baseDir);
        if (!VerifyFile(sys)) return DriverSetupResult.BadDriverFile;

        using var scm = OpenSCManager(null, null, SC_MANAGER_ALL_ACCESS);
        if (scm.IsInvalid) return DriverSetupResult.Failed;

        var svc = OpenService(scm, ServiceName, SERVICE_ALL_ACCESS);
        bool created = false;
        if (svc.IsInvalid)
        {
            svc.Dispose();
            svc = CreateService(scm, ServiceName, ServiceName, SERVICE_ALL_ACCESS, SERVICE_KERNEL_DRIVER,
                SERVICE_DEMAND_START, SERVICE_ERROR_NORMAL, sys, null, IntPtr.Zero, null, null, null);
            if (svc.IsInvalid) return DriverSetupResult.Failed;
            created = true;
        }
        using (svc)
        {
            if (!StartService(svc, 0, IntPtr.Zero) && Marshal.GetLastWin32Error() != ERROR_SERVICE_ALREADY_RUNNING)
            {
                if (created) DeleteService(svc);
                return DriverSetupResult.Failed;
            }
        }
        // Драйверът създава \\.\VeraCrypt малко след старта.
        for (int i = 0; i < 50 && !VeraCryptDriver.IsAvailable; i++) Thread.Sleep(100);
        if (!VeraCryptDriver.IsAvailable) return DriverSetupResult.Failed;
        LoadedTemporarily = true;
        _createdService = created;
        return DriverSetupResult.Ok;
    }

    /// <summary>Маха временно заредения драйвер (само ако е зареден от MaxaVault в тази сесия и няма отворени контейнери).</summary>
    public static DriverSetupResult UnloadTemporary()
    {
        if (!LoadedTemporarily) return DriverSetupResult.NotOurs;
        if (VeraCryptDriver.GetMounted().Count > 0) return DriverSetupResult.VolumesMounted;
        var r = StopAndDelete(delete: _createdService);
        if (r == DriverSetupResult.Ok) LoadedTemporarily = false;
        return r;
    }

    // ---------------- Инсталатор ----------------

    /// <summary>
    /// Постоянна инсталация (вика се от инсталатора: MaxaVault.exe --install-driver).
    /// Ако услугата „veracrypt“ вече съществува (отделен VeraCrypt) – не я пипа.
    /// </summary>
    public static DriverSetupResult Install(string baseDir)
    {
        var src = BundledPath(baseDir);
        if (!VerifyFile(src)) return DriverSetupResult.BadDriverFile;

        using var scm = OpenSCManager(null, null, SC_MANAGER_ALL_ACCESS);
        if (scm.IsInvalid) return DriverSetupResult.Failed;
        using (var existing = OpenService(scm, ServiceName, SERVICE_QUERY_STATUS))
            if (!existing.IsInvalid) return DriverSetupResult.AlreadyPresent;

        var dst = Path.Combine(Environment.SystemDirectory, "drivers", "veracrypt.sys");
        if (File.Exists(dst) && !VerifyFile(dst)) return DriverSetupResult.AlreadyPresent; // чужд файл – не го презаписваме
        File.Copy(src, dst, overwrite: true);

        using var svc = CreateService(scm, ServiceName, ServiceName, SERVICE_ALL_ACCESS, SERVICE_KERNEL_DRIVER,
            SERVICE_SYSTEM_START, SERVICE_ERROR_NORMAL, @"System32\drivers\veracrypt.sys", null, IntPtr.Zero, null, null, null);
        if (svc.IsInvalid) { TryDelete(dst); return DriverSetupResult.Failed; }

        using (var k = Registry.LocalMachine.CreateSubKey(MarkerKey))
            k.SetValue(MarkerValue, 1, RegistryValueKind.DWord);

        if (!StartService(svc, 0, IntPtr.Zero) && Marshal.GetLastWin32Error() != ERROR_SERVICE_ALREADY_RUNNING)
            return DriverSetupResult.Failed; // услугата е създадена – ще тръгне след рестарт
        return DriverSetupResult.Ok;
    }

    public static bool InstalledByUs
    {
        get
        {
            using var k = Registry.LocalMachine.OpenSubKey(MarkerKey);
            return k?.GetValue(MarkerValue) is int v && v == 1;
        }
    }

    /// <summary>Деинсталиране (MaxaVault.exe --uninstall-driver): само драйвер, сложен от MaxaVault.</summary>
    public static DriverSetupResult Uninstall()
    {
        if (!InstalledByUs) return DriverSetupResult.NotOurs;
        if (VeraCryptDriver.IsAvailable && VeraCryptDriver.GetMounted().Count > 0) return DriverSetupResult.VolumesMounted;
        var r = StopAndDelete(delete: true);
        if (r != DriverSetupResult.Ok) return r;
        var dst = Path.Combine(Environment.SystemDirectory, "drivers", "veracrypt.sys");
        if (VerifyFile(dst)) TryDelete(dst);
        Registry.LocalMachine.DeleteSubKeyTree(MarkerKey, throwOnMissingSubKey: false);
        return DriverSetupResult.Ok;
    }

    // ---------------- Общи ----------------

    private static DriverSetupResult StopAndDelete(bool delete)
    {
        using var scm = OpenSCManager(null, null, SC_MANAGER_ALL_ACCESS);
        if (scm.IsInvalid) return DriverSetupResult.Failed;
        using var svc = OpenService(scm, ServiceName, SERVICE_ALL_ACCESS);
        if (svc.IsInvalid) return DriverSetupResult.Ok;

        var st = new SERVICE_STATUS();
        if (!ControlService(svc, SERVICE_CONTROL_STOP, ref st))
        {
            int e = Marshal.GetLastWin32Error();
            if (e != ERROR_SERVICE_NOT_ACTIVE) return DriverSetupResult.Failed;
        }
        for (int i = 0; i < 50; i++)
        {
            if (QueryServiceStatus(svc, ref st) && st.dwCurrentState == SERVICE_STOPPED) break;
            Thread.Sleep(100);
        }
        if (delete && !DeleteService(svc) && Marshal.GetLastWin32Error() != ERROR_SERVICE_MARKED_FOR_DELETE)
            return DriverSetupResult.Failed;
        return DriverSetupResult.Ok;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }

    public static string Describe(DriverSetupResult r) => r switch
    {
        DriverSetupResult.Ok => "OK",
        DriverSetupResult.AlreadyPresent => "already present",
        DriverSetupResult.BadDriverFile => "driver file missing or modified",
        DriverSetupResult.VolumesMounted => "containers are open",
        DriverSetupResult.NotOurs => "not installed by MaxaVault",
        _ => new Win32Exception(Marshal.GetLastWin32Error()).Message,
    };

    // ---------------- Win32 ----------------

    private const uint SC_MANAGER_ALL_ACCESS = 0xF003F, SERVICE_ALL_ACCESS = 0xF01FF, SERVICE_QUERY_STATUS = 0x0004;
    private const uint SERVICE_KERNEL_DRIVER = 1, SERVICE_SYSTEM_START = 1, SERVICE_DEMAND_START = 3, SERVICE_ERROR_NORMAL = 1;
    private const uint SERVICE_CONTROL_STOP = 1, SERVICE_STOPPED = 1;
    private const int ERROR_SERVICE_ALREADY_RUNNING = 1056, ERROR_SERVICE_NOT_ACTIVE = 1062, ERROR_SERVICE_MARKED_FOR_DELETE = 1072;

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType, dwCurrentState, dwControlsAccepted, dwWin32ExitCode,
            dwServiceSpecificExitCode, dwCheckPoint, dwWaitHint;
    }

    private sealed class ScHandle : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid
    {
        public ScHandle() : base(true) { }
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ScHandle OpenSCManager(string? machine, string? db, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ScHandle OpenService(ScHandle scm, string name, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ScHandle CreateService(ScHandle scm, string name, string display, uint access, uint type,
        uint start, uint error, string path, string? group, IntPtr tag, string? deps, string? user, string? pw);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool StartService(ScHandle svc, int argc, IntPtr argv);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool ControlService(ScHandle svc, uint control, ref SERVICE_STATUS st);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(ScHandle svc, ref SERVICE_STATUS st);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DeleteService(ScHandle svc);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr h);
}
