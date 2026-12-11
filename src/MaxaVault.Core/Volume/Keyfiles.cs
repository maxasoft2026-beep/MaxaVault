using System.Security.Cryptography;
using MaxaVault.Core.Crypto;

namespace MaxaVault.Core.Volume;

/// <summary>
/// Ключови файлове – същият алгоритъм като KeyFilesApply във VeraCrypt:
/// от всеки файл (до 1 MB) се смята CRC-32 и байтовете му се добавят към пул от 64
/// (или 128, ако паролата е над 64 байта) байта, който после се смесва с паролата.
/// </summary>
public static class Keyfiles
{
    public const int LegacyPoolSize = 64;
    public const int PoolSize = 128;
    public const int MaxReadLength = 1024 * 1024;

    /// <summary>Връща нов масив: паролата, смесена с ключовите файлове. Оригиналът не се променя.</summary>
    public static byte[] Apply(ReadOnlySpan<byte> password, IReadOnlyList<string> keyfilePaths)
    {
        if (keyfilePaths.Count == 0) return password.ToArray();

        int poolSize = password.Length <= LegacyPoolSize ? LegacyPoolSize : PoolSize;
        var pool = new byte[PoolSize];
        var buf = new byte[64 * 1024];
        try
        {
            foreach (var path in keyfilePaths)
            {
                uint crc = 0xFFFFFFFF;
                int writePos = 0;
                int total = 0;
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                int n;
                while (total < MaxReadLength &&
                       (n = fs.Read(buf, 0, Math.Min(buf.Length, MaxReadLength - total))) > 0)
                {
                    for (int i = 0; i < n; i++)
                    {
                        crc = Crc32.Update(crc, buf[i]);
                        pool[writePos++] += (byte)(crc >> 24);
                        pool[writePos++] += (byte)(crc >> 16);
                        pool[writePos++] += (byte)(crc >> 8);
                        pool[writePos++] += (byte)crc;
                        if (writePos >= poolSize) writePos = 0;
                    }
                    total += n;
                }
                if (total == 0) throw new InvalidDataException("Ключовият файл е празен.");
            }

            var result = new byte[Math.Max(password.Length, poolSize)];
            password.CopyTo(result);
            for (int i = 0; i < poolSize; i++)
                result[i] = (byte)(i < password.Length ? result[i] + pool[i] : pool[i]);
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pool);
            CryptographicOperations.ZeroMemory(buf);
        }
    }

    /// <summary>Нов ключов файл с 64 случайни байта (както „Генериране на ключов файл“ във VeraCrypt).</summary>
    public static void Generate(string path)
    {
        var data = RandomNumberGenerator.GetBytes(64);
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        fs.Write(data);
        fs.Flush(true);
        CryptographicOperations.ZeroMemory(data);
    }
}
