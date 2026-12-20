using System.IO;
using System.Text;
using Microsoft.Win32;

namespace DynamicIsland;

/// <summary>
/// Ecualizador de bajos, medios y agudos sobre Equalizer APO.
/// J.A.D.I solo escribe en su propio archivo (jadi.txt) y añade una línea "Include: jadi.txt"
/// al final de config.txt. El resto de la configuración del usuario no se toca.
/// </summary>
static class EqualizerApo
{
    const string OwnFile = "jadi.txt";
    const string IncludeLine = "Include: " + OwnFile;
    const string Marker = "# J.A.D.I: ecualizador de la isla (se quita al apagarlo)";
    /// <summary>
    /// Un Include solo se lee si el último "Device:" coincide con el dispositivo: sin esta línea,
    /// un "Device:" tuyo de más arriba (p. ej. solo el micrófono) dejaría fuera el de J.A.D.I.
    /// </summary>
    const string ScopeLine = "Device: all";
    static readonly string Block = Marker + "\n" + ScopeLine + "\n" + IncludeLine;

    static bool HasBlock(string text) => text.Replace("\r", "").Contains(Block, StringComparison.OrdinalIgnoreCase);

    /// <summary>Quita nuestras líneas (también las de versiones anteriores, sin "Device: all").</summary>
    static List<string> WithoutOurLines(string text)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            var t = lines[i].Trim();
            if (t == Marker)
            {
                if (i + 1 < lines.Count && lines[i + 1].Trim().Equals(ScopeLine, StringComparison.OrdinalIgnoreCase)) lines.RemoveAt(i + 1);
                lines.RemoveAt(i);
            }
            else if (t.Equals(IncludeLine, StringComparison.OrdinalIgnoreCase)) lines.RemoveAt(i);
        }
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    public static string? ConfigDir
    {
        get
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EqualizerAPO");
                var dir = k?.GetValue("ConfigPath") as string;
                return dir != null && File.Exists(Path.Combine(dir, "config.txt")) ? dir : null;
            }
            catch { return null; }
        }
    }

    public static bool Installed => ConfigDir != null;

    public static string? Configurator
    {
        get
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EqualizerAPO");
                var exe = k?.GetValue("InstallPath") is string p ? Path.Combine(p, "Configurator.exe") : null;
                return exe != null && File.Exists(exe) ? exe : null;
            }
            catch { return null; }
        }
    }

    static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Aplica (o quita) el ecualizador en la salida dada. Lanza excepción si no se puede escribir.</summary>
    public static async Task ApplyAsync(bool on, int bass, int mid, int treble, string? deviceGuid)
    {
        var dir = ConfigDir ?? throw new InvalidOperationException("Equalizer APO no está instalado");
        await Gate.WaitAsync();
        try
        {
            await Task.Run(() =>
            {
                var own = Path.Combine(dir, OwnFile);
                if (on)
                {
                    int boost = Math.Max(0, Math.Max(bass, Math.Max(mid, treble)));
                    var sb = new StringBuilder();
                    sb.AppendLine("# Archivo de J.A.D.I: se reescribe al mover las barras del ecualizador.");
                    // Solo la salida elegida (no el micrófono ni otros dispositivos)
                    if (deviceGuid != null) sb.AppendLine($"Device: {deviceGuid}");
                    if (boost > 0) sb.AppendLine($"Preamp: -{boost} dB"); // evitar saturación al subir
                    sb.AppendLine($"Filter: ON LSC Fc 105 Hz Gain {bass} dB");
                    sb.AppendLine($"Filter: ON PK Fc 1000 Hz Gain {mid} dB Q 0.7");
                    sb.AppendLine($"Filter: ON HSC Fc 8000 Hz Gain {treble} dB");
                    sb.AppendLine("Device: all");
                    File.WriteAllText(own, sb.ToString(), new UTF8Encoding(false));
                    if (!EnsureInclude(dir, true)) Touch(dir);
                }
                else
                {
                    EnsureInclude(dir, false);
                    if (File.Exists(own)) File.WriteAllText(own, "# Ecualizador de J.A.D.I apagado.\r\n", new UTF8Encoding(false));
                }
            });
        }
        finally { Gate.Release(); }
    }

    /// <summary>
    /// Añade la línea Include al final de config.txt (guardando antes una copia exacta), o la quita
    /// devolviendo el archivo byte a byte a como estaba si nadie lo cambió entretanto.
    /// </summary>
    /// <summary>
    /// Equalizer APO solo recarga cuando cambia config.txt (no los archivos incluidos):
    /// se vuelve a escribir con el mismo contenido para que tome los cambios de jadi.txt.
    /// </summary>
    static void Touch(string dir)
    {
        var config = Path.Combine(dir, "config.txt");
        var bytes = File.ReadAllBytes(config);
        File.WriteAllBytes(config, bytes);
    }

    /// <returns>true si modificó config.txt.</returns>
    static bool EnsureInclude(string dir, bool present)
    {
        var config = Path.Combine(dir, "config.txt");
        var backup = Path.Combine(dir, "config.txt.jadi-backup");
        var bytes = File.ReadAllBytes(config);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        bool any = text.Split('\n').Any(l => l.Trim().Equals(IncludeLine, StringComparison.OrdinalIgnoreCase));
        if (present ? HasBlock(text) : !any) return false;

        var enc = new UTF8Encoding(bom);
        if (present)
        {
            if (any)
            {
                // Formato antiguo (sin "Device: all"): se quita y se vuelve a añadir bien
                var rest = WithoutOurLines(text);
                text = rest.Count == 0 ? "" : string.Join(nl, rest) + nl;
            }
            else File.Copy(config, backup, true);
            var sep = text.Length == 0 || text.EndsWith("\n") ? "" : nl;
            File.WriteAllText(config, text + sep + Marker + nl + ScopeLine + nl + IncludeLine + nl, enc);
            return true;
        }

        // Quitar: si lo único añadido desde la copia es nuestra línea, volver a la copia exacta
        if (File.Exists(backup))
        {
            var original = File.ReadAllBytes(backup);
            if (bytes.Length > original.Length && bytes.AsSpan(0, original.Length).SequenceEqual(original))
            {
                var added = Encoding.UTF8.GetString(bytes, original.Length, bytes.Length - original.Length);
                var a = added.Replace("\r", "").Trim();
                if (a == Block || a == Marker + "\n" + IncludeLine)
                {
                    File.WriteAllBytes(config, original);
                    return true;
                }
            }
        }
        // Si cambiaste config.txt mientras tanto, solo se quitan nuestras dos líneas
        var lines = WithoutOurLines(text);
        File.WriteAllText(config, string.Join(nl, lines) + nl, enc);
        return true;
    }

    /// <summary>
    /// ¿Hay ajustes del usuario en config.txt que se aplican a todas las salidas
    /// (escritos antes de cualquier línea "Device:")? Entonces también suenan en los auriculares.
    /// </summary>
    public static bool HasGlobalSettings()
    {
        try
        {
            var dir = ConfigDir;
            if (dir == null) return false;
            foreach (var raw in File.ReadLines(Path.Combine(dir, "config.txt")))
            {
                var l = raw.Trim();
                if (l.Length == 0 || l.StartsWith('#') || l == Marker) continue;
                if (l.StartsWith("Device:", StringComparison.OrdinalIgnoreCase)) return false;
                if (l.Equals(IncludeLine, StringComparison.OrdinalIgnoreCase)) continue;
                return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>¿Sigue la línea Include en config.txt? (el Editor de Equalizer APO la borra al guardar)</summary>
    public static bool IncludePresent()
    {
        try
        {
            var dir = ConfigDir;
            return dir != null && HasBlock(File.ReadAllText(Path.Combine(dir, "config.txt")));
        }
        catch { return true; }
    }

    static readonly Dictionary<string, bool> ActiveCache = new();

    /// <summary>¿Está Equalizer APO activado en esta salida? (se elige en su configurador)</summary>
    public static bool ActiveOn(string? deviceGuid)
    {
        if (deviceGuid == null) return false;
        lock (ActiveCache)
            if (ActiveCache.TryGetValue(deviceGuid, out var cached)) return cached;
        bool found = false;
        try
        {
            using var fx = Registry.LocalMachine.OpenSubKey(
                $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{deviceGuid}\FxProperties");
            if (fx != null)
            {
                var text = string.Join(" ", fx.GetValueNames().Select(n => fx.GetValue(n) switch
                {
                    string str => str,
                    string[] arr => string.Join(" ", arr),
                    _ => "",
                }));
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"\{[0-9a-fA-F-]{36}\}"))
                {
                    using var srv = Registry.ClassesRoot.OpenSubKey($@"CLSID\{m.Value}\InprocServer32");
                    if (srv?.GetValue(null) is string dll && dll.Contains("EqualizerAPO", StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                }
            }
        }
        catch { }
        lock (ActiveCache) ActiveCache[deviceGuid] = found;
        return found;
    }

    public static void ForgetActive() { lock (ActiveCache) ActiveCache.Clear(); }

    /// <summary>"{0.0.0.00000000}.{guid}" → "{guid}".</summary>
    public static string? GuidOf(string? mmDeviceId)
    {
        if (string.IsNullOrEmpty(mmDeviceId)) return null;
        int i = mmDeviceId.LastIndexOf('{');
        return i >= 0 ? mmDeviceId[i..] : null;
    }
}
