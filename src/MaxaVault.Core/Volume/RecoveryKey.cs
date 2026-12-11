using System.Security.Cryptography;
using System.Text;

namespace MaxaVault.Core.Volume;

/// <summary>
/// Парола за възстановяване за хартия: 30 знака в 6 групи по 5 (около 150 бита),
/// без лесни за бъркане знаци (0/O, 1/I/L).
/// </summary>
public static class RecoveryKey
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"; // 31 знака
    public const int Groups = 6;
    public const int GroupLength = 5;

    /// <summary>Нова парола, напр. „K7M2Q-…“. За показване/печат.</summary>
    public static string Generate()
    {
        var sb = new StringBuilder(Groups * (GroupLength + 1));
        for (int g = 0; g < Groups; g++)
        {
            if (g > 0) sb.Append('-');
            for (int i = 0; i < GroupLength; i++)
                sb.Append(Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]);
        }
        return sb.ToString();
    }

    /// <summary>Нормализира въведеното (главни букви, без тирета и интервали) – за сравнение и ключ.</summary>
    public static string Normalize(string typed)
    {
        var sb = new StringBuilder(typed.Length);
        foreach (char ch in typed.ToUpperInvariant())
        {
            char c = ch switch { 'O' => '0', 'I' or 'L' => '1', _ => ch };
            if (Alphabet.Contains(c)) sb.Append(c);
            else if (c is '0' or '1') sb.Append(c); // ще направи паролата грешна – потребителят ще види
        }
        return sb.ToString();
    }

    /// <summary>Данни за вход с паролата за възстановяване (PIM 0 – стандартните 500 000 итерации).</summary>
    public static Credentials ToCredentials(string typed) =>
        new(Encoding.ASCII.GetBytes(Normalize(typed)), pim: 0, prf: Prf.Sha512);
}
