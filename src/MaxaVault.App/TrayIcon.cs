using MaxaVault.App.Localization;
using WinForms = System.Windows.Forms;

namespace MaxaVault.App;

/// <summary>
/// Икона долу вдясно, докато прозорецът е скрит, а има отворени контейнери. Програмата трябва
/// да работи, за да ги затвори при изключване на Windows (и за паниката с горещ клавиш).
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;

    public TrayIcon(Action show, Action panic, Action exit)
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add(Loc.Instance["Tray_Show"], null, (_, _) => show());
        var p = menu.Items.Add(Loc.Instance["Btn_Panic"], null, (_, _) => panic());
        p.ForeColor = System.Drawing.Color.FromArgb(0xC6, 0x28, 0x28);
        p.Font = new System.Drawing.Font(p.Font, System.Drawing.FontStyle.Bold);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(Loc.Instance["Tray_Exit"], null, (_, _) => exit());

        _icon = new WinForms.NotifyIcon
        {
            // Логото на MaxaVault (като на MaxaBlock) – решение на Оги, 28.11.2026, 14:18 (заменя неутралната).
            Icon = LoadIcon(),
            Text = "MaxaVault",
            ContextMenuStrip = menu,
            Visible = false,
        };
        _icon.DoubleClick += (_, _) => show();
    }

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var s = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/maxavault.ico"))?.Stream;
            if (s != null) return new System.Drawing.Icon(s, WinForms.SystemInformation.SmallIconSize);
        }
        catch { }
        return System.Drawing.SystemIcons.Application;
    }

    public bool Visible
    {
        get => _icon.Visible;
        set => _icon.Visible = value;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
