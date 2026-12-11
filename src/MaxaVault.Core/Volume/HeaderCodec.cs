using System.Buffers.Binary;
using System.Security.Cryptography;
using MaxaVault.Core.Crypto;

namespace MaxaVault.Core.Volume;

/// <summary>Функция за извеждане на ключа от паролата (PBKDF2-HMAC).</summary>
public enum Prf
{
    Sha512,
    Sha256,
}

/// <summary>Полетата на декриптираната заглавна част.</summary>
public sealed class HeaderFields : IDisposable
{
    public ushort HeaderVersion { get; init; } = VolumeLayout.HeaderVersion;
    public ushort RequiredProgramVersion { get; init; } = VolumeLayout.RequiredProgramVersion;
    public ulong HiddenVolumeSize { get; init; }
    public ulong VolumeSize { get; init; }
    public ulong EncryptedAreaStart { get; init; }
    public ulong EncryptedAreaLength { get; init; }
    public uint Flags { get; init; }
    public uint SectorSize { get; init; } = VolumeLayout.SectorSize;

    /// <summary>256 байта; първите 64 са ключът за данните (XTS: 32 + 32).</summary>
    public required byte[] MasterKeyData { get; init; }

    public bool IsHidden => HiddenVolumeSize != 0;

    public ReadOnlySpan<byte> DataKey => MasterKeyData.AsSpan(0, 64);

    public ulong FirstDataUnitNo => EncryptedAreaStart / XtsAes.DataUnitSize;

    public void Dispose() => CryptographicOperations.ZeroMemory(MasterKeyData);
}

/// <summary>
/// Кодиране и декодиране на заглавната част (512 байта) точно по формата на VeraCrypt.
/// Криптографията на VeraCrypt не се променя – само се прилага същият формат.
/// </summary>
public static class HeaderCodec
{
    public const int MaxPasswordBytes = 128;
    public const int MinPimForShortPassword = 485;
    public const int ShortPasswordLimit = 20;

    private static ReadOnlySpan<byte> Magic => "VERA"u8;

    /// <summary>Брой итерации на PBKDF2 при обикновен (не системен) контейнер – както във VeraCrypt.</summary>
    public static int Iterations(Prf prf, int pim)
    {
        if (pim < 0) throw new ArgumentOutOfRangeException(nameof(pim));
        return pim == 0 ? 500_000 : 15_000 + pim * 1_000;
    }

    /// <summary>
    /// Правилото на VeraCrypt: PIM под 485 само с парола от поне 20 байта.
    /// Връща текст на грешката или null.
    /// </summary>
    public static string? ValidatePassword(ReadOnlySpan<byte> password, int pim)
    {
        if (password.Length == 0) return "Паролата е празна.";
        if (password.Length > MaxPasswordBytes) return $"Паролата е над {MaxPasswordBytes} байта.";
        if (pim > 0 && pim < MinPimForShortPassword && password.Length < ShortPasswordLimit)
            return $"PIM под {MinPimForShortPassword} изисква парола от поне {ShortPasswordLimit} знака.";
        return null;
    }

    public static byte[] DeriveHeaderKey(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, Prf prf, int pim)
    {
        var key = new byte[64];
        var hash = prf == Prf.Sha512 ? HashAlgorithmName.SHA512 : HashAlgorithmName.SHA256;
        Rfc2898DeriveBytes.Pbkdf2(password, salt, key, Iterations(prf, pim), hash);
        return key;
    }

    /// <summary>Създава криптирана заглавна част (512 байта) с нова случайна сол.</summary>
    public static byte[] Encrypt(HeaderFields f, ReadOnlySpan<byte> password, Prf prf, int pim)
    {
        if (f.MasterKeyData.Length != VolumeLayout.MasterKeyDataSize)
            throw new ArgumentException("MasterKeyData трябва да е 256 байта.");

        var h = new byte[VolumeLayout.HeaderSize];
        RandomNumberGenerator.Fill(h.AsSpan(0, VolumeLayout.SaltSize));

        Magic.CopyTo(h.AsSpan(64));
        BinaryPrimitives.WriteUInt16BigEndian(h.AsSpan(68), f.HeaderVersion);
        BinaryPrimitives.WriteUInt16BigEndian(h.AsSpan(70), f.RequiredProgramVersion);
        f.MasterKeyData.CopyTo(h, VolumeLayout.MasterKeyDataOffset);
        BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(72),
            Crc32.Compute(h.AsSpan(VolumeLayout.MasterKeyDataOffset, VolumeLayout.MasterKeyDataSize)));
        BinaryPrimitives.WriteUInt64BigEndian(h.AsSpan(92), f.HiddenVolumeSize);
        BinaryPrimitives.WriteUInt64BigEndian(h.AsSpan(100), f.VolumeSize);
        BinaryPrimitives.WriteUInt64BigEndian(h.AsSpan(108), f.EncryptedAreaStart);
        BinaryPrimitives.WriteUInt64BigEndian(h.AsSpan(116), f.EncryptedAreaLength);
        BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(124), f.Flags);
        BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(128), f.SectorSize);
        BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(252), Crc32.Compute(h.AsSpan(64, 252 - 64)));

        var key = DeriveHeaderKey(password, h.AsSpan(0, VolumeLayout.SaltSize), prf, pim);
        try
        {
            using var xts = new XtsAes(key);
            xts.Encrypt(h.AsSpan(VolumeLayout.EncryptedOffset, VolumeLayout.EncryptedSize), 0);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
        return h;
    }

    /// <summary>Опит за декриптиране. При грешна парола или повреда връща null.</summary>
    public static HeaderFields? TryDecrypt(ReadOnlySpan<byte> header, ReadOnlySpan<byte> password, Prf prf, int pim)
    {
        if (header.Length < VolumeLayout.HeaderSize) return null;

        var h = header[..VolumeLayout.HeaderSize].ToArray();
        var key = DeriveHeaderKey(password, h.AsSpan(0, VolumeLayout.SaltSize), prf, pim);
        try
        {
            using (var xts = new XtsAes(key))
                xts.Decrypt(h.AsSpan(VolumeLayout.EncryptedOffset, VolumeLayout.EncryptedSize), 0);

            if (!h.AsSpan(64, 4).SequenceEqual(Magic)) return null;
            if (BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(252)) != Crc32.Compute(h.AsSpan(64, 252 - 64))) return null;
            var mk = h.AsSpan(VolumeLayout.MasterKeyDataOffset, VolumeLayout.MasterKeyDataSize);
            if (BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(72)) != Crc32.Compute(mk)) return null;

            var f = new HeaderFields
            {
                HeaderVersion = BinaryPrimitives.ReadUInt16BigEndian(h.AsSpan(68)),
                RequiredProgramVersion = BinaryPrimitives.ReadUInt16BigEndian(h.AsSpan(70)),
                HiddenVolumeSize = BinaryPrimitives.ReadUInt64BigEndian(h.AsSpan(92)),
                VolumeSize = BinaryPrimitives.ReadUInt64BigEndian(h.AsSpan(100)),
                EncryptedAreaStart = BinaryPrimitives.ReadUInt64BigEndian(h.AsSpan(108)),
                EncryptedAreaLength = BinaryPrimitives.ReadUInt64BigEndian(h.AsSpan(116)),
                Flags = BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(124)),
                SectorSize = BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(128)),
                MasterKeyData = mk.ToArray(),
            };
            if (f.HeaderVersion < 5 || f.SectorSize != VolumeLayout.SectorSize)
            {
                f.Dispose();
                return null;
            }
            return f;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(h);
        }
    }
}
