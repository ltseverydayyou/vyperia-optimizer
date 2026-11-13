using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Vyperia.Optimizer;

internal sealed class DownloadApp
{
    internal string Name { get; }
    internal string Id { get; }
    internal string Group { get; }
    internal DownloadApp(string group, string name, string id) { Group = group; Name = name; Id = id; }
}

internal static class AppDownloads
{
    internal static readonly DownloadApp[] Apps = Catalog().ToArray();

    private static IEnumerable<DownloadApp> Catalog()
    {
        foreach (var group in new[]
        {
            ("System and tools", "7-Zip|7zip.7zip;PeaZip|Giorgiotani.Peazip;WinRAR|RARLab.WinRAR;Open-Shell|Open-Shell.Open-Shell-Menu;LibreOffice|TheDocumentFoundation.LibreOffice;Adobe Acrobat Reader|Adobe.Acrobat.Reader.64-bit;SumatraPDF|SumatraPDF.SumatraPDF;Foxit PDF Reader|Foxit.FoxitReader;Everything|voidtools.Everything;Microsoft PowerToys|Microsoft.PowerToys;Sysinternals Suite|Microsoft.Sysinternals.Suite;f.lux|flux.flux;Revo Uninstaller|RevoUninstaller.RevoUninstaller;Rufus|Rufus.Rufus;balenaEtcher|Balena.Etcher;Bulk Crap Uninstaller|Klocman.BulkCrapUninstaller;VirtualBox|Oracle.VirtualBox;Malwarebytes|Malwarebytes.Malwarebytes;VeraCrypt|IDRIX.VeraCrypt;CrystalDiskInfo|CrystalDewWorld.CrystalDiskInfo;HWiNFO|REALiX.HWiNFO;Microsoft Visual C++ Redistributable|Microsoft.VCRedist.2015+.x64;.NET Framework 4.8.1|Microsoft.DotNet.Framework.Runtime;DirectX End-User Runtime|Microsoft.DirectX;Display Driver Uninstaller|Wagnardsoft.DisplayDriverUninstaller;IObit Uninstaller|IObit.Uninstaller;IObit Smart Defrag|IObit.SmartDefrag;IObit Software Updater|IObit.IObitSoftwareUpdater;IObit Driver Booster|IObit.DriverBooster;Windhawk|RamenSoftware.Windhawk"),
            ("Browsers and internet", "Mozilla Firefox|Mozilla.Firefox;Firefox ESR|Mozilla.Firefox.ESR;Chromium|Hibbiki.Chromium;Ungoogled Chromium|eloston.ungoogled-chromium;Vivaldi|Vivaldi.Vivaldi;Brave|Brave.Brave;Tor Browser|TorProject.TorBrowser;Google Chrome|Google.Chrome;Microsoft Edge|Microsoft.Edge;Opera|Opera.Opera;Opera GX|Opera.OperaGX;Thunderbird|Mozilla.Thunderbird;qBittorrent|qBittorrent.qBittorrent;Deluge|DelugeTeam.Deluge;Motrix|agalwood.Motrix;Wireshark|WiresharkFoundation.Wireshark;LocalSend|LocalSend.LocalSend;FreeTube|FreeTube.FreeTube;Bitwarden|Bitwarden.Bitwarden;KeePassXC|KeePassXCTeam.KeePassXC;WinSCP|WinSCP.WinSCP"),
            ("Communication and remote access", "Discord|Discord.Discord;Signal|OpenWhisperSystems.Signal;Telegram|Telegram.TelegramDesktop;Viber|Rakuten.Viber;Parsec|Parsec.Parsec;TeamViewer|TeamViewer.TeamViewer;AnyDesk|AnyDesk.AnyDesk;Zoom|Zoom.Zoom;Microsoft Teams|Microsoft.Teams;OneDrive|Microsoft.OneDrive;MEGAsync|Mega.MEGASync;Remote Desktop Manager|Devolutions.RemoteDesktopManager;Evernote|Evernote.Evernote;Session|Session.Session"),
            ("Coding", "Visual Studio Code|Microsoft.VisualStudioCode;Git|Git.Git;GitHub Desktop|GitHub.GitHubDesktop;GitLab CLI|GLab.GLab;Windows Terminal|Microsoft.WindowsTerminal;PowerShell|Microsoft.PowerShell;Python 3.13|Python.Python.3.13;Node.js LTS|OpenJS.NodeJS.LTS;.NET SDK 10|Microsoft.DotNet.SDK.10;Notepad++|Notepad++.Notepad++;Neovim|Neovim.Neovim;Sublime Text|SublimeHQ.SublimeText.4;Docker Desktop|Docker.DockerDesktop;Postman|Postman.Postman;DBeaver|DBeaver.DBeaver.Community;JetBrains Toolbox|JetBrains.Toolbox;WinMerge|WinMerge.WinMerge;PuTTY|PuTTY.PuTTY;HeidiSQL|HeidiSQL.HeidiSQL"),
            ("Gaming", "Steam|Valve.Steam;Epic Games Launcher|EpicGames.EpicGamesLauncher;Battle.net|Blizzard.BattleNet;Ubisoft Connect|Ubisoft.Connect;EA app|ElectronicArts.EADesktop;GOG Galaxy|GOG.Galaxy;Playnite|Playnite.Playnite;RTSS|Guru3D.RTSS;MSI Afterburner|Guru3D.Afterburner;OBS Studio|OBSProject.OBSStudio;Prism Launcher|PrismLauncher.PrismLauncher"),
            ("Media and design", "VLC|VideoLAN.VLC;Spotify|Spotify.Spotify;Audacity|Audacity.Audacity;GIMP|GIMP.GIMP.3;Krita|KDE.Krita;Inkscape|Inkscape.Inkscape;Blender|BlenderFoundation.Blender;HandBrake|HandBrake.HandBrake;ShareX|ShareX.ShareX;ImageGlass|DuongDieuPhap.ImageGlass;IrfanView|IrfanSkiljan.IrfanView;Paint.NET|dotPDN.PaintDotNet;Shotcut|Meltytech.Shotcut;FFmpeg|Gyan.FFmpeg;SMPlayer|SMPlayer.SMPlayer")
        })
        {
            foreach (string entry in group.Item2.Split(';'))
            {
                var values = entry.Split('|');
                yield return new DownloadApp(group.Item1, values[0], values[1]);
            }
        }
    }

    private static readonly string[] Architectures = { "x64", "x86", "arm64" };
    internal static readonly string[] Choices = new[] { "Automatic" }.Concat(Architectures).ToArray();

    internal static void Validate(DownloadApp item, string arch)
    {
        if (!Apps.Contains(item) || !Choices.Contains(arch)) throw new InvalidOperationException("Select an app and architecture from the catalog.");
    }

    internal static Task Execute(DownloadApp item, string arch, string? folder)
    {
        Validate(item, arch);
        var args = new List<string>
        {
            folder is null ? "install" : "download", "--id", item.Id, "--exact", "--source", "winget",
            "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity"
        };
        if (arch != "Automatic") args.AddRange(new[] { "--architecture", arch });
        if (folder is not null)
        {
            if (!Path.IsPathRooted(folder)) throw new IOException("Choose a full path for the download folder.");
            Directory.CreateDirectory(folder);
            args.AddRange(new[] { "--download-directory", folder });
        }
        return WindowsTools.Capture(new ProcessStartInfo("winget.exe", string.Join(" ", args.Select(QuoteArg))), 1200);
    }

    internal static Task UpdateSource() =>
        WindowsTools.Capture(new ProcessStartInfo("winget.exe", "source update --name winget --disable-interactivity"), 150);

    internal static string QuoteArg(string arg)
    {
        if (arg.Length > 0 && !arg.Any(ch => char.IsWhiteSpace(ch) || ch == '"')) return arg;
        var token = new System.Text.StringBuilder("\"");
        int slashes = 0;
        foreach (char ch in arg)
        {
            if (ch == '\\') { slashes++; continue; }
            if (ch == '"') token.Append('\\', slashes + 1);
            token.Append('\\', slashes);
            token.Append(ch);
            slashes = 0;
        }
        return token.Append('\\', slashes * 2).Append('"').ToString();
    }

    internal static Dictionary<string, System.Windows.Media.ImageSource?> InstalledIcons()
    {
        var icons = new Dictionary<string, System.Windows.Media.ImageSource?>(StringComparer.OrdinalIgnoreCase);
        foreach (var hive in new[] { Microsoft.Win32.RegistryHive.CurrentUser, Microsoft.Win32.RegistryHive.LocalMachine })
        foreach (var view in Environment.Is64BitOperatingSystem ?
            new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 } :
            new[] { Microsoft.Win32.RegistryView.Registry32 })
        {
            using var root = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, view);
            using var list = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (list is null) continue;
            foreach (var key in list.GetSubKeyNames())
            {
                try
                {
                    using var app = list.OpenSubKey(key);
                    var name = app?.GetValue("DisplayName") as string;
                    if (string.IsNullOrEmpty(name)) continue;
                    var known = Apps.FirstOrDefault(item => name == item.Name || name!.StartsWith(item.Name + " ", StringComparison.OrdinalIgnoreCase));
                    if (known is null || icons.ContainsKey(known.Id)) continue;
                    var icon = AppIcons.IconSpec(app?.GetValue("DisplayIcon") as string);
                    if (icon is not null) icons[known.Id] = icon;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
        }
        return icons;
    }
}
