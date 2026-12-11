namespace MaxaVault.Cleanup;

/// <summary>Една намерена следа: къде е, какво е и как се маха.</summary>
public sealed class TraceItem(string category, string location, string detail, Action remove)
{
    /// <summary>Вид следа (за списъка „на сухо“), напр. „Office – последни файлове“.</summary>
    public string Category { get; } = category;
    /// <summary>Къде е: ключ в регистъра или файл.</summary>
    public string Location { get; } = location;
    /// <summary>Какво точно ще се махне (име/път).</summary>
    public string Detail { get; } = detail;
    internal Action Remove { get; } = remove;

    /// <summary>Само за сведение – не се маха автоматично (напр. Jump List на непозната програма).</summary>
    public bool ReportOnly { get; init; }

    public override string ToString() => $"[{Category}] {Location} → {Detail}";
}

/// <summary>Кои следи търсим: буквите на контейнерите (напр. X, T).</summary>
public sealed class TraceContext
{
    public required IReadOnlySet<char> Letters { get; init; }

    /// <summary>Буквите, които В МОМЕНТА са монтирани – записите на Mount Manager за тях не се пипат.</summary>
    public IReadOnlySet<char> MountedNow { get; init; } = new HashSet<char>();

    /// <summary>
    /// Серийните номера на томовете на контейнерите (взети, докато са отворени). Prefetch записва
    /// томовете като „\VOLUME{време-сериен}“, а не с буквата.
    /// </summary>
    public IReadOnlySet<uint> VolumeSerials { get; init; } = new HashSet<uint>();

    /// <summary>Серийният номер на тома с тази буква (само докато е монтиран) или null.</summary>
    public static uint? SerialOf(char letter)
    {
        var sb = new System.Text.StringBuilder(261);
        var fs = new System.Text.StringBuilder(261);
        return GetVolumeInformation($"{letter}:\\", sb, sb.Capacity, out uint serial, out _, out _, fs, fs.Capacity)
            ? serial : null;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeInformation(string root, System.Text.StringBuilder name, int nameSize,
        out uint serial, out uint maxComponent, out uint flags, System.Text.StringBuilder fsName, int fsNameSize);

    public bool IsContainerPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length < 2 || path[1] != ':') return false;
        return Letters.Contains(char.ToUpperInvariant(path[0]));
    }
}

/// <summary>Източник на следи (регистър, файлове ...).</summary>
public interface ITraceSource
{
    IEnumerable<TraceItem> Find(TraceContext ctx);
}

/// <summary>Резултат от почистването.</summary>
public sealed record CleanupResult(int Removed, IReadOnlyList<(TraceItem Item, string Error)> Failed);
