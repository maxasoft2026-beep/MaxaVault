using System.IO;
using System.Windows;
using MaxaVault.App.Localization;
using MaxaVault.Media;

namespace MaxaVault.App.Views;

/// <summary>
/// Б7/Б8 (концепцията, 29.11.2026): ffmpeg не е в инсталатора и програмата НЕ се свързва с интернет.
/// 1) „Отвори страницата за изтегляне“ – точният линк към закрепената сборка се отваря в браузъра (през
/// Explorer, т.е. БЕЗ админ правата на MaxaVault). 2) „Избери изтегления файл…“ – MaxaVault проверява SHA-256
/// на архива и на двата .exe; друга версия или подменен файл се отказва с обяснение. ffmpeg от компютъра – НЕ.
/// </summary>
public partial class FfmpegWindow : Window
{
    private CancellationTokenSource? _cts;

    public FfmpegWindow()
    {
        InitializeComponent();
        Step1Text.Text = Loc.Instance.Format("Ff_Step1", ContainerItem.FormatSize(Ffmpeg.DownloadSize));
    }

    private void OpenPage_Click(object sender, RoutedEventArgs e)
    {
        // Explorer отваря линка в браузъра по подразбиране с правата на потребителя (не с админ правата ни).
        try
        {
            System.Diagnostics.Process.Start("explorer.exe", "\"" + Ffmpeg.DownloadUrl + "\"");
            StatusText.Text = Loc.Instance["Ff_AfterOpen"];
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private async void Pick_Click(object sender, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.Instance["Ff_PickFile"], AddToRecent = false, CheckFileExists = true,
            Filter = "ffmpeg (*.zip)|*.zip|" + Loc.Instance["Filter_All"] + "|*.*",
            InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        };
        bool ok = d.ShowDialog(this) == true;
        App.ForgetDialog(d.FileNames);
        if (!ok) return;

        OpenPageButton.IsEnabled = PickButton.IsEnabled = false;
        Bar.Visibility = Visibility.Visible;
        StatusText.Text = Loc.Instance["Ff_Checking"];
        _cts = new CancellationTokenSource();
        bool? result = null;
        try
        {
            // След 100 % на проверката на архива – въртяща се лента, докато се извличат и проверяват .exe файловете.
            await Ffmpeg.InstallFromZipAsync(d.FileName,
                new Progress<double>(v => { Bar.Value = v; Bar.IsIndeterminate = v >= 1; }), _cts.Token);
            result = true;
        }
        catch (OperationCanceledException) { result = false; }
        catch (Ffmpeg.WrongArchiveException)
        {
            StatusText.Text = Loc.Instance["Ff_WrongFile"];
            Reset();
        }
        catch (Exception ex)
        {
            StatusText.Text = Loc.Instance["Ff_Failed"] + "\n" + ex.Message;
            Reset();
        }
        finally { _cts?.Dispose(); _cts = null; }

        // Затварянето – ЧАК след като _cts е null. Преди (до v1.5.0) DialogResult = true се даваше, докато _cts още
        // съществуваше, OnClosing отказваше затварянето и прозорецът оставаше на „Проверка…“, макар ffmpeg да е сложен.
        if (result != null) DialogResult = result;
    }

    private void Reset()
    {
        Bar.IsIndeterminate = false;
        Bar.Visibility = Visibility.Collapsed;
        OpenPageButton.IsEnabled = PickButton.IsEnabled = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) { _cts.Cancel(); return; } // спира изтеглянето; прозорецът се затваря след това
        DialogResult = false;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_cts != null) { _cts.Cancel(); e.Cancel = true; } // първо спира изтеглянето
        base.OnClosing(e);
    }
}
