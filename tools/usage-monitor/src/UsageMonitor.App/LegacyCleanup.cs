using System;
using System.IO;
using System.Linq;
using UsageMonitor.Core;

namespace UsageMonitor.App;

internal static class LegacyCleanup
{
    public static void Run(Storage storage)
    {
        var settings = storage.LoadSettings();
        foreach (var profile in settings.Profiles.Where(p => p.Kind == "claude"))
            ClaudeSetup.RemoveLegacyHook(profile.ConfigDirectory!, profile.Id, storage);
        using var startup = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
        if (startup?.GetValue("UsageMonitor") is string command && command.Contains("UsageMonitor", StringComparison.OrdinalIgnoreCase))
            startup.DeleteValue("UsageMonitor", false);
    }
}
