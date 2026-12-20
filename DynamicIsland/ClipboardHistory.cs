using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace DynamicIsland;

/// <summary>Un elemento copiado: texto o imagen.</summary>
sealed record ClipItem(string? Text, BitmapSource? Image, DateTime At);

/// <summary>
/// Historial de lo último que copiaste (solo en memoria, nunca se guarda en disco).
/// Respeta a los gestores de contraseñas: lo que marcan como privado no se guarda.
/// </summary>
sealed class ClipboardHistory
{
    const int WM_CLIPBOARDUPDATE = 0x031D;
    const int MaxItems = 12, MaxImages = 4;

    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    public List<ClipItem> Items { get; } = new();
    public bool Enabled { get; set; } = true;
    public event Action? Changed;
    /// <summary>Imagen copiada por la herramienta de recortes (Win + Mayús + S, Impr Pant).</summary>
    public event Action<BitmapSource>? Screenshot;

    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    static bool FromSnippingTool()
    {
        try
        {
            var owner = GetClipboardOwner();
            if (owner == IntPtr.Zero) return false;
            GetWindowThreadProcessId(owner, out uint pid);
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            var n = p.ProcessName;
            return n.Contains("Snipping", StringComparison.OrdinalIgnoreCase)
                || n.Contains("ScreenClipping", StringComparison.OrdinalIgnoreCase)
                || n.Contains("ScreenSketch", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    IntPtr _hwnd;
    bool _ignoreNext;

    public void Attach(IntPtr hwnd)
    {
        _hwnd = hwnd;
        AddClipboardFormatListener(hwnd);
        HwndSource.FromHwnd(hwnd)?.AddHook(Hook);
    }

    public void Detach()
    {
        if (_hwnd != IntPtr.Zero) RemoveClipboardFormatListener(_hwnd);
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE) Capture();
        return IntPtr.Zero;
    }

    void Capture()
    {
        if (_ignoreNext) { _ignoreNext = false; return; }
        try
        {
            if (Screenshot != null && Clipboard.ContainsImage() && FromSnippingTool())
            {
                var shot = Clipboard.GetImage();
                if (shot != null)
                {
                    var frame = BitmapFrame.Create(shot);
                    frame.Freeze();
                    Screenshot(frame);
                }
            }
        }
        catch (Exception ex) { Log.Write("Captura: " + ex.Message); }
        if (!Enabled) return;
        try
        {
            var data = Clipboard.GetDataObject();
            if (data == null) return;
            // Contenido marcado como privado (gestores de contraseñas, etc.)
            if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") ||
                data.GetDataPresent("Clipboard Viewer Ignore")) return;
            if (data.GetDataPresent("CanIncludeInClipboardHistory") &&
                data.GetData("CanIncludeInClipboardHistory") is System.IO.MemoryStream ms && ms.Length >= 4 &&
                BitConverter.ToInt32(ms.ToArray(), 0) == 0) return;

            if (data.GetDataPresent(DataFormats.UnicodeText))
            {
                var text = data.GetData(DataFormats.UnicodeText) as string;
                if (string.IsNullOrWhiteSpace(text)) return;
                Items.RemoveAll(i => i.Text == text);
                Items.Insert(0, new ClipItem(text, null, DateTime.Now));
            }
            else if (Clipboard.ContainsImage())
            {
                var img = Clipboard.GetImage();
                if (img == null) return;
                var frozen = BitmapFrame.Create(img);
                frozen.Freeze();
                Items.Insert(0, new ClipItem(null, frozen, DateTime.Now));
                // Pocas imágenes en memoria
                var images = Items.Where(i => i.Image != null).Skip(MaxImages).ToList();
                foreach (var i in images) Items.Remove(i);
            }
            else return;

            if (Items.Count > MaxItems) Items.RemoveRange(MaxItems, Items.Count - MaxItems);
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Write("Portapapeles: " + ex.Message); }
    }

    /// <summary>Vuelve a poner un elemento en el portapapeles (sin duplicarlo en el historial).</summary>
    public void CopyBack(ClipItem item)
    {
        try
        {
            _ignoreNext = true;
            if (item.Text != null) Clipboard.SetText(item.Text);
            else if (item.Image != null) Clipboard.SetImage(item.Image);
            Items.Remove(item);
            Items.Insert(0, item);
            Changed?.Invoke();
        }
        catch (Exception ex) { _ignoreNext = false; Log.Write("Portapapeles: " + ex.Message); }
    }

    public void Clear()
    {
        Items.Clear();
        Changed?.Invoke();
    }
}
