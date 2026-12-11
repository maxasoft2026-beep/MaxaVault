using Microsoft.Win32;

namespace MaxaVault.Core.SystemSettings;

/// <summary>
/// Изчистване на pagefile при изключване на Windows (стойността ClearPageFileAtShutdown).
/// Самият pagefile не се пипа – само се казва на Windows да го изчисти при изключване.
/// Ако потребителят изключи опцията, стойността се връща така, както е била ПРЕДИ MaxaVault
/// (не се изключва, ако е била включена от самия потребител). Иска администраторски права.
/// </summary>
public sealed class PagefileSetting(RegistryKey root, string keyPath)
{
    public const string ValueName = "ClearPageFileAtShutdown";

    /// <summary>Истинското място в Windows.</summary>
    public static PagefileSetting System { get; } =
        new(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management");

    public bool IsEnabled
    {
        get
        {
            using var k = root.OpenSubKey(keyPath);
            return k?.GetValue(ValueName) is int v && v != 0;
        }
    }

    /// <summary>
    /// Прилага желаното състояние. wasEnabledBefore – какво е било преди MaxaVault (пази се в настройките);
    /// при първо извикване е null и се запомня текущото. Връща стойността „преди“ за записване.
    /// </summary>
    public bool Apply(bool wanted, bool? wasEnabledBefore)
    {
        bool before = wasEnabledBefore ?? IsEnabled;
        bool target = wanted || before; // изключваме само ако преди MaxaVault е било изключено
        if (IsEnabled != target)
        {
            using var k = root.OpenSubKey(keyPath, writable: true)
                ?? throw new UnauthorizedAccessException("Няма достъп до настройката (нужни са администраторски права).");
            k.SetValue(ValueName, target ? 1 : 0, RegistryValueKind.DWord);
        }
        return before;
    }
}
