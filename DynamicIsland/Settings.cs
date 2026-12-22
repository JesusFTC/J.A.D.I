using Microsoft.Win32;

namespace DynamicIsland;

/// <summary>Preferencias guardadas en HKCU\Software\DynamicIsland.</summary>
static class Settings
{
    const string Key = @"Software\DynamicIsland";

    public const string Aurora = "Aurora";
    public const string Notch = "Notch";
    public const string Minimal = "Minimal";

    /// <summary>"Aurora" (isla flotante con brillo de color) o "Notch" (pegada al borde superior).</summary>
    public static string Style { get; set; } = Aurora;

    /// <summary>Intensidad del brillo de color, 0..100.</summary>
    public static int Glow { get; set; } = 25;

    /// <summary>Ocultar la isla cuando hay un juego/app a pantalla completa.</summary>
    public static bool HideFullscreen { get; set; } = true;

    /// <summary>Esconder la píldora con una ventana maximizada debajo (no tapa las pestañas).</summary>
    public static bool HideMaximized { get; set; } = true;

    /// <summary>Mostrar en la isla las notificaciones de WhatsApp, Discord, etc.</summary>
    public static bool Notifications { get; set; } = true;

    /// <summary>Silenciar notificaciones mientras corre el timer.</summary>
    public static bool FocusMode { get; set; } = true;

    /// <summary>Guardar en memoria lo último que copias (Bandeja → Portapapeles).</summary>
    public static bool ClipHistory { get; set; } = true;

    /// <summary>Archivos guardados en la bandeja (rutas).</summary>
    public static List<string> Shelf { get; set; } = new();

    /// <summary>Apps y accesos directos del lanzador (Bandeja → Apps).</summary>
    public static List<string> Launcher { get; set; } = new();

    /// <summary>Color de acento: "" = automático (sale de la portada), o "#RRGGBB".</summary>
    public static string Accent { get; set; } = "";

    /// <summary>Ciudad del clima ("" = sin clima) y sus coordenadas.</summary>
    public static string WeatherCity { get; set; } = "";
    public static double WeatherLat { get; set; }
    public static double WeatherLon { get; set; }

    /// <summary>Mostrar en la isla las capturas de pantalla (Win + Mayús + S).</summary>
    public static bool ScreenshotNotice { get; set; } = true;

    /// <summary>Ecualizador (Equalizer APO): encendido y ganancias en dB.</summary>
    public static bool EqOn { get; set; }
    public static int EqBass { get; set; }
    public static int EqMid { get; set; }
    public static int EqTreble { get; set; }

    public static bool NightMode { get; set; }
    public static int NightLevel { get; set; } = 5;

    /// <summary>Recordatorios pendientes: "ticks|texto".</summary>
    public static List<string> Reminders { get; set; } = new();

    public static void Load()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            if (k == null) return;
            var style = k.GetValue("Style") as string;
            if (style == Aurora || style == Notch || style == Minimal) Style = style;
            if (k.GetValue("Glow") is int g) Glow = Math.Clamp(g, 0, 100);
            if (k.GetValue("HideFullscreen") is int hf) HideFullscreen = hf != 0;
            if (k.GetValue("HideMaximized") is int hm) HideMaximized = hm != 0;
            if (k.GetValue("Notifications") is int nt) Notifications = nt != 0;
            if (k.GetValue("FocusMode") is int fm) FocusMode = fm != 0;
            if (k.GetValue("ClipHistory") is int ch) ClipHistory = ch != 0;
            if (k.GetValue("Shelf") is string[] shelf) Shelf = shelf.Where(f => f.Length > 0).ToList();
            if (k.GetValue("Launcher") is string[] apps) Launcher = apps.Where(f => f.Length > 0).ToList();
            if (k.GetValue("Accent") is string acc) Accent = acc;
            if (k.GetValue("WeatherCity") is string wc) WeatherCity = wc;
            if (k.GetValue("WeatherLat") is string wla && double.TryParse(wla, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var la)) WeatherLat = la;
            if (k.GetValue("WeatherLon") is string wlo && double.TryParse(wlo, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lo)) WeatherLon = lo;
            if (k.GetValue("ScreenshotNotice") is int sn) ScreenshotNotice = sn != 0;
            if (k.GetValue("EqOn") is int eo) EqOn = eo != 0;
            if (k.GetValue("EqBass") is int eb) EqBass = Math.Clamp(eb, -12, 12);
            if (k.GetValue("EqMid") is int em) EqMid = Math.Clamp(em, -12, 12);
            if (k.GetValue("NightMode") is int nm) NightMode = nm != 0;
            if (k.GetValue("NightLevel") is int nl) NightLevel = Math.Clamp(nl, 1, 40);
            if (k.GetValue("Reminders") is string[] rem) Reminders = rem.Where(f => f.Length > 0).ToList();
            if (k.GetValue("EqTreble") is int et) EqTreble = Math.Clamp(et, -12, 12);
        }
        catch (Exception ex) { Log.Write(ex); }
    }

    public static void Save()
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            k.SetValue("Style", Style);
            k.SetValue("Glow", Glow, RegistryValueKind.DWord);
            k.SetValue("HideFullscreen", HideFullscreen ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("HideMaximized", HideMaximized ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("Notifications", Notifications ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("FocusMode", FocusMode ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("ClipHistory", ClipHistory ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("Shelf", Shelf.ToArray(), RegistryValueKind.MultiString);
            k.SetValue("Launcher", Launcher.ToArray(), RegistryValueKind.MultiString);
            k.SetValue("Accent", Accent);
            k.SetValue("WeatherCity", WeatherCity);
            k.SetValue("WeatherLat", WeatherLat.ToString(System.Globalization.CultureInfo.InvariantCulture));
            k.SetValue("WeatherLon", WeatherLon.ToString(System.Globalization.CultureInfo.InvariantCulture));
            k.SetValue("ScreenshotNotice", ScreenshotNotice ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("EqOn", EqOn ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("EqBass", EqBass, RegistryValueKind.DWord);
            k.SetValue("EqMid", EqMid, RegistryValueKind.DWord);
            k.SetValue("EqTreble", EqTreble, RegistryValueKind.DWord);
            k.SetValue("NightMode", NightMode ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("NightLevel", NightLevel, RegistryValueKind.DWord);
            k.SetValue("Reminders", Reminders.ToArray(), RegistryValueKind.MultiString);
        }
        catch (Exception ex) { Log.Write(ex); }
    }
}
