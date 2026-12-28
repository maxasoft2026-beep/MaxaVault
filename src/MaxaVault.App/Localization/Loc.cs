using System.ComponentModel;
using System.Globalization;
using System.Resources;

namespace MaxaVault.App.Localization;

/// <summary>
/// Текстовете на интерфейса. В XAML: {Binding [Ключ], Source={x:Static loc:Loc.Instance}}.
/// Смяната на езика обновява целия прозорец веднага, без рестарт.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    // Внимание: езиците трябва да са преди Instance (статичните полета се създават по ред).
    public static readonly CultureInfo Bulgarian = new("bg");
    public static readonly CultureInfo English = new("en");

    /// <summary>21-те езика на интерфейса (код и име на самия език); английският е пръв – той е резервният.</summary>
    public static readonly (string Code, string Name)[] Languages =
    [
        ("en", "English"), ("bg", "Български"), ("de", "Deutsch"), ("fr", "Français"),
        ("es", "Español"), ("it", "Italiano"), ("pt", "Português"), ("pt-BR", "Português (Brasil)"),
        ("nl", "Nederlands"), ("pl", "Polski"), ("cs", "Čeština"), ("hu", "Magyar"), ("ro", "Română"),
        ("ru", "Русский"), ("el", "Ελληνικά"), ("tr", "Türkçe"), ("sv", "Svenska"), ("ja", "日本語"),
        ("ko", "한국어"), ("zh-CN", "简体中文"), ("id", "Bahasa Indonesia"),
    ];

    public static bool IsSupported(string? code) => Canonical(code) != null;

    /// <summary>Кодът, както е в списъка („PT-br“ → „pt-BR“), или null, ако езикът не се поддържа.</summary>
    public static string? Canonical(string? code) =>
        Languages.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)).Code;

    /// <summary>Езикът на Windows, ако е сред нашите; иначе английски.</summary>
    public static string WindowsLanguage { get; } = FromWindows(CultureInfo.CurrentUICulture);

    /// <summary>„pt-BR“ → бразилски, друг португалски → европейски; опростен китайски → zh-CN, традиционен → английски.</summary>
    public static string FromWindows(CultureInfo c)
    {
        if (Canonical(c.Name) is { } exact) return exact;
        if (c.TwoLetterISOLanguageName == "zh")
            return c.Name.Contains("Hant") || c.Name is "zh-TW" or "zh-HK" or "zh-MO" ? "en" : "zh-CN";
        return Canonical(c.TwoLetterISOLanguageName) ?? "en";
    }

    /// <summary>Културата за код на език; непознат код → английски.</summary>
    public static CultureInfo FromCode(string? code) =>
        Canonical(code) switch { null or "en" => English, "bg" => Bulgarian, var c => new CultureInfo(c) };

    public static Loc Instance { get; } = new();

    private readonly ResourceManager _rm =
        new("MaxaVault.App.Resources.Strings", typeof(Loc).Assembly);

    private CultureInfo _culture;

    private Loc()
    {
        // Начална стойност; избраният език идва от настройките.
        _culture = English;
    }

    public CultureInfo Culture
    {
        get => _culture;
        set
        {
            if (Equals(_culture, value)) return;
            _culture = value;
            CultureInfo.CurrentUICulture = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
        }
    }

    public string this[string key] => _rm.GetString(key, _culture) ?? $"[{key}]";

    public string Format(string key, params object[] args) =>
        string.Format(_culture, this[key], args);

    public event PropertyChangedEventHandler? PropertyChanged;
}
