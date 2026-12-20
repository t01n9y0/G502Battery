using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("G502 Battery")]
[assembly: System.Reflection.AssemblyDescription("G502 滑鼠電量")]
[assembly: System.Reflection.AssemblyProduct("G502 滑鼠電量")]

namespace G502Battery
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--probe")
            {
                var result = TrayContext.ProbeSafely(new BatteryReader());
                File.WriteAllText(args[1], TrayContext.Describe(result) + Environment.NewLine + string.Join(Environment.NewLine, result.Devices), Encoding.UTF8);
                return;
            }

            if (GitHubUpdates.HandOffAtStartup(Application.ExecutablePath, args))
                return;

            bool firstInstance;
            using (var mutex = new Mutex(true, "Local\\G502BatteryTray", out firstInstance))
            {
                if (!firstInstance)
                    return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var tray = new TrayContext())
                    Application.Run(tray);
            }
        }
    }

    internal sealed class TrayContext : ApplicationContext
    {
        private const string Title = "G502 滑鼠電量";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "G502BatteryTray";
        private const int PollMilliseconds = 30000;

        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 150 };
        private readonly BatteryReader reader = new BatteryReader();
        private readonly ToolStripMenuItem header;
        private readonly ToolStripMenuItem refresh;
        private readonly System.Windows.Forms.Timer updateTimer;
        private readonly TaskbarPanel panel;
        private PanelSettings panelSettings;
        private SettingsWindow settingsWindow;
        private DateTime? lastUpdateCheck;
        private string pendingUpdate;
        private ProbeResult current = new ProbeResult { Status = "正在尋找滑鼠…" };
        private Icon icon;
        private string iconKey;
        private BatteryReading lastReading;
        private DateTime lastReadingAt;
        private bool probing;
        private bool closing;
        private bool checkingUpdates;

        internal TrayContext()
        {
            header = new ToolStripMenuItem { Enabled = false };
            refresh = new ToolStripMenuItem("立即讀取電量", null, (sender, args) => Refresh());
            panelSettings = PanelSettings.Load();
            panel = new TaskbarPanel(panelSettings, SaveOffset);
            menu.Items.AddRange(new ToolStripItem[]
            {
                header, new ToolStripSeparator(), refresh,
                new ToolStripMenuItem("設定…", null, (sender, args) => OpenSettings()),
                new ToolStripSeparator(), new ToolStripMenuItem("結束", null, (sender, args) => ExitThread())
            });
            if (GitHubUpdates.Enabled)
            {
                MigrateStartupRegistration();
                lastUpdateCheck = UpdateSchedule.Load();
                updateTimer = new System.Windows.Forms.Timer();
                updateTimer.Tick += (sender, args) => CheckForUpdate(false);
                ScheduleUpdateCheck();
            }
            tray.ContextMenuStrip = menu;
            panel.ContextMenuStrip = menu;
            tray.MouseDoubleClick += (sender, args) => { if (args.Button == MouseButtons.Left) OpenSettings(); };
            Render();
            tray.Visible = true;
            panel.SetEnabled(panelSettings.Visible);
            timer.Tick += (sender, args) => Refresh();
            timer.Start();
        }

        private void OpenSettings()
        {
            if (settingsWindow != null)
            {
                if (settingsWindow.WindowState == FormWindowState.Minimized)
                    settingsWindow.WindowState = FormWindowState.Normal;
                settingsWindow.Activate();
                return;
            }

            settingsWindow = new SettingsWindow(panelSettings, IsStartupEnabled(), ApplySettings, Refresh,
                ShowDetails, () => CheckForUpdate(true));
            settingsWindow.FormClosed += (sender, args) =>
            {
                settingsWindow = null;
                if (pendingUpdate != null && !closing)
                {
                    pendingUpdate = null;
                    CheckForUpdate(true);
                }
            };
            Render();
            settingsWindow.SetUpdateStatus(lastUpdateCheck, checkingUpdates);
            settingsWindow.Show();
        }

        private bool ApplySettings(PanelSettings value, bool startup)
        {
            if (!value.Save())
            {
                MessageBox.Show(settingsWindow, "Windows 無法儲存面板設定。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            panelSettings = value;
            panel.ApplySettings(value);
            return SetStartup(startup);
        }

        private void SaveOffset(int offset)
        {
            panelSettings.Offset = offset;
            AppSettings.Write(key => key.SetValue("PanelOffset", offset));
            if (settingsWindow != null)
                settingsWindow.SetPanelOffset(offset);
        }

        private void ScheduleUpdateCheck()
        {
            if (closing || updateTimer == null)
                return;
            updateTimer.Stop();
            var delay = UpdateSchedule.Remaining(lastUpdateCheck, DateTime.UtcNow);
            updateTimer.Interval = Math.Max(5000, (int)Math.Ceiling(delay.TotalMilliseconds));
            updateTimer.Start();
        }

        private async void CheckForUpdate(bool interactive)
        {
            if (!GitHubUpdates.Enabled || checkingUpdates || closing)
                return;
            if (!interactive && UpdateSchedule.Remaining(lastUpdateCheck, DateTime.UtcNow) > TimeSpan.Zero)
            {
                ScheduleUpdateCheck();
                return;
            }

            updateTimer.Stop();
            checkingUpdates = true;
            lastUpdateCheck = DateTime.UtcNow;
            UpdateSchedule.Save(lastUpdateCheck.Value);
            if (settingsWindow != null)
                settingsWindow.SetUpdateStatus(lastUpdateCheck, true);

            try
            {
                string next = await Task.Run(() => GitHubUpdates.DownloadLatest());
                if (closing)
                    return;
                if (next != null)
                {
                    if (settingsWindow != null)
                    {
                        pendingUpdate = next;
                        if (interactive)
                            MessageBox.Show(settingsWindow, "新版已下載，關閉設定視窗後就會更新。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    using (var currentProcess = System.Diagnostics.Process.GetCurrentProcess())
                        GitHubUpdates.Start(next, currentProcess.Id);
                    ExitThread();
                }
                else if (interactive)
                {
                    MessageBox.Show(settingsWindow, "目前已是最新版本。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception error)
            {
                if (!(error is System.Net.WebException || error is IOException || error is InvalidDataException ||
                    error is UnauthorizedAccessException || error is System.ComponentModel.Win32Exception ||
                    error is System.Runtime.Serialization.SerializationException || error is System.Xml.XmlException))
                    throw;
                if (interactive && !closing)
                    MessageBox.Show(settingsWindow, "目前無法驗證或下載新版，可以稍後再試。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            finally
            {
                checkingUpdates = false;
                if (settingsWindow != null)
                    settingsWindow.SetUpdateStatus(lastUpdateCheck, false);
                ScheduleUpdateCheck();
            }
        }

        private async void Refresh()
        {
            if (probing || closing)
                return;
            timer.Stop();
            probing = true;
            refresh.Enabled = false;
            refresh.Text = "讀取中…";
            Render();
            var result = await Task.Run(() => ProbeSafely(reader));
            if (closing)
                return;

            current = result;
            if (current.Battery != null && current.Battery.Percent.HasValue)
            {
                lastReading = current.Battery;
                lastReadingAt = DateTime.Now;
            }
            refresh.Text = "立即讀取電量";
            refresh.Enabled = true;
            probing = false;
            Render();
            timer.Interval = PollMilliseconds;
            timer.Start();
        }

        internal static ProbeResult ProbeSafely(BatteryReader reader)
        {
            try
            {
                return reader.Probe();
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                var result = new ProbeResult { Status = "無法查詢 Windows HID 裝置" };
                result.Devices.Add("Windows 錯誤代碼 " + error.NativeErrorCode);
                return result;
            }
        }

        private void Render()
        {
            bool stale = current.UsePreviousPercentage(lastReading);
            var reading = stale ? lastReading : current.Battery;
            int? percent = reading == null ? null : reading.Percent;
            bool charging = !stale && reading != null && reading.State == ChargeState.Charging;
            var text = percent.HasValue ? percent.Value.ToString(CultureInfo.InvariantCulture) : "--";
            string newIconKey = text + (stale ? "~" : charging ? "+" : "");
            if (newIconKey != iconKey)
            {
                var newIcon = TrayIcon.Create(text, percent, charging, stale);
                tray.Icon = newIcon;
                if (icon != null)
                    icon.Dispose();
                icon = newIcon;
                iconKey = newIconKey;
            }
            header.Text = stale ? "G502 · " + DescribePreviousPercentage() : Describe(current);
            tray.Text = header.Text.Length <= 63 ? header.Text : header.Text.Substring(0, 62) + "…";
            panel.SetReading(percent, charging, stale, header.Text);
            if (settingsWindow != null)
                settingsWindow.SetReading(header.Text, percent, probing);
        }

        private string DescribePreviousPercentage()
        {
            return "上次量測 " + lastReading.Percent.Value + "%" + (lastReading.Estimated ? "（估算）" : "") +
                " · " + lastReadingAt.ToString("HH:mm");
        }

        internal static string Describe(ProbeResult result)
        {
            var reading = result.Battery;
            if (reading == null)
                return "G502 · " + result.Status;

            string status = reading.Percent.HasValue ? reading.Percent.Value + "%" : reading.Level ?? "百分比暫無資料";
            if (reading.Estimated)
                status += "（估算）";
            if (reading.State == ChargeState.Charging)
                status += " · 充電中";
            else if (reading.State == ChargeState.Full)
                status += " · 已充滿";
            else if (reading.State == ChargeState.PluggedIn)
                status += " · 已接上電源";
            return reading.Name + " · " + status;
        }

        private void ShowDetails()
        {
            var details = new StringBuilder(Describe(current));
            if (current.Battery != null && current.Battery.Millivolts.HasValue)
                details.AppendLine().Append("電池電壓 ").Append(current.Battery.Millivolts).Append(" mV");
            if (lastReading != null && (current.Battery == null || !current.Battery.Percent.HasValue))
                details.AppendLine().Append(DescribePreviousPercentage());
            if (current.Battery == null)
            {
                details.AppendLine().AppendLine().Append("請確認接收器已插入，移動滑鼠喚醒後再按「立即讀取電量」。");
            }
            if (current.Devices.Count > 0)
                details.AppendLine().AppendLine().Append(string.Join(Environment.NewLine, current.Devices));
            MessageBox.Show(settingsWindow, details.ToString(), Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private static string StartupCommand
        {
            get
            {
                string executable = GitHubUpdates.Enabled && File.Exists(GitHubUpdates.LauncherPath)
                    ? GitHubUpdates.LauncherPath : Application.ExecutablePath;
                return "\"" + executable + "\"";
            }
        }

        private static void MigrateStartupRegistration()
        {
            if (!File.Exists(GitHubUpdates.LauncherPath))
                return;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    string registered = key == null ? null : key.GetValue(RunValue) as string;
                    if (!string.IsNullOrEmpty(registered) && !string.Equals(registered, StartupCommand, StringComparison.OrdinalIgnoreCase))
                        key.SetValue(RunValue, StartupCommand, RegistryValueKind.String);
                }
            }
            catch (Exception error)
            {
                if (!AppSettings.IsRegistryFailure(error))
                    throw;
            }
        }

        private static bool IsStartupEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && string.Equals(key.GetValue(RunValue) as string, StartupCommand, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception error)
            {
                if (!AppSettings.IsRegistryFailure(error))
                    throw;
                return false;
            }
        }

        private bool SetStartup(bool enabled)
        {
            if (enabled == IsStartupEnabled())
                return true;
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (enabled)
                        key.SetValue(RunValue, StartupCommand, RegistryValueKind.String);
                    else
                        key.DeleteValue(RunValue, false);
                }
                return true;
            }
            catch (Exception error)
            {
                if (!AppSettings.IsRegistryFailure(error))
                    throw;
                MessageBox.Show(settingsWindow, "Windows 無法儲存自動啟動設定。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
        }

        protected override void ExitThreadCore()
        {
            closing = true;
            timer.Stop();
            if (updateTimer != null)
                updateTimer.Stop();
            if (settingsWindow != null)
                settingsWindow.Close();
            panel.SetEnabled(false);
            tray.Visible = false;
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                closing = true;
                timer.Dispose();
                if (updateTimer != null)
                    updateTimer.Dispose();
                if (settingsWindow != null)
                    settingsWindow.Dispose();
                panel.Dispose();
                tray.Dispose();
                menu.Dispose();
                if (icon != null)
                    icon.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class TrayIcon
    {
        // Each glyph is drawn on a five-row grid so the tray can fit all three digits in 100.
        private static readonly int[] Glyphs =
        {
            0x7B6F, 0x2C97, 0x73E7, 0x73CF, 0x5BC9, 0x79CF, 0x79EF, 0x7249, 0x7BEF, 0x7BCF, 0x01C0
        };

        internal static Icon Create(string text, int? percent, bool charging, bool stale)
        {
            using (var bitmap = Draw(text, percent, charging, stale))
            {
                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (var original = Icon.FromHandle(handle))
                        return (Icon)original.Clone();
                }
                finally
                {
                    DestroyIcon(handle);
                }
            }
        }

        internal static Bitmap Draw(string text, int? percent, bool charging, bool stale)
        {
            var bitmap = new Bitmap(32, 32);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color accent = charging ? Color.FromArgb(106, 225, 255) : stale || !percent.HasValue ? Color.FromArgb(165, 179, 195) :
                    percent.Value <= 15 ? Color.FromArgb(255, 137, 145) : percent.Value <= 30 ? Color.FromArgb(255, 208, 119) : Color.FromArgb(103, 228, 180);
                using (var background = new SolidBrush(Color.FromArgb(27, 37, 50)))
                using (var outline = new Pen(Color.FromArgb(146, 166, 185), 1f))
                using (var foreground = new SolidBrush(stale ? Color.FromArgb(191, 191, 191) : Color.White))
                using (var fill = new SolidBrush(accent))
                using (var track = new SolidBrush(Color.FromArgb(79, 96, 112)))
                using (var shape = new GraphicsPath())
                {
                    shape.AddArc(1, 2, 9, 9, 180, 90);
                    shape.AddArc(22, 2, 9, 9, 270, 90);
                    shape.AddArc(22, 21, 9, 9, 0, 90);
                    shape.AddArc(1, 21, 9, 9, 90, 90);
                    shape.CloseFigure();
                    graphics.FillPath(background, shape);
                    graphics.DrawPath(outline, shape);
                    graphics.SmoothingMode = SmoothingMode.None;
                    int pixel = text.Length == 3 ? 2 : 3;
                    int advance = pixel * 4;
                    int start = (32 - (advance * text.Length - pixel)) / 2;
                    int top = (25 - pixel * 5) / 2;
                    for (int index = 0; index < text.Length; index++)
                    {
                        int glyph = Glyphs[text[index] == '-' ? 10 : text[index] - '0'];
                        for (int cell = 0; cell < 15; cell++)
                        {
                            if ((glyph & (1 << (14 - cell))) == 0)
                                continue;
                            int x = start + advance * index + cell % 3 * pixel;
                            int y = top + cell / 3 * pixel;
                            graphics.FillRectangle(foreground, x, y, pixel, pixel);
                        }
                    }
                    graphics.FillRectangle(track, 6, 24, 20, 3);
                    if (percent.HasValue || charging)
                    {
                        int bar = Math.Max(1, (int)Math.Round((percent ?? 100) / 5.0));
                        graphics.FillRectangle(fill, 6, 24, bar, 3);
                    }
                }
            }
            return bitmap;
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);
    }
}
