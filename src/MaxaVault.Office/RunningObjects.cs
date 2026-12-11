using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace MaxaVault.Office;

/// <summary>
/// Running Object Table на Windows: Excel и Word записват там всеки отворен файл (пълен път).
/// Така намираме точно файловете от контейнера – дори ако има няколко отворени Excel-а.
/// ВНИМАНИЕ: работи само от процес БЕЗ админ права (Office обикновено не е с админ права).
/// </summary>
public static class RunningObjects
{
    [DllImport("ole32.dll")] private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable rot);
    [DllImport("ole32.dll")] private static extern int CreateBindCtx(int reserved, out IBindCtx ctx);

    /// <summary>Всички записи: (пълен път, COM обект).</summary>
    public static List<(string Name, object Obj)> All()
    {
        var res = new List<(string, object)>();
        if (GetRunningObjectTable(0, out var rot) != 0 || CreateBindCtx(0, out var ctx) != 0) return res;
        rot.EnumRunning(out var en);
        var arr = new IMoniker[1];
        while (en.Next(1, arr, IntPtr.Zero) == 0)
        {
            try
            {
                arr[0].GetDisplayName(ctx, null, out var name);
                if (rot.GetObject(arr[0], out var obj) == 0 && obj != null) res.Add((name, obj));
            }
            catch (COMException) { }
        }
        return res;
    }
}
