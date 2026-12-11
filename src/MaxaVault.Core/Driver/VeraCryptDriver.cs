using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using MaxaVault.Core.Volume;
using Microsoft.Win32.SafeHandles;

namespace MaxaVault.Core.Driver;

/// <summary>Резултат от монтиране.</summary>
public enum MountStatus
{
    Success,
    WrongPassword,
    AlreadyMounted,
    LetterInUse,
    FileInUse,
    FileNotFound,
    DriverNotFound,
    DriverVersionMismatch,
    Failed,
}

public sealed record MountResult(MountStatus Status, int DriverCode = 0, int Win32Error = 0,
    bool FilesystemDirty = false, bool ReadOnlyForced = false)
{
    public bool Ok => Status == MountStatus.Success;
}

public sealed class MountOptions
{
    public bool ReadOnly { get; init; }
    public bool Removable { get; init; }

    /// <summary>Обявяване пред Mount Manager на Windows (нормално – да; при форматиране на нов контейнер – не).</summary>
    public bool UseMountManager { get; init; } = true;

    /// <summary>Известие към Explorer, че има нов диск.</summary>
    public bool NotifyExplorer { get; init; } = true;

    /// <summary>
    /// Изключителен достъп до файла. По подразбиране НЕ – за да може MaxaVault да сменя паролата
    /// и да записва ключа за възстановяване, докато контейнерът е отворен. Изтриването на файла
    /// и при двата режима е блокирано, докато е монтиран.
    /// </summary>
    public bool ExclusiveAccess { get; init; }

    /// <summary>Парола за скрития контейнер – защитава го от презаписване, докато е отворен външният.</summary>
    public Credentials? ProtectHidden { get; init; }
}

public sealed record MountedVolume(char Letter, string Path, ulong Size, bool IsHidden);

/// <summary>
/// Директна връзка с драйвера на VeraCrypt (\\.\VeraCrypt) през DeviceIoControl.
/// Паролата се подава само в паметта (никога в командния ред) и се зачиства веднага.
/// Структурите съответстват на src/Common/Apidrvr.h от VeraCrypt 1.26.31 (#pragma pack(1)).
/// </summary>
public static class VeraCryptDriver
{
    /// <summary>Версията на драйвера, за която са структурите (VERSION_NUM).</summary>
    public const int SupportedVersion = 0x0126;

    private const string DevicePath = @"\\.\VeraCrypt";
    private const int MaxPath = 260;
    private const int PasswordStructSize = 4 + (HeaderCodec.MaxPasswordBytes + 1) + 3; // 136
    private const int VolumeIdSize = 32;

    // Грешки на драйвера (Tcdefs.h)
    private const int ERR_PASSWORD_WRONG = 3, ERR_FILES_OPEN = 6, ERR_VOL_ALREADY_MOUNTED = 21, ERR_FILE_OPEN_FAILED = 23;

    // PRF номера (Crypto.h): SHA512 = 1, WHIRLPOOL, SHA256 = 3 ...
    public static int PrfId(Prf prf) => prf == Prf.Sha512 ? 1 : 3;

    private static uint Ioctl(int code) => (0x22u << 16) | ((uint)(0x800 + code) << 2);
    private static readonly uint IOCTL_GET_DRIVER_VERSION = Ioctl(1);
    private static readonly uint IOCTL_MOUNT_VOLUME = Ioctl(3);
    private static readonly uint IOCTL_UNMOUNT_VOLUME = Ioctl(4);
    private static readonly uint IOCTL_GET_MOUNTED_VOLUMES = Ioctl(6);

    // ---------------- MOUNT_STRUCT ----------------

    /// <summary>Отмествания в MOUNT_STRUCT (pack 1). Проверява се общият размер = 982.</summary>
    internal static class Mount
    {
        public const int nReturnCode = 0, FilesystemDirty = 4, ReadOnlyAfterAccessDenied = 8, ReadOnlyAfterWriteProtected = 12;
        public const int wszVolume = 16;
        public const int VolumePassword = wszVolume + MaxPath * 2;                       // 536
        public const int bCache = VolumePassword + PasswordStructSize;                   // 672
        public const int nDosDriveNo = bCache + 4;
        public const int BytesPerSector = nDosDriveNo + 4;
        public const int bMountReadOnly = BytesPerSector + 4;
        public const int bMountRemovable = bMountReadOnly + 4;
        public const int bExclusiveAccess = bMountRemovable + 4;
        public const int bMountManager = bExclusiveAccess + 4;
        public const int bPreserveTimestamp = bMountManager + 4;
        public const int bPartitionInInactiveSysEncScope = bPreserveTimestamp + 4;
        public const int nPartitionInInactiveSysEncScopeDriveNo = bPartitionInInactiveSysEncScope + 4;
        public const int SystemFavorite = nPartitionInInactiveSysEncScopeDriveNo + 4;
        public const int bProtectHiddenVolume = SystemFavorite + 4;
        public const int ProtectedHidVolPassword = bProtectHiddenVolume + 4;            // 720
        public const int UseBackupHeader = ProtectedHidVolPassword + PasswordStructSize; // 856
        public const int RecoveryMode = UseBackupHeader + 4;
        public const int pkcs5_prf = RecoveryMode + 4;
        public const int ProtectedHidVolPkcs5Prf = pkcs5_prf + 4;
        public const int ReadOnlyAfterPartialSysEnc = ProtectedHidVolPkcs5Prf + 4;
        public const int BytesPerPhysicalSector = ReadOnlyAfterPartialSysEnc + 4;
        public const int VolumePim = BytesPerPhysicalSector + 4;
        public const int ProtectedHidVolPim = VolumePim + 4;
        public const int wszLabel = ProtectedHidVolPim + 4;                              // 888
        public const int bIsNTFS = wszLabel + 33 * 2;
        public const int bDriverSetLabel = bIsNTFS + 4;
        public const int bCachePim = bDriverSetLabel + 4;
        public const int MaximumTransferLength = bCachePim + 4;
        public const int MaximumPhysicalPages = MaximumTransferLength + 4;
        public const int AlignmentMask = MaximumPhysicalPages + 4;
        public const int VolumeMasterKeyVulnerable = AlignmentMask + 4;
        public const int Size = VolumeMasterKeyVulnerable + 4;                           // 982
    }

    internal const int UnmountStructSize = 16;
    internal const int MountListStructSize =
        4 + 26 * MaxPath * 2 + 26 * 33 * 2 + 26 * VolumeIdSize * 2 + 26 * 8 + 26 * 4 * 3; // 17424

    // ---------------- Публично ----------------

    public static bool IsAvailable
    {
        get
        {
            using var h = Open();
            return !h.IsInvalid;
        }
    }

    /// <summary>Версията на инсталирания драйвер (напр. 0x0126) или -1.</summary>
    public static int GetDriverVersion()
    {
        using var h = Open();
        if (h.IsInvalid) return -1;
        var buf = Marshal.AllocHGlobal(4);
        try
        {
            return NativeMethods.DeviceIoControl(h, IOCTL_GET_DRIVER_VERSION, IntPtr.Zero, 0, buf, 4, out _, IntPtr.Zero)
                ? Marshal.ReadInt32(buf) : -1;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>Монтира файл-контейнер като буква на диск.</summary>
    public static MountResult MountFile(string containerPath, char letter, Credentials c, MountOptions? o = null)
    {
        o ??= new MountOptions();
        letter = char.ToUpperInvariant(letter);
        if (letter < 'A' || letter > 'Z') throw new ArgumentOutOfRangeException(nameof(letter));
        // Б6: дял/цяла флашка – „\Device\HarddiskN\PartitionM“ (драйверът го приема направо, както VeraCrypt).
        bool device = IsDevicePath(containerPath);
        var full = device ? containerPath : Path.GetFullPath(containerPath);
        if (!device && !File.Exists(full)) return new MountResult(MountStatus.FileNotFound);
        if (full.Length >= MaxPath) throw new PathTooLongException();
        if (UsedLetters().Contains(letter))
            return new MountResult(MountStatus.LetterInUse);

        using var h = Open();
        if (h.IsInvalid) return new MountResult(MountStatus.DriverNotFound);
        if (GetDriverVersion() != SupportedVersion) return new MountResult(MountStatus.DriverVersionMismatch);

        // При споделен достъп драйверът не пречи на второ монтиране на същия файл – това би
        // повредило файловата система, затова проверяваме сами (и за външния/скрития от един файл).
        if (GetMounted().Any(v => string.Equals(IsDevicePath(v.Path) ? v.Path : Path.GetFullPath(v.Path), full,
                StringComparison.OrdinalIgnoreCase)))
            return new MountResult(MountStatus.AlreadyMounted);

        var (bps, readOnlyHost) = device ? (512, false) : HostInfo(full);
        var buf = Marshal.AllocHGlobal(Mount.Size);
        try
        {
            bool exclusive = o.ExclusiveAccess;
        retry:
            Zero(buf, Mount.Size);
            WriteWString(buf, Mount.wszVolume, full, MaxPath);
            WritePassword(buf, Mount.VolumePassword, c.Password);
            Marshal.WriteInt32(buf, Mount.bCache, 0);   // никакъв кеш на пароли
            Marshal.WriteInt32(buf, Mount.bCachePim, 0);
            Marshal.WriteInt32(buf, Mount.nDosDriveNo, letter - 'A');
            Marshal.WriteInt32(buf, Mount.BytesPerSector, bps);
            Marshal.WriteInt32(buf, Mount.BytesPerPhysicalSector, bps);
            Marshal.WriteInt32(buf, Mount.MaximumTransferLength, 65536);
            Marshal.WriteInt32(buf, Mount.MaximumPhysicalPages, 17);
            Marshal.WriteInt32(buf, Mount.bMountReadOnly, o.ReadOnly || readOnlyHost ? 1 : 0);
            Marshal.WriteInt32(buf, Mount.bMountRemovable, o.Removable ? 1 : 0);
            Marshal.WriteInt32(buf, Mount.bExclusiveAccess, exclusive ? 1 : 0);
            Marshal.WriteInt32(buf, Mount.bMountManager, o.UseMountManager ? 1 : 0);
            Marshal.WriteInt32(buf, Mount.bPreserveTimestamp, 1); // датата на файла не се променя – по-малко следи
            Marshal.WriteInt32(buf, Mount.pkcs5_prf, PrfId(c.Prf));
            Marshal.WriteInt32(buf, Mount.VolumePim, c.Pim);
            if (o.ProtectHidden is { } ph && !o.ReadOnly)
            {
                Marshal.WriteInt32(buf, Mount.bProtectHiddenVolume, 1);
                WritePassword(buf, Mount.ProtectedHidVolPassword, ph.Password);
                Marshal.WriteInt32(buf, Mount.ProtectedHidVolPkcs5Prf, PrfId(ph.Prf));
                Marshal.WriteInt32(buf, Mount.ProtectedHidVolPim, ph.Pim);
            }

            bool ok = NativeMethods.DeviceIoControl(h, IOCTL_MOUNT_VOLUME, buf, Mount.Size, buf, Mount.Size, out _, IntPtr.Zero);
            int win32 = ok ? 0 : Marshal.GetLastWin32Error();
            int code = Marshal.ReadInt32(buf, Mount.nReturnCode);
            bool dirty = Marshal.ReadInt32(buf, Mount.FilesystemDirty) != 0;
            bool roForced = Marshal.ReadInt32(buf, Mount.ReadOnlyAfterAccessDenied) != 0;
            Zero(buf, Mount.Size); // зачистване на паролите в буфера

            if (!ok)
            {
                if (win32 == NativeMethods.ERROR_SHARING_VIOLATION && exclusive)
                {
                    // Файлът е отворен от друг процес (напр. антивирус) – както VeraCrypt: опит без изключителен достъп.
                    exclusive = false;
                    goto retry;
                }
                return new MountResult(win32 == NativeMethods.ERROR_SHARING_VIOLATION ? MountStatus.FileInUse : MountStatus.Failed,
                    code, win32);
            }
            if (code != 0)
            {
                return new MountResult(code switch
                {
                    ERR_PASSWORD_WRONG => MountStatus.WrongPassword,
                    ERR_VOL_ALREADY_MOUNTED => MountStatus.AlreadyMounted,
                    ERR_FILE_OPEN_FAILED => MountStatus.FileInUse,
                    _ => MountStatus.Failed,
                }, code);
            }

            if (o.NotifyExplorer) Broadcast(NativeMethods.DBT_DEVICEARRIVAL, letter);
            return new MountResult(MountStatus.Success, 0, 0, dirty, roForced);
        }
        finally
        {
            Zero(buf, Mount.Size);
            Marshal.FreeHGlobal(buf);
        }
    }

    /// <summary>
    /// Демонтира буквата. force = да затвори въпреки отворените файлове (паника).
    /// Връща 0 при успех, иначе код на грешката от драйвера (6 = има отворени файлове).
    /// </summary>
    public static int Dismount(char letter, bool force, bool notifyExplorer = true, int retries = 10, int retryDelayMs = 200)
    {
        letter = char.ToUpperInvariant(letter);
        using var h = Open();
        if (h.IsInvalid) return -1;

        if (notifyExplorer) Broadcast(NativeMethods.DBT_DEVICEREMOVEPENDING, letter);
        var buf = Marshal.AllocHGlobal(UnmountStructSize);
        try
        {
            int code;
            int attempt = 0;
            do
            {
                // Explorer, търсачката или антивирусът често държат диска за части от секундата –
                // VeraCrypt също опитва няколко пъти, преди да се откаже.
                if (attempt > 0) Thread.Sleep(retryDelayMs);
                Zero(buf, UnmountStructSize);
                Marshal.WriteInt32(buf, 0, letter - 'A');
                Marshal.WriteInt32(buf, 4, force ? 1 : 0);
                if (!NativeMethods.DeviceIoControl(h, IOCTL_UNMOUNT_VOLUME, buf, UnmountStructSize, buf, UnmountStructSize, out _, IntPtr.Zero))
                    return -2;
                code = Marshal.ReadInt32(buf, 12);
            } while (code == ERR_FILES_OPEN && !force && ++attempt < retries);

            if (code == 0 && notifyExplorer) Broadcast(NativeMethods.DBT_DEVICEREMOVECOMPLETE, letter);
            else if (code == ERR_FILES_OPEN && notifyExplorer)
                NativeMethods.SHChangeNotify(NativeMethods.SHCNE_DRIVEADD, NativeMethods.SHCNF_PATHW, $"{letter}:\\", IntPtr.Zero);
            return code;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>Всички контейнери, монтирани в момента от драйвера (и от VeraCrypt, и от MaxaVault).</summary>
    public static IReadOnlyList<MountedVolume> GetMounted()
    {
        var list = new List<MountedVolume>();
        using var h = Open();
        if (h.IsInvalid) return list;
        var buf = Marshal.AllocHGlobal(MountListStructSize);
        try
        {
            Zero(buf, MountListStructSize);
            if (!NativeMethods.DeviceIoControl(h, IOCTL_GET_MOUNTED_VOLUMES, buf, MountListStructSize, buf, MountListStructSize, out _, IntPtr.Zero))
                return list;
            uint mask = (uint)Marshal.ReadInt32(buf, 0);
            int volOff = 4, labelOff = volOff + 26 * MaxPath * 2, idOff = labelOff + 26 * 33 * 2,
                lenOff = idOff + 26 * VolumeIdSize * 2, eaOff = lenOff + 26 * 8, typeOff = eaOff + 26 * 4;
            for (int i = 0; i < 26; i++)
            {
                if ((mask & (1u << i)) == 0) continue;
                string path = Marshal.PtrToStringUni(buf + volOff + i * MaxPath * 2) ?? "";
                if (path.StartsWith(@"\??\")) path = path[4..];
                ulong size = (ulong)Marshal.ReadInt64(buf, lenOff + i * 8);
                int type = Marshal.ReadInt32(buf, typeOff + i * 4);
                list.Add(new MountedVolume((char)('A' + i), path, size, type == 1 /* PROP_VOL_TYPE_HIDDEN */));
            }
            return list;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>
    /// Свободните букви (без A, B, C). Решение на Оги (30.11.2026): първо O, P, Q … Z, а ако те са заети –
    /// N, M … D (далеч от буквите на флашки и дискове, които Windows дава от D нагоре).
    /// </summary>
    public static IReadOnlyList<char> FreeLetters() => OrderFreeLetters(UsedLetters());

    /// <summary>Подрежда свободните букви по правилото на FreeLetters (отделно, за да се тества без драйвер).</summary>
    public static IReadOnlyList<char> OrderFreeLetters(IEnumerable<char> used)
    {
        var u = new HashSet<char>(used.Select(char.ToUpperInvariant));
        var order = Enumerable.Range('O', 'Z' - 'O' + 1).Concat(Enumerable.Range('D', 'N' - 'D' + 1).Reverse());
        return order.Select(i => (char)i).Where(l => !u.Contains(l)).ToList();
    }

    /// <summary>
    /// Заети букви: видимите дискове + мрежовите дискове на потребителя (HKCU\Network).
    /// С админ права Windows НЕ показва мрежовите дискове от обикновената сесия – без тази
    /// проверка контейнерът може да получи буквата на мрежов диск и да не се вижда в Explorer
    /// (открито при теста на съветника, 28.11.2026: Y:/Z: на NAS).
    /// </summary>
    public static HashSet<char> UsedLetters()
    {
        var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
        foreach (var l in NetworkDriveLetters()) used.Add(l);
        return used;
    }

    public static IEnumerable<char> NetworkDriveLetters()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Network");
        if (key == null) yield break;
        foreach (var name in key.GetSubKeyNames())
            if (name.Length == 1 && char.IsLetter(name[0])) yield return char.ToUpperInvariant(name[0]);
    }

    /// <summary>Път на дял/диск („\Device\HarddiskN\PartitionM“), а не на файл.</summary>
    public static bool IsDevicePath(string path) => path.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase);

    // ---------------- Помощни ----------------

    private static SafeFileHandle Open() =>
        NativeMethods.CreateFile(DevicePath, 0, NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
            IntPtr.Zero, NativeMethods.OPEN_EXISTING, 0, IntPtr.Zero);

    private static (int bytesPerSector, bool readOnly) HostInfo(string path)
    {
        try
        {
            var root = Path.GetPathRoot(path)!;
            var di = new DriveInfo(root);
            bool ro = (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;
            return (512, ro && di.IsReady);
        }
        catch { return (512, false); }
    }

    private static void WritePassword(IntPtr buf, int offset, byte[] password)
    {
        if (password.Length > HeaderCodec.MaxPasswordBytes) throw new ArgumentException("Паролата е твърде дълга.");
        Marshal.WriteInt32(buf, offset, password.Length);
        Marshal.Copy(password, 0, buf + offset + 4, password.Length);
    }

    private static void WriteWString(IntPtr buf, int offset, string s, int maxChars)
    {
        var bytes = Encoding.Unicode.GetBytes(s);
        if (bytes.Length / 2 >= maxChars) throw new PathTooLongException();
        Marshal.Copy(bytes, 0, buf + offset, bytes.Length);
    }

    private static void Zero(IntPtr buf, int size)
    {
        unsafe { new Span<byte>((void*)buf, size).Clear(); }
    }

    private static void Broadcast(int message, char letter)
    {
        string root = $"{letter}:\\";
        int ev = message == NativeMethods.DBT_DEVICEARRIVAL ? NativeMethods.SHCNE_DRIVEADD : NativeMethods.SHCNE_DRIVEREMOVED;
        NativeMethods.SHChangeNotify(ev, NativeMethods.SHCNF_PATHW, root, IntPtr.Zero);

        var dbv = new NativeMethods.DEV_BROADCAST_VOLUME
        {
            dbcv_size = Marshal.SizeOf<NativeMethods.DEV_BROADCAST_VOLUME>(),
            dbcv_devicetype = 2,
            dbcv_unitmask = 1 << (letter - 'A'),
        };
        NativeMethods.SendMessageTimeout(new IntPtr(0xFFFF), NativeMethods.WM_DEVICECHANGE, new IntPtr(message),
            ref dbv, 2 /* SMTO_ABORTIFHUNG */, 100, out _);
    }
}
