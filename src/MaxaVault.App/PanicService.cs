using MaxaVault.Cleanup;
using MaxaVault.Core.Driver;

namespace MaxaVault.App;

/// <summary>
/// Пълната паника (по концепцията):
/// 1) запис и затваряне на файловете от контейнера в Excel/Word (до 5 сек; изключва се в настройките);
///    другите програми – опит с Ctrl+S; затваряне на прозорците на Explorer към контейнера;
/// 2) принудително затваряне на програмите, които още държат файлове от контейнера;
/// 3) принудително затваряне на всички контейнери;
/// 4) веднага: изтриване на временните/резервните копия на Office за тези файлове, почистване на
///    следите и изпразване на кошчето (по избор със сигурно изтриване).
/// </summary>
public static class PanicService
{
    private static int _running;

    public sealed record Result(int Saved, int ClosedDocs, int Killed, int StillMounted, int TempDeleted);

    /// <summary>Работа след паниката, която тече във фонов поток (кошчето) – при изход се изчаква.</summary>
    public static Task Pending { get; private set; } = Task.CompletedTask;

    public static Result? Run()
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return null; // двойно натискане
        try
        {
            var s = App.Settings;
            var mounted = VeraCryptDriver.GetMounted();
            if (mounted.Count == 0) return new Result(0, 0, 0, 0, 0);
            var letters = mounted.Select(m => m.Letter).ToHashSet();
            foreach (var l in letters) TraceGuard.Note(l);

            // Всяка част е защитена поотделно: каквото и да се обърка, контейнерите СЕ ЗАТВАРЯТ.

            // 1) Запис (в сесията на потребителя – през помощника).
            int saved = 0, closedDocs = 0, killed = 0, still;
            var names = new List<string>();
            try
            {
                if (OfficeHelperLauncher.IsRunning)
                {
                    var reply = OfficeHelperLauncher.Send($"panic {(s.SaveOnPanic ? 1 : 0)} {(s.SaveOnPanic ? 5000 : 0)}", timeoutMs: 8000);
                    if (reply != null && reply.StartsWith("ok "))
                    {
                        var parts = reply.Split('|');
                        var nums = parts[0].Split(' ');
                        if (nums.Length >= 3) { int.TryParse(nums[1], out saved); int.TryParse(nums[2], out closedDocs); }
                        names.AddRange(parts.Skip(1).Where(n => n.Length > 0));
                    }
                }
            }
            catch { }

            // 2) Програмите, които още държат файлове от контейнера – насила.
            try { killed = FileUsers.KillAll(FileUsers.Find(letters)); } catch { }

            // 3) Контейнерите – насила (и втори опит, ако нещо е останало).
            still = ContainerGuard.CloseAll();
            if (still > 0) { Thread.Sleep(300); still = ContainerGuard.CloseAll(); }

            // 4) Временни копия, следи, кошче – веднага, но без да бавят затварянето.
            int temp = 0;
            try { temp = OfficeTempCleaner.Clean(names, s.SecureWipeRecycleBin); } catch { }
            try { TraceGuard.AfterDismount(); } catch { }
            try { ThumbnailGuard.Update(still); ThumbnailGuard.AfterPanic(); } catch { }
            if (s.EmptyRecycleBinOnPanic)
                Pending = Task.Run(() => { try { RecycleBin.Empty(s.SecureWipeRecycleBin); } catch { } });
            // Б4в: клипбордът може да държи текст, копиран от файл в контейнера.
            if (s.ClearClipboard) Security.ClipboardGuard.ClearFromAnyThread();

            return new Result(saved, closedDocs, killed, still, temp);
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }
}
