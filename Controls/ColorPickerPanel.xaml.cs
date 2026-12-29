using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using UserControl = System.Windows.Controls.UserControl;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using System.Windows.Media;
using MysticLite.Models;

namespace MysticLite.Controls;

/// <summary>Hue bar + saturation/value square. Raises ColorChanged only for user drags, never for SetColor.</summary>
public partial class ColorPickerPanel : UserControl
{
    private const double SvWidth = 300, SvHeight = 170, HueWidth = 300;
    private double _h, _s = 1, _v = 1;
    private double _lastRenderedHue = double.NaN;
    private readonly SolidColorBrush _hueBrush = new(Colors.Red);
    private bool _draggingSv, _draggingHue;

    public event Action<byte, byte, byte>? ColorChanged;

    public ColorPickerPanel()
    {
        InitializeComponent();
        HueFill.Fill = _hueBrush;
        UpdateVisuals();
    }

    public void SetColor(byte r, byte g, byte b)
    {
        var (h, s, v) = ColorMath.RgbToHsv(r, g, b);
        if (s > 0 && v > 0) _h = h; // keep the previous hue for greys/black, otherwise the bar jumps to red
        _s = s;
        _v = v;
        UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        if (_h != _lastRenderedHue)
        {
            var (r, g, b) = ColorMath.HsvToRgb(_h, 1, 1);
            _hueBrush.Color = Color.FromRgb(r, g, b);
            _lastRenderedHue = _h;
        }
        Canvas.SetLeft(SvThumb, _s * SvWidth - SvThumb.Width / 2);
        Canvas.SetTop(SvThumb, (1 - _v) * SvHeight - SvThumb.Height / 2);
        Canvas.SetLeft(HueThumb, _h / 360.0 * HueWidth - HueThumb.Width / 2);
    }

    private void Raise()
    {
        var (r, g, b) = ColorMath.HsvToRgb(_h, _s, _v);
        ColorChanged?.Invoke(r, g, b);
    }

    private void UpdateSv(MouseEventArgs e)
    {
        Point p = e.GetPosition(SvArea);
        _s = Math.Clamp(p.X / SvWidth, 0, 1);
        _v = 1 - Math.Clamp(p.Y / SvHeight, 0, 1);
        UpdateVisuals();
        Raise();
    }

    private void UpdateHue(MouseEventArgs e)
    {
        Point p = e.GetPosition(HueArea);
        _h = Math.Clamp(p.X / HueWidth, 0, 1) * 360.0;
        if (_s == 0) _s = 0.01; // a pure grey has no hue to show
        if (_v == 0) _v = 0.01;
        UpdateVisuals();
        Raise();
    }

    private void OnSvDown(object sender, MouseButtonEventArgs e) { _draggingSv = true; SvArea.CaptureMouse(); UpdateSv(e); }
    private void OnSvMove(object sender, MouseEventArgs e) { if (_draggingSv) UpdateSv(e); }
    private void OnSvUp(object sender, MouseButtonEventArgs e) { _draggingSv = false; SvArea.ReleaseMouseCapture(); }

    private void OnHueDown(object sender, MouseButtonEventArgs e) { _draggingHue = true; HueArea.CaptureMouse(); UpdateHue(e); }
    private void OnHueMove(object sender, MouseEventArgs e) { if (_draggingHue) UpdateHue(e); }
    private void OnHueUp(object sender, MouseButtonEventArgs e) { _draggingHue = false; HueArea.ReleaseMouseCapture(); }
}
