using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;

namespace Vyperia.Optimizer;

internal sealed class PerformanceControl
{
    internal string Key { get; }
    internal string Name { get; }
    internal string Description { get; }
    internal string Category { get; }
    internal Guid Group { get; }
    internal Guid Id { get; }
    internal int[] Choices { get; }
    internal string[]? Labels { get; }
    internal PerformanceControl(string key, string name, string description, string category, string group, string id, int[] choices, string[]? labels = null)
    { Key = key; Name = name; Description = description; Category = category; Group = new Guid(group); Id = new Guid(id); Choices = choices; Labels = labels; }
    internal string Display(int value) => Labels is not null && Array.IndexOf(Choices, value) is int i && i >= 0 ? Labels[i] : value + "%";
}

internal sealed class PerformanceSetting : Setting
{
    internal Guid Plan { get; }
    internal PerformanceControl Control { get; }
    internal bool Ac { get; }
    internal PerformanceSetting(Guid plan, PerformanceControl control, bool ac)
        : base($"perf:{plan:D}:{control.Key}:{(ac ? "ac" : "dc")}", $"{control.Name} · {(ac ? "AC" : "Battery")} · {Native.PowerName(plan)}")
    { Plan = plan; Control = control; Ac = ac; }
    public override SavedValue Read() => SavedValue.Number(PerformanceTuning.Read(Plan, Control, Ac));
    public override void Write(SavedValue value) => PerformanceTuning.Write(Plan, Control, Ac, value.AsNumber());
}

internal static class PerformanceTuning
{
    private const string Cpu = "54533251-82be-4824-96c1-47b60b740d00";
    private const string Pci = "501a4d13-42af-4429-9fd1-a8218c268e20";
    private const string Wifi = "19cbb8fa-5279-450e-9fac-8a3d5fedd0c1";
    private static readonly int[] Percent = Enumerable.Range(0, 101).ToArray();
    private static readonly string[] Boost = { "Disabled", "Enabled", "Aggressive", "Efficient enabled", "Efficient aggressive", "Aggressive at guaranteed", "Efficient aggressive at guaranteed" };
    internal static readonly PerformanceControl[] Controls =
    {
        new("epp", "CPU energy preference", "Lower favors performance; higher favors efficiency on supported autonomous processors.", "Processor", Cpu, "36687f9e-e3a5-4dbf-b1dc-15eb381c6863", Percent),
        new("epp1", "Hybrid CPU energy preference", "Separate policy for efficiency class 1 on hybrid CPUs.", "Processor", Cpu, "36687f9e-e3a5-4dbf-b1dc-15eb381c6864", Percent),
        new("min", "Minimum processor state", "Higher floors can reduce ramp-up delay but increase idle power and heat.", "Processor", Cpu, "893dee8e-2bef-41e0-89c6-b55d0929964c", Percent),
        new("min1", "Hybrid minimum processor state", "Separate minimum state for processor efficiency class 1.", "Processor", Cpu, "893dee8e-2bef-41e0-89c6-b55d0929964d", Percent),
        new("max", "Maximum processor state", "Cap the requested CPU performance state; lower values can extend battery life.", "Processor", Cpu, "bc5038f7-23e0-4960-96da-33abaf5935ec", Percent),
        new("max1", "Hybrid maximum processor state", "Separate maximum state for processor efficiency class 1.", "Processor", Cpu, "bc5038f7-23e0-4960-96da-33abaf5935ed", Percent),
        new("park", "Minimum unparked cores", "A high minimum keeps more cores ready. Windows retains thermal protection.", "Processor", Cpu, "0cc5b647-c1df-4637-891a-dec35c318583", Percent),
        new("park1", "Hybrid minimum unparked cores", "Minimum unparked cores for efficiency class 1.", "Processor", Cpu, "0cc5b647-c1df-4637-891a-dec35c318584", Percent),
        new("boost", "CPU boost mode", "Select the policy for opportunistic boost within hardware and temperature limits.", "Processor", Cpu, "be337238-0d82-4146-a960-4f3749d470c7", Enumerable.Range(0, 7).ToArray(), Boost),
        new("pcie", "PCIe link power policy", "Off favors response time; power saving can reduce idle energy. Driver support varies.", "Devices", Pci, "ee12f906-d277-404b-b6da-e5fa1a576df5", new[]{0,1,2}, new[]{"Off","Moderate savings","Maximum savings"}),
        new("wifi", "Wireless adapter power policy", "Prefer adapter performance or conserve battery; does not change DNS or VPN.", "Devices", Wifi, "12bbebe6-58d6-4636-95bb-3217ef867c1a", new[]{0,1,2,3}, new[]{"Maximum performance","Low saving","Medium saving","Maximum saving"})
    };

    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, uint value);

    [DllImport("powrprof.dll")] private static extern uint PowerReadPossibleValue(IntPtr root, ref Guid group, ref Guid setting, out uint type, uint index, [Out] byte[] buffer, ref uint length);
    [DllImport("powrprof.dll")] private static extern uint PowerReadValueMin(IntPtr root, ref Guid group, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerReadValueMax(IntPtr root, ref Guid group, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerReadValueIncrement(IntPtr root, ref Guid group, ref Guid setting, out uint value);
    [DllImport("kernel32.dll", SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(int relation, IntPtr buffer, ref uint length);
    internal static bool Hybrid()
    {
        uint length=0;
        GetLogicalProcessorInformationEx(0,IntPtr.Zero,ref length);
        if(length<10||length>1048576)return false;
        IntPtr buffer=Marshal.AllocHGlobal((int)length);
        try
        {
            if(!GetLogicalProcessorInformationEx(0,buffer,ref length))return false;
            var classes=new HashSet<byte>();
            for(int offset=0;offset+10<=length;)
            {
                int size=Marshal.ReadInt32(buffer,offset+4);
                if(size<10||offset+size>length)return false;
                classes.Add(Marshal.ReadByte(buffer,offset+9));
                offset+=size;
            }
            return classes.Count>1;
        }
        finally{Marshal.FreeHGlobal(buffer);}
    }
    internal static int[] AllowedChoices(PerformanceControl control)
    {
        // Enumerated choices are the documented Windows indices. Numeric policies additionally
        // require the range advertised by the Windows power settings provider.
        if(control.Labels is not null)
        {
            Guid g=control.Group,id=control.Id;
            var choices=new HashSet<int>();
            for(uint index=0;index<64;index++)
            {
                var buffer=new byte[256];uint length=(uint)buffer.Length;
                uint status=PowerReadPossibleValue(IntPtr.Zero,ref g,ref id,out uint type,index,buffer,ref length);
                if(status!=0)break;
                // The index is the power-plan value; provider payloads may be DWORD or binary.
                choices.Add((int)index);
            }
            return control.Choices.Where(choices.Contains).ToArray();
        }
        Guid group=control.Group, setting=control.Id;
        if(PowerReadValueMin(IntPtr.Zero,ref group,ref setting,out uint min)!=0||
           PowerReadValueMax(IntPtr.Zero,ref group,ref setting,out uint max)!=0||
           PowerReadValueIncrement(IntPtr.Zero,ref group,ref setting,out uint step)!=0||step==0)
            return Array.Empty<int>();
        return control.Choices.Where(v=>v>=min&&v<=max&&((uint)v-min)%step==0).ToArray();
    }
    internal static int Read(Guid plan, PerformanceControl control, bool ac)
    {
        Guid group = control.Group, setting = control.Id;
        Native.Require(ac ? PowerReadACValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, out uint value) :
            PowerReadDCValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, out value));
        return checked((int)value);
    }
    private static void Put(Guid plan, PerformanceControl control, bool ac, int value)
    {
        Guid group = control.Group, setting = control.Id;
        Native.Require(ac ? PowerWriteACValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, (uint)value) :
            PowerWriteDCValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, (uint)value));
    }
    internal static void Write(Guid plan, PerformanceControl control, bool ac, int value)
    {
        if (!AllowedChoices(control).Contains(value)) throw new InvalidOperationException("Unsupported power policy value.");
        if (control.Key is "min" or "min1" or "max" or "max1")
        {
            bool min = control.Key.StartsWith("min", StringComparison.Ordinal);
            string otherKey = (min ? "max" : "min") + (control.Key.EndsWith("1") ? "1" : "");
            int other = Read(plan, Controls.Single(c => c.Key == otherKey), ac);
            if (min ? value > other : value < other) throw new InvalidOperationException("Minimum state cannot exceed maximum state.");
        }
        int prior = Read(plan, control, ac);
        if (prior == value) return;
        Put(plan, control, ac, value);
        try
        {
            if (Native.ActivePlan() == plan) Native.Require(Native.PowerSetActiveScheme(IntPtr.Zero, ref plan));
            if (Read(plan, control, ac) != value) throw new InvalidOperationException("Windows did not retain the requested policy.");
        }
        catch
        {
            if (Read(plan, control, ac) == value)
            {
                Put(plan, control, ac, prior);
                if (Native.ActivePlan() == plan) Native.Require(Native.PowerSetActiveScheme(IntPtr.Zero, ref plan));
            }
            throw;
        }
    }

    internal static PerformanceSetting? Resolve(string id)
    {
        var p = id.Split(':');
        if (p.Length != 4 || p[0] != "perf" || !Guid.TryParseExact(p[1], "D", out Guid plan) || p[3] is not ("ac" or "dc")) return null;
        var control = Controls.FirstOrDefault(c => c.Key == p[2]);
        return control is null ? null : new PerformanceSetting(plan, control, p[3] == "ac");
    }
    internal static (PerformanceSetting Setting, int Current)[] Discover(Guid plan, bool ac)
    {
        var list = new List<(PerformanceSetting, int)>();
        bool hybrid=Hybrid();
        foreach (var control in Controls)
        {
            try
            {
                if(control.Key.EndsWith("1")&&!hybrid)continue;
                int value = Read(plan, control, ac);
                if (AllowedChoices(control).Contains(value)) list.Add((new PerformanceSetting(plan, control, ac), value));
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OverflowException) { }
        }
        return list.ToArray();
    }
    internal static int? Preset(string key, string preset) => preset switch
    {
        "Gaming" => key switch { "epp" or "epp1" => 0, "boost" => 2, "pcie" or "wifi" => 0, "park" or "park1" => 100, _ => null },
        "Balanced" => key switch { "min" or "min1" => 5, "epp" or "epp1" => 40, "boost" => 3, "pcie" or "wifi" => 1, "park" or "park1" => 10, _ => null },
        "Efficiency" => key switch { "min" or "min1" => 5, "epp" or "epp1" => 80, "boost" => 3, "pcie" => 2, "wifi" => 2, "park" or "park1" => 5, _ => null },
        _ => null
    };
}

internal sealed class PerformanceSample
{
    internal double Cpu { get; set; }
    internal double? Gpu { get; set; }
    internal ulong? Vram { get; set; }
    internal Native.MemoryStatus Memory { get; set; }
    internal Workload[] Apps { get; set; } = Array.Empty<Workload>();
}
internal sealed class Workload
{
    internal int Id { get; set; }
    internal string Name { get; set; } = "";
    internal string Path { get; set; } = "";
    internal long Start { get; set; }
    internal double Cpu { get; set; }
    internal long Ram { get; set; }
    internal ProcessPriorityClass Priority { get; set; }
    public string Label => $"{Name}   ·   PID {Id}   ·   {Cpu:0.0}% CPU   ·   {Ram / 1048576d:0} MB";
}
internal static class PerformanceLab
{
    [DllImport("kernel32.dll", SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    private static (long idle,long total) Times()
    {
        Native.Require(GetSystemTimes(out long idle, out long kernel, out long user)); return (idle,kernel+user);
    }
    private static Dictionary<int,(long Start,double Time)> ProcessTimes()
    {
        var result = new Dictionary<int,(long,double)>();
        using var self = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcesses())
        using (p)
        {
            try { if (p.SessionId == self.SessionId && p.Id != self.Id) result[p.Id]=(p.StartTime.ToUniversalTime().Ticks,p.TotalProcessorTime.TotalMilliseconds); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        }
        return result;
    }
    private static Dictionary<string,CounterSample> GpuCounters(string category,string counter)
    {
        var result=new Dictionary<string,CounterSample>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var values=new PerformanceCounterCategory(category).ReadCategory();
            var data=values[counter];
            if(data is null)return result;
            foreach(string k in data.Keys) if(data[k] is InstanceData instance)result[k]=instance.Sample;
        }
        catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or System.Security.SecurityException) { }
        return result;
    }
    private static double? GpuBusy(Dictionary<string,CounterSample> first,Dictionary<string,CounterSample> second)
    {
        var engines=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in second)
        {
            int offset=row.Key.IndexOf("_luid_",StringComparison.OrdinalIgnoreCase);
            if(offset<0||!first.TryGetValue(row.Key,out var old))continue;
            double value=CounterSample.Calculate(old,row.Value);
            if(double.IsNaN(value)||double.IsInfinity(value)||value<0)continue;
            string engine=row.Key.Substring(offset);
            engines.TryGetValue(engine,out double sum);engines[engine]=sum+value;
        }
        return engines.Count==0?(double?)null:Math.Min(100,engines.Values.Max());
    }
    internal static PerformanceSample Sample()
    {
        var gpuBefore=GpuCounters("GPU Engine","Utilization Percentage");
        var before = Times(); var proc = ProcessTimes(); var watch = Stopwatch.StartNew();
        Thread.Sleep(700);
        var after = Times(); double elapsed = watch.Elapsed.TotalMilliseconds;
        var rows = new List<Workload>();
        using var self = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcesses())
        using (p)
        {
            try
            {
                if (p.SessionId != self.SessionId || p.Id == self.Id || !proc.TryGetValue(p.Id,out var prior)) continue;
                long start = p.StartTime.ToUniversalTime().Ticks;
                if (prior.Start != start) continue;
                string path = p.MainModule.FileName;
                if (!Catalog.IsGpuPath(path) || !File.Exists(path) || path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\",StringComparison.OrdinalIgnoreCase)) continue;
                rows.Add(new Workload { Id=p.Id, Name=p.ProcessName, Path=path, Start=start, Ram=p.WorkingSet64,
                    Cpu=Math.Max(0,Math.Min(100,(p.TotalProcessorTime.TotalMilliseconds-prior.Time)/elapsed/Environment.ProcessorCount*100)),
                    Priority=p.PriorityClass });
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        }
        var gpuAfter=GpuCounters("GPU Engine","Utilization Percentage");
        var vram=GpuCounters("GPU Adapter Memory","Dedicated Usage");
        return new PerformanceSample { Gpu=GpuBusy(gpuBefore,gpuAfter), Vram=vram.Count==0?(ulong?)null:(ulong)vram.Values.Sum(v=>(decimal)Math.Max(0,v.RawValue)), Cpu=after.total<=before.total?0:Math.Max(0, Math.Min(100,100d*(1-(after.idle-before.idle)/(double)(after.total-before.total)))),
            Memory=Native.Memory(), Apps=rows.OrderByDescending(row=>row.Cpu).ThenByDescending(row=>row.Ram).ToArray() };
    }
    internal static ProcessPriorityClass SetPriority(Workload item, ProcessPriorityClass expected, ProcessPriorityClass target)
    {
        using var self=Process.GetCurrentProcess();
        using var p=Process.GetProcessById(item.Id);
        if (p.Id==self.Id || p.SessionId!=self.SessionId || p.StartTime.ToUniversalTime().Ticks!=item.Start ||
            !string.Equals(p.MainModule.FileName,item.Path,StringComparison.OrdinalIgnoreCase) || p.PriorityClass!=expected)
            throw new InvalidOperationException("The selected process changed. Rescan before applying.");
        if (item.Path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows)+"\\",StringComparison.OrdinalIgnoreCase) ||
            target == ProcessPriorityClass.RealTime || target == ProcessPriorityClass.High)
            throw new InvalidOperationException("System and extreme priority changes are not supported.");
        p.PriorityClass=target;
        if(p.PriorityClass!=target) throw new InvalidOperationException("Windows did not retain the chosen priority.");
        return expected;
    }
    internal static double StorageBenchmark()
    {
        const int size=4*1024*1024;
        var block=new byte[size];new Random(73).NextBytes(block);
        string file=Path.Combine(Path.GetTempPath(),"vyperia-benchmark-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            var watch=Stopwatch.StartNew();
            using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,size,FileOptions.WriteThrough))
            {
                for(int i=0;i<8;i++)output.Write(block,0,size);
                output.Flush(true);
            }
            double result=32/Math.Max(.000001,watch.Elapsed.TotalSeconds);
            if(new FileInfo(file).Length!=32L*1024*1024)throw new IOException("Storage benchmark did not write the expected bytes.");
            return result;
        }
        finally { if(File.Exists(file))File.Delete(file); }
    }

    internal static double[] Benchmark()
    {
        var source=new byte[16*1024*1024]; var dest=new byte[source.Length];
        new Random(41).NextBytes(source);
        using var sha=SHA256.Create(); sha.ComputeHash(source); Buffer.BlockCopy(source,0,dest,0,source.Length);
        var a=new List<double>(); var b=new List<double>();
        for(int sample=0;sample<3;sample++)
        {
            var watch=Stopwatch.StartNew();
            for(int i=0;i<8;i++) sha.ComputeHash(source);
            a.Add(128/Math.Max(.000001,watch.Elapsed.TotalSeconds));
            watch.Restart();
            for(int i=0;i<32;i++) Buffer.BlockCopy(source,0,dest,0,source.Length);
            b.Add(512/Math.Max(.000001,watch.Elapsed.TotalSeconds));
        }
        if(!source.SequenceEqual(dest)) throw new InvalidOperationException("Benchmark validation failed.");
        return new[]{a.OrderBy(x=>x).ElementAt(1),b.OrderBy(x=>x).ElementAt(1)};
    }
}
