using System.Diagnostics;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;

namespace PcHwMonitor;

sealed class Sensors
{
    readonly Computer pc = new() { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true };
    readonly double? ramClock;
    readonly Dictionary<uint, string> models = new();
    readonly Stopwatch clock = Stopwatch.StartNew();
    Dictionary<int, TimeSpan> cpuTimes = new();
    double netAt, procAt;
    long rx, tx;
    object[] procs = [];

    public Sensors()
    {
        pc.Open();
        ramClock = Query("SELECT ConfiguredClockSpeed FROM Win32_PhysicalMemory")
            .Select(o => (double?)Convert.ToDouble(o["ConfiguredClockSpeed"])).Min();
        foreach (var d in Query("SELECT Index, Model FROM Win32_DiskDrive")) models[(uint)d["Index"]] = (string)d["Model"];
    }

    static List<ManagementBaseObject> Query(string wql)
    {
        using var search = new ManagementObjectSearcher(wql);
        return search.Get().Cast<ManagementBaseObject>().ToList();
    }

    static double? Get(IHardware h, SensorType type, params string[] names)
    {
        if (h == null) return null;
        foreach (var name in names)
            foreach (var s in h.Sensors)
                if (s.SensorType == type && s.Value.HasValue && s.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                    return Math.Round(s.Value.Value, 1);
        return null;
    }

    static IEnumerable<IHardware> Walk(IEnumerable<IHardware> list)
    {
        foreach (var h in list)
        {
            h.Update();
            yield return h;
            foreach (var sub in Walk(h.SubHardware)) yield return sub;
        }
    }

    public object Read()
    {
        var all = Walk(pc.Hardware).ToList();
        var cpu = all.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        // Prefer a discrete card: NVIDIA, AMD, then Intel Arc with a model number.
        var gpu = all.FirstOrDefault(h => h.HardwareType == HardwareType.GpuNvidia)
            ?? all.FirstOrDefault(h => h.HardwareType == HardwareType.GpuAmd)
            ?? all.FirstOrDefault(h => h.HardwareType == HardwareType.GpuIntel);
        var mine = cpu?.Sensors.Where(s => s.Value.HasValue) ?? [];
        var fans = all.SelectMany(h => h.Sensors.Where(s => s.SensorType == SensorType.Fan && s.Value > 0).Select(s => new
        {
            label = h.HardwareType == HardwareType.SuperIO
                ? s.Name switch { "Fan #1" => "CPU Fan", "Fan #2" => "Top Case Fan", "Fan #3" => "Rear Case Fan", _ => s.Name }
                : s.Name,
            rpm = Math.Round(s.Value.Value)
        })).ToList();
        var mem = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        GlobalMemoryStatusEx(ref mem);
        const double GB = 1024d * 1024 * 1024, MB = 1024d * 1024;
        var coreClocks = mine.Where(s => s.SensorType == SensorType.Clock && s.Name.StartsWith("Core #")).Select(s => (double)s.Value.Value).ToList();

        var space = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).ToList();
        var drives = new List<object>();
        double read = 0, write = 0;
        foreach (var d in Query("SELECT Name, DiskReadBytesPersec, DiskWriteBytesPersec FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk"))
        {
            var parts = ((string)d["Name"]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (!uint.TryParse(parts[0], out var index)) continue;
            double r = Convert.ToDouble(d["DiskReadBytesPersec"]) / MB, w = Convert.ToDouble(d["DiskWriteBytesPersec"]) / MB;
            read += r; write += w;
            var mine2 = space.Where(s => parts.Skip(1).Contains(s.Name.TrimEnd('\\'))).ToList();
            drives.Add(new
            {
                name = models.GetValueOrDefault(index, "Disk " + index), letters = string.Join(" ", parts.Skip(1)),
                readMbPerSec = Math.Round(r, 3), writeMbPerSec = Math.Round(w, 3),
                usedGb = mine2.Count == 0 ? (double?)null : Math.Round(mine2.Sum(s => s.TotalSize - s.TotalFreeSpace) / GB, 1),
                totalGb = mine2.Count == 0 ? (double?)null : Math.Round(mine2.Sum(s => s.TotalSize) / GB, 1)
            });
        }
        var total = space.Sum(s => (double)s.TotalSize);

        var now = clock.Elapsed.TotalSeconds;
        var nics = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up
            && (n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)
            && !n.Description.Contains("Virtual") && !n.Description.Contains("VPN")).Select(n => n.GetIPStatistics()).ToList();
        long r2 = nics.Sum(n => n.BytesReceived), t2 = nics.Sum(n => n.BytesSent);
        var down = netAt == 0 ? 0 : Math.Max(r2 - rx, 0) / MB / (now - netAt);
        var up = netAt == 0 ? 0 : Math.Max(t2 - tx, 0) / MB / (now - netAt);
        (rx, tx, netAt) = (r2, t2, now);
        if (now - procAt >= 2) ReadProcesses(now);

        return new
        {
            type = "status", timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), available = true,
            pc = new { name = Environment.MachineName, os = "Windows", source = "lhm-lib" },
            cpu = new
            {
                name = cpu?.Name, tempC = Get(cpu, SensorType.Temperature, "Tctl", "Package", "Core Max"),
                usagePct = Get(cpu, SensorType.Load, "CPU Total"), powerW = Get(cpu, SensorType.Power, "Package"),
                clockMhz = coreClocks.Count == 0 ? (double?)null : Math.Round(coreClocks.Max()),
                loads = mine.Where(s => s.SensorType == SensorType.Load && s.Name.StartsWith("CPU Core")).Select(s => Math.Round(s.Value.Value, 1)).ToList()
            },
            gpu = gpu == null ? null : new
            {
                name = gpu.Name, tempC = Get(gpu, SensorType.Temperature, "GPU Core"), hotspotC = Get(gpu, SensorType.Temperature, "Hot Spot"),
                usagePct = Get(gpu, SensorType.Load, "GPU Core", "D3D 3D"), powerW = Get(gpu, SensorType.Power, "GPU Package", "GPU Power", "GPU"),
                coreClockMhz = Get(gpu, SensorType.Clock, "GPU Core"), memClockMhz = Get(gpu, SensorType.Clock, "GPU Memory"),
                vramUsedMb = Get(gpu, SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used"),
                vramTotalMb = Get(gpu, SensorType.SmallData, "GPU Memory Total", "D3D Dedicated Memory Total")
            },
            ram = new { usedGb = Math.Round((mem.TotalPhys - mem.AvailPhys) / GB, 2), totalGb = Math.Round(mem.TotalPhys / GB, 2), usagePct = (double)mem.Load, clockMhz = ramClock },
            disk = new { usagePct = total == 0 ? 0 : Math.Round(100 * space.Sum(s => s.TotalSize - s.TotalFreeSpace) / total, 1), readMbPerSec = Math.Round(read, 3), writeMbPerSec = Math.Round(write, 3), drives, procs },
            net = new { downloadMbPerSec = Math.Round(down, 3), uploadMbPerSec = Math.Round(up, 3) },
            fans
        };
    }

    void ReadProcesses(double now)
    {
        var next = new Dictionary<int, TimeSpan>();
        var rows = new List<(string name, double cpu, double mem)>();
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                if (p.Id == 0) continue;
                try
                {
                    var used = p.TotalProcessorTime;
                    next[p.Id] = used;
                    var pct = cpuTimes.TryGetValue(p.Id, out var last) ? (used - last).TotalSeconds / (now - procAt) * 100 / Environment.ProcessorCount : 0;
                    rows.Add((p.ProcessName, Math.Round(Math.Max(pct, 0), 1), Math.Round(p.WorkingSet64 / 1048576d)));
                }
                catch { /* protected processes deny access */ }
            }
        (cpuTimes, procAt) = (next, now);
        procs = rows.OrderByDescending(r => r.cpu).ThenByDescending(r => r.mem).Take(5)
            .Select(r => (object)new { r.name, cpuPct = r.cpu, memMb = r.mem }).ToArray();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
    }

    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
