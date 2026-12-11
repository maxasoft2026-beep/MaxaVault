using System.Runtime.InteropServices;
using System.Text.Json;

namespace MaxaVault.Office;

public enum OfficeApp { Excel, Word, Other }

public enum SaveOutcome { Saved, NothingToSave, NeverSaved, Busy, ReadOnly, Failed }

/// <summary>Отворен файл от контейнера в Excel или Word (през COM, късно свързване).</summary>
public sealed class OfficeDocument(string path, OfficeApp app, object com)
{
    public string Path { get; } = path;
    public OfficeApp App { get; } = app;
    internal dynamic Com { get; } = com;

    // Excel връща тези, когато потребителят пише в клетка или има отворен диалог.
    private const int RPC_E_CALL_REJECTED = unchecked((int)0x80010001);
    private const int VBA_E_IGNORE = unchecked((int)0x800AC472);
    private const int RPC_E_SERVERCALL_RETRYLATER = unchecked((int)0x8001010A);

    internal static bool IsBusy(COMException ex) =>
        ex.HResult is RPC_E_CALL_REJECTED or VBA_E_IGNORE or RPC_E_SERVERCALL_RETRYLATER;

    /// <summary>
    /// Записва файла на мястото му в контейнера, като първо пази предишната версия (последните 3).
    /// Ако програмата е заета (пишете в клетка) – връща Busy и НЕ ви прекъсва.
    /// </summary>
    public SaveOutcome Save(bool keepVersions = true)
    {
        try
        {
            if ((bool)Com.ReadOnly) return SaveOutcome.ReadOnly;
            if ((bool)Com.Saved) return SaveOutcome.NothingToSave;
            if (string.IsNullOrEmpty((string)Com.Path)) return SaveOutcome.NeverSaved; // нов файл – не се автозаписва
            if (keepVersions) VersionStore.Snapshot(Path);
            Com.Save();
            return SaveOutcome.Saved;
        }
        catch (COMException ex) when (IsBusy(ex)) { return SaveOutcome.Busy; }
        catch (COMException) { return SaveOutcome.Failed; }
        catch (IOException) { return SaveOutcome.Failed; }
    }
}

/// <summary>Excel и Word: намиране на файловете от контейнера, автозапис, AutoRecover.</summary>
public static class OfficeAutomation
{
    /// <summary>Отворените файлове, които са на буквите на контейнерите.</summary>
    public static List<OfficeDocument> FindContainerDocuments(IReadOnlySet<char> letters)
    {
        var res = new List<OfficeDocument>();
        foreach (var (name, obj) in RunningObjects.All())
        {
            if (name.Length < 3 || name[1] != ':' || !letters.Contains(char.ToUpperInvariant(name[0]))) continue;
            var app = Detect(obj);
            if (app == OfficeApp.Other) continue;
            res.Add(new OfficeDocument(name, app, obj));
        }
        return res;
    }

    private static OfficeApp Detect(object obj)
    {
        try
        {
            string n = ((dynamic)obj).Application.Name;
            return n.Contains("Excel", StringComparison.OrdinalIgnoreCase) ? OfficeApp.Excel
                : n.Contains("Word", StringComparison.OrdinalIgnoreCase) ? OfficeApp.Word : OfficeApp.Other;
        }
        catch (COMException) { return OfficeApp.Other; }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return OfficeApp.Other; }
    }

    /// <summary>
    /// Запис при паника: всички файлове от контейнера в Excel/Word се записват и затварят за най-много
    /// <paramref name="limit"/> (по концепцията – 5 сек). Ако Excel е зает (пише се в клетка) – чака до 1 сек,
    /// после натиска Enter (изважда от клетката, без да губи написаното) и записва. Нови, никога
    /// незаписвани файлове се затварят без запис. Връща имената на файловете (за чистене на временните им копия).
    /// </summary>
    public static PanicSaveResult PanicSave(IReadOnlySet<char> letters, TimeSpan limit, bool save = true)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var res = new PanicSaveResult();
        foreach (var d in FindContainerDocuments(letters))
        {
            res.Names.Add(System.IO.Path.GetFileName(d.Path));
            if (sw.Elapsed >= limit) { res.TimedOut = true; break; }
            if (save)
            {
                var outcome = d.Save(keepVersions: false);
                if (outcome == SaveOutcome.Busy)
                {
                    var until = sw.Elapsed + TimeSpan.FromSeconds(1);
                    while (outcome == SaveOutcome.Busy && sw.Elapsed < until && sw.Elapsed < limit)
                    {
                        Thread.Sleep(150);
                        outcome = d.Save(keepVersions: false);
                    }
                    if (outcome == SaveOutcome.Busy && sw.Elapsed < limit)
                    {
                        PressEnterIn(d);
                        Thread.Sleep(200);
                        outcome = d.Save(keepVersions: false);
                    }
                }
                if (outcome == SaveOutcome.Saved) res.Saved++;
            }
            if (sw.Elapsed >= limit) { res.TimedOut = true; break; }
            try
            {
                // Без въпроси: незаписаното (и новите файлове) се губи – това е паника.
                if (d.App == OfficeApp.Excel) d.Com.Close(false);
                else d.Com.Close(0);
                res.Closed++;
            }
            catch (COMException) { /* ще бъде затворено насила с програмата */ }
        }
        return res;
    }

    /// <summary>Прозорците (HWND) на файловете от контейнера в Excel и Word – за замъгляването.</summary>
    public static List<IntPtr> ContainerWindows(IReadOnlySet<char> letters)
    {
        var res = new List<IntPtr>();
        foreach (var d in FindContainerDocuments(letters))
        {
            try
            {
                // Excel 2013+ и Word 2013+: всеки файл е в свой прозорец с Hwnd.
                foreach (dynamic w in d.Com.Windows) res.Add(new IntPtr((long)w.Hwnd));
            }
            catch (COMException) { }
            catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { }
        }
        return res.Distinct().ToList();
    }

    /// <summary>Изкарва Excel от режим „пише се в клетка“ – Enter запазва написаното.</summary>
    private static void PressEnterIn(OfficeDocument d)
    {
        try
        {
            var hwnd = new IntPtr((long)d.Com.Application.Hwnd);
            SetForegroundWindow(hwnd);
            Thread.Sleep(100);
            keybd_event(0x0D, 0, 0, UIntPtr.Zero);       // VK_RETURN надолу
            keybd_event(0x0D, 0, 0x0002, UIntPtr.Zero);  // нагоре
        }
        catch { }
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    /// <summary>Един кръг автозапис. Връща резултата за всеки файл.</summary>
    public static List<(string Path, SaveOutcome Outcome)> AutosaveRound(IReadOnlySet<char> letters) =>
        FindContainerDocuments(letters).Select(d => (d.Path, d.Save())).ToList();

    // ---------------- AutoRecover ----------------

    /// <summary>
    /// Excel: изключва AutoRecover САМО за файловете от контейнера (свойство на самия файл).
    /// Word няма такова за отделен файл – там интервалът на AutoRecover става 0, докато има отворен
    /// файл от контейнера, и се връща после. Старата стойност се пази във файл (stateFile), за да се
    /// върне дори ако помощникът е спрян.
    /// </summary>
    public static void EnforceAutoRecover(IReadOnlySet<char> letters, string stateFile)
    {
        var docs = FindContainerDocuments(letters);
        foreach (var d in docs.Where(d => d.App == OfficeApp.Excel))
        {
            try { if ((bool)d.Com.EnableAutoRecover) d.Com.EnableAutoRecover = false; }
            catch (COMException) { /* заето – следващия път */ }
        }

        var state = OfficeState.Load(stateFile);
        var word = docs.FirstOrDefault(d => d.App == OfficeApp.Word);
        if (word != null)
        {
            try
            {
                dynamic options = word.Com.Application.Options;
                int interval = options.SaveInterval;
                if (interval > 0)
                {
                    state.WordSaveIntervalBefore ??= interval;
                    state.Save(stateFile);
                    options.SaveInterval = 0;
                }
            }
            catch (COMException) { }
        }
        else if (state.WordSaveIntervalBefore is int before)
        {
            RestoreWord(before, stateFile, state);
        }
    }

    /// <summary>Връща интервала на AutoRecover на Word, ако Word е отворен (иначе – при следващия път).</summary>
    private static void RestoreWord(int before, string stateFile, OfficeState state)
    {
        try
        {
            var t = Type.GetTypeFromProgID("Word.Application");
            if (t == null || !IsRunning("WINWORD")) return;
            foreach (var (_, obj) in RunningObjects.All())
            {
                if (Detect(obj) != OfficeApp.Word) continue;
                ((dynamic)obj).Application.Options.SaveInterval = before;
                state.WordSaveIntervalBefore = null;
                state.Save(stateFile);
                return;
            }
        }
        catch (COMException) { }
    }

    private static bool IsRunning(string process) => System.Diagnostics.Process.GetProcessesByName(process).Length > 0;
}

public sealed class PanicSaveResult
{
    public int Saved { get; set; }
    public int Closed { get; set; }
    public bool TimedOut { get; set; }
    /// <summary>Имената на файловете (без пътя) – за временните копия на Office.</summary>
    public List<string> Names { get; } = [];
}

/// <summary>Малък файл със състоянието на помощника (без пароли и пътища).</summary>
public sealed class OfficeState
{
    public int? WordSaveIntervalBefore { get; set; }

    public static OfficeState Load(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<OfficeState>(File.ReadAllText(file)) ?? new() : new(); }
        catch { return new(); }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this));
    }
}
