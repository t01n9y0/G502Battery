using System;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace G502Battery
{
    internal sealed class SettingsWindow : Form
    {
        private readonly ComboBox theme = Choice(140, "深色膠囊", "淺色膠囊", "薄荷綠", "極簡數字", "深藍方框", "暖沙米白", "薰衣草", "珊瑚橘", "石墨直角");
        private readonly ComboBox placement = Choice(166, "靠系統匣左側", "工作列中央", "工作列起點");
        private readonly ComboBox iconStyle = Choice(156, "細框電池", "實心電池", "三格電池", "圓角電池", "直立電池", "圓環電量", "閃電圖示");
        private readonly ComboBox fontName = Choice(156);
        private readonly NumericUpDown fontSize = Number(10, 26, 1, 56);
        private readonly NumericUpDown iconSize = Number(8, 36, 1, 64);
        private readonly NumericUpDown labelSize = Number(8, 28, 1, 64);
        private readonly NumericUpDown numberGap = Number(0, 40, 1, 64);
        private readonly NumericUpDown trailingGap = Number(0, 40, 1, 64);
        private readonly NumericUpDown numberX = Number(-PanelSettings.HorizontalLimit, PanelSettings.HorizontalLimit, 1, 64);
        private readonly NumericUpDown numberY = Number(-PanelSettings.VerticalLimit, PanelSettings.VerticalLimit, 1, 64);
        private readonly TextBox labelText = new TextBox { Width = 156, MaxLength = PanelSettings.LabelLimit, AccessibleName = "自訂標籤文字", Margin = new Padding(0, 2, 8, 0) };
        private readonly NumericUpDown scale = Number(65, 180, 5, 66);
        private readonly NumericUpDown offset = Number(-2000, 2000, 4, 76);
        private readonly CheckBox showBorder = Check("顯示外框");
        private readonly CheckBox showIcon = Check("顯示電池圖示");
        private readonly CheckBox showModel = Check("顯示標籤");
        private readonly CheckBox showPanel = Check("顯示工作列面板");
        private readonly CheckBox hideFullscreen = Check("全螢幕時隱藏面板");
        private readonly CheckBox startWithWindows = Check("登入 Windows 時啟動");
        private readonly Label batteryStatus = new Label { AutoSize = true, MaximumSize = new Size(555, 0), Padding = new Padding(0, 4, 0, 0) };
        private readonly Label lastCheck = new Label { AutoSize = true, ForeColor = Color.FromArgb(88, 99, 115), Margin = new Padding(0, 8, 0, 0) };
        private readonly Label applyStatus = new Label { AutoSize = true, ForeColor = Color.FromArgb(70, 92, 110), Margin = new Padding(4, 8, 0, 0) };
        private readonly Button refresh;
        private readonly Button checkUpdates;
        private readonly PanelPreview preview;
        private readonly Button[] colorButtons;
        private readonly Color?[] colors;
        private readonly Icon windowIcon;

        internal SettingsWindow(PanelSettings initial, bool startup, Func<PanelSettings, bool, bool> apply,
            Action refreshBattery, Action showDetails, Action checkForUpdates)
        {
            Text = "G502 Battery 設定";
            windowIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (windowIcon != null)
                Icon = windowIcon;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(650, 545);
            MinimumSize = new Size(626, 525);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft JhengHei UI", 10f);
            MaximizeBox = false;
            BackColor = Color.FromArgb(247, 249, 252);
            ForeColor = Color.FromArgb(29, 41, 57);

            theme.SelectedIndex = (int)initial.Appearance;
            placement.SelectedIndex = (int)initial.Placement;
            iconStyle.SelectedIndex = (int)initial.IconStyle;
            scale.Value = initial.Scale;
            fontSize.Value = initial.FontSize;
            iconSize.Value = initial.IconSize;
            labelText.Text = initial.LabelText;
            labelSize.Value = initial.LabelSize;
            numberGap.Value = initial.NumberGap;
            trailingGap.Value = initial.TrailingGap;
            numberX.Value = initial.NumberOffsetX;
            numberY.Value = initial.NumberOffsetY;
            offset.Value = initial.Offset;
            using (var fonts = new InstalledFontCollection())
                fontName.Items.AddRange(fonts.Families.Select(family => family.Name).OrderBy(name => name).ToArray());
            if (!fontName.Items.Contains(initial.FontName))
                fontName.Items.Add(initial.FontName);
            fontName.SelectedItem = initial.FontName;
            showBorder.Checked = initial.ShowBorder;
            showIcon.Checked = initial.ShowIcon;
            showModel.Checked = initial.ShowModel;
            showPanel.Checked = initial.Visible;
            hideFullscreen.Checked = initial.HideFullscreen;
            startWithWindows.Checked = startup;

            colors = new[] { initial.Background, initial.Text, initial.Border, initial.Icon };
            colorButtons = new[] { ColorButton("底色", 0), ColorButton("數字", 1), ColorButton("外框", 2), ColorButton("圖示", 3) };
            preview = new PanelPreview { Dock = DockStyle.Fill, Margin = new Padding(0, 5, 0, 1) };
            refresh = Button("立即讀取電量", refreshBattery);
            checkUpdates = Button("檢查程式更新", checkForUpdates);
            checkUpdates.Enabled = GitHubUpdates.Enabled;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 13, 20, 12), ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 63));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 113));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            var heading = new Label { Text = "G502 Battery", AutoSize = true, Font = new Font("Segoe UI", 17f, FontStyle.Bold), Margin = Padding.Empty };
            var header = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
            header.Controls.Add(heading);
            header.Controls.Add(batteryStatus);
            root.Controls.Add(header, 0, 0);

            var tabs = new TabControl { Dock = DockStyle.Fill, Margin = Padding.Empty };
            tabs.TabPages.Add(BuildAppearance());
            tabs.TabPages.Add(BuildContent());
            tabs.TabPages.Add(BuildGeneral(showDetails));
            root.Controls.Add(tabs, 0, 1);
            root.Controls.Add(preview, 0, 2);

            var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 7, 0, 0) };
            footer.Controls.Add(Button("關閉", Close));
            var applyButton = Button("套用設定", () =>
            {
                applyStatus.Text = apply(ReadControls(), startWithWindows.Checked) ? "設定已儲存" : "部分設定未儲存";
            });
            footer.Controls.Add(applyButton);
            footer.Controls.Add(applyStatus);
            root.Controls.Add(footer, 0, 3);
            Controls.Add(root);
            AcceptButton = applyButton;

            theme.SelectedIndexChanged += (s, e) =>
            {
                bool compact = theme.SelectedIndex == (int)PanelAppearance.Compact;
                showIcon.Checked = !compact;
                showModel.Checked = !compact;
                fontSize.Value = compact ? 16 : 14;
                ResetColors();
            };
            foreach (var choice in new[] { placement, fontName, iconStyle })
                choice.SelectedIndexChanged += (s, e) => RefreshPreview();
            foreach (var number in new[] { scale, offset, fontSize, iconSize, labelSize, numberGap, trailingGap, numberX, numberY })
                number.ValueChanged += (s, e) => RefreshPreview();
            labelText.TextChanged += (s, e) => RefreshPreview();
            foreach (var check in new[] { showBorder, showIcon, showModel, showPanel, hideFullscreen, startWithWindows })
                check.CheckedChanged += (s, e) => RefreshPreview();
            RefreshPreview();
        }

        private TabPage BuildAppearance()
        {
            var page = new TabPage("外觀與位置") { BackColor = Color.White, AutoScroll = true, Padding = new Padding(12) };
            var rows = Rows();
            AddRow(rows, "面板樣式", theme, showBorder);
            AddRow(rows, "顏色", colorButtons[0], colorButtons[1], colorButtons[2], colorButtons[3], Button("使用主題配色", ResetColors));
            AddRow(rows, "面板大小", scale, InlineLabel("%"));
            AddRow(rows, "位置", placement, offset, InlineLabel("px"), Button("重設位置", () => { placement.SelectedIndex = 0; offset.Value = 0; }));
            rows.RowCount++;
            rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            page.Controls.Add(rows);
            return page;
        }

        private TabPage BuildContent()
        {
            var page = new TabPage("內容與排版") { BackColor = Color.White, AutoScroll = true, Padding = new Padding(12) };
            var rows = Rows();
            AddRow(rows, "電池圖示", showIcon, iconStyle, iconSize, InlineLabel("px"));
            AddRow(rows, "自訂文字", showModel, labelText, labelSize, InlineLabel("px"));
            AddRow(rows, "電量字型", fontName, fontSize, InlineLabel("px"));
            AddRow(rows, "電量前後間距", InlineLabel("前"), numberGap, InlineLabel("後"), trailingGap, InlineLabel("px"));
            AddRow(rows, "電量微調", InlineLabel("左右"), numberX, InlineLabel("上下"), numberY, InlineLabel("px"),
                Button("歸零", () => { numberX.Value = 0; numberY.Value = 0; }));
            rows.RowCount++;
            rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            page.Controls.Add(rows);
            return page;
        }

        private TabPage BuildGeneral(Action showDetails)
        {
            var page = new TabPage("一般與更新") { BackColor = Color.White, AutoScroll = true, Padding = new Padding(12) };
            var rows = Rows();
            AddRow(rows, "工作列", showPanel, hideFullscreen);
            AddRow(rows, "啟動方式", startWithWindows);
            AddRow(rows, "滑鼠電量", refresh, Button("電量與連線資訊", showDetails));
            AddRow(rows, "程式更新", checkUpdates, InlineLabel("每 24 小時自動檢查"));
            AddRow(rows, "版本 " + GitHubUpdates.CurrentVersion.ToString(3), lastCheck);
            rows.RowCount++;
            rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            page.Controls.Add(rows);
            return page;
        }

        internal void SetReading(string status, int? percent, bool refreshing)
        {
            batteryStatus.Text = status;
            refresh.Enabled = !refreshing;
            preview.Percentage = percent ?? 72;
            preview.Invalidate();
        }

        internal void SetUpdateStatus(DateTime? checkedAt, bool checking)
        {
            checkUpdates.Enabled = GitHubUpdates.Enabled && !checking;
            lastCheck.Text = checking ? "正在檢查更新…" : checkedAt.HasValue
                ? "上次檢查 " + checkedAt.Value.ToLocalTime().ToString("MM/dd HH:mm") : "尚未檢查更新";
        }

        internal void SetPanelOffset(int value) { offset.Value = Math.Max(offset.Minimum, Math.Min(offset.Maximum, value)); }

        private Button ColorButton(string text, int index)
        {
            return Button(text, () =>
            {
                using (var dialog = new ColorDialog { FullOpen = true, Color = CurrentColors(ReadControls())[index] })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                        return;
                    colors[index] = dialog.Color;
                    RefreshPreview();
                }
            });
        }

        private void ResetColors()
        {
            Array.Clear(colors, 0, colors.Length);
            RefreshPreview();
        }

        private PanelSettings ReadControls()
        {
            return new PanelSettings
            {
                Appearance = (PanelAppearance)theme.SelectedIndex, Placement = (PanelPlacement)placement.SelectedIndex,
                Scale = (int)scale.Value, FontSize = (int)fontSize.Value, FontName = (string)fontName.SelectedItem, Offset = (int)offset.Value,
                IconStyle = (BatteryIconStyle)iconStyle.SelectedIndex, IconSize = (int)iconSize.Value,
                LabelText = PanelSettings.NormalizeLabel(labelText.Text), LabelSize = (int)labelSize.Value,
                NumberGap = (int)numberGap.Value, TrailingGap = (int)trailingGap.Value, NumberOffsetX = (int)numberX.Value, NumberOffsetY = (int)numberY.Value,
                ShowBorder = showBorder.Checked, ShowIcon = showIcon.Checked, ShowModel = showModel.Checked,
                Visible = showPanel.Checked, HideFullscreen = hideFullscreen.Checked,
                Background = colors[0], Text = colors[1], Border = colors[2], Icon = colors[3]
            };
        }

        private static Color[] CurrentColors(PanelSettings settings)
        {
            return new[] { PanelDrawing.Background(settings), PanelDrawing.ReadingColor(settings, false),
                PanelDrawing.Border(settings), PanelDrawing.Accent(settings, 72, false, false) };
        }

        private void RefreshPreview()
        {
            var options = ReadControls();
            var swatches = CurrentColors(options);
            for (int i = 0; i < swatches.Length; i++)
            {
                var color = swatches[i];
                colorButtons[i].UseVisualStyleBackColor = false;
                colorButtons[i].BackColor = color;
                colorButtons[i].ForeColor = color.GetBrightness() > 0.55f ? Color.Black : Color.White;
            }
            preview.Options = options;
            preview.Invalidate();
            applyStatus.Text = "";
        }

        private static TableLayoutPanel Rows()
        {
            var rows = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, Margin = Padding.Empty };
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return rows;
        }

        private static void AddRow(TableLayoutPanel rows, string name, params Control[] controls)
        {
            int row = rows.RowCount++;
            rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
            var label = new Label { Text = name, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill, Margin = Padding.Empty };
            rows.Controls.Add(label, 0, row);
            var items = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty, Padding = new Padding(0, 3, 0, 0) };
            items.Controls.AddRange(controls);
            rows.Controls.Add(items, 1, row);
        }

        private static CheckBox Check(string text) { return new CheckBox { AutoSize = true, Text = text, Margin = new Padding(0, 6, 10, 0) }; }
        private static Label InlineLabel(string text) { return new Label { AutoSize = true, Text = text, Margin = new Padding(1, 5, 8, 0) }; }

        private static ComboBox Choice(int width, params string[] labels)
        {
            var control = new ComboBox { Width = width, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 2, 8, 0) };
            control.Items.AddRange(labels);
            return control;
        }

        private static NumericUpDown Number(int min, int max, int increment, int width)
        {
            return new NumericUpDown { Minimum = min, Maximum = max, Increment = increment, Width = width, Margin = new Padding(0, 2, 8, 0) };
        }

        private static Button Button(string label, Action action)
        {
            var button = new Button { Text = label, AutoSize = true, MinimumSize = new Size(45, 27), Margin = new Padding(0, 1, 6, 0) };
            button.Click += (s, e) => action();
            return button;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing && windowIcon != null)
                windowIcon.Dispose();
        }

        private sealed class PanelPreview : Control
        {
            internal PanelSettings Options;
            internal int Percentage = 72;

            internal PanelPreview()
            {
                DoubleBuffered = true;
                BackColor = Color.FromArgb(238, 242, 247);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (Options == null || Width < 50 || Height < 40)
                    return;
                var size = PanelDrawing.Fit(PanelDrawing.LogicalSize(Options, Percentage), new Size(Width / 2 - 16, Height - 33));
                int width = size.Width;
                int height = size.Height;
                for (int i = 0; i < 2; i++)
                {
                    int center = Width * (2 * i + 1) / 4;
                    int top = Math.Max(6, (Height - height - 22) / 2);
                    PanelDrawing.Draw(e.Graphics, new Rectangle(center - width / 2, top, width, height), Options, Percentage, false, i == 1);
                    TextRenderer.DrawText(e.Graphics, i == 0 ? "使用中預覽" : "待機預覽", Font,
                        new Rectangle(center - Width / 4, top + height + 3, Width / 2, 20), ForeColor,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
        }
    }
}
