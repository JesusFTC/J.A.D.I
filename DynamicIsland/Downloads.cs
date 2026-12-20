using System.IO;
using System.Runtime.InteropServices;

namespace DynamicIsland;

/// <summary>
/// Descargas del navegador: Chrome, Edge, Brave y Opera escriben "archivo.crdownload" y Firefox
/// "archivo.part" en la carpeta Descargas mientras bajan. El tamaño final no se conoce,
/// así que solo se sabe que hay algo descargándose, cuánto lleva y cuándo termina.
/// </summary>
sealed class Downloads : IDisposable
{
    static readonly string[] TempExt = { ".crdownload", ".part", ".partial", ".opdownload" };

    sealed class Item { public long Size; public DateTime GrewAt; }

    readonly Dictionary<string, Item> _items = new(StringComparer.OrdinalIgnoreCase);
    readonly object _lock = new();
    FileSystemWatcher? _fsw;

    public string? Folder { get; }

    /// <summary>Archivo final (sin la extensión temporal) al terminar una descarga.</summary>
    public event Action<string>? Completed;

    public Downloads()
    {
        try
        {
            Folder = KnownDownloads();
            if (Folder == null || !Directory.Exists(Folder)) { Folder = null; return; }
            foreach (var f in Directory.EnumerateFiles(Folder))
                if (IsTemp(f)) _items[f] = new Item { Size = SizeOf(f), GrewAt = DateTime.MinValue };
            _fsw = new FileSystemWatcher(Folder) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName };
            _fsw.Created += (_, e) => Add(e.FullPath);
            _fsw.Renamed += (_, e) => { Remove(e.OldFullPath); Add(e.FullPath); };
            _fsw.Deleted += (_, e) => Remove(e.FullPath);
            _fsw.EnableRaisingEvents = true;
        }
        catch (Exception ex) { Log.Write("Descargas: " + ex.Message); Folder = null; }
    }

    static bool IsTemp(string path) => TempExt.Any(x => path.EndsWith(x, StringComparison.OrdinalIgnoreCase));

    static long SizeOf(string path) { try { return new FileInfo(path).Length; } catch { return -1; } }

    void Add(string path)
    {
        if (!IsTemp(path)) return;
        lock (_lock) _items[path] = new Item { Size = SizeOf(path), GrewAt = DateTime.Now };
    }

    void Remove(string path)
    {
        if (!IsTemp(path)) return;
        bool had;
        lock (_lock) had = _items.Remove(path);
        if (!had) return;
        // Terminó si aparece el archivo con su nombre final (si se canceló, no queda nada)
        var final = path[..path.LastIndexOf('.')];
        _ = Task.Run(async () =>
        {
            await Task.Delay(700);
            try
            {
                var fi = new FileInfo(final);
                if (fi.Exists && fi.Length > 0 && (DateTime.Now - fi.LastWriteTime).TotalMinutes < 5) Completed?.Invoke(final);
            }
            catch { }
        });
    }

    /// <summary>Descarga activa (creció en los últimos segundos): nombre visible y bytes que lleva.</summary>
    public (string Name, long Bytes, int Count)? Poll()
    {
        if (Folder == null) return null;
        var now = DateTime.Now;
        string? best = null; long bytes = 0; int count = 0; DateTime bestAt = default;
        lock (_lock)
        {
            foreach (var (path, it) in _items)
            {
                var size = SizeOf(path);
                if (size > it.Size) { it.Size = size; it.GrewAt = now; }
                if ((now - it.GrewAt).TotalSeconds > 12) continue;
                count++;
                if (best == null || it.GrewAt > bestAt) { best = path; bestAt = it.GrewAt; bytes = it.Size; }
            }
        }
        if (best == null) return null;
        var name = Path.GetFileName(best);
        name = name[..name.LastIndexOf('.')];
        return (name, bytes, count);
    }

    public void Dispose() => _fsw?.Dispose();

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    static string? KnownDownloads()
    {
        if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p) != 0) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    public static string FormatSize(long b) =>
        b >= 1_000_000_000 ? $"{b / 1e9:0.0} GB" : b >= 1_000_000 ? $"{b / 1e6:0} MB" : $"{Math.Max(0, b) / 1e3:0} KB";
}
