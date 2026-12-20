using System.Management;

namespace DynamicIsland;

/// <summary>Brillo de la pantalla integrada (portátiles) vía WMI. En monitores externos no está disponible.</summary>
sealed class Brightness : IDisposable
{
    readonly ManagementEventWatcher? _watcher;

    public bool Supported { get; }
    public int Value { get; private set; }

    /// <summary>Se lanza (en un hilo de fondo) cuando el brillo cambia, p. ej. con las teclas.</summary>
    public event Action<int>? Changed;

    public Brightness()
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (ManagementObject o in s.Get())
            {
                using (o) Value = Convert.ToInt32(o["CurrentBrightness"]);
                Supported = true;
                break;
            }
        }
        catch { Supported = false; }

        if (!Supported) return;
        try
        {
            _watcher = new ManagementEventWatcher(new ManagementScope(@"root\WMI"),
                new EventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
            _watcher.EventArrived += (_, e) =>
            {
                try
                {
                    Value = Convert.ToInt32(e.NewEvent["Brightness"]);
                    Changed?.Invoke(Value);
                }
                catch { }
            };
            _watcher.Start();
        }
        catch (Exception ex) { Log.Write(ex); }
    }

    int _pending = -1;
    bool _writing;

    /// <summary>Cambia el brillo (0..100). Las escrituras se agrupan para no saturar WMI al arrastrar.</summary>
    public void Set(int value)
    {
        if (!Supported) return;
        value = Math.Clamp(value, 0, 100);
        Value = value;
        lock (this)
        {
            _pending = value;
            if (_writing) return;
            _writing = true;
        }
        Task.Run(() =>
        {
            while (true)
            {
                int v;
                lock (this)
                {
                    if (_pending < 0) { _writing = false; return; }
                    v = _pending;
                    _pending = -1;
                }
                try
                {
                    using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
                    foreach (ManagementObject o in s.Get())
                        using (o) o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)v });
                }
                catch (Exception ex) { Log.Write(ex); }
            }
        });
    }

    public void Dispose()
    {
        try { _watcher?.Stop(); } catch { }
        _watcher?.Dispose();
    }
}
