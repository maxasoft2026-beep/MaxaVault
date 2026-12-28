using System.IO;
using System.Windows;
using MaxaVault.App.Localization;
using MaxaVault.App.Settings;
using MaxaVault.App.Views;
using MaxaVault.Core;
using MaxaVault.Core.Driver;
using MaxaVault.Core.Update;

namespace MaxaVault.App;

public partial class App : Application
{
    /// <summary>Текущите настройки (без пароли и пътища).</summary>
    public static AppSettings Settings { get; private set; } = new();

    private static Mutex? _single;

    /// <summary>Тихото обновяване.</summary>
    public static Updater Updates { get; } = new(new UpdaterOptions());

    /// <summary>Обновява се само инсталираната програма (има деинсталатор на Inno Setup), не преносимата.</summary>
    public static bool CanInstallUpdates { get; } =
        !AppSettings.IsPortable && File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    /// <summary>След паника при изход не се пуска нищо – обновяването чака следващото затваряне.</summary>
    public static bool PanicUsed { get; set; }

    private bool _running, _windowsEnding, _selfCheck;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Деинсталаторът моли работещата програма да се затвори.
        if (e.Args is ["--krai"]) { Environment.Exit(UninstallHelper.CloseRunning()); return; }

        // Команди от инсталатора (без прозорци): постоянна инсталация/махане на драйвера.
        if (e.Args.Length == 1 && e.Args[0] is "--install-driver" or "--uninstall-driver")
        {
            var r = e.Args[0] == "--install-driver"
                ? Core.Driver.DriverService.Install(AppContext.BaseDirectory)
                : Core.Driver.DriverService.Uninstall();
            if (e.Args[0] == "--uninstall-driver") UninstallHelper.RestoreWindows();
            Shutdown(r is Core.Driver.DriverSetupResult.Ok or Core.Driver.DriverSetupResult.AlreadyPresent
                or Core.Driver.DriverSetupResult.NotOurs ? 0 : 10 + (int)r);
            return;
        }

        // Проба след обновяване: зарежда се без прозорец и без да се пипа нищо; код 0 само ако е очакваната версия.
        if (e.Args is ["--self-check", var expected])
        {
            // Направо изход – без събитията при затваряне: те чистят следи и затварят контейнери.
            Environment.Exit(ProbeSelf(expected));
            return;
        }
        if (CanInstallUpdates && Updates.InstallingNow()) { _selfCheck = true; Shutdown(); return; } // ще се отвори сама след това

        // Само един екземпляр (два биха се борили за горещите клавиши и контейнерите).
        _single = new Mutex(true, @"Local\MaxaVault.App", out bool first);
        if (!first)
        {
            ActivateExisting();
            Shutdown();
            return;
        }

        // Грешките се показват, но НЕ се записват никъде (без логове).
        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show(ex.Exception.Message, "MaxaVault", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };

        bool firstRun = !AppSettings.Exists;
        Settings = AppSettings.Load();

        // Програмата излиза само изрично – при отворени контейнери остава като икона долу вдясно.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        if (firstRun)
        {
            // Езикът се избира при първото пускане. Ако инсталаторът е оставил избрания там език
            // (language.txt до програмата) – взема се той, без втори въпрос.
            string? fromSetup = InstallerLanguage();
            if (fromSetup != null) Settings.Language = fromSetup;
            else
            {
                var lang = new LanguageWindow();
                if (lang.ShowDialog() != true) { Shutdown(); return; }
                Settings.Language = lang.SelectedLanguage;
            }
            TrySave();
        }

        Loc.Instance.Culture = Loc.FromCode(Settings.Language);

        // Затваряне при изключване/заспиване + настройката за pagefile (тя иска админ права).
        SystemWatcher.Start(this);
        TraceGuard.Start();
        if (IsAdmin) SystemWatcher.ApplyPagefileSetting();

        // Няма драйвер (напр. от флашка на чужд компютър) – временно зареждане на драйвера до програмата.
        // Маха се при изход (OnExit). Ако няма файл до програмата – главният прозорец показва съобщение.
        if (IsAdmin && !Core.Driver.VeraCryptDriver.IsAvailable &&
            File.Exists(Core.Driver.DriverService.BundledPath(AppContext.BaseDirectory)))
        {
            var r = Core.Driver.DriverService.LoadTemporary(AppContext.BaseDirectory);
            if (r is not (Core.Driver.DriverSetupResult.Ok or Core.Driver.DriverSetupResult.AlreadyPresent))
                MessageBox.Show(Loc.Instance.Format("Err_DriverLoad", Core.Driver.DriverService.Describe(r)), "MaxaVault",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        Security.ClipboardGuard.Install();
        ForgetDialog(); // остатъци от минали пускания (напр. от версии преди 1.2.1)

        var main = new MainWindow();
        MainWindow = main;
        main.Show();
        _ = StartupChecksAsync(main);
        _running = true;
        // При махане на програмата не се слага свалено обновяване.
        UninstallHelper.Listen(this, () => { _windowsEnding = true; main.ExitForUninstall(); });
        SessionEnding += (_, _) => _windowsEnding = true;
        if (CanInstallUpdates && Settings.AutoUpdate) _ = Task.Run(() => Updates.RunQuietAsync());
    }

    /// <summary>
    /// Свалената нова версия се инсталира само при обикновен изход: никога при отворен контейнер, след паника
    /// или при изключване на Windows. Драйверът не се пипа (инсталаторът не сменя вече сложен драйвер).
    /// </summary>
    private void ApplyUpdate()
    {
        if (!_running || _windowsEnding || PanicUsed || !CanInstallUpdates || Updates.ReadyVersion is null) return;
        try
        {
            if (VeraCryptDriver.IsAvailable && VeraCryptDriver.GetMounted().Count > 0) return;
            Updates.ApplyOnExit()?.Dispose();
        }
        catch { /* няма сигурен отговор от драйвера – не се обновява */ }
    }

    private static int ProbeSelf(string expected)
    {
        try
        {
            if (AppInfo.VersionText != expected) return 2;
            if (!DriverService.VerifyFile(DriverService.BundledPath(AppContext.BaseDirectory))) return 3;
            Loc.Instance.Culture = Loc.FromCode(AppSettings.Load().Language);
            // MainWindow НЕ се създава: затварянето му затваря контейнерите. Стига, че всички части на програмата се зареждат.
            foreach (var t in new[] { typeof(MainWindow), typeof(OpenWindow), typeof(WizardWindow), typeof(Cleanup.TraceCleaner),
                         typeof(Office.OfficeAutomation), typeof(Media.Ffmpeg), typeof(Core.Volume.Container) })
                System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(t.TypeHandle);
            _ = new AboutWindow();
            return 0;
        }
        catch { return 1; }
    }

    /// <summary>
    /// Б4б/г: подписът на програмата и антивирусът – във фонов поток, за да не бавят пускането.
    /// Предупреждава само при проблем; иначе нищо не показва.
    /// </summary>
    private static async Task StartupChecksAsync(Window owner)
    {
        var sig = await Task.Run(Security.SelfCheck.Check);
        if (sig == Security.SignatureState.Invalid)
            MessageBox.Show(owner, Loc.Instance["Sig_InvalidWarn"], "MaxaVault", MessageBoxButton.OK, MessageBoxImage.Stop);
        if (!Settings.CheckAntivirus) return;
        var av = await Task.Run(Security.Antivirus.Query);
        if (Security.Antivirus.IsProtected(av) == false)
            MessageBox.Show(owner, Loc.Instance["Av_Warn"] + "\n\n" + Security.Antivirus.Describe(av), "MaxaVault",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_selfCheck) { base.OnExit(e); return; }
        if (Settings.ClearClipboard) Security.ClipboardGuard.Clear();
        ForgetDialog();
        // Временно зареденият драйвер се маха (само ако няма отворени контейнери).
        try { if (Core.Driver.DriverService.LoadedTemporarily) Core.Driver.DriverService.UnloadTemporary(); }
        catch { }
        ApplyUpdate();
        base.OnExit(e);
    }

    /// <summary>Показва вече работещия MaxaVault (и ако е само икона долу вдясно).</summary>
    private static void ActivateExisting()
    {
        var me = System.Diagnostics.Process.GetCurrentProcess();
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(me.ProcessName))
        {
            if (p.Id == me.Id) continue;
            var h = FindWindowByProcess(p.Id);
            if (h != IntPtr.Zero) { ShowWindow(h, 9 /* SW_RESTORE */); SetForegroundWindow(h); }
        }
    }

    private static IntPtr FindWindowByProcess(int pid)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint p);
            var sb = new System.Text.StringBuilder(64);
            GetWindowText(h, sb, 64);
            if (p == pid && sb.ToString() == "MaxaVault") { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);

    /// <summary>
    /// Маха „паметта“ на диалозите „Отвори/Запиши“ на Windows за MaxaVault: последната папка и избраните файлове
    /// (Cleanup.DialogMemory). Вика се след всеки диалог за файл, при пускане и при изход.
    /// </summary>
    public static void ForgetDialog(params string[] chosenFiles)
    {
        try { Cleanup.DialogMemory.Forget(Path.GetFileName(Environment.ProcessPath ?? "MaxaVault.exe"), chosenFiles); }
        catch { }
    }

    /// <summary>Езикът, избран в инсталатора (файл language.txt до програмата), или null.</summary>
    private static string? InstallerLanguage()
    {
        try
        {
            string f = Path.Combine(AppContext.BaseDirectory, "language.txt");
            if (!File.Exists(f)) return null;
            string code = File.ReadAllText(f).Trim().ToLowerInvariant();
            return Loc.IsSupported(code) ? code : null;
        }
        catch { return null; }
    }

    public static bool IsAdmin =>
        new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);

    public static void TrySave()
    {
        try { Settings.Save(); }
        catch (Exception ex)
        {
            MessageBox.Show(Loc.Instance["Err_SettingsSave"] + "\n" + ex.Message, "MaxaVault",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
