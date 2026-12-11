using System.IO;
using System.Security;
using System.Windows;
using MaxaVault.App.Localization;
using MaxaVault.App.Security;
using MaxaVault.Core.Driver;
using MaxaVault.Core.Volume;
using Microsoft.Win32;

namespace MaxaVault.App.Views;

/// <summary>Отваряне (монтиране) на контейнер: файл, парола, ключови файлове, буква.</summary>
public partial class OpenWindow : Window
{
    /// <summary>Пътят на успешно отворения контейнер (за списъка в тази сесия).</summary>
    public string? MountedPath { get; private set; }

    private bool _working;
    /// <summary>Б4а: паролата се пише на защитения работен плот (ако е включено и плотът е достъпен).</summary>
    private bool _secure;

    public OpenWindow(string? path)
    {
        InitializeComponent();
        PathBox.Text = path ?? "";
        foreach (var l in VeraCryptDriver.FreeLetters()) LetterBox.Items.Add($"{l}:");
        if (LetterBox.Items.Count > 0) LetterBox.SelectedIndex = 0;
        SetSecure(App.Settings.SecureDesktop);
        Loaded += (_, _) => { if (path != null && !_secure) PasswordBox.Focus(); else PathBox.Focus(); };
    }

    private void SetSecure(bool on)
    {
        _secure = on;
        PasswordPanel.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        SecureNotePanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        HiddenPasswordBox.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        HiddenSecureNote.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    private static OpenFileDialog Dialog(string titleKey) => new()
    {
        Title = Loc.Instance[titleKey],
        CheckFileExists = true,
        AddToRecent = false, // без запис в „Последни“ на Windows
        Filter = Loc.Instance["Filter_All"] + "|*.*",
    };

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var d = Dialog("Open_File");
        bool ok = d.ShowDialog(this) == true;
        App.ForgetDialog(d.FileNames); // Windows помни папката на контейнера – махаме го веднага
        if (ok) { PathBox.Text = d.FileName; if (!_secure) PasswordBox.Focus(); }
    }

    /// <summary>
    /// Б6: избор на криптирана флашка – дяловете на флашките/картите, които нямат файлова система, която
    /// Windows познава (криптираният дял изглежда като „RAW“), или цялата флашка без дялове.
    /// </summary>
    private void Flash_Click(object sender, RoutedEventArgs e)
    {
        var options = new List<(string Title, string Path)>();
        foreach (var d in Core.Disk.Disks.List().Where(d => Core.Disk.FlashEncryptor.Refuse(d) == null))
        {
            if (d.Partitions.Count == 0)
                options.Add((Core.Disk.Disks.Title(d) + " – " + Loc.Instance["Fl_Whole"], Core.Disk.DiskInfo.DevicePath(d.Number, 0)));
            foreach (var p in d.Partitions)
            {
                // Дял с буква и позната файлова система (напр. MAXAVAULT, FAT32) не е криптиран – пропуска се.
                var l = Core.Disk.Disks.LetterOf(d.Number, p.Offset);
                if (l is char letter && new DriveInfo($"{letter}:\\") is { IsReady: true }) continue;
                options.Add((Core.Disk.Disks.Title(d) + " – " + Loc.Instance.Format("Fl_PartitionN", p.Number,
                    ContainerItem.FormatSize(p.Length)), Core.Disk.DiskInfo.DevicePath(d.Number, p.Number)));
            }
        }
        if (options.Count == 0)
        {
            MessageBox.Show(this, Loc.Instance["Fl_NoneToOpen"], "MaxaVault", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var menu = new System.Windows.Controls.ContextMenu();
        foreach (var o in options)
        {
            var mi = new System.Windows.Controls.MenuItem { Header = o.Title };
            mi.Click += (_, _) => { PathBox.Text = o.Path; if (!_secure) PasswordBox.Focus(); };
            menu.Items.Add(mi);
        }
        menu.PlacementTarget = (UIElement)sender;
        menu.IsOpen = true;
    }

    /// <summary>
    /// Б6: след отваряне на флашка – ако на нейния некриптиран дял има по-стар преносим MaxaVault, предлага
    /// с един бутон да го обнови от тази инсталация (същите файлове, без интернет).
    /// </summary>
    private void OfferPortableUpdate(string devicePath)
    {
        try
        {
            var m = System.Text.RegularExpressions.Regex.Match(devicePath, @"Harddisk(\d+)\\", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success) return;
            int disk = int.Parse(m.Groups[1].Value);
            var info = Core.Disk.Disks.Get(disk);
            if (info == null) return;
            var mine = typeof(App).Assembly.GetName().Version;
            foreach (var p in info.Partitions)
            {
                if (Core.Disk.Disks.LetterOf(disk, p.Offset) is not char l) continue;
                var v = Core.Disk.FlashEncryptor.PortableVersion(l);
                if (v == null || mine == null || v >= new Version(mine.Major, mine.Minor, mine.Build)) continue;
                if (MessageBox.Show(this, Loc.Instance.Format("Fl_UpdatePortable", v, $"{mine.Major}.{mine.Minor}.{mine.Build}"),
                        "MaxaVault", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    Core.Disk.FlashEncryptor.CopyPortable(AppContext.BaseDirectory, $"{l}:\\");
                    MessageBox.Show(this, Loc.Instance["Fl_Updated"], "MaxaVault", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                return;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Loc.Instance["Fl_UpdateFailed"] + "\n" + ex.Message, "MaxaVault", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AddKeyfile_Click(object sender, RoutedEventArgs e)
    {
        var d = Dialog("Open_Keyfiles");
        d.Multiselect = true;
        bool ok = d.ShowDialog(this) == true;
        App.ForgetDialog(d.FileNames);
        if (ok)
            foreach (var f in d.FileNames)
                if (!KeyfileList.Items.Contains(f)) KeyfileList.Items.Add(f);
    }

    // Двойно щракване маха ключовия файл от списъка.
    private void Keyfile_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (KeyfileList.SelectedItem != null) KeyfileList.Items.Remove(KeyfileList.SelectedItem);
    }

    private void ProtectHidden_Changed(object sender, RoutedEventArgs e) =>
        HiddenPasswordBox.IsEnabled = ProtectHiddenBox.IsChecked == true;

    private async void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (_working) return;
        ErrorText.Visibility = Visibility.Collapsed;

        var path = PathBox.Text.Trim().Trim('"');
        bool device = VeraCryptDriver.IsDevicePath(path); // Б6: криптирана флашка
        if (!device && !File.Exists(path)) { ShowError("Err_FileNotFound"); return; }
        if (LetterBox.SelectedItem is not string letterText) { ShowError("Err_NoLetter"); return; }
        char letter = letterText[0];

        int pim = VolumeDefaults.Pim;
        if (!string.IsNullOrWhiteSpace(PimBox.Text) && (!int.TryParse(PimBox.Text, out pim) || pim < 0))
        { ShowError("Err_BadPim"); return; }

        var keyfiles = KeyfileList.Items.Cast<string>().ToList();
        bool askHidden = ProtectHiddenBox.IsChecked == true;
        SecureString? pw = null, hiddenPw = null;
        if (_secure)
        {
            // Б4а: паролата – на защитения работен плот. Ако не стане – обикновеното поле (с обяснение).
            try
            {
                var r = await SecureDesktop.PromptAsync(path, askHidden);
                Activate();
                if (r == null) return; // отказ или изтекло време
                pw = r.Password; hiddenPw = r.Hidden;
            }
            catch (SecureDesktop.UnavailableException ex)
            {
                SetSecure(false);
                ShowError("Err_SecureDesktop", ex.Message);
                PasswordBox.Focus();
                return;
            }
        }
        else
        {
            pw = PasswordBox.SecurePassword;
            if (askHidden) hiddenPw = HiddenPasswordBox.SecurePassword;
        }

        Credentials? main = null, hidden = null;
        try
        {
            main = MakeCredentials(pw, keyfiles, pim);
            if (main.Password.Length == 0) { main.Dispose(); ShowError("Err_EmptyPassword"); return; }
            if (askHidden)
            {
                hidden = MakeCredentials(hiddenPw, keyfiles, pim);
                if (hidden.Password.Length == 0) { main.Dispose(); hidden.Dispose(); ShowError("Err_EmptyPassword"); return; }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            main?.Dispose();
            hidden?.Dispose();
            ShowError("Err_Keyfile", ex.Message);
            return;
        }
        finally
        {
            pw?.Dispose();
            hiddenPw?.Dispose();
        }

        SetWorking(true);
        var options = new MountOptions { ReadOnly = ReadOnlyBox.IsChecked == true, ProtectHidden = hidden };
        MountResult result;
        try
        {
            result = await Task.Run(() => VeraCryptDriver.MountFile(path, letter, main, options));
        }
        finally
        {
            main.Dispose();     // паролите се зачистват веднага
            hidden?.Dispose();
            PasswordBox.Clear();
            HiddenPasswordBox.Clear();
            SetWorking(false);
        }

        if (result.Ok)
        {
            MountedPath = device ? path : Path.GetFullPath(path);
            if (device) OfferPortableUpdate(path);
            DialogResult = true;
            return;
        }

        ShowError(result.Status switch
        {
            MountStatus.WrongPassword => "Err_WrongPassword",
            MountStatus.AlreadyMounted => "Err_AlreadyMounted",
            MountStatus.LetterInUse => "Err_LetterInUse",
            MountStatus.FileInUse => "Err_FileInUse",
            MountStatus.FileNotFound => "Err_FileNotFound",
            MountStatus.DriverNotFound => "Err_NoDriver",
            MountStatus.DriverVersionMismatch => "Err_DriverVersion",
            _ => "Err_MountFailed",
        }, result.Status == MountStatus.WrongPassword ? null
            : result.DriverCode != 0 ? $"({result.DriverCode})" : result.Win32Error != 0 ? $"(Win32 {result.Win32Error})" : null);
        if (!_secure) PasswordBox.Focus();
    }

    private static Credentials MakeCredentials(SecureString? password, List<string> keyfiles, int pim)
    {
        byte[] raw = password == null ? Array.Empty<byte>() : SecretText.ToUtf8(password);
        try
        {
            return new Credentials(Keyfiles.Apply(raw, keyfiles), pim, VolumeDefaults.DefaultPrf);
        }
        finally
        {
            SecretText.Wipe(raw);
        }
    }

    private void SetWorking(bool on)
    {
        _working = on;
        ProgressPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        OkButton.IsEnabled = CancelButton.IsEnabled = !on;
    }

    private void ShowError(string key, string? extra = null)
    {
        ErrorText.Text = Loc.Instance[key] + (extra != null ? " " + extra : "");
        ErrorText.Visibility = Visibility.Visible;
    }
}
