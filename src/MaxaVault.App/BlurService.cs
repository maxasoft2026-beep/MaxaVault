using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MaxaVault.Core.Driver;
using Drawing = System.Drawing;

namespace MaxaVault.App;

/// <summary>
/// Замъгляване (режим „Натрапник“): САМО прозорците с файлове от контейнера се покриват със
/// силно замъглена снимка на съдържанието им. Другите прозорци остават нормални.
/// Слоят следва прозореца (местене/размер), скрива се, ако прозорецът е минимизиран или затворен.
/// </summary>
public static class BlurService
{
    private static readonly List<(IntPtr Target, Window Overlay)> Overlays = [];
    private static readonly DispatcherTimer Follow = new() { Interval = TimeSpan.FromMilliseconds(250) };

    static BlurService() => Follow.Tick += (_, _) => FollowTargets();

    public static bool IsBlurred => Overlays.Count > 0;

    public static void Toggle()
    {
        if (IsBlurred) Unblur(); else Blur();
    }

    /// <summary>Замъглява веднага. Връща колко прозореца са покрити.</summary>
    public static int Blur()
    {
        Unblur();
        var targets = FindTargets();
        foreach (var h in targets)
        {
            if (!IsWindowVisible(h) || IsIconic(h) || !TryGetRect(h, out var r) || r.Width < 20 || r.Height < 20) continue;
            var img = CaptureBlurred(r);
            if (img == null) continue;
            var ov = CreateOverlay(img);
            Place(ov, r);
            ov.Show();
            Overlays.Add((h, ov));
        }
        if (Overlays.Count > 0) Follow.Start();
        return Overlays.Count;
    }

    public static void Unblur()
    {
        Follow.Stop();
        foreach (var (_, ov) in Overlays) ov.Close();
        Overlays.Clear();
    }

    /// <summary>Прозорците: от помощника (Office/Explorer/други); ако го няма – програмите с файлове от контейнера.</summary>
    private static List<IntPtr> FindTargets()
    {
        var res = new List<IntPtr>();
        var reply = OfficeHelperLauncher.IsRunning ? OfficeHelperLauncher.Send("windows", 3000) : null;
        if (reply != null && reply.StartsWith("ok"))
        {
            foreach (var s in reply[2..].Trim().Split('|', StringSplitOptions.RemoveEmptyEntries))
                if (long.TryParse(s, out var v)) res.Add(new IntPtr(v));
            return res;
        }
        var letters = VeraCryptDriver.GetMounted().Select(m => m.Letter).ToList();
        foreach (var u in FileUsers.Find(letters))
        {
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById(u.Pid);
                if (p.MainWindowHandle != IntPtr.Zero && !p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase))
                    res.Add(p.MainWindowHandle);
            }
            catch (ArgumentException) { }
        }
        return res;
    }

    // ---------------- Слой над прозореца ----------------

    private static Window CreateOverlay(BitmapSource img)
    {
        var grid = new Grid { ClipToBounds = true };
        grid.Children.Add(new Image
        {
            Source = img,
            Stretch = Stretch.Fill,
            Margin = new Thickness(-30), // ръбовете на замъгляването излизат извън рамката
            Effect = new BlurEffect { Radius = 30, KernelType = KernelType.Gaussian },
        });
        grid.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)) });
        var w = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            Content = grid,
            Background = Brushes.Gray,
        };
        RenderOptions.SetBitmapScalingMode(w, BitmapScalingMode.HighQuality);
        return w;
    }

    private static void FollowTargets()
    {
        foreach (var (h, ov) in Overlays.ToList())
        {
            if (!IsWindow(h)) { ov.Hide(); continue; }
            if (IsIconic(h) || !IsWindowVisible(h)) { ov.Hide(); continue; }
            if (TryGetRect(h, out var r)) { Place(ov, r); if (!ov.IsVisible) ov.Show(); }
        }
    }

    private static void Place(Window w, Drawing.Rectangle r)
    {
        var dpi = Application.Current.MainWindow != null ? VisualTreeHelper.GetDpi(Application.Current.MainWindow) : new DpiScale(1, 1);
        w.Left = r.Left / dpi.DpiScaleX;
        w.Top = r.Top / dpi.DpiScaleY;
        w.Width = r.Width / dpi.DpiScaleX;
        w.Height = r.Height / dpi.DpiScaleY;
    }

    /// <summary>Снимка на мястото на прозореца, намалена 16 пъти – текстът става нечетим още преди замъгляването.</summary>
    private static BitmapSource? CaptureBlurred(Drawing.Rectangle r)
    {
        try
        {
            using var full = new Drawing.Bitmap(r.Width, r.Height);
            using (var g = Drawing.Graphics.FromImage(full)) g.CopyFromScreen(r.Left, r.Top, 0, 0, r.Size);
            int sw = Math.Max(2, r.Width / 16), sh = Math.Max(2, r.Height / 16);
            using var small = new Drawing.Bitmap(sw, sh);
            using (var g = Drawing.Graphics.FromImage(small))
            {
                g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                g.DrawImage(full, 0, 0, sw, sh);
            }
            IntPtr hb = small.GetHbitmap();
            try
            {
                var src = Imaging.CreateBitmapSourceFromHBitmap(hb, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { DeleteObject(hb); }
        }
        catch (Exception) { return null; }
    }

    // ---------------- Windows ----------------

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }

    private static bool TryGetRect(IntPtr h, out Drawing.Rectangle r)
    {
        r = default;
        if (DwmGetWindowAttribute(h, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out RECT rc, Marshal.SizeOf<RECT>()) != 0 &&
            !GetWindowRect(h, out rc)) return false;
        r = new Drawing.Rectangle(rc.L, rc.T, rc.R - rc.L, rc.B - rc.T);
        return true;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
}
