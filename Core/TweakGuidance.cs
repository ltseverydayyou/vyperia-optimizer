using System;
using System.Collections.Generic;

namespace Vyperia.Optimizer;

internal enum TweakRecommendation { Recommended, Optional, Situational, Avoid }

internal static class TweakGuidance
{
    // Only low-risk, broadly useful changes are promoted. Never infer a performance
    // gain or hardware capability from the tweak's category or the presence of a registry value.
    private static readonly HashSet<string> Recommended = new(StringComparer.OrdinalIgnoreCase)
    {
        "game-mode", "extensions", "advertising-id", "tailored-experiences", "app-tracking",
        "contact-ink", "inking-data", "typing-data", "web-language",
        "welcome", "windows-tips", "settings-tips", "explorer-ads", "setup-prompt",
        "silent-apps", "start-account", "consumer", "settings-account-ads",
        "feedback", "edge-shopping", "edge-rewards", "edge-tips", "edge-personalization",
        "edge-feedback", "edge-insider", "edge-donate", "edge-sleeping",
        "chrome-telemetry", "firefox-telemetry", "firefox-studies",
        "brave-stats", "brave-p3a", "brave-url-metrics", "brave-metrics",
        "edge-no-default-campaign", "edge-no-default-browser-check"
    };
    private static readonly HashSet<string> Avoid = new(StringComparer.OrdinalIgnoreCase)
    {
        "no-smartscreen", "no-vbs-policy", "no-restore-policy", "auto-update", "store-app-updates",
        "disable-storage-sense", "no-smb2-server", "secondary-logon",
        "device-association-service", "biometrics-service", "smartcard-service", "bluetooth-service",
        "disable-toast", "disable-app-compat-inventory", "compat-assist"
    };

    internal static TweakRecommendation Classify(Tweak tweak)
    {
        string id=tweak.Setting.Id;
        if(Avoid.Contains(id))return TweakRecommendation.Avoid;
        if(Recommended.Contains(id))return TweakRecommendation.Recommended;
        if(tweak.Deliberate||tweak.Setting.NeedsAdmin||tweak.Category=="Windows services"||
            tweak.Category=="Windows Update"||id.StartsWith("permission-",StringComparison.OrdinalIgnoreCase)||
            id is "recent-files" or "online-speech" or "clipboard-history" or "recall" or "capture" or "game-capture" or "disable-mouse-acceleration")
            return TweakRecommendation.Situational;
        return TweakRecommendation.Optional;
    }

    internal static string Label(TweakRecommendation recommendation)=>recommendation switch
    {
        TweakRecommendation.Recommended=>"Recommended",
        TweakRecommendation.Optional=>"Optional",
        TweakRecommendation.Situational=>"Situational",
        _=>"Not recommended"
    };

    internal static string Explain(Tweak tweak)=>Classify(tweak) switch
    {
        TweakRecommendation.Recommended=> "Generally useful, low-risk preference on compatible systems. Not a guaranteed FPS increase.",
        TweakRecommendation.Optional=> "Personal preference or feature customization; enable only if you prefer the result.",
        TweakRecommendation.Situational=> "Useful for a specific workload or privacy need. Review the side effects and compatibility before applying.",
        _=> "May weaken security, recovery or important Windows functionality. Leave unchanged for routine optimization."
    };

    internal static string Value(SavedValue? value)
    {
        if(value is null)return "Unavailable";
        return value.Kind switch
        {
            "absent"=>"Windows default",
            "bundle"=>"Multiple settings",
            "binary"=>"Binary policy",
            "plan"=>"Power plan",
            _=>value.Data.Length>28?value.Data.Substring(0,25)+"…":value.Data.Length==0?"Empty string":value.Data
        };
    }
}
