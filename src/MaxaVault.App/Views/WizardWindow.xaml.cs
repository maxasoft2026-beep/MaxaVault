using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using MaxaVault.App.Localization;
using MaxaVault.App.Security;
using MaxaVault.Core.Creation;
using MaxaVault.Core.Driver;
using MaxaVault.Core.Volume;
using Microsoft.Win32;

namespace MaxaVault.App.Views;

/// <summary>
/// Съветник „Нов контейнер“ в 6 стъпки: вид → място и име → размер → парола →
/// парола на скрития (само ако има скрит) → ключ за възстановяване → създаване.
/// </summary>
public partial class WizardWindow : Window
{
    /// <summary>Пътят на създадения контейнер (за списъка в тази сесия).</summary>
    public string? CreatedPath { get; private set; }

    private int _page = 1;
    private bool _working;
    private long _fileSize, _hiddenSize;

    // Филм-контейнер
    private Media.VideoInfo? _movie;
    private string? _moviePath;
    private Core.Film.FilmPlan? _filmPlan;
    private Media.CpuLoad _cpuLoad = Media.CpuLoad.Balanced;
    private CancellationTokenSource? _cts;

    public WizardWindow()
    {
        InitializeComponent();
        foreach (var rb in new[] { KindNormal, KindGame, KindVhd, KindArchive, KindMovie })
            rb.Checked += (_, _) => { FillNameIdeas(); UpdateMovieMode(); };
        FillNameIdeas();
        ShowPage(1);
    }

    private bool IsMovie => KindMovie.IsChecked == true;

    /// <summary>Филм-контейнерът е само скрит контейнер (външното е самият филм) – отметката не важи.</summary>
    private bool HasHidden => !IsMovie && HiddenBox.IsChecked == true;

    private void UpdateMovieMode()
    {
        if (HiddenBox == null) return;
        HiddenBox.IsEnabled = !IsMovie;
        if (IsMovie) FileBox.Text = "";
    }

    private ContainerKind Kind =>
        KindMovie.IsChecked == true ? ContainerKind.Movie :
        KindGame.IsChecked == true ? ContainerKind.GameData :
        KindVhd.IsChecked == true ? ContainerKind.VirtualDisk :
        KindArchive.IsChecked == true ? ContainerKind.Archive : ContainerKind.Normal;

    private int[] Pages => HasHidden ? [1, 2, 3, 4, 5, 6] : [1, 2, 3, 4, 6];

    // ---------------- Навигация ----------------

    private void ShowPage(int p)
    {
        _page = p;
        var panels = new[] { Page1, Page2, Page3, Page4, Page5, Page6 };
        for (int i = 0; i < panels.Length; i++) panels[i].Visibility = i + 1 == p ? Visibility.Visible : Visibility.Collapsed;
        PageWork.Visibility = Visibility.Collapsed;
        ErrorText.Visibility = Visibility.Collapsed;

        int idx = Array.IndexOf(Pages, p);
        StepText.Text = Loc.Instance.Format("Wiz_Step", idx + 1, Pages.Length);
        BackButton.IsEnabled = idx > 0;
        NextButton.Content = Loc.Instance[p == 6 ? "Wiz_Create" : "Wiz_Next"];

        HiddenSizeRow.Visibility = HasHidden ? Visibility.Visible : Visibility.Collapsed;
        P4Head.Text = Loc.Instance[IsMovie ? "Wiz_P4Film" : HasHidden ? "Wiz_P4Outer" : "Wiz_P4"];
        var mv = IsMovie ? Visibility.Visible : Visibility.Collapsed;
        var nmv = IsMovie ? Visibility.Collapsed : Visibility.Visible;
        MovieSourcePanel.Visibility = mv;
        NameIdeas.Visibility = nmv;
        FilmSizePanel.Visibility = mv;
        SizeRow.Visibility = nmv;
        NaturalNote.Visibility = nmv;
        if (IsMovie) HiddenSizeRow.Visibility = Visibility.Collapsed;
        if (p == 2 && !IsMovie && string.IsNullOrWhiteSpace(FileBox.Text)) SuggestPath(CreationHelpers.SuggestName(Kind));
        if (p == 3 && IsMovie) RecomputeFilmPlan();
        if (p == 6) PreparePage6();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        int idx = Array.IndexOf(Pages, _page);
        if (idx > 0) ShowPage(Pages[idx - 1]);
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_working) return;
        // Б6: цяла флашка – отделен прозорец; съветникът се затваря след него.
        if (_page == 1 && KindFlash.IsChecked == true)
        {
            var fw = new FlashWindow { Owner = this };
            bool ok = fw.ShowDialog() == true;
            CreatedPath = ok ? fw.CreatedDevice : null;
            DialogResult = ok;
            return;
        }
        if (!Validate(_page)) return;
        int idx = Array.IndexOf(Pages, _page);
        if (idx < Pages.Length - 1) ShowPage(Pages[idx + 1]);
        else await CreateAsync();
    }

    private void Error(string key, params object[] args)
    {
        ErrorText.Text = args.Length > 0 ? Loc.Instance.Format(key, args) : Loc.Instance[key];
        ErrorText.Visibility = Visibility.Visible;
    }

    // ---------------- Стъпка 2: място и име ----------------

    private void FillNameIdeas()
    {
        if (NameIdeas == null) return;
        NameIdeas.Children.Clear();
        foreach (var n in CreationHelpers.SuggestNames(Kind))
        {
            var b = new Button { Content = n, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => SuggestPath(n);
            NameIdeas.Children.Add(b);
        }
        if (_page == 2 || !string.IsNullOrWhiteSpace(FileBox?.Text)) SuggestPath(CreationHelpers.SuggestName(Kind));
    }

    private void SuggestPath(string name)
    {
        string folder = string.IsNullOrWhiteSpace(FileBox.Text)
            ? CreationHelpers.SuggestFolder(Kind)
            : Path.GetDirectoryName(FileBox.Text.Trim('"')) ?? CreationHelpers.SuggestFolder(Kind);
        FileBox.Text = Path.Combine(folder, name);
    }

    private void BrowseSave_Click(object sender, RoutedEventArgs e)
    {
        var d = new SaveFileDialog
        {
            Title = Loc.Instance["Wiz_File"],
            AddToRecent = false,
            OverwritePrompt = false,
            FileName = Path.GetFileName(FileBox.Text),
            InitialDirectory = Path.GetDirectoryName(FileBox.Text) ?? CreationHelpers.SuggestFolder(Kind),
            Filter = Loc.Instance["Filter_All"] + "|*.*",
        };
        bool ok = d.ShowDialog(this) == true;
        App.ForgetDialog(d.FileNames);
        if (ok) FileBox.Text = d.FileName;
    }

    private void FileBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(FileBox.Text.Trim('"')));
            var free = new DriveInfo(root!).AvailableFreeSpace;
            FreeSpaceText.Text = Loc.Instance.Format("Wiz_FreeSpace", root!, ContainerItem.FormatSize(free));
        }
        catch { FreeSpaceText.Text = ""; }
    }

    // ---------------- Проверки по стъпки ----------------

    private string TargetPath => Path.GetFullPath(FileBox.Text.Trim().Trim('"'));

    private bool Validate(int page)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        switch (page)
        {
            case 2:
                if (IsMovie && (_movie == null || _moviePath == null)) { Error("Film_ErrNoSource"); return false; }
                try
                {
                    var p = TargetPath;
                    if (IsMovie && string.Equals(p, Path.GetFullPath(_moviePath!), StringComparison.OrdinalIgnoreCase))
                    { Error("Film_ErrSameFile"); return false; }
                    // Вътре винаги е MP4 – друго разширение (напр. .mkv) издава файла при всяка проверка.
                    if (IsMovie && Path.GetExtension(p).ToLowerInvariant() is not (".mp4" or ".m4v"))
                    { Error("Film_ErrExtension"); return false; }
                    if (!Directory.Exists(Path.GetDirectoryName(p))) { Error("Wiz_ErrFolder"); return false; }
                    if (File.Exists(p) || Directory.Exists(p)) { Error("Wiz_ErrExists"); return false; }
                }
                catch { Error("Wiz_ErrFolder"); return false; }
                return true;

            case 3 when IsMovie:
            {
                var plan = RecomputeFilmPlan();
                if (plan == null || plan.Warnings.HasFlag(Core.Film.FilmWarning.Impossible)) { Error("Film_ErrImpossible"); return false; }
                if (plan.ContainerSize < 10L << 20) { Error("Wiz_ErrSize"); return false; }
                long freeF = new DriveInfo(Path.GetPathRoot(TargetPath)!).AvailableFreeSpace;
                // При прекомпресиране/пренасяне в MP4 за кратко има два файла (временният и готовият).
                long need = plan.TotalSize * (plan.NeedsTranscode || !_movie!.IsMp4 ? 2 : 1) + (64L << 20);
                if (need > freeF) { Error("Wiz_ErrNoSpace", ContainerItem.FormatSize(freeF)); return false; }
                // Б3: думи в името, които не отговарят на съдържанието. Тук – след избора „без/с прекомпресиране“:
                // при запазено видео HEVC „x265“ в името е вярно; при прекомпресиране вътре е H.264.
                string outVideo = plan.NeedsTranscode ? "h264" : _movie!.VideoCodec;
                int outChannels = _movie!.AudioChannels >= 6 ? 6 : 2; // 5.1 остава 5.1 и в трите случая
                if (Core.Film.FilmPlanner.ContradictingWords(TargetPath, outChannels, outVideo) is { Count: > 0 } words &&
                    MessageBox.Show(this, Loc.Instance.Format("Film_WarnName", string.Join(", ", words)), "MaxaVault",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return false;
                if (plan.Warnings != Core.Film.FilmWarning.None &&
                    MessageBox.Show(this, FilmWarnings(plan.Warnings) + "\n\n" + Loc.Instance["Film_AskContinue"], "MaxaVault",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return false;
                // Б1: прекомпресирането трае дълго – предупреждение, оценка на времето и избор на натоварването.
                if (plan.NeedsTranscode)
                {
                    var tw = new TranscodeWindow(_moviePath!, plan.VideoBitrate, plan.AudioBitrate, _movie!.Duration,
                        _movie.AudioChannels) { Owner = this };
                    if (tw.ShowDialog() != true) return false;
                    _cpuLoad = tw.Load;
                }
                _filmPlan = plan;
                return true;
            }

            case 3:
                if (!TryParseSize(SizeBox.Text, SizeUnit.SelectedIndex, out long wanted) || wanted < 10L << 20)
                { Error("Wiz_ErrSize"); return false; }
                _fileSize = CreationHelpers.NaturalSize(wanted);
                long free = new DriveInfo(Path.GetPathRoot(TargetPath)!).AvailableFreeSpace;
                if (_fileSize + (64L << 20) > free) { Error("Wiz_ErrNoSpace", ContainerItem.FormatSize(free)); return false; }
                if (HasHidden)
                {
                    long max = CreationHelpers.MaxHiddenSize(_fileSize);
                    if (!TryParseSize(HiddenSizeBox.Text, HiddenSizeUnit.SelectedIndex, out long h) || h < 5L << 20 || h > max)
                    { Error("Wiz_ErrHiddenSize", ContainerItem.FormatSize(max)); return false; }
                    _hiddenSize = h / 4096 * 4096;
                }
                return true;

            case 4:
                return CheckPassword(Pw1, Pw1b, null) && CheckKeyfiles();

            case 5:
                return CheckPassword(Pw2, Pw2b, Pw1);

            case 6:
                if (RecoveryBox.IsChecked == true && WrittenBox.IsChecked != true) { Error("Wiz_ErrWritten"); return false; }
                return true;
        }
        return true;
    }

    // ---------------- Филм-контейнер ----------------

    private async void BrowseMovie_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog
        {
            Title = Loc.Instance["Film_Source"], AddToRecent = false,
            Filter = Loc.Instance["Film_Filter"] + "|*.mp4;*.m4v;*.mkv;*.avi;*.mov;*.wmv|" + Loc.Instance["Filter_All"] + "|*.*",
        };
        // v1.3.0: ffmpeg не е в инсталатора – намиране или изтегляне (само със съгласие) преди първия филм.
        if (!Media.Ffmpeg.IsReady() && new FfmpegWindow { Owner = this }.ShowDialog() != true) return;
        bool chosen = d.ShowDialog(this) == true;
        App.ForgetDialog(d.FileNames);
        if (!chosen) return;
        _movie = null; _moviePath = null;
        MovieBox.Text = d.FileName;
        MovieInfoText.Text = Loc.Instance["Film_Probing"];
        try
        {
            var info = await Media.Transcoder.ProbeAsync(d.FileName);
            if (info.Duration <= TimeSpan.Zero || info.Height == 0) throw new InvalidDataException();
            _movie = info; _moviePath = d.FileName;
            MovieInfoText.Text = Loc.Instance.Format("Film_Info", info.Duration.ToString(@"h\:mm\:ss"),
                $"{info.Width}×{info.Height}", ContainerItem.FormatSize(info.FileSize))
                + $" · {info.VideoCodec.ToUpperInvariant()}" + (info.AudioCodec is { } ac ? $" + {ac.ToUpperInvariant()}" : "");
            FileBox.Text = Path.Combine(Path.GetDirectoryName(d.FileName)!, Core.Film.FilmPlanner.NeutralName(d.FileName));
            // По подразбиране: общ размер ≈ размера на оригинала (правдоподобно), контейнер ≈ 20 % от него
            // (под прага за предупреждение от Б3 – 25 %).
            double gb = info.FileSize / (double)(1L << 30);
            FilmTotalUnit.SelectedIndex = 1;
            FilmTotalBox.Text = Math.Round(gb, 2).ToString(CultureInfo.InvariantCulture);
            FilmContainerUnit.SelectedIndex = 1;
            FilmContainerBox.Text = Math.Round(gb * 0.20, 2).ToString(CultureInfo.InvariantCulture);
        }
        catch (Media.FfmpegMissingException ex)
        {
            MovieInfoText.Text = Loc.Instance["Film_ErrNoFfmpeg"] + "\n" + ex.Message;
        }
        catch (Media.ProbeEmptyException ex)
        {
            MovieInfoText.Text = Loc.Instance["Film_ErrContained"] + " (" + ex.Message + ")";
        }
        catch (Exception ex)
        {
            // Причината (от ffprobe) – за да се вижда какво точно не е наред с файла.
            MovieInfoText.Text = Loc.Instance["Film_ErrProbe"] + "\n" + ex.Message;
        }
    }

    private void FilmSize_Changed(object sender, RoutedEventArgs e) => RecomputeFilmPlan();

    /// <summary>Изчислява плана от полетата и го показва; null – ако полетата са непопълнени/грешни.</summary>
    /// <summary>Избран е „без прекомпресиране“ (и филмът позволява).</summary>
    private bool KeepVideo => _movie?.CanKeepVideo == true && FilmKeepBox.IsChecked == true;
    private bool _settingTotal;

    private void FilmMode_Changed(object sender, RoutedEventArgs e) => RecomputeFilmPlan();

    private Core.Film.FilmPlan? RecomputeFilmPlan()
    {
        if (FilmPlanText == null || FilmWarnText == null || FilmKeepBox == null || _settingTotal) return null;
        FilmPlanText.Text = FilmWarnText.Text = "";
        if (_movie == null) return null;
        FilmModePanel.Visibility = _movie.CanKeepVideo ? Visibility.Visible : Visibility.Collapsed;
        if (!TryParseSize(FilmContainerBox.Text, FilmContainerUnit.SelectedIndex, out long cont)) return null;
        // „Без прекомпресиране“: общият размер не се избира – той е филмът + контейнерът.
        FilmTotalBox.IsEnabled = FilmTotalUnit.IsEnabled = !KeepVideo;
        if (KeepVideo)
        {
            long keep = Core.Film.FilmPlanner.KeepTotalSize(_movie.FileSize, cont);
            _settingTotal = true;
            try
            {
                FilmTotalUnit.SelectedIndex = 1;
                FilmTotalBox.Text = (keep / (double)(1L << 30)).ToString("0.###", CultureInfo.InvariantCulture);
            }
            finally { _settingTotal = false; }
        }
        if (!TryParseSize(FilmTotalBox.Text, FilmTotalUnit.SelectedIndex, out long total)) return null;
        if (KeepVideo) total = Core.Film.FilmPlanner.KeepTotalSize(_movie.FileSize, cont); // точно, без закръгляне на текста
        var plan = Core.Film.FilmPlanner.Compute(_movie.Duration, _movie.Height, _movie.FileSize, _movie.CanKeepVideo, total, cont,
            Core.Film.FilmPlanner.AudioBitrateFor(_movie.AudioChannels), forceTranscode: !KeepVideo);
        if (!plan.Warnings.HasFlag(Core.Film.FilmWarning.Impossible))
            FilmPlanText.Text = Loc.Instance.Format(plan.NeedsTranscode ? "Film_PlanTranscode" : "Film_PlanCopy",
                ContainerItem.FormatSize(plan.MovieBudget), (plan.VideoBitrate / 1000).ToString("N0"),
                (Core.Film.FilmPlanner.MinVideoBitrate(_movie.Height) / 1000).ToString("N0"));
        FilmWarnText.Text = FilmWarnings(plan.Warnings);
        return plan;
    }

    private static string FilmWarnings(Core.Film.FilmWarning w)
    {
        var parts = new List<string>();
        if (w.HasFlag(Core.Film.FilmWarning.Impossible)) parts.Add(Loc.Instance["Film_WarnImpossible"]);
        else
        {
            if (w.HasFlag(Core.Film.FilmWarning.LowQuality)) parts.Add(Loc.Instance["Film_WarnLowQuality"]);
            if (w.HasFlag(Core.Film.FilmWarning.SuspiciousRatio)) parts.Add(Loc.Instance["Film_WarnRatio"]);
        }
        return string.Join("\n", parts);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // По време на създаването не се затваря; „Отказ“ спира само прекомпресирането на филма.
        if (_working)
        {
            e.Cancel = true;
            _cts?.Cancel();
        }
        base.OnClosing(e);
    }

    private static bool TryParseSize(string text, int unitIndex, out long bytes)
    {
        bytes = 0;
        if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || v <= 0)
            return false;
        bytes = (long)(v * (unitIndex == 1 ? 1L << 30 : 1L << 20));
        return true;
    }

    private bool CheckPassword(PasswordBox a, PasswordBox b, PasswordBox? mustDiffer)
    {
        var x = SecretText.ToUtf8(a.SecurePassword);
        var y = SecretText.ToUtf8(b.SecurePassword);
        byte[]? other = mustDiffer != null ? SecretText.ToUtf8(mustDiffer.SecurePassword) : null;
        try
        {
            if (x.Length == 0) { Error("Err_EmptyPassword"); return false; }
            if (x.Length > HeaderCodec.MaxPasswordBytes) { Error("Wiz_ErrTooLong"); return false; }
            if (x.Length != y.Length || !CryptographicOperations.FixedTimeEquals(x, y)) { Error("Wiz_ErrMismatch"); return false; }
            if (other != null && other.Length == x.Length && CryptographicOperations.FixedTimeEquals(x, other))
            { Error("Wiz_ErrSameAsOuter"); return false; }
            if (Strength(a) <= PasswordStrength.Weak &&
                MessageBox.Show(this, Loc.Instance["Wiz_AskWeak"], "MaxaVault", MessageBoxButton.YesNo,
                    MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return false;
            return true;
        }
        finally
        {
            SecretText.Wipe(x); SecretText.Wipe(y); SecretText.Wipe(other);
        }
    }

    private bool CheckKeyfiles()
    {
        foreach (string f in KeyfileList.Items)
        {
            try { using var s = File.OpenRead(f); if (s.Length == 0) throw new InvalidDataException(); }
            catch { Error("Err_Keyfile"); return false; }
        }
        return true;
    }

    // ---------------- Сила на паролата ----------------

    private static PasswordStrength Strength(PasswordBox box) => Analyze(box).Report.Strength;

    /// <summary>
    /// Статистика (дължина, видове знаци) и оценката на zxcvbn (Б9). Знаците се копират за миг и се зачистват;
    /// zxcvbn обаче иска текст (string) – той остава за кратко в паметта (вж. PasswordEstimator).
    /// </summary>
    private static (CreationHelpers.PasswordStats Stats, PasswordReport Report) Analyze(PasswordBox box)
    {
        using var s = box.SecurePassword;
        if (s.Length == 0) return (CreationHelpers.Analyze([]), new PasswordReport(0, 0, null, []));
        IntPtr bstr = Marshal.SecureStringToBSTR(s);
        var chars = new char[s.Length];
        try
        {
            Marshal.Copy(bstr, chars, 0, chars.Length);
            return (CreationHelpers.Analyze(chars), PasswordEstimator.Estimate(new string(chars)));
        }
        finally
        {
            Marshal.ZeroFreeBSTR(bstr);
            Array.Clear(chars);
        }
    }

    private void Pw_Changed(object sender, RoutedEventArgs e)
    {
        var box = (PasswordBox)sender;
        var (st, rep) = Analyze(box);
        var strength = st.Length == 0 ? PasswordStrength.Empty : rep.Strength;
        var (bar, text, stats, tips) = box == Pw1 ? (Strength1, Strength1Text, Stats1, Tips1) : (Strength2, Strength2Text, Stats2, Tips2);
        bar.Value = (int)strength;
        text.Text = strength == PasswordStrength.Empty ? "" : Loc.Instance["Strength_" + strength];
        // Цвят (Б9): червено – слаба, жълто – средна, зелено – силна.
        var brush = new System.Windows.Media.SolidColorBrush(rep.Score <= 1 ? System.Windows.Media.Color.FromRgb(0xD1, 0x34, 0x38)
            : rep.Score == 2 ? System.Windows.Media.Color.FromRgb(0xC2, 0x7C, 0x0E) : System.Windows.Media.Color.FromRgb(0x10, 0x7C, 0x10));
        bar.Foreground = text.Foreground = tips.Foreground = brush;
        stats.Text = st.Length == 0 ? "" : StatsText(st, rep);
        tips.Text = st.Length == 0 ? "" : TipsText(rep, box == Pw1 && KeyfileList.Items.Count > 0);
    }

    /// <summary>„12 знака · малки, главни, цифри“ + табличка: 1 видеокарта / 1000 видеокарти / държава.</summary>
    private static string StatsText(CreationHelpers.PasswordStats st, PasswordReport rep)
    {
        var L = Loc.Instance;
        var kinds = new List<string>();
        if (st.Lower) kinds.Add(L["Pw_Lower"]);
        if (st.Upper) kinds.Add(L["Pw_Upper"]);
        if (st.Digits) kinds.Add(L["Pw_Digits"]);
        if (st.Symbols) kinds.Add(L["Pw_Symbols"]);
        if (st.Other) kinds.Add(L["Pw_Other"]);
        return L.Format("Pw_Stats2", st.Length, string.Join(", ", kinds)) + "\n" +
               L["Pw_CrackHead"] + "\n" +
               "   " + L.Format("Pw_CrackOneGpu", HumanTime(PasswordEstimator.CrackSeconds(rep.Guesses, PasswordEstimator.PerSecondOneGpu))) + "\n" +
               "   " + L.Format("Pw_CrackFarm", HumanTime(PasswordEstimator.CrackSeconds(rep.Guesses, PasswordEstimator.PerSecondThousandGpus))) + "\n" +
               "   " + L.Format("Pw_CrackState", HumanTime(PasswordEstimator.CrackSeconds(rep.Guesses, PasswordEstimator.PerSecondState)));
    }

    /// <summary>Предупреждение + съвети от zxcvbn (на езика на програмата) и бележка за ключовия файл.</summary>
    private static string TipsText(PasswordReport rep, bool hasKeyfile)
    {
        var L = Loc.Instance;
        var lines = new List<string>();
        if (rep.WarningKey != null) lines.Add(L[rep.WarningKey]);
        lines.AddRange(rep.SuggestionKeys.Take(2).Select(k => "• " + L[k]));
        if (hasKeyfile) lines.Add(L["Pw_KeyfileNote"]);
        lines.Add(L["Pw_Approx"]);
        return string.Join("\n", lines);
    }

    private static string HumanTime(double seconds)
    {
        var L = Loc.Instance;
        const double min = 60, hour = 3600, day = 86400, year = 365.25 * 86400;
        if (seconds < 1) return L["Pw_TimeInstant"];
        if (seconds < min) return L.Format("Pw_TimeSec", Math.Round(seconds));
        if (seconds < hour) return L.Format("Pw_TimeMin", Math.Round(seconds / min));
        if (seconds < day) return L.Format("Pw_TimeHour", Math.Round(seconds / hour));
        if (seconds < year) return L.Format("Pw_TimeDay", Math.Round(seconds / day));
        double y = seconds / year;
        if (y >= 1e9) return L["Pw_TimeHuge"];
        return L.Format("Pw_TimeYear", y < 1000 ? Math.Round(y).ToString("N0", L.Culture) : y.ToString("N0", L.Culture));
    }

    // ---------------- Ключови файлове ----------------

    private void AddKeyfile_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog
        {
            Title = Loc.Instance["Open_Keyfiles"], Multiselect = true, AddToRecent = false,
            Filter = Loc.Instance["Filter_All"] + "|*.*",
        };
        bool ok = d.ShowDialog(this) == true;
        App.ForgetDialog(d.FileNames);
        if (ok)
            foreach (var f in d.FileNames)
                if (!KeyfileList.Items.Contains(f)) KeyfileList.Items.Add(f);
        UpdateKeyfileTip();
    }

    private void Keyfile_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (KeyfileList.SelectedItem != null) KeyfileList.Items.Remove(KeyfileList.SelectedItem);
        UpdateKeyfileTip();
    }

    /// <summary>
    /// Б4д: без ключов файл – съвет за флашка; ключов файл на същия компютър – че е по-сигурно на флашка;
    /// всички на сменяем диск – нищо.
    /// </summary>
    private void UpdateKeyfileTip()
    {
        var files = KeyfileList.Items.Cast<string>().ToList();
        bool allRemovable = files.Count > 0 && files.All(f =>
        {
            try { return new DriveInfo(Path.GetPathRoot(f)!).DriveType == DriveType.Removable; } catch { return false; }
        });
        KeyfileTip.Visibility = allRemovable ? Visibility.Collapsed : Visibility.Visible;
        KeyfileTip.Text = Loc.Instance[files.Count == 0 ? "Wiz_KeyfileTip" : "Wiz_KeyfileLocal"];
        Pw_Changed(Pw1, new RoutedEventArgs()); // бележката за ключовия файл под паролата (Б9)
    }

    // ---------------- Стъпка 6: ключ за възстановяване ----------------

    private void PreparePage6()
    {
        if (string.IsNullOrEmpty(RecoveryKey1.Text)) RecoveryKey1.Text = RecoveryKey.Generate();
        if (HasHidden && string.IsNullOrEmpty(RecoveryKey2.Text)) RecoveryKey2.Text = RecoveryKey.Generate();
        var hv = HasHidden ? Visibility.Visible : Visibility.Collapsed;
        RecoveryLabel2.Visibility = RecoveryKey2.Visibility = hv;
        DecoyRow.Visibility = hv;
        RecoveryLabel1.Text = Loc.Instance[HasHidden ? "Wiz_RecoveryOuter" : "Wiz_RecoveryMain"];
        Recovery_Changed(this, new RoutedEventArgs());
    }

    private void Recovery_Changed(object sender, RoutedEventArgs e)
    {
        if (RecoveryPanel != null)
            RecoveryPanel.Visibility = RecoveryBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- Създаване ----------------

    private async Task CreateAsync()
    {
        if (IsMovie) { await CreateFilmAsync(); return; }
        var path = TargetPath;
        var keyfiles = KeyfileList.Items.Cast<string>().ToList();
        bool hidden = HasHidden, recovery = RecoveryBox.IsChecked == true, decoy = hidden && DecoyBox.IsChecked == true;
        string key1 = RecoveryKey1.Text, key2 = RecoveryKey2.Text;

        Credentials outer, hiddenC;
        try
        {
            outer = Make(Pw1, keyfiles);
            hiddenC = hidden ? Make(Pw2, keyfiles) : null!;
        }
        catch (Exception ex) { Error("Err_Keyfile"); Debug.WriteLine(ex.Message); return; }

        _working = true;
        Page6.Visibility = Visibility.Collapsed;
        PageWork.Visibility = Visibility.Visible;
        NextButton.IsEnabled = BackButton.IsEnabled = CancelButton.IsEnabled = false;

        var progress = new Progress<double>(v => { WorkBar.Value = v; });
        void Stage(string key) => Dispatcher.Invoke(() => WorkText.Text = Loc.Instance[key]);

        string? error = null;
        try
        {
            error = await Task.Run(() =>
            {
                Stage("Wiz_StageFill");
                var err = ContainerCreator.CreateFormatted(path,
                    new CreateOptions { FileSize = _fileSize, HiddenSize = hidden ? _hiddenSize : 0, Progress = progress },
                    outer, hidden ? hiddenC : null);
                if (err != null) return err;

                if (recovery)
                {
                    Stage("Wiz_StageRecovery");
                    using (var r = RecoveryKey.ToCredentials(key1)) Container.WriteEmbeddedRecovery(path, outer, r);
                    if (hidden)
                        using (var r = RecoveryKey.ToCredentials(key2)) Container.WriteEmbeddedRecovery(path, hiddenC, r);
                }

                if (decoy)
                {
                    Stage("Wiz_StageDecoy");
                    var letter = VeraCryptDriver.FreeLetters().FirstOrDefault();
                    if (letter != default &&
                        VeraCryptDriver.MountFile(path, letter, outer, new MountOptions { ProtectHidden = hiddenC }).Ok)
                        Process.Start(new ProcessStartInfo("explorer.exe", $"{letter}:\\") { UseShellExecute = true });
                }
                return null;
            });
        }
        catch (Exception ex) { error = ex.Message; }
        finally
        {
            outer.Dispose();
            hiddenC?.Dispose();
            Pw1.Clear(); Pw1b.Clear(); Pw2.Clear(); Pw2b.Clear();
            RecoveryKey1.Clear(); RecoveryKey2.Clear();
            _working = false;
        }

        if (error != null)
        {
            MessageBox.Show(this, Loc.Instance["Wiz_Failed"] + "\n" + error, "MaxaVault", MessageBoxButton.OK, MessageBoxImage.Error);
            CancelButton.IsEnabled = true;
            return;
        }

        CreatedPath = path;
        MessageBox.Show(this, Loc.Instance[decoy ? "Wiz_DoneDecoy" : "Wiz_Done"], "MaxaVault",
            MessageBoxButton.OK, MessageBoxImage.Information);
        DialogResult = true;
    }

    /// <summary>
    /// Филм-контейнер: (ако трябва) прекомпресиране на филма до временен файл в същата папка →
    /// филм + скрит контейнер → форматиране → ключ за възстановяване. Оригиналът не се пипа.
    /// </summary>
    private async Task CreateFilmAsync()
    {
        var path = TargetPath;
        var source = _moviePath!;
        var plan = _filmPlan!;
        var movie = _movie!;
        bool remux = !plan.NeedsTranscode && !movie.IsMp4; // H.264 от MKV/AVI → MP4 без прекомпресиране
        var keyfiles = KeyfileList.Items.Cast<string>().ToList();
        bool recovery = RecoveryBox.IsChecked == true;
        string key1 = RecoveryKey1.Text;

        Credentials creds;
        try { creds = Make(Pw1, keyfiles); }
        catch (Exception ex) { Error("Err_Keyfile"); Debug.WriteLine(ex.Message); return; }

        _working = true;
        _cts = new CancellationTokenSource();
        Page6.Visibility = Visibility.Collapsed;
        PageWork.Visibility = Visibility.Visible;
        NextButton.IsEnabled = BackButton.IsEnabled = false;
        CancelButton.IsEnabled = plan.NeedsTranscode || remux;

        string? temp = null;
        string? error = null;
        bool cancelled = false;
        try
        {
            string mp4 = source;
            if (plan.NeedsTranscode || remux)
            {
                temp = Path.Combine(Path.GetDirectoryName(path)!, ".mvtmp_" + Guid.NewGuid().ToString("N")[..8] + ".mp4");
                var sw = Stopwatch.StartNew();
                string stageKey = remux ? "Film_StageRemux" : "Film_StageTranscode";
                WorkText.Text = Loc.Instance.Format(stageKey, 0, "…");
                var tp = new Progress<double>(v =>
                {
                    WorkBar.Value = v;
                    string left = v > 0.02
                        ? TimeSpan.FromSeconds(sw.Elapsed.TotalSeconds * (1 - v) / v).ToString(@"h\:mm\:ss")
                        : "…";
                    WorkText.Text = Loc.Instance.Format(stageKey, (int)(v * 100), left);
                });
                if (remux)
                    await Media.Transcoder.RemuxAsync(source, temp, movie, tp, _cts.Token); // HEVC → hvc1; DTS/TrueHD → AAC
                else
                    await Media.Transcoder.TranscodeAsync(source, temp, plan.VideoBitrate, plan.AudioBitrate,
                        movie.Duration, tp, _cts.Token, _cpuLoad, movie.AudioChannels);
                try { File.SetAttributes(temp, FileAttributes.Hidden); } catch { }
                // Готовият филм може да излезе различен от плана – контейнерът си остава с избрания размер,
                // а общият размер се допълва до избрания (FilmContainer.Build, targetFileSize).
                mp4 = temp;
            }

            CancelButton.IsEnabled = false;
            WorkText.Text = Loc.Instance["Wiz_StageFill"];
            WorkBar.Value = 0;
            var progress = new Progress<double>(v => WorkBar.Value = v);
            void Stage(string key) => Dispatcher.Invoke(() => WorkText.Text = Loc.Instance[key]);
            long contSize = plan.ContainerSize;
            long totalSize = plan.TotalSize;
            error = await Task.Run(() =>
            {
                var err = ContainerCreator.CreateFilmFormatted(mp4, path, contSize, creds, progress, totalSize);
                if (err != null) return err;
                if (recovery)
                {
                    Stage("Wiz_StageRecovery");
                    using var r = RecoveryKey.ToCredentials(key1);
                    Container.WriteEmbeddedRecovery(path, creds, r);
                }
                return null;
            });
        }
        catch (OperationCanceledException) { cancelled = true; }
        catch (Media.FfmpegContainedException ex)
        {
            // Антивирус (COMODO) е изолирал ffmpeg – файлът е в неговата изолация, не тук.
            error = Loc.Instance["Film_ErrContained"] + (ex.SandboxCopy != null ? "\n\n" + ex.SandboxCopy : "");
        }
        catch (Exception ex) { error = ex.Message; }
        finally
        {
            if (temp != null) try { File.Delete(temp); } catch { }
            creds.Dispose();
            _cts.Dispose(); _cts = null;
            Pw1.Clear(); Pw1b.Clear();
            RecoveryKey1.Clear();
            _working = false;
        }

        if (cancelled || error != null)
        {
            if (!cancelled)
                MessageBox.Show(this, Loc.Instance["Wiz_Failed"] + "\n" + error, "MaxaVault", MessageBoxButton.OK, MessageBoxImage.Error);
            DialogResult = false;
            return;
        }

        // Б3: датите като на оригиналния филм – нов файл „от днес“ при стар филм е странен.
        try
        {
            var src = new FileInfo(source);
            File.SetCreationTime(path, src.CreationTime);
            File.SetLastWriteTime(path, src.LastWriteTime);
            File.SetLastAccessTime(path, src.LastAccessTime);
        }
        catch { }

        CreatedPath = path;
        MessageBox.Show(this, Loc.Instance["Film_Done"], "MaxaVault", MessageBoxButton.OK, MessageBoxImage.Information);
        DialogResult = true;
    }

    private static Credentials Make(PasswordBox box, List<string> keyfiles)
    {
        var raw = SecretText.ToUtf8(box.SecurePassword);
        try { return new Credentials(Keyfiles.Apply(raw, keyfiles), VolumeDefaults.Pim, VolumeDefaults.DefaultPrf); }
        finally { SecretText.Wipe(raw); }
    }
}
