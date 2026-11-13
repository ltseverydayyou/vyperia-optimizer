using System;
using System.Linq;
using System.Threading.Tasks;

namespace Vyperia.Optimizer;

internal static class RegistryRepair
{
    private const string Policies = @"Software\Microsoft\Windows\CurrentVersion\Policies\";
    internal static readonly (string Name, string Description, Setting[] Parts)[] Items =
    {
        Item("taskmgr", "Task Manager", "Remove the policy that blocks Task Manager.", Policies + "System", "DisableTaskMgr"),
        Item("cmd", "Command Prompt", "Allow Command Prompt and batch files to run.", @"Software\Policies\Microsoft\Windows\System", "DisableCMD"),
        Item("control", "Control Panel and Settings", "Restore Control Panel and Windows Settings.", Policies + "Explorer", "NoControlPanel"),
        Item("folders", "Folder Options", "Restore the File Explorer Folder Options dialog.", Policies + "Explorer", "NoFolderOptions"),
        Item("run", "Run dialog", "Restore access to Win+R.", Policies + "Explorer", "NoRun"),
        Item("context", "Explorer context menus", "Restore File Explorer and desktop right-click menus.", Policies + "Explorer", "NoViewContextMenu"),
        Item("regedit", "Registry Editor", "Allow Registry Editor to open.", Policies + "System", "DisableRegistryTools")
    };

    private static (string, string, Setting[]) Item(string id, string title, string desc, string path, string key) =>
        (title, desc, new Setting[] { new UserRegistry("repair:" + id + ":user", title + " (current user)", path, key),
            new MachineRegistry("repair:" + id + ":machine", title + " (all users)", path, key) });

    internal static Setting? Resolve(string id) => id.StartsWith("repair:", StringComparison.Ordinal)
        ? Items.SelectMany(item => item.Parts).FirstOrDefault(item => item.Id == id) : null;

    internal static Task RestartExplorer() => WindowsTools.RunScript(@"
$session = [System.Diagnostics.Process]::GetCurrentProcess().SessionId
Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -eq $session | Stop-Process -Force
Start-Process (Join-Path $env:windir 'explorer.exe')");
}
