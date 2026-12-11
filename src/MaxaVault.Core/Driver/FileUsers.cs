using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace MaxaVault.Core.Driver;

/// <summary>Програма, която държи отворен файл от контейнера.</summary>
public sealed record FileUser(int Pid, string AppName, DateTime StartTime);

/// <summary>
/// Кои програми държат отворени файлове от контейнерите – чрез Restart Manager на Windows
/// (същото, което ползва инсталаторът на Windows). Прегледват се файловете на дисковете на контейнерите.
/// </summary>
public static class FileUsers
{
    /// <summary>Най-много толкова файла се проверяват на диск (за да е бързо при паника).</summary>
    public const int MaxFilesPerDrive = 20000;

    public static List<FileUser> Find(IEnumerable<char> letters, int maxFiles = MaxFilesPerDrive)
    {
        var files = new List<string>();
        foreach (var l in letters)
        {
            try
            {
                var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
                files.AddRange(Directory.EnumerateFiles($"{l}:\\", "*", opts).Take(maxFiles));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return files.Count == 0 ? [] : Query(files);
    }

    private static List<FileUser> Query(List<string> files)
    {
        var res = new List<FileUser>();
        if (RmStartSession(out uint session, 0, Guid.NewGuid().ToString("N")) != 0) return res;
        try
        {
            // На части, за да не е огромна една заявка.
            foreach (var chunk in files.Chunk(500))
                if (RmRegisterResources(session, (uint)chunk.Length, chunk, 0, null, 0, null) != 0) return res;

            uint needed = 0, count = 0;
            int hr = RmGetList(session, out needed, ref count, null, out _);
            if (hr != 0 && hr != 234 /* ERROR_MORE_DATA */) return res;
            if (needed == 0) return res;
            var arr = new RM_PROCESS_INFO[needed];
            count = needed;
            if (RmGetList(session, out needed, ref count, arr, out _) != 0) return res;
            foreach (var p in arr.Take((int)count))
            {
                long ft = ((long)p.Process.ProcessStartTime.dwHighDateTime << 32) | (uint)p.Process.ProcessStartTime.dwLowDateTime;
                res.Add(new FileUser(p.Process.dwProcessId, p.strAppName, DateTime.FromFileTime(ft)));
            }
            return res;
        }
        finally { RmEndSession(session); }
    }

    /// <summary>
    /// Затваря насила програмите, които държат файлове от контейнера. Explorer, MaxaVault и системата
    /// не се пипат (прозорците на Explorer се затварят отделно). Проверява и времето на стартиране,
    /// за да не убие друг процес със същия номер. Връща колко са затворени.
    /// </summary>
    public static int KillAll(IEnumerable<FileUser> users)
    {
        var protectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "explorer", "MaxaVault", "MaxaVault.OfficeHelper", "System", "svchost", "csrss", "wininit", "services", "lsass", "SearchIndexer", "MsMpEng" };
        int me = Environment.ProcessId, killed = 0;
        foreach (var u in users)
        {
            if (u.Pid == me || u.Pid <= 4) continue;
            try
            {
                using var p = Process.GetProcessById(u.Pid);
                if (protectedNames.Contains(p.ProcessName)) continue;
                if (Math.Abs((p.StartTime - u.StartTime).TotalSeconds) > 2) continue;
                p.Kill(entireProcessTree: false);
                p.WaitForExit(2000);
                killed++;
            }
            catch (ArgumentException) { }          // вече е излязла
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
        return killed;
    }

    // ---------------- Restart Manager ----------------

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS { public int dwProcessId; public FILETIME ProcessStartTime; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string strServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint session, int flags, string key);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint session);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint nFiles, string[] files, uint nApps,
        RM_UNIQUE_PROCESS[]? apps, uint nServices, string[]? services);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] RM_PROCESS_INFO[]? info, out uint reasons);
}
