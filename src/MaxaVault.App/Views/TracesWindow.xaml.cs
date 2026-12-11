using System.Windows;
using MaxaVault.App.Localization;
using MaxaVault.Cleanup;

namespace MaxaVault.App.Views;

/// <summary>„Покажи следите“: първо само списък (на сухо), маха се едва след „Почисти“.</summary>
public partial class TracesWindow : Window
{
    private IReadOnlyList<TraceItem> _items = [];

    public TracesWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await ScanAsync();
    }

    private async Task ScanAsync()
    {
        CleanButton.IsEnabled = false;
        StatusText.Text = Loc.Instance["Traces_Scanning"];
        var ctx = TraceGuard.WideContext();
        InfoText.Text = Loc.Instance.Format("Traces_Info",
            ctx.Letters.Count == 0 ? "—" : string.Join(", ", ctx.Letters.OrderBy(c => c).Select(c => c + ":")));
        _items = ctx.Letters.Count == 0 ? [] : await Task.Run(() => TraceCleaner.ForWindows().Plan(ctx));
        List.ItemsSource = _items;
        int real = _items.Count(i => !i.ReportOnly);
        int info = _items.Count - real;
        StatusText.Text = _items.Count == 0 ? Loc.Instance["Traces_None"]
            : Loc.Instance.Format("Traces_Found", real) + (info > 0 ? " " + Loc.Instance.Format("Traces_FoundInfo", info) : "");
        CleanButton.IsEnabled = real > 0;
    }

    private async void Clean_Click(object sender, RoutedEventArgs e)
    {
        CleanButton.IsEnabled = false;
        var items = _items;
        var r = await Task.Run(() => TraceCleaner.Execute(items));
        await ScanAsync();
        StatusText.Text = Loc.Instance.Format("Traces_Done", r.Removed, r.Failed.Count) +
            (r.Failed.Count > 0 ? "  " + string.Join("; ", r.Failed.Take(3).Select(f => f.Error)) : "");
    }
}
