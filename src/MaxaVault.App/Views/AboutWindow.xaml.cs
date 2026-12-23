using System.Diagnostics;
using System.Windows;
using MaxaVault.App.Localization;
using MaxaVault.Core;
using MaxaVault.Core.Update;

namespace MaxaVault.App.Views;

/// <summary>Помощ / Относно: версия, „by MaxaSoft“, лиценз на двигателя, ред за дарения.</summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        VersionText.Text = $"{AppInfo.VersionText} {AppInfo.Signature}";
        EngineText.Text = AppInfo.EngineNotice;
        bool hasUrl = AppInfo.DonationUrl != null;
        DonateLink.IsEnabled = hasUrl;
        if (hasUrl) DonateSoon.Text = "";
    }

    /// <summary>Инсталираната програма сваля по-новата версия; преносимата само казва, че я има.</summary>
    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        UpdateText.Text = Loc.Instance["Upd_Checking"];
        var (result, version) = await Task.Run(() => App.Updates.CheckAsync(true, App.CanInstallUpdates));
        UpdateText.Text = result switch
        {
            UpdateResult.UpToDate => Loc.Instance["Upd_UpToDate"],
            UpdateResult.Ready => Loc.Instance.Format("Upd_Ready", version),
            UpdateResult.Available => Loc.Instance.Format("Upd_Available", version),
            _ => Loc.Instance["Upd_Failed"],
        };
        UpdateButton.IsEnabled = true;
    }

    private void Donate_Click(object sender, RoutedEventArgs e)
    {
        if (AppInfo.DonationUrl is { } url)
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
}
