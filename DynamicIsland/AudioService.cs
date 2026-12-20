using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.CoreAudioApi;

namespace DynamicIsland;

/// <summary>
/// Acceso al audio de Windows (Core Audio): pico de salida, volumen maestro
/// y las sesiones por aplicación (lo mismo que muestra el Mezclador de volumen).
/// </summary>
public sealed class AudioService : IDisposable
{
    MMDeviceEnumerator? _enumerator;
    MMDevice? _device;
    DateTime _refreshedAt;

    MMDevice? Device
    {
        get
        {
            // Re-obtener cada pocos segundos por si cambia la salida predeterminada
            if (_device == null || (DateTime.UtcNow - _refreshedAt).TotalSeconds > 4)
            {
                _refreshedAt = DateTime.UtcNow;
                try
                {
                    _enumerator ??= new MMDeviceEnumerator();
                    var dev = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    if (_device == null || dev.ID != _device.ID)
                    {
                        _device?.Dispose();
                        _device = dev;
                    }
                }
                catch
                {
                    _device = null;
                }
            }
            return _device;
        }
    }

    public float Peak()
    {
        try { return Device?.AudioMeterInformation.MasterPeakValue ?? 0f; }
        catch { _device = null; return 0f; }
    }

    /// <summary>0..1, o -1 si no hay dispositivo.</summary>
    public float MasterVolume
    {
        get
        {
            try { return Device?.AudioEndpointVolume.MasterVolumeLevelScalar ?? -1f; }
            catch { return -1f; }
        }
        set
        {
            try { if (Device != null) Device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(value, 0f, 1f); }
            catch (Exception ex) { Log.Write(ex); }
        }
    }

    public bool Muted
    {
        get
        {
            try { return Device?.AudioEndpointVolume.Mute ?? false; }
            catch { return false; }
        }
        set
        {
            try { if (Device != null) Device.AudioEndpointVolume.Mute = value; }
            catch (Exception ex) { Log.Write(ex); }
        }
    }

    public string? DeviceId
    {
        get { try { return Device?.ID; } catch { return null; } }
    }

    public string DeviceName
    {
        get
        {
            try { return Device?.FriendlyName ?? "Altavoces"; }
            catch { return "Altavoces"; }
        }
    }

    MMDevice? Mic
    {
        get
        {
            try
            {
                _enumerator ??= new MMDeviceEnumerator();
                return _enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Communications)
                    ? _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications) : null;
            }
            catch { return null; }
        }
    }

    public bool HasMic => Mic != null;

    /// <summary>Silenciar el micrófono predeterminado para todo el sistema.</summary>
    public bool MicMuted
    {
        get { try { using var m = Mic; return m?.AudioEndpointVolume.Mute ?? false; } catch { return false; } }
        set { try { using var m = Mic; if (m != null) m.AudioEndpointVolume.Mute = value; } catch (Exception ex) { Log.Write(ex); } }
    }

    public float MicVolume
    {
        get { try { using var m = Mic; return m?.AudioEndpointVolume.MasterVolumeLevelScalar ?? 0; } catch { return 0; } }
        set { try { using var m = Mic; if (m != null) m.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(value, 0f, 1f); } catch (Exception ex) { Log.Write(ex); } }
    }

    public string MicName
    {
        get { try { using var m = Mic; return m?.FriendlyName ?? "Micrófono"; } catch { return "Micrófono"; } }
    }

    /// <summary>¿Alguna app (que no sea esta) está grabando de un micrófono ahora mismo?</summary>
    public bool MicInUse()
    {
        try
        {
            _enumerator ??= new MMDeviceEnumerator();
            uint self = (uint)Environment.ProcessId;
            foreach (var dev in _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            {
                using (dev)
                {
                    var sessions = dev.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        var s = sessions[i];
                        if (s.State != NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive) continue;
                        try { if (s.GetProcessID == self) continue; } catch { }
                        return true;
                    }
                }
            }
        }
        catch (Exception ex) { Log.Write("MicInUse: " + ex.Message); }
        return false;
    }

    public List<AudioSessionControl> GetSessions()
    {
        var list = new List<AudioSessionControl>();
        try
        {
            var dev = Device;
            if (dev == null) return list;
            var mgr = dev.AudioSessionManager;
            mgr.RefreshSessions();
            var sessions = mgr.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                var s = sessions[i];
                if (s.State != NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired)
                    list.Add(s);
            }
        }
        catch (Exception ex) { Log.Write(ex); }
        return list;
    }

    public void Dispose()
    {
        _device?.Dispose();
        _enumerator?.Dispose();
    }
}

/// <summary>Nombre e icono de un proceso (para el mezclador).</summary>
static class ProcessInfo
{
    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint size);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern uint ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, uint count);

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);

    public static string? GetPath(uint pid)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    public static ImageSource? GetIcon(string path)
    {
        try
        {
            var large = new IntPtr[1];
            if (ExtractIconEx(path, 0, large, null, 1) == 0 || large[0] == IntPtr.Zero) return null;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(large[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { DestroyIcon(large[0]); }
        }
        catch { return null; }
    }

    public static (string name, ImageSource? icon) Describe(uint pid, string? sessionDisplayName)
    {
        string name = "";
        ImageSource? icon = null;
        var path = GetPath(pid);
        if (path != null)
        {
            try
            {
                var desc = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(desc)) name = desc.Trim();
            }
            catch { }
            icon = GetIcon(path);
            if (name.Length == 0) name = Path.GetFileNameWithoutExtension(path);
        }
        if (!string.IsNullOrWhiteSpace(sessionDisplayName) && !sessionDisplayName.StartsWith('@'))
            name = sessionDisplayName;
        if (name.Length == 0)
        {
            try { name = Process.GetProcessById((int)pid).ProcessName; }
            catch { name = $"Proceso {pid}"; }
        }
        return (name, icon);
    }
}
