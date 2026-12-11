using System.Runtime.InteropServices;

namespace MaxaVault.Core.Driver;

/// <summary>
/// Бързо форматиране на монтиран контейнер с функцията на Windows FormatEx (fmifs.dll) –
/// без външна програма и без команден ред. Изисква администраторски права.
/// </summary>
public static class FileSystemFormatter
{
    private const int FMIFS_HARDDISK = 0xC;

    // Команди на обратното извикване (fmifs.h)
    private const int FCC_PROGRESS = 0, FCC_INCOMPATIBLE_FILE_SYSTEM = 3, FCC_ACCESS_DENIED = 6,
        FCC_MEDIA_WRITE_PROTECTED = 7, FCC_VOLUME_IN_USE = 8, FCC_CANT_QUICK_FORMAT = 9, FCC_DONE = 11,
        FCC_BAD_LABEL = 12, FCC_CLUSTER_SIZE_TOO_SMALL = 16, FCC_CLUSTER_SIZE_TOO_BIG = 17,
        FCC_VOLUME_TOO_SMALL = 18, FCC_VOLUME_TOO_BIG = 19, FCC_NO_MEDIA_IN_DRIVE = 20;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    [return: MarshalAs(UnmanagedType.U1)]
    private delegate bool FormatCallback(int command, int subAction, IntPtr actionInfo);

    [DllImport("fmifs.dll", CharSet = CharSet.Unicode)]
    private static extern void FormatEx(string driveRoot, int mediaFlag, string fileSystem, string label,
        [MarshalAs(UnmanagedType.U1)] bool quickFormat, int clusterSize, FormatCallback callback);

    /// <summary>Форматира буквата. fileSystem: "NTFS", "exFAT" или "FAT32". Връща null при успех или текст на грешка.</summary>
    public static string? Format(char letter, string fileSystem, string label = "")
    {
        string? error = null;
        bool done = false;
        var trace = new List<int>();

        FormatCallback cb = (cmd, _, info) =>
        {
            if (cmd != FCC_PROGRESS && trace.Count < 20) trace.Add(cmd);
            switch (cmd)
            {
                case FCC_DONE:
                    done = true;
                    if (info != IntPtr.Zero && Marshal.ReadByte(info) == 0) error ??= "Форматирането не завърши.";
                    break;
                case FCC_INCOMPATIBLE_FILE_SYSTEM: error = "Неподходяща файлова система."; break;
                case FCC_ACCESS_DENIED: error = "Няма достъп (нужни са администраторски права)."; break;
                case FCC_MEDIA_WRITE_PROTECTED: error = "Дискът е защитен срещу запис."; break;
                case FCC_VOLUME_IN_USE: error = "Дискът се ползва от друга програма."; break;
                case FCC_CANT_QUICK_FORMAT: error = "Бързото форматиране е невъзможно."; break;
                case FCC_BAD_LABEL: error = "Неправилен етикет на диска."; break;
                case FCC_CLUSTER_SIZE_TOO_SMALL or FCC_CLUSTER_SIZE_TOO_BIG: error = "Неподходящ размер на клъстера."; break;
                case FCC_VOLUME_TOO_SMALL: error = "Контейнерът е твърде малък за тази файлова система."; break;
                case FCC_VOLUME_TOO_BIG: error = "Контейнерът е твърде голям за тази файлова система."; break;
                case FCC_NO_MEDIA_IN_DRIVE: error = "Дискът не е готов."; break;
            }
            return true;
        };

        FormatEx($"{char.ToUpperInvariant(letter)}:\\", FMIFS_HARDDISK, fileSystem, label, true, 0, cb);
        GC.KeepAlive(cb);
        if (!done && error == null) error = "Форматирането не беше извършено.";
        return error == null ? null : $"{error} [{fileSystem}; кодове: {string.Join(",", trace)}]";
    }
}
