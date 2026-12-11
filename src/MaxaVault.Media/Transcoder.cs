using System.Globalization;
using System.Text.Json;

namespace MaxaVault.Media;

/// <summary>
/// Сведения за филма (за изчисляване на качеството след прекомпресиране).
/// <paramref name="CanRemux"/> – видеото е H.264 и звукът е съвместим с MP4: филмът може да се пренесе в MP4
/// без прекомпресиране (бързо, без загуба), ако се побира.
/// </summary>
public sealed record VideoInfo(TimeSpan Duration, uint Width, uint Height, long FileSize, uint Bitrate, bool IsMp4,
    string VideoCodec, string? AudioCodec, bool CanRemux, int AudioChannels = 0)
{
    /// <summary>Звукът не може да влезе в MP4 както е (DTS, TrueHD, FLAC…) – при пренасяне само звукът става AAC.</summary>
    public bool AudioNeedsEncode => AudioCodec != null && !Transcoder.IsMp4Audio(AudioCodec);
    /// <summary>Филмът може да стане филм-контейнер без прекомпресиране на видеото (вече MP4 или се пренася).</summary>
    public bool CanKeepVideo => IsMp4 || CanRemux;
}

/// <summary>
/// Четене и прекомпресиране на филма с вградения ffmpeg (LGPL): чете почти всичко (MKV, AVI, MOV, WMV;
/// H.265/HEVC, AV1, 10 бита, DTS, Dolby…). Изходът е винаги MP4: H.264 + AAC стерео, същата резолюция,
/// избран битрейт. Субтитрите, главите и метаданните (заглавие, група и т.н.) НЕ се пренасят.
/// </summary>
public static class Transcoder
{
    private static readonly HashSet<string> Mp4Audio = ["aac", "mp3", "ac3", "eac3"];
    /// <summary>Видео, което влиза в MP4 без прекомпресиране (HEVC – с етикет hvc1, за да го пускат Windows/Apple).</summary>
    private static readonly HashSet<string> Mp4Video = ["h264", "hevc", "av1"];

    public static bool IsMp4Audio(string codec) => Mp4Audio.Contains(codec);

    public static async Task<VideoInfo> ProbeAsync(string path, CancellationToken ct = default)
    {
        await Ffmpeg.EnsureAvailableAsync();
        string[] probeArgs = ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", "-i", path];
        var r = await Ffmpeg.RunAsync(Ffmpeg.FfprobePath, probeArgs, null, ct);
        // 29.11.2026: в инсталираната програма (с админ права) ffprobe веднъж върна код 0 и НИЩО на изхода, а ръчно
        // същият файл се чете. Втори опит; ако пак е празно – ясна причина вместо грешка за JSON.
        if (r.ExitCode == 0 && string.IsNullOrWhiteSpace(r.StdOut))
        {
            await Task.Delay(700, ct);
            r = await Ffmpeg.RunAsync(Ffmpeg.FfprobePath, probeArgs, null, ct);
        }
        if (r.ExitCode != 0) throw new InvalidDataException(FirstLine(r.StdErr) ?? "ffprobe не можа да прочете файла.");
        if (string.IsNullOrWhiteSpace(r.StdOut)) throw new ProbeEmptyException(r.ExitCode, FirstLine(r.StdErr));

        using var doc = JsonDocument.Parse(r.StdOut);
        var root = doc.RootElement;
        JsonElement? video = null, audio = null;
        if (root.TryGetProperty("streams", out var streams))
            foreach (var s in streams.EnumerateArray())
            {
                string type = Str(s, "codec_type") ?? "";
                bool cover = s.TryGetProperty("disposition", out var d) && d.TryGetProperty("attached_pic", out var ap) && ap.GetInt32() == 1;
                if (type == "video" && !cover && video == null) video = s;
                else if (type == "audio" && audio == null) audio = s;
            }
        if (video is not { } v) throw new InvalidDataException("Във файла няма видео.");

        var fmt = root.TryGetProperty("format", out var f) ? f : default;
        double secs = Num(fmt, "duration") ?? Num(v, "duration") ?? 0;
        uint width = (uint)(Num(v, "width") ?? 0), height = (uint)(Num(v, "height") ?? 0);
        uint bitrate = (uint)Math.Min(Num(fmt, "bit_rate") ?? 0, uint.MaxValue);
        string vcodec = Str(v, "codec_name") ?? "?";
        string? acodec = audio is { } a ? Str(a, "codec_name") : null;

        string ext = Path.GetExtension(path).ToLowerInvariant();
        string formatName = Str(fmt, "format_name") ?? "";
        bool isMp4 = ext is ".mp4" or ".m4v" && formatName.Contains("mp4");
        // Пренасяне в MP4 без прекомпресиране на видеото: H.264, HEVC, AV1. Неподходящ звук (DTS, TrueHD…) се
        // прекомпресира отделно в AAC – бързо (звукът е малка част от работата).
        bool canRemux = !isMp4 && Mp4Video.Contains(vcodec);

        int channels = audio is { } au ? (int)(Num(au, "channels") ?? 0) : 0;
        return new VideoInfo(TimeSpan.FromSeconds(secs), width, height, new FileInfo(path).Length, bitrate, isMp4,
            vcodec, acodec, canRemux, channels);
    }

    /// <summary>
    /// Пренася видеото и първия звук в MP4 без прекомпресиране (само за <see cref="VideoInfo.CanRemux"/>).
    /// Никога не презаписва съществуващ файл.
    /// </summary>
    public static Task RemuxAsync(string source, string destination, TimeSpan duration,
        IProgress<double>? progress = null, CancellationToken cancel = default) =>
        RunFfmpegAsync(source, destination, duration, ["-c", "copy"], progress, cancel);

    /// <summary>
    /// Пренасяне в MP4 без прекомпресиране на видеото (H.264, HEVC, AV1). HEVC получава етикет „hvc1“ (иначе
    /// Windows и Apple не го пускат). Звук, който не е за MP4 (DTS, TrueHD, FLAC…), става AAC (5.1 остава 5.1).
    /// </summary>
    public static Task RemuxAsync(string source, string destination, VideoInfo info,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var args = new List<string> { "-c:v", "copy" };
        if (info.VideoCodec == "hevc") args.AddRange(["-tag:v", "hvc1"]);
        if (info.AudioNeedsEncode)
        {
            uint ab = info.AudioChannels >= 6 ? 384_000u : 160_000u;
            args.AddRange(["-c:a", "aac", "-b:a", ab.ToString(CultureInfo.InvariantCulture),
                "-ac", info.AudioChannels >= 6 ? "6" : "2", "-ar", "48000"]);
        }
        else args.AddRange(["-c:a", "copy"]);
        return RunFfmpegAsync(source, destination, info.Duration, args, progress, cancel);
    }

    /// <summary>Прекомпресира в нов файл (никога не презаписва). Хвърля при грешка; при отказ – OperationCanceledException.</summary>
    public static async Task TranscodeAsync(string source, string destination, uint videoBitrate, uint audioBitrate,
        TimeSpan duration, IProgress<double>? progress = null, CancellationToken cancel = default,
        CpuLoad load = CpuLoad.Balanced, int audioChannels = 2)
    {
        var args = await EncodeArgsAsync(videoBitrate, audioBitrate, audioChannels, cancel);
        await RunFfmpegAsync(source, destination, duration, args, progress, cancel, load);
    }

    /// <summary>
    /// Мери скоростта на прекомпресирането с проба от самия филм (<paramref name="sampleSeconds"/> сек от около 40 %
    /// от дължината), без да записва файл (изходът отива в „null“). Връща секунди филм за секунда работа.
    /// </summary>
    public static async Task<double> MeasureSpeedAsync(string source, uint videoBitrate, uint audioBitrate,
        TimeSpan duration, CpuLoad load, double sampleSeconds = 10, CancellationToken cancel = default,
        int audioChannels = 2)
    {
        await Ffmpeg.EnsureAvailableAsync();
        var enc = await EncodeArgsAsync(videoBitrate, audioBitrate, audioChannels, cancel);
        double start = Math.Max(0, Math.Min(duration.TotalSeconds * 0.4, duration.TotalSeconds - sampleSeconds - 1));
        double len = Math.Min(sampleSeconds, Math.Max(1, duration.TotalSeconds - start));
        var args = new List<string>
        {
            "-hide_banner", "-nostdin", "-loglevel", "error",
            "-ss", start.ToString("0.###", CultureInfo.InvariantCulture),
            "-t", len.ToString("0.###", CultureInfo.InvariantCulture),
            "-i", source, "-map", "0:v:0", "-map", "0:a:0?", "-sn", "-dn",
        };
        args.AddRange(enc);
        args.AddRange(["-progress", "pipe:1", "-nostats", "-f", "null", "-"]);
        // Скоростта, която отчита самият ffmpeg („speed=2.95x“), е без пускането и търсенето в началото –
        // при кратка проба то иначе изкривява оценката за целия филм с десетки проценти.
        double reported = 0;
        void OnLine(string line)
        {
            if (line.StartsWith("speed=", StringComparison.Ordinal) &&
                double.TryParse(line.AsSpan(6).TrimEnd('x').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0)
                reported = v;
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = await Ffmpeg.RunAsync(Ffmpeg.FfmpegPath, args, OnLine, cancel, load);
        sw.Stop();
        if (r.ExitCode != 0) throw new InvalidOperationException("ffmpeg: " + (LastLine(r.StdErr) ?? $"код {r.ExitCode}"));
        return reported > 0 ? reported : len / Math.Max(sw.Elapsed.TotalSeconds, 0.05);
    }

    /// <param name="audioChannels">6 и повече → AAC 5.1 (Б3: стерео при „BluRay 5.1“ е подозрително); иначе стерео.</param>
    private static async Task<List<string>> EncodeArgsAsync(uint videoBitrate, uint audioBitrate, int audioChannels,
        CancellationToken cancel)
    {
        await Ffmpeg.EnsureAvailableAsync();
        string enc = await Ffmpeg.PickH264EncoderAsync(cancel);
        string vb = videoBitrate.ToString(CultureInfo.InvariantCulture);
        // Четни размери (иска го H.264); 10 бита/HDR → 8 бита. h264_mf иска nv12.
        string pix = enc == "h264_mf" ? "nv12" : "yuv420p";
        var args = new List<string>
        {
            "-vf", $"scale=trunc(iw/2)*2:trunc(ih/2)*2,format={pix}",
            "-c:v", enc, "-b:v", vb,
        };
        if (enc == "libx264")
            args.AddRange(["-preset", "medium",
                "-maxrate", ((long)videoBitrate * 3 / 2).ToString(CultureInfo.InvariantCulture),
                "-bufsize", ((long)videoBitrate * 2).ToString(CultureInfo.InvariantCulture)]);
        else
            args.AddRange(["-rate_control", "cbr"]); // h264_mf: най-точно попадане в размера
        args.AddRange(["-c:a", "aac", "-b:a", audioBitrate.ToString(CultureInfo.InvariantCulture),
            "-ac", audioChannels >= 6 ? "6" : "2", "-ar", "48000"]);
        return args;
    }

    private static async Task RunFfmpegAsync(string source, string destination, TimeSpan duration,
        IEnumerable<string> codecArgs, IProgress<double>? progress, CancellationToken cancel,
        CpuLoad load = CpuLoad.Fast)
    {
        await Ffmpeg.EnsureAvailableAsync();
        if (File.Exists(destination)) throw new IOException("Файлът вече съществува: " + destination);

        var args = new List<string>
        {
            "-hide_banner", "-nostdin", "-loglevel", "error", "-n",
            "-i", source,
            "-map", "0:v:0", "-map", "0:a:0?",
            "-sn", "-dn", "-map_metadata", "-1", "-map_chapters", "-1",
            // Б3: без подписи „Lavf…“/„Lavc… h264_mf“ (рядък отпечатък, който насочва към програмата).
            "-fflags", "+bitexact", "-flags:v", "+bitexact", "-flags:a", "+bitexact",
            // ffmpeg записва и етикета „encoder“ на всяка писта („Lavc h264_mf“ – влиза в описанието на видеото);
            // изрично празен етикет го маха.
            "-metadata:s", "encoder=",
        };
        args.AddRange(codecArgs);
        // Пътищата идват от диалога (пълни, „C:\…“) – не могат да започват с „-“.
        args.AddRange(["-f", "mp4", "-progress", "pipe:1", "-nostats", destination]);

        double total = Math.Max(duration.TotalSeconds, 0.001);
        void OnLine(string line)
        {
            if (progress == null) return;
            if (line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                long.TryParse(line.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out long us) && us >= 0)
                progress.Report(Math.Clamp(us / 1e6 / total, 0, 1));
            else if (line == "progress=end") progress.Report(1);
        }

        Ffmpeg.Result r;
        try
        {
            r = await Ffmpeg.RunAsync(Ffmpeg.FfmpegPath, args, OnLine, cancel, load);
        }
        catch
        {
            TryDelete(destination);
            throw;
        }
        if (r.ExitCode != 0)
        {
            TryDelete(destination);
            throw new InvalidOperationException("ffmpeg: " + (LastLine(r.StdErr) ?? $"код {r.ExitCode}"));
        }
        // 29.11.2026: COMODO (auto-containment) пусна ffmpeg в изолация – „успешно“, но файлът отиде в
        // C:\VTRoot\HarddiskVolumeN\…, не на мястото си. Ясна причина вместо „Could not find file“.
        if (!File.Exists(destination))
            throw new FfmpegContainedException(SandboxCopy(destination));
    }

    /// <summary>Копието в изолацията на COMODO (C:\VTRoot\HarddiskVolumeN\път), ако го има.</summary>
    public static string? SandboxCopy(string path)
    {
        try
        {
            string root = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\", "VTRoot");
            if (!Directory.Exists(root)) return null;
            string rel = path.Substring(Path.GetPathRoot(path)!.Length);
            foreach (var vol in Directory.GetDirectories(root, "HarddiskVolume*"))
            {
                string c = Path.Combine(vol, rel);
                if (File.Exists(c)) return c;
            }
        }
        catch { }
        return null;
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch { } }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString() : null;

    /// <summary>ffprobe дава числата ту като числа, ту като текст („6513.120000“).</summary>
    private static double? Num(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var p)) return null;
        if (p.ValueKind == JsonValueKind.Number) return p.GetDouble();
        if (p.ValueKind == JsonValueKind.String &&
            double.TryParse(p.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
        return null;
    }

    private static string? FirstLine(string s) =>
        s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
    private static string? LastLine(string s) =>
        s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
}
