using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DynamicIsland;

/// <summary>
/// Icono real de una app a partir de su identificador de Windows (AUMID):
/// primero lo pide al shell (shell:AppsFolder\id, sirve para apps de la Store y de escritorio);
/// si no, lo saca del .exe del proceso en marcha. Se usa desde el hilo de la interfaz (STA).
/// </summary>
static class AppIcons
{
    static readonly Dictionary<string, (ImageSource? icon, DateTime at)> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Get(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return null;
        if (Cache.TryGetValue(appId, out var c) && (c.icon != null || (DateTime.Now - c.at).TotalSeconds < 30))
            return c.icon;

        ImageSource? icon = null;
        try { icon = FromShell(@"shell:AppsFolder\" + appId) ?? FromProcess(appId); }
        catch (Exception ex) { Log.Write(ex); }
        Cache[appId] = (icon, DateTime.Now);
        return icon;
    }

    /// <summary>Icono (o miniatura) de un archivo o carpeta.</summary>
    public static ImageSource? ForFile(string path)
    {
        try { return FromShell(path); }
        catch { return null; }
    }

    // ---------- Desde el proceso ----------

    static ImageSource? FromProcess(string appId)
    {
        foreach (var name in Candidates(appId))
        {
            Process[] procs;
            try { procs = Process.GetProcessesByName(name); }
            catch { continue; }
            foreach (var p in procs)
            {
                using (p)
                {
                    var path = ProcessInfo.GetPath((uint)p.Id);
                    if (path == null) continue;
                    var icon = ProcessInfo.GetIcon(path);
                    if (icon != null) return icon;
                }
            }
        }
        return null;
    }

    /// <summary>"Spotify.exe", "{GUID}\...\brave.exe", "Pkg_hash!Spotify", "Brave" -> nombres de proceso probables.</summary>
    static IEnumerable<string> Candidates(string appId)
    {
        var list = new List<string>();
        void Add(string s)
        {
            s = s.Trim();
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
            if (s.Length > 0 && !list.Contains(s, StringComparer.OrdinalIgnoreCase)) list.Add(s);
        }

        int slash = appId.LastIndexOf('\\');
        Add(slash >= 0 ? appId[(slash + 1)..] : appId);
        int bang = appId.IndexOf('!');
        if (bang >= 0) Add(appId[(bang + 1)..]);
        var pkg = bang >= 0 ? appId[..bang] : appId;
        int us = pkg.IndexOf('_');
        if (us > 0) pkg = pkg[..us];
        int dot = pkg.LastIndexOf('.');
        if (dot >= 0 && dot < pkg.Length - 1) Add(pkg[(dot + 1)..]);
        return list;
    }

    // ---------- Desde el shell ----------

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DIBSECTION { public BITMAP dsBm; public BITMAPINFOHEADER dsBmih; public uint b0, b1, b2; public IntPtr dshSection; public uint dsOffset; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, ref DIBSECTION ds);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

    const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;

    static ImageSource? FromShell(string parsingName)
    {
        IShellItemImageFactory? factory = null;
        IntPtr hbm = IntPtr.Zero;
        try
        {
            SHCreateItemFromParsingName(parsingName, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out factory);
            if (factory.GetImage(new SIZE { cx = 64, cy = 64 }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out hbm) != 0 || hbm == IntPtr.Zero)
                return null;
            return ToBitmapSource(hbm);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hbm != IntPtr.Zero) DeleteObject(hbm);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>HBITMAP de 32 bits con transparencia -> BitmapSource (CreateBitmapSourceFromHBitmap pierde el alfa).</summary>
    static BitmapSource? ToBitmapSource(IntPtr hbm)
    {
        var ds = new DIBSECTION();
        if (GetObject(hbm, Marshal.SizeOf<DIBSECTION>(), ref ds) == 0) return null;
        int w = ds.dsBm.bmWidth, h = Math.Abs(ds.dsBm.bmHeight);

        if (ds.dsBm.bmBitsPixel != 32 || ds.dsBm.bmBits == IntPtr.Zero)
        {
            var fallback = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            fallback.Freeze();
            return fallback;
        }

        int stride = w * 4;
        var buf = new byte[stride * h];
        Marshal.Copy(ds.dsBm.bmBits, buf, 0, buf.Length);

        // DIB de abajo hacia arriba: dar la vuelta a las filas
        if (ds.dsBmih.biHeight > 0)
        {
            var row = new byte[stride];
            for (int y = 0; y < h / 2; y++)
            {
                Buffer.BlockCopy(buf, y * stride, row, 0, stride);
                Buffer.BlockCopy(buf, (h - 1 - y) * stride, buf, y * stride, stride);
                Buffer.BlockCopy(row, 0, buf, (h - 1 - y) * stride, stride);
            }
        }

        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, buf, stride);
        bmp.Freeze();
        return bmp;
    }
}
