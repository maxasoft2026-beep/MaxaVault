namespace MaxaVault.Core.Crypto;

/// <summary>Стандартен CRC-32 (полином 0xEDB88320), както в VeraCrypt (Crc.c).</summary>
public static class Crc32
{
    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        return t;
    }

    /// <summary>Пълен CRC-32 (начало 0xFFFFFFFF, накрая инвертиране) – за заглавната част.</summary>
    public static uint Compute(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
            crc = Update(crc, b);
        return ~crc;
    }

    /// <summary>Една стъпка без инвертиране – макрото UPDC32 на VeraCrypt (ключови файлове).</summary>
    public static uint Update(uint crc, byte octet) => Table[(crc ^ octet) & 0xFF] ^ (crc >> 8);
}
