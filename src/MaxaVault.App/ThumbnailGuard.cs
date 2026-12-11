using MaxaVault.Cleanup;

namespace MaxaVault.App;

/// <summary>
/// Миниатюри (решение на Оги, 28.11.2026, 14:00):
/// – докато има отворен контейнер: Windows НЕ записва миниатюри в кеша (политиката се включва);
/// – след затваряне на последния контейнер: политиката се връща точно както е била преди
///   и се изтрива целият кеш на миниатюрите и иконите (резерва);
/// – при паника: кешът се трие веднага.
/// Състоянието „преди“ се пази в настройките – ако програмата е спряла насила, при следващото
/// пускане (без отворени контейнери) всичко се връща.
/// </summary>
public static class ThumbnailGuard
{
    private static readonly ThumbnailPolicy Policy = new();

    /// <summary>Вика се при всяко обновяване на списъка с броя на отворените контейнери.</summary>
    public static void Update(int mountedCount)
    {
        if (!App.IsAdmin) return; // ключът на политиките е защитен
        var s = App.Settings;
        try
        {
            bool wantOn = mountedCount > 0 && s.CleanTraces;
            if (wantOn && s.ThumbPolicyBefore == null)
            {
                s.ThumbPolicyBefore = Policy.TurnOn();
                App.TrySave();
            }
            else if (!wantOn && s.ThumbPolicyBefore != null)
            {
                Policy.Restore(s.ThumbPolicyBefore);
                s.ThumbPolicyBefore = null;
                App.TrySave();
                if (mountedCount == 0 && s.CleanTraces) CleanCacheInBackground();
            }
        }
        catch (Exception) { /* без логове; следващото обновяване опитва пак */ }
    }

    /// <summary>След паника – кешът веднага (политиката се връща от Update, когато няма контейнери).</summary>
    public static void AfterPanic()
    {
        if (App.IsAdmin && App.Settings.CleanTraces) CleanCacheInBackground();
    }

    private static void CleanCacheInBackground() =>
        Task.Run(() => { try { ThumbnailCacheCleaner.Clean(); } catch { } });
}
