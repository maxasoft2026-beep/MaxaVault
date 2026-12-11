using System.Security.Cryptography;

namespace MaxaVault.Core.Creation;

/// <summary>Вид на новия контейнер (стъпка 1 на съветника).</summary>
public enum ContainerKind
{
    /// <summary>Обикновен файл-контейнер.</summary>
    Normal,
    /// <summary>Маскиран като данни на игра.</summary>
    GameData,
    /// <summary>Маскиран като образ на виртуален диск.</summary>
    VirtualDisk,
    /// <summary>Маскиран като архив.</summary>
    Archive,
    /// <summary>Филм-контейнер (стъпка 10).</summary>
    Movie,
}

/// <summary>Сила на паролата за индикатора в съветника.</summary>
public enum PasswordStrength { Empty, Weak, Medium, Strong, VeryStrong }

/// <summary>Помощни правила за създаването – без интерфейс, за да се тестват.</summary>
public static class CreationHelpers
{
    // ---------------- Естествен („некръгъл“) размер ----------------

    /// <summary>
    /// Размер, който не изглежда „кръгъл“ (1 GB = 1 073 741 824 издава контейнер):
    /// желаният ± до 3 %, кратен на 4096 (както истинските файлове на игри и образи).
    /// </summary>
    public static long NaturalSize(long wanted)
    {
        if (wanted < 2 * 1024 * 1024) throw new ArgumentOutOfRangeException(nameof(wanted));
        long spread = Math.Max(4096, wanted * 3 / 100);
        long delta = RandomNumberGenerator.GetInt32(-(int)Math.Min(spread, int.MaxValue / 2), (int)Math.Min(spread, int.MaxValue / 2));
        long size = (wanted + delta) / 4096 * 4096;
        // Да не е точно кратно на 1 MB.
        if (size % (1024 * 1024) == 0) size -= 4096 * (1 + RandomNumberGenerator.GetInt32(1, 200));
        return size;
    }

    /// <summary>Препоръчан максимален размер на скрития контейнер: 70 % от данните на външния.</summary>
    public static long MaxHiddenSize(long fileSize) => (fileSize - 4 * 131072) * 70 / 100 / 4096 * 4096;

    // ---------------- Маскирани имена и места ----------------

    private static readonly Dictionary<ContainerKind, string[]> NameIdeas = new()
    {
        [ContainerKind.Normal] = ["data.bin", "backup.dat", "cache.dat"],
        [ContainerKind.GameData] = ["textures_02.pak", "data3.pak", "sound_hd.pak", "level_assets.bin", "shaders.cache"],
        [ContainerKind.VirtualDisk] = ["Win10_backup.vhdx", "old_laptop.vhdx", "test_vm_disk.vhdx", "Ubuntu-22.04.vdi"],
        [ContainerKind.Archive] = ["photos_2019.7z", "backup_old_pc.7z", "docs_archive_2020.rar", "install_files.7z"],
        [ContainerKind.Movie] = ["movie.mkv"],
    };

    /// <summary>Предложения за неутрално име според вида.</summary>
    public static IReadOnlyList<string> SuggestNames(ContainerKind kind) => NameIdeas[kind];

    public static string SuggestName(ContainerKind kind)
    {
        var list = NameIdeas[kind];
        return list[RandomNumberGenerator.GetInt32(list.Length)];
    }

    /// <summary>Естествено място за файла: игра – папката на Steam (ако има), иначе – Документи.</summary>
    public static string SuggestFolder(ContainerKind kind)
    {
        if (kind == ContainerKind.GameData)
        {
            foreach (var p in new[]
            {
                @"C:\Program Files (x86)\Steam\steamapps\common",
                @"C:\Program Files\Steam\steamapps\common",
                @"C:\Program Files\Epic Games",
                @"C:\Games",
            })
                if (Directory.Exists(p)) return p;
        }
        return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    // ---------------- Сила на паролата ----------------

    /// <summary>
    /// Груба оценка в битове: дължина × log2(размер на използваните групи знаци).
    /// Повтарящи се знаци и кратки пароли се наказват.
    /// </summary>
    public static double EstimateBits(ReadOnlySpan<char> pw)
    {
        if (pw.IsEmpty) return 0;
        bool lower = false, upper = false, digit = false, symbol = false, other = false;
        var distinct = new HashSet<char>();
        foreach (char c in pw)
        {
            distinct.Add(c);
            if (c is >= 'a' and <= 'z') lower = true;
            else if (c is >= 'A' and <= 'Z') upper = true;
            else if (char.IsDigit(c)) digit = true;
            else if (c < 128) symbol = true;
            else other = true; // кирилица и др.
        }
        int pool = (lower ? 26 : 0) + (upper ? 26 : 0) + (digit ? 10 : 0) + (symbol ? 33 : 0) + (other ? 60 : 0);
        double perChar = Math.Log2(Math.Max(pool, 2));
        // Ефективна дължина: повторенията тежат по-малко.
        double effective = distinct.Count + (pw.Length - distinct.Count) * 0.3;
        return effective * perChar;
    }

    /// <summary>Статистика за паролата (за съветника): дължина, видове знаци, оценка в битове.</summary>
    public sealed record PasswordStats(int Length, bool Lower, bool Upper, bool Digits, bool Symbols, bool Other,
        double Bits, PasswordStrength Strength);

    public static PasswordStats Analyze(ReadOnlySpan<char> pw)
    {
        bool lower = false, upper = false, digit = false, symbol = false, other = false;
        foreach (char c in pw)
        {
            if (c is >= 'a' and <= 'z') lower = true;
            else if (c is >= 'A' and <= 'Z') upper = true;
            else if (char.IsDigit(c)) digit = true;
            else if (c < 128) symbol = true;
            else other = true;
        }
        return new PasswordStats(pw.Length, lower, upper, digit, symbol, other, EstimateBits(pw), Evaluate(pw));
    }

    /// <summary>
    /// Приблизителни опити в секунда срещу контейнер с PIM 1415 (SHA-512, ~1,4 млн. итерации):
    /// обикновен компютър (всички ядра) ~2; мощна видеокарта ~1000. Груби числа – за ред на величината.
    /// Измерено тук: драйверът прави ~0,2 опита/сек на ядро на i7-2630QM.
    /// </summary>
    public const double GuessesPerSecondPc = 2, GuessesPerSecondGpu = 1000;
    /// <summary>1000 мощни видеокарти (ферма/добре финансиран нападател) – искане на Оги, 29.11.2026.</summary>
    public const double GuessesPerSecondGpuFarm = GuessesPerSecondGpu * 1000;

    /// <summary>Средно време за разбиване (половината от всички възможности), в секунди.</summary>
    public static double CrackSeconds(double bits, double guessesPerSecond) =>
        Math.Pow(2, Math.Max(0, bits - 1)) / guessesPerSecond;

    /// <summary>
    /// Сила на паролата (Б9): по оценката на zxcvbn (думи, имена, дати, повторения…), а не по простата
    /// формула „знаци на степен дължина“ – <see cref="PasswordEstimator"/>.
    /// </summary>
    public static PasswordStrength Evaluate(ReadOnlySpan<char> pw)
    {
        if (pw.IsEmpty) return PasswordStrength.Empty;
        return PasswordEstimator.Estimate(new string(pw)).Strength;
    }
}
