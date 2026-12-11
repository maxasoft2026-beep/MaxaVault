using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MaxaVault.Core.Driver;

internal static partial class NativeMethods
{
    public const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3;
    public const int ERROR_SHARING_VIOLATION = 32;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec,
        uint disposition, uint flags, IntPtr template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeviceIoControl(SafeFileHandle dev, uint code, IntPtr inBuf, int inSize,
        IntPtr outBuf, int outSize, out int returned, IntPtr overlapped);

    // ---- Известия към Explorer за нов/махнат диск (както BroadcastDeviceChange във VeraCrypt) ----
    public const int SHCNE_DRIVEREMOVED = 0x80, SHCNE_DRIVEADD = 0x100;
    public const uint SHCNF_PATHW = 0x0005, SHCNF_FLUSH = 0x1000;
    public const int WM_DEVICECHANGE = 0x0219;
    public const int DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVEPENDING = 0x8003, DBT_DEVICEREMOVECOMPLETE = 0x8004;

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial void SHChangeNotify(int eventId, uint flags, string item1, IntPtr item2);

    [StructLayout(LayoutKind.Sequential)]
    public struct DEV_BROADCAST_VOLUME
    {
        public int dbcv_size;
        public int dbcv_devicetype; // DBT_DEVTYP_VOLUME = 2
        public int dbcv_reserved;
        public int dbcv_unitmask;
        public short dbcv_flags;
    }

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr wParam, ref DEV_BROADCAST_VOLUME lParam,
        int flags, int timeout, out IntPtr result);
}
