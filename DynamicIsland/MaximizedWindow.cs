using System.Runtime.InteropServices;

namespace DynamicIsland;

/// <summary>¿La ventana que se ve justo debajo de la isla está maximizada? (su barra de pestañas quedaría tapada)</summary>
static class MaximizedWindow
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);

    public static bool IsUnder(IntPtr island)
    {
        if (!GetWindowRect(island, out var me)) return false;
        int x = (me.Left + me.Right) / 2, y = me.Top + 20;
        bool result = false;
        // De arriba abajo en orden Z: decide la primera ventana normal que ocupa el sitio de la píldora
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            const int TRANSPARENT = 0x20, TOOLWINDOW = 0x80;
            if ((GetWindowLong(h, -20) & (TRANSPARENT | TOOLWINDOW)) != 0) return true;
            if (!GetWindowRect(h, out var r) || x < r.Left || x >= r.Right || y < r.Top || y >= r.Bottom) return true;
            GetWindowThreadProcessId(h, out var pid);
            if (pid == Environment.ProcessId) return true;
            if (DwmGetWindowAttribute(h, 14 /* DWMWA_CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0) return true;
            result = IsZoomed(h);
            return false;
        }, IntPtr.Zero);
        return result;
    }
}
