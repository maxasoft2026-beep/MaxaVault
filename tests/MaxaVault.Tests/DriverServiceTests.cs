using MaxaVault.Core.Driver;

namespace MaxaVault.Tests;

public class DriverServiceTests
{
    private static string RepoDriver()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "MaxaVault.sln"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src", "MaxaVault.App", "driver", "veracrypt.sys");
    }

    [Fact]
    public void BundledDriver_HasKnownHash()
    {
        Assert.True(DriverService.VerifyFile(RepoDriver()));
    }

    [Fact]
    public void ModifiedDriver_IsRejected()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "mv_test_" + Guid.NewGuid().ToString("N") + ".sys");
        try
        {
            var bytes = File.ReadAllBytes(RepoDriver());
            bytes[bytes.Length / 2] ^= 0x01;
            File.WriteAllBytes(tmp, bytes);
            Assert.False(DriverService.VerifyFile(tmp));
            Assert.False(DriverService.VerifyFile(tmp + ".missing"));
        }
        finally { File.Delete(tmp); }
    }

    [Fact]
    public void BundledPath_IsNextToProgram()
    {
        Assert.Equal(Path.Combine(@"C:\X", "driver", "veracrypt.sys"), DriverService.BundledPath(@"C:\X"));
    }
}
