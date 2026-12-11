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

    /// <summary>Езиците на интерфейса (код и име на самия език), английски – пръв и по подразбиране.</summary>
    public static readonly (string Code, string Name)[] Languages =
    [
        ("en", "English"), ("bg", "Български"), ("de", "Deutsch"), ("fr", "Français"),
        ("es", "Español"), ("it", "Italiano"), ("pt", "Português"), ("pl", "Polski"),
    ];

    public static bool IsSupported(string? code) => Languages.Any(l => l.Code == code);

    /// <summary>Културата за код на език; непознат код → английски.</summary>
    public static CultureInfo FromCode(string? code) =>
        code == "en" || !IsSupported(code) ? English : code == "bg" ? Bulgarian : new CultureInfo(code!);

    public static Loc Instance { get; } = new();

    private readonly ResourceManager _rm =
        new("MaxaVault.App.Resources.Strings", typeof(Loc).Assembly);

    private CultureInfo _culture;

    private Loc()
    {
        // По подразбиране – английски (общото правило); избраният език идва от настройките.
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
