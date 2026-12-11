namespace MaxaVault.Core.Driver;

/// <summary>Затваряне на всички отворени контейнери (изключване на Windows, заспиване, паника).</summary>
public static class ContainerGuard
{
    /// <summary>
    /// Затваря насила всички контейнери, монтирани от драйвера. Не пита и не чака отворените файлове.
    /// Връща колко НЕ успяха да се затворят (0 = всичко е затворено).
    /// </summary>
    public static int CloseAll(bool notifyExplorer = true)
    {
        int failed = 0;
        foreach (var v in VeraCryptDriver.GetMounted())
            if (VeraCryptDriver.Dismount(v.Letter, force: true, notifyExplorer: notifyExplorer) != 0)
                failed++;
        return failed;
    }
}
