using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MaxaVault.App.Localization;

namespace MaxaVault.App.Views;

/// <summary>Настройките в 5 раздела. Записват се само при „Запази“.</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        var s = App.Settings;
        LanguageBox.ItemsSource = Loc.Languages.Select(l => new ComboBoxItem { Tag = l.Code, Content = l.Name }).ToList();
        LanguageBox.SelectedIndex = Math.Max(0, Array.FindIndex(Loc.Languages, l => l.Code == s.Language));
        CloseOnSleepBox.IsChecked = s.CloseOnSleep;
        SaveOnPanicBox.IsChecked = s.SaveOnPanic;
        ExitOnPanicBox.IsChecked = s.ExitOnPanic;
        AutoUpdateBox.IsChecked = s.AutoUpdate;
        UpdateLine.Visibility = App.CanInstallUpdates ? Visibility.Visible : Visibility.Collapsed;
        PanicHotkeyBox.Text = s.PanicHotkey;
        SecureWipeBox.IsChecked = s.SecureWipeRecycleBin;
        EmptyBinBox.IsChecked = s.EmptyRecycleBinOnPanic;
        BlurHotkeyBox.Text = s.BlurHotkey;
        AutosaveBox.IsChecked = s.AutosaveEnabled;
        IntervalBox.SelectedItem = IntervalBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => (string)i.Content == s.AutosaveIntervalMinutes.ToString()) ?? IntervalBox.Items[1];
        AutoRecoverBox.IsChecked = s.DisableOfficeAutoRecover;
        PagefileBox.IsChecked = s.ClearPagefileOnShutdown;
        CleanTracesBox.IsChecked = s.CleanTraces;
        SecureDesktopBox.IsChecked = s.SecureDesktop;
        ClearClipboardBox.IsChecked = s.ClearClipboard;
        CheckAntivirusBox.IsChecked = s.CheckAntivirus;
        // Б4б/г: текущо състояние на антивируса и подписа (само за сведение).
        AntivirusText.Text = Security.Antivirus.Describe(Security.Antivirus.Query());
        SignatureText.Text = Security.SelfCheck.Describe(Security.SelfCheck.Check());
    }

    /// <summary>Горещ клавиш: натиска се комбинацията направо в полето (поне един от Ctrl/Alt/Win).</summary>
    private void Hotkey_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.Tab) return;
        if (key is Key.Back or Key.Delete) { ((TextBox)sender).Text = ""; return; }

        var mods = Keyboard.Modifiers;
        if ((mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0) return;

        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key.ToString());
        ((TextBox)sender).Text = string.Join("+", parts);
    }

    private void ShowTraces_Click(object sender, RoutedEventArgs e) => new TracesWindow { Owner = this }.ShowDialog();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (PanicHotkeyBox.Text.Length > 0 && PanicHotkeyBox.Text == BlurHotkeyBox.Text)
        {
            MessageBox.Show(this, Loc.Instance["Err_SameHotkey"], "MaxaVault", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var s = App.Settings;
        s.Language = (string)((ComboBoxItem)LanguageBox.SelectedItem).Tag;
        s.CloseOnSleep = CloseOnSleepBox.IsChecked == true;
        s.AutoUpdate = AutoUpdateBox.IsChecked == true;
        s.SaveOnPanic = SaveOnPanicBox.IsChecked == true;
        s.ExitOnPanic = ExitOnPanicBox.IsChecked == true;
        s.PanicHotkey = PanicHotkeyBox.Text;
        s.SecureWipeRecycleBin = SecureWipeBox.IsChecked == true;
        s.EmptyRecycleBinOnPanic = EmptyBinBox.IsChecked == true;
        s.BlurHotkey = BlurHotkeyBox.Text;
        s.AutosaveEnabled = AutosaveBox.IsChecked == true;
        s.AutosaveIntervalMinutes = int.Parse((string)((ComboBoxItem)IntervalBox.SelectedItem).Content);
        s.DisableOfficeAutoRecover = AutoRecoverBox.IsChecked == true;
        s.ClearPagefileOnShutdown = PagefileBox.IsChecked == true;
        s.CleanTraces = CleanTracesBox.IsChecked == true;
        s.SecureDesktop = SecureDesktopBox.IsChecked == true;
        s.ClearClipboard = ClearClipboardBox.IsChecked == true;
        s.CheckAntivirus = CheckAntivirusBox.IsChecked == true;
        App.TrySave();
        if (App.IsAdmin && SystemWatcher.ApplyPagefileSetting() is { } err)
            MessageBox.Show(this, err, "MaxaVault", MessageBoxButton.OK, MessageBoxImage.Warning);

        Loc.Instance.Culture = Loc.FromCode(s.Language); // веднага, без рестарт
        (Owner as MainWindow)?.RegisterHotkeys(warn: true);
        DialogResult = true;
    }
}
