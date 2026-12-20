using System.Runtime.InteropServices;
using System.Text;

namespace DynamicIsland;

/// <summary>CPU, RAM y (en tarjetas NVIDIA) uso, memoria y temperatura de la GPU.</summary>
sealed class SystemStats
{
    long _idle, _kernel, _user;

    public double Cpu { get; private set; }
    public double RamUsedGb { get; private set; }
    public double RamTotalGb { get; private set; }

    public bool HasGpu { get; private set; }
    public string GpuName { get; private set; } = "";
    public int GpuLoad { get; private set; }
    public int GpuTemp { get; private set; }
    public double VramUsedGb { get; private set; }
    public double VramTotalGb { get; private set; }

    IntPtr _gpu;
    bool _nvmlTried;

    public void Sample()
    {
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            long di = idle - _idle, dt = kernel - _kernel + (user - _user);
            if (_kernel != 0 && dt > 0) Cpu = Math.Clamp(1 - (double)di / dt, 0, 1);
            _idle = idle; _kernel = kernel; _user = user;
        }
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref m))
        {
            RamTotalGb = m.ullTotalPhys / 1073741824.0;
            RamUsedGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
        }
        SampleGpu();
    }

    void SampleGpu()
    {
        try
        {
            if (!_nvmlTried)
            {
                _nvmlTried = true;
                if (nvmlInit_v2() != 0 || nvmlDeviceGetHandleByIndex_v2(0, out _gpu) != 0) return;
                var name = new byte[96];
                if (nvmlDeviceGetName(_gpu, name, (uint)name.Length) == 0)
                    GpuName = Encoding.ASCII.GetString(name).TrimEnd('\0').Replace("NVIDIA ", "").Replace("GeForce ", "");
                HasGpu = true;
            }
            if (!HasGpu) return;
            if (nvmlDeviceGetTemperature(_gpu, 0, out var t) == 0) GpuTemp = (int)t;
            if (nvmlDeviceGetUtilizationRates(_gpu, out var u) == 0) GpuLoad = (int)u.gpu;
            if (nvmlDeviceGetMemoryInfo(_gpu, out var mem) == 0)
            {
                VramTotalGb = mem.total / 1073741824.0;
                VramUsedGb = mem.used / 1073741824.0;
            }
        }
        catch { HasGpu = false; } // sin NVIDIA: no hay nvml.dll
    }

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    [StructLayout(LayoutKind.Sequential)] struct NvUtil { public uint gpu, memory; }
    [StructLayout(LayoutKind.Sequential)] struct NvMem { public ulong total, free, used; }
    [DllImport("nvml.dll")] static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetName(IntPtr device, byte[] name, uint length);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr device, int sensor, out uint temp);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NvUtil util);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out NvMem mem);
}
