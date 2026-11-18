using System.Runtime.InteropServices;

namespace NexusBoost.Services;

public sealed class SystemMonitorService
{
    private ulong _previousIdle;
    private ulong _previousKernel;
    private ulong _previousUser;

    public SystemMetrics Read()
    {
        var memoryStatus = new MemoryStatusEx();
        GlobalMemoryStatusEx(memoryStatus);
        var drive = DriveInfo.GetDrives().FirstOrDefault(d => d.IsReady && d.Name.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase));
        var disk = drive is null ? 0 : (double)(drive.TotalSize - drive.AvailableFreeSpace) / drive.TotalSize * 100;
        return new SystemMetrics(Math.Clamp(ReadCpu(), 0, 100), memoryStatus.MemoryLoad, Math.Clamp(disk, 0, 100));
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

public sealed record SystemMetrics(double Cpu, double Memory, double Disk);
