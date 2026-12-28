using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace MaxaVault.Media;

/// <summary>
/// ffmpeg за филм-контейнера (ffmpeg.exe + ffprobe.exe). Сборка: BtbN FFmpeg-Builds, win64, LGPL.
/// От v1.3.x НЕ е в инсталатора (Б7/Б8 от концепцията, 29.11.2026): програмата НЕ се свързва с интернет –
/// отваря в браузъра точния линк към закрепената сборка, потребителят я изтегля и посочва файла, а MaxaVault
/// проверява SHA-256 на архива и на двата .exe и отказва друга версия или подменен файл.
/// ffmpeg, който вече е на компютъра, НЕ се ползва (може да е друга версия или подменен).
/// Контролните суми и адресът се сменят с tools\pin-ffmpeg.ps1 при нова версия на ffmpeg.
/// </summary>
public static class Ffmpeg
{
    /// <summary>SHA-256 на ffmpeg.exe (попълва се от tools\pin-ffmpeg.ps1). Празно = само в Debug.</summary>
    public const string FfmpegSha256 = "4924D3C588793824472614CAA2F081BDF59C76BCEC7FD9F2943B5A70858F6722";
    /// <summary>SHA-256 на ffprobe.exe (попълва се от tools\pin-ffmpeg.ps1). Празно = само в Debug.</summary>
    public const string FfprobeSha256 = "E37E57A0D53700409361302F3559EA75E410786EAAF5962020E90A04DDA739D8";

    /// <summary>
    /// По-стари закрепени сборки, които още се приемат, ако вече са поставени (ffmpeg.exe, ffprobe.exe) –
    /// за да не се тегли ffmpeg наново след обновяване на MaxaVault. v1.3.0–1.6.0: n9.1-6-gb2efecda3d.
    /// </summary>
    private static readonly (string Mpeg, string Probe)[] EarlierPins =
    [
        ("6D90CA5D926AD3C1E9C7D86B40CE780AE771342A49D36EA8D3D1087B5AC9663D",
         "0C1A4E2439A66CD3DAF123435FF6691328CCAA0A11909B0AA7BD802CE378B1FD"),
    ];

    /// <summary>
    /// Адрес на закрепената сборка. BtbN трие дневните сборки след 14 дни; САМО последната за месеца остава (две
    /// години) – затова тук винаги е сборка от последния ден на месеца (пази го FfmpegPinTests). До v1.6.0 беше
    /// от 28.11.2026 и връзката спря да работи. Тази (30.11.2026) се пази до края на 11.2028 – да се смени преди това.
    /// </summary>
    public const string DownloadUrl =
        "https://github.com/BtbN/FFmpeg-Builds/releases/download/autobuild-2026-11-30-12-45/ffmpeg-n9.1-7-gb19b76de55-win64-lgpl-9.1.zip";
    public const string DownloadSha256 = "B6542FBB6D391BAB3C52F77210E2403B3804B90241C3099F8497D8F4CA772536";
    public const long DownloadSize = 178_485_182;

    /// <summary>Папката с ffmpeg до програмата (тестовете могат да я сменят).</summary>
    public static string Folder
    {
        get => _folder;
        set { _folder = value; _verified = false; _encoder = null; } // друга папка – проверката е наново
    }
    private static string _folder = Path.Combine(AppContext.BaseDirectory, "ffmpeg");

    public static string FfmpegPath => Path.Combine(Folder, "ffmpeg.exe");
    public static string FfprobePath => Path.Combine(Folder, "ffprobe.exe");

    private static readonly SemaphoreSlim VerifyLock = new(1, 1);
    private static bool _verified;
    private static string? _encoder;

    /// <summary>Има ли до програмата ffmpeg и той ли е закрепената версия.</summary>
    public static bool IsReady()
    {
        if (_verified) return true;
        try { CheckInstalled(); return true; }
        catch { return false; }
    }

    /// <summary>Изтегленият архив не е закрепената версия (друга версия или подменен файл).</summary>
    public sealed class WrongArchiveException(string message) : Exception(message);

    /// <summary>
    /// Слага ffmpeg от архива, който потребителят е изтеглил с браузъра (програмата не се свързва с интернет).
    /// Архивът се проверява по SHA-256 – ако е друга версия или подменен, се отказва и нищо не се пипа. После се
    /// извличат само ffmpeg.exe, ffprobe.exe и LICENSE.txt и те също се проверяват.
    /// </summary>
    public static async Task InstallFromZipAsync(string zipPath, IProgress<double>? progress, CancellationToken ct)
    {
        // 1) Контролна сума на целия архив (≈170 МБ) – преди да се извлече каквото и да е.
        await using (var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true))
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buf = new byte[1 << 16];
            long done = 0, total = Math.Max(1, fs.Length); int n;
            while ((n = await fs.ReadAsync(buf, ct)) > 0)
            {
                sha.AppendData(buf, 0, n);
                done += n;
                progress?.Report(Math.Min(1, done / (double)total));
            }
            if (Convert.ToHexString(sha.GetHashAndReset()) != DownloadSha256)
                throw new WrongArchiveException(Path.GetFileName(zipPath));
        }

        // 2) Извличане (~276 МБ) и проверка на двата .exe – във фонова нишка (30.11.2026: преди вървеше в нишката
        // на прозореца и той замръзваше след 100 % на лентата).
        progress?.Report(1);
        Directory.CreateDirectory(Folder);
        try
        {
            await Task.Run(() =>
            {
                using (var zip = System.IO.Compression.ZipFile.OpenRead(zipPath))
                {
                    foreach (var e in zip.Entries)
                    {
                        ct.ThrowIfCancellationRequested();
                        string? name = e.FullName.EndsWith("/bin/ffmpeg.exe") ? "ffmpeg.exe"
                            : e.FullName.EndsWith("/bin/ffprobe.exe") ? "ffprobe.exe"
                            : e.FullName.EndsWith("/LICENSE.txt") ? "FFmpeg-LICENSE.txt" : null;
                        if (name != null) System.IO.Compression.ZipFileExtensions.ExtractToFile(e, Path.Combine(Folder, name), overwrite: true);
                    }
                }
                _verified = false;
                Check(FfmpegPath, FfmpegSha256);
                Check(FfprobePath, FfprobeSha256);
            }, ct);
            _verified = true;
            _encoder = null;
        }
        catch
        {
            // Непълно или чуждо – не остава нищо.
            foreach (var f in new[] { "ffmpeg.exe", "ffprobe.exe" })
                if (!IsPinned(Path.Combine(Folder, f), f == "ffmpeg.exe" ? FfmpegSha256 : FfprobeSha256))
                    try { File.Delete(Path.Combine(Folder, f)); } catch { }
            throw;
        }
    }

    private static bool IsPinned(string path, string sha)
    {
        try { Check(path, sha); return true; } catch { return false; }
    }

    /// <summary>Проверява, че двата файла ги има и са точно очакваните. Хвърля FfmpegMissingException.</summary>
    public static async Task EnsureAvailableAsync()
    {
        if (_verified) return;
        await VerifyLock.WaitAsync();
        try
        {
            if (_verified) return;
            await Task.Run(CheckInstalled);
            _verified = true;
        }
        finally { VerifyLock.Release(); }
    }

    /// <summary>Поставеният ffmpeg е закрепената сборка или по-стара наша (двата файла – от една и съща).</summary>
    private static void CheckInstalled()
    {
        foreach (var (mpeg, probe) in EarlierPins)
            if (IsPinned(FfmpegPath, mpeg) && IsPinned(FfprobePath, probe)) return;
        Check(FfmpegPath, FfmpegSha256);
        Check(FfprobePath, FfprobeSha256);
    }

    private static void Check(string path, string expected)
    {
        if (!File.Exists(path)) throw new FfmpegMissingException($"Липсва {Path.GetFileName(path)}.");
#if DEBUG
        if (expected.Length == 0) return; // по време на разработката, преди tools\pin-ffmpeg.ps1
#endif
        using var fs = File.OpenRead(path);
        if (expected.Length == 0 || Convert.ToHexString(SHA256.HashData(fs)) != expected)
            throw new FfmpegMissingException($"{Path.GetFileName(path)} не е очакваната версия (контролната сума не съвпада).");
    }

    /// <summary>
    /// Кодер за H.264: libx264 (ако сборката го има), иначе h264_mf (кодерът на Windows през Media Foundation –
    /// има го във всяка сборка за Windows и на всеки Windows 10/11).
    /// </summary>
    public static async Task<string> PickH264EncoderAsync(CancellationToken ct = default)
    {
        if (_encoder != null) return _encoder;
        var r = await RunAsync(FfmpegPath, ["-hide_banner", "-encoders"], null, ct);
        string list = r.StdOut;
        _encoder = new[] { "libx264", "h264_mf" }.FirstOrDefault(e => list.Contains(" " + e + " "))
                   ?? throw new NotSupportedException("Във вградения ffmpeg няма кодер за H.264.");
        return _encoder;
    }

    public sealed record Result(int ExitCode, string StdOut, string StdErr);

    /// <summary>Колко ядра от процесора ползва режимът (поне едно).</summary>
    public static int CoresFor(CpuLoad load)
    {
        int n = Environment.ProcessorCount;
        return load switch
        {
            CpuLoad.Fast => n,
            CpuLoad.Balanced => Math.Max(1, n / 2),
            _ => Math.Max(1, n / 4),
        };
    }

    /// <summary>Ограничава процеса до част от ядрата и сваля приоритета (компютърът остава използваем).</summary>
    private static void ApplyLoad(Process p, CpuLoad load)
    {
        if (load == CpuLoad.Fast) return;
        try
        {
            int k = Math.Min(CoresFor(load), 63);
            p.ProcessorAffinity = (IntPtr)((1L << k) - 1);
        }
        catch { }
        try { p.PriorityClass = load == CpuLoad.Gentle ? ProcessPriorityClass.Idle : ProcessPriorityClass.BelowNormal; }
        catch { }
    }

    /// <summary>
    /// Пуска ffmpeg/ffprobe без прозорец, аргументите поотделно (пътища с кирилица и интервали – без проблем).
    /// <paramref name="onLine"/> получава всеки ред от stdout (за напредъка). При отказ – убива процеса.
    /// <paramref name="load"/> – натоварване на процесора (само за прекомпресирането).
    /// </summary>
    public static async Task<Result> RunAsync(string exe, IEnumerable<string> args, Action<string>? onLine,
        CancellationToken ct, CpuLoad load = CpuLoad.Fast)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Folder,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        p.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            if (onLine != null) onLine(e.Data);
            else lock (stdout) stdout.AppendLine(e.Data);
        };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (stderr) if (stderr.Length < 16_000) stderr.AppendLine(e.Data);
        };

        p.Start();
        ApplyLoad(p, load);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        try
        {
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            try { p.WaitForExit(5000); } catch { }
            throw;
        }
        p.WaitForExit(); // изчаква и последните редове от потоците
        return new Result(p.ExitCode, stdout.ToString(), stderr.ToString().Trim());
    }
}

/// <summary>
/// Натоварване на процесора при прекомпресиране: Бързо – всички ядра; Балансирано – половината, по-нисък
/// приоритет (по подразбиране); Щадящо – четвърт от ядрата, най-нисък приоритет (за стари компютри).
/// </summary>
public enum CpuLoad { Fast, Balanced, Gentle }

/// <summary>Вграденият ffmpeg липсва или е подменен.</summary>
public sealed class FfmpegMissingException(string message) : Exception(message);

/// <summary>
/// ffmpeg завърши, но файлът не е там – антивирус (напр. COMODO auto-containment) го е пуснал в изолация.
/// <paramref name="sandboxCopy"/> – къде е отишъл файлът в изолацията (ако е намерен).
/// </summary>
public sealed class FfmpegContainedException(string? sandboxCopy)
    : Exception("ffmpeg output missing" + (sandboxCopy != null ? ": " + sandboxCopy : ""))
{
    public string? SandboxCopy { get; } = sandboxCopy;
}

/// <summary>ffprobe завърши без данни (два опита) – напр. антивирус спира вградения ffmpeg. Текстът – в програмата.</summary>
public sealed class ProbeEmptyException(int exitCode, string? stderr)
    : Exception($"ffprobe: code {exitCode}{(string.IsNullOrWhiteSpace(stderr) ? "" : "; " + stderr)}")
{
    public int ExitCode { get; } = exitCode;
}
