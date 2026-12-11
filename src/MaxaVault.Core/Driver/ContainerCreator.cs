using MaxaVault.Core.Volume;

namespace MaxaVault.Core.Driver;

/// <summary>
/// Създаване на готов за ползване контейнер: файл → временно монтиране (без известие към Explorer)
/// → бързо форматиране → затваряне.
/// Изисква администраторски права (заради форматирането).
/// </summary>
public static class ContainerCreator
{
    /// <summary>Файлова система по подразбиране: NTFS (файлове над 4 GB).</summary>
    public const string DefaultFileSystem = "NTFS";

    /// <summary>
    /// Външен контейнер със скрит в него: exFAT. NTFS пише резервно копие на служебните данни
    /// в края на диска – точно там, където е скритият контейнер.
    /// </summary>
    public const string OuterWithHiddenFileSystem = "exFAT";

    /// <summary>Създава и форматира. При грешка изтрива само току-що създадения файл и връща текста ѝ.</summary>
    public static string? CreateFormatted(string path, CreateOptions o, Credentials outer, Credentials? hidden = null,
        string? fileSystem = null, string? hiddenFileSystem = null)
    {
        bool hasHidden = o.HiddenSize > 0;
        Container.Create(path, o, outer, hidden);

        try
        {
            // Първо външният – монтиран със защита на скрития, после скритият.
            var err = MountFormatDismount(path, outer,
                fileSystem ?? (hasHidden ? OuterWithHiddenFileSystem : DefaultFileSystem),
                hasHidden ? hidden : null);
            if (err == null && hasHidden)
                err = MountFormatDismount(path, hidden!, hiddenFileSystem ?? DefaultFileSystem, null);
            if (err != null) DeleteNew(path);
            return err;
        }
        catch
        {
            DeleteNew(path);
            throw;
        }
    }

    /// <summary>
    /// Филм-контейнер: сглобява MP4 със скрит контейнер и го форматира (NTFS). При грешка трие само новия файл.
    /// Иска админ права (форматирането). <paramref name="targetFileSize"/> – желан общ размер (0 = естествения).
    /// </summary>
    public static string? CreateFilmFormatted(string sourceMp4, string outPath, long hiddenSize, Credentials c,
        IProgress<double>? progress = null, long targetFileSize = 0)
    {
        Film.FilmContainer.Build(sourceMp4, outPath, hiddenSize, c, progress, targetFileSize);
        try
        {
            var err = MountFormatDismount(outPath, c, DefaultFileSystem, null);
            if (err != null) DeleteNew(outPath);
            return err;
        }
        catch
        {
            DeleteNew(outPath);
            throw;
        }
    }

    private static string? MountFormatDismount(string path, Credentials c, string fs, Credentials? protectHidden)
    {
        var letter = VeraCryptDriver.FreeLetters().FirstOrDefault();
        if (letter == default) return "Няма свободна буква на диск.";

        var r = VeraCryptDriver.MountFile(path, letter, c, new MountOptions
        {
            // Без Mount Manager Windows не дава буква и FormatEx не работи (проверено).
            // Известие към Explorer не пращаме – форматирането е веднага, преди прозореца „Форматиране“.
            UseMountManager = true,
            NotifyExplorer = false,
            ExclusiveAccess = true,
            ProtectHidden = protectHidden,
        });
        if (!r.Ok) return "Временното монтиране не успя: " + r.Status;

        try
        {
            return FileSystemFormatter.Format(letter, fs);
        }
        finally
        {
            VeraCryptDriver.Dismount(letter, force: true, notifyExplorer: false);
        }
    }

    private static void DeleteNew(string path)
    {
        try { File.Delete(path); } catch { /* файлът може да е още зает – остава за ръчно */ }
    }
}
