using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;
using System.Management;

namespace NexusBoost.Services;

public sealed class SystemMonitorService : IDisposable
{
    private ulong _previousIdle;
    private ulong _previousKernel;
    private ulong _previousUser;
    private readonly Computer _computer = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMotherboardEnabled = true,
        IsControllerEnabled = true,
        IsMemoryEnabled = true
    };
    private readonly AmdAdlTemperatureReader _amdTemperature = new();

    public SystemMonitorService() => _computer.Open();

    public SystemMetrics Read()
    {
        var memoryStatus = new MemoryStatusEx();
        GlobalMemoryStatusEx(memoryStatus);
        var drive = DriveInfo.GetDrives().FirstOrDefault(d => d.IsReady && d.Name.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase));
        var disk = drive is null ? 0 : (double)(drive.TotalSize - drive.AvailableFreeSpace) / drive.TotalSize * 100;
        var (cpuTemperature, gpuTemperature, gpuLoad) = ReadHardwareSensors();
        return new SystemMetrics(Math.Clamp(ReadCpu(), 0, 100), memoryStatus.MemoryLoad, Math.Clamp(disk, 0, 100), cpuTemperature, gpuTemperature, gpuLoad);
    }

    public PcInformation ReadPcInformation()
    {
        var memory = new MemoryStatusEx();
        GlobalMemoryStatusEx(memory);
        var cpu = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu)?.Name ?? "Não identificado";
        var gpu = _computer.Hardware.FirstOrDefault(h => h.HardwareType is HardwareType.GpuAmd or HardwareType.GpuNvidia or HardwareType.GpuIntel)?.Name ?? "Não identificada";
        var windows = Environment.OSVersion.Version.Build >= 22000 ? "Windows 11" : "Windows 10";
        return new(Environment.MachineName, windows, cpu, gpu, memory.TotalPhysical / 1024d / 1024d / 1024d);
    }

    private (double? Cpu, double? Gpu, double? GpuLoad) ReadHardwareSensors()
    {
        double? cpu = null;
        double? gpu = null;
        double? gpuLoad = null;
        foreach (var hardware in EnumerateHardware(_computer.Hardware))
        {
            try { hardware.Update(); }
            catch { continue; }
            var temperatures = hardware.Sensors
                .Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Value.Value > 0)
                .Select(s => (double)s.Value!.Value)
                .ToList();
            var hottest = temperatures.Count == 0 ? (double?)null : temperatures.Max();
            if (hardware.HardwareType == HardwareType.Cpu && hottest.HasValue) cpu = cpu.HasValue ? Math.Max(cpu.Value, hottest.Value) : hottest.Value;
            if (hardware.HardwareType is HardwareType.GpuAmd or HardwareType.GpuNvidia or HardwareType.GpuIntel)
            {
                if (hottest.HasValue) gpu = gpu.HasValue ? Math.Max(gpu.Value, hottest.Value) : hottest.Value;
                var load = hardware.Sensors.Where(s => s.SensorType == SensorType.Load && s.Value.HasValue && s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase)).Select(s => (double)s.Value!.Value).DefaultIfEmpty(-1).Max();
                if (load >= 0) gpuLoad = load;
            }
        }
        cpu ??= ReadAcpiTemperature();
        gpu ??= _amdTemperature.ReadHottestGpuTemperature();
        return (cpu, gpu, gpuLoad);
    }

    private static double? ReadAcpiTemperature()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            var values = new List<double>();
            foreach (ManagementObject item in searcher.Get())
            {
                if (item["CurrentTemperature"] is not uint raw) continue;
                var celsius = raw / 10d - 273.15d;
                if (celsius is >= 10 and <= 115) values.Add(celsius);
                item.Dispose();
            }
            return values.Count == 0 ? null : values.Max();
        }
        catch { return null; }
    }

    private static IEnumerable<IHardware> EnumerateHardware(IEnumerable<IHardware> hardware)
    {
        foreach (var item in hardware)
        {
            yield return item;
            foreach (var child in EnumerateHardware(item.SubHardware)) yield return child;
        }
    }

    public void Dispose()
    {
        _amdTemperature.Dispose();
        _computer.Close();
    }

    private double ReadCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        var idleValue = idle.ToUInt64(); var kernelValue = kernel.ToUInt64(); var userValue = user.ToUInt64();
        var idleDelta = idleValue - _previousIdle;
        var totalDelta = (kernelValue - _previousKernel) + (userValue - _previousUser);
        _previousIdle = idleValue; _previousKernel = kernelValue; _previousUser = userValue;
        return totalDelta == 0 ? 0 : (1d - (double)idleDelta / totalDelta) * 100;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatusEx buffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low; public uint High;
        public readonly ulong ToUInt64() => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private sealed class MemoryStatusEx
    {
        public uint Length = (uint)Marshal.SizeOf<MemoryStatusEx>();
        public uint MemoryLoad;
        public ulong TotalPhysical; public ulong AvailablePhysical; public ulong TotalPageFile; public ulong AvailablePageFile;
        public ulong TotalVirtual; public ulong AvailableVirtual; public ulong AvailableExtendedVirtual;
    }
}

internal sealed class AmdAdlTemperatureReader : IDisposable
{
    private const int AdlOk = 0;
    private const int EdgeTemperature = 1;
    private const int HotspotTemperature = 7;
    private readonly AdlMainMallocCallback _allocator;
    private IntPtr _context;
    private bool _available;

    public AmdAdlTemperatureReader()
    {
        _allocator = size => Marshal.AllocHGlobal(size);
        try { _available = Adl2MainControlCreate(_allocator, 1, out _context) == AdlOk && _context != IntPtr.Zero; }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        catch (BadImageFormatException) { }
    }

    public double? ReadHottestGpuTemperature()
    {
        if (!_available) return null;
        try
        {
            if (Adl2AdapterNumberOfAdaptersGet(_context, out var count) != AdlOk || count <= 0) return null;
            var values = new List<double>();
            for (var adapter = 0; adapter < count; adapter++)
            {
                Read(adapter, EdgeTemperature, values);
                Read(adapter, HotspotTemperature, values);
            }
            return values.Count == 0 ? null : values.Max();
        }
        catch { return null; }
    }

    private void Read(int adapter, int type, ICollection<double> values)
    {
        var millidegrees = 0;
        if (Adl2OverdriveNTemperatureGet(_context, adapter, type, ref millidegrees) != AdlOk) return;
        var celsius = millidegrees / 1000d;
        if (celsius is >= 10 and <= 125) values.Add(celsius);
    }

    public void Dispose()
    {
        if (!_available) return;
        try { Adl2MainControlDestroy(_context); } catch { }
        _available = false;
        _context = IntPtr.Zero;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr AdlMainMallocCallback(int size);

    [DllImport("atiadlxx.dll", EntryPoint = "ADL2_Main_Control_Create", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Adl2MainControlCreate(AdlMainMallocCallback callback, int enumerateConnectedAdapters, out IntPtr context);

    [DllImport("atiadlxx.dll", EntryPoint = "ADL2_Main_Control_Destroy", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Adl2MainControlDestroy(IntPtr context);

    [DllImport("atiadlxx.dll", EntryPoint = "ADL2_Adapter_NumberOfAdapters_Get", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Adl2AdapterNumberOfAdaptersGet(IntPtr context, out int numberOfAdapters);

    [DllImport("atiadlxx.dll", EntryPoint = "ADL2_OverdriveN_Temperature_Get", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Adl2OverdriveNTemperatureGet(IntPtr context, int adapterIndex, int temperatureType, ref int temperature);
}

public sealed record SystemMetrics(double Cpu, double Memory, double Disk, double? CpuTemperature, double? GpuTemperature, double? GpuLoad);
public sealed record PcInformation(string ComputerName, string Windows, string Processor, string GraphicsCard, double InstalledMemoryGb);
