using System.Buffers.Binary;
using System.Text;

namespace MaxaVault.Core.Film;

/// <summary>Кутия (box/atom) от MP4: тип, начало и размер във файла.</summary>
public sealed record Mp4Box(string Type, long Offset, long Size, int HeaderSize)
{
    public long End => Offset + Size;
}

/// <summary>
/// Минимално четене и пренаписване на MP4 – само колкото е нужно за филм-контейнера:
/// кутиите на най-горно ниво и таблиците с отместванията на парчетата видео/звук (stco/co64),
/// които трябва да се поправят, когато видеото се премести във файла.
/// </summary>
public static class Mp4File
{
    /// <summary>Кутиите-контейнери, през които минава пътят до stco/co64.</summary>
    private static readonly HashSet<string> Containers = ["moov", "trak", "mdia", "minf", "stbl", "edts", "dinf", "mvex", "udta"];

    public static List<Mp4Box> TopLevel(Stream s)
    {
        var res = new List<Mp4Box>();
        long pos = 0;
        Span<byte> h = stackalloc byte[16];
        while (pos + 8 <= s.Length)
        {
            s.Position = pos;
            s.ReadExactly(h[..8]);
            long size = BinaryPrimitives.ReadUInt32BigEndian(h);
            string type = Encoding.ASCII.GetString(h.Slice(4, 4));
            int hdr = 8;
            if (size == 1) { s.ReadExactly(h.Slice(8, 8)); size = (long)BinaryPrimitives.ReadUInt64BigEndian(h[8..]); hdr = 16; }
            else if (size == 0) size = s.Length - pos;
            if (size < hdr || pos + size > s.Length) throw new InvalidDataException($"Повреден MP4 (кутия {type} на {pos}).");
            res.Add(new Mp4Box(type, pos, size, hdr));
            pos += size;
        }
        return res;
    }

    /// <summary>
    /// Пренаписва moov: всяко отместване в stco/co64 минава през <paramref name="map"/>.
    /// Ако <paramref name="forceCo64"/> – 32-битовите таблици стават 64-битови (файлове над 4 GB).
    /// Връща новите байтове на moov (размерите на родителските кутии се поправят).
    /// </summary>
    public static byte[] RewriteMoov(byte[] moov, Func<long, long> map, bool forceCo64)
    {
        using var ms = new MemoryStream();
        WriteBox(ms, moov, 0, moov.Length, map, forceCo64);
        return ms.ToArray();
    }

    private static void WriteBox(Stream outp, byte[] buf, int off, int len, Func<long, long> map, bool co64)
    {
        uint size32 = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(off));
        string type = Encoding.ASCII.GetString(buf, off + 4, 4);
        int hdr = size32 == 1 ? 16 : 8;
        long size = size32 == 1 ? (long)BinaryPrimitives.ReadUInt64BigEndian(buf.AsSpan(off + 8)) : size32 == 0 ? len : size32;

        if (Containers.Contains(type))
        {
            using var body = new MemoryStream();
            int p = off + hdr, end = off + (int)size;
            while (p + 8 <= end)
            {
                uint cs = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(p));
                long csz = cs == 1 ? (long)BinaryPrimitives.ReadUInt64BigEndian(buf.AsSpan(p + 8)) : cs == 0 ? end - p : cs;
                WriteBox(body, buf, p, (int)csz, map, co64);
                p += (int)csz;
            }
            WriteHeader(outp, type, body.Length);
            body.Position = 0;
            body.CopyTo(outp);
            return;
        }

        if (type is "stco" or "co64")
        {
            var verFlags = buf.AsSpan(off + hdr, 4).ToArray();
            int count = (int)BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(off + hdr + 4));
            bool is64 = type == "co64";
            bool out64 = is64 || co64;
            var offsets = new long[count];
            for (int i = 0; i < count; i++)
                offsets[i] = is64
                    ? (long)BinaryPrimitives.ReadUInt64BigEndian(buf.AsSpan(off + hdr + 8 + i * 8))
                    : BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(off + hdr + 8 + i * 4));

            var body = new byte[8 + count * (out64 ? 8 : 4)];
            verFlags.CopyTo(body, 0);
            BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(4), (uint)count);
            for (int i = 0; i < count; i++)
            {
                long v = map(offsets[i]);
                if (out64) BinaryPrimitives.WriteUInt64BigEndian(body.AsSpan(8 + i * 8), (ulong)v);
                else
                {
                    if (v > uint.MaxValue) throw new InvalidOperationException("Отместване над 4 GB в stco – нужен е co64.");
                    BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(8 + i * 4), (uint)v);
                }
            }
            WriteHeader(outp, out64 ? "co64" : "stco", body.Length);
            outp.Write(body);
            return;
        }

        outp.Write(buf, off, (int)size); // всичко останало – без промяна
    }

    private static void WriteHeader(Stream s, string type, long bodyLength)
    {
        Span<byte> h = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(h, checked((uint)(bodyLength + 8)));
        Encoding.ASCII.GetBytes(type, h[4..]);
        s.Write(h);
    }

    /// <summary>Всички отмествания на парчетата (за проверка в тестовете).</summary>
    public static List<long> ChunkOffsets(byte[] moov)
    {
        var list = new List<long>();
        RewriteMoov(moov, o => { list.Add(o); return Math.Min(o, uint.MaxValue); }, forceCo64: false);
        return list;
    }

    /// <summary>Заглавие на кутия: 8 байта (или 16 при размер над 4 GB).</summary>
    public static byte[] BoxHeader(string type, long totalSize, bool forceLarge = false)
    {
        if (!forceLarge && totalSize <= uint.MaxValue)
        {
            var h = new byte[8];
            BinaryPrimitives.WriteUInt32BigEndian(h, (uint)totalSize);
            Encoding.ASCII.GetBytes(type, h.AsSpan(4));
            return h;
        }
        var l = new byte[16];
        BinaryPrimitives.WriteUInt32BigEndian(l, 1);
        Encoding.ASCII.GetBytes(type, l.AsSpan(4));
        BinaryPrimitives.WriteUInt64BigEndian(l.AsSpan(8), (ulong)totalSize);
        return l;
    }
}
