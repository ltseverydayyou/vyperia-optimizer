using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Vyperia.Optimizer;

internal static partial class Catalog
{
    private const string ServiceCat = "Windows services";
    private const string UpdatesCat = "Windows Update";
    private const string TextInput = @"Software\Microsoft\TabletTip\1.7";

    private static IEnumerable<Tweak> OptimizerTweaks()
    {
        yield return User("tray-all", "Show all notification icons", Desk, "Show all tray notification icons on Windows 10.", Explore,
            "EnableAutoTray", 0, SignOut, max: 21999);
        yield return User("legacy-people", "Hide My People from the taskbar", Desk, "Hide the People button on Windows 10.", Adv + @"\People",
            "PeopleBand", 0, SignOut, max: 21999);
        yield return User("taskbar-chat", "Hide the Chat taskbar button", Desk, "Hide the original Windows 11 Teams Chat button on versions that include it.",
            Adv, "TaskbarMn", 0, SignOut, 22000, max: 22630);
        yield return User("news-interests", "Hide News and interests", Desk, "Remove news and weather from the Windows 10 taskbar.",
            Win + "Feeds", "ShellFeedsTaskbarViewMode", 2, SignOut, 19041, max: 21999);
        yield return User("legacy-copilot", "Hide the original Windows Copilot", Priv, "Turn off Windows Copilot on older Windows 11 builds that include the sidebar.",
            Policy + "WindowsCopilot", "TurnOffWindowsCopilot", 1, SignOut, 22621, max: 26099);
        yield return User("text-correct", "Turn off touch-keyboard autocorrect", Desk, "Stop automatic corrections while typing with the Windows touch keyboard.",
            TextInput, "EnableAutocorrection", 0);
        yield return User("text-suggest", "Hide touch-keyboard suggestions", Desk, "Hide suggested words above the Windows touch keyboard.",
            TextInput, "EnableTextPrediction", 0);
        yield return User("text-spell", "Hide touch-keyboard spelling highlights", Desk, "Stop the touch keyboard highlighting misspelled words.",
            TextInput, "EnableSpellchecking", 0);
        yield return Machine("ink-workspace", "Turn off Windows Ink Workspace", Desk, "Disable the Ink Workspace policy where supported. Pen input and installed pen apps have their own settings.",
            Policy + "WindowsInkWorkspace", "AllowWindowsInkWorkspace", 0, SignOut, managed: true);
        yield return new Tweak(new StickyShortcut(), Desk, "Keep Sticky Keys from opening when Shift is pressed five times.", 0, 1);

        yield return Machine("utc-clock", "Use UTC for the hardware clock", SystemCat, "Keep Windows and Linux from interpreting the hardware clock differently when dual booting.",
            @"SYSTEM\CurrentControlSet\Control\TimeZoneInformation", "RealTimeIsUniversal", 1, Reboot);
        yield return Machine("error-reporting", "Disable Windows Error Reporting", Priv, "Turn off Windows Error Reporting submissions and dialogs. Crash or hang reports may no longer be available.",
            @"Software\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled", 1, Reboot, managed: true);
        yield return Machine("compat-assist", "Disable Program Compatibility Assistant", SystemCat, "Stop Windows from detecting and helping with known issues in older programs.",
            Policy + "AppCompat", "DisablePCA", 1, Reboot, managed: true);
        yield return Machine("drivers-update", "Exclude drivers from Windows Update", UpdatesCat, "Leave driver installation to your device maker. Windows quality updates stay enabled.",
            Policy + "WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1, "Applies to future update checks", managed: true);
        yield return Machine("windows-game-dvr", "Disable Windows game recording policy", Gaming, "Turn off Windows game recording and broadcasting for all users on supported editions.",
            Policy + "GameDVR", "AllowGameDVR", 0, Reboot, managed: true);
        yield return Machine("no-smartscreen", "Disable Explorer SmartScreen", SystemCat, "Windows stops checking downloaded files for known threats and poor reputation when you open them in Explorer.",
            Policy + "System", "EnableSmartScreen", 0, "Reduces protection for downloaded files", managed: true);
        yield return Machine("no-vbs-policy", "Turn off virtualization-based security policy", SystemCat, "Request that Windows stop using VBS. Existing UEFI-locked protections may require separate Windows recovery steps.",
            Policy + "DeviceGuard", "EnableVirtualizationBasedSecurity", 0, "Reduces protection · Restart Windows", managed: true);
        yield return Machine("no-restore-policy", "Turn off System Restore policy", SystemCat, "Prevent System Restore and the creation of backup restore points until this policy is restored.",
            Policy + "SystemRestore", "DisableSR", 1, "Restore points will be unavailable", managed: true);
        yield return Machine("no-smb2-server", "Disable SMB 2 and 3 file sharing server", Net, "Prevent this PC from serving shared folders and printers over SMB 2 and SMB 3.",
            @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB2", 0, "Network file sharing stops after a restart");
        yield return Machine("no-stickers", "Disable desktop stickers", Desk, "Turn off the desktop stickers feature on Windows builds that expose it.",
            @"Software\Microsoft\PolicyManager\current\device\Stickers", "EnableStickers", 0, SignOut, 22621);
        yield return User("no-cast-menu", "Hide Cast to Device in Explorer", Desk, "Hide the Explorer context menu for casting supported files to a display or media device.",
            @"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked", "{7AD84985-87B4-4a16-BE58-8B72A5B390F7}", "", SignOut);
        yield return Machine("auto-update-notify", "Notify before downloading Windows updates", UpdatesCat, "Apply the Windows Update notification policy. You choose when to download and install.",
            Policy + @"WindowsUpdate\AU", "AUOptions", 2, "Applies to future update checks", managed: true);
        yield return Machine("auto-update", "Disable automatic Windows updates", UpdatesCat, "Require manual update checks. Install Windows security updates manually while this is enabled.",
            Policy + @"WindowsUpdate\AU", "NoAutoUpdate", 1, "Security updates require manual action", managed: true);
        yield return Machine("store-app-updates", "Disable automatic Microsoft Store updates", UpdatesCat, "Keep Store apps on their installed versions until you check for updates manually.",
            @"Software\Policies\Microsoft\WindowsStore", "AutoDownload", 2, "Update Store apps manually", managed: true);
        yield return Machine("firefox-telemetry", "Disable Firefox telemetry", Browser, "Apply Mozilla’s policy to turn off Firefox telemetry collection and upload.",
            @"Software\Policies\Mozilla\Firefox", "DisableTelemetry", 1, "Restart Firefox");
        yield return Machine("chrome-telemetry", "Disable Chrome metrics reporting", Browser, "Turn off Google Chrome usage and crash reporting with its metrics policy.",
            @"Software\Policies\Google\Chrome", "MetricsReportingEnabled", 0, "Restart Chrome");
        yield return Machine("edge-diagnostics", "Limit optional Edge diagnostic data", Browser, "Use the Edge diagnostic data policy to turn off optional browser diagnostic data where the policy applies.",
            Edge, "DiagnosticData", 1, RestartEdge);
        yield return User("edge-copilot-icon", "Hide the Edge Copilot toolbar button", Browser, "Hide the Microsoft 365 Copilot Chat icon in supported Edge versions.",
            Edge, "Microsoft365CopilotChatIconEnabled", 0, RestartEdge);
        yield return User("office-diagnostics", "Limit Microsoft 365 diagnostic data", Priv, "Send required Office diagnostic data only on versions that support this privacy policy.",
            @"Software\Policies\Microsoft\Office\16.0\Common\ClientTelemetry", "SendTelemetry", 1, "Restart Office apps");
        yield return Machine("visualstudio-telemetry", "Disable Visual Studio telemetry", Priv, "Opt out of the Visual Studio Customer Experience Improvement Program.",
            @"Software\Policies\Microsoft\VisualStudio\SQM", "OptIn", 0, "Restart Visual Studio");

        yield return Machine("disable-widgets-policy", "Disable Widgets and news feed", Cleanup, "Disable the Windows 11 Widgets experience for all users on supported editions.", Policy + "Dsh", "AllowNewsAndInterests", 0, SignOut, 22000, managed: true);
        yield return Machine("disable-lock-screen", "Skip the Windows lock screen", Desk, "Go directly to the sign-in screen when the Windows edition honors this policy. Authentication remains enabled.", Policy + "Personalization", "NoLockScreen", 1, SignOut, managed: true);
        yield return Machine("disable-spotlight-lock", "Turn off lock-screen Spotlight", Cleanup, "Use the configured lock-screen image instead of Windows Spotlight where supported.", Policy + "CloudContent", "DisableWindowsSpotlightOnLockScreen", 1, SignOut, managed: true, enterprise: true);
        yield return User("disable-mouse-acceleration", "Disable mouse acceleration", Gaming, "Use unaccelerated pointer movement with the Windows mouse-speed setting. Games using raw input may be unaffected.", @"Control Panel\Mouse", "MouseSpeed", "0", SignOut);
        yield return Machine("edge-collections", "Disable Edge Collections", Browser, "Turn off the browser Collections feature on supported versions.", Edge, "EdgeCollectionsEnabled", 0, RestartEdge);
        yield return Machine("edge-news-feed", "Disable Edge new-tab news feed", Browser, "Hide Microsoft content on the Edge new tab page where the policy applies.", Edge, "NewTabPageContentEnabled", 0, RestartEdge);
        yield return Machine("edge-games-menu", "Disable Edge Games menu", Browser, "Hide the Edge browser games menu where supported.", Edge, "GamesMenuEnabled", 0, RestartEdge);
        yield return Machine("firefox-studies", "Disable Firefox Studies", Browser, "Disable Mozilla's optional experiments and studies by enterprise policy.", @"Software\Policies\Mozilla\Firefox", "DisableFirefoxStudies", 1, "Restart Firefox");
        yield return Machine("disable-activity-feed", "Disable Windows activity feed", Priv, "Disable supported activity-feed features across users.", Policy + "System", "EnableActivityFeed", 0, SignOut, managed: true);
        yield return Machine("disable-location-policy", "Disable Windows location service access", Priv, "Block Windows location features by policy; maps and location-dependent apps may lose functionality.", Policy + "LocationAndSensors", "DisableLocation", 1, Reboot, managed: true);

        // Independent implementations of documented Microsoft policies; categories cross-checked against FluentTweaker.
        yield return Machine("performance-power-throttling", "Disable background power throttling", Perf,
            "Allow background workloads to use normal processor scheduling instead of Windows power throttling. May increase heat, battery drain and competition for CPU time; not a universal FPS gain.",
            @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1, Reboot, 16299, managed: true);
        yield return Machine("recall-enablement", "Prevent enabling Windows Recall", AICat,
            "Prevent users enabling the Recall optional component on supported managed Windows 11 devices. Existing Recall data or components may be removed; review before applying.",
            Policy + "WindowsAI", "AllowRecallEnablement", 0, Reboot, 26100, managed: true);
        yield return Machine("edge-no-import-on-launch", "Disable recurring Edge data imports", Browser,
            "Prevent Edge asking to import Chrome browsing data whenever Edge launches.", Edge, "ImportOnEachLaunch", 0, RestartEdge, deliberate: false);
        yield return Machine("edge-no-ntp-preload", "Stop preloading Edge new tabs", Perf,
            "Disable new-tab prerendering to reduce speculative work. New tabs may open a little slower.", Edge, "NewTabPagePrerenderEnabled", 0, RestartEdge);
        yield return Machine("edge-no-default-tiles", "Hide Edge default site tiles", Browser,
            "Remove built-in top-site suggestions from new tabs on Edge versions honoring this policy.", Edge, "NewTabPageHideDefaultTopSites", 1, RestartEdge, deliberate: false);
        yield return Machine("edge-no-quick-links", "Hide Edge new-tab quick links", Browser,
            "Remove quick links from the new-tab page, including its quick-links toggle and top-site shortcuts.", Edge, "NewTabPageQuickLinksEnabled", 0, RestartEdge);
        yield return Machine("edge-no-default-campaign", "Disable browser-default campaign prompts", Browser,
            "Stop Edge prompting to make Edge and Bing your default browser or search provider.", Edge, "DefaultBrowserSettingsCampaignEnabled", 0, RestartEdge, deliberate: false);
        yield return Machine("edge-no-default-browser-check", "Disable Edge default-browser check", Browser,
            "Prevent Edge checking whether it is the default browser. Does not change your chosen default.", Edge, "DefaultBrowserSettingEnabled", 0, RestartEdge, deliberate: false);
        yield return Machine("edge-no-local-data-share", "Prevent Windows searching Edge browsing data", Priv,
            "Turn off Edge's local browsing-data sharing feature where this policy is supported.", Edge, "LocalBrowserDataShareEnabled", 0, RestartEdge, deliberate: false);
        yield return Machine("edge-no-browser-signin", "Block Edge profile sign-in", Browser,
            "Prevent signing into Edge profiles; browser sync and work profiles may stop functioning.", Edge, "BrowserSignin", 0, RestartEdge);
        yield return User("start-more-pins", "Prefer more Start menu pins", Desk,
            "Use the More pins Start layout on Windows 11 builds with the classic 24H2-era Start menu. Newer layouts may ignore the preference.",
            Adv, "Start_Layout", 1, SignOut, 22621, deliberate: true, max: 26100);

        yield return Service("retail-demo-service", "Disable Retail Demo service", "RetailDemo", "Disable the retail demonstration service on devices not used for showroom demos.");
        yield return Service("remote-registry-service", "Disable Remote Registry", "RemoteRegistry", "Disable remote registry administration. Remote management tools that need it may stop working.");
        yield return Service("maps-service", "Disable downloaded maps service", "MapsBroker", "Stop offline map management. Maps apps may lose offline functionality.");
        yield return Service("geolocation-service", "Disable geolocation service", "lfsvc", "Stop Windows location services. Location-dependent apps may stop working.");
        yield return Service("biometrics-service", "Disable Windows Biometric service", "WbioSrvc", "Disable fingerprint and face authentication support. Ensure you know another sign-in method.");
        yield return Service("smartcard-service", "Disable Smart Card service", "SCardSvr", "Disable smart-card access. Do not use on devices requiring smart-card authentication.");
        yield return Service("bluetooth-service", "Disable Bluetooth support", "bthserv", "Bluetooth devices may disconnect or fail to pair. Do not use with Bluetooth input devices.");
        yield return Service("remote-desktop-service", "Disable Remote Desktop Services", "TermService", "Prevent remote desktop sessions. Do not use while relying on Remote Desktop.");
        yield return Service("phone-service", "Disable Phone Service", "PhoneSvc", "Disable support for telephony-related Windows features.");
        yield return Service("wallet-service", "Disable Wallet service", "WalletService", "Disable Windows wallet-related functions when present.");
        yield return Service("windows-connect-now-service", "Disable Windows Connect Now", "wcncsvc", "Disable legacy WPS-based wireless configuration. Ordinary Wi-Fi remains available.");
        yield return Service("work-folders-service", "Disable Work Folders", "workfolderssvc", "Disable corporate Work Folders synchronization.");
        yield return Service("remote-access-auto-service", "Disable Remote Access Auto Connection Manager", "RasAuto", "Disable automatic dialing for legacy remote-access connections; some VPN setups may rely on it.");

        yield return Service("sysmain-service", "Disable SysMain (Superfetch)", "SysMain", "Stop Windows from preloading commonly used apps. App launch times can increase.");
        yield return Service("indexer-service", "Disable Windows Search indexing", "WSearch", "Stop the search indexer. File and Outlook searches can be slower or incomplete.");
        yield return Service("spooler-service", "Disable Print Spooler", "Spooler", "Disable printing, including virtual PDF printers, until the service is restored.");
        yield return Service("fax-service", "Disable the Fax service", "Fax", "Disable faxing on PCs that have Windows Fax and Scan.");
        yield return Service("insider-service", "Disable the Windows Insider service", "wisvc", "Disable the Windows Insider experience service.");
        yield return Service("media-sharing-service", "Disable Windows Media Player sharing", "WMPNetworkSvc", "Disable legacy Windows Media Player network media sharing.");
        yield return Service("telemetry-service", "Disable Connected User Experiences", "DiagTrack", "Disable the Windows diagnostic collection service. Some diagnostics may be unavailable.");
        yield return Service("xbox-auth-service", "Disable Xbox Live authentication", "XblAuthManager", "Windows apps that use Xbox Live sign-in may stop working.");
        yield return Service("xbox-save-service", "Disable Xbox Live game saves", "XblGameSave", "Xbox cloud saves and related services may stop working.");
        yield return Service("xbox-network-service", "Disable Xbox Live networking", "XboxNetApiSvc", "Some Xbox Live networking features may stop working.");
        yield return Service("sensor-service", "Disable the Sensor Service", "SensorService", "Sensor-dependent features such as screen auto-rotation may stop working.");

        yield return TaskPolicy("compat-appraiser-task", "Disable the Compatibility Appraiser task",
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser", "Stop the scheduled Windows compatibility and upgrade assessment.");
        yield return TaskPolicy("ceip-consolidator-task", "Disable the CEIP Consolidator task",
            @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator", "Stop the legacy scheduled collection of Windows usage data.");
        yield return TaskPolicy("ceip-usb-task", "Disable the USB CEIP task",
            @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip", "Stop the legacy USB usage telemetry task when Windows provides it.");

        yield return new Tweak(new HibernationSetting(), SystemCat,
            "Turn off hibernation to free the hibernation file. Fast Startup and hybrid sleep also become unavailable.",
            SavedValue.Missing, SavedValue.Number(2), "Restore the original hibernation mode in Recovery", deliberate: true);
        yield return new Tweak(new NtfsAccessSetting(), SystemCat,
            "Prevent NTFS from updating the last-access time. Apps that use this timestamp may behave differently.",
            SavedValue.Number(1), SavedValue.Number(2), Reboot, deliberate: true);
    }

    private static Tweak User(string id, string name, string category, string desc, string path, string key, string value, string? note) =>
        new(new UserRegistry(id, name, path, key), category, desc, SavedValue.Text(value, false), SavedValue.Missing, note, deliberate: true);

    private static Tweak TaskPolicy(string id, string name, string task, string desc) =>
        new(new ScheduledTaskSetting(id, name, task), Priv, desc, SavedValue.Number(0), SavedValue.Number(1), deliberate: true);

    private static Tweak Service(string id, string name, string service, string desc) =>
        new(new ServiceSetting(id, name, service), ServiceCat, desc, SavedValue.Number(4), SavedValue.Number(3),
            "Applies after restarting Windows", deliberate: true);
}

internal sealed class ScheduledTaskSetting : Setting
{
    private readonly string task;
    internal ScheduledTaskSetting(string id, string name, string task) : base(id, name) => this.task = task;
    public override bool NeedsAdmin => true;

    public override SavedValue Read() => WithTask(item => SavedValue.Number(item.Enabled ? 1 : 0));

    public override void Write(SavedValue value) => WithTask(item =>
    {
        item.Enabled = value.AsNumber() == 1;
        return value;
    });

    private T WithTask<T>(Func<dynamic, T> operation)
    {
        object? server = null, folder = null, item = null;
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service")
                ?? throw new InvalidOperationException("Windows Task Scheduler is unavailable.");
            server = Activator.CreateInstance(type);
            ((dynamic)server!).Connect();
            int split = task.LastIndexOf('\\');
            folder = ((dynamic)server).GetFolder(task.Substring(0, split));
            item = ((dynamic)folder).GetTask(task.Substring(split + 1));
            return operation((dynamic)item);
        }
        catch (System.Runtime.InteropServices.COMException error)
        {
            throw new InvalidOperationException("The scheduled task is unavailable or restricted. " + error.Message, error);
        }
        finally
        {
            foreach (var instance in new[] { item, folder, server })
                if (instance is not null && System.Runtime.InteropServices.Marshal.IsComObject(instance))
                    System.Runtime.InteropServices.Marshal.ReleaseComObject(instance);
        }
    }
}

internal sealed class StickyShortcut : Setting
{
    private const uint Hotkey = 4;
    internal StickyShortcut() : base("sticky-shortcut", "Disable the Sticky Keys shortcut") { }

    public override SavedValue Read()
    {
        uint flags = ReadFlags();
        return SavedValue.Number((flags & Hotkey) == 0 ? 0 : 1);
    }

    public override void Write(SavedValue value)
    {
        uint flags = ReadFlags();
        flags = value.AsNumber() == 0 ? flags & ~Hotkey : flags | Hotkey;
        var state = new StickyState { Size = 8, Flags = flags };
        Native.Require(SystemParametersInfo(0x003B, 8, ref state, 3));
    }

    private static uint ReadFlags()
    {
        var state = new StickyState { Size = 8 };
        Native.Require(SystemParametersInfo(0x003A, 8, ref state, 0));
        return state.Flags;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct StickyState
    {
        internal uint Size, Flags;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint size, ref StickyState data, uint flags);
}

internal sealed class ServiceSetting : Setting
{
    private readonly string service;
    private string Path => @"SYSTEM\CurrentControlSet\Services\" + service;
    internal ServiceSetting(string id, string name, string service) : base(id, name) => this.service = service;
    public override bool NeedsAdmin => true;
    public override SavedValue Read()
    {
        using var key = Registry.LocalMachine.OpenSubKey(Path);
        if (key?.GetValue("Start") is not int state || state is < 2 or > 4)
            throw new InvalidOperationException("This service is unavailable on this PC.");
        if (state == 2 && key.GetValue("DelayedAutoStart") is int delay && delay == 1) state = 5;
        return SavedValue.Number(state);
    }

    public override void Write(SavedValue value)
    {
        string mode = value.AsNumber() switch
        {
            2 => "auto", 3 => "demand", 4 => "disabled", 5 => "delayed-auto",
            _ => throw new InvalidOperationException("The service startup type is unsupported.")
        };
        WindowsTools.Capture(new ProcessStartInfo(WindowsTools.SystemExe("sc.exe"), "config " + service + " start= " + mode), 15)
            .GetAwaiter().GetResult();
    }
}

internal sealed class HibernationSetting : Setting
{
    internal HibernationSetting() : base("hibernate", "Disable hibernation") { }
    public override bool NeedsAdmin => true;

    public override SavedValue Read()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
        if (key?.GetValue("HibernateEnabled") is not int on)
            throw new InvalidOperationException("Windows did not report a hibernation mode.");
        if (on == 0) return SavedValue.Missing;
        int type = key.GetValue("HiberFileType") is int mode && mode == 1 ? 1 : 2;
        int size = key.GetValue("HiberFileSizePercent") is int percent && percent >= 0 && percent <= 100 ? percent : 0;
        return SavedValue.Number(type + size * 10);
    }

    public override void Write(SavedValue value)
    {
        if (value.Kind == "absent") { Powercfg("/hibernate off"); return; }
        int mode = value.AsNumber(), type = mode % 10, percent = mode / 10;
        if ((type != 1 && type != 2) || percent is < 0 or > 100) throw new InvalidOperationException("The hibernation mode is unsupported.");
        Powercfg("/hibernate on");
        if (type == 1) Powercfg("/hibernate /size 0");
        Powercfg("/hibernate /type " + (type == 1 ? "reduced" : "full"));
        if (type == 2 && percent != 0) Powercfg("/hibernate /size " + percent);
    }

    private static void Powercfg(string args) =>
        WindowsTools.Capture(new ProcessStartInfo(WindowsTools.SystemExe("powercfg.exe"), args), 15).GetAwaiter().GetResult();
}

internal sealed class NtfsAccessSetting : Setting
{
    internal NtfsAccessSetting() : base("ntfs-last-access", "Disable NTFS last-access timestamps") { }
    public override bool NeedsAdmin => true;
    public override SavedValue Read()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\FileSystem");
        if (key?.GetValue("NtfsDisableLastAccessUpdate") is int value) return SavedValue.Number(value & 3);
        throw new InvalidOperationException("Windows did not report the NTFS last-access policy.");
    }
    public override void Write(SavedValue value)
    {
        int target = value.AsNumber();
        if (target is < 0 or > 3) throw new InvalidOperationException("The NTFS last-access policy is unsupported.");
        WindowsTools.Capture(new ProcessStartInfo(WindowsTools.SystemExe("fsutil.exe"), "behavior set disablelastaccess " + target), 15)
            .GetAwaiter().GetResult();
    }
}
