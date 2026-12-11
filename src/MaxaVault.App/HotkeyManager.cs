using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace MaxaVault.App;

/// <summary>
/// Глобални горещи клавиши (работят и когато програмата е само икона): паника, а в стъпка 9 – замъгляване.
/// Ако комбинацията е заета от друга програма, Register връща false (за предупреждение).
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _actions = [];
    private int _nextId = 1;

    public HotkeyManager()
    {
        // Невидим прозорец само за съобщенията.
        _source = new HwndSource(new HwndSourceParameters("MaxaVaultHotkeys") { Width = 0, Height = 0, WindowStyle = 0 });
        _source.AddHook(Hook);
    }

    /// <summary>Регистрира „Ctrl+Alt+Shift+P“. Празен текст = без клавиш. Връща false, ако е заета или невалидна.</summary>
    public bool Register(string combo, Action action)
    {
        if (string.IsNullOrWhiteSpace(combo)) return true;
        if (!TryParse(combo, out uint mods, out uint vk)) return false;
        int id = _nextId++;
        if (!RegisterHotKey(_source.Handle, id, mods | MOD_NOREPEAT, vk)) return false;
        _actions[id] = action;
        return true;
    }

    public void UnregisterAll()
    {
        foreach (var id in _actions.Keys) UnregisterHotKey(_source.Handle, id);
        _actions.Clear();
    }

    public static bool TryParse(string combo, out uint mods, out uint vk)
    {
        mods = 0; vk = 0;
        foreach (var part in combo.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl": mods |= MOD_CONTROL; break;
                case "alt": mods |= MOD_ALT; break;
                case "shift": mods |= MOD_SHIFT; break;
                case "win": mods |= MOD_WIN; break;
                default:
                    if (!Enum.TryParse<Key>(part, true, out var key)) return false;
                    vk = (uint)KeyInterop.VirtualKeyFromKey(key);
                    break;
            }
        }
        return vk != 0 && (mods & (MOD_CONTROL | MOD_ALT | MOD_WIN)) != 0;
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var a)) { a(); handled = true; }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
