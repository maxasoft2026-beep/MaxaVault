using System.Diagnostics;
using System.Windows;
using MaxaVault.Core;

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

    private void Donate_Click(object sender, RoutedEventArgs e)
    {
        if (AppInfo.DonationUrl is { } url)
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
}
