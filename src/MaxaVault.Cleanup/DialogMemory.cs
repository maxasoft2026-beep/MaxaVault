using Microsoft.Win32;

namespace MaxaVault.Cleanup;

/// <summary>
/// „Паметта“ на диалозите „Отвори/Запиши“ на Windows за САМАТА програма (29.11.2026 – Оги откри, че диалогът
/// на MaxaVault се отваря в папката на пробния му контейнер). Windows пази за всяка програма последната папка
/// (ComDlg32\LastVisitedPidlMRU, …Legacy), размера на прозореца (CIDSizeMRU) и избраните файлове по разширение
/// (OpenSavePidlMRU). AddToRecent=false спира само „Последни“, не и тези записи.
/// Маха записите на програмата (по името на .exe) и записите за избраните файлове. Другите програми не се пипат.
/// </summary>
public static class DialogMemory
{
    public const string ComDlgPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32";

    /// <summary>Връща колко записа е махнал.</summary>
    public static int Forget(string exeName, IEnumerable<string>? chosenFiles = null, RegistryKey? root = null,
        string comDlgPath = ComDlgPath)
    {
        root ??= Registry.CurrentUser;
        int removed = 0;

        // 1) Записите на програмата: започват с името на .exe (Unicode), после – папката/размерът.
        foreach (var sub in new[] { "LastVisitedPidlMRU", "LastVisitedPidlMRULegacy", "CIDSizeMRU", "FirstFolder" })
        {
            string kp = $@"{comDlgPath}\{sub}";
            foreach (var name in Values(root, kp, data => StartsWithUnicode(data, exeName)))
            {
                try { RegistryTools.RemoveMruValue(root, kp, name); removed++; } catch { }
            }
        }

        // 2) Избраните файлове (контейнер, филм, ключов файл) – в OpenSavePidlMRU\<разширение> и \*.
        var names = (chosenFiles ?? []).Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
        if (names.Count > 0)
        {
            using var os = root.OpenSubKey($@"{comDlgPath}\OpenSavePidlMRU");
            var subs = os?.GetSubKeyNames() ?? [];
            foreach (var s in subs)
            {
                string kp = $@"{comDlgPath}\OpenSavePidlMRU\{s}";
                foreach (var name in Values(root, kp, data => names.Any(n => RegistryTools.ContainsUnicode(data, n!))))
                {
                    try { RegistryTools.RemoveMruValue(root, kp, name); removed++; } catch { }
                }
            }
        }
        return removed;
    }

    private static List<string> Values(RegistryKey root, string keyPath, Func<byte[], bool> match)
    {
        using var k = root.OpenSubKey(keyPath);
        if (k == null) return [];
        return k.GetValueNames()
            .Where(n => n != "MRUListEx" && n != "MRUList" && k.GetValue(n) is byte[] d && match(d))
            .ToList();
    }

    private static bool StartsWithUnicode(byte[] data, string text)
    {
        var s = System.Text.Encoding.Unicode.GetString(data, 0, Math.Min(data.Length, (text.Length + 1) * 2));
        return s.StartsWith(text, StringComparison.OrdinalIgnoreCase);
    }
}
