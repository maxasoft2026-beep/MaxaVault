using System.Windows.Threading;
using MaxaVault.Cleanup;
using MaxaVault.Core.Driver;

namespace MaxaVault.App;

/// <summary>
/// Автоматично почистване на следите (ако е включено в „Настройки“ → „Сигурност“):
/// докато има отворен контейнер – на всеки 20 сек; след затваряне – веднага и още веднъж след 15 сек
/// (Excel/Word записват „Последни“ и при излизане); при изход от програмата.
/// Буквите на тази сесия се помнят само в паметта.
/// </summary>
public static class TraceGuard
{
    private static readonly HashSet<char> SessionLetters = [];
    private static readonly HashSet<uint> SessionSerials = [];
    private static readonly object Gate = new();
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(20) };
    private static bool _started;

    public static void Start()
    {
        if (_started) return;
        _started = true;
        Timer.Tick += (_, _) =>
        {
            var mounted = VeraCryptDriver.GetMounted();
            foreach (var m in mounted) Note(m.Letter);
            if (mounted.Count > 0) CleanInBackground();
        };
        Timer.Start();
    }

    public static void Note(char letter)
    {
        letter = char.ToUpperInvariant(letter);
        uint? serial = TraceContext.SerialOf(letter); // само докато е монтиран
        lock (Gate)
        {
            SessionLetters.Add(letter);
            if (serial is { } s && s != 0) SessionSerials.Add(s);
        }
    }

    /// <summary>След затваряне на контейнер(и): сега и след 15 сек.</summary>
    public static void AfterDismount()
    {
        CleanInBackground();
        var later = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        later.Tick += (_, _) => { later.Stop(); CleanInBackground(); };
        later.Start();
    }

    /// <summary>При изключване на Windows / изход – синхронно, за да завърши преди края.</summary>
    public static void CleanNow()
    {
        if (!App.Settings.CleanTraces) return;
        var ctx = Context();
        if (ctx.Letters.Count == 0) return;
        lock (Gate) TraceCleaner.ForWindows().Clean(ctx);
    }

    private static void CleanInBackground()
    {
        if (!App.Settings.CleanTraces) return;
        var ctx = Context();
        if (ctx.Letters.Count == 0) return;
        Task.Run(() => { lock (Gate) TraceCleaner.ForWindows().Clean(ctx); });
    }

    private static TraceContext Context()
    {
        var mounted = VeraCryptDriver.GetMounted().Select(m => m.Letter).ToHashSet();
        HashSet<char> letters;
        HashSet<uint> serials;
        lock (Gate) { letters = [.. SessionLetters, .. mounted]; serials = [.. SessionSerials]; }
        // Никога букви, които в момента са на друг диск или мрежова връзка.
        var busyOther = VeraCryptDriver.UsedLetters();
        busyOther.ExceptWith(mounted);
        letters.ExceptWith(busyOther);
        return new TraceContext { Letters = letters, MountedNow = mounted, VolumeSerials = serials };
    }

    /// <summary>
    /// За ръчното „Покажи следите“: буквите от тази сесия + всички, които VeraCrypt някога е ползвал тук.
    /// </summary>
    public static TraceContext WideContext()
    {
        var ctx = Context();
        var letters = new HashSet<char>(ctx.Letters);
        // Буквите от миналото – само ако СЕГА не са на друг диск или мрежова връзка
        // (напр. Z: на NAS-а: записите за файлове от NAS-а не са следи от контейнер).
        var busyOther = VeraCryptDriver.UsedLetters();
        busyOther.ExceptWith(ctx.MountedNow);
        foreach (var l in MountPointsSource.LettersEverUsed())
            if (!busyOther.Contains(l)) letters.Add(l);
        letters.ExceptWith(['A', 'B', 'C']);
        return new TraceContext { Letters = letters, MountedNow = ctx.MountedNow, VolumeSerials = ctx.VolumeSerials };
    }
}
