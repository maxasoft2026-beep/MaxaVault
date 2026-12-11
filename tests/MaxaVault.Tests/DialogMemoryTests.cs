using System.Text;
using MaxaVault.Cleanup;
using Microsoft.Win32;

namespace MaxaVault.Tests;

/// <summary>DialogMemory: маха само записите на MaxaVault.exe и за избраните файлове (в пробен ключ на регистъра).</summary>
public class DialogMemoryTests : IDisposable
{
    private readonly string _base = @"Software\MaxaVaultTest_" + Guid.NewGuid().ToString("N")[..8];
    private string ComDlg => _base + @"\ComDlg32";

    public void Dispose() { try { Registry.CurrentUser.DeleteSubKeyTree(_base, false); } catch { } }

    private static byte[] Entry(string exe, string folder) =>
        [.. Encoding.Unicode.GetBytes(exe + "\0"), 0x14, 0x00, .. Encoding.Unicode.GetBytes(folder + "\0")];

    private static byte[] MruList(params uint[] order) =>
        [.. order.SelectMany(BitConverter.GetBytes), .. BitConverter.GetBytes(uint.MaxValue)];

    [Fact]
    public void Forget_RemovesOnlyOwnEntries_AndChosenFiles()
    {
        using (var k = Registry.CurrentUser.CreateSubKey(ComDlg + @"\LastVisitedPidlMRU"))
        {
            k.SetValue("0", Entry("notepad.exe", @"C:\Docs"), RegistryValueKind.Binary);
            k.SetValue("1", Entry("MaxaVault.exe", @"C:\Users\x\Desktop\Нова папка"), RegistryValueKind.Binary);
            k.SetValue("2", Entry("WINWORD.EXE", @"D:\Work"), RegistryValueKind.Binary);
            k.SetValue("MRUListEx", MruList(1, 0, 2), RegistryValueKind.Binary);
        }
        using (var k = Registry.CurrentUser.CreateSubKey(ComDlg + @"\CIDSizeMRU"))
        {
            k.SetValue("0", Entry("MaxaVault.exe", ""), RegistryValueKind.Binary);
            k.SetValue("MRUListEx", MruList(0), RegistryValueKind.Binary);
        }
        using (var k = Registry.CurrentUser.CreateSubKey(ComDlg + @"\OpenSavePidlMRU\mkv"))
        {
            k.SetValue("0", Encoding.Unicode.GetBytes("xx Independence Day 1996.mkv yy"), RegistryValueKind.Binary);
            k.SetValue("1", Encoding.Unicode.GetBytes("xx other movie.mkv yy"), RegistryValueKind.Binary);
            k.SetValue("MRUListEx", MruList(0, 1), RegistryValueKind.Binary);
        }

        int n = DialogMemory.Forget("MaxaVault.exe", [@"C:\Users\x\Desktop\Нова папка\Independence Day 1996.mkv"],
            Registry.CurrentUser, ComDlg);
        Assert.Equal(3, n);

        using (var k = Registry.CurrentUser.OpenSubKey(ComDlg + @"\LastVisitedPidlMRU")!)
        {
            Assert.Null(k.GetValue("1"));
            Assert.NotNull(k.GetValue("0"));
            Assert.NotNull(k.GetValue("2"));
            Assert.Equal(MruList(0, 2), (byte[])k.GetValue("MRUListEx")!);
        }
        using (var k = Registry.CurrentUser.OpenSubKey(ComDlg + @"\CIDSizeMRU")!) Assert.Null(k.GetValue("0"));
        using (var k = Registry.CurrentUser.OpenSubKey(ComDlg + @"\OpenSavePidlMRU\mkv")!)
        {
            Assert.Null(k.GetValue("0"));
            Assert.NotNull(k.GetValue("1"));
        }
        // Втори път – нищо за махане.
        Assert.Equal(0, DialogMemory.Forget("MaxaVault.exe", null, Registry.CurrentUser, ComDlg));
    }
}
