using MaxaVault.Core.SystemSettings;
using Microsoft.Win32;

namespace MaxaVault.Tests;

/// <summary>Тест с ПРОБЕН ключ в HKCU (истинската настройка на Windows не се пипа).</summary>
public class PagefileSettingTests : IDisposable
{
    private readonly string _path = @"Software\MaxaVaultTest_" + Guid.NewGuid().ToString("N")[..8];

    public PagefileSettingTests() => Registry.CurrentUser.CreateSubKey(_path)!.Dispose();

    // Трие само пробния ключ, създаден от този тест.
    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_path, throwOnMissingSubKey: false);

    private PagefileSetting S => new(Registry.CurrentUser, _path);

    [Fact]
    public void Enable_ThenDisable_RestoresOff()
    {
        Assert.False(S.IsEnabled);
        bool before = S.Apply(true, null);
        Assert.False(before);
        Assert.True(S.IsEnabled);
        S.Apply(false, before);
        Assert.False(S.IsEnabled);
    }

    [Fact]
    public void UserHadItOn_DisablingInMaxaVault_KeepsItOn()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(_path, true)!) k.SetValue(PagefileSetting.ValueName, 1, RegistryValueKind.DWord);
        bool before = S.Apply(true, null);
        Assert.True(before);
        S.Apply(false, before);
        Assert.True(S.IsEnabled); // беше включено от потребителя – не го изключваме
    }
}
