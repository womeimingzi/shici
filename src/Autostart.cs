using System;
using Microsoft.Win32;

namespace Shici
{
    /// <summary>
    /// Per-user startup entry (HKCU Run). Nothing is written unless the user ticks the option in settings.
    /// Windows' own "Startup apps" switch is honoured: an entry disabled there reports as off.
    /// </summary>
    internal sealed class Autostart
    {
        internal const string ValueName = "Shici";
        private readonly string runKey, approvedKey;
        internal Autostart() : this(@"Software\Microsoft\Windows\CurrentVersion\Run", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run") { }
        internal Autostart(string runKey, string approvedKey) { this.runKey = runKey; this.approvedKey = approvedKey; }

        internal static string Command(string executable) { return "\"" + executable + "\" --background"; }

        internal string Registered()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(runKey))
                return key == null ? null : key.GetValue(ValueName) as string;
        }

        internal bool DisabledByWindows()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(approvedKey))
            {
                var data = key == null ? null : key.GetValue(ValueName) as byte[];
                // First byte 2 (or 6) = enabled, 3 (or 7) = disabled in Task Manager / Settings.
                return data != null && data.Length > 0 && (data[0] & 1) == 1;
            }
        }

        internal bool Enabled { get { return Registered() != null && !DisabledByWindows(); } }

        internal bool PointsTo(string executable)
        {
            string value = Registered();
            return value != null && string.Equals(value, Command(executable), StringComparison.OrdinalIgnoreCase);
        }

        internal void Set(bool enabled, string executable)
        {
            if (enabled)
            {
                using (var key = Registry.CurrentUser.CreateSubKey(runKey))
                    key.SetValue(ValueName, Command(executable), RegistryValueKind.String);
                // Ticking the box again should actually start it, even if it was switched off in Task Manager.
                using (var key = Registry.CurrentUser.OpenSubKey(approvedKey, true))
                    if (key != null && key.GetValue(ValueName) != null) key.DeleteValue(ValueName, false);
            }
            else
            {
                using (var key = Registry.CurrentUser.OpenSubKey(runKey, true))
                    if (key != null) key.DeleteValue(ValueName, false);
            }
        }
    }
}
