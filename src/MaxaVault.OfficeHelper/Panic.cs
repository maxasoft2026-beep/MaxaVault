using System.Diagnostics;
using System.Runtime.InteropServices;
using MaxaVault.Core.Driver;
using MaxaVault.Office;

namespace MaxaVault.OfficeHelper;

/// <summary>
/// Частта от паниката, която трябва да е в сесията на потребителя (без админ права):
/// 1) запис и затваряне на файловете от контейнера в Excel/Word (до лимита, 5 сек);
/// 2) опит с Ctrl+S в другите програми с файлове от контейнера (без гаранция);
/// 3) затваряне на прозорците на Explorer, които показват контейнера.
/// Принудителното затваряне на програмите и на контейнерите прави MaxaVault след това.
/// </summary>
internal static class Panic
{
    /// <summary>Отговор: „ok записани затворени|име1|име2…“.</summary>
    public static string Run(HashSet<char> letters, bool save, TimeSpan limit)
    {
        var sw = Stopwatch.StartNew();
        var office = OfficeAutomation.PanicSave(letters, limit, save);

        if (save && sw.Elapsed < limit)
        {
            var others = FileUsers.Find(letters)
                .Where(u => !u.AppName.Contains("Excel", StringComparison.OrdinalIgnoreCase)
                         && !u.AppName.Contains("Word", StringComparison.OrdinalIgnoreCase));
            foreach (var u in others)
            {
                if (sw.Elapsed >= limit) break;
                try
                {
                    using var p = Process.GetProcessById(u.Pid);
                    if (p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase) || p.MainWindowHandle == IntPtr.Zero) continue;
                    SetForegroundWindow(p.MainWindowHandle);
                    Thread.Sleep(120);
                    keybd_event(0x11, 0, 0, UIntPtr.Zero);      // Ctrl
                    keybd_event(0x53, 0, 0, UIntPtr.Zero);      // S
                    keybd_event(0x53, 0, 2, UIntPtr.Zero);
                    keybd_event(0x11, 0, 2, UIntPtr.Zero);
                    Thread.Sleep(300);
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
        }

        CloseExplorerWindows(letters);
        return $"ok {office.Saved} {office.Closed}|{string.Join("|", office.Names)}";
    }

    /// <summary>
    /// Прозорците с файлове от контейнера (за замъгляването): Excel/Word, Explorer към контейнера,
    /// главните прозорци на другите програми с отворени файлове от контейнера. Отговор: „ok h1|h2|…“.
    /// </summary>
    public static string Windows(HashSet<char> letters)
    {
        var list = new List<IntPtr>(OfficeAutomation.ContainerWindows(letters));
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
            foreach (dynamic w in shell.Windows())
            {
                try
                {
                    string path = w.Document.Folder.Self.Path;
                    if (path.Length >= 2 && path[1] == ':' && letters.Contains(char.ToUpperInvariant(path[0])))
                        list.Add(new IntPtr((long)w.HWND));
                }
                catch { }
            }
        }
        catch (COMException) { }

        foreach (var u in FileUsers.Find(letters))
        {
            try
            {
                using var p = Process.GetProcessById(u.Pid);
                if (p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) continue;
                if (p.ProcessName.Equals("EXCEL", StringComparison.OrdinalIgnoreCase) || p.ProcessName.Equals("WINWORD", StringComparison.OrdinalIgnoreCase)) continue;
                if (p.MainWindowHandle != IntPtr.Zero) list.Add(p.MainWindowHandle);
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
        }
        return "ok " + string.Join("|", list.Distinct().Select(h => h.ToInt64()));
    }

    /// <summary>Затваря прозорците на Explorer, които са на диска на контейнер.</summary>
    private static void CloseExplorerWindows(HashSet<char> letters)
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true)!)!;
            foreach (dynamic w in shell.Windows())
            {
                try
                {
                    string path = w.Document.Folder.Self.Path;
                    if (path.Length >= 2 && path[1] == ':' && letters.Contains(char.ToUpperInvariant(path[0]))) w.Quit();
                }
                catch { /* не е папка (напр. Internet Explorer) */ }
            }
        }
        catch (COMException) { }
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
}
