using System.Windows;
using MaxaVault.App.Localization;

namespace MaxaVault.App.Views;

/// <summary>Избор на език при първото пускане на преносимата версия (езикът на Windows е избран предварително).</summary>
public partial class LanguageWindow : Window
{
    // ToString – за екранните четци (иначе четат „Item { Code = … }“).
    private sealed record Item(string Code, string Name) { public override string ToString() => Name; }

    public string SelectedLanguage { get; private set; } = "en";

    public LanguageWindow()
    {
        InitializeComponent();
        LangList.ItemsSource = Loc.Languages.Select(l => new Item(l.Code, l.Name)).ToList();
        LangList.SelectedIndex = Array.FindIndex(Loc.Languages, l => l.Code == Loc.WindowsLanguage);
        Loaded += (_, _) => LangList.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (LangList.SelectedItem is not Item i) return;
        SelectedLanguage = i.Code;
        DialogResult = true;
    }
}
