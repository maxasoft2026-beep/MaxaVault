using MaxaVault.Core.Film;
using MaxaVault.Core.Volume;
using MaxaVault.Media;
using Xunit.Abstractions;

namespace MaxaVault.Tests;

/// <summary>
/// Вграденият ffmpeg (MaxaVault.Media) с фалшивия клип. Ако ffmpeg още не е сложен в
/// src\MaxaVault.App\ffmpeg\ – тестовете минават без проверка (както тези на VeraCrypt без VeraCrypt).
/// </summary>
[Trait("Category", "Ffmpeg")]
public class FfmpegTests(ITestOutputHelper log) : IDisposable
{
    private static string Clip => Path.Combine(AppContext.BaseDirectory, "TestData", "falshiv-klip.mp4");
    private static bool Present => File.Exists(Ffmpeg.FfmpegPath) && File.Exists(Ffmpeg.FfprobePath);

    // Кирилица и интервали в пътя – нарочно.
    private readonly string _dir = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "MaxaVaultTest_филм " + Guid.NewGuid().ToString("N")[..6])).FullName;

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public async Task Probe_ReadsClip()
    {
        if (!Present) { log.WriteLine("Няма вграден ffmpeg – пропуснато."); return; }
        var i = await Transcoder.ProbeAsync(Clip);
        log.WriteLine($"{i.Duration} {i.Width}x{i.Height} {i.VideoCodec}/{i.AudioCodec} mp4={i.IsMp4} remux={i.CanRemux}");
        Assert.InRange(i.Duration.TotalSeconds, 29, 31);
        Assert.Equal(1280u, i.Width);
        Assert.Equal(720u, i.Height);
        Assert.True(i.IsMp4);
        Assert.False(i.CanRemux); // вече е MP4
    }

    [Fact]
    public async Task Probe_NotAMovie_ThrowsWithReason()
    {
        if (!Present) return;
        var junk = Path.Combine(_dir, "не-е-филм.mkv");
        File.WriteAllBytes(junk, new byte[4096]);
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => Transcoder.ProbeAsync(junk));
        log.WriteLine(ex.Message);
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
    }

    [Fact]
    public async Task Mkv_RemuxesToMp4_AndBuildsFilmContainer()
    {
        if (!Present) return;
        // MKV от клипа (същото H.264, само друга „опаковка“).
        var mkv = Path.Combine(_dir, "клип тест.mkv");
        var r = await Ffmpeg.RunAsync(Ffmpeg.FfmpegPath,
            ["-hide_banner", "-nostdin", "-loglevel", "error", "-i", Clip, "-c", "copy", mkv], null, default);
        Assert.True(r.ExitCode == 0, r.StdErr);

        var info = await Transcoder.ProbeAsync(mkv);
        Assert.False(info.IsMp4);
        Assert.True(info.CanRemux, $"{info.VideoCodec}/{info.AudioCodec}");

        var mp4 = Path.Combine(_dir, "пренесен.mp4");
        double last = 0;
        await Transcoder.RemuxAsync(mkv, mp4, info.Duration, new SyncProgress(v => last = v));
        var back = await Transcoder.ProbeAsync(mp4);
        Assert.True(back.IsMp4);
        Assert.InRange(back.Duration.TotalSeconds, 29, 31);
        Assert.Equal(1.0, last, 2);

        // Никога не презаписва.
        await Assert.ThrowsAsync<IOException>(() => Transcoder.RemuxAsync(mkv, mp4, info.Duration));

        // Пренесеният MP4 става филм-контейнер.
        var film = Path.Combine(_dir, "филм-контейнер.mp4");
        using var c = Credentials.From(VeraCryptFixture.Pw, VeraCryptFixture.Pim);
        var layout = FilmContainer.Build(mp4, film, 8L << 20, c);
        using var o = Container.TryOpen(film, c);
        Assert.NotNull(o);
        log.WriteLine($"Филм-контейнер: {layout.FileSize:N0} байта");
    }

    [Fact]
    public async Task Transcode_HitsBitrate_AndStripsMetadata()
    {
        if (!Present) return;
        var info = await Transcoder.ProbeAsync(Clip);
        var outp = Path.Combine(_dir, "прекомпресиран.mp4");
        uint vb = 800_000;
        await Transcoder.TranscodeAsync(Clip, outp, vb, FilmPlanner.AudioBitrate, info.Duration);

        var t = await Transcoder.ProbeAsync(outp);
        log.WriteLine($"Кодер {await Ffmpeg.PickH264EncoderAsync()}: {new FileInfo(outp).Length:N0} байта, {t.VideoCodec}/{t.AudioCodec}");
        Assert.Equal("h264", t.VideoCodec);
        Assert.InRange(t.Duration.TotalSeconds, 29, 31);
        long expected = (long)((vb + FilmPlanner.AudioBitrate) / 8 * info.Duration.TotalSeconds);
        // Кодерът не уцелва точно – допустимо ±40 % при 30-секунден синтетичен клип.
        Assert.InRange(new FileInfo(outp).Length, expected * 6 / 10, expected * 14 / 10);
    }

    [Fact]
    public async Task Transcode_Cancel_LeavesNoFile()
    {
        if (!Present) return;
        var info = await Transcoder.ProbeAsync(Clip);
        var outp = Path.Combine(_dir, "отказан.mp4");
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Transcoder.TranscodeAsync(Clip, outp, 20_000_000, FilmPlanner.AudioBitrate, info.Duration, null, cts.Token));
        await Task.Delay(300);
        Assert.False(File.Exists(outp));
    }

    /// <summary>Б1: пробата мери скоростта във всеки режим, без да оставя файл; щадящият не е по-бърз от бързия (с допуск).</summary>
    [Fact]
    public async Task MeasureSpeed_AllLoads_NoFileLeft()
    {
        if (!Present) return;
        var info = await Transcoder.ProbeAsync(Clip);
        var before = Directory.GetFiles(Path.GetDirectoryName(Clip)!).Length;
        var speeds = new Dictionary<CpuLoad, double>();
        foreach (var load in new[] { CpuLoad.Fast, CpuLoad.Balanced, CpuLoad.Gentle })
        {
            speeds[load] = await Transcoder.MeasureSpeedAsync(Clip, 2_000_000, FilmPlanner.AudioBitrate, info.Duration, load, 5);
            log.WriteLine($"{load}: {speeds[load]:0.0}x ({Ffmpeg.CoresFor(load)} от {Environment.ProcessorCount} ядра)");
            Assert.True(speeds[load] > 0);
        }
        Assert.True(speeds[CpuLoad.Gentle] <= speeds[CpuLoad.Fast] * 1.5, "щадящият режим не бива да е видимо по-бърз");
        Assert.Equal(before, Directory.GetFiles(Path.GetDirectoryName(Clip)!).Length);
    }

    [Fact]
    public async Task Transcode_GentleLoad_Works()
    {
        if (!Present) return;
        var info = await Transcoder.ProbeAsync(Clip);
        var outp = Path.Combine(_dir, "щадящо.mp4");
        await Transcoder.TranscodeAsync(Clip, outp, 800_000, FilmPlanner.AudioBitrate, info.Duration, null, default, CpuLoad.Gentle);
        Assert.Equal("h264", (await Transcoder.ProbeAsync(outp)).VideoCodec);
    }

    /// <summary>Б3: без подпис на ffmpeg/кодера във файла; 5.1 остава 5.1.</summary>
    [Fact]
    public async Task Transcode_NoEncoderSignature_Keeps51()
    {
        if (!Present) return;
        // Клип с 6 канала звук (от тестовия клип).
        var src51 = Path.Combine(_dir, "клип51.mkv");
        var r = await Ffmpeg.RunAsync(Ffmpeg.FfmpegPath,
            ["-hide_banner", "-nostdin", "-loglevel", "error", "-i", Clip, "-c:v", "copy", "-c:a", "aac", "-ac", "6", src51], null, default);
        Assert.True(r.ExitCode == 0, r.StdErr);
        var info = await Transcoder.ProbeAsync(src51);
        Assert.Equal(6, info.AudioChannels);

        var outp = Path.Combine(_dir, "без-подпис.mp4");
        await Transcoder.TranscodeAsync(src51, outp, 800_000, FilmPlanner.AudioBitrateFor(info.AudioChannels), info.Duration,
            null, default, CpuLoad.Fast, info.AudioChannels);
        Assert.Equal(6, (await Transcoder.ProbeAsync(outp)).AudioChannels);
        string text = System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(outp));
        Assert.DoesNotContain("Lavf", text);
        Assert.DoesNotContain("Lavc", text);
        Assert.DoesNotContain("h264_mf", text);

        // Пренасянето без прекомпресиране – също без „Lavf“.
        var mkv = Path.Combine(_dir, "за-пренасяне.mkv");
        r = await Ffmpeg.RunAsync(Ffmpeg.FfmpegPath, ["-hide_banner", "-nostdin", "-loglevel", "error", "-i", Clip, "-c", "copy", mkv], null, default);
        Assert.True(r.ExitCode == 0, r.StdErr);
        var remuxed = Path.Combine(_dir, "пренесен-без-подпис.mp4");
        await Transcoder.RemuxAsync(mkv, remuxed, info.Duration);
        Assert.DoesNotContain("Lavf", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(remuxed)));
    }

    /// <summary>
    /// v1.2.1 „без прекомпресиране“: HEVC в MKV с FLAC 5.1 → MP4 с HEVC (етикет hvc1) и AAC 5.1 → филм-контейнер,
    /// който се отваря.
    /// </summary>
    [Fact]
    public async Task Hevc_RemuxKeepsVideo_ConvertsAudio_BuildsFilmContainer()
    {
        if (!Present) return;
        var hevc = Path.Combine(_dir, "hevc флак.mkv");
        // Пробният HEVC клип – с първия кодер, който работи тук. libkvazaar се срива в сборката от 30.11.2026
        // (MaxaVault не го ползва – само този тест), затова има и кодерите на Windows и на видеокартата.
        string errors = "";
        bool made = false;
        foreach (var enc in new[] { "libkvazaar", "hevc_mf", "hevc_nvenc", "hevc_amf", "hevc_qsv" })
        {
            var r = await Ffmpeg.RunAsync(Ffmpeg.FfmpegPath,
                ["-hide_banner", "-nostdin", "-loglevel", "error", "-y", "-i", Clip, "-t", "8", "-c:v", enc,
                 "-pix_fmt", enc == "libkvazaar" ? "yuv420p" : "nv12", "-c:a", "flac", "-ac", "6", hevc], null, default);
            if (r.ExitCode == 0) { made = true; log.WriteLine("HEVC клип: " + enc); break; }
            errors += $"{enc} ({r.ExitCode}): {r.StdErr}\n";
        }
        Assert.True(made, errors);

        var info = await Transcoder.ProbeAsync(hevc);
        Assert.Equal("hevc", info.VideoCodec);
        Assert.True(info.CanRemux);
        Assert.True(info.CanKeepVideo);
        Assert.True(info.AudioNeedsEncode);

        var mp4 = Path.Combine(_dir, "hevc пренесен.mp4");
        await Transcoder.RemuxAsync(hevc, mp4, info);
        var back = await Transcoder.ProbeAsync(mp4);
        Assert.Equal("hevc", back.VideoCodec);
        Assert.Equal("aac", back.AudioCodec);
        Assert.Equal(6, back.AudioChannels);
        Assert.True(back.IsMp4);
        Assert.Contains("hvc1", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(mp4)));

        var film = Path.Combine(_dir, "hevc филм-контейнер.mp4");
        using var c = Credentials.From(VeraCryptFixture.Pw, VeraCryptFixture.Pim);
        long target = FilmPlanner.KeepTotalSize(new FileInfo(hevc).Length, 8L << 20);
        var layout = FilmContainer.Build(mp4, film, 8L << 20, c, null, target);
        Assert.Equal(target / 4096 * 4096, layout.FileSize);
        using var o = Container.TryOpen(film, c);
        Assert.NotNull(o);
        Assert.Equal("hevc", (await Transcoder.ProbeAsync(film)).VideoCodec);
    }

    /// <summary>Progress&lt;T&gt; праща през контекста – в тестовете е по-ясно синхронно.</summary>
    private sealed class SyncProgress(Action<double> a) : IProgress<double> { public void Report(double v) => a(v); }
}
