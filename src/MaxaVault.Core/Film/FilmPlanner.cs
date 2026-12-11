using System.Text.RegularExpressions;

namespace MaxaVault.Core.Film;

/// <summary>Предупреждения за филм-контейнера (показват се в съветника).</summary>
[Flags]
public enum FilmWarning
{
    None = 0,
    /// <summary>Контейнерът е твърде голям спрямо филма – специалист може да се усъмни.</summary>
    SuspiciousRatio = 1,
    /// <summary>Битрейтът е твърде нисък за резолюцията – видеото ще изглежда зле (и подозрително).</summary>
    LowQuality = 2,
    /// <summary>Няма място за филма при този общ размер.</summary>
    Impossible = 4,
}

/// <summary>Резултат от изчислението: битрейт на видеото, нужно ли е прекомпресиране, предупреждения.</summary>
public sealed record FilmPlan(long TotalSize, long ContainerSize, long MovieBudget, uint VideoBitrate,
    uint AudioBitrate, bool NeedsTranscode, FilmWarning Warnings);

/// <summary>Изчисления за филм-контейнера – без интерфейс, за да се тестват.</summary>
public static class FilmPlanner
{
    public const uint AudioBitrate = 160_000;
    /// <summary>AAC 5.1 – когато оригиналът има поне 6 канала (Б3).</summary>
    public const uint AudioBitrate51 = 384_000;
    /// <summary>Над този дял на контейнера от файла – предупреждение (Б3: беше 40 %).</summary>
    public const double MaxContainerRatio = 0.25;

    public static uint AudioBitrateFor(int channels) => channels >= 6 ? AudioBitrate51 : AudioBitrate;

    /// <summary>
    /// Общ размер при „без прекомпресиране“: филмът + контейнерът + кутиите + 1 % резерва (MP4 може да е малко
    /// по-голям от MKV). Закръглен нагоре до MB – файлът после се допълва точно до него.
    /// </summary>
    public static long KeepTotalSize(long sourceSize, long containerSize)
    {
        long t = sourceSize + containerSize + Overhead + sourceSize / 100;
        return (t + (1L << 20) - 1) / (1L << 20) * (1L << 20);
    }
    /// <summary>Резерва за кутиите на MP4 и заглавните части (подравняване, 2 × 128 KB, индекс).</summary>
    public const long Overhead = 2L << 20;

    /// <summary>Най-нисък приемлив битрейт за видеото според височината на кадъра (H.264).</summary>
    public static uint MinVideoBitrate(uint height) => height switch
    {
        >= 2000 => 8_000_000,
        >= 1000 => 3_000_000,
        >= 700 => 1_500_000,
        >= 470 => 800_000,
        _ => 500_000,
    };

    /// <summary>
    /// totalSize – желан общ размер на файла (обикновено около размера на оригинала, за да е правдоподобен).
    /// Ако филмът е MP4 и се побира без прекомпресиране – не се прекомпресира (по-бързо, без загуба).
    /// </summary>
    public static FilmPlan Compute(TimeSpan duration, uint height, long sourceSize, bool sourceIsMp4,
        long totalSize, long containerSize, uint audioBitrate = AudioBitrate, bool forceTranscode = false)
    {
        var w = FilmWarning.None;
        long budget = totalSize - containerSize - Overhead;
        if (budget <= 0 || duration <= TimeSpan.Zero)
            return new FilmPlan(totalSize, containerSize, Math.Max(0, budget), 0, audioBitrate, true, FilmWarning.Impossible);

        bool needsTranscode = forceTranscode || !(sourceIsMp4 && sourceSize <= budget);
        long videoBits = needsTranscode ? budget * 8 : sourceSize * 8;
        double vbr = videoBits / duration.TotalSeconds - audioBitrate;
        uint videoBitrate = (uint)Math.Clamp(vbr * 0.97, 0, uint.MaxValue); // 3 % резерва за отклонението на кодера

        // Без прекомпресиране качеството си е на оригинала – не предупреждаваме за него.
        if (needsTranscode && videoBitrate < MinVideoBitrate(height)) w |= FilmWarning.LowQuality;
        if ((double)containerSize / totalSize > MaxContainerRatio) w |= FilmWarning.SuspiciousRatio;
        if (videoBitrate < 200_000) w |= FilmWarning.Impossible;
        return new FilmPlan(totalSize, containerSize, budget, videoBitrate, audioBitrate, needsTranscode, w);
    }

    private static readonly Regex Contradicting = new(
        // Без буква преди думата (цифра може: „1996x265“).
        @"(?i)(?<![a-z])(x265|h\.?265|hevc|av1|xvid|divx|dts(-?hd)?|truehd|atmos|7\.1|10\.?bit|hdr10?|dovi|mkv|avi)(?![a-z0-9])",
        RegexOptions.Compiled);
    private static readonly Regex FiveOne = new(@"(?<![0-9])5\.1(?![0-9])", RegexOptions.Compiled);

    /// <summary>
    /// Б3: думи в името, които противоречат на съдържанието (вътре винаги е H.264 + AAC в MP4). Напр.
    /// „…x265 5.1…“ при H.264 стерео издава файла с MediaInfo. Връща намерените думи (празно = наред).
    /// </summary>
    public static IReadOnlyList<string> ContradictingWords(string fileName, int outputChannels, string outputVideo = "h264")
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        var found = Contradicting.Matches(name).Select(m => m.Value)
            // Видеото остава HEVC/AV1 (без прекомпресиране) – думите за него са верни.
            .Where(w => !(outputVideo == "hevc" && Regex.IsMatch(w, @"(?i)^(x265|h\.?265|hevc|10\.?bit|hdr10?|dovi)$")))
            .Where(w => !(outputVideo == "av1" && Regex.IsMatch(w, @"(?i)^(av1|10\.?bit)$")))
            .ToList();
        if (outputChannels < 6) found.AddRange(FiveOne.Matches(name).Select(m => m.Value));
        return found.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static readonly Regex Brackets = new(@"\[[^\]]*\]|\{[^}]*\}", RegexOptions.Compiled);
    private static readonly Regex Junk = new(
        @"(?i)\b(yify|yts(\.\w+)?|rarbg|eztv|ettv|tgx|evo|fgt|sparks|axxo|psa|ion10|galaxyrg|mkvcage|x264|x265|h\.?264|h\.?265|hevc|web-?dl|webrip|bluray|brrip|bdrip|dvdrip|hdrip|aac\d?(\.\d)?|ac3|dts|5\.1|10bit|hdr)\b",
        RegexOptions.Compiled);

    /// <summary>
    /// Неутрално име: без групи от тракери, кодеци и скоби. „Movie.Name.2019.1080p.BluRay.x264-SPARKS.mkv“ →
    /// „Movie.Name.2019.1080p.mp4“.
    /// </summary>
    public static string NeutralName(string sourceFileName)
    {
        var name = Path.GetFileNameWithoutExtension(sourceFileName);
        name = Brackets.Replace(name, " ");
        name = Regex.Replace(name, @"-[A-Za-z0-9]{2,12}$", ""); // „-ГРУПА“ накрая
        name = Junk.Replace(name, " ");
        var parts = Regex.Split(name, @"[\s._]+").Where(p => p.Length > 0 && p != "-").ToList();
        var res = string.Join(".", parts).Trim('.', '-', ' ');
        return (res.Length == 0 ? "movie" : res) + ".mp4";
    }
}
