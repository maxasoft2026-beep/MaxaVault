using MaxaVault.Media;
using Xunit.Abstractions;

namespace MaxaVault.Tests;

/// <summary>
/// Ръчна проба: чете истински филм с кода на програмата. Пътят – в променливата MAXAVAULT_PROBE_FILE.
/// Без нея тестът минава без проверка (категория Manual).
/// </summary>
[Trait("Category", "Manual")]
public class ProbeRealFileTests(ITestOutputHelper log)
{
    [Fact]
    public async Task Probe_FileFromEnvironment()
    {
        var f = Environment.GetEnvironmentVariable("MAXAVAULT_PROBE_FILE");
        if (string.IsNullOrEmpty(f) || !File.Exists(Ffmpeg.FfprobePath)) return;
        for (int i = 0; i < 5; i++)
        {
            var info = await Transcoder.ProbeAsync(f);
            log.WriteLine($"{i}: {info.Duration} {info.Width}x{info.Height} {info.VideoCodec}/{info.AudioCodec} ch={info.AudioChannels}");
        }
    }
}
