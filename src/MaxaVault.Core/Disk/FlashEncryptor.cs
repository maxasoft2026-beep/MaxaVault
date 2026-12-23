using System.Diagnostics;
using MaxaVault.Core.Driver;
using MaxaVault.Core.Volume;

namespace MaxaVault.Core.Disk;

/// <summary>Резултат: пътят на криптирания дял (за „Отвори“) и буквата на некриптирания дял (ако има).</summary>
public sealed record FlashResult(string DevicePath, char? PortableLetter);

/// <summary>
/// По желание: скрит контейнер вътре (<see cref="HiddenPercent"/> – до 70 % от криптираната част) и вградени
/// ключове за възстановяване (за външната част и за скрития – отделни).
/// </summary>
public sealed record FlashExtras(Credentials? Hidden = null, int HiddenPercent = 0,
    Credentials? Recovery = null, Credentials? HiddenRecovery = null);

/// <summary>
/// Б6 (концепцията, 29.11.2026): криптиране на ЦЯЛА флашка.
/// <list type="bullet">
/// <item>С малък некриптиран дял (<see cref="PortableSizeMb"/>, FAT32, етикет MAXAVAULT) с преносимия MaxaVault,
/// копиран от самата инсталация (същата версия, без интернет), + криптиран дял за останалото.</item>
/// <item>Без него – цялата флашка е криптиран дял (без таблица на дяловете) и не остава видима следа от MaxaVault.</item>
/// </list>
/// Криптираният дял е във формата на VeraCrypt (отваря се и с VeraCrypt), вътре – exFAT.
/// ИЗТРИВА ВСИЧКО НА ФЛАШКАТА. Защита: системният диск и дисковете, които не са флашка/карта, се отказват
/// преди каквото и да е (виртуален диск – само в тестовете, с <c>allowVirtual</c>). Иска админ права.
/// </summary>
public static class FlashEncryptor
{
    public const int PortableSizeMb = 320;
    public const string PortableLabel = "MAXAVAULT";

    /// <summary>Файлове от папката на програмата, които НЕ се копират на флашката.</summary>
    private static readonly string[] SkipFiles = ["settings.json", "office_state.json", "language.txt", "portable.txt"];
    private static readonly string[] SkipDirs = ["ffmpeg", "update"]; // update – свалените обновления на инсталираната програма

    /// <summary>Може ли дискът да се криптира (иначе – причината).</summary>
    public static string? Refuse(DiskInfo? d, bool allowVirtual = false)
    {
        if (d == null) return "Дискът не е намерен.";
        if (d.IsSystem) return "Това е системният диск – никога не се пипа.";
        if (!(d.IsRemovable || (allowVirtual && d.IsVirtual))) return "Това не е флашка или карта с памет.";
        if (d.Size < 64L << 20) return "Флашката е твърде малка (под 64 МБ).";
        if (Disks.SystemDiskNumbers().Contains(d.Number)) return "Това е системният диск – никога не се пипа.";
        return null;
    }

    /// <summary>
    /// Криптира флашката. <paramref name="portableSourceDir"/> – папката на програмата (или null = без
    /// некриптиран дял). <paramref name="stage"/> получава етапа („partition“, „copy“, „fill“, „format“).
    /// </summary>
    public static FlashResult Create(int diskNumber, string? portableSourceDir, Credentials c, bool fillRandom,
        IProgress<double>? progress = null, Action<string>? stage = null, bool allowVirtual = false, FlashExtras? extras = null)
    {
        extras ??= new FlashExtras();
        if (extras.HiddenPercent is < 0 or > 70) throw new ArgumentOutOfRangeException(nameof(extras), "Скритият – до 70 %.");
        if (extras.HiddenPercent > 0 && extras.Hidden is null) throw new ArgumentException("Липсва парола за скрития контейнер.");
        var disk = Disks.Get(diskNumber);
        var why = Refuse(disk, allowVirtual);
        if (why != null) throw new InvalidOperationException(why);
        // Без драйвера криптираната част не може да се форматира – проверка ПРЕДИ да се изтрие флашката
        // (30.11.2026: на компютър без драйвер флашката се изтриваше и пълнеше 30 мин и чак тогава падаше).
        if (!VeraCryptDriver.IsAvailable) throw new InvalidOperationException("Драйверът на VeraCrypt не е зареден – флашката не е пипната.");
        if (portableSourceDir != null && DirSize(portableSourceDir) > (PortableSizeMb - 20L) << 20)
            throw new InvalidOperationException("Преносимата версия не се побира в малкия дял.");

        // Монтирани от драйвера томове на тази флашка – първо се затварят (иначе Windows не дава да се изтрие).
        foreach (var v in VeraCryptDriver.GetMounted())
            if (v.Path.StartsWith(DiskInfo.DevicePath(diskNumber, 0)[..^1], StringComparison.OrdinalIgnoreCase))
                VeraCryptDriver.Dismount(v.Letter, force: true);

        stage?.Invoke("partition");
        char? portLetter = null;
        int encPartition;
        if (portableSourceDir != null)
        {
            portLetter = VeraCryptDriver.FreeLetters().FirstOrDefault();
            if (portLetter == default(char)) throw new InvalidOperationException("Няма свободна буква на диск.");
            RunDiskpart($"""
                select disk {diskNumber}
                clean
                convert mbr
                create partition primary size={PortableSizeMb}
                format fs=fat32 quick label={PortableLabel}
                assign letter={portLetter}
                create partition primary
                remove all dismount noerr
                """);
            encPartition = 2;
        }
        else
        {
            RunDiskpart($"""
                select disk {diskNumber}
                clean
                """);
            encPartition = 0; // целият диск, без таблица на дяловете – не личи нищо
        }

        if (portableSourceDir != null)
        {
            stage?.Invoke("copy");
            CopyPortable(portableSourceDir, $"{portLetter}:\\");
        }

        stage?.Invoke("fill");
        string device = DiskInfo.DevicePath(diskNumber, encPartition);
        long hiddenSize = 0;
        if (extras.HiddenPercent > 0)
        {
            long partLen;
            using (var h = Disks.Open(DiskInfo.Win32Path(diskNumber, encPartition), 0x80000000)) partLen = Disks.Length(h) / 4096 * 4096;
            hiddenSize = VolumeLayout.NormalDataSize(partLen) * extras.HiddenPercent / 100 / 4096 * 4096;
        }
        Container.CreateOnDevice(DiskInfo.Win32Path(diskNumber, encPartition), c, fillRandom, progress,
            extras.Hidden, hiddenSize);

        stage?.Invoke("format");
        // Външната – със защита на скрития (exFAT пише от началото, скритият е в края); после скритият.
        var err = MountFormatDismount(device, c, hiddenSize > 0 ? extras.Hidden : null);
        if (err == null && hiddenSize > 0) err = MountFormatDismount(device, extras.Hidden!, null);
        if (err != null) throw new InvalidOperationException(err);

        if (extras.Recovery != null || extras.HiddenRecovery != null)
        {
            stage?.Invoke("recovery");
            if (extras.Recovery != null && !Container.WriteEmbeddedRecovery(device, c, extras.Recovery))
                throw new InvalidOperationException("Ключът за възстановяване не можа да се запише.");
            if (hiddenSize > 0 && extras.HiddenRecovery != null &&
                !Container.WriteEmbeddedRecovery(device, extras.Hidden!, extras.HiddenRecovery))
                throw new InvalidOperationException("Ключът за възстановяване на скрития не можа да се запише.");
        }
        return new FlashResult(device, portLetter);
    }

    /// <summary>
    /// Копира програмата (папката на инсталацията) на некриптирания дял + portable.txt. Без настройките на
    /// този компютър и без ffmpeg (сваля се отделно при нужда). Ползва се и за „Обнови преносимата версия“.
    /// </summary>
    public static void CopyPortable(string sourceDir, string targetRoot)
    {
        string dst = Path.Combine(targetRoot, "MaxaVault");
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, file);
            string first = rel.Split(Path.DirectorySeparatorChar)[0];
            if (SkipDirs.Contains(first, StringComparer.OrdinalIgnoreCase)) continue;
            if (SkipFiles.Contains(Path.GetFileName(rel), StringComparer.OrdinalIgnoreCase)) continue;
            if (rel.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
            string target = Path.Combine(dst, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
        File.WriteAllLines(Path.Combine(dst, "portable.txt"),
        [
            "MaxaVault – преносим режим / portable mode.",
            "Настройките стоят в тази папка. Ако на компютъра няма драйвер, MaxaVault го зарежда временно и го маха при изход.",
            "Settings are kept in this folder. If the computer has no driver, MaxaVault loads it temporarily and removes it on exit.",
        ]);
    }

    /// <summary>Версията на преносимия MaxaVault на дадена буква (или null).</summary>
    public static Version? PortableVersion(char letter)
    {
        try
        {
            var exe = $@"{letter}:\MaxaVault\MaxaVault.exe";
            if (!File.Exists(exe)) return null;
            var v = FileVersionInfo.GetVersionInfo(exe);
            return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart);
        }
        catch { return null; }
    }

    private static string? MountFormatDismount(string device, Credentials c, Credentials? protectHidden)
    {
        var letter = VeraCryptDriver.FreeLetters().FirstOrDefault();
        if (letter == default) return "Няма свободна буква на диск.";
        var r = VeraCryptDriver.MountFile(device, letter, c, new MountOptions
        {
            UseMountManager = true,  // без Mount Manager FormatEx не работи
            NotifyExplorer = false,
            ExclusiveAccess = true,
            ProtectHidden = protectHidden,
        });
        if (!r.Ok) return "Временното монтиране не успя: " + r.Status;
        try { return FileSystemFormatter.Format(letter, "exFAT"); }
        finally { VeraCryptDriver.Dismount(letter, force: true, notifyExplorer: false); }
    }

    /// <summary>Пуска diskpart със скрипт; грешка → изключение с изхода му.</summary>
    internal static void RunDiskpart(string script)
    {
        string file = Path.Combine(Path.GetTempPath(), "mv_dp_" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        File.WriteAllText(file, script);
        try
        {
            var psi = new ProcessStartInfo("diskpart.exe", $"/s \"{file}\"")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0)
                throw new InvalidOperationException("diskpart (код " + p.ExitCode + "): " +
                    string.Join(" ", output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(3)));
        }
        finally { try { File.Delete(file); } catch { } }
    }

    private static long DirSize(string dir) =>
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => !SkipDirs.Contains(Path.GetRelativePath(dir, f).Split(Path.DirectorySeparatorChar)[0], StringComparer.OrdinalIgnoreCase))
            .Sum(f => new FileInfo(f).Length);
}
