using System.IO;
using System.Text.Json;

namespace MaxaVault.App.Settings;

/// <summary>
/// Настройките на програмата. Тук НЯМА пароли, пътища до контейнери или имена на файлове –
/// програмата не помни нищо въведено. Само избори от прозореца „Настройки“.
/// </summary>
public sealed class AppSettings
{
    // ---- Общи ----
    public string Language { get; set; } = "en";
    /// <summary>Затваряне на контейнерите при заспиване и хибернация (по избор).</summary>
    public bool CloseOnSleep { get; set; }
    /// <summary>Тихо обновяване (само за инсталираната програма).</summary>
    public bool AutoUpdate { get; set; } = true;

    // ---- Паника ----
    /// <summary>Запис на файловете от контейнера преди паниката (до 5 сек).</summary>
    public bool SaveOnPanic { get; set; } = true;
    /// <summary>След паника програмата излиза (не остава отворена).</summary>
    public bool ExitOnPanic { get; set; } = true;
    public string PanicHotkey { get; set; } = "Ctrl+Alt+Shift+P";
    /// <summary>Сигурно изтриване (презаписване) при изпразване на кошчето и на временните копия.</summary>
    public bool SecureWipeRecycleBin { get; set; }
    /// <summary>Изпразване на кошчето при паника (по концепцията – да).</summary>
    public bool EmptyRecycleBinOnPanic { get; set; } = true;

    // ---- Замъгляване ----
    public string BlurHotkey { get; set; } = "Ctrl+Alt+Shift+B";

    // ---- Автозапис ----
    public bool AutosaveEnabled { get; set; } = true;
    public int AutosaveIntervalMinutes { get; set; } = 2;

    // ---- Сигурност ----
    /// <summary>Изчистване на pagefile при изключване на Windows (по подразбиране – да).</summary>
    public bool ClearPagefileOnShutdown { get; set; } = true;
    /// <summary>Почистване на следите от контейнера (регистър, „Последни“, Jump Lists ...).</summary>
    public bool CleanTraces { get; set; } = true;
    /// <summary>Б4а: паролата се пише на отделен защитен работен плот (като UAC/KeePass).</summary>
    public bool SecureDesktop { get; set; } = true;
    /// <summary>Б4б: при пускане – предупреждение, ако няма включен и обновен антивирус.</summary>
    public bool CheckAntivirus { get; set; } = true;
    /// <summary>Б4в: при паника и при изход клипбордът се изчиства.</summary>
    public bool ClearClipboard { get; set; } = true;
    /// <summary>AutoRecover на Office е изключен, докато има отворен контейнер.</summary>
    public bool DisableOfficeAutoRecover { get; set; } = true;

    /// <summary>
    /// Каква е била ClearPageFileAtShutdown ПРЕДИ MaxaVault (null = още не е проверено).
    /// Нужно, за да не изключим нещо, което потребителят сам е включил.
    /// </summary>
    public bool? PagefileClearWasOnBefore { get; set; }

    /// <summary>
    /// Ако не е null – политиката „без кеш на миниатюри“ е включена от MaxaVault и това е състоянието
    /// ПРЕДИ нея (за връщане; и след срив на програмата – при следващото пускане).
    /// </summary>
    public Cleanup.ThumbnailPolicyBefore? ThumbPolicyBefore { get; set; }

    // ---------------- Запис/четене ----------------

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// Преносим режим: ако до програмата има файл „portable.txt“, настройките стоят до нея
    /// (на флашката), иначе – в %APPDATA%\MaxaVault.
    /// </summary>
    public static string FilePath
    {
        get
        {
            var exeDir = AppContext.BaseDirectory;
            if (File.Exists(Path.Combine(exeDir, "portable.txt")))
                return Path.Combine(exeDir, "settings.json");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MaxaVault", "settings.json");
        }
    }

    public static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt"));

    public static bool Exists => File.Exists(FilePath);

    public static AppSettings Load()
    {
        try
        {
            if (Exists)
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings();
        }
        catch
        {
            // Повреден файл – започваме с настройките по подразбиране.
        }
        return new AppSettings();
    }

    public void Save()
    {
        var path = FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }

    public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, Json), Json)!;
}
