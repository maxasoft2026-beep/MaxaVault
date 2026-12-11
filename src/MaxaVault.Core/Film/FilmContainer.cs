using System.Security.Cryptography;
using MaxaVault.Core.Volume;

namespace MaxaVault.Core.Film;

/// <summary>Как изглежда готовият филм-контейнер.</summary>
public sealed record FilmLayout(long FileSize, long HiddenStart, long HiddenSize, long VideoBytes, bool UsesCo64);

/// <summary>
/// Филм-контейнер: истински MP4, който се пуска в плейър, а вътре има скрит контейнер (формат VeraCrypt).
/// <code>
/// [ftyp] [free до 128 KB: на 64 KB – заглавната част на скрития контейнер (+ ключ за възстановяване)]
/// [останалите кутии на филма: mdat (видео), moov (индекс – отместванията са поправени)]
/// [free: подравняване] [free (64-битов размер): данните на контейнера + 128 KB резервни заглавни части]
/// </code>
/// Плейърите четат само кутиите, които познават; „free“ се прескача. Ограничение: специалист с MP4
/// анализатор вижда голяма „free“ област. Ако филмът се пренапише от друга програма – контейнерът се губи.
/// </summary>
public static class FilmContainer
{
    private const long Lead = VolumeLayout.HeaderGroupSize; // 128 KB
    private const int Chunk = 1 << 20;

    /// <summary>
    /// Сглобява филм-контейнера от готов MP4. Не форматира (това е ContainerCreator.FormatHidden).
    /// <paramref name="targetFileSize"/> (0 = без) – желан общ размер: ако филмът излезе по-малък от плана
    /// (кодерът често дава по-малко), разликата отива в „free“ кутията преди данните и файлът става точно
    /// толкова (надолу до 4096, защото данните са подравнени). Ако филмът не се побира – естествения размер.
    /// Байтове след данните не се добавят: резервните заглавни части трябва да са точно в края на файла.
    /// </summary>
    public static FilmLayout Build(string sourceMp4, string outPath, long hiddenSize, Credentials c,
        IProgress<double>? progress = null, long targetFileSize = 0)
    {
        hiddenSize = hiddenSize / 4096 * 4096;
        if (hiddenSize < VolumeLayout.MinDataSize) throw new ArgumentException("Контейнерът е твърде малък.");
        var err = HeaderCodec.ValidatePassword(c.Password, c.Pim);
        if (err != null) throw new ArgumentException(err);

        using var src = new FileStream(sourceMp4, FileMode.Open, FileAccess.Read, FileShare.Read);
        var boxes = Mp4File.TopLevel(src);
        if (boxes.Count == 0 || boxes[0].Type != "ftyp") throw new InvalidDataException("Файлът не е MP4 (няма ftyp в началото).");
        if (boxes.Any(b => b.Type == "moof")) throw new InvalidDataException("Фрагментиран MP4 не се поддържа.");
        var moovBox = boxes.SingleOrDefault(b => b.Type == "moov") ?? throw new InvalidDataException("MP4 без moov.");
        if (!boxes.Any(b => b.Type == "mdat")) throw new InvalidDataException("MP4 без видео (mdat).");
        var ftyp = boxes[0];
        if (ftyp.Size > Lead - 16) throw new InvalidDataException("Необичайно голям ftyp.");
        var rest = boxes.Skip(1).ToList();

        var moovBytes = new byte[moovBox.Size];
        src.Position = moovBox.Offset;
        src.ReadExactly(moovBytes);

        // Разположение: два прохода (размерът на moov може да се промени при co64).
        long estTotal = Math.Max(src.Length + Lead + hiddenSize + Lead + 65536, targetFileSize);
        bool co64 = estTotal > uint.MaxValue;
        long newMoovSize = moovBox.Size;
        Dictionary<Mp4Box, long> newStart = [];
        byte[] newMoov = [];
        for (int pass = 0; pass < 2; pass++)
        {
            newStart.Clear();
            long p = Lead;
            foreach (var b in rest) { newStart[b] = p; p += b.Type == "moov" ? newMoovSize : b.Size; }
            long Map(long old)
            {
                foreach (var b in rest)
                    if (old >= b.Offset && old < b.End) return old - b.Offset + newStart[b];
                throw new InvalidDataException("Отместване извън кутиите на филма.");
            }
            newMoov = Mp4File.RewriteMoov(moovBytes, Map, co64);
            newMoovSize = newMoov.Length;
        }

        long afterFilm = Lead + rest.Sum(b => b.Type == "moov" ? newMoovSize : b.Size);
        // Естествено (некръгло) място за данните, подравнено на 4096; преди тях: free-подравняване (≥ 8) + 16 байта заглавие.
        long hiddenStart = (afterFilm + 16 + 8 + RandomNumberGenerator.GetInt32(0, 48 * 1024) + 4095) / 4096 * 4096;
        if (targetFileSize > 0)
        {
            long minStart = (afterFilm + 16 + 8 + 4095) / 4096 * 4096;
            long wanted = (targetFileSize - hiddenSize - Lead) / 4096 * 4096;
            if (wanted >= minStart) hiddenStart = wanted;
        }
        long padSize = hiddenStart - 16 - afterFilm;
        long fileSize = hiddenStart + hiddenSize + Lead;

        using (var dst = new FileStream(outPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16))
        {
            try
            {
                // ftyp
                CopyRange(src, dst, ftyp.Offset, ftyp.Size);
                // free до 128 KB (случайни данни; заглавните части се записват после)
                dst.Write(Mp4File.BoxHeader("free", Lead - ftyp.Size));
                WriteRandom(dst, Lead - ftyp.Size - 8, null);
                // филмът
                foreach (var b in rest)
                {
                    if (b.Type == "moov") dst.Write(newMoov);
                    else CopyRange(src, dst, b.Offset, b.Size);
                }
                // подравняване + голямата free кутия с данните
                var padHeader = Mp4File.BoxHeader("free", padSize); // 16 байта, ако допълването е над 4 GB
                dst.Write(padHeader);
                WriteRandom(dst, padSize - padHeader.Length, null);
                dst.Write(Mp4File.BoxHeader("free", 16 + hiddenSize + Lead, forceLarge: true));
                if (dst.Position != hiddenStart) throw new InvalidOperationException("Грешка в разположението.");
                WriteRandom(dst, hiddenSize + Lead, progress);
                dst.Flush(true);
            }
            catch
            {
                dst.Dispose();
                try { File.Delete(outPath); } catch { }
                throw;
            }
        }

        Container.WriteHiddenHeaders(outPath, hiddenStart, hiddenSize, c);
        return new FilmLayout(fileSize, hiddenStart, hiddenSize, afterFilm, co64);
    }

    private static void CopyRange(Stream src, Stream dst, long offset, long size)
    {
        var buf = new byte[Chunk];
        src.Position = offset;
        for (long done = 0; done < size;)
        {
            int n = src.Read(buf, 0, (int)Math.Min(buf.Length, size - done));
            if (n <= 0) throw new EndOfStreamException();
            dst.Write(buf, 0, n);
            done += n;
        }
    }

    private static void WriteRandom(Stream dst, long count, IProgress<double>? progress)
    {
        var buf = new byte[Chunk];
        for (long done = 0; done < count;)
        {
            int n = (int)Math.Min(buf.Length, count - done);
            RandomNumberGenerator.Fill(buf.AsSpan(0, n));
            dst.Write(buf, 0, n);
            done += n;
            progress?.Report((double)done / count);
        }
    }
}
