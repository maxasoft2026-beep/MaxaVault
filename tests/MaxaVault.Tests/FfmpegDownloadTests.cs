using MaxaVault.Media;
using Xunit.Abstractions;

namespace MaxaVault.Tests;

/// <summary>
/// Б7/Б8: ffmpeg от архив, изтеглен от потребителя с браузъра. Чуждият файл се отказва (винаги); истинският
/// архив (≈170 МБ) – само при MAXAVAULT_FFMPEG_ZIP=път. Категория Manual – сменя Ffmpeg.Folder, пуска се отделно.
/// </summary>
[Trait("Category", "Manual")]
public class FfmpegDownloadTests(ITestOutputHelper log)
{
    [Fact]
    public async Task InstallFromZip_WrongFile_IsRefused_NothingInstalled()
    {
        string old = Ffmpeg.Folder;
        string dir = Path.Combine(Path.GetTempPath(), "MaxaVaultTest_ffzip_" + Guid.NewGuid().ToString("N")[..6]);
        string fake = Path.Combine(Path.GetTempPath(), "MaxaVaultTest_fake_" + Guid.NewGuid().ToString("N")[..6] + ".zip");
        try
        {
            // Истински zip с „ffmpeg.exe“ вътре, но не закрепената сборка.
            using (var z = System.IO.Compression.ZipFile.Open(fake, System.IO.Compression.ZipArchiveMode.Create))
            using (var w = new StreamWriter(z.CreateEntry("ffmpeg-x/bin/ffmpeg.exe").Open())) w.Write("not ffmpeg");
            Ffmpeg.Folder = dir;
            await Assert.ThrowsAsync<Ffmpeg.WrongArchiveException>(() => Ffmpeg.InstallFromZipAsync(fake, null, default));
            Assert.False(File.Exists(Path.Combine(dir, "ffmpeg.exe")));
            Assert.False(Ffmpeg.IsReady());
        }
        finally
        {
            Ffmpeg.Folder = old;
            try { Directory.Delete(dir, true); } catch { }
            try { File.Delete(fake); } catch { }
        }
    }

    [Fact]
    public async Task InstallFromZip_PinnedBuild_VerifiesAndExtracts()
    {
        var zip = Environment.GetEnvironmentVariable("MAXAVAULT_FFMPEG_ZIP");
        if (string.IsNullOrEmpty(zip) || !File.Exists(zip)) return;
        string old = Ffmpeg.Folder;
        string dir = Path.Combine(Path.GetTempPath(), "MaxaVaultTest_ffzip_" + Guid.NewGuid().ToString("N")[..6]);
        try
        {
            Ffmpeg.Folder = dir;
            double last = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await Ffmpeg.InstallFromZipAsync(zip, new SyncProgress(v => last = v), default);
            log.WriteLine($"Проверено и поставено за {sw.Elapsed.TotalSeconds:0.0} сек");
            Assert.Equal(1.0, last, 2);
            Assert.True(File.Exists(Path.Combine(dir, "ffmpeg.exe")));
            Assert.True(File.Exists(Path.Combine(dir, "ffprobe.exe")));
            Assert.True(File.Exists(Path.Combine(dir, "FFmpeg-LICENSE.txt")));
            Assert.True(Ffmpeg.IsReady());
        }
        finally
        {
            Ffmpeg.Folder = old;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private sealed class SyncProgress(Action<double> a) : IProgress<double> { public void Report(double v) => a(v); }
}
