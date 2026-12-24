using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Shell;

namespace Vyperia.Optimizer;

internal static class DesktopIntegration
{
    internal const string AppId = "Vyperia.Optimizer";
    internal static string Executable => typeof(DesktopIntegration).Assembly.Location;
    internal static string Version => FileVersionInfo.GetVersionInfo(typeof(DesktopIntegration).Assembly.Location).ProductVersion.Split('+')[0];
    internal static Version Build => typeof(DesktopIntegration).Assembly.GetName().Version;

    internal static string PipeName
    {
        get
        {
            using var id = WindowsIdentity.GetCurrent();
            return "VyperiaOptimizer-" + id.User.Value + "-" + Process.GetCurrentProcess().SessionId;
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int id);

    internal static void RegisterJumpList()
    {
        SetCurrentProcessExplicitAppUserModelID(AppId);
        var list = new JumpList();
        AddTask(list, "Open Vyperia Optimizer", "--show", "Open the main window");
        AddTask(list, "Performance lab", "--performance", "Sample resources and review native power policies");
        AddTask(list, "Review gaming preset", "--gaming", "Review changes for the gaming preset");
        AddTask(list, "Manage power plans", "--power", "Open Windows power plans and power modes");
        AddTask(list, "App resolution", "--resolution", "Resize running windows or use saved game launch options");
        AddTask(list, "Debloat Windows", "--debloat", "Review optional apps and components");
        AddTask(list, "Open Cleaner", "--cleaner", "Preview files before removing them");
        AddTask(list, "Hardware report", "--hardware", "View and export system information");
        AddTask(list, "Check for updates", "--updates", "Check GitHub for a newer release");
        try { JumpList.SetJumpList(Application.Current, list); }
        catch (Exception error) when (error is InvalidOperationException or COMException)
        {
            Trace.TraceWarning("Windows could not register the taskbar menu: {0}", error.Message);
        }
    }

    private static void AddTask(JumpList list, string title, string arg, string desc) =>
        list.JumpItems.Add(new JumpTask
        {
            Title = title, Arguments = arg, ApplicationPath = Executable, IconResourcePath = Executable,
            Description = desc, WorkingDirectory = Path.GetDirectoryName(Executable)
        });

    private static readonly string[] Actions = { "--show", "--performance", "--power", "--resolution", "--debloat", "--gaming", "--cleaner", "--hardware", "--updates", "--startup" };

    internal static string ActionFor(string[] args) => Actions.FirstOrDefault(args.Contains) ?? "--show";

    internal static bool Forward(string action)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            pipe.Connect(1500);
            return HandOff(pipe, action).GetAwaiter().GetResult();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or TimeoutException)
        {
            Trace.TraceWarning("Could not reach the existing Vyperia window: {0}", error.Message);
            return false;
        }
    }

    private static async Task<bool> HandOff(Stream pipe, string action)
    {
        await Write(pipe, action).ConfigureAwait(false);
        if (!int.TryParse(await Read(pipe).ConfigureAwait(false), out var pid)) return false;
        AllowSetForegroundWindow(pid);
        await Write(pipe, "show").ConfigureAwait(false);
        return true;
    }

    private static Task Write(Stream stream, string line)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(line + "\n");
        return stream.WriteAsync(bytes, 0, bytes.Length);
    }

    private static async Task<string?> Read(Stream stream)
    {
        var bytes = new byte[48];
        var deadline = Task.Delay(1400);
        for (int i = 0; i < bytes.Length; i++)
        {
            var op = stream.ReadAsync(bytes, i, 1);
            if (await Task.WhenAny(op, deadline).ConfigureAwait(false) != op)
            {
                _ = op.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                throw new TimeoutException();
            }
            if (await op.ConfigureAwait(false) == 0) return null;
            if (bytes[i] == '\n') return Encoding.ASCII.GetString(bytes, 0, i);
        }
        return null;
    }

    internal static async Task<string?> Receive(NamedPipeServerStream pipe, string pid)
    {
        await pipe.WaitForConnectionAsync().ConfigureAwait(false);
        string? action = await Read(pipe).ConfigureAwait(false);
        if (action is null || !Actions.Contains(action)) return null;
        await Write(pipe, pid).ConfigureAwait(false);
        return await Read(pipe).ConfigureAwait(false) == "show" ? action : null;
    }
}
