using MaxaVault.App.Localization;

namespace MaxaVault.App.Security;

/// <summary>Антивирус, регистриран в Windows Security Center.</summary>
public sealed record AntivirusProduct(string Name, bool Enabled, bool UpToDate);

/// <summary>
/// Б4б (29.11.2026): кой антивирус е регистриран в Windows (не само Defender – и Kaspersky, ESET, Avast, COMODO…)
/// и дали е включен и обновен. Пита Security Center (WMI root\SecurityCenter2) през COM – без външни пакети и без
/// интернет. Програмата не е антивирус: при липса или стар антивирус само предупреждава.
/// </summary>
public static class Antivirus
{
    /// <summary>Списъкът; null = не може да се провери (напр. Windows Server без Security Center).</summary>
    public static List<AntivirusProduct>? Query()
    {
        try
        {
            var t = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (t == null) return null;
            object locator = Activator.CreateInstance(t)!;
            object svc = Call(locator, "ConnectServer", ".", @"root\SecurityCenter2");
            object items = Call(svc, "ExecQuery", "SELECT displayName, productState FROM AntiVirusProduct");
            var list = new List<AntivirusProduct>();
            foreach (object o in (System.Collections.IEnumerable)items)
            {
                string name = Convert.ToString(Get(o, "displayName")) ?? "?";
                int state = Convert.ToInt32(Get(o, "productState"));
                list.Add(new AntivirusProduct(name, IsEnabled(state), IsUpToDate(state)));
            }
            return list;
        }
        catch { return null; }
    }

    // IDispatch по име (без „dynamic“ – той не стига до свойствата на SWbemObject).
    private static object Call(object o, string method, params object[] args) =>
        o.GetType().InvokeMember(method, System.Reflection.BindingFlags.InvokeMethod, null, o, args)!;
    private static object? Get(object o, string prop) =>
        o.GetType().InvokeMember(prop, System.Reflection.BindingFlags.GetProperty, null, o, null);

    // productState (недокументиран, но общоприет): 0x1000 в средния байт = включен; 0x10 в младшия = остарели дефиниции.
    public static bool IsEnabled(int state) => ((state >> 8) & 0xF0) == 0x10;
    public static bool IsUpToDate(int state) => (state & 0xF0) == 0x00;

    /// <summary>Има ли поне един включен и обновен антивирус (null = не може да се провери → не се предупреждава).</summary>
    public static bool? IsProtected(List<AntivirusProduct>? list) =>
        list == null ? null : list.Any(p => p.Enabled && p.UpToDate);

    /// <summary>Текст за „Настройки“ → „Сигурност“.</summary>
    public static string Describe(List<AntivirusProduct>? list)
    {
        var L = Loc.Instance;
        if (list == null) return L["Av_Unknown"];
        if (list.Count == 0) return L["Av_None"];
        return L["Av_Label"] + " " + string.Join("; ", list.Select(p =>
            p.Name + " – " + (!p.Enabled ? L["Av_Off"] : !p.UpToDate ? L["Av_Old"] : L["Av_Ok"])));
    }
}
