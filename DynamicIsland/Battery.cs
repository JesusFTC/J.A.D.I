using System.Runtime.InteropServices;

namespace DynamicIsland;

/// <summary>Estado de la baterÃ­a (portÃ¡tiles). En un PC sin baterÃ­a, Has = false.</summary>
static class Battery
{
    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

    public static bool Has { get; private set; }
    public static int Percent { get; private set; }
    public static bool Charging { get; private set; }

    public static void Refresh()
    {
        if (!GetSystemPowerStatus(out var s)) { Has = false; return; }
        Has = s.BatteryFlag != 128 && s.BatteryFlag != 255 && s.BatteryLifePercent <= 100;
        Percent = s.BatteryLifePercent;
        Charging = s.ACLineStatus == 1;
    }
}
