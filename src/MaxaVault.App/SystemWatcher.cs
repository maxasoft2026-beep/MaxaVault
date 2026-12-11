using System.Windows;
using MaxaVault.Core.Driver;
using MaxaVault.Core.SystemSettings;
using Microsoft.Win32;

namespace MaxaVault.App;

/// <summary>
/// Следи Windows: при изключване/рестарт/излизане от профила – затваря ВИНАГИ всички контейнери;
/// при заспиване/хибернация – само ако е включено в настройките. Прилага и настройката за pagefile.
/// </summary>
public static class SystemWatcher
{
    private static bool _started;

    public static void Start(Application app)
    {
        if (_started) return;
        _started = true;
        app.SessionEnding += (_, _) => OnSessionEnding();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        app.Exit += (_, _) => SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }

    /// <summary>Изключване, рестарт или излизане от профила – без въпроси.</summary>
    public static void OnSessionEnding()
    {
        foreach (var m in VeraCryptDriver.GetMounted()) TraceGuard.Note(m.Letter);
        ContainerGuard.CloseAll(notifyExplorer: false);
        try { TraceGuard.CleanNow(); } catch { /* изключването не бива да се бави заради грешка */ }
        try { ThumbnailGuard.Update(0); } catch { }
    }

    private static void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) OnSuspend();
    }

    /// <summary>Заспиване или хибернация. Windows дава около 2 секунди – принудителното затваряне е бързо.</summary>
    public static void OnSuspend()
    {
        if (!App.Settings.CloseOnSleep) return;
        foreach (var m in VeraCryptDriver.GetMounted()) TraceGuard.Note(m.Letter);
        ContainerGuard.CloseAll(notifyExplorer: false);
        TraceGuard.AfterDismount();
    }

    /// <summary>Прилага „Изчиствай pagefile при изключване“. Връща текст на грешка или null.</summary>
    public static string? ApplyPagefileSetting()
    {
        try
        {
            var s = App.Settings;
            bool before = PagefileSetting.System.Apply(s.ClearPagefileOnShutdown, s.PagefileClearWasOnBefore);
            if (s.PagefileClearWasOnBefore != before)
            {
                s.PagefileClearWasOnBefore = before;
                App.TrySave();
            }
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return ex.Message;
        }
    }
}
