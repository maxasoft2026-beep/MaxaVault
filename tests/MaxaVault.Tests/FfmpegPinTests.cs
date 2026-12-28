using System.Text.RegularExpressions;
using MaxaVault.Media;

namespace MaxaVault.Tests;

/// <summary>Връзката за ffmpeg не бива да сочи към сборка, която BtbN ще изтрие (в 1.6.0 стана точно това).</summary>
public class FfmpegPinTests
{
    [Fact]
    public void DownloadUrl_IsMonthEndBuild_KeptForTwoYears()
    {
        var m = Regex.Match(Ffmpeg.DownloadUrl, @"/autobuild-(\d{4})-(\d{2})-(\d{2})-\d{2}-\d{2}/.*-win64-lgpl-");
        Assert.True(m.Success, Ffmpeg.DownloadUrl);
        int y = int.Parse(m.Groups[1].Value), mo = int.Parse(m.Groups[2].Value), d = int.Parse(m.Groups[3].Value);
        Assert.Equal(DateTime.DaysInMonth(y, mo), d);
    }
}
