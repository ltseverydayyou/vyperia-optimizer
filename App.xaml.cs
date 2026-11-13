using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Vyperia.Optimizer;

public partial class App : Application
{
    private Mutex? singleton;
    private bool ownsMutex;
    private NamedPipeServerStream? server;
    private bool ending;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User;
        singleton = new Mutex(false, @"Global\VyperiaOptimizer-" + user.Value);
        bool handoff = e.Args.Contains("--admin-handoff");
        string action = DesktopIntegration.ActionFor(e.Args);
        try { ownsMutex = singleton.WaitOne(handoff ? TimeSpan.FromSeconds(8) : TimeSpan.Zero); }
        catch (AbandonedMutexException) { ownsMutex = true; }
        if (!ownsMutex)
        {
            if (action != "--startup" && !DesktopIntegration.Forward(action))
                MessageBox.Show("Vyperia Optimizer is already open for this Windows account.", "Vyperia Optimizer");
            Shutdown();
            return;
        }

        DesktopIntegration.RegisterJumpList();
        var window = new MainWindow();
        window.EnableDesktop();
        window.SetInitialPage(e.Args);
        MainWindow = window;
        _ = Listen(window, user);
        _ = window.StartDesktop();
    }

    private async Task Listen(MainWindow window, SecurityIdentifier user)
    {
        var rights = new PipeSecurity();
        rights.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        string pid = System.Diagnostics.Process.GetCurrentProcess().Id.ToString();
        while (!ending)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(DesktopIntegration.PipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 256, 256, rights);
                server = pipe;
                string? action = await DesktopIntegration.Receive(pipe, pid);
                server = null;
                if (action is not null && !ending) window.HandleShellAction(action);
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException or UnauthorizedAccessException or TimeoutException)
            {
                server = null;
                if (ending) return;
                await Task.Delay(100);
            }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ending = true;
        server?.Dispose();
        if (ownsMutex) singleton?.ReleaseMutex();
        singleton?.Dispose();
        base.OnExit(e);
    }
}
