using System;
using System.Drawing;
using System.IO;
using Microsoft.Win32;

namespace G502Battery
{
    internal enum PanelAppearance { Dark, Light, Mint, Compact }
    internal enum PanelPlacement { Tray, Center, Start }

    internal sealed class PanelSettings
    {
        internal PanelAppearance Appearance;
        internal PanelPlacement Placement;
        internal int Offset;
        internal int Scale;
        internal int FontSize;
        internal string FontName;
        internal bool ShowBorder;
        internal bool ShowIcon;
        internal bool ShowModel;
        internal bool Visible;
        internal bool HideFullscreen;
        internal Color? Background;
        internal Color? Text;
        internal Color? Border;
        internal Color? Icon;

        internal static PanelSettings Load()
        {
            return AppSettings.Read(key =>
            {
                var appearance = Clamp(AppSettings.ReadInt(key, "PanelAppearance", 0), 0, 3);
                var compact = appearance == (int)PanelAppearance.Compact;
                return new PanelSettings
                {
                    Appearance = (PanelAppearance)appearance,
                    Placement = (PanelPlacement)Clamp(AppSettings.ReadInt(key, "PanelPlacement", 0), 0, 2),
                    Offset = Clamp(AppSettings.ReadInt(key, "PanelOffset", 0), -2000, 2000),
                    Scale = Clamp(AppSettings.ReadInt(key, "PanelScale", 100), 65, 180),
                    FontSize = Clamp(AppSettings.ReadInt(key, "PanelFontSize", compact ? 16 : 14), 10, 26),
                    FontName = key == null ? "Segoe UI" : key.GetValue("PanelFontName") as string ?? "Segoe UI",
                    ShowBorder = AppSettings.ReadInt(key, "PanelBorderVisible", 1) != 0,
                    ShowIcon = AppSettings.ReadInt(key, "PanelIconVisible", compact ? 0 : 1) != 0,
                    ShowModel = AppSettings.ReadInt(key, "PanelModelVisible", compact ? 0 : 1) != 0,
                    Visible = AppSettings.ReadInt(key, "ShowPanel", 1) != 0,
                    HideFullscreen = AppSettings.ReadInt(key, "HideFullscreen", 1) != 0,
                    Background = ReadColor(key, "PanelBackground"),
                    Text = ReadColor(key, "PanelText"),
                    Border = ReadColor(key, "PanelBorder"),
                    Icon = ReadColor(key, "PanelIcon")
                };
            });
        }

        internal bool Save()
        {
            return AppSettings.Write(key =>
            {
                key.SetValue("PanelAppearance", (int)Appearance);
                key.SetValue("PanelPlacement", (int)Placement);
                key.SetValue("PanelOffset", Offset);
                key.SetValue("PanelScale", Scale);
                key.SetValue("PanelFontSize", FontSize);
                key.SetValue("PanelFontName", FontName);
                key.SetValue("PanelBorderVisible", ShowBorder ? 1 : 0);
                key.SetValue("PanelIconVisible", ShowIcon ? 1 : 0);
                key.SetValue("PanelModelVisible", ShowModel ? 1 : 0);
                key.SetValue("ShowPanel", Visible ? 1 : 0);
                key.SetValue("HideFullscreen", HideFullscreen ? 1 : 0);
                SaveColor(key, "PanelBackground", Background);
                SaveColor(key, "PanelText", Text);
                SaveColor(key, "PanelBorder", Border);
                SaveColor(key, "PanelIcon", Icon);
            });
        }

        private static int Clamp(int value, int min, int max) { return Math.Max(min, Math.Min(max, value)); }

        private static Color? ReadColor(RegistryKey key, string name)
        {
            int rgb = AppSettings.ReadInt(key, name, -1);
            return rgb >= 0 && rgb <= 0xFFFFFF ? Color.FromArgb(255, Color.FromArgb(rgb)) : (Color?)null;
        }

        private static void SaveColor(RegistryKey key, string name, Color? color)
        {
            if (color.HasValue)
                key.SetValue(name, color.Value.ToArgb() & 0xFFFFFF);
            else
                key.DeleteValue(name, false);
        }
    }

    internal static class AppSettings
    {
        private const string SettingsKey = @"Software\G502Battery";
        internal static bool IsRegistryFailure(Exception e)
        {
            return e is UnauthorizedAccessException || e is System.Security.SecurityException || e is IOException;
        }

        internal static T Read<T>(Func<RegistryKey, T> reader)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(SettingsKey))
                    return reader(key);
            }
            catch (Exception error)
            {
                if (!IsRegistryFailure(error))
                    throw;
                return reader(null);
            }
        }

        internal static int ReadInt(RegistryKey key, string name, int fallback)
        {
            return key == null ? fallback : (key.GetValue(name) as int?) ?? fallback;
        }

        internal static bool Write(Action<RegistryKey> writer)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(SettingsKey))
                    writer(key);
                return true;
            }
            catch (Exception error)
            {
                if (!IsRegistryFailure(error))
                    throw;
                return false;
            }
        }
    }

    internal static class UpdateSchedule
    {
        private const string LastCheckKey = "LastGitHubCheckUtc";
        private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

        internal static DateTime? Load()
        {
            return AppSettings.Read(key =>
            {
                var ticks = key == null ? 0 : (key.GetValue(LastCheckKey) as long?) ?? 0;
                return ticks > 0 && ticks <= DateTime.MaxValue.Ticks ? new DateTime(ticks, DateTimeKind.Utc) : (DateTime?)null;
            });
        }

        internal static void Save(DateTime time)
        {
            AppSettings.Write(key => key.SetValue(LastCheckKey, time.Ticks, RegistryValueKind.QWord));
        }

        internal static TimeSpan Remaining(DateTime? lastCheck, DateTime now)
        {
            if (!lastCheck.HasValue || lastCheck.Value > now)
                return TimeSpan.Zero;
            var elapsed = now - lastCheck.Value;
            return elapsed >= Interval ? TimeSpan.Zero : Interval - elapsed;
        }
    }
}
