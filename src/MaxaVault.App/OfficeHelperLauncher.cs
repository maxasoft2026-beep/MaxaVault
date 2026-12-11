using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace MaxaVault.App;

/// <summary>
/// Пуска MaxaVault.OfficeHelper.exe с правата на обикновения потребител (като Explorer),
/// защото от програма с админ права Excel и Word не се виждат. Помощникът излиза сам,
/// когато няма отворени контейнери.
/// </summary>
public static class OfficeHelperLauncher
{
    private static string ExePath => Path.Combine(AppContext.BaseDirectory, "MaxaVault.OfficeHelper.exe");
    private static string PipeName => $"MaxaVault.OfficeHelper.{Process.GetCurrentProcess().SessionId}";

    public static bool IsRunning => Process.GetProcessesByName("MaxaVault.OfficeHelper").Length > 0;

    public static void EnsureRunning()
    {
        if (IsRunning || !File.Exists(ExePath)) return;
        try
        {
            if (App.IsAdmin) StartUnelevated(ExePath);
            else Process.Start(new ProcessStartInfo(ExePath) { UseShellExecute = false, CreateNoWindow = true });
        }
        catch (Win32Exception) { /* без помощник – автозаписът няма да работи, но всичко друго работи */ }
    }

    /// <summary>Команда към помощника (напр. „autosave“). Връща отговора или null.</summary>
    public static string? Send(string command, int timeoutMs = 6000)
    {
        // Помощникът затваря тръбата веднага след отговора – затова отговорът се взима преди
        // затварянето, а всяка грешка (и при затварянето) се поглъща. Никога не хвърля.
        string? reply = null;
        NamedPipeClientStream? pipe = null;
        try
        {
            pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut);
            pipe.Connect(Math.Min(timeoutMs, 1500));
            var bytes = System.Text.Encoding.UTF8.GetBytes(command + "\n");
            pipe.Write(bytes, 0, bytes.Length);
            pipe.Flush();
            var r = new StreamReader(pipe, System.Text.Encoding.UTF8, false, 1024, leaveOpen: true);
            var t = Task.Run(r.ReadLine);
            if (t.Wait(timeoutMs)) reply = t.Result;
        }
        catch (Exception) { /* без помощник/прекъсната връзка – връщаме каквото има */ }
        finally
        {
            try { pipe?.Dispose(); } catch { }
        }
        return reply;
    }

    // ---------------- Пускане без админ права (с токена на Explorer) ----------------

    private static void StartUnelevated(string exe)
    {
        IntPtr shell = GetShellWindow();
        if (shell == IntPtr.Zero) throw new Win32Exception("Няма Explorer.");
        GetWindowThreadProcessId(shell, out uint pid);
        IntPtr proc = OpenProcess(0x0400 /* PROCESS_QUERY_INFORMATION */, false, pid);
        if (proc == IntPtr.Zero) throw new Win32Exception();
        IntPtr token = IntPtr.Zero, dup = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(proc, 0x0002 /* TOKEN_DUPLICATE */, out token)) throw new Win32Exception();
            const uint access = 0x0001 | 0x0002 | 0x0008 | 0x0080 | 0x0100; // assign primary, duplicate, query, adjust default, adjust sessionid
            if (!DuplicateTokenEx(token, access, IntPtr.Zero, 2 /* SecurityImpersonation */, 1 /* TokenPrimary */, out dup))
                throw new Win32Exception();
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>() };
            if (!CreateProcessWithTokenW(dup, 0, exe, null, 0x08000000 /* CREATE_NO_WINDOW */, IntPtr.Zero,
                    Path.GetDirectoryName(exe), ref si, out var pi))
                throw new Win32Exception();
            CloseHandle(pi.hProcess);
            CloseHandle(pi.hThread);
        }
        finally
        {
            if (dup != IntPtr.Zero) CloseHandle(dup);
            if (token != IntPtr.Zero) CloseHandle(token);
            CloseHandle(proc);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb; public string? lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attrs, int level, int type, out IntPtr newToken);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessWithTokenW(IntPtr token, int logonFlags, string app, string? cmd, uint flags,
        IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
}
