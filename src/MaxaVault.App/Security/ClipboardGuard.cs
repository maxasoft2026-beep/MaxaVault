using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MaxaVault.App.Security;

/// <summary>
/// Б4в (29.11.2026): клипбордът. Полетата за парола (PasswordBox) не дават копиране и изрязване. Ако паролата
/// се постави от клипборда (напр. от мениджър на пароли), клипбордът се изчиства веднага след поставянето –
/// иначе паролата остава там за всяка програма. При паника и при изход клипбордът също се изчиства
/// (настройка „Изчиствай клипборда“) – там може да има копиран текст от файл в контейнера.
/// </summary>
public static class ClipboardGuard
{
    public static void Install()
    {
        EventManager.RegisterClassHandler(typeof(PasswordBox), DataObject.PastingEvent,
            new DataObjectPastingEventHandler((s, _) =>
                // след като поставянето приключи
                ((DispatcherObject)s).Dispatcher.BeginInvoke(Clear, DispatcherPriority.Background)));
    }

    /// <summary>Изчиства клипборда (от нишката на прозорците). Тихо – клипбордът може да е зает за миг.</summary>
    public static void Clear()
    {
        for (int i = 0; i < 3; i++)
        {
            try { Clipboard.Clear(); return; }
            catch { Thread.Sleep(50); }
        }
    }

    /// <summary>Изчиства клипборда от коя да е нишка (паника, изход).</summary>
    public static void ClearFromAnyThread()
    {
        try
        {
            var d = Application.Current?.Dispatcher;
            if (d == null) return;
            if (d.CheckAccess()) Clear(); else d.Invoke(Clear, TimeSpan.FromSeconds(1));
        }
        catch { }
    }
}
