using System.Diagnostics;

namespace MaxaVault.Tests;

/// <summary>
/// Командният ред на истинския VeraCrypt – само за проверка на съвместимостта в тестовете.
/// Паролите тук са пробни. Самата програма MaxaVault НЕ ползва командния ред за пароли.
/// </summary>
internal static class VeraCryptCli
{
    public const string Dir = @"C:\Program Files\VeraCrypt";
    public static bool IsInstalled => File.Exists(Path.Combine(Dir, "VeraCrypt.exe"));

    public static int Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Dir, exe), args) { UseShellExecute = false })!;
        if (!p.WaitForExit(120_000)) { p.Kill(); return -1; }
        return p.ExitCode;
    }

    public static bool Format(string path, string size, string pw, int pim, string? keyfile = null) =>
        Run("VeraCrypt Format.exe",
            $"/create \"{path}\" /size {size} /password \"{pw}\" /pim {pim} /hash sha512 /encryption AES " +
            $"/filesystem FAT {(keyfile != null ? $"/keyfile \"{keyfile}\" " : "")}/silent /force") == 0
        && File.Exists(path);

    public static bool Mount(string path, char letter, string pw, int pim) =>
        Run("VeraCrypt.exe",
            $"/volume \"{path}\" /letter {letter} /password \"{pw}\" /pim {pim} /hash sha512 /quit /silent") == 0
        && GetFileSystem(letter) != null;

    public static void Dismount(char letter) => Run("VeraCrypt.exe", $"/dismount {letter} /quit /silent /force");

    /// <summary>Файловата система на буквата („FAT“) или null, ако няма такъв диск.</summary>
    public static string? GetFileSystem(char letter)
    {
        var d = DriveInfo.GetDrives().FirstOrDefault(x => char.ToUpperInvariant(x.Name[0]) == letter);
        if (d is null) return null;
        return d.IsReady ? d.DriveFormat : "";
    }

    /// <summary>Свободна буква от T нагоре (не пипаме буквите, които вече се ползват).</summary>
    public static char FreeLetter()
    {
        var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
        foreach (char c in "TUVWXYS")
            if (!used.Contains(c)) return c;
        throw new InvalidOperationException("Няма свободна буква за тест.");
    }
}
