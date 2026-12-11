using System.Text;
using Microsoft.Win32;

namespace MaxaVault.Cleanup;

/// <summary>Помощни функции за регистъра и двоичните записи на Explorer.</summary>
internal static class RegistryTools
{
    /// <summary>
    /// Shell item на диск в двоичен запис (PIDL): тип 0x2F, после ASCII „X:\“.
    /// Така Explorer пази буквите в диалозите и в shellbags.
    /// </summary>
    public static bool ContainsDriveItem(byte[] data, TraceContext ctx)
    {
        for (int i = 0; i + 3 < data.Length; i++)
        {
            if (data[i] == 0x2F && data[i + 2] == ':' && data[i + 3] == '\\')
            {
                char c = char.ToUpperInvariant((char)data[i + 1]);
                if (ctx.Letters.Contains(c)) return true;
            }
        }
        return false;
    }

    /// <summary>Пътят „X:\…“ като UTF-16 текст вътре в двоичните данни.</summary>
    public static bool ContainsUnicodePath(byte[] data, TraceContext ctx)
    {
        for (int i = 0; i + 5 < data.Length; i += 2)
        {
            if (data[i + 1] == 0 && data[i + 2] == ':' && data[i + 3] == 0 && data[i + 4] == '\\' && data[i + 5] == 0)
            {
                char c = char.ToUpperInvariant((char)data[i]);
                if (ctx.Letters.Contains(c)) return true;
            }
        }
        return false;
    }

    public static bool ContainsUnicode(byte[] data, string text)
    {
        var needle = Encoding.Unicode.GetBytes(text);
        return data.AsSpan().IndexOf(needle) >= 0;
    }

    /// <summary>
    /// Маха номерирана стойност от MRU ключ и я маха и от реда в MRUListEx (масив от uint, завършва с 0xFFFFFFFF).
    /// </summary>
    public static void RemoveMruValue(RegistryKey parentRoot, string keyPath, string valueName)
    {
        using var k = parentRoot.OpenSubKey(keyPath, writable: true);
        if (k == null) return;
        k.DeleteValue(valueName, throwOnMissingValue: false);
        if (uint.TryParse(valueName, out uint idx) && k.GetValue("MRUListEx") is byte[] list)
            k.SetValue("MRUListEx", WithoutIndex(list, idx), RegistryValueKind.Binary);
        if (valueName.Length == 1 && k.GetValue("MRUList") is string order) // RunMRU: букви a, b, c ...
            k.SetValue("MRUList", order.Replace(valueName, ""), RegistryValueKind.String);
    }

    public static byte[] WithoutIndex(byte[] mruListEx, uint idx)
    {
        var res = new List<byte>(mruListEx.Length);
        for (int i = 0; i + 3 < mruListEx.Length; i += 4)
        {
            uint v = BitConverter.ToUInt32(mruListEx, i);
            if (v == idx) continue;
            res.AddRange(BitConverter.GetBytes(v));
        }
        return res.ToArray();
    }
}
