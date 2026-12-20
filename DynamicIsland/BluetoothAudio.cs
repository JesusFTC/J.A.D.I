using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace DynamicIsland;

/// <summary>
/// Avisa cuando se conectan unos auriculares/altavoz Bluetooth, con su batería si Windows la conoce.
/// Vigila los dispositivos emparejados y detecta el paso de desconectado a conectado.
/// </summary>
sealed class BluetoothAudio : IDisposable
{
    const string IsConnected = "System.Devices.Aep.IsConnected";
    const string ContainerId = "System.Devices.Aep.ContainerId";
    // DEVPKEY_Bluetooth_Battery: porcentaje en los nodos del dispositivo (manos libres / audio)
    const string BatteryKey = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";

    readonly System.Windows.Threading.Dispatcher _ui;
    readonly Dictionary<string, bool> _connected = new();
    DeviceWatcher? _watcher;
    bool _ready;

    /// <summary>(nombre, batería 0..100 o null) en el hilo de la interfaz.</summary>
    public event Action<string, int?>? Connected;

    public BluetoothAudio(System.Windows.Threading.Dispatcher ui) => _ui = ui;

    public void Start()
    {
        try
        {
            _watcher = DeviceInformation.CreateWatcher(
                BluetoothDevice.GetDeviceSelectorFromPairingState(true),
                new[] { IsConnected, ContainerId },
                DeviceInformationKind.AssociationEndpoint);
            _watcher.Added += (_, d) => { lock (_connected) _connected[d.Id] = Get(d.Properties); };
            _watcher.Updated += (_, u) => OnUpdated(u);
            _watcher.EnumerationCompleted += (_, _) => _ready = true;
            _watcher.Start();
        }
        catch (Exception ex) { Log.Write(ex); }
    }

    static bool Get(IReadOnlyDictionary<string, object> props) =>
        props.TryGetValue(IsConnected, out var v) && v is bool b && b;

    void OnUpdated(DeviceInformationUpdate u)
    {
        if (!u.Properties.TryGetValue(IsConnected, out var v) || v is not bool now) return;
        bool before;
        lock (_connected)
        {
            _connected.TryGetValue(u.Id, out before);
            _connected[u.Id] = now;
        }
        if (_ready && now && !before) _ = AnnounceAsync(u.Id);
    }

    async Task AnnounceAsync(string id)
    {
        try
        {
            var dev = await BluetoothDevice.FromIdAsync(id);
            if (dev == null) return;
            // Solo audio: auriculares, cascos, altavoces
            if (dev.ClassOfDevice.MajorClass != BluetoothMajorClass.AudioVideo) { dev.Dispose(); return; }
            var name = dev.Name;
            dev.Dispose();

            // La batería tarda unos segundos en publicarse tras conectar
            int? battery = null;
            for (int i = 0; i < 3 && battery == null; i++)
            {
                await Task.Delay(1500);
                battery = await ReadBatteryAsync(id);
            }
            await _ui.InvokeAsync(() => Connected?.Invoke(name, battery));
        }
        catch (Exception ex) { Log.Write(ex); }
    }

    static async Task<int?> ReadBatteryAsync(string aepId)
    {
        try
        {
            var aep = await DeviceInformation.CreateFromIdAsync(aepId, new[] { ContainerId }, DeviceInformationKind.AssociationEndpoint);
            if (!aep.Properties.TryGetValue(ContainerId, out var c) || c is not Guid container) return null;
            var nodes = await DeviceInformation.FindAllAsync(
                $"System.Devices.ContainerId:=\"{{{container}}}\"", new[] { BatteryKey }, DeviceInformationKind.Device);
            foreach (var n in nodes)
                if (n.Properties.TryGetValue(BatteryKey, out var b) && b != null)
                {
                    int pct = Convert.ToInt32(b);
                    if (pct is >= 0 and <= 100) return pct;
                }
        }
        catch (Exception ex) { Log.Write("Batería BT: " + ex.Message); }
        return null;
    }

    public void Dispose()
    {
        try { if (_watcher?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) _watcher.Stop(); } catch { }
    }
}
