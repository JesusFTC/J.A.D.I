using System.Net.NetworkInformation;

namespace DynamicIsland;

/// <summary>Velocidad de subida y bajada sumando los adaptadores de red reales.</summary>
sealed class NetSpeed
{
    long _rx, _tx;
    DateTime _at;

    public double Down { get; private set; }
    public double Up { get; private set; }

    static readonly string[] Skip = { "virtual", "hyper-v", "vmware", "virtualbox", "loopback", "miniport", "teredo", "pseudo", "bluetooth" };

    public void Sample()
    {
        long rx = 0, tx = 0;
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var d = (ni.Description + " " + ni.Name).ToLowerInvariant();
                if (Skip.Any(d.Contains)) continue;
                var s = ni.GetIPStatistics();
                rx += s.BytesReceived;
                tx += s.BytesSent;
            }
        }
        catch { return; }
        var now = DateTime.UtcNow;
        if (_at != default)
        {
            var dt = (now - _at).TotalSeconds;
            if (dt > 0.2)
            {
                Down = Math.Max(0, (rx - _rx) / dt);
                Up = Math.Max(0, (tx - _tx) / dt);
            }
        }
        _rx = rx; _tx = tx; _at = now;
    }

    public static string Format(double bytesPerSecond) =>
        bytesPerSecond >= 1_000_000 ? $"{bytesPerSecond / 1_000_000:0.0} MB/s" : $"{bytesPerSecond / 1000:0} KB/s";
}
