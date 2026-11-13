using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private readonly HashSet<CleanCategory> cleanGroups = new();
    private readonly HashSet<CleanFile> cleanFiles = new();
    private CleanScan? cleanScan;
    private bool cleanBin;
    private int cleanIndex;

    private void ShowCleaner()
    {
        Heading("Cleaner", "Preview files by category and choose what to remove.");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(252) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var categories = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
        var preview = new StackPanel();
        Grid.SetColumn(preview, 1);
        grid.Children.Add(categories);
        grid.Children.Add(preview);
        Page.Children.Add(grid);
        var summary = Text("", 17, bold: true);
        var clean = ButtonOf("Clean selected", () => _ = CleanSelected(), "Primary");
        var analyze = ButtonOf("Analyze", () => _ = Analyze(), "Primary");
        var top = new StackPanel();
        top.Children.Add(summary);
        top.Children.Add(Buttons(analyze, clean, ButtonOf("Disk Cleanup", () => Open(WindowsTools.SystemExe("cleanmgr.exe"))),
            ButtonOf("Storage Sense", () => Open("ms-settings:storagepolicies"))));
        preview.Children.Add(Shell(top));
        var result = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        preview.Children.Add(result);

        foreach (var group in Cleaner.Categories.GroupBy(cat => cat.Group))
        {
            var box = new StackPanel();
            box.Children.Add(Text(group.Key, 14, bold: true));
            foreach (var cat in group)
            {
                var check = PreferenceToggle(cat.Name, cleanGroups.Contains(cat), chosen =>
                {
                    if (chosen) cleanGroups.Add(cat);
                    else cleanGroups.Remove(cat);
                    cleanScan = null;
                    cleanIndex = 0;
                    cleanFiles.Clear();
                    cleanBin = false;
                    Draw();
                });
                check.IsEnabled = !cat.Admin || admin;
                if (cat.Personal) check.ToolTip = "Close the browser before analyzing this category. Deletion may sync across devices.";
                if (cat.Admin && !admin) check.ToolTip = "Requires administrator access";
                box.Children.Add(check);
            }
            if (group.Key == "Mozilla Firefox") box.Children.Add(ButtonOf("Firefox history help",
                () => Open("https://support.mozilla.org/en-US/kb/delete-browsing-search-download-history-firefox"), "Quiet"));
            var card = Shell(box, inset: 12);
            card.Margin = new Thickness(0, 0, 0, 8);
            categories.Children.Add(card);
        }
        if (!admin) categories.Children.Add(ButtonOf("Reopen as administrator", () => ReopenAdmin("--cleaner")));
        Draw();

        void Draw()
        {
            result.Children.Clear();
            RefreshButtons();
            if (cleanScan is not CleanScan scan)
            {
                Notice("Select categories, then analyze to see the files.", parent: result);
                return;
            }
            if (scan.Limited) Notice("Showing the first 15,000 files. You can scan again after cleaning this batch.", "Amber", result);
            foreach (string note in scan.Notes.Distinct()) Notice(note, "Amber", result);
            if (scan.Files.Count == 0 && scan.Recycle?.Items is not > 0)
            {
                Notice("No eligible files were found.", parent: result);
                return;
            }
            var select = ButtonOf("Select all", () =>
            {
                cleanFiles.UnionWith(scan.Files);
                cleanBin = scan.Recycle?.Items > 0;
                Draw();
            });
            var clear = ButtonOf("Clear selection", () => { cleanFiles.Clear(); cleanBin = false; Draw(); });
            result.Children.Add(Buttons(select, clear));
            if (scan.Recycle is RecycleBin.Info bin && bin.Items > 0)
                result.Children.Add(PreferenceToggle($"Recycle Bin · {bin.Items} items · {ByteSize(bin.Bytes)}", cleanBin,
                    choice => { cleanBin = choice; RefreshButtons(); }));
            const int pageSize = 32;
            int offset = cleanIndex * pageSize;
            foreach (var file in scan.Files.Skip(offset).Take(pageSize))
            {
                var row = new StackPanel();
                var selectFile = PreferenceToggle(System.IO.Path.GetFileName(file.Path), cleanFiles.Contains(file), choice =>
                {
                    if (choice) cleanFiles.Add(file); else cleanFiles.Remove(file);
                    RefreshButtons();
                });
                selectFile.Margin = new Thickness(0);
                row.Children.Add(selectFile);
                var detail = Text(file.Category.Key + "  ·  " + ByteSize(file.Bytes) + "  ·  " + file.Path, 11, "Muted");
                detail.TextTrimming = TextTrimming.CharacterEllipsis;
                detail.TextWrapping = TextWrapping.NoWrap;
                detail.ToolTip = file.Path;
                row.Children.Add(detail);
                var border = Shell(row, inset: 9);
                border.Margin = new Thickness(0, 0, 0, 5);
                result.Children.Add(border);
            }
            if (scan.Files.Count > pageSize)
            {
                var prev = ButtonOf("Previous", () => { cleanIndex--; Draw(); });
                var next = ButtonOf("Next", () => { cleanIndex++; Draw(); });
                prev.IsEnabled = cleanIndex > 0;
                next.IsEnabled = offset + pageSize < scan.Files.Count;
                result.Children.Add(Split(Body($"{offset + 1}–{Math.Min(offset + pageSize, scan.Files.Count)} of {scan.Files.Count} files"),
                    Buttons(prev, next)));
            }
        }

        void RefreshButtons()
        {
            analyze.IsEnabled = cleanGroups.Count > 0;
            clean.IsEnabled = cleanFiles.Count > 0 || cleanBin;
            long size = cleanFiles.Sum(file => file.Bytes) + (cleanBin ? cleanScan?.Recycle?.Bytes ?? 0 : 0);
            summary.Text = cleanScan is null ? "Files to clean" : $"{cleanFiles.Count} files selected · {ByteSize(size)}";
        }
    }

    private Task Analyze() => Run(async () =>
    {
        cleanScan = await Task.Run(() => Cleaner.Scan(cleanGroups));
        cleanFiles.Clear();
        cleanFiles.UnionWith(cleanScan.Files.Where(file => !file.Category.Personal));
        cleanBin = false;
        cleanIndex = 0;
        return $"{cleanScan.Files.Count} files found";
    }, "Analyzing selected folders…");

    private Task CleanSelected()
    {
        var files = cleanFiles.ToArray();
        var bin = cleanBin ? cleanScan?.Recycle : null;
        if (!Confirm("Permanently delete selected files?", "This includes any browser data and Recycle Bin contents you selected.",
            files.GroupBy(file => file.Category.Key).Select(g => $"{g.Key} · {g.Count()} files")
                .Concat(bin is not null ? new[] { $"Recycle Bin · {bin.Value.Items} items" } : Array.Empty<string>()), "Delete selected", "disk"))
            return Task.CompletedTask;

        return Run(async () =>
        {
            var result = await Task.Run(() =>
            {
                bool binDone = false;
                var deleted = Cleaner.Delete(files);
                if (bin is RecycleBin.Info expected)
                {
                    var now = RecycleBin.Read();
                    if (now.Items == expected.Items && now.Bytes == expected.Bytes) { RecycleBin.Empty(); binDone = true; }
                }
                return (deleted, binDone);
            });
            cleanScan = null;
            cleanFiles.Clear();
            cleanBin = false;
            string message = $"{result.deleted.Deleted} files deleted · {ByteSize(result.deleted.Bytes)} freed · {result.deleted.Skipped} skipped";
            if (bin is not null) message += result.binDone ? " · Recycle Bin emptied" : " · Recycle Bin changed; scan again";
            return message + await LogAndRead("Cleaned files", message);
        }, "Deleting reviewed files…");
    }

    private static string ByteSize(long bytes) => bytes switch
    {
        >= 1_073_741_824 => $"{bytes / 1073741824d:0.##} GB",
        >= 1_048_576 => $"{bytes / 1048576d:0.##} MB",
        >= 1024 => $"{bytes / 1024d:0.##} KB",
        _ => $"{bytes} B"
    };
}
