using System.Windows;
using System.Windows.Media.Animation;

namespace DynamicIsland;

/// <summary>
/// Con una ventana maximizada debajo, la isla se esconde sobre el borde y deja pasar los clics
/// (si no, taparía las pestañas del navegador). Vuelve al dejar el ratón en el borde superior.
/// </summary>
public partial class MainWindow
{
    bool _tucked;       // hay una ventana maximizada debajo
    bool _away;         // la píldora está fuera de la pantalla ahora mismo
    bool _clickThrough;
    bool _edgeOpen;     // abierta desde el borde: el cierre se decide por la posición del ratón
    bool _edgeBlocked, _edgeButton;
    int _tuckCounter, _tuckVotes;
    DateTime _edgeSince, _edgeInside;

    void CheckTuck(DateTime now)
    {
        if (_hwnd == IntPtr.Zero) return;
        if (++_tuckCounter % 4 == 0)
        {
            bool want = Settings.HideMaximized && !_fsHidden && MaximizedWindow.IsUnder(_hwnd);
            // Dos lecturas seguidas, para no parpadear al cambiar de ventana
            _tuckVotes = want == _tucked ? 0 : _tuckVotes + 1;
            if (_tuckVotes >= 2)
            {
                _tuckVotes = 0;
                _tucked = want;
                if (want) _peekUntil = default;
                UpdateTargets();
            }
        }
        if (_edgeOpen) CheckEdgeClose(now);
        else if (_tucked && !_hover && !_fsHidden) CheckEdgeOpen(now);
        else _edgeSince = default;
    }

    void CheckEdgeOpen(DateTime now)
    {
        if (!MaximizedWindow.GetCursorPos(out var p) || !MaximizedWindow.GetWindowRect(_hwnd, out var me)) return;
        double scale = (me.Right - me.Left) / WinW;
        int key = MaximizedWindow.GetAsyncKeyState(1);
        bool button = (key & 0x8000) != 0;
        // El bit 0 avisa de clics cortos ocurridos entre dos lecturas
        bool clicked = (key & 1) != 0 || (button && !_edgeButton);
        bool atEdge = p.Y >= me.Top && p.Y <= me.Top + 1 && Math.Abs(p.X - (me.Left + me.Right) / 2.0) <= 90 * scale;
        if (!atEdge)
        {
            _edgeSince = default;
            _edgeBlocked = false;
        }
        else
        {
            if (_edgeSince == default) _edgeSince = now;
            // Un clic en el borde es para la pestaña de debajo, no para la isla
            if (clicked) _edgeBlocked = true;
            if (!_edgeBlocked && (now - _edgeSince).TotalMilliseconds >= 300)
            {
                _edgeSince = default;
                _edgeOpen = _hover = _hoverWanted = true;
                _edgeInside = now;
                UpdateTargets();
            }
        }
        _edgeButton = button;
    }

    void CheckEdgeClose(DateTime now)
    {
        if (!_hover) { _edgeOpen = false; return; }
        if (!MaximizedWindow.GetCursorPos(out var p) || !MaximizedWindow.GetWindowRect(_hwnd, out var me)) return;
        double scale = (me.Right - me.Left) / WinW;
        double x = (p.X - (me.Left + me.Right) / 2.0) / scale, y = (p.Y - me.Top) / scale;
        bool inside = Math.Abs(x) <= Math.Max(_w.Target, 180) / 2 + 6 && y >= -1 && y <= _y.Target + _h.Target + 6;
        if (inside || Island.IsMouseCaptureWithin || _draggingOut || Island.ContextMenu?.IsOpen == true) { _edgeInside = now; return; }
        if ((now - _edgeInside).TotalMilliseconds < 420) return;
        _edgeOpen = false;
        CloseHover();
    }

    void CloseHover()
    {
        _hoverTimer.Stop();
        _hover = _hoverWanted = false;
        SaveNote();
        if (_kbOn) AllowKeyboard(false);
        UpdateTargets();
    }

    /// <summary>Se llama desde UpdateTargets, con la posición normal ya puesta.</summary>
    void ApplyTuck(bool expanded, bool notif, bool hud)
    {
        bool away = _tucked && !expanded && !notif && !hud;
        if (away) _y.Target = -_h.Target - 30; // también fuera el resplandor
        if (away != _away)
        {
            _away = away;
            if (away) { _hoverTimer.Stop(); _hoverWanted = false; }
            TuckHandle.BeginAnimation(OpacityProperty, new DoubleAnimation(away ? 1 : 0, TimeSpan.FromMilliseconds(220)));
        }
        SetClickThrough(_tucked && !expanded && !notif);
    }

    void SetClickThrough(bool on)
    {
        if (on == _clickThrough || _hwnd == IntPtr.Zero) return;
        _clickThrough = on;
        const int GWL_EXSTYLE = -20, WS_EX_TRANSPARENT = 0x20;
        int ex = GetWindowLong(_hwnd, GWL_EXSTYLE);
        SetWindowLong(_hwnd, GWL_EXSTYLE, on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT);
    }

    void MaximizedToggle_Click(object sender, RoutedEventArgs e)
    {
        Settings.HideMaximized = MaximizedToggle.IsChecked == true;
        Settings.Save();
    }
}
