using System.IO;
using MaxaVault.App.Localization;

namespace MaxaVault.App;

/// <summary>
/// Ред в списъка. Списъкът е само в паметта: отворените в момента (от драйвера) +
/// отваряните в тази сесия. След затваряне на програмата нищо не остава записано.
/// </summary>
public sealed class ContainerItem
{
    public required string Path { get; init; }
    public char? Letter { get; init; }
    public bool IsHidden { get; init; }
    public long FileSize { get; init; }

    public bool IsMounted => Letter.HasValue;
    public string FileName => Core.Driver.VeraCryptDriver.IsDevicePath(Path)
        ? Loc.Instance.Format("Item_Flash", Path.Replace(@"\Device\", "")) // Б6: криптирана флашка
        : System.IO.Path.GetFileName(Path);
    public string? Folder => Core.Driver.VeraCryptDriver.IsDevicePath(Path) ? null : System.IO.Path.GetDirectoryName(Path);
    public string LetterText => Letter.HasValue ? $"{Letter}:" : "";

    public string KindText => !IsMounted ? Loc.Instance["Kind_Closed"]
        : IsHidden ? Loc.Instance["Kind_Hidden"] : Loc.Instance["Kind_Normal"];

    public string SizeText => FormatSize(FileSize);

    public static string FormatSize(long bytes)
    {
        string[] u = Loc.Instance.Culture.TwoLetterISOLanguageName is "bg" or "ru"
            ? ["Б", "КБ", "МБ", "ГБ", "ТБ"] : ["B", "KB", "MB", "GB", "TB"];
        double v = bytes;
        int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return $"{v.ToString(i == 0 ? "0" : "0.#", Loc.Instance.Culture)} {u[i]}";
    }

    public static long SafeSize(string path)
    {
        try { return new FileInfo(path).Length; } catch { return 0; }
    }
}
