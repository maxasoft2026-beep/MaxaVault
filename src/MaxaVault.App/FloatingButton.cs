using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace MaxaVault.App;

/// <summary>
/// Плаващият бутон: малък, полупрозрачен, винаги над всички прозорци, мести се с мишката,
/// вижда се само докато има отворен контейнер.
/// Едно щракване: замъглява веднага (ако е замъглено – след 0,4 сек отмъглява).
/// Две щраквания до 0,4 сек: ПАНИКА (без отмъгляване).
/// Позицията се помни само докато програмата работи.
/// </summary>
public sealed class FloatingButton : Window
{
    public static readonly TimeSpan DoubleClickWindow = TimeSpan.FromMilliseconds(400);

    private readonly Action _panic;
    private readonly DispatcherTimer _clickTimer = new() { Interval = DoubleClickWindow };
    private bool _unblurOnTimeout;
    private long _lastClickMs = long.MinValue / 2;
    private Point _downAt;
    private bool _pressed, _dragged;

    public FloatingButton(Action panic)
    {
        _panic = panic;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = Height = 46;
        Opacity = 0.55;
        Cursor = Cursors.Hand;

        // Логото на MaxaVault (като на MaxaBlock).
        var logo = new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/logo.png")),
            Stretch = Stretch.Uniform,
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        Content = logo;

        var wa = SystemParameters.WorkArea;
        Left = wa.Right - Width - 24;
        Top = wa.Bottom - Height - 90;

        MouseEnter += (_, _) => Opacity = 0.9;
        MouseLeave += (_, _) => Opacity = 0.55;
        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        _clickTimer.Tick += (_, _) =>
        {
            _clickTimer.Stop();
            if (_unblurOnTimeout) BlurService.Unblur(); // единично щракване при замъглено → отмъгляване
        };
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        _downAt = e.GetPosition(this);
        _pressed = true;
        _dragged = false;
        CaptureMouse();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_pressed || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _downAt.X) > 4 || Math.Abs(p.Y - _downAt.Y) > 4)
        {
            _dragged = true;
            _pressed = false;
            ReleaseMouseCapture();
            DragMove();
        }
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        if (!_pressed || _dragged) { _pressed = false; return; }
        _pressed = false;
        Click();
    }

    /// <summary>Логиката на щракванията (публична за тестовете).</summary>
    public void Click()
    {
        // Двойното щракване се познава по ТОЧНОТО време между щракванията (таймерът може да закъснее,
        // докато се рисува замъгляването – тогава две отделни щраквания биха се сбъркали с двойно).
        long now = Environment.TickCount64;
        bool isDouble = now - _lastClickMs <= (long)DoubleClickWindow.TotalMilliseconds;
        _lastClickMs = now;
        if (isDouble)
        {
            // Второ щракване до 0,4 сек → паника, без отмъгляване.
            _clickTimer.Stop();
            _lastClickMs = long.MinValue / 2;
            _panic();
            BlurService.Unblur(); // прозорците вече са затворени
            return;
        }
        _clickTimer.Stop();
        if (BlurService.IsBlurred)
        {
            _unblurOnTimeout = true;   // чакаме 0,4 сек: второ щракване = паника, иначе отмъгляване
        }
        else
        {
            _unblurOnTimeout = false;
            BlurService.Blur();        // веднага
        }
        _clickTimer.Start();
    }
}
