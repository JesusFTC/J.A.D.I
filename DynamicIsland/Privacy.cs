using Microsoft.Win32;

namespace DynamicIsland;

/// <summary>
/// ¿Alguna app está usando el micrófono o la cámara ahora mismo?
/// Windows lo anota en el registro (lo mismo que usa su icono de privacidad):
/// una entrada con LastUsedTimeStart y LastUsedTimeStop = 0 está en uso.
/// </summary>
static class Privacy
{
    const string Root = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";

    public static bool MicInUse() => InUse("microphone");
    public static bool CameraInUse() => InUse("webcam");

    static bool InUse(string capability)
    {
        try
        {
            using var cap = Registry.CurrentUser.OpenSubKey(Root + capability);
            if (cap == null) return false;
            foreach (var name in cap.GetSubKeyNames())
            {
                using var k = cap.OpenSubKey(name);
                if (k == null) continue;
                if (name == "NonPackaged")
                {
                    foreach (var app in k.GetSubKeyNames())
                    {
                        // Nuestro propio proceso no cuenta
                        if (app.EndsWith("#DynamicIsland.exe", StringComparison.OrdinalIgnoreCase) ||
                            app.EndsWith("#JADI.exe", StringComparison.OrdinalIgnoreCase)) continue;
                        using var a = k.OpenSubKey(app);
                        if (a != null && Active(a)) return true;
                    }
                }
                else if (Active(k)) return true;
            }
        }
        catch { /* sin acceso: no mostrar nada */ }
        return false;
    }

    static bool Active(RegistryKey k) =>
        k.GetValue("LastUsedTimeStop") is long stop && stop == 0 &&
        k.GetValue("LastUsedTimeStart") is long start && start != 0;
}
