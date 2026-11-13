using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Vyperia.Optimizer;

internal static class IntegrationTools
{
    private const string Prefix = "env:";
    private const string Menus = @"Software\Classes\Directory\Background\shell\";
    internal static readonly Setting[] MenuSettings =
    {
        new UserRegistry("menu:label", "Vyperia desktop shortcut label", Menus + "Vyperia.Optimizer", ""),
        new UserRegistry("menu:icon", "Vyperia desktop shortcut icon", Menus + "Vyperia.Optimizer", "Icon"),
        new UserRegistry("menu:command", "Vyperia desktop shortcut command", Menus + @"Vyperia.Optimizer\command", "")
    };

    internal static Setting? Resolve(string id)
    {
        if (id.StartsWith("menu:", StringComparison.Ordinal)) return MenuSettings.FirstOrDefault(setting => setting.Id == id);
        if (!id.StartsWith(Prefix, StringComparison.Ordinal) || id.Length < 7 || id[5] != ':' || id[4] is not ('u' or 'm')) return null;
        string name = id.Substring(6);
        return ValidName(name) ? Variable(name, id[4] == 'm') : null;
    }

    internal static bool ValidName(string name) => Regex.IsMatch(name, "^[^=\\x00-\\x1f]{1,255}$", RegexOptions.CultureInvariant);

    internal static Dictionary<string, SavedValue> Variables(bool machine)
    {
        using var root = RegistryKey.OpenBaseKey(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistrySetting.View);
        using var key = root.OpenSubKey(EnvPath(machine));
        var vars = new Dictionary<string, SavedValue>(StringComparer.OrdinalIgnoreCase);
        if (key is null) return vars;
        foreach (var name in key.GetValueNames().Where(ValidName))
        {
            if (key.GetValueKind(name) is RegistryValueKind.String or RegistryValueKind.ExpandString)
                vars[name] = Variable(name, machine).Read();
        }
        return vars;
    }

    internal static Setting Variable(string name, bool machine)
    {
        if (!ValidName(name)) throw new FormatException("Enter a variable name from 1 to 255 characters without an equals sign.");
        string id = Prefix + (machine ? "m:" : "u:") + name;
        return machine ? new MachineRegistry(id, name, EnvPath(true), name) : new UserRegistry(id, name, EnvPath(false), name);
    }

    private static string EnvPath(bool machine) => machine ? @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment" : "Environment";

    internal static void NotifyEnv()
    {
        SendMessageTimeout(new IntPtr(0xffff), 0x001A, IntPtr.Zero, "Environment", 2, 1000, out _);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint msg, IntPtr wparam, string lparam, uint flags, uint timeout, out UIntPtr result);
}
