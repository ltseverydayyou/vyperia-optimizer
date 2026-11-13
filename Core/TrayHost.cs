using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Vyperia.Optimizer;

internal sealed class TrayHost : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private readonly Icon art;

    internal TrayHost(Dispatcher dispatcher, Action show, Action menu)
    {
        using var embedded = new Icon(System.Windows.Application.GetResourceStream(new Uri("Assets/Vyperia.ico", UriKind.Relative)).Stream);
        art = new Icon(embedded, 32, 32);
        icon = new Forms.NotifyIcon { Icon = art, Text = "Vyperia Optimizer" };
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) dispatcher.BeginInvoke(show);
            if (e.Button == Forms.MouseButtons.Right) dispatcher.BeginInvoke(menu);
        };
        icon.BalloonTipClicked += (_, _) => dispatcher.BeginInvoke(show);
    }

    internal bool Visible { get => icon.Visible; set => icon.Visible = value; }

    internal void Notify(string message)
    {
        if (icon.Visible) icon.ShowBalloonTip(4500, "Vyperia Optimizer", message, Forms.ToolTipIcon.Info);
    }

    [DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(IntPtr hwnd);

    internal void DisposeIcon()
    {
        icon.Visible = false;
        icon.Dispose();
        art.Dispose();
    }

    public void Dispose() => DisposeIcon();
}
