using Microsoft.Win32;
using System.Collections.Generic;
using System.Linq;

namespace Vyperia.Optimizer;

internal static partial class Catalog
{
    private const string ReopenExplorer = "Reopen File Explorer";

    private static IEnumerable<Tweak> ExplorerTweaks()
    {
        const string id = "classic-context-menu";
        const string name = "Use the classic right-click menu";
        var overrides = new[]
        {
            new MenuOverride(id + ":0", "{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}"),
            new MenuOverride(id + ":1", "{51668040-5e31-4023-bbe3-149163bd80f1}")
        };
        yield return new Tweak(new BundleSetting(id, name, overrides), Desk,
            "Open the full File Explorer and desktop right-click menu directly on compatible Windows 11 builds.",
            SavedValue.Pack(overrides.Select(_ => MenuOverride.Classic).ToArray()),
            SavedValue.Pack(overrides.Select(_ => MenuOverride.Default).ToArray()),
            "Sign out and back in", 22000, deliberate: true);
        yield return User("quick-cloud", "Hide cloud files from Explorer Home", Desk,
            "Hide Office cloud files in File Explorer Home.", Explore, "ShowCloudFilesInQuickAccess", 0, ReopenExplorer, 22000);
        yield return Reg("explorer-separate", "Open folder windows in a separate process", Desk,
            "Isolate folder windows from the Explorer process that owns the desktop and taskbar.",
            Adv, "SeparateProcess", 1, 0, ReopenExplorer);
        yield return Reg("explorer-icons", "Show icons in place of thumbnails", Desk,
            "Use file icons for Explorer items. Useful in folders with lots of photos or videos.",
            Adv, "IconsOnly", 1, 0, ReopenExplorer);
        yield return Reg("explorer-encrypted-color", "Color encrypted and compressed files", Desk,
            "Give NTFS-encrypted and compressed files distinct colors in Explorer.",
            Adv, "ShowEncryptCompressedColor", 1, 0, ReopenExplorer);
        yield return Reg("explorer-info-tip", "Hide Explorer item tooltips", Desk,
            "Suppress the file details popup when you hover over Explorer items.",
            Adv, "ShowInfoTip", 0, 1, ReopenExplorer);
        yield return User("shortcut-suffix", "Remove the shortcut name suffix", Desk,
            "Use the original file name for new shortcuts without adding the Shortcut suffix.",
            Explore + @"\NamingTemplates", "ShortcutNameTemplate", "%s.lnk", ReopenExplorer);
        yield return Visual("classic-menu-fade", "Disable classic menu fade", "Use a slide effect for classic menus when menu animation is enabled.", 0x1012, 0x1013);
        yield return Visual("tooltip-fade", "Disable classic tooltip fade", "Use a slide effect for classic tooltips when tooltip animation is enabled.", 0x1018, 0x1019);
        yield return Visual("cursor-shadow", "Disable the mouse pointer shadow", "Remove the shadow under the Windows pointer.", 0x101A, 0x101B);
    }
}

internal sealed class MenuOverride : Setting
{
    private const string Root = @"Software\Classes\CLSID\";
    private readonly string classPath;
    private readonly string path;
    private readonly UserRegistry server;
    internal static readonly SavedValue Classic = SavedValue.Pack(new[] { SavedValue.Number(1), SavedValue.Number(1), SavedValue.Text("", false) });
    internal static readonly SavedValue Default = SavedValue.Pack(new[] { SavedValue.Number(0), SavedValue.Number(0), SavedValue.Missing });

    internal MenuOverride(string id, string clsid) : base(id, clsid)
    {
        classPath = Root + clsid;
        path = classPath + @"\InprocServer32";
        server = new UserRegistry(id, clsid, path, "");
    }

    public override SavedValue Read()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistrySetting.View);
        using var cls = root.OpenSubKey(classPath);
        using var key = root.OpenSubKey(path);
        return SavedValue.Pack(new[] { SavedValue.Number(cls is null ? 0 : 1), SavedValue.Number(key is null ? 0 : 1), server.Read() });
    }

    public override void Write(SavedValue value)
    {
        var parts = value.Unpack(3);
        server.Write(parts[2]);
        using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistrySetting.View);
        if (parts[1].AsNumber() == 1)
        {
            using var key = root.CreateSubKey(path);
            return;
        }
        RemoveEmpty(root, path);
        if (parts[0].AsNumber() == 0) RemoveEmpty(root, classPath);
    }

    private static void RemoveEmpty(RegistryKey root, string path)
    {
        using (var key = root.OpenSubKey(path))
            if (key is null || key.ValueCount != 0 || key.SubKeyCount != 0) return;
        root.DeleteSubKey(path, false);
    }
}
