using System.Runtime.InteropServices;
using System.Text;
using MaxaVault.Core.Driver;
using Microsoft.Win32.SafeHandles;

namespace MaxaVault.Core.Disk;

/// <summary>Дял на диск. <see cref="Number"/> 0 = целият диск (без таблица на дяловете).</summary>
public sealed record PartitionInfo(int Number, long Offset, long Length);

/// <summary>Физически диск: номер, модел, размер, вид на връзката, дялове.</summary>
public sealed record DiskInfo(int Number, string Model, long Size, int BusType, bool RemovableMedia,
    IReadOnlyList<PartitionInfo> Partitions, bool IsSystem)
{
    public const int BusUsb = 7, BusSd = 0x0C, BusMmc = 0x0D, BusVirtual = 0x0E, BusFileBackedVirtual = 0x0F;

    /// <summary>Флашка/карта (USB, SD, MMC или сменяем носител).</summary>
    public bool IsRemovable => BusType is BusUsb or BusSd or BusMmc || RemovableMedia;
    /// <summary>Виртуален диск (VHD) – само за тестовете.</summary>
    public bool IsVirtual => BusType is BusVirtual or BusFileBackedVirtual;

    /// <summary>Път за драйвера на VeraCrypt и за CreateFile (\\?\GLOBALROOT\…).</summary>
    public static string DevicePath(int disk, int partition) => $@"\Device\Harddisk{disk}\Partition{partition}";
    public static string Win32Path(int disk, int partition) => @"\\?\GLOBALROOT" + DevicePath(disk, partition);
}

/// <summary>
/// Б6 (29.11.2026): дисковете през IOCTL на Windows (без WMI и външни пакети). Само четене – тук нищо не се
/// променя. Системният диск (на който е Windows) се отбелязва и НИКОГА не се предлага.
/// </summary>
public static class Disks
{
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x2D1400;
    private const uint IOCTL_DISK_GET_LENGTH_INFO = 0x7405C;
    private const uint IOCTL_DISK_GET_DRIVE_LAYOUT_EX = 0x70050;
    private const uint IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS = 0x560000;
    private const uint GENERIC_READ = 0x80000000;

    /// <summary>Всички физически дискове (0…63), които могат да се отворят.</summary>
    public static List<DiskInfo> List()
    {
        var systemDisks = SystemDiskNumbers();
        var list = new List<DiskInfo>();
        for (int n = 0; n < 64; n++)
        {
            var d = Get(n, systemDisks);
            if (d != null) list.Add(d);
        }
        return list;
    }

    public static DiskInfo? Get(int number, HashSet<int>? systemDisks = null)
    {
        systemDisks ??= SystemDiskNumbers();
        using var h = Open($@"\\.\PhysicalDrive{number}", GENERIC_READ);
        if (h.IsInvalid)
        {
            // Без админ права – само заявки без достъп за четене (модел, вид); дяловете не се виждат.
            using var h0 = Open($@"\\.\PhysicalDrive{number}", 0);
            if (h0.IsInvalid) return null;
            var (m0, b0, r0) = Describe(h0);
            return new DiskInfo(number, m0, Length(h0), b0, r0, [], systemDisks.Contains(number));
        }
        var (model, bus, removable) = Describe(h);
        return new DiskInfo(number, model, Length(h), bus, removable, Layout(h), systemDisks.Contains(number));
    }

    /// <summary>Дисковете с Windows, папката на програмата и файла за виртуалната памет – никога не се пипат.</summary>
    public static HashSet<int> SystemDiskNumbers()
    {
        var set = new HashSet<int>();
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.Windows), AppContext.BaseDirectory, "C:\\" })
        {
            try
            {
                var letter = Path.GetPathRoot(root)?[0];
                if (letter is char l) foreach (var (disk, _) in VolumeExtents(l)) set.Add(disk);
            }
            catch { }
        }
        return set;
    }

    /// <summary>Буквата на тома, който започва от дадения дял (или null).</summary>
    public static char? LetterOf(int disk, long partitionOffset)
    {
        foreach (var d in DriveInfo.GetDrives())
        {
            char l = char.ToUpperInvariant(d.Name[0]);
            foreach (var (dn, off) in VolumeExtents(l))
                if (dn == disk && off == partitionOffset) return l;
        }
        return null;
    }

    /// <summary>(диск, отместване) за всяка част от тома с буква <paramref name="letter"/>.</summary>
    public static List<(int Disk, long Offset)> VolumeExtents(char letter)
    {
        var res = new List<(int, long)>();
        using var h = Open($@"\\.\{letter}:", 0);
        if (h.IsInvalid) return res;
        const int size = 8 + 24 * 16;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (!NativeMethods.DeviceIoControl(h, IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS, IntPtr.Zero, 0, buf, size, out _, IntPtr.Zero))
                return res;
            int count = Marshal.ReadInt32(buf, 0);
            for (int i = 0; i < Math.Min(count, 16); i++)
                res.Add((Marshal.ReadInt32(buf, 8 + i * 24), Marshal.ReadInt64(buf, 8 + i * 24 + 8)));
        }
        finally { Marshal.FreeHGlobal(buf); }
        return res;
    }

    public static long Length(SafeFileHandle h)
    {
        var buf = Marshal.AllocHGlobal(8);
        try
        {
            return NativeMethods.DeviceIoControl(h, IOCTL_DISK_GET_LENGTH_INFO, IntPtr.Zero, 0, buf, 8, out _, IntPtr.Zero)
                ? Marshal.ReadInt64(buf) : 0;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private static (string model, int bus, bool removable) Describe(SafeFileHandle h)
    {
        const int outSize = 1024;
        var q = Marshal.AllocHGlobal(12);
        var o = Marshal.AllocHGlobal(outSize);
        try
        {
            Marshal.WriteInt32(q, 0, 0); // StorageDeviceProperty
            Marshal.WriteInt32(q, 4, 0); // PropertyStandardQuery
            Marshal.WriteInt32(q, 8, 0);
            if (!NativeMethods.DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, q, 12, o, outSize, out _, IntPtr.Zero))
                return ("?", 0, false);
            bool removable = Marshal.ReadByte(o, 10) != 0;
            int vendorOff = Marshal.ReadInt32(o, 12), productOff = Marshal.ReadInt32(o, 16);
            int bus = Marshal.ReadInt32(o, 28);
            string Str(int off) => off > 0 && off < outSize ? (Marshal.PtrToStringAnsi(o + off) ?? "").Trim() : "";
            string model = (Str(vendorOff) + " " + Str(productOff)).Trim();
            return (model.Length == 0 ? "?" : model, bus, removable);
        }
        finally { Marshal.FreeHGlobal(q); Marshal.FreeHGlobal(o); }
    }

    private static List<PartitionInfo> Layout(SafeFileHandle h)
    {
        const int size = 48 + 144 * 128;
        var buf = Marshal.AllocHGlobal(size);
        var list = new List<PartitionInfo>();
        try
        {
            if (!NativeMethods.DeviceIoControl(h, IOCTL_DISK_GET_DRIVE_LAYOUT_EX, IntPtr.Zero, 0, buf, size, out _, IntPtr.Zero))
                return list;
            int style = Marshal.ReadInt32(buf, 0), count = Marshal.ReadInt32(buf, 4);
            if (style == 2 /* RAW – без таблица на дяловете */) return list;
            for (int i = 0; i < Math.Min(count, 128); i++)
            {
                int p = 48 + i * 144;
                long start = Marshal.ReadInt64(buf, p + 8), len = Marshal.ReadInt64(buf, p + 16);
                int num = Marshal.ReadInt32(buf, p + 24);
                if (len > 0 && num > 0) list.Add(new PartitionInfo(num, start, len));
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return list;
    }

    internal static SafeFileHandle Open(string path, uint access) =>
        NativeMethods.CreateFile(path, access, NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
            IntPtr.Zero, NativeMethods.OPEN_EXISTING, 0, IntPtr.Zero);

    /// <summary>„SanDisk Ultra – 29,8 ГБ“ (за списъците в програмата).</summary>
    public static string Title(DiskInfo d) => $"{d.Model} – {d.Size / (1024.0 * 1024 * 1024):0.0} GB";

    internal static string Hex(byte[] b) => Convert.ToHexString(b);
    internal static string Ascii(byte[] b) => Encoding.ASCII.GetString(b);
}
