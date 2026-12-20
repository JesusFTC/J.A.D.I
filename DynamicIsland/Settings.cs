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

    /// <summary>Mostrar en la isla las notificaciones de WhatsApp, Discord, etc.</summary>
    public static bool Notifications { get; set; } = true;

    /// <summary>Silenciar notificaciones mientras corre el timer.</summary>
    public static bool FocusMode { get; set; } = true;

    /// <summary>Guardar en memoria lo último que copias (Bandeja → Portapapeles).</summary>
    public static bool ClipHistory { get; set; } = true;

    /// <summary>Archivos guardados en la bandeja (rutas).</summary>
    public static List<string> Shelf { get; set; } = new();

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
            if (k.GetValue("Notifications") is int nt) Notifications = nt != 0;
            if (k.GetValue("FocusMode") is int fm) FocusMode = fm != 0;
            if (k.GetValue("ClipHistory") is int ch) ClipHistory = ch != 0;
            if (k.GetValue("Shelf") is string[] shelf) Shelf = shelf.Where(f => f.Length > 0).ToList();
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
            k.SetValue("Notifications", Notifications ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("FocusMode", FocusMode ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("ClipHistory", ClipHistory ? 1 : 0, RegistryValueKind.DWord);
            k.SetValue("Shelf", Shelf.ToArray(), RegistryValueKind.MultiString);
        }
        catch (Exception ex) { Log.Write(ex); }
    }
}
