namespace MaxaVault.Office;

/// <summary>
/// Пази последните 3 версии на всеки файл ВЪТРЕ в контейнера (папка „X:\.maxavault\versions\…“),
/// за да може да се върне файл, ако в него е записана грешка. Нищо не излиза извън контейнера.
/// </summary>
public static class VersionStore
{
    public const int Keep = 3;
    public const string FolderName = ".maxavault";

    /// <summary>Папката с версиите на този файл: „X:\.maxavault\versions\&lt;път без буквата&gt;“.</summary>
    public static string FolderFor(string file)
    {
        var root = Path.GetPathRoot(file)!;                       // X:\
        var rel = Path.GetRelativePath(root, file);               // Papka\otchet.xlsx
        return Path.Combine(root, FolderName, "versions", rel);   // X:\.maxavault\versions\Papka\otchet.xlsx\
    }

    /// <summary>Копира текущия файл (преди новия запис) като версия и оставя само последните 3.</summary>
    public static string? Snapshot(string file, DateTime? now = null)
    {
        if (!File.Exists(file)) return null;
        var dir = FolderFor(file);
        var di = Directory.CreateDirectory(dir);
        var hidden = new DirectoryInfo(Path.Combine(Path.GetPathRoot(file)!, FolderName));
        if (hidden.Exists && !hidden.Attributes.HasFlag(FileAttributes.Hidden))
            hidden.Attributes |= FileAttributes.Hidden;

        var stamp = (now ?? DateTime.Now).ToString("yyyy-MM-dd_HH-mm-ss");
        var target = Path.Combine(dir, $"{stamp}{Path.GetExtension(file)}");
        for (int i = 1; File.Exists(target); i++)
            target = Path.Combine(dir, $"{stamp}_{i}{Path.GetExtension(file)}");
        File.Copy(file, target);

        foreach (var old in di.GetFiles().OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(Keep))
            old.Delete(); // само стари версии в папката с версии на контейнера
        return target;
    }

    public static IReadOnlyList<string> List(string file)
    {
        var dir = FolderFor(file);
        return Directory.Exists(dir)
            ? Directory.GetFiles(dir).OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal).ToList()
            : [];
    }
}
