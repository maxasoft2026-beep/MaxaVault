using System.Diagnostics;
using MaxaVault.Core.Driver;
using MaxaVault.Core.Volume;
using Xunit.Abstractions;

namespace MaxaVault.Tests;

/// <summary>Измерване колко трае отварянето при даден PIM на този компютър (за избора на PIM).</summary>
[Trait("Category", "Calibrate")]
public class CalibrationTests(VeraCryptFixture fx, ITestOutputHelper log) : IClassFixture<VeraCryptFixture>
{
    [Fact]
    public void Measure_MountTime_AtDefaultPim()
    {
        if (!VeraCryptCli.IsInstalled) return;
        var path = Path.Combine(fx.Dir, "calib.hc");
        File.Copy(fx.Tpl5, path);
        // PIM 0 = 500 000 итерации SHA-512 (по подразбиране на VeraCrypt).
        using (var o = Credentials.From(VeraCryptFixture.Pw, 1)) using (var n = Credentials.From(VeraCryptFixture.Pw, 0))
            Assert.True(Container.ChangePassword(path, o, n));

        using var c = Credentials.From(VeraCryptFixture.Pw, 0);
        var sw = Stopwatch.StartNew();
        using (var opened = Container.TryOpen(path, c, tryHidden: false)) Assert.NotNull(opened);
        log.WriteLine($"Нашият код (CNG), 500k итерации: {sw.ElapsedMilliseconds} ms");

        for (int i = 0; i < 2; i++)
        {
            sw.Restart();
            var r = VeraCryptDriver.MountFile(path, fx.Letter, c, new MountOptions { NotifyExplorer = false });
            long ok = sw.ElapsedMilliseconds;
            Assert.True(r.Ok);
            VeraCryptDriver.Dismount(fx.Letter, true, notifyExplorer: false);
            log.WriteLine($"Драйвер, вярна парола, 500k: {ok} ms");
        }

        using var bad = Credentials.From("Greshna-Parola-1234567890", 0);
        sw.Restart();
        Assert.Equal(MountStatus.WrongPassword, VeraCryptDriver.MountFile(path, fx.Letter, bad).Status);
        log.WriteLine($"Драйвер, грешна парола (нормален + скрит опит), 500k: {sw.ElapsedMilliseconds} ms");
    }
}
