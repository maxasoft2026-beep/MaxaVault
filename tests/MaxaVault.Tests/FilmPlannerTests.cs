using MaxaVault.Core.Film;

namespace MaxaVault.Tests;

public class FilmPlannerTests
{
    private static readonly TimeSpan TwoHours = TimeSpan.FromHours(2);

    [Fact]
    public void Concept_Example_45GB_With_1GB_Container()
    {
        // ~4,5 GB филм 1080p → ~3,5 GB филм + ~1 GB контейнер (примерът от концепцията)
        var p = FilmPlanner.Compute(TwoHours, 1080, 4_500L << 20, sourceIsMp4: false, totalSize: 4_600L << 20, containerSize: 1L << 30);
        Assert.True(p.NeedsTranscode);
        Assert.InRange(p.VideoBitrate, 3_000_000u, 4_500_000u);
        Assert.Equal(FilmWarning.None, p.Warnings);
    }

    [Fact]
    public void SmallContainer_Mp4ThatFits_NoTranscode()
    {
        var p = FilmPlanner.Compute(TwoHours, 1080, 3L << 30, sourceIsMp4: true, totalSize: (3L << 30) + (300L << 20), containerSize: 200L << 20);
        Assert.False(p.NeedsTranscode);
    }

    [Fact]
    public void NoTranscode_NoQualityWarning()
    {
        // Слаб оригинал (720p, ~700 kbit/s), който се побира – качеството не е наше, без предупреждение.
        var p = FilmPlanner.Compute(TimeSpan.FromSeconds(30), 720, 3_278_687, sourceIsMp4: true,
            totalSize: 20L << 20, containerSize: 10L << 20);
        Assert.False(p.NeedsTranscode);
        Assert.False(p.Warnings.HasFlag(FilmWarning.LowQuality));
    }

    [Fact]
    public void B3_Ratio25_AudioFor51_ContradictingWords()
    {
        // 30 % контейнер – вече предупреждение (беше над 40 %); 20 % – не.
        var p30 = FilmPlanner.Compute(TwoHours, 1080, 4L << 30, false, totalSize: 4L << 30, containerSize: (4L << 30) * 3 / 10);
        Assert.True(p30.Warnings.HasFlag(FilmWarning.SuspiciousRatio));
        var p20 = FilmPlanner.Compute(TwoHours, 1080, 4L << 30, false, totalSize: 4L << 30, containerSize: (4L << 30) / 5);
        Assert.False(p20.Warnings.HasFlag(FilmWarning.SuspiciousRatio));

        Assert.Equal(FilmPlanner.AudioBitrate51, FilmPlanner.AudioBitrateFor(6));
        Assert.Equal(FilmPlanner.AudioBitrate, FilmPlanner.AudioBitrateFor(2));
        var p51 = FilmPlanner.Compute(TwoHours, 1080, 4L << 30, false, 4L << 30, 800L << 20, FilmPlanner.AudioBitrateFor(6));
        Assert.Equal(FilmPlanner.AudioBitrate51, p51.AudioBitrate);

        // Случаят на Оги: „x265 5.1“ при H.264 стерео.
        var w = FilmPlanner.ContradictingWords(@"C:\x\Independence Day 1996x265 5.1 BONE.mp4", 2);
        Assert.Contains("x265", w, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("5.1", w);
        Assert.DoesNotContain("5.1", FilmPlanner.ContradictingWords(@"C:\x\Movie 5.1.mp4", 6));
        Assert.Empty(FilmPlanner.ContradictingWords(@"C:\x\Independence.Day.1996.1080p.mp4", 2));
        Assert.Contains("HEVC", FilmPlanner.ContradictingWords("film.HEVC.10bit.mp4", 2), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void KeepOrTranscode_Choice()
    {
        long src = 2_775L << 20, cont = 500L << 20;
        long keep = FilmPlanner.KeepTotalSize(src, cont);
        Assert.True(keep >= src + cont + FilmPlanner.Overhead);
        Assert.Equal(0, keep % (1L << 20));
        // „Без прекомпресиране“ – филмът се побира, не се прекомпресира.
        var p = FilmPlanner.Compute(TwoHours, 802, src, true, keep, cont);
        Assert.False(p.NeedsTranscode);
        // „С прекомпресиране“ – прекомпресира се и при същия размер.
        var t = FilmPlanner.Compute(TwoHours, 802, src, true, keep, cont, forceTranscode: true);
        Assert.True(t.NeedsTranscode);
        // При запазен HEVC „x265“ в името не е противоречие; при прекомпресиране – е.
        Assert.Empty(FilmPlanner.ContradictingWords("Film.1996.x265.mp4", 2, "hevc"));
        Assert.Contains("x265", FilmPlanner.ContradictingWords("Film.1996.x265.mp4", 2, "h264"), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Warnings_RatioAndQuality()
    {
        var p = FilmPlanner.Compute(TwoHours, 1080, 4L << 30, false, totalSize: 4L << 30, containerSize: 2500L << 20);
        Assert.True(p.Warnings.HasFlag(FilmWarning.SuspiciousRatio));
        Assert.True(p.Warnings.HasFlag(FilmWarning.LowQuality));
        var impossible = FilmPlanner.Compute(TwoHours, 1080, 1L << 30, false, totalSize: 1L << 30, containerSize: 1L << 30);
        Assert.True(impossible.Warnings.HasFlag(FilmWarning.Impossible));
    }

    [Theory]
    [InlineData("Movie.Name.2019.1080p.BluRay.x264-SPARKS.mkv", "Movie.Name.2019.1080p.mp4")]
    [InlineData("[YTS.MX] Some Film (2020) [1080p] [WEBRip] [5.1].mp4", "Some.Film.(2020).mp4")]
    [InlineData("Филм.На.Български.2018.720p.WEB-DL.AAC2.0.H.264-EVO.mkv", "Филм.На.Български.2018.720p.mp4")]
    public void NeutralName_RemovesTrackerTags(string input, string expected) =>
        Assert.Equal(expected, FilmPlanner.NeutralName(input));
}
