using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using MaxaVault.App.Localization;
using MaxaVault.App.Security;
using MaxaVault.Core.Creation;
using MaxaVault.Core.Disk;
using MaxaVault.Core.Driver;
using MaxaVault.Core.Volume;

namespace MaxaVault.App.Views;

/// <summary>
/// Б6 (концепцията, 29.11.2026): криптиране на цяла флашка. Показват се само флашки/карти (системният и
/// вътрешните дискове – никога). Едно стандартно потвърждение, че всичко на флашката се изтрива.
/// </summary>
public partial class FlashWindow : Window
{
    private sealed record DiskItem(DiskInfo Disk) { public override string ToString() => Disks.Title(Disk); }

    private bool _working;

    /// <summary>Пътят на създадения криптиран дял (за списъка/„Отвори“).</summary>
    public string? CreatedDevice { get; private set; }

    public FlashWindow()
    {
        InitializeComponent();
        // Ключовете за възстановяване – генерират се веднага, за да се препишат преди криптирането.
        Key1.Text = RecoveryKey.Generate();
        Key2.Text = RecoveryKey.Generate();
        Reload();
    }

    private bool HasHidden => HiddenBox.IsChecked == true;
    private bool HasRecovery => RecoveryBox.IsChecked == true;

    private void Hidden_Changed(object sender, RoutedEventArgs e)
    {
        HiddenPanel.Visibility = HasHidden ? Visibility.Visible : Visibility.Collapsed;
        // При скрит – два ключа: за външната част (примамката) и отделен за скрития.
        Key1Label.Text = Loc.Instance[HasHidden ? "Wiz_RecoveryOuter" : "Wiz_RecoveryMain"];
        Key2Label.Visibility = Key2.Visibility = HasHidden ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Recovery_Changed(object sender, RoutedEventArgs e)
    {
        // Отметката е включена още в XAML – събитието идва, преди панелът да е създаден.
        if (RecoveryPanel != null)
            RecoveryPanel.Visibility = HasRecovery ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Reload();

    private void Reload()
    {
        var items = Disks.List().Where(d => FlashEncryptor.Refuse(d) == null).Select(d => new DiskItem(d)).ToList();
        DiskBox.ItemsSource = items;
        if (items.Count > 0) DiskBox.SelectedIndex = 0;
        NoDiskText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        StartButton.IsEnabled = items.Count > 0;
    }

    private void Pw_Changed(object sender, RoutedEventArgs e)
    {
        var st = Strength(Pw);
        StrengthText.Text = st == PasswordStrength.Empty ? "" : Loc.Instance["Strength_" + st];
    }

    private static PasswordStrength Strength(PasswordBox box)
    {
        using var s = box.SecurePassword;
        if (s.Length == 0) return PasswordStrength.Empty;
        IntPtr bstr = Marshal.SecureStringToBSTR(s);
        var chars = new char[s.Length];
        try { Marshal.Copy(bstr, chars, 0, chars.Length); return CreationHelpers.Evaluate(chars); }
        finally { Marshal.ZeroFreeBSTR(bstr); Array.Clear(chars); }
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_working || DiskBox.SelectedItem is not DiskItem item) return;
        ErrorText.Visibility = Visibility.Collapsed;
        var L = Loc.Instance;

        byte[] a = SecretText.ToUtf8(Pw.SecurePassword), b = SecretText.ToUtf8(Pw2.SecurePassword);
        byte[]? ha = null;
        try
        {
            if (a.Length == 0) { Error(L["Err_EmptyPassword"]); SecretText.Wipe(a); return; }
            if (!a.AsSpan().SequenceEqual(b)) { Error(L["Wiz_ErrMismatch"]); SecretText.Wipe(a); return; }
            if (HasHidden)
            {
                ha = SecretText.ToUtf8(HPw.SecurePassword);
                var hb = SecretText.ToUtf8(HPw2.SecurePassword);
                try
                {
                    string? err = ha.Length == 0 ? "Err_EmptyPassword"
                        : !ha.AsSpan().SequenceEqual(hb) ? "Wiz_ErrMismatch"
                        : ha.AsSpan().SequenceEqual(a) ? "Wiz_ErrSameAsOuter" : null;
                    if (err != null) { Error(L[err]); SecretText.Wipe(a); SecretText.Wipe(ha); return; }
                }
                finally { SecretText.Wipe(hb); }
            }
            if (HasRecovery && WrittenBox.IsChecked != true)
            { Error(L["Wiz_ErrWritten"]); SecretText.Wipe(a); SecretText.Wipe(ha); return; }
        }
        finally { SecretText.Wipe(b); }

        if ((Strength(Pw) <= PasswordStrength.Weak || (HasHidden && Strength(HPw) <= PasswordStrength.Weak)) &&
            MessageBox.Show(this, L["Wiz_AskWeak"], "MaxaVault", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        { SecretText.Wipe(a); SecretText.Wipe(ha); return; }

        // Едно стандартно потвърждение (Б6): всичко на флашката се изтрива.
        if (MessageBox.Show(this, L.Format("Fl_Confirm", Disks.Title(item.Disk)), "MaxaVault",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
        { SecretText.Wipe(a); SecretText.Wipe(ha); return; }

        // Credentials пази масива, който получи – затова копие; оригиналът се зачиства веднага.
        var creds = new Credentials((byte[])a.Clone(), VolumeDefaults.Pim, VolumeDefaults.DefaultPrf);
        SecretText.Wipe(a);
        Credentials? hcreds = null;
        if (ha != null) { hcreds = new Credentials((byte[])ha.Clone(), VolumeDefaults.Pim, VolumeDefaults.DefaultPrf); SecretText.Wipe(ha); }
        int percent = HasHidden && HiddenPercentBox.SelectedItem is ComboBoxItem ci ? int.Parse((string)ci.Tag) : 0;
        Credentials? rec = HasRecovery ? RecoveryKey.ToCredentials(Key1.Text) : null;
        Credentials? hrec = HasRecovery && HasHidden ? RecoveryKey.ToCredentials(Key2.Text) : null;
        var extras = new FlashExtras(hcreds, percent, rec, hrec);
        bool decoy = HasHidden && DecoyBox.IsChecked == true;
        bool portable = PortableBox.IsChecked == true, fill = QuickBox.IsChecked != true;
        string? source = portable ? AppContext.BaseDirectory : null;

        _working = true;
        StartButton.IsEnabled = CloseButton.IsEnabled = DiskBox.IsEnabled = PortableBox.IsEnabled = QuickBox.IsEnabled = false;
        Bar.Visibility = Visibility.Visible;
        var progress = new Progress<double>(v => Bar.Value = v);
        void Stage(string s) => Dispatcher.Invoke(() =>
        {
            StatusText.Text = L["Fl_Stage_" + s];
            Bar.IsIndeterminate = s != "fill" || !fill;
        });
        try
        {
            var r = await Task.Run(() => FlashEncryptor.Create(item.Disk.Number, source, creds, fill, progress, Stage,
                extras: extras));
            CreatedDevice = r.DevicePath;
            Pw.Clear(); Pw2.Clear(); HPw.Clear(); HPw2.Clear();
            Key1.Clear(); Key2.Clear();

            // Примамката: външната част се отваря СЪС ЗАЩИТА на скрития (програмата сега знае и двете пароли).
            if (decoy && VeraCryptDriver.FreeLetters().FirstOrDefault() is char l && l != default)
            {
                Stage("decoy");
                var m = await Task.Run(() => VeraCryptDriver.MountFile(r.DevicePath, l, creds, new MountOptions { ProtectHidden = hcreds }));
                if (m.Ok)
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"{l}:\\") { UseShellExecute = true });
                    MessageBox.Show(this, L["Wiz_DoneDecoy"], "MaxaVault", MessageBoxButton.OK, MessageBoxImage.Information);
                    _working = false;
                    DialogResult = true;
                    return;
                }
            }
            MessageBox.Show(this, L[portable ? "Fl_DonePortable" : "Fl_Done"], "MaxaVault", MessageBoxButton.OK, MessageBoxImage.Information);
            _working = false;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Error(L["Fl_Failed"] + "\n" + ex.Message);
        }
        finally
        {
            creds.Dispose();
            hcreds?.Dispose();
            rec?.Dispose();
            hrec?.Dispose();
            _working = false;
            Bar.Visibility = Visibility.Collapsed;
            StatusText.Text = "";
            StartButton.IsEnabled = CloseButton.IsEnabled = DiskBox.IsEnabled = PortableBox.IsEnabled = QuickBox.IsEnabled = true;
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_working) e.Cancel = true; // по време на криптирането не се затваря
        base.OnClosing(e);
    }

    private void Error(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
