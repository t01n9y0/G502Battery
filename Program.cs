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
        private const string SettingsKey = @"Software\G502Battery";
        private const int PollMilliseconds = 30000;
        private const int UpdateMilliseconds = 30 * 60 * 1000;

        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 150 };
        private readonly BatteryReader reader = new BatteryReader();
        private readonly ToolStripMenuItem header;
        private readonly ToolStripMenuItem refresh;
        private readonly ToolStripMenuItem startup;
        private readonly ToolStripMenuItem checkUpdates;
        private readonly System.Windows.Forms.Timer updateTimer;
        private readonly TaskbarPanel panel;
        private readonly ToolStripMenuItem showPanel;
        private readonly ToolStripMenuItem resetPosition;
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
            refresh = new ToolStripMenuItem("立即更新", null, (sender, args) => Refresh());
            startup = new ToolStripMenuItem("登入 Windows 時啟動", null, (sender, args) => ToggleStartup());
            panel = new TaskbarPanel(ReadPanelSetting("PanelOffset", 0), offset => SavePanelSetting("PanelOffset", offset));
            var settings = new ToolStripMenuItem("面板設定");
            var hideFullscreen = new ToolStripMenuItem("全螢幕時隱藏面板")
            {
                CheckOnClick = true,
                Checked = ReadPanelSetting("HideFullscreen", 1) != 0
            };
            panel.SetHideInFullscreen(hideFullscreen.Checked);
            hideFullscreen.CheckedChanged += (sender, args) =>
            {
                panel.SetHideInFullscreen(hideFullscreen.Checked);
                SavePanelSetting("HideFullscreen", hideFullscreen.Checked ? 1 : 0);
            };
            showPanel = new ToolStripMenuItem("顯示工作列電量面板") { CheckOnClick = true, Checked = ReadPanelSetting("ShowPanel", 1) != 0 };
            showPanel.CheckedChanged += (sender, args) =>
            {
                panel.SetEnabled(showPanel.Checked);
                resetPosition.Enabled = showPanel.Checked;
                SavePanelSetting("ShowPanel", showPanel.Checked ? 1 : 0);
            };
            resetPosition = new ToolStripMenuItem("恢復面板位置", null, (sender, args) => panel.ResetPosition()) { Enabled = showPanel.Checked };
            settings.DropDownItems.AddRange(new ToolStripItem[] { showPanel, hideFullscreen, BuildAppearanceMenu(), resetPosition });
            menu.Items.AddRange(new ToolStripItem[]
            {
                header, new ToolStripSeparator(), refresh,
                new ToolStripMenuItem("電量與連線資訊", null, (sender, args) => ShowDetails()),
                new ToolStripSeparator(), settings, startup, new ToolStripSeparator(),
                new ToolStripMenuItem("結束", null, (sender, args) => ExitThread())
            });
            if (GitHubUpdates.Enabled)
            {
                MigrateStartupRegistration();
                checkUpdates = new ToolStripMenuItem("檢查程式更新", null, (sender, args) => CheckForUpdate(true));
                menu.Items.Insert(menu.Items.IndexOf(startup), checkUpdates);
                updateTimer = new System.Windows.Forms.Timer { Interval = 5000 };
                updateTimer.Tick += (sender, args) =>
                {
                    updateTimer.Interval = UpdateMilliseconds;
                    CheckForUpdate(false);
                };
                updateTimer.Start();
            }
            menu.Opening += (sender, args) => UpdateStartupMenu();
            tray.ContextMenuStrip = menu;
            panel.ContextMenuStrip = menu;
            tray.MouseDoubleClick += (sender, args) => { if (args.Button == MouseButtons.Left) ShowDetails(); };
            Render();
            tray.Visible = true;
            panel.SetEnabled(showPanel.Checked);
            timer.Tick += (sender, args) => Refresh();
            timer.Start();
        }

        private async void CheckForUpdate(bool interactive)
        {
            if (checkingUpdates || closing)
                return;
            checkingUpdates = true;
            checkUpdates.Enabled = false;
            try
            {
                string next = await Task.Run(() => GitHubUpdates.DownloadLatest());
                if (closing)
                    return;
                if (next != null)
                {
                    using (var currentProcess = System.Diagnostics.Process.GetCurrentProcess())
                        GitHubUpdates.Start(next, currentProcess.Id);
                    ExitThread();
                }
                else if (interactive)
                {
                    MessageBox.Show("目前已是最新版本。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception error)
            {
                if (!(error is System.Net.WebException || error is IOException || error is InvalidDataException ||
                    error is UnauthorizedAccessException || error is System.ComponentModel.Win32Exception ||
                    error is System.Runtime.Serialization.SerializationException || error is System.Xml.XmlException))
                    throw;
                if (interactive && !closing)
                    MessageBox.Show("目前無法驗證或下載新版，可以稍後再試。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            finally
            {
                checkingUpdates = false;
                if (!closing)
                    checkUpdates.Enabled = true;
            }
        }

        private ToolStripMenuItem BuildAppearanceMenu()
        {
            var menuItem = new ToolStripMenuItem("面板外觀");
            var selection = (PanelAppearance)ReadPanelSetting("PanelAppearance", (int)PanelAppearance.Dark);
            if (!Enum.IsDefined(typeof(PanelAppearance), selection))
                selection = PanelAppearance.Dark;
            panel.SetAppearance(selection);

            string[] labels = { "深色膠囊", "淺色膠囊", "薄荷綠", "極簡數字" };
            for (int index = 0; index < labels.Length; index++)
            {
                var appearance = (PanelAppearance)index;
                var option = new ToolStripMenuItem(labels[index]) { Checked = selection == appearance };
                option.Click += (sender, args) =>
                {
                    foreach (ToolStripMenuItem choice in menuItem.DropDownItems)
                        choice.Checked = choice == option;
                    panel.SetAppearance(appearance);
                    SavePanelSetting("PanelAppearance", (int)appearance);
                };
                menuItem.DropDownItems.Add(option);
            }
            return menuItem;
        }

        private async void Refresh()
        {
            if (probing || closing)
                return;
            timer.Stop();
            probing = true;
            refresh.Enabled = false;
            refresh.Text = "更新中…";
            var result = await Task.Run(() => ProbeSafely(reader));
            if (closing)
                return;

            current = result;
            if (current.Battery != null && current.Battery.Percent.HasValue)
            {
                lastReading = current.Battery;
                lastReadingAt = DateTime.Now;
            }
            Render();
            refresh.Text = "立即更新";
            refresh.Enabled = true;
            probing = false;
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
                details.AppendLine().AppendLine().Append("請確認接收器已插入，移動滑鼠喚醒後再按「立即更新」。");
            }
            if (current.Devices.Count > 0)
                details.AppendLine().AppendLine().Append(string.Join(Environment.NewLine, current.Devices));
            MessageBox.Show(details.ToString(), Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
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

        private static int ReadPanelSetting(string name, int fallback)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(SettingsKey))
                    return key == null ? fallback : (key.GetValue(name) as int?) ?? fallback;
            }
            catch (Exception error)
            {
                if (!IsRegistryFailure(error))
                    throw;
                return fallback;
            }
        }

        private static void SavePanelSetting(string name, int value)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(SettingsKey))
                    key.SetValue(name, value, RegistryValueKind.DWord);
            }
            catch (Exception error)
            {
                if (!IsRegistryFailure(error))
                    throw;
                MessageBox.Show("Windows 無法儲存工作列面板設定。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private static bool IsRegistryFailure(Exception error)
        {
            return error is UnauthorizedAccessException || error is System.Security.SecurityException || error is IOException;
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
                if (!IsRegistryFailure(error))
                    throw;
            }
        }

        private void UpdateStartupMenu()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    startup.Checked = key != null && string.Equals(key.GetValue(RunValue) as string, StartupCommand, StringComparison.OrdinalIgnoreCase);
            }
            catch (System.Security.SecurityException)
            {
                startup.Enabled = false;
            }
            catch (UnauthorizedAccessException)
            {
                startup.Enabled = false;
            }
        }

        private void ToggleStartup()
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (startup.Checked)
                        key.DeleteValue(RunValue, false);
                    else
                        key.SetValue(RunValue, StartupCommand, RegistryValueKind.String);
                }
            }
            catch (Exception error)
            {
                if (!IsRegistryFailure(error))
                    throw;
                MessageBox.Show("Windows 無法儲存自動啟動設定。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            UpdateStartupMenu();
        }

        protected override void ExitThreadCore()
        {
            closing = true;
            timer.Stop();
            if (updateTimer != null)
                updateTimer.Stop();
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
                using (var foreground = new SolidBrush(Color.White))
                using (var dim = new SolidBrush(Color.FromArgb(130, 149, 169)))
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
                            graphics.FillRectangle(stale ? dim : foreground, x, y, pixel, pixel);
                            if (stale)
                                graphics.FillRectangle(foreground, x, y, pixel - 1, pixel - 1);
                        }
                    }
                    graphics.FillRectangle(track, 6, 24, 20, 3);
                    if (percent.HasValue || charging)
                    {
                        int bar = Math.Max(1, (int)Math.Round((percent ?? 100) / 5.0));
                        if (!stale)
                            graphics.FillRectangle(fill, 6, 24, bar, 3);
                        else
                            for (int segment = 0; segment < bar; segment += 4)
                                graphics.FillRectangle(fill, 6 + segment, 24, Math.Min(2, bar - segment), 3);
                    }
                }
            }
            return bitmap;
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);
    }
}
