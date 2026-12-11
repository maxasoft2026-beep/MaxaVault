namespace MaxaVault.Cleanup;

/// <summary>
/// Почистване на следите от контейнерите в Windows. Работи на два етапа:
/// <see cref="Plan"/> – само намира и връща списък („на сухо“, нищо не се пипа);
/// <see cref="Execute"/> – маха точно намереното. Пипат се САМО записи, които сочат буквите
/// на контейнерите (или са на драйвера на VeraCrypt); всичко останало остава.
/// </summary>
public sealed class TraceCleaner(IEnumerable<ITraceSource> sources)
{
    /// <summary>Всички източници за истинския Windows.</summary>
    public static TraceCleaner ForWindows() => new(
    [
        new OfficeMruSource(),
        new RecentLinksSource(),
        new ExplorerMruSource(),
        new DialogMruSource(),
        new ShellbagsSource(),
        new JumpListSource(),
        new PrefetchSource(),
        new MountPointsSource(),
    ]);

    /// <summary>Само търсене – нищо не се променя.</summary>
    public IReadOnlyList<TraceItem> Plan(TraceContext ctx)
    {
        var list = new List<TraceItem>();
        foreach (var s in sources)
        {
            try { list.AddRange(s.Find(ctx)); }
            catch (UnauthorizedAccessException) { /* без права за този източник – пропуска се */ }
            catch (System.Security.SecurityException) { }
            catch (IOException) { }
        }
        return list;
    }

    /// <summary>Маха намерените следи. Грешка при една следа не спира останалите.</summary>
    public static CleanupResult Execute(IEnumerable<TraceItem> items)
    {
        int ok = 0;
        var failed = new List<(TraceItem, string)>();
        foreach (var t in items)
        {
            if (t.ReportOnly) continue;
            try { t.Remove(); ok++; }
            catch (Exception ex) { failed.Add((t, ex.Message)); }
        }
        return new CleanupResult(ok, failed);
    }

    /// <summary>Намира и маха наведнъж.</summary>
    public CleanupResult Clean(TraceContext ctx) => Execute(Plan(ctx));
}
