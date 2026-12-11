using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace MaxaVault.Cleanup;

/// <summary>
/// „Последни“ на Windows и Office: .lnk файлове в %APPDATA%\Microsoft\Windows\Recent и
/// %APPDATA%\Microsoft\Office\Recent, които сочат към контейнера. Заедно с всеки .lnk се маха
/// и записът му в Explorer\RecentDocs (там е само името на .lnk файла).
/// </summary>
public sealed class RecentLinksSource(IEnumerable<string>? folders = null, RegistryKey? userRoot = null,
    string recentDocsPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs") : ITraceSource
{
    private readonly RegistryKey _user = userRoot ?? Registry.CurrentUser;
    private readonly string[] _folders = (folders ??
    [
        Environment.GetFolderPath(Environment.SpecialFolder.Recent),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Office\Recent"),
    ]).ToArray();

    public IEnumerable<TraceItem> Find(TraceContext ctx)
    {
        var items = new List<TraceItem>();
        var lnkNames = new List<string>();
        foreach (var folder in _folders.Where(Directory.Exists))
        {
            foreach (var f in Directory.EnumerateFiles(folder, "*.lnk"))
            {
                string? target;
                try { target = LnkTarget(File.ReadAllBytes(f), ctx); }
                catch (IOException) { continue; }
                if (target == null) continue;
                lnkNames.Add(Path.GetFileName(f));
                string file = f;
                items.Add(new TraceItem("„Последни“ файлове", folder, target, () => File.Delete(file)));
            }
        }

        // RecentDocs: стойности с името на някой от горните .lnk.
        if (lnkNames.Count > 0)
        {
            var keys = new List<string> { recentDocsPath };
            using (var rd = _user.OpenSubKey(recentDocsPath))
                if (rd != null) keys.AddRange(rd.GetSubKeyNames().Select(s => $@"{recentDocsPath}\{s}"));
            foreach (var kp in keys)
            {
                using var k = _user.OpenSubKey(kp);
                if (k == null) continue;
                foreach (var n in k.GetValueNames().Where(n => uint.TryParse(n, out _)))
                {
                    if (k.GetValue(n) is not byte[] d) continue;
                    var lnk = lnkNames.FirstOrDefault(l => RegistryTools.ContainsUnicode(d, l));
                    if (lnk == null) continue;
                    string keyPath = kp, name = n;
                    items.Add(new TraceItem("Explorer – RecentDocs", @"HKCU\" + keyPath, lnk,
                        () => RegistryTools.RemoveMruValue(_user, keyPath, name)));
                }
            }
        }
        return items;
    }

    /// <summary>
    /// Пътят, към който сочи .lnk (LinkInfo → LocalBasePath), ако е на контейнера; иначе null.
    /// Ако LinkInfo липсва, гледа shell item на диска в IDList.
    /// </summary>
    internal static string? LnkTarget(byte[] b, TraceContext ctx)
    {
        if (b.Length < 0x4C || BitConverter.ToUInt32(b, 0) != 0x4C) return null;
        uint flags = BitConverter.ToUInt32(b, 0x14);
        int pos = 0x4C;
        if ((flags & 0x1) != 0) pos += 2 + BitConverter.ToUInt16(b, pos); // LinkTargetIDList
        if ((flags & 0x2) != 0 && pos + 0x1C <= b.Length)                  // LinkInfo
        {
            int li = pos;
            uint headerSize = BitConverter.ToUInt32(b, li + 4);
            uint liFlags = BitConverter.ToUInt32(b, li + 8);
            if ((liFlags & 0x1) != 0)
            {
                string? path = null;
                if (headerSize >= 0x24)
                {
                    int uoff = (int)BitConverter.ToUInt32(b, li + 0x1C);
                    if (uoff > 0) path = ReadUnicodeZ(b, li + uoff);
                }
                if (string.IsNullOrEmpty(path))
                    path = ReadAnsiZ(b, li + (int)BitConverter.ToUInt32(b, li + 0x10));
                return ctx.IsContainerPath(path) ? path : null;
            }
        }
        return RegistryTools.ContainsDriveItem(b, ctx) ? "(папка или файл на контейнера)" : null;
    }

    private static string ReadAnsiZ(byte[] b, int at)
    {
        int end = at;
        while (end < b.Length && b[end] != 0) end++;
        return Encoding.Default.GetString(b, at, end - at);
    }

    private static string ReadUnicodeZ(byte[] b, int at)
    {
        int end = at;
        while (end + 1 < b.Length && (b[end] != 0 || b[end + 1] != 0)) end += 2;
        return Encoding.Unicode.GetString(b, at, end - at);
    }
}

/// <summary>
/// Jump Lists (списъците при десен бутон върху програма в лентата и „Бърз достъп“ на Explorer).
/// За познатите програми записите се махат поотделно през функциите на Windows
/// (IApplicationDocumentLists / IApplicationDestinations) – останалите файлове остават.
/// Списъци на непознати програми, които съдържат контейнера, само се показват.
/// </summary>
public sealed class JumpListSource(IEnumerable<string>? appIds = null, string? automaticDestinationsFolder = null) : ITraceSource
{
    public static readonly string[] KnownAppIds =
    [
        "Microsoft.Windows.Explorer",
        "Microsoft.Office.EXCEL.EXE.15", "Microsoft.Office.WINWORD.EXE.15", "Microsoft.Office.POWERPNT.EXE.15",
        "Microsoft.Office.MSACCESS.EXE.15", "Microsoft.Office.ONENOTE.EXE.15", "Microsoft.Office.OUTLOOK.EXE.15",
        @"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\notepad.exe",
        @"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\mspaint.exe",
        @"{6D809377-6AF0-444B-8957-A3773F02200E}\Windows NT\Accessories\wordpad.exe",
    ];

    private readonly string[] _appIds = (appIds ?? KnownAppIds).ToArray();
    private readonly string _autoDest = automaticDestinationsFolder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Recent\AutomaticDestinations");

    public IEnumerable<TraceItem> Find(TraceContext ctx)
    {
        var items = new List<TraceItem>();
        foreach (var appId in _appIds)
        {
            foreach (var (path, _) in JumpListNative.List(appId))
            {
                if (!ctx.IsContainerPath(path)) continue;
                string id = appId, p = path;
                items.Add(new TraceItem("Jump List", ShortAppName(id), p, () => JumpListNative.Remove(id, p)));
            }
        }

        // Други програми: файлът съдържа пътя, но програмата не е позната – само за сведение.
        if (Directory.Exists(_autoDest))
        {
            foreach (var f in Directory.EnumerateFiles(_autoDest, "*.automaticDestinations-ms"))
            {
                byte[] d;
                try { d = File.ReadAllBytes(f); } catch (IOException) { continue; }
                if (!RegistryTools.ContainsUnicodePath(d, ctx)) continue;
                items.Add(new TraceItem("Jump List – файл, който съдържа контейнера", _autoDest, Path.GetFileName(f),
                    () => { }) { ReportOnly = true });
            }
        }
        return items;
    }

    private static string ShortAppName(string appId) =>
        appId.Contains('\\') ? Path.GetFileName(appId) : appId.Replace("Microsoft.Office.", "").Replace(".EXE.15", "");
}

/// <summary>
/// Prefetch (C:\Windows\Prefetch\*.pf): Windows помни кои файлове е чела всяка програма при пускане.
/// Махат се .pf файловете, в които се споменава томът на контейнера („\DEVICE\VERACRYPTVOLUMEX“).
/// Prefetch е само ускорител – Windows си го създава отново. Иска админ права.
/// </summary>
public sealed class PrefetchSource(string? folder = null) : ITraceSource
{
    private readonly string _folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Prefetch");

    public IEnumerable<TraceItem> Find(TraceContext ctx)
    {
        var items = new List<TraceItem>();
        if (!Directory.Exists(_folder)) return items;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(_folder, "*.pf").ToList(); }
        catch (UnauthorizedAccessException) { return items; }

        var needles = ctx.Letters.Select(l => Encoding.Unicode.GetBytes(@"\VERACRYPTVOLUME" + l))
            .Concat(ctx.VolumeSerials.Select(s => Encoding.Unicode.GetBytes($"-{s:x8}}}")))
            .ToList();
        foreach (var f in files)
        {
            byte[] data;
            try { data = Prefetch.ReadDecompressed(f); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { continue; }
            if (!needles.Any(n => data.AsSpan().IndexOf(n) >= 0)) continue;
            string file = f;
            items.Add(new TraceItem("Prefetch", _folder, Path.GetFileName(f), () => File.Delete(file)));
        }
        return items;
    }
}

internal static class Prefetch
{
    /// <summary>Windows 10 пази .pf компресирани (подпис „MAM\x04“, Xpress Huffman).</summary>
    public static byte[] ReadDecompressed(string path)
    {
        var b = File.ReadAllBytes(path);
        if (b.Length < 8 || b[0] != 'M' || b[1] != 'A' || b[2] != 'M') return b;
        uint size = BitConverter.ToUInt32(b, 4);
        if (size > 64 * 1024 * 1024) throw new InvalidDataException();
        var outBuf = new byte[size];
        const ushort XpressHuff = 4;
        if (RtlGetCompressionWorkSpaceSize(XpressHuff, out uint ws, out _) != 0) throw new InvalidDataException();
        var work = new byte[ws];
        int st = RtlDecompressBufferEx(XpressHuff, outBuf, (uint)outBuf.Length, b.AsSpan(8).ToArray(), (uint)(b.Length - 8), out uint final, work);
        if (st != 0) throw new InvalidDataException();
        return outBuf.AsSpan(0, (int)final).ToArray();
    }

    [DllImport("ntdll.dll")]
    private static extern int RtlGetCompressionWorkSpaceSize(ushort format, out uint bufferWorkSpaceSize, out uint fragmentWorkSpaceSize);

    [DllImport("ntdll.dll")]
    private static extern int RtlDecompressBufferEx(ushort format, byte[] uncompressed, uint uncompressedSize,
        byte[] compressed, uint compressedSize, out uint finalUncompressedSize, byte[] workSpace);
}
