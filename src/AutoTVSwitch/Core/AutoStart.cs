using System;
using Microsoft.Win32;

namespace AutoTVSwitch.Core
{
    public static class AutoStart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "AutoTVSwitch";

        public static void Apply(bool enabled)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
                if (enabled)
                {
                    var exe = Environment.ProcessPath;
                    if (string.IsNullOrWhiteSpace(exe))
                    {
                        Logger.Warn("Could not configure startup: application path is unknown.");
                        return;
                    }
                    if (exe.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
                        return; // Development run via `dotnet run`: do not overwrite installed startup entry.
                    key.SetValue(Name, $"\"{exe}\" --tray");
                }
                else if (key.GetValue(Name) != null)
                {
                    key.DeleteValue(Name, false);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Could not update startup setting: " + ex.Message);
            }
        }
    }
}
