using System.IO.Pipes;
using System.Text.Json;
using MaxaVault.Core.Driver;
using MaxaVault.Office;

namespace MaxaVault.OfficeHelper;

/// <summary>
/// Помощник за Excel и Word (без админ права, без прозорец, без логове):
/// – на 5 сек: AutoRecover изключен за файловете от контейнерите (Word – връща се после);
/// – на N мин: автозапис на файловете от контейнерите с последните 3 версии;
/// – команди по именована тръба от MaxaVault: „autosave“ (запиши сега), „exit“.
/// Излиза сам 30 сек след като няма отворени контейнери (след като върне AutoRecover на Word).
/// </summary>
public static class Program
{
    public static string PipeName => $"MaxaVault.OfficeHelper.{System.Diagnostics.Process.GetCurrentProcess().SessionId}";

    private static volatile bool _exit;
    private static readonly object Gate = new();

    [STAThread]
    public static int Main(string[] args)
    {
        using var single = new Mutex(true, @"Local\MaxaVault.OfficeHelper", out bool first);
        if (!first) return 0;

        var settings = HelperSettings.Load();
        var stateFile = Path.Combine(HelperSettings.Folder, "office_state.json");
        new Thread(PipeLoop) { IsBackground = true }.Start();
        var cacheThread = new Thread(WindowsCacheLoop) { IsBackground = true };
        cacheThread.SetApartmentState(ApartmentState.STA); // Shell.Application иска STA
        cacheThread.Start();

        var lastAutosave = DateTime.UtcNow;
        var lastSeenMounted = DateTime.UtcNow;
        while (!_exit)
        {
            Thread.Sleep(5000);
            settings = HelperSettings.Load();
            var letters = MountedLetters();
            if (letters.Count > 0) lastSeenMounted = DateTime.UtcNow;
            // Изходът се проверява ПРЕДИ работата с Office (обръщение към заседнал Excel не бива да го спира).
            if (letters.Count == 0 && DateTime.UtcNow - lastSeenMounted > TimeSpan.FromSeconds(30)) break;
            // Без контейнери Office не се пипа – освен ако трябва да се върне AutoRecover на Word.
            if (letters.Count == 0 && OfficeState.Load(stateFile).WordSaveIntervalBefore == null) continue;

            lock (Gate)
            {
                try
                {
                    if (settings.DisableOfficeAutoRecover) OfficeAutomation.EnforceAutoRecover(letters, stateFile);
                    if (settings.AutosaveEnabled && letters.Count > 0 &&
                        DateTime.UtcNow - lastAutosave >= TimeSpan.FromMinutes(Math.Max(1, settings.AutosaveIntervalMinutes)))
                    {
                        // Busy (пишете в клетка) – файлът се пропуска и се опитва при следващия кръг.
                        OfficeAutomation.AutosaveRound(letters);
                        lastAutosave = DateTime.UtcNow;
                    }
                }
                catch (Exception) { /* без логове; следващият кръг опитва отново */ }
            }
        }

        // Накрая: AutoRecover на Word се връща (ако има какво) – най-много 10 сек, после изход във всеки случай.
        if (OfficeState.Load(stateFile).WordSaveIntervalBefore != null)
        {
            var t = new Thread(() => { try { OfficeAutomation.EnforceAutoRecover(new HashSet<char>(), stateFile); } catch { } })
                { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(TimeSpan.FromSeconds(10));
        }
        Environment.Exit(0);
        return 0;
    }

    private static HashSet<char> MountedLetters() => VeraCryptDriver.GetMounted().Select(m => m.Letter).ToHashSet();

    /// <summary>
    /// Готовият списък с прозорците за замъгляване – обновява се всяка секунда, за да може
    /// замъгляването да е мигновено (търсенето на програмите с файлове от контейнера отнема време).
    /// </summary>
    private static volatile string _windowsCache = "ok ";

    private static void WindowsCacheLoop()
    {
        while (!_exit)
        {
            try
            {
                var letters = MountedLetters();
                _windowsCache = letters.Count == 0 ? "ok " : Panic.Windows(letters);
            }
            catch { }
            Thread.Sleep(1000);
        }
    }

    /// <summary>Команди от MaxaVault. Отговор: „ok N“ (брой записани) или „err“.</summary>
    private static void PipeLoop()
    {
        while (!_exit)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1);
                pipe.WaitForConnection();
                using var reader = new StreamReader(pipe);
                using var writer = new StreamWriter(pipe) { AutoFlush = true };
                var cmd = reader.ReadLine();
                switch (cmd)
                {
                    case "autosave":
                        int n;
                        lock (Gate) n = OfficeAutomation.AutosaveRound(MountedLetters()).Count(r => r.Outcome == SaveOutcome.Saved);
                        writer.WriteLine($"ok {n}");
                        break;
                    case { } c when c.StartsWith("panic"):
                        // „panic 1 5000“ = със запис, лимит 5000 мс; „panic 0 0“ = без запис.
                        var parts = c.Split(' ');
                        bool save = parts.Length > 1 && parts[1] == "1";
                        int ms = parts.Length > 2 && int.TryParse(parts[2], out var x) ? x : 5000;
                        lock (Gate) writer.WriteLine(Panic.Run(MountedLetters(), save, TimeSpan.FromMilliseconds(ms)));
                        break;
                    case "windows":
                        writer.WriteLine(_windowsCache); // веднага, от готовия списък
                        break;
                    case "exit":
                        _exit = true;
                        writer.WriteLine("ok");
                        break;
                    default:
                        writer.WriteLine("ok"); // ping
                        break;
                }
            }
            catch (Exception) { /* прекъсната връзка – чакаме следващата команда */ }
        }
    }
}

/// <summary>Само нужните настройки от settings.json на MaxaVault (същото място).</summary>
internal sealed class HelperSettings
{
    public bool AutosaveEnabled { get; set; } = true;
    public int AutosaveIntervalMinutes { get; set; } = 2;
    public bool DisableOfficeAutoRecover { get; set; } = true;

    public static string Folder =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt"))
            ? AppContext.BaseDirectory
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MaxaVault");

    public static HelperSettings Load()
    {
        try
        {
            var f = Path.Combine(Folder, "settings.json");
            return File.Exists(f) ? JsonSerializer.Deserialize<HelperSettings>(File.ReadAllText(f)) ?? new() : new();
        }
        catch { return new(); }
    }
}
