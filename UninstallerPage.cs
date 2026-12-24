using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private ProgramLeftover[] leftovers = Array.Empty<ProgramLeftover>();
    private readonly HashSet<string> cleanupPicks = new(StringComparer.OrdinalIgnoreCase);
    private bool cleanupScanned, cleanupAllowed, quietUninstall;
    private string uninstallNote = "", uninstallBackup = "";
    private ForcePreview? forceReview;

    private void BeginUninstaller(DesktopProgram app)
    {
        uninstallApp = app;
        cleanupScanned = cleanupAllowed = quietUninstall = false;
        cleanupPicks.Clear();
        leftovers = Array.Empty<ProgramLeftover>();
        uninstallNote = uninstallBackup = "";
        forceReview = null;
        Scroll.ScrollToTop();
        Render();
    }

    private void ShowUninstaller()
    {
        var app = uninstallApp!;
        var back = ButtonOf("← Desktop programs", () => { uninstallApp = null; Render(); Scroll.ScrollToTop(); }, "Quiet");
        Page.Children.Add(back);
        SectionTitle("Vyperia Uninstaller");
        DebloatRow(Page, app.Name, app.Publisher + "  " + app.Version, app.Scope, null, app.Location, icon: DesktopIcon(app), fallback: "box");
        var panel = new StackPanel();
        panel.Children.Add(Text("1. Remove the program", 17, bold: true));
        panel.Children.Add(Body("Use the registered uninstall engine to remove components correctly. Vyperia monitors completion, then scans for leftovers."));
        var run = ButtonOf("Uninstall and scan", () => _ = RunProgramRemoval(app), "Primary");
        run.IsEnabled = !app.Protected && !cleanupAllowed && !IsKept(app.Id);
        var silent = PreferenceToggle("Use silent uninstall when supported", quietUninstall, value => quietUninstall = value);
        silent.IsEnabled = run.IsEnabled && (!string.IsNullOrWhiteSpace(app.Quiet) || app.Command.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0);
        panel.Children.Add(silent);
        var scanButton = ButtonOf("Scan leftovers only", () => _ = ScanProgramLeftovers(app));
        var stale = ButtonOf("Remove orphaned entry", () => _ = RemoveStaleProgram(app));
        stale.IsEnabled = !cleanupAllowed && !IsKept(app.Id) && ProgramCleanup.CanRemoveStale(app);
        var force=ButtonOf("Force Uninstall…",()=>_ = PreviewForce(app));
        force.IsEnabled=!cleanupAllowed&&!IsKept(app.Id)&&!app.NoRemove;
        panel.Children.Add(Buttons(run, scanButton, stale,force));
        if(forceReview is ForcePreview preview)
        {
            panel.Children.Add(Body(preview.Allowed
                ? "Force Uninstall bypasses the vendor, quarantines the exclusive install directory and backs up the exact registration and owned startup entries. Shared/system components are never guessed."
                : "Force Uninstall unavailable: "+preview.Blocked));
            if(preview.Allowed)
            {
                panel.Children.Add(Text("Install folder: "+preview.Folder,12,"Muted"));
                panel.Children.Add(Body($"{preview.Files:N0} files · {preview.Bytes/1048576d:N1} MiB to quarantine (not immediately freed)."));
                foreach(var startup in preview.Startup)panel.Children.Add(Text("Startup: "+startup.Name+" · "+startup.Source,12,"Muted"));
                panel.Children.Add(ButtonOf("Review force removal",()=>_ = ForceProgramRemoval(app,preview),"Primary"));
            }
        }
        if (uninstallNote.Length != 0) panel.Children.Add(Body(uninstallNote));
        Full(panel);

        SectionTitle("2. Review leftover files and registry");
        if (!cleanupScanned)
        {
            Notice("Scan to find program-specific folders and registry keys. Shared publisher directories and other installed products are excluded.");
            return;
        }
        if (!cleanupAllowed)
            Notice("Preview only: Windows still registers this program. Cleanup is blocked until removal is verified.", "Muted");
        if (leftovers.Length == 0) Notice("No eligible leftovers found. This does not guarantee that every program artifact has been removed.");
        var list = new StackPanel();
        var summary = Text("", 12, "Muted");
        summary.VerticalAlignment = VerticalAlignment.Center;
        var select = ButtonOf("Select all", null);
        var clear = ButtonOf("Clear", null);
        var clean = ButtonOf("Clean selected", () => _ = CleanProgramLeftovers(app), "Primary");
        Full(Split(summary, Buttons(select, clear, clean)));
        Page.Children.Add(list);
        select.Click += (_, _) => { foreach (var row in leftovers) cleanupPicks.Add(row.Id); Draw(); };
        clear.Click += (_, _) => { cleanupPicks.Clear(); Draw(); };
        if (uninstallBackup.Length != 0)
            Full(Split(Body("Recovery backup: " + uninstallBackup), Buttons(ButtonOf("Open backup", () => Open(uninstallBackup)), ButtonOf("Permanently delete backup", () => _ = PurgeProgramBackup()))));
        Draw();

        void Draw()
        {
            list.Children.Clear();
            Update();
            foreach (var row in leftovers)
            {
                var pick = DebloatCheck(row.Label, cleanupPicks.Contains(row.Id), value =>
                {
                    if (value) cleanupPicks.Add(row.Id); else cleanupPicks.Remove(row.Id);
                    Update();
                }, "Clean");
                pick.IsEnabled = cleanupAllowed && !IsKept(app.Id);
                DebloatRow(list, row.Kind, row.Label, row.Reason, pick, row.Label, fallback: row.Kind == "Registry" ? "sliders" : "box");
            }
        }

        void Update()
        {
            summary.Text = $"{cleanupPicks.Count} selected · {leftovers.Length} candidates";
            select.IsEnabled = cleanupAllowed && leftovers.Length > 0 && !IsKept(app.Id);
            clear.IsEnabled = cleanupPicks.Count > 0;
            clean.IsEnabled = cleanupAllowed && cleanupPicks.Count > 0 && !IsKept(app.Id);
        }
    }

    private Task RunProgramRemoval(DesktopProgram app)
    {
        if (IsKept(app.Id) || app.Protected || !Confirm("Uninstall " + app.Name + "?",
            "Vyperia will run the program's registered uninstall engine. The program may remove its own data. Remaining files and registry keys will be reviewed separately.",
            new[] { app.Name }, "Uninstall", "box")) return Task.CompletedTask;
        return Run(async () =>
        {
            int code;
            try { code = await DesktopPrograms.Launch(app, quietUninstall); }
            catch(System.ComponentModel.Win32Exception ex) when(ex.NativeErrorCode==1223) { return "Uninstall cancelled. No cleanup was performed."; }
            cleanupAllowed = !await Task.Run(() => ProgramCleanup.StillInstalled(app));
            if (!cleanupAllowed && (code == 0 || code == 1605 || code == 3010 || code == 1641))
            {
                for (int i = 0; i < 30 && !cleanupAllowed; i++)
                {
                    await Task.Delay(1000);
                    cleanupAllowed = !await Task.Run(() => ProgramCleanup.StillInstalled(app));
                }
            }
            forceReview=null;
            uninstallNote = cleanupAllowed ? "Windows no longer registers this product. Exit code: " + code + "."
                : "Uninstaller exited with code " + code + ". Windows still registers this product; complete any remaining prompts or reboot, then scan again.";
            await ReadLeftovers(app);
            desktopApps = await Task.Run(DesktopPrograms.Scan);
            return uninstallNote + " " + leftovers.Length + " leftover candidates.";
        }, "Uninstalling and checking remaining data…");
    }

    private Task PreviewForce(DesktopProgram app) => Run(async () =>
    {
        forceReview=await Task.Run(()=>ProgramCleanup.PreviewForce(app));
        return forceReview.Allowed?"Force Uninstall preview ready":"Force Uninstall unavailable: "+forceReview.Blocked;
    },"Verifying install ownership, running processes, startup, services and tasks…");

    private Task ForceProgramRemoval(DesktopProgram app, ForcePreview preview)
    {
        if(IsKept(app.Id)||!preview.Allowed||
            !Confirm("Force Uninstall "+app.Name+"?",
                "This bypasses the program's uninstaller. The listed install folder is moved to Recovery, the registered entry is exported then removed, and listed startup entries are backed up. App data inside the folder may be affected. Other leftovers are reviewed separately; no disk space is freed until you choose to purge the backup.",
                new[]{preview.Folder!,"Registration: "+app.Name}.Concat(preview.Startup.Select(row=>"Startup: "+row.Name+" · "+row.Source)),
                "Force Uninstall","box"))return Task.CompletedTask;
        return Run(async()=>
        {
            uninstallBackup=await Task.Run(()=>ProgramCleanup.ForceRemove(app,preview));
            forceReview=null;
            cleanupAllowed=!await Task.Run(()=>ProgramCleanup.StillInstalled(app));
            await ReadLeftovers(app);
            desktopApps=await Task.Run(DesktopPrograms.Scan);
            uninstallNote=cleanupAllowed?"Force removal verified. Recovery backup retained; review remaining candidates.":"Registration still present; cleanup blocked.";
            return uninstallNote;
        },"Quarantining verified install and backing up registration…");
    }

    private Task ScanProgramLeftovers(DesktopProgram app) => Run(async () =>
    {
        cleanupAllowed = !await Task.Run(() => ProgramCleanup.StillInstalled(app));
        await ReadLeftovers(app);
        uninstallNote = cleanupAllowed ? "Removal verified." : "Program is still registered; scan is a preview only.";
        return leftovers.Length + " leftover candidates found";
    }, "Scanning program-specific leftovers…");

    private async Task ReadLeftovers(DesktopProgram app)
    {
        leftovers = await Task.Run(() => ProgramCleanup.Scan(app));
        cleanupPicks.Clear();
        cleanupScanned = true;
    }

    private Task RemoveStaleProgram(DesktopProgram app)
    {
        if (IsKept(app.Id) || !ProgramCleanup.CanRemoveStale(app) ||
            !Confirm("Remove orphaned registration?", "The registered installation directory and executable are missing. Back up the stale non-MSI registration and remove it from Windows' installed program list, then scan for leftovers.", new[] { app.Name }, "Remove orphaned entry", "box")) return Task.CompletedTask;
        return Run(async () =>
        {
            uninstallBackup = await Task.Run(() => ProgramCleanup.RemoveStale(app));
            cleanupAllowed = !await Task.Run(() => ProgramCleanup.StillInstalled(app));
            await ReadLeftovers(app);
            desktopApps = await Task.Run(DesktopPrograms.Scan);
            uninstallNote = "Orphaned registration removed; backup saved.";
            return uninstallNote;
        }, "Backing up orphaned registration…");
    }

    private Task PurgeProgramBackup()
    {
        string path = uninstallBackup;
        if (path.Length == 0 || !Confirm("Permanently delete this backup?", "The quarantined files and registry exports will be permanently deleted. This frees disk space but you will no longer be able to recover these items from this backup.", new[] { path }, "Delete permanently", "disk")) return Task.CompletedTask;
        return Run(async () =>
        {
            await Task.Run(() => ProgramCleanup.PurgeBackup(path));
            uninstallBackup = "";
            return "Uninstaller backup permanently deleted";
        }, "Deleting reviewed backup…");
    }

    private Task CleanProgramLeftovers(DesktopProgram app)
    {
        var picks = leftovers.Where(row => cleanupPicks.Contains(row.Id)).ToArray();
        if (!cleanupAllowed || IsKept(app.Id) || picks.Length == 0 ||
            !Confirm("Clean selected leftovers?", "Selected folders are moved into Vyperia's recovery backup. Registry keys are exported before removal. Review carefully: program settings and personal app data may be included.",
                picks.Select(row => row.Label), "Clean selected", "disk")) return Task.CompletedTask;
        return Run(async () =>
        {
            var result = await Task.Run(() => ProgramCleanup.Clean(app, picks));
            uninstallBackup = result.Folder;
            await ReadLeftovers(app);
            string summary = result.Moved.Length + " cleaned · " + result.Errors.Length + " skipped";
            if (result.Errors.Length > 0) Confirm("Cleanup results", summary, result.Errors, "Close", "box", single: true);
            return summary + await LogAndRead("Cleaned program leftovers", app.Name + " · " + summary);
        }, "Backing up and cleaning selected leftovers…");
    }
}
