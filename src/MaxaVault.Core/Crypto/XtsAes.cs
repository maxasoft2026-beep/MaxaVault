using System.Buffers.Binary;
using System.Security.Cryptography;

namespace MaxaVault.Core.Crypto;

/// <summary>
/// AES-256 в режим XTS (IEEE 1619), както го ползва VeraCrypt:
/// ключ 64 байта = първичен (32) + вторичен за tweak (32), единица данни 512 байта,
/// номерът на единицата е 64-битово little-endian число.
/// </summary>
public sealed class XtsAes : IDisposable
{
    public const int DataUnitSize = 512;
    private const int BlockSize = 16;

    private readonly Aes _k1;
    private readonly Aes _k2;

    public XtsAes(ReadOnlySpan<byte> key64)
    {
        if (key64.Length != 64) throw new ArgumentException("XTS-AES-256 иска 64 байта ключ.");
        var a = key64[..32].ToArray();
        var b = key64[32..64].ToArray();
        _k1 = Aes.Create();
        _k1.Key = a; // сетерът прави копие – нашето го зачистваме
        _k2 = Aes.Create();
        _k2.Key = b;
        CryptographicOperations.ZeroMemory(a);
        CryptographicOperations.ZeroMemory(b);
    }

    public void Encrypt(Span<byte> data, ulong firstUnitNo) => Process(data, firstUnitNo, encrypt: true);
    public void Decrypt(Span<byte> data, ulong firstUnitNo) => Process(data, firstUnitNo, encrypt: false);

    private void Process(Span<byte> data, ulong unitNo, bool encrypt)
    {
        if (data.Length % BlockSize != 0)
            throw new ArgumentException("Дължината трябва да е кратна на 16 байта.");

        Span<byte> tweak = stackalloc byte[BlockSize];
        Span<byte> tweaks = stackalloc byte[DataUnitSize];
        Span<byte> tmp = stackalloc byte[DataUnitSize];

        for (int off = 0; off < data.Length; off += DataUnitSize, unitNo++)
        {
            var unit = data.Slice(off, Math.Min(DataUnitSize, data.Length - off));
            var tw = tweaks[..unit.Length];
            var tm = tmp[..unit.Length];

            tweak.Clear();
            BinaryPrimitives.WriteUInt64LittleEndian(tweak, unitNo);
            _k2.EncryptEcb(tweak, tweak, PaddingMode.None);

            for (int b = 0; b < unit.Length; b += BlockSize)
            {
                tweak.CopyTo(tw.Slice(b, BlockSize));
                MultiplyByAlpha(tweak);
            }

            Xor(unit, tw);
            if (encrypt) _k1.EncryptEcb(unit, tm, PaddingMode.None);
            else _k1.DecryptEcb(unit, tm, PaddingMode.None);
            tm.CopyTo(unit);
            Xor(unit, tw);
        }

        CryptographicOperations.ZeroMemory(tweak);
        CryptographicOperations.ZeroMemory(tweaks);
        CryptographicOperations.ZeroMemory(tmp);
    }

    /// <summary>Умножение по α в GF(2^128), little-endian (IEEE 1619).</summary>
    private static void MultiplyByAlpha(Span<byte> t)
    {
        int carry = 0;
        for (int i = 0; i < BlockSize; i++)
        {
            int next = t[i] >> 7;
            t[i] = (byte)((t[i] << 1) | carry);
            carry = next;
        }
        if (carry != 0) t[0] ^= 0x87;
    }

    private static void Xor(Span<byte> a, ReadOnlySpan<byte> b)
    {
        for (int i = 0; i < a.Length; i++) a[i] ^= b[i];
    }

    public void Dispose()
    {
        _k1.Dispose();
        _k2.Dispose();
    }
}
