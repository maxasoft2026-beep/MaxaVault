using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MaxaVault.App.Localization;
using MaxaVault.App.Views;
using MaxaVault.Core;
using MaxaVault.Core.Driver;

namespace MaxaVault.App;

/// <summary>Главният прозорец: списък с контейнерите, Отвори/Затвори, Нов контейнер, Паника.</summary>
public partial class MainWindow : Window
{
    /// <summary>Контейнерите, отваряни в тази сесия – само в паметта, никъде не се записват.</summary>
    private readonly List<string> _sessionPaths = [];
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _busy;
    private bool _exiting;
    private readonly TrayIcon _tray;
    private readonly HotkeyManager _hotkeys = new();
    private readonly FloatingButton _floating;

    public MainWindow()
    {
        InitializeComponent();
        _tray = new TrayIcon(ShowFromTray, Panic, ExitApp);
        _floating = new FloatingButton(Panic);
        Loaded += (_, _) => RegisterHotkeys(warn: true);
        Loc.Instance.PropertyChanged += (_, _) => { UpdateStatus(); RefreshList(); };
        _refresh.Tick += async (_, _) => await PollAsync();
        _refresh.Start();
        UpdateStatus();
        RefreshList();

        if (!VeraCryptDriver.IsAvailable)
            Loaded += (_, _) => MessageBox.Show(this, Loc.Instance["Err_NoDriver"], "MaxaVault",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private ContainerItem? Selected => List.SelectedItem as ContainerItem;

    private void UpdateStatus() =>
        StatusText.Text = Loc.Instance.Format("Status_Version", AppInfo.VersionText, AppInfo.Signature);

    private bool _polling;

    /// <summary>
    /// Периодичната проверка пита драйвера във фонова нишка. Докато драйверът монтира нещо
    /// (напр. VeraCrypt без /hash проверява всички алгоритми – минути), той не отговаря и на
    /// другите заявки; преди това замразяваше прозореца („Не отговаря“).
    /// </summary>
    private async Task PollAsync()
    {
        if (_busy || _polling) return;
        _polling = true;
        try
        {
            var mounted = await Task.Run(VeraCryptDriver.GetMounted);
            if (!_busy && !_exiting) RefreshList(mounted);
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        finally { _polling = false; }
    }

    /// <summary>Обновява списъка: монтираните от драйвера + отваряните в тази сесия.</summary>
    private void RefreshList() => RefreshList(VeraCryptDriver.GetMounted());

    private void RefreshList(IReadOnlyList<MountedVolume> mounted)
    {
        var selectedPath = Selected?.Path;

        foreach (var m in mounted)
        {
            TraceGuard.Note(m.Letter);
            if (!_sessionPaths.Contains(m.Path, StringComparer.OrdinalIgnoreCase))
                _sessionPaths.Add(m.Path);
        }

        var items = _sessionPaths.Select(p =>
        {
            var m = mounted.FirstOrDefault(v => string.Equals(v.Path, p, StringComparison.OrdinalIgnoreCase));
            return new ContainerItem
            {
                Path = p,
                Letter = m?.Letter,
                IsHidden = m?.IsHidden ?? false,
                FileSize = ContainerItem.SafeSize(p),
            };
        }).OrderByDescending(i => i.IsMounted).ThenBy(i => i.FileName).ToList();

        List.ItemsSource = items;
        if (selectedPath != null)
            List.SelectedItem = items.FirstOrDefault(i => string.Equals(i.Path, selectedPath, StringComparison.OrdinalIgnoreCase));

        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PanicButton.IsEnabled = mounted.Count > 0;
        // Помощникът за Excel/Word (автозапис, AutoRecover) – докато има отворен контейнер.
        if (mounted.Count > 0) OfficeHelperLauncher.EnsureRunning();
        // Миниатюрите – без кеш, докато има отворен контейнер; връщане и почистване след това.
        ThumbnailGuard.Update(mounted.Count);
        // Плаващият бутон – само докато има отворен контейнер.
        if (mounted.Count > 0 && !_floating.IsVisible) _floating.Show();
        else if (mounted.Count == 0 && _floating.IsVisible) { _floating.Hide(); BlurService.Unblur(); }
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        OpenCloseButton.Content = Loc.Instance[Selected?.IsMounted == true ? "Btn_Close" : "Btn_Open"];
        OpenCloseButton.IsEnabled = !_busy;
        NewButton.IsEnabled = !_busy;
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    // ---------------- Отвори / Затвори ----------------

    private void OpenClose_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { IsMounted: true } item) CloseContainer(item);
        else OpenContainer(Selected?.Path);
    }

    private void List_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (Selected is not { } item) return;
        if (item.IsMounted)
        {
            // Отваря диска в Explorer (следите от това се чистят в стъпка 6).
            Process.Start(new ProcessStartInfo("explorer.exe", $"{item.Letter}:\\") { UseShellExecute = true });
        }
        else OpenContainer(item.Path);
    }

    private void OpenContainer(string? path)
    {
        var dlg = new OpenWindow(path) { Owner = this };
        _busy = true;
        UpdateButtons();
        try
        {
            if (dlg.ShowDialog() == true && dlg.MountedPath != null)
            {
                if (!_sessionPaths.Contains(dlg.MountedPath, StringComparer.OrdinalIgnoreCase))
                    _sessionPaths.Add(dlg.MountedPath);
            }
        }
        finally
        {
            _busy = false;
            RefreshList();
        }
    }

    private void CloseContainer(ContainerItem item)
    {
        if (item.Letter is not { } letter) return;
        int code = VeraCryptDriver.Dismount(letter, force: false);
        if (code == 6) // има отворени файлове
        {
            var answer = MessageBox.Show(this, Loc.Instance.Format("Ask_ForceClose", $"{letter}:"), "MaxaVault",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes) code = VeraCryptDriver.Dismount(letter, force: true);
            else return;
        }
        if (code != 0)
            MessageBox.Show(this, Loc.Instance.Format("Err_CloseFailed", code), "MaxaVault",
                MessageBoxButton.OK, MessageBoxImage.Error);
        else
            TraceGuard.AfterDismount();
        RefreshList();
    }

    private void RemoveFromList_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { IsMounted: false } item)
        {
            _sessionPaths.RemoveAll(p => string.Equals(p, item.Path, StringComparison.OrdinalIgnoreCase));
            RefreshList();
        }
    }

    // ---------------- Нов контейнер (стъпка 4) ----------------

    private void New_Click(object sender, RoutedEventArgs e)
    {
        var w = new WizardWindow { Owner = this };
        _busy = true;
        try
        {
            if (w.ShowDialog() == true && w.CreatedPath != null &&
                !_sessionPaths.Contains(w.CreatedPath, StringComparer.OrdinalIgnoreCase))
                _sessionPaths.Add(w.CreatedPath);
        }
        finally
        {
            _busy = false;
            RefreshList();
        }
    }

    // ---------------- Паника (основна; пълната – в стъпка 8) ----------------

    private void Panic_Click(object sender, RoutedEventArgs e) => Panic();

    /// <summary>
    /// Затваря насила ВСИЧКИ отворени контейнери веднага, без въпроси. По подразбиране след това излиза и от
    /// програмата (настройка „Изход от програмата при паника“ – искане на Оги, 29.11.2026): прозорецът изчезва
    /// веднага, кошчето (ако се изпразва) се изчаква до 15 сек, после изход.
    /// </summary>
    public async void Panic()
    {
        App.PanicUsed = true;
        PanicService.Run();
        BlurService.Unblur();
        if (!App.Settings.ExitOnPanic) { RefreshList(); return; }
        Hide();
        _tray.Visible = false;
        _floating.Hide();
        await Task.WhenAny(PanicService.Pending, Task.Delay(TimeSpan.FromSeconds(15)));
        _exiting = true;
        Close();
    }

    /// <summary>Горещите клавиши от настройките. При заета комбинация – предупреждение.</summary>
    public void RegisterHotkeys(bool warn)
    {
        _hotkeys.UnregisterAll();
        if (!_hotkeys.Register(App.Settings.PanicHotkey, Panic) && warn)
            MessageBox.Show(this, Loc.Instance.Format("Warn_HotkeyBusy", App.Settings.PanicHotkey), "MaxaVault",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        // Замъгляване/отмъгляване – само докато има отворен контейнер.
        if (!_hotkeys.Register(App.Settings.BlurHotkey, () => { if (VeraCryptDriver.GetMounted().Count > 0) BlurService.Toggle(); }) && warn)
            MessageBox.Show(this, Loc.Instance.Format("Warn_HotkeyBusy", App.Settings.BlurHotkey), "MaxaVault",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // ---------------- Настройки и Помощ ----------------

    private void Settings_Click(object sender, RoutedEventArgs e) => new SettingsWindow { Owner = this }.ShowDialog();

    private void Help_Click(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    // ---------------- Затваряне на програмата ----------------

    /// <summary>
    /// Затваряне на прозореца. Ако има отворени контейнери: Да = затвори ги и излез;
    /// Не = остави ги отворени, а програмата остава като икона долу вдясно (за да ги затвори
    /// при изключване на Windows); Отказ = нищо.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting)
        {
            var mounted = VeraCryptDriver.GetMounted();
            if (mounted.Count > 0)
            {
                var answer = MessageBox.Show(this, Loc.Instance.Format("Ask_CloseOnExit", mounted.Count), "MaxaVault",
                    MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
                if (answer == MessageBoxResult.Cancel) { e.Cancel = true; return; }
                if (answer == MessageBoxResult.No)
                {
                    e.Cancel = true;
                    Hide();
                    _tray.Visible = true;
                    return;
                }
                foreach (var v in mounted)
                    if (VeraCryptDriver.Dismount(v.Letter, force: false) == 6 &&
                        MessageBox.Show(this, Loc.Instance.Format("Ask_ForceClose", $"{v.Letter}:"), "MaxaVault",
                            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
                        VeraCryptDriver.Dismount(v.Letter, force: true);
            }
        }
        _refresh.Stop();
        _tray.Dispose();
        _hotkeys.Dispose();
        BlurService.Unblur();
        _floating.Close();
        try { TraceGuard.CleanNow(); } catch { /* изходът не бива да спира заради почистването */ }
        try { ThumbnailGuard.Update(VeraCryptDriver.GetMounted().Count); } catch { }
        base.OnClosing(e);
        Application.Current.Shutdown();
    }

    private void ShowFromTray()
    {
        _tray.Visible = false;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        RefreshList();
    }

    /// <summary>Молба от деинсталатора – само когато няма отворени контейнери (проверява UninstallHelper).</summary>
    public void ExitForUninstall()
    {
        _exiting = true;
        Close();
    }

    /// <summary>„Изход“ от иконата: затваря всички контейнери насила и излиза.</summary>
    private void ExitApp()
    {
        foreach (var m in VeraCryptDriver.GetMounted()) TraceGuard.Note(m.Letter);
        ContainerGuard.CloseAll();
        _exiting = true;
        Close();
    }
}
