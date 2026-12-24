using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Vyperia.Optimizer;

internal sealed class PlanTemplate
{
    internal PlanTemplate(string name, string source, string copy) : this(name, new Guid(source), new Guid(copy)) { }
    private PlanTemplate(string name, Guid source, Guid copy) { Name = name; Source = source; Copy = copy; }

    public string Name { get; }
    internal Guid Source { get; }
    internal Guid Copy { get; }
    public override string ToString() => Name;
}

internal sealed class ModeSetting : Setting
{
    private readonly bool plugged;

    internal ModeSetting(bool plugged) : base(plugged ? "power-mode-ac" : "power-mode-dc",
        plugged ? "Plugged-in power mode" : "Battery power mode") => this.plugged = plugged;

    public override SavedValue Read() => SavedValue.Plan(PowerControls.ReadMode(plugged));

    public override void Write(SavedValue value) => PowerControls.WriteMode(plugged, value.AsPlan());
}

internal sealed class TimeoutSetting : Setting
{
    private readonly Guid plan;
    private readonly bool screen;
    private readonly bool plugged;

    internal TimeoutSetting(Guid plan, bool screen, bool plugged)
        : base($"power:{plan:D}:{(screen ? "screen" : "sleep")}:{(plugged ? "ac" : "dc")}",
            $"{(screen ? "Screen off" : "Sleep")} · {(plugged ? "Plugged in" : "On battery")} · {Native.PowerName(plan)}")
    {
        this.plan = plan;
        this.screen = screen;
        this.plugged = plugged;
    }

    public override SavedValue Read() => SavedValue.Text(PowerControls.ReadTimeout(plan, screen, plugged).ToString(CultureInfo.InvariantCulture), false);

    public override void Write(SavedValue value)
    {
        if (value.Kind != "string" || !uint.TryParse(value.Data, NumberStyles.None, CultureInfo.InvariantCulture, out uint seconds))
            throw new InvalidOperationException("Invalid power-plan timeout.");
        PowerControls.WriteTimeout(plan, screen, plugged, seconds);
    }

    internal static Setting? Resolve(string id)
    {
        string[] parts = id.Split(':');
        if (parts.Length != 4 || !Guid.TryParseExact(parts[1], "D", out Guid plan) ||
            parts[2] is not ("screen" or "sleep") || parts[3] is not ("ac" or "dc")) return null;
        return new TimeoutSetting(plan, parts[2] == "screen", parts[3] == "ac");
    }
}

internal static class PowerControls
{
    internal static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    internal static readonly ModeSetting PluggedMode = new(true);
    internal static readonly ModeSetting BatteryMode = new(false);

    internal static readonly PlanTemplate[] Templates =
    {
        new("Balanced", "381b4222-f694-41f0-9685-ff5bb260df2e", "7b9d6747-edc6-4c0e-8691-10c607405a4f"),
        new("Power Saver", "a1841308-3541-4fab-bc81-f71556f20b4a", "845fc4b3-7c75-476d-97e8-f2ce05532b65"),
        new("High Performance", "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", "0df0c5bd-1451-4d82-8c18-326761da2114"),
        new("Ultimate Performance", "e9a42b02-d5df-448d-aa00-03f14749eb61", "11a07655-d07f-4db4-a01e-d2c73006a060")
    };

    internal static readonly PowerPlan[] Modes =
    {
        new(new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a"), "Best power efficiency"),
        new(Guid.Empty, "Balanced"),
        new(new Guid("ded574b5-45a0-4f42-8737-46345c09c238"), "Best performance")
    };

    private static readonly Guid VideoGroup = new("7516b95f-f776-4464-8c53-06167f40cc99");
    private static readonly Guid VideoIdle = new("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e");
    private static readonly Guid SleepGroup = new("238c9fa8-0aad-41ed-83f4-97be242c8f20");
    private static readonly Guid SleepIdle = new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetUserConfiguredACPowerMode(out Guid mode);
    [DllImport("powrprof.dll")]
    private static extern uint PowerGetUserConfiguredDCPowerMode(out Guid mode);
    [DllImport("powrprof.dll")]
    private static extern uint PowerSetUserConfiguredACPowerMode(ref Guid mode);
    [DllImport("powrprof.dll")]
    private static extern uint PowerSetUserConfiguredDCPowerMode(ref Guid mode);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")]
    private static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, out uint value);
    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, uint value);
    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid setting, uint value);

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte Ac, Battery, Percent, Saver;
        public uint Life, FullLife;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    internal static (int Percent,bool Plugged,bool Charging)? BatterySnapshot()
    {
        if(!GetSystemPowerStatus(out var status)||status.Battery==255||(status.Battery&128)!=0||status.Percent>100)return null;
        return (status.Percent,status.Ac==1,(status.Battery&8)!=0);
    }

    internal static bool HasBattery => GetSystemPowerStatus(out var status) && status.Battery != 255 && (status.Battery & 128) == 0;

    internal static Guid ReadMode(bool ac)
    {
        Native.Require(ac ? PowerGetUserConfiguredACPowerMode(out Guid mode) : PowerGetUserConfiguredDCPowerMode(out mode));
        return mode;
    }

    internal static void WriteMode(bool ac, Guid mode) =>
        Native.Require(ac ? PowerSetUserConfiguredACPowerMode(ref mode) : PowerSetUserConfiguredDCPowerMode(ref mode));

    internal static uint ReadTimeout(Guid plan, bool screen, bool ac)
    {
        Guid group = screen ? VideoGroup : SleepGroup;
        Guid setting = screen ? VideoIdle : SleepIdle;
        Native.Require(ac ? PowerReadACValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, out uint value)
            : PowerReadDCValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, out value));
        return value;
    }

    internal static void WriteTimeout(Guid plan, bool screen, bool ac, uint value)
    {
        Guid group = screen ? VideoGroup : SleepGroup;
        Guid setting = screen ? VideoIdle : SleepIdle;
        uint prior = ReadTimeout(plan, screen, ac);
        Native.Require(ac ? PowerWriteACValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, value)
            : PowerWriteDCValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, value));
        try
        {
            if (Native.ActivePlan() == plan) Native.Require(Native.PowerSetActiveScheme(IntPtr.Zero, ref plan));
        }
        catch
        {
            if (ReadTimeout(plan, screen, ac) == value)
            {
                uint restored = ac ? PowerWriteACValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, prior)
                    : PowerWriteDCValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, prior);
                if (restored != 0) System.Diagnostics.Trace.TraceWarning("Could not roll back the power-plan timeout: {0}", restored);
            }
            throw;
        }
    }
}
