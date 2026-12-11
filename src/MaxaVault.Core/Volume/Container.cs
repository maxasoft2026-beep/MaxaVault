using System.Security.Cryptography;
using MaxaVault.Core.Crypto;

namespace MaxaVault.Core.Volume;

/// <summary>Парола (вече смесена с ключовите файлове, ако има) + PRF + PIM.</summary>
public sealed class Credentials : IDisposable
{
    public Credentials(byte[] passwordBytes, int pim = 0, Prf prf = Prf.Sha512)
    {
        Password = passwordBytes;
        Pim = pim;
        Prf = prf;
    }

    /// <summary>Паролата в UTF-8 + ключовите файлове (ако има). Зачиства се при Dispose.</summary>
    public byte[] Password { get; }
    public int Pim { get; }
    public Prf Prf { get; }

    public static Credentials From(string password, int pim = 0, Prf prf = Prf.Sha512,
        IReadOnlyList<string>? keyfiles = null)
    {
        var raw = System.Text.Encoding.UTF8.GetBytes(password);
        try
        {
            return new Credentials(Keyfiles.Apply(raw, keyfiles ?? []), pim, prf);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    public void Dispose() => CryptographicOperations.ZeroMemory(Password);
}

/// <summary>Отворена заглавна част: кой слот (нормален/скрит) и полетата ѝ.</summary>
public sealed class OpenedHeader(bool hidden, HeaderFields fields) : IDisposable
{
    public bool IsHiddenSlot { get; } = hidden;
    public HeaderFields Fields { get; } = fields;
    public void Dispose() => Fields.Dispose();
}

/// <summary>Параметри за създаване на контейнер.</summary>
public sealed class CreateOptions
{
    /// <summary>Общ размер на файла в байтове (закръгля се надолу до 512).</summary>
    public required long FileSize { get; init; }

    /// <summary>Размер на скрития контейнер (0 = без скрит).</summary>
    public long HiddenSize { get; init; }

    /// <summary>Попълване на целия файл със случайни данни (препоръчително – иначе личи кое е заето).</summary>
    public bool FillRandom { get; init; } = true;

    public IProgress<double>? Progress { get; init; }
}

/// <summary>
/// Операции върху файл-контейнер във формата на VeraCrypt: създаване, отваряне на заглавната част,
/// смяна на паролата, ключ за възстановяване. Монтирането (през драйвера) е отделно.
/// </summary>
public static class Container
{
    private const int IoChunk = 1024 * 1024;

    // ---------------- Създаване ----------------

    /// <summary>
    /// Създава нов контейнер. Файловата система се прави след монтиране (стъпка 2).
    /// Хвърля IOException, ако файлът вече съществува – никога не презаписва.
    /// </summary>
    public static void Create(string path, CreateOptions o, Credentials outer, Credentials? hidden = null)
    {
        long size = o.FileSize / 512 * 512;
        long dataSize = VolumeLayout.NormalDataSize(size);
        if (dataSize < VolumeLayout.MinDataSize)
            throw new ArgumentException("Контейнерът е твърде малък.");
        CheckPassword(outer);

        bool hasHidden = o.HiddenSize > 0;
        long hiddenSize = o.HiddenSize / 512 * 512;
        if (hasHidden)
        {
            if (hidden is null) throw new ArgumentException("Липсва парола за скрития контейнер.");
            CheckPassword(hidden);
            if (hiddenSize < VolumeLayout.MinDataSize || hiddenSize > dataSize - VolumeLayout.MinDataSize)
                throw new ArgumentException("Неподходящ размер на скрития контейнер.");
            if (outer.Password.AsSpan().SequenceEqual(hidden.Password))
                throw new ArgumentException("Паролата на скрития контейнер трябва да е различна.");
        }

        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            4096, FileOptions.WriteThrough);
        try
        {
            fs.SetLength(size);
            if (o.FillRandom) FillRandom(fs, size, o.Progress);

            using var outerFields = NewFields(isHidden: false,
                volumeSize: dataSize, start: VolumeLayout.DataOffset, hiddenSize: 0);
            WriteHeaderPair(fs, size, hidden: false, outerFields, outer);

            if (hasHidden)
            {
                long hStart = VolumeLayout.HiddenDataStart(size, hiddenSize);
                using var hiddenFields = NewFields(isHidden: true,
                    volumeSize: hiddenSize, start: hStart, hiddenSize: hiddenSize);
                WriteHeaderPair(fs, size, hidden: true, hiddenFields, hidden!);
            }
            fs.Flush(true);
        }
        catch
        {
            fs.Dispose();
            TryDelete(path); // само файла, който току-що създадохме
            throw;
        }
    }

    /// <summary>
    /// Б6: криптиран дял/цял диск (флашка) във формата на VeraCrypt. <paramref name="win32Path"/> –
    /// „\\?\GLOBALROOT\Device\HarddiskN\PartitionM“. Пише цели групи от 128 KB (дисковете искат подравнени
    /// записи): отпред – нормалната заглавна част + случайни данни, отзад – резервната. При
    /// <paramref name="fillRandom"/> целият дял се пълни със случайни данни (старите данни на флашката се
    /// унищожават; бавно), иначе – само заглавните групи (бързо, но старото съдържание остава в неизползваното
    /// място до презаписване). Иска админ права. Връща размера на дяла, който е ползван.
    /// </summary>
    public static long CreateOnDevice(string win32Path, Credentials c, bool fillRandom, IProgress<double>? progress = null,
        Credentials? hidden = null, long hiddenSize = 0)
    {
        CheckPassword(c);
        using var h = Disk.Disks.Open(win32Path, 0xC0000000 /* GENERIC_READ | GENERIC_WRITE */);
        if (h.IsInvalid)
            throw new IOException($"Дялът не може да се отвори за запис (грешка {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}).");
        long size = Disk.Disks.Length(h) / 4096 * 4096;
        long dataSize = VolumeLayout.NormalDataSize(size);
        if (dataSize < VolumeLayout.MinDataSize) throw new ArgumentException("Дялът е твърде малък.");

        // Скрит контейнер вътре (по желание) – в края на данните, както при файл-контейнерите.
        bool hasHidden = hiddenSize > 0;
        hiddenSize = hiddenSize / 4096 * 4096;
        if (hasHidden)
        {
            if (hidden is null) throw new ArgumentException("Липсва парола за скрития контейнер.");
            CheckPassword(hidden);
            if (hiddenSize < VolumeLayout.MinDataSize || hiddenSize > dataSize - VolumeLayout.MinDataSize)
                throw new ArgumentException("Неподходящ размер на скрития контейнер.");
            if (c.Password.AsSpan().SequenceEqual(hidden.Password))
                throw new ArgumentException("Паролата на скрития контейнер трябва да е различна.");
        }

        using var fs = new FileStream(h, FileAccess.ReadWrite, 0, false);
        if (fillRandom) FillRandom(fs, size, progress);

        using var f = NewFields(isHidden: false, volumeSize: dataSize, start: VolumeLayout.DataOffset, hiddenSize: 0);
        using var hf = hasHidden
            ? NewFields(isHidden: true, volumeSize: hiddenSize, start: VolumeLayout.HiddenDataStart(size, hiddenSize), hiddenSize: hiddenSize)
            : null;
        var group = new byte[VolumeLayout.HeaderGroupSize];
        // Отпред: [0..64K) – нормалната заглавна част; [64K..128K) – скритата или случайни данни.
        // Отзад: същото за резервните (всяка с друга сол). Цели групи – дисковете искат подравнени записи.
        foreach (long at in new[] { 0L, size - VolumeLayout.HeaderGroupSize })
        {
            RandomNumberGenerator.Fill(group);
            HeaderCodec.Encrypt(f, c.Password, c.Prf, c.Pim).CopyTo(group, 0);
            if (hf != null) HeaderCodec.Encrypt(hf, hidden!.Password, hidden.Prf, hidden.Pim).CopyTo(group, (int)VolumeLayout.HeaderSlotSize);
            WriteAt(fs, at, group);
        }
        fs.Flush(true);
        progress?.Report(1);
        return size;
    }

    /// <summary>
    /// Записва заглавните части на СКРИТ контейнер в съществуващ файл (филм-контейнер): основна на 64 KB,
    /// резервна на (размер − 64 KB); данните са [hiddenStart, hiddenStart + hiddenSize). Друго не се пипа.
    /// </summary>
    public static void WriteHiddenHeaders(string path, long hiddenStart, long hiddenSize, Credentials c)
    {
        CheckPassword(c);
        using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.WriteThrough);
        if (hiddenStart % 512 != 0 || hiddenSize % 512 != 0 || hiddenStart + hiddenSize > fs.Length - VolumeLayout.HeaderGroupSize)
            throw new ArgumentException("Неподходящо място за скрития контейнер.");
        using var f = NewFields(isHidden: true, volumeSize: hiddenSize, start: hiddenStart, hiddenSize: hiddenSize);
        WriteHeaderPair(fs, fs.Length, hidden: true, f, c);
        fs.Flush(true);
    }

    private static HeaderFields NewFields(bool isHidden, long volumeSize, long start, long hiddenSize) => new()
    {
        HiddenVolumeSize = (ulong)hiddenSize,
        VolumeSize = (ulong)volumeSize,
        EncryptedAreaStart = (ulong)start,
        EncryptedAreaLength = (ulong)volumeSize,
        MasterKeyData = RandomNumberGenerator.GetBytes(VolumeLayout.MasterKeyDataSize),
    };

    private static void FillRandom(Stream fs, long size, IProgress<double>? progress)
    {
        var buf = new byte[IoChunk];
        fs.Position = 0;
        for (long done = 0; done < size;)
        {
            int n = (int)Math.Min(buf.Length, size - done);
            RandomNumberGenerator.Fill(buf.AsSpan(0, n));
            fs.Write(buf, 0, n);
            done += n;
            progress?.Report((double)done / size);
        }
    }

    // ---------------- Отваряне ----------------

    /// <summary>
    /// Опитва нормалната заглавна част, после скритата (както VeraCrypt).
    /// Връща null при грешна парола. Не пише нищо по файла.
    /// </summary>
    public static OpenedHeader? TryOpen(string path, Credentials c, bool tryHidden = true)
    {
        using var fs = OpenVolume(path, write: false, out _);
        var buf = new byte[VolumeLayout.HeaderSize];

        foreach (bool hidden in tryHidden ? new[] { false, true } : new[] { false })
        {
            ReadAt(fs, VolumeLayout.PrimaryHeaderOffset(hidden), buf);
            var f = HeaderCodec.TryDecrypt(buf, c.Password, c.Prf, c.Pim);
            if (f != null) return new OpenedHeader(hidden, f);
        }
        return null;
    }

    // ---------------- Смяна на паролата ----------------

    /// <summary>
    /// Сменя паролата (и/или PIM, ключовите файлове). Прекриптира се само заглавната част
    /// (основна + резервна) – секунди. Работи и докато контейнерът е монтиран.
    /// </summary>
    public static bool ChangePassword(string path, Credentials oldC, Credentials newC)
    {
        CheckPassword(newC);
        using var opened = TryOpen(path, oldC);
        if (opened is null) return false;

        using var fs = OpenVolume(path, write: true, out long size);
        WriteHeaderPair(fs, size, opened.IsHiddenSlot, opened.Fields, newC);
        fs.Flush(true);
        return true;
    }

    /// <summary>
    /// Отваря контейнера за четене/запис: файл или дял/цял диск („\Device\HarddiskN\PartitionM“ – Б6).
    /// <paramref name="size"/> – размерът, от който се смятат резервните заглавни части (при дял – закръглен
    /// надолу до 4096, точно както в <see cref="CreateOnDevice"/>).
    /// </summary>
    private static FileStream OpenVolume(string path, bool write, out long size)
    {
        if (Driver.VeraCryptDriver.IsDevicePath(path))
        {
            var h = Disk.Disks.Open(@"\\?\GLOBALROOT" + path, write ? 0xC0000000 : 0x80000000);
            if (h.IsInvalid)
                throw new IOException($"Дялът не може да се отвори (грешка {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}).");
            size = Disk.Disks.Length(h) / 4096 * 4096;
            return new FileStream(h, write ? FileAccess.ReadWrite : FileAccess.Read, 0, false);
        }
        var fs = write
            ? new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite, 4096, FileOptions.WriteThrough)
            : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        size = fs.Length;
        return fs;
    }

    private static void WriteHeaderPair(Stream fs, long fileSize, bool hidden, HeaderFields f, Credentials c)
    {
        // Основната и резервната заглавна част са с различна сол – както във VeraCrypt.
        WriteAt(fs, VolumeLayout.PrimaryHeaderOffset(hidden), HeaderCodec.Encrypt(f, c.Password, c.Prf, c.Pim));
        WriteAt(fs, VolumeLayout.BackupHeaderOffset(fileSize, hidden), HeaderCodec.Encrypt(f, c.Password, c.Prf, c.Pim));
    }

    // ---------------- Ключ за възстановяване ----------------

    /// <summary>
    /// Записва копие на заглавната част, заключено с паролата за възстановяване, вътре в слота
    /// на заглавната част (за VeraCrypt това са случайни данни). Ключът за данните не се сменя
    /// при смяна на паролата, затова копието остава валидно.
    /// </summary>
    public static bool WriteEmbeddedRecovery(string path, Credentials current, Credentials recovery)
    {
        CheckPassword(recovery);
        using var opened = TryOpen(path, current);
        if (opened is null) return false;
        using var fs = OpenVolume(path, write: true, out _);
        WriteAt(fs, RecoveryOffset(opened.IsHiddenSlot),
            HeaderCodec.Encrypt(opened.Fields, recovery.Password, recovery.Prf, recovery.Pim));
        fs.Flush(true);
        return true;
    }

    /// <summary>Копие на заглавната част като отделен файл (512 байта), заключено с паролата за възстановяване.</summary>
    public static byte[]? ExportRecoveryHeader(string path, Credentials current, Credentials recovery)
    {
        CheckPassword(recovery);
        using var opened = TryOpen(path, current);
        return opened is null ? null
            : HeaderCodec.Encrypt(opened.Fields, recovery.Password, recovery.Prf, recovery.Pim);
    }

    /// <summary>
    /// Възстановяване с паролата от хартията: чете вграденото копие (или подаденото от файл)
    /// и записва основна + резервна заглавна част с новата парола.
    /// </summary>
    public static bool RestoreWithRecovery(string path, Credentials recovery, Credentials newC,
        byte[]? exportedHeader = null)
    {
        CheckPassword(newC);
        using var fs = OpenVolume(path, write: true, out long volSize);
        var buf = new byte[VolumeLayout.HeaderSize];

        var candidates = exportedHeader != null
            ? new[] { (data: (byte[]?)exportedHeader, hidden: (bool?)null) }
            : new[] { (data: (byte[]?)null, hidden: (bool?)false), (data: null, hidden: true) };

        foreach (var (data, hiddenSlot) in candidates)
        {
            if (data != null) data.AsSpan(0, VolumeLayout.HeaderSize).CopyTo(buf);
            else ReadAt(fs, RecoveryOffset(hiddenSlot!.Value), buf);

            using var f = HeaderCodec.TryDecrypt(buf, recovery.Password, recovery.Prf, recovery.Pim);
            if (f is null) continue;
            WriteHeaderPair(fs, volSize, f.IsHidden, f, newC);
            fs.Flush(true);
            return true;
        }
        return false;
    }

    public static long RecoveryOffset(bool hidden) =>
        VolumeLayout.PrimaryHeaderOffset(hidden) + VolumeLayout.RecoveryOffsetInSlot;

    // ---------------- Данни (за тестове и инструменти) ----------------

    /// <summary>Чете и декриптира част от данните (offset/length – в рамките на контейнера, кратни на 512).</summary>
    public static byte[] ReadData(string path, HeaderFields f, long offset, int length)
    {
        CheckDataRange(f, offset, length);
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buf = new byte[length];
        ReadAt(fs, (long)f.EncryptedAreaStart + offset, buf);
        using var xts = new XtsAes(f.DataKey);
        xts.Decrypt(buf, f.FirstDataUnitNo + (ulong)(offset / XtsAes.DataUnitSize));
        return buf;
    }

    /// <summary>Криптира и записва данни в контейнера (offset/length – кратни на 512).</summary>
    public static void WriteData(string path, HeaderFields f, long offset, ReadOnlySpan<byte> plain)
    {
        CheckDataRange(f, offset, plain.Length);
        var buf = plain.ToArray();
        using (var xts = new XtsAes(f.DataKey))
            xts.Encrypt(buf, f.FirstDataUnitNo + (ulong)(offset / XtsAes.DataUnitSize));
        using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite,
            4096, FileOptions.WriteThrough);
        WriteAt(fs, (long)f.EncryptedAreaStart + offset, buf);
        fs.Flush(true);
    }

    private static void CheckDataRange(HeaderFields f, long offset, int length)
    {
        if (offset % 512 != 0 || length % 512 != 0 || offset < 0 ||
            (ulong)(offset + length) > f.EncryptedAreaLength)
            throw new ArgumentOutOfRangeException(nameof(offset));
    }

    // ---------------- Помощни ----------------

    private static void CheckPassword(Credentials c)
    {
        var err = HeaderCodec.ValidatePassword(c.Password, c.Pim);
        if (err != null) throw new ArgumentException(err);
    }

    private static void ReadAt(Stream fs, long offset, Span<byte> buf)
    {
        fs.Position = offset;
        fs.ReadExactly(buf);
    }

    private static void WriteAt(Stream fs, long offset, ReadOnlySpan<byte> data)
    {
        fs.Position = offset;
        fs.Write(data);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* нищо */ }
    }
}
