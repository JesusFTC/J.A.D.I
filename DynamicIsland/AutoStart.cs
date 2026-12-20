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

    /// <summary>Acceso directo en la carpeta Inicio: Windows a veces se salta la entrada del Registro.</summary>
    static string Shortcut => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "J.A.D.I.lnk");

    public static bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) != null || System.IO.File.Exists(Shortcut);
        }
    }

    public static void Set(bool enabled)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (enabled) key.SetValue(Name, Command);
            else key.DeleteValue(Name, false);
        }
        try
        {
            if (enabled) CreateShortcut();
            else if (System.IO.File.Exists(Shortcut)) System.IO.File.Delete(Shortcut);
        }
        catch (Exception ex) { Log.Write("Acceso directo de inicio: " + ex.Message); }
    }

    static void CreateShortcut()
    {
        var exe = Environment.ProcessPath!;
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell no disponible");
        object shell = Activator.CreateInstance(shellType)!;
        try
        {
            object link = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { Shortcut })!;
            var t = link.GetType();
            t.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { exe });
            t.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { Arg });
            t.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { System.IO.Path.GetDirectoryName(exe)! });
            t.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, link, new object[] { "J.A.D.I: isla dinámica" });
            t.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, link, null);
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link);
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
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
