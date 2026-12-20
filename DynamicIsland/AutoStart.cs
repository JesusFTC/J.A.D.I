using Microsoft.Win32;

namespace DynamicIsland;

/// <summary>Arranque con Windows mediante HKCU\...\Run (no requiere administrador).</summary>
static class AutoStart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string SettingsKey = @"Software\DynamicIsland";
    const string Name = "DynamicIsland";

    public const string Arg = "--autostart";
    static string Command => $"\"{Environment.ProcessPath}\" {Arg}";

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) != null;
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(Name, Command);
        else key.DeleteValue(Name, false);
    }

    /// <summary>
    /// La primera vez que se abre, se registra sola para iniciar con Windows.
    /// Si el usuario lo desactiva desde el menú, se respeta. Si ya está activo,
    /// se actualiza la ruta por si el .exe se movió.
    /// </summary>
    public static void EnsureOnFirstRun()
    {
        try
        {
            using var settings = Registry.CurrentUser.CreateSubKey(SettingsKey);
            if (settings.GetValue("AutoStartConfigured") == null)
            {
                Set(true);
                settings.SetValue("AutoStartConfigured", 1, RegistryValueKind.DWord);
            }
            else if (IsEnabled)
            {
                Set(true);
            }
        }
        catch (Exception ex) { Log.Write(ex); }
    }
}
