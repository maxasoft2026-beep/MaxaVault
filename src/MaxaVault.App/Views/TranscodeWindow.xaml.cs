using System.Windows;
using System.Windows.Controls;
using MaxaVault.App.Localization;
using MaxaVault.Media;

namespace MaxaVault.App.Views;

/// <summary>
/// Б1 (29.11.2026): преди прекомпресиране – предупреждение за дългото натоварване на процесора, оценка на времето
/// (кратка проба от самия филм във всеки режим, без запис на файл) и избор на режима. Бутонът „Започни“ е
/// разрешен и докато трае мереното – тогава срещу режимите стои „…“.
/// </summary>
public partial class TranscodeWindow : Window
{
    private readonly string _source;
    private readonly uint _vb, _ab;
    private readonly TimeSpan _duration;
    private readonly int _channels;
    private readonly CancellationTokenSource _cts = new();

    public CpuLoad Load { get; private set; } = CpuLoad.Balanced;

    public TranscodeWindow(string source, uint videoBitrate, uint audioBitrate, TimeSpan duration, int audioChannels = 2)
    {
        InitializeComponent();
        _source = source; _vb = videoBitrate; _ab = audioBitrate; _duration = duration; _channels = audioChannels;
        SetLabels(null, null, null);
        Loaded += async (_, _) => await MeasureAsync();
        Closed += (_, _) => _cts.Cancel();
    }

    private void SetLabels(TimeSpan? fast, TimeSpan? balanced, TimeSpan? gentle)
    {
        int n = Environment.ProcessorCount;
        Label(FastBox, "Tr_Fast", fast, Ffmpeg.CoresFor(CpuLoad.Fast), n);
        Label(BalancedBox, "Tr_Balanced", balanced, Ffmpeg.CoresFor(CpuLoad.Balanced), n);
        Label(GentleBox, "Tr_Gentle", gentle, Ffmpeg.CoresFor(CpuLoad.Gentle), n);
    }

    // Текстът се пренася на нов ред (на немски/френски е дълъг) – иначе (?) излиза извън прозореца.
    private static void Label(RadioButton box, string key, TimeSpan? t, int cores, int all) =>
        box.Content = new TextBlock
        {
            Text = Loc.Instance.Format(key, t is { } v ? FormatTime(v) : "…", cores, all),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 420,
        };

    /// <summary>„~1 ч 25 мин“ / „~40 мин“ – закръглено нагоре до 5 минути (оценката е приблизителна).</summary>
    public static string FormatTime(TimeSpan t)
    {
        int min = Math.Max(5, (int)Math.Ceiling(t.TotalMinutes / 5) * 5);
        return min >= 60
            ? Loc.Instance.Format("Tr_TimeHM", min / 60, min % 60)
            : Loc.Instance.Format("Tr_TimeM", min);
    }

    private async Task MeasureAsync()
    {
        var est = new TimeSpan?[3];
        var loads = new[] { CpuLoad.Fast, CpuLoad.Balanced, CpuLoad.Gentle };
        try
        {
            for (int i = 0; i < loads.Length; i++)
            {
                double speed = await Transcoder.MeasureSpeedAsync(_source, _vb, _ab, _duration, loads[i], 10, _cts.Token, _channels);
                // +5 % за началото/края и записа на диска (пробата не пише файл).
                est[i] = TimeSpan.FromSeconds(_duration.TotalSeconds / Math.Max(speed, 0.01) * 1.05);
                SetLabels(est[0], est[1], est[2]);
            }
            MeasureText.Text = Loc.Instance["Tr_Measured"];
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            MeasureText.Text = Loc.Instance["Tr_MeasureFailed"] + " " + ex.Message;
        }
        MeasureBar.Visibility = Visibility.Collapsed;
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        Load = FastBox.IsChecked == true ? CpuLoad.Fast : GentleBox.IsChecked == true ? CpuLoad.Gentle : CpuLoad.Balanced;
        _cts.Cancel(); // спира пробата, ако още тече
        DialogResult = true;
    }
}
