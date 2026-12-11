using MaxaVault.Core.Driver;
using MaxaVault.Core.Film;
using MaxaVault.Core.Volume;
using Xunit.Abstractions;

namespace MaxaVault.Tests;

/// <summary>Филм-контейнер – само с фалшивия клип (генерирани картинки) и пробни пароли.</summary>
public class FilmTests(VeraCryptFixture fx, ITestOutputHelper log) : IClassFixture<VeraCryptFixture>
{
    private static string Clip => Path.Combine(AppContext.BaseDirectory, "TestData", "falshiv-klip.mp4");
    private const string Pw = VeraCryptFixture.Pw;
    private const int Pim = VeraCryptFixture.Pim;

    private static byte[] ReadAt(string path, long off, int len)
    {
        using var fs = File.OpenRead(path);
        fs.Position = off;
        var b = new byte[len];
        fs.ReadExactly(b);
        return b;
    }

    private static (List<Mp4Box> Boxes, byte[] Moov) Parse(string path)
    {
        using var fs = File.OpenRead(path);
        var boxes = Mp4File.TopLevel(fs);
        var m = boxes.Single(b => b.Type == "moov");
        var moov = new byte[m.Size];
        fs.Position = m.Offset;
        fs.ReadExactly(moov);
        return (boxes, moov);
    }

    [Fact]
    public void Build_KeepsVideoIntact_AndHidesContainer()
    {
        var outp = Path.Combine(fx.Dir, "film1.mp4");
        FilmLayout layout;
        using (var c = Credentials.From(Pw, Pim))
            layout = FilmContainer.Build(Clip, outp, hiddenSize: 8L << 20, c);
        log.WriteLine($"Размер {layout.FileSize:N0}, контейнер от {layout.HiddenStart:N0}, co64={layout.UsesCo64}");

        var (srcBoxes, srcMoov) = Parse(Clip);
        var (dstBoxes, dstMoov) = Parse(outp);
        log.WriteLine("Кутии: " + string.Join(" ", dstBoxes.Select(b => $"{b.Type}@{b.Offset}")));

        // Структура: ftyp, free (до 128 KB), кутиите на филма, free, free (данните).
        Assert.Equal("ftyp", dstBoxes[0].Type);
        Assert.Equal("free", dstBoxes[1].Type);
        Assert.Equal(131072, dstBoxes[1].End);
        Assert.Equal(new FileInfo(outp).Length, dstBoxes[^1].End);
        Assert.Equal("free", dstBoxes[^1].Type);
        Assert.Equal(layout.HiddenStart, dstBoxes[^1].Offset + 16);

        // Всяко парче видео/звук е на новото си място и е същото.
        var oldOffsets = Mp4File.ChunkOffsets(srcMoov);
        var newOffsets = Mp4File.ChunkOffsets(dstMoov);
        Assert.Equal(oldOffsets.Count, newOffsets.Count);
        for (int i = 0; i < oldOffsets.Count; i++)
            Assert.Equal(ReadAt(Clip, oldOffsets[i], 64), ReadAt(outp, newOffsets[i], 64));

        // Скритият контейнер се отваря с паролата.
        using (var c = Credentials.From(Pw, Pim))
        using (var o = Container.TryOpen(outp, c))
        {
            Assert.NotNull(o);
            Assert.True(o!.IsHiddenSlot);
            Assert.Equal((ulong)layout.HiddenStart, o.Fields.EncryptedAreaStart);
            Assert.Equal((ulong)(8L << 20), o.Fields.VolumeSize);
        }

        // Никога не презаписва съществуващ файл.
        using (var c = Credentials.From(Pw, Pim))
            Assert.Throws<IOException>(() => FilmContainer.Build(Clip, outp, 8L << 20, c));
    }

    [Fact]
    public void Build_PadsToTargetSize_AndStaysValid()
    {
        long hidden = 8L << 20;
        long target = new FileInfo(Clip).Length + hidden + (5L << 20) + 12345; // некръгъл, с място за допълване
        var outp = Path.Combine(fx.Dir, "film-target.mp4");
        FilmLayout layout;
        using (var c = Credentials.From(Pw, Pim))
            layout = FilmContainer.Build(Clip, outp, hidden, c, targetFileSize: target);

        long size = new FileInfo(outp).Length;
        log.WriteLine($"Желан {target:N0}, получен {size:N0}");
        Assert.Equal(layout.FileSize, size);
        Assert.InRange(size, target - 4095, target); // точно, до подравняването на 4096
        Assert.Equal(0L, layout.HiddenStart % 4096);

        // Кутиите все още покриват целия файл, последната е с данните, видеото е непокътнато.
        var (dstBoxes, dstMoov) = Parse(outp);
        Assert.Equal(size, dstBoxes[^1].End);
        Assert.Equal(layout.HiddenStart, dstBoxes[^1].Offset + 16);
        var (_, srcMoov) = Parse(Clip);
        var o1 = Mp4File.ChunkOffsets(srcMoov); var o2 = Mp4File.ChunkOffsets(dstMoov);
        for (int i = 0; i < o1.Count; i++) Assert.Equal(ReadAt(Clip, o1[i], 64), ReadAt(outp, o2[i], 64));

        using (var c = Credentials.From(Pw, Pim))
        using (var o = Container.TryOpen(outp, c))
        {
            Assert.NotNull(o);
            Assert.Equal((ulong)layout.HiddenStart, o!.Fields.EncryptedAreaStart);
            Assert.Equal((ulong)hidden, o.Fields.VolumeSize);
        }

        // Твърде малък желан размер → естественият (не се реже нищо).
        var outp2 = Path.Combine(fx.Dir, "film-target-small.mp4");
        using (var c = Credentials.From(Pw, Pim))
            layout = FilmContainer.Build(Clip, outp2, hidden, c, targetFileSize: 1L << 20);
        Assert.True(new FileInfo(outp2).Length > hidden);
        using (var c = Credentials.From(Pw, Pim))
        using (var o = Container.TryOpen(outp2, c)) Assert.NotNull(o);
    }

    [Fact]
    public void Moov_ConvertsToCo64_WhenForced()
    {
        var (_, moov) = Parse(Clip);
        var old = Mp4File.ChunkOffsets(moov);
        var big = Mp4File.RewriteMoov(moov, o => o + 5_000_000_000L, forceCo64: true);
        Assert.True(big.Length > moov.Length);
        Assert.Contains("co64", System.Text.Encoding.ASCII.GetString(big));
        // co64 се чете обратно: всяко отместване е +5 GB
        var back = new List<long>();
        Mp4File.RewriteMoov(big, o => { back.Add(o); return o; }, forceCo64: true);
        Assert.Equal(old.Select(o => o + 5_000_000_000L), back);
    }

    /// <summary>Пуска се ръчно: прави test-sandbox\film\gotov-film-kontejner.mp4 за проверка с плейър.</summary>
    [Trait("Category", "FilmSample")]
    [Fact]
    public void MakeSampleForPlayerCheck()
    {
        var dir = Path.Combine(SkeletonTests.FindRepoRoot(), "test-sandbox", "film");
        Directory.CreateDirectory(dir);
        var outp = Path.Combine(dir, "gotov-film-kontejner.mp4");
        if (File.Exists(outp)) return; // не се презаписва
        using var c = Credentials.From(Pw, Pim);
        var l = FilmContainer.Build(Clip, outp, 6L << 20, c);
        log.WriteLine($"{outp}: {l.FileSize:N0} байта");
    }

    [Trait("Category", "VeraCrypt")]
    [Fact]
    public void FilmContainer_MountsInVeraCrypt_AndInOurDriver()
    {
        if (!VeraCryptCli.IsInstalled) return;
        var outp = Path.Combine(fx.Dir, "film2.mp4");
        using var c = Credentials.From(Pw, Pim);
        var layout = FilmContainer.Build(Clip, outp, fx.Image5.Length, c);
        using (var o = Container.TryOpen(outp, c)!) Container.WriteData(outp, o.Fields, 0, fx.Image5); // FAT образ

        // Истинският VeraCrypt
        try
        {
            Assert.True(VeraCryptCli.Mount(outp, fx.Letter, Pw, Pim), "VeraCrypt не го монтира");
            Assert.StartsWith("FAT", VeraCryptCli.GetFileSystem(fx.Letter));
        }
        finally { VeraCryptCli.Dismount(fx.Letter); }

        // Нашият драйвер + ключ за възстановяване (вграден в началото на филма)
        var rk = RecoveryKey.Generate();
        using (var r = RecoveryKey.ToCredentials(rk)) Assert.True(Container.WriteEmbeddedRecovery(outp, c, r));
        Assert.True(VeraCryptDriver.MountFile(outp, fx.Letter, c, new MountOptions { NotifyExplorer = false }).Ok);
        try
        {
            Assert.True(VeraCryptDriver.GetMounted().Single(v => v.Letter == fx.Letter).IsHidden);
            File.WriteAllText($"{fx.Letter}:\\taen-falshiv.txt", "в филма");
        }
        finally { VeraCryptDriver.Dismount(fx.Letter, true, false); }

        // Видеото още е на мястото си след всичко това.
        var (_, srcMoov) = Parse(Clip);
        var (_, dstMoov) = Parse(outp);
        var o1 = Mp4File.ChunkOffsets(srcMoov); var o2 = Mp4File.ChunkOffsets(dstMoov);
        for (int i = 0; i < o1.Count; i++) Assert.Equal(ReadAt(Clip, o1[i], 64), ReadAt(outp, o2[i], 64));
    }
}
