using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text;

namespace MaxaVault.App.Security;

/// <summary>
/// Паролата от PasswordBox → UTF-8 байтове, без да минава през обикновен string
/// (string не може да се зачисти от паметта). Временните буфери се зачистват.
/// </summary>
public static class SecretText
{
    public static byte[] ToUtf8(SecureString s)
    {
        if (s.Length == 0) return [];
        IntPtr bstr = Marshal.SecureStringToBSTR(s);
        char[] chars = new char[s.Length];
        try
        {
            Marshal.Copy(bstr, chars, 0, chars.Length);
            var bytes = new byte[Encoding.UTF8.GetByteCount(chars)];
            Encoding.UTF8.GetBytes(chars, 0, chars.Length, bytes, 0);
            return bytes;
        }
        finally
        {
            Marshal.ZeroFreeBSTR(bstr);
            Array.Clear(chars);
        }
    }

    public static void Wipe(byte[]? b)
    {
        if (b != null) CryptographicOperations.ZeroMemory(b);
    }
}
