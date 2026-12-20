using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DynamicIsland;

/// <summary>
/// Modo noche: una capa cálida semitransparente sobre todas las pantallas que deja pasar los clics.
/// (La luz nocturna de Windows no tiene API y en algunas versiones tampoco se puede cambiar la curva de color.)
/// </summary>
sealed class NightOverlay : Window
{
    public NightOverlay(int level)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        Focusable = false;
        Title = "J.A.D.I modo noche";
        SetLevel(level);
        Fit();
        SourceInitialized += (_, _) =>
        {
            const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplay;
        Closed += (_, _) => Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplay;
    }

    /// <summary>Intensidad en % (opacidad de la capa cálida).</summary>
    public void SetLevel(int percent) =>
        Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(percent, 1, 40) * 2.55), 0xFF, 0x8A, 0x1E));

    void OnDisplay(object? s, EventArgs e) => Dispatcher.InvokeAsync(Fit);

    void Fit()
    {
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
    }

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
}
