using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Vyperia.Optimizer;

[DataContract]
internal sealed class AppResolution
{
    [DataMember] public string Path { get; set; } = "";
    [DataMember] public int Sizing { get; set; }
    [DataMember] public int Width { get; set; } = 1280;
    [DataMember] public int Height { get; set; } = 720;
    [DataMember] public double Percent { get; set; } = 50;
    [DataMember] public bool Center { get; set; }
    [DataMember] public int Engine { get; set; }
    [DataMember] public bool ForceWindowed { get; set; }
    [DataMember] public double? Render { get; set; }
    [DataMember] public int? Fps { get; set; }
    [DataMember(EmitDefaultValue = false)] public bool Pixelated { get; set; }
    [DataMember] public string Arguments { get; set; } = "";

    internal AppResolution Copy() => (AppResolution)MemberwiseClone();

    internal (int Width, int Height)? Size(int screenW, int screenH)
    {
        if (Sizing == 0) return null;
        if (Sizing == 1) return (Width, Height);
        if (screenW < 1 || screenH < 1) throw new InvalidOperationException("Windows did not report a display size.");
        return (Math.Max(1, (int)Math.Round(screenW * Percent / 100, MidpointRounding.AwayFromZero)),
            Math.Max(1, (int)Math.Round(screenH * Percent / 100, MidpointRounding.AwayFromZero)));
    }

    internal string WindowArgs(int screenW, int screenH)
    {
        var options = new List<string>();
        var size = Engine == 0 ? null : Size(screenW, screenH);
        if (Engine == 1)
        {
            if (size is { } pixels) options.Add(FormattableString.Invariant($"-screen-width {pixels.Width} -screen-height {pixels.Height}"));
            if (ForceWindowed) options.Add("-screen-fullscreen 0");
        }
        if (Engine == 2)
        {
            if (size is { } pixels) options.Add(FormattableString.Invariant($"-ResX={pixels.Width} -ResY={pixels.Height}"));
            if (ForceWindowed) options.Add("-windowed");
        }
        if (!string.IsNullOrWhiteSpace(Arguments)) options.Add(Arguments.Trim());
        return string.Join(" ", options);
    }

    internal IReadOnlyList<string> RenderCommands()
    {
        if (Engine != 2 || ResolutionTools.IsRoblox(Path)) return Array.Empty<string>();
        var commands = new List<string>();
        if (Render is double scale)
        {
            commands.Add(FormattableString.Invariant($"r.ScreenPercentage {scale:0.################}"));
            if (Pixelated && scale < 100)
            {
                commands.Add("r.AntiAliasingMethod 0");
                commands.Add("r.PostProcessAAQuality 0");
                commands.Add("r.TemporalAA.Upsampling 0");
                commands.Add("r.Upscale.Quality 0");
            }
        }
        if (Fps is int cap) commands.Add(FormattableString.Invariant($"t.MaxFPS {cap}"));
        return commands;
    }

    internal string RenderArgs()
    {
        var commands = RenderCommands();
        return commands.Count == 0 ? "" : "-ExecCmds=\"" + string.Join(",", commands) + "\"";
    }
}

internal sealed class WindowChoice
{
    internal IntPtr Handle { get; }
    internal uint Pid { get; }
    internal string Path { get; }
    internal string Title { get; }
    internal long Started { get; }

    internal WindowChoice(IntPtr handle, uint pid, string path, string title, long started)
    { Handle = handle; Pid = pid; Path = path; Title = title; Started = started; }

    public override string ToString() => $"{System.IO.Path.GetFileName(Path)} · {Title}";
}

internal static class ResolutionTools
{
    private const uint QueryLimited = 0x1000;
    private const uint SetInfo = 0x0200;
    private const uint PositionFlags = 0x0010 | 0x0004 | 0x4000;
    private const int Style = -16;
    private const int Caption = 0x00C00000;
    private const int ThickFrame = 0x00040000;
    private const int RestoreWindow = 9;
    private const int MonitorDefaultNearest = 2;

    internal static bool IsRoblox(string path) =>
        string.Equals(Path.GetFileName(path), "RobloxPlayerBeta.exe", StringComparison.OrdinalIgnoreCase);

    internal static List<WindowChoice> Windows()
    {
        using var self = Process.GetCurrentProcess();
        var list = new List<WindowChoice>();
        var paths = new Dictionary<uint, (string Path, long Started)>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindow(hwnd, 4) != IntPtr.Zero || hwnd == GetShellWindow()) return true;
            if (DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == (uint)self.Id) return true;
            var title = new StringBuilder(384);
            if (GetWindowText(hwnd, title, title.Capacity) == 0) return true;
            if (!paths.TryGetValue(pid, out var app)) paths[pid] = app = ProcessIdentity(pid);
            if (app.Path.Length > 0 && Catalog.IsGpuPath(app.Path) &&
                !string.Equals(System.IO.Path.GetFileName(app.Path), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                list.Add(new WindowChoice(hwnd, pid, app.Path, title.ToString(), app.Started));
            return true;
        }, IntPtr.Zero);
        return list.OrderBy(win => System.IO.Path.GetFileName(win.Path), StringComparer.OrdinalIgnoreCase)
            .ThenBy(win => win.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static (string Path, long Started) ProcessIdentity(uint pid)
    {
        using var process = OpenProcess(QueryLimited, false, pid);
        if (process.IsInvalid || !GetProcessTimes(process, out long started, out _, out _, out _)) return ("", 0);
        var path = new StringBuilder(32768);
        int len = path.Capacity;
        return QueryFullProcessImageName(process, 0, path, ref len) ? (path.ToString(), started) : ("", 0);
    }

    internal static bool IsCurrent(WindowChoice win)
    {
        GetWindowThreadProcessId(win.Handle, out uint pid);
        if (pid != win.Pid || !IsWindowVisible(win.Handle)) return false;
        var app = ProcessIdentity(pid);
        return app.Started == win.Started && string.Equals(app.Path, win.Path, StringComparison.OrdinalIgnoreCase);
    }

    internal static (int Width, int Height) DisplaySize(WindowChoice? win, IntPtr fallback)
    {
        var mon = Monitor(win?.Handle ?? fallback);
        return (mon.Screen.Width, mon.Screen.Height);
    }

    internal static (int Width, int Height) ClientSize(WindowChoice win)
    {
        Rect client = Client(win.Handle);
        return (client.Width, client.Height);
    }

    internal static (int Width, int Height)? CurrentClientSize(WindowChoice win)
    {
        if (!IsCurrent(win) || !TryClient(win.Handle, out Rect rect) || rect.Width < 1 || rect.Height < 1) return null;
        return (rect.Width, rect.Height);
    }

    internal static Placement ReadPlacement(WindowChoice win)
    {
        RequireWindow(win);
        var data = new Placement { Length = Marshal.SizeOf(typeof(Placement)) };
        Require(GetWindowPlacement(win.Handle, ref data));
        return data;
    }

    internal static (int Width, int Height) Resize(WindowChoice win, int width, int height, bool center)
    {
        RequireWindow(win);
        if (width < 1 || height < 1 || width > 16384 || height > 16384)
            throw new ArgumentException("Enter dimensions between 1 and 16384 pixels.");
        IntPtr hwnd = win.Handle;
        var mon = Monitor(hwnd);
        Require(GetWindowRect(hwnd, out Rect outer));
        int style = GetWindowLong(hwnd, Style);
        if ((style & (Caption | ThickFrame)) == 0 && outer.Width >= mon.Screen.Width && outer.Height >= mon.Screen.Height)
            throw new InvalidOperationException("Switch the app to windowed mode or use its launch settings first.");
        if (IsIconic(hwnd) || IsZoomed(hwnd))
        {
            Require(ShowWindowAsync(hwnd, RestoreWindow));
            for (int attempt = 0; attempt < 20 && (IsIconic(hwnd) || IsZoomed(hwnd)); attempt++) Thread.Sleep(25);
            if (IsIconic(hwnd) || IsZoomed(hwnd)) throw new InvalidOperationException("Windows could not restore the selected window.");
        }
        Require(GetWindowRect(hwnd, out outer));
        Rect client = Client(hwnd);
        int w = width + Math.Max(0, outer.Width - client.Width);
        int h = height + Math.Max(0, outer.Height - client.Height);
        int x = center ? mon.Work.Left + Math.Max(0, mon.Work.Width - w) / 2 : outer.Left;
        int y = center ? mon.Work.Top + Math.Max(0, mon.Work.Height - h) / 2 : outer.Top;
        RequireWindow(win);
        Require(SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, PositionFlags));
        for (int attempt = 0; attempt < 16; attempt++)
        {
            var size = ClientSize(win);
            if (size.Width == width && size.Height == height) return size;
            Thread.Sleep(25);
        }
        return ClientSize(win);
    }

    internal static void Restore(WindowChoice win, Placement data)
    {
        RequireWindow(win);
        data.Flags |= 4;
        Require(SetWindowPlacement(win.Handle, ref data));
    }

    internal static int Priority(WindowChoice win)
    {
        RequireWindow(win);
        using var process = OpenProcess(QueryLimited, false, win.Pid);
        if (process.IsInvalid) throw new Win32Exception();
        int value = GetPriorityClass(process);
        if (value == 0) throw new Win32Exception();
        return value;
    }

    internal static void SetPriority(WindowChoice win, int value)
    {
        RequireWindow(win);
        using var process = OpenProcess(SetInfo | QueryLimited, false, win.Pid);
        if (process.IsInvalid) throw new Win32Exception();
        Require(GetProcessTimes(process, out long started, out _, out _, out _));
        if (started != win.Started) throw new InvalidOperationException("The selected process has restarted.");
        Require(SetPriorityClass(process, value));
    }

    internal static uint Launch(string path, string args)
    {
        if (!Catalog.IsGpuPath(path) || !File.Exists(path)) throw new FileNotFoundException("Choose an existing executable.", path);
        if (args.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0 || args.Length > 4096)
            throw new ArgumentException("Enter launch arguments on one line, with at most 4096 characters.");
        using var process = Process.Start(new ProcessStartInfo(path, args)
        { WorkingDirectory = Path.GetDirectoryName(path), UseShellExecute = true });
        return process is null ? 0 : (uint)process.Id;
    }

    internal static WindowChoice? WaitForWindow(string path, uint pid)
    {
        if (pid == 0) return null;
        var wait = Stopwatch.StartNew();
        do
        {
            var win = Windows().FirstOrDefault(row => row.Pid == pid && string.Equals(row.Path, path, StringComparison.OrdinalIgnoreCase));
            if (win is not null && !IsHungAppWindow(win.Handle)) return win;
            Thread.Sleep(200);
        } while (wait.Elapsed < TimeSpan.FromSeconds(6));
        return null;
    }

    private static Rect Client(IntPtr hwnd)
    {
        Require(TryClient(hwnd, out Rect rect));
        return rect;
    }

    private static bool TryClient(IntPtr hwnd, out Rect rect)
    {
        if (!GetClientRect(hwnd, out rect)) return false;
        MapWindowPoints(hwnd, IntPtr.Zero, ref rect, 2);
        return true;
    }

    private static MonInfo Monitor(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultNearest);
        var info = new MonInfo { Length = Marshal.SizeOf(typeof(MonInfo)) };
        Require(GetMonitorInfo(monitor, ref info));
        return info;
    }

    private static void RequireWindow(WindowChoice win)
    {
        if (!IsCurrent(win)) throw new InvalidOperationException("That window closed. Refresh and select it again.");
        if (IsHungAppWindow(win.Handle)) throw new InvalidOperationException("The selected app is not responding.");
    }

    private static void Require(bool ok) { if (!ok) throw new Win32Exception(); }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        internal int Left, Top, Right, Bottom;
        internal int Width => Right - Left;
        internal int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Placement { internal int Length, Flags, Show, MinX, MinY, MaxX, MaxY; internal Rect Normal; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonInfo { internal int Length; internal Rect Screen, Work; internal int Flags; }

    private delegate bool WindowCallback(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr data);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern int MapWindowPoints(IntPtr from, IntPtr to, ref Rect rect, uint count);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowPlacement(IntPtr hwnd, ref Placement data);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPlacement(IntPtr hwnd, ref Placement data);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonInfo data);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern int GetPriorityClass(SafeProcessHandle process);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetPriorityClass(SafeProcessHandle process, int value);
}
