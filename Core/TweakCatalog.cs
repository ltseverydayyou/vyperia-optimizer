using System;
using System.Collections.Generic;
using System.Linq;

namespace Vyperia.Optimizer;

internal static partial class Catalog
{
    private const string Explore = Win + "Explorer";
    private const string Start = Win + "Start";
    private const string GameBar = @"Software\Microsoft\GameBar";
    private const string Cdm = Win + "ContentDeliveryManager";
    private const string Policy = @"Software\Policies\Microsoft\Windows\";
    private const string Edge = @"Software\Policies\Microsoft\Edge";
    private const string Reboot = "Restart Windows to take effect";
    private const string RestartEdge = "Restart Microsoft Edge";
    private const string Winlogon = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";
    private const string Gaming = "Gaming";
    private const string Cleanup = "Debloat";
    private const string Browser = "Browser";
    private const string SystemCat = "System";
    private const string Net = "Network";
    private const string AICat = "Windows AI";

    private static IEnumerable<Tweak> ExtraTweaks()
    {
        yield return Visual("combo-animation", "Disable dropdown animation", "Open classic dropdown lists without a slide effect.", 0x1004, 0x1005);
        yield return Visual("list-scroll", "Disable classic smooth scrolling", "Scroll classic Windows list boxes without animation.", 0x1006, 0x1007);
        yield return Visual("tooltip-animation", "Disable tooltip animation", "Show classic Windows tooltips without a slide or fade.", 0x1016, 0x1017);
        yield return Visual("menu-fade", "Disable menu selection fade", "Remove the brief fade after selecting a classic menu item.", 0x1014, 0x1015);
        yield return Reg("taskbar-animation", "Reduce taskbar animations", Perf, "Turn off Explorer taskbar animations.", Adv, "TaskbarAnimations", 0, 1, SignOut);
        yield return Reg("desktop-icon-shadow", "Remove desktop icon shadows", Perf, "Turn off the text shadow beneath desktop icon labels.", Adv, "ListviewShadow", 0, 1, SignOut);
        yield return Reg("file-selection-rectangle", "Use an outline selection box", Perf, "Remove the translucent fill when selecting items with the mouse in Explorer.", Adv, "ListviewAlphaSelect", 0, 1, SignOut);
        yield return Reg("peek", "Disable desktop Peek", Perf, "Hide window previews that make other windows transparent when using Peek.", @"Software\Microsoft\Windows\DWM", "EnableAeroPeek", 0, 1, SignOut);
        yield return Group("startup-delay", "Remove startup app delay", Perf, "Start eligible sign-in apps sooner. More apps can load at the same time.", SignOut, true, 0,
            (Explore + "\\Serialize", "StartupDelayInMSec", 0), (Explore + "\\Serialize", "WaitForIdleState", 0));
        yield return Reg("restart-apps", "Stop reopening apps at sign-in", Perf, "Prevent Windows from reopening eligible apps after you sign back in.", Winlogon, "RestartApps", 0, 1);
        yield return Reg("restore-folders", "Stop reopening Explorer windows", Perf, "Prevent File Explorer from restoring folder windows at sign-in.", Adv, "PersistBrowsers", 0, 1);

        yield return Reg("gamebar-controller", "Disable the controller Game Bar shortcut", Gaming, "Stop the Xbox button on a controller opening Game Bar. Win+G remains available.", GameBar, "UseNexusForGameBarEnabled", 0, 1);
        yield return Reg("gamebar-tips", "Hide Game Bar tips", Gaming, "Hide the Game Bar welcome and tips panel on versions that expose it.", GameBar, "ShowStartupPanel", 0, 1, "Reopen Game Bar");
        yield return Group("game-capture", "Disable Xbox Game Bar capture", Gaming, "Turn off Game Bar recording and capture for this account.", "Game Bar captures stop working", true, 0,
            (Win + "GameDVR", "AppCaptureEnabled", 0), (@"System\GameConfigStore", "GameDVR_Enabled", 0));
        yield return Machine("gpu-scheduling", "Enable hardware GPU scheduling", Gaming, "Request hardware-accelerated GPU scheduling when the GPU and driver support it.", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, Reboot, 19041);

        yield return Reg("explorer-compact", "Compact File Explorer rows", Desk, "Reduce the space between items in Windows 11 File Explorer.", Adv, "UseCompactMode", 1, 0, "Reopen File Explorer", 22000);
        yield return Reg("explorer-ads", "Hide File Explorer promotions", Cleanup, "Hide sync-provider notifications and promotions in Explorer.", Adv, "ShowSyncProviderNotifications", 0, 1, "Reopen File Explorer");
        yield return Reg("quick-recent", "Hide recent files in Explorer", Desk, "Remove recent files from File Explorer Home or Quick access.", Explore, "ShowRecent", 0, 1, "Reopen File Explorer");
        yield return Reg("quick-frequent", "Hide frequent folders in Explorer", Desk, "Remove frequently used folders from File Explorer Home or Quick access.", Explore, "ShowFrequent", 0, 1, "Reopen File Explorer");
        yield return Reg("item-checks", "Show file-selection checkboxes", Desk, "Add checkboxes when selecting files and folders in Explorer.", Adv, "AutoCheckSelect", 1, 0);
        yield return Reg("tree-expand", "Expand Explorer navigation to current folder", Desk, "Automatically expand the folder tree to match the open folder.", Adv, "NavPaneExpandToCurrentFolder", 1, 0);
        yield return Reg("merge-conflicts", "Confirm folder merges", Desk, "Ask before combining folders that have the same name.", Adv, "HideMergeConflicts", 0, 1);
        yield return Reg("status-bar", "Hide the File Explorer status bar", Desk, "Remove the item count and selection bar at the bottom of Explorer.", Adv, "ShowStatusBar", 0, 1, "Reopen File Explorer");
        yield return User("wallpaper-quality", "Keep JPEG wallpapers at full quality", Desk, "Use 100% JPEG quality when Windows imports a new wallpaper.", @"Control Panel\Desktop", "JPEGImportQuality", 100, "Reapply your wallpaper");
        yield return Reg("dark-system", "Use a dark Windows theme", Desk, "Use the dark theme for Windows surfaces such as Start and the taskbar.", Win + @"Themes\Personalize", "SystemUsesLightTheme", 0, 1);
        yield return Reg("dark-apps", "Prefer dark mode in apps", Desk, "Set the dark theme preference for apps that follow Windows colors.", Win + @"Themes\Personalize", "AppsUseLightTheme", 0, 1);
        yield return Reg("taskbar-left", "Left-align the taskbar", Desk, "Move Start and pinned taskbar icons to the left.", Adv, "TaskbarAl", 0, 1, SignOut, 22000);
        yield return User("taskbar-labels", "Show taskbar labels", Desk, "Show window titles and keep taskbar buttons separate.", Adv, "TaskbarGlomLevel", 2, SignOut, 22631);
        yield return User("taskbar-seconds", "Show seconds in the taskbar clock", Desk, "Display seconds next to hours and minutes in the Windows 11 system tray.", Adv, "ShowSecondsInSystemClock", 1, SignOut, 22621);
        yield return User("taskbar-battery", "Show battery percentage", Desk, "Show a battery percentage in the system tray on supported Windows 11 builds and devices.", Adv, "IsBatteryPercentageEnabled", 1, SignOut, 26200);
        yield return User("taskbar-end", "Show End task on the taskbar", Desk, "Add End task to taskbar app menus. Ending an app can discard unsaved work.", Adv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, SignOut, 22631, deliberate: true);
        yield return User("taskbar-last", "Open the last active taskbar window", Desk, "A taskbar group click switches to its most recently active window.", Adv, "LastActiveClick", 1, SignOut);
        yield return Reg("taskbar-flash", "Disable taskbar flashing", Desk, "Stop taskbar buttons flashing for an app requesting attention.", Adv, "TaskbarFlashing", 0, 1, SignOut, 22000);
        yield return Reg("taskbar-share", "Hide Share this window on the taskbar", Desk, "Remove the taskbar window-sharing button used by compatible meeting apps.", Adv, "TaskbarSn", 0, 1, SignOut, 22000);
        yield return Reg("start-account", "Hide Start account notifications", Cleanup, "Reduce Microsoft account and backup prompts in Start.", Adv, "Start_AccountNotifications", 0, 1, SignOut, 22631);
        yield return User("start-new", "Hide recently added apps in Start", Desk, "Hide newly installed apps from Start recommendations.", Start, "ShowRecentList", 0, SignOut);
        yield return User("start-frequent", "Hide most-used apps", Desk, "Hide the frequently used apps list when Windows shows it in Start.", Start, "ShowFrequentList", 0, SignOut);
        yield return Reg("snap-suggest", "Disable Snap Assist suggestions", Desk, "Stop Windows suggesting other apps after snapping a window.", Adv, "SnapAssist", 0, 1);
        yield return Group("snap-layouts", "Hide Snap Layout menus", Desk, "Hide layouts at the top of the screen and over the maximize button.", SignOut, false, 22000,
            (Adv, "EnableSnapBar", 0), (Adv, "EnableSnapAssistFlyout", 0));
        yield return User("alt-tab", "Show windows only in Alt+Tab", Desk, "Keep supported browser tabs out of the Windows task switcher.", Adv, "MultiTaskingAltTabFilter", 3);
        yield return Reg("shake", "Disable title-bar shake to minimize", Desk, "Keep other windows open when you shake a window by its title bar.", Adv, "DisallowShaking", 1, 0);
        yield return Reg("printscreen", "Use Print Screen for Snipping Tool", Desk, "Open the screen snipping interface with the Print Screen key.", @"Control Panel\Keyboard", "PrintScreenKeyForSnippingEnabled", 1, 0, SignOut);
        yield return Reg("scrollbars", "Keep scrollbars visible", Desk, "Show scrollbars in apps that respect the Windows accessibility preference.", @"Control Panel\Accessibility", "DynamicScrollbars", 0, 1);
        yield return Reg("autoplay", "Disable AutoPlay", Desk, "Stop automatic prompts when removable drives or media are inserted.", Explore + @"\AutoplayHandlers", "DisableAutoplay", 1, 0);
        yield return Reg("default-printer", "Choose the default printer manually", Desk, "Stop Windows from choosing your last-used printer as the default.", @"Software\Microsoft\Windows NT\CurrentVersion\Windows", "LegacyDefaultPrinterMode", 1, 0);
        yield return Reg("phone-start", "Hide Phone Link in Start", Cleanup, "Remove the Phone Link companion panel from Start on supported Windows 11 builds.", Start + @"\Companions\Microsoft.YourPhone_8wekyb3d8bbwe", "IsEnabled", 0, 1, SignOut, 26100);

        yield return Reg("welcome", "Skip the Windows welcome screen", Cleanup, "Reduce the post-update Windows welcome experience.", Cdm, "SubscribedContent-310093Enabled", 0, 1);
        yield return Reg("windows-tips", "Turn off Windows tips", Cleanup, "Hide suggestions and tips Windows shows while you use it.", Cdm, "SubscribedContent-338389Enabled", 0, 1);
        yield return Group("lock-tips", "Hide lock-screen tips", Cleanup, "Reduce the tips and promotional overlays on supported lock screens.", null, false, 0,
            (Cdm, "SubscribedContent-338387Enabled", 0), (Cdm, "RotatingLockScreenOverlayEnabled", 0));
        yield return Group("settings-tips", "Hide Settings suggestions", Cleanup, "Reduce suggested content on Windows Settings pages.", "Reopen Windows Settings", false, 0,
            (Cdm, "SubscribedContent-338393Enabled", 0), (Cdm, "SubscribedContent-353694Enabled", 0), (Cdm, "SubscribedContent-353696Enabled", 0));
        yield return Reg("setup-prompt", "Turn off device setup reminders", Cleanup, "Reduce prompts to finish setting up a Microsoft account or other services.", Win + "UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, 1);
        yield return Reg("silent-apps", "Reduce promoted app installs", Cleanup, "Turn off the per-user preference for silent suggested installations on Windows builds that read it.", Cdm, "SilentInstalledAppsEnabled", 0, 1);
        yield return User("web-search", "Hide web suggestions in Windows Search", Cleanup, "Use the Explorer search-suggestions policy to reduce Bing results and suggestions in Start Search.", Policy + "Explorer", "DisableSearchBoxSuggestions", 1, SignOut);
        yield return User("spotlight", "Disable Windows Spotlight features", Cleanup, "Apply the user policy for Spotlight content where supported by Windows.", Policy + "CloudContent", "DisableWindowsSpotlightFeatures", 1, SignOut, enterprise: true);
        yield return Machine("consumer", "Turn off Microsoft consumer experiences", Cleanup, "Block supported Windows consumer suggestions and suggested app installs.", Policy + "CloudContent", "DisableWindowsConsumerFeatures", 1, SignOut, enterprise: true);
        yield return Machine("settings-account-ads", "Hide cloud account promotions", Cleanup, "Suppress consumer account-state content across supported Windows experiences.", Policy + "CloudContent", "DisableConsumerAccountStateContent", 1, SignOut, 22000, enterprise: true);

        yield return Machine("feedback", "Disable Windows feedback requests", Priv, "Use the Windows policy to suppress feedback notifications.", Policy + "DataCollection", "DoNotShowFeedbackNotifications", 1, managed: true);
        yield return Machine("diagnostic-optional", "Limit Windows diagnostic data to Required", Priv, "Set the documented diagnostic data policy to Required.", @"Software\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1,
            "A stricter policy, if present, stays in place", managed: true, deliberate: true);
        yield return Machine("activity-publish", "Disable publishing activity history", Priv, "Stop supported Windows features publishing new user activities.", Policy + "System", "PublishUserActivities", 0, managed: true);
        yield return Machine("activity-upload", "Disable uploading activity history", Priv, "Block activity uploads where Windows supports this policy.", Policy + "System", "UploadUserActivities", 0, managed: true);
        yield return Reg("ink-typing", "Disable sharing typing improvements", Priv, "Turn off feedback data from typing and inking to improve Windows input.", @"Software\Microsoft\Input\TIPC", "Enabled", 0, 1);
        yield return Reg("contact-ink", "Stop using contacts for inking predictions", Priv, "Stop Windows collecting contacts for its personalized input dictionary.", @"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0, 1);
        yield return Reg("inking-data", "Limit handwriting data collection", Priv, "Restrict implicit handwriting collection used by input personalization.", @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1, 0);
        yield return Reg("typing-data", "Limit text data collection", Priv, "Restrict implicit text collection used by input personalization.", @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1, 0);
        yield return User("web-language", "Hide your Windows language list from websites", Priv, "Disable website access to Windows’ language preference list.", @"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1);
        yield return Reg("online-speech", "Turn off online speech recognition", Priv, "Turn off the current account’s online speech consent. Online voice typing may become unavailable.", @"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0, 1);
        yield return Machine("uwp-background", "Block Store apps from running in the background", Priv, "Block supported Store apps from background activity. Mail, messaging, and other live updates may stop.", Policy + "AppPrivacy", "LetAppsRunInBackground", 2, Reboot, managed: true);
        yield return User("clipboard-history", "Turn off clipboard history", Priv, "Disable the current account’s Win+V clipboard history. Windows may clear saved clipboard entries.", @"Software\Microsoft\Clipboard", "EnableClipboardHistory", 0, deliberate: true);
        yield return Machine("clipboard-sync", "Block clipboard sync between devices", Priv, "Prevent cross-device clipboard synchronization through Windows.", Policy + "System", "AllowCrossDeviceClipboard", 0, managed: true);

        yield return User("recall", "Turn off Recall snapshots", AICat, "Disable saving Recall snapshots for the current account on supported Copilot+ PCs. Windows may delete existing snapshots.",
            Policy + "WindowsAI", "DisableAIDataAnalysis", 1, "Existing snapshots may be deleted", 26100, managed: true, deliberate: true);
        yield return Machine("click-to-do", "Disable Click to Do", AICat, "Hide the Click to Do feature and entry points on eligible Copilot+ PCs.", Policy + "WindowsAI", "DisableClickToDo", 1, Reboot, 26100, managed: true);

        yield return Machine("no-peer-downloads", "Turn off peer-to-peer update downloads", Net, "Use HTTP sources for Delivery Optimization instead of sharing Windows and Store downloads with peers.", Policy + "DeliveryOptimization", "DODownloadMode", 0, managed: true);
        yield return Machine("long-paths", "Enable long paths for compatible apps", SystemCat, "Let long-path-aware desktop apps work beyond the classic 260-character limit.", @"SYSTEM\CurrentControlSet\Control\FileSystem", "LongPathsEnabled", 1, Reboot);
        yield return Machine("fast-startup", "Disable Fast Startup", SystemCat, "Use a full shutdown. This does not turn off normal hibernation.", @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, "Applies on the next shutdown");
        yield return Machine("login-blur", "Disable sign-in background blur", SystemCat, "Show a clearer sign-in background instead of the acrylic blur.", Policy + "System", "DisableAcrylicBackgroundOnLogon", 1, SignOut, 18362, managed: true);
        yield return Machine("first-logon", "Skip the first sign-in animation", SystemCat, "Skip the animated introduction when a new user first signs in.", Winlogon, "EnableFirstLogonAnimation", 0);
        yield return Machine("verbose", "Show detailed Windows startup messages", SystemCat, "Show status messages during Windows sign-in, sign-out, and shutdown.", @"Software\Microsoft\Windows\CurrentVersion\Policies\System", "VerboseStatus", 1, SignOut);

        yield return EdgeRule("edge-boost", "Disable Edge Startup Boost", "Stop Edge preloading to start faster when you open it.", "StartupBoostEnabled");
        yield return EdgeRule("edge-background", "Stop Edge running after it closes", "Close background Edge processes when the last window closes. Background extensions may stop updating.", "BackgroundModeEnabled");
        yield return EdgeRule("edge-shopping", "Disable Edge shopping prompts", "Turn off Edge’s shopping assistant and coupon prompts.", "EdgeShoppingAssistantEnabled");
        yield return EdgeRule("edge-rewards", "Hide Microsoft Rewards in Edge", "Hide Microsoft Rewards entry points in the browser.", "ShowMicrosoftRewards");
        yield return EdgeRule("edge-tips", "Hide Edge feature recommendations", "Reduce Edge tips and prompts about Microsoft browser features.", "ShowRecommendationsEnabled");
        yield return EdgeRule("edge-intro", "Skip Edge’s first-run screen", "Hide the first-run experience for new Edge profiles.", "HideFirstRunExperience", 1);
        yield return EdgeRule("edge-personalization", "Disable Edge personalization reporting", "Limit Edge reporting used to personalize Microsoft advertising and experiences.", "PersonalizationReportingEnabled");
        yield return EdgeRule("edge-feedback", "Disable Edge feedback prompts", "Hide the built-in Send feedback experience for the current user.", "UserFeedbackAllowed");
        yield return EdgeRule("edge-sidebar", "Hide the Edge sidebar", "Disable the sidebar in supported Edge builds.", "HubsSidebarEnabled");
        yield return EdgeRule("edge-insider", "Hide Edge Insider promotions", "Hide promotional surfaces for Edge Insider channels.", "MicrosoftEdgeInsiderPromotionEnabled");
        yield return EdgeRule("edge-donate", "Hide Edge Wallet donation prompts", "Disable donation prompts in supported versions of Microsoft Wallet.", "WalletDonationEnabled");
        yield return EdgeRule("edge-dnt", "Send Do Not Track requests in Edge", "Send a Do Not Track header. Sites decide whether to honor it.", "ConfigureDoNotTrack", 1);
        yield return EdgeRule("edge-sleeping", "Enable sleeping tabs in Edge", "Let Edge suspend inactive tabs when it considers them idle.", "SleepingTabsEnabled", 1);
        yield return User("edge-sleep-delay", "Sleep Edge tabs after 5 minutes", Browser, "Use a five-minute inactivity timeout for sleeping tabs. Edge keeps useful background tabs awake.", Edge, "SleepingTabsTimeout", 300, RestartEdge);
        yield return Machine("cloud-search", "Disable cloud content in Windows Search", Priv, "Use the Windows Search policy to exclude supported cloud services from search results.", Policy + "Windows Search", "AllowCloudSearch", 0, SignOut, managed: true);
        yield return User("spotlight-thirdparty", "Hide third-party Spotlight suggestions", Cleanup, "Apply the supported Windows Spotlight policy for third-party suggestions.", Policy + "CloudContent", "DisableThirdPartySuggestions", 1, SignOut, enterprise: true);
        yield return User("spotlight-action", "Hide Spotlight notification suggestions", Cleanup, "Apply the supported Windows Spotlight policy for app and feature suggestions in notifications.", Policy + "CloudContent", "DisableWindowsSpotlightOnActionCenter", 1, SignOut, enterprise: true);
        yield return User("chrome-background", "Stop Chrome running after it closes", Browser, "Close Chrome background apps when the last browser window closes.", @"Software\Policies\Google\Chrome", "BackgroundModeEnabled", 0, "Restart Google Chrome");
    }

    private static Tweak User(string id, string name, string category, string info, string path, string key, int value,
        string? note = null, int min = 0, bool managed = false, bool enterprise = false, bool deliberate = false, int max = int.MaxValue) =>
        new(new UserRegistry(id, name, path, key), category, info, SavedValue.Number(value), SavedValue.Missing,
            note, min, max: max, managed: managed, enterprise: enterprise, deliberate: deliberate);

    private static Tweak Machine(string id, string name, string category, string info, string path, string key, int value,
        string? note = null, int min = 0, bool managed = false, bool enterprise = false, bool deliberate = true) =>
        new(new MachineRegistry(id, name, path, key), category, info, SavedValue.Number(value), SavedValue.Missing,
            note, min, managed: managed, enterprise: enterprise, deliberate: deliberate);

    private static Tweak Group(string id, string name, string category, string info, string? note,
        bool deliberate, int min, params (string Path, string Key, int Target)[] values)
    {
        var parts = values.Select((v, i) => (Setting)new UserRegistry(id + ":" + i, v.Key, v.Path, v.Key)).ToArray();
        return new Tweak(new BundleSetting(id, name, parts), category, info,
            SavedValue.Pack(values.Select(v => SavedValue.Number(v.Target)).ToArray()),
            SavedValue.Pack(values.Select(_ => SavedValue.Missing).ToArray()),
            note, min, deliberate: deliberate);
    }

    private static Tweak EdgeRule(string id, string name, string info, string key, int value = 0) =>
        User(id, name, Browser, info, Edge, key, value, RestartEdge);
}
