using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Forms;

namespace G502Battery
{
    internal enum PanelAppearance { Dark, Light, Mint, Compact }

    internal sealed class TaskbarPanel : Form
    {
        private readonly Timer positionTimer = new Timer { Interval = 350 };
        private readonly ToolTip tooltip = new ToolTip { InitialDelay = 500, AutoPopDelay = 5500 };
        private readonly Stopwatch scanAge = new Stopwatch();
        private readonly Action<int> saveOffset;
        private IntPtr scannedTaskbar;
        private IntPtr fullscreenWindow;
        private Rectangle scannedBounds;
        private TaskbarPosition position;
        private int? automationAnchor;
        private bool scanning;
        private bool tracking;
        private bool dragging;
        private bool moved;
        private int dragStart;
        private int offsetStart;
        private int offset;
        private int? percent;
        private bool charging;
        private bool stale;
        private bool hideInFullscreen = true;
        private PanelAppearance appearance;

        internal TaskbarPanel(int offset, Action<int> saveOffset)
        {
            this.offset = offset;
            this.saveOffset = saveOffset;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            Text = "G502 滑鼠電量";
            BackColor = Color.FromArgb(27, 32, 39);
            positionTimer.Tick += (sender, args) => UpdatePosition();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return parameters;
            }
        }

        internal void SetEnabled(bool enabled)
        {
            tracking = enabled;
            if (enabled)
            {
                positionTimer.Start();
                UpdatePosition();
            }
            else
            {
                positionTimer.Stop();
                Hide();
            }
        }

        internal void SetReading(int? percent, bool charging, bool stale, string description)
        {
            this.percent = percent;
            this.charging = charging;
            this.stale = stale;
            tooltip.SetToolTip(this, description);
            Invalidate();
        }

        internal void SetHideInFullscreen(bool hide)
        {
            hideInFullscreen = hide;
            UpdatePosition();
        }

        internal void SetAppearance(PanelAppearance value)
        {
            appearance = value;
            switch (appearance)
            {
                case PanelAppearance.Light: BackColor = Color.FromArgb(244, 246, 250); break;
                case PanelAppearance.Mint: BackColor = Color.FromArgb(17, 54, 47); break;
                case PanelAppearance.Compact: BackColor = Color.FromArgb(19, 22, 27); break;
                default: BackColor = Color.FromArgb(27, 32, 39); break;
            }
            UpdatePosition();
            Invalidate();
        }

        internal void ResetPosition()
        {
            offset = 0;
            UpdatePosition();
            saveOffset(offset);
        }

        private void UpdatePosition()
        {
            if (!tracking)
                return;

            var taskbar = TaskbarPosition.Read(hideInFullscreen);
            if (taskbar == null)
            {
                fullscreenWindow = IntPtr.Zero;
                Hide();
                return;
            }

            bool changed = taskbar.Handle != scannedTaskbar || taskbar.Bounds != scannedBounds;
            if (taskbar.FullscreenWindow == IntPtr.Zero)
            {
                if (changed)
                {
                    automationAnchor = null;
                    scannedTaskbar = taskbar.Handle;
                    scannedBounds = taskbar.Bounds;
                }
                if (!scanning && (changed || !scanAge.IsRunning || scanAge.ElapsedMilliseconds >= 4500))
                    ScanTray(taskbar);
            }

            if (automationAnchor.HasValue && taskbar.Handle == scannedTaskbar && taskbar.SharesTrack(scannedBounds))
                taskbar.UseMeasuredAnchor(automationAnchor.Value);
            position = taskbar;
            if (dragging)
                return;
            Bounds = PanelBounds(offset);
            if (!Visible)
                Show();
            if (fullscreenWindow != taskbar.FullscreenWindow)
            {
                fullscreenWindow = taskbar.FullscreenWindow;
                if (fullscreenWindow != IntPtr.Zero)
                    SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0213); // Topmost without activation, movement or resizing.
            }
        }

        private Rectangle PanelBounds(int offset)
        {
            return position.PanelBounds(offset, appearance == PanelAppearance.Compact);
        }

        private async void ScanTray(TaskbarPosition taskbar)
        {
            scanning = true;
            scanAge.Restart();
            try
            {
                var anchor = await System.Threading.Tasks.Task.Run(() => taskbar.FindAutomationAnchor());
                if (IsDisposed)
                    return;
                if (taskbar.Handle == scannedTaskbar && taskbar.Bounds == scannedBounds)
                    automationAnchor = anchor;
                else
                    scanAge.Reset();
            }
            finally
            {
                scanning = false;
            }
        }

        protected override void OnMouseDown(MouseEventArgs args)
        {
            base.OnMouseDown(args);
            if (args.Button != MouseButtons.Left || position == null)
                return;
            dragging = true;
            moved = false;
            dragStart = position.Axis(Cursor.Position);
            var standard = PanelBounds(0);
            offsetStart = position.ToLogical(position.Axis(Location) - position.Axis(standard.Location));
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs args)
        {
            base.OnMouseMove(args);
            if (!dragging)
                return;
            int change = position.ToLogical(position.Axis(Cursor.Position) - dragStart);
            if (!moved && Math.Abs(change) < 4)
                return;
            moved = true;
            var standard = PanelBounds(0);
            Bounds = PanelBounds(offsetStart + change);
            offset = position.ToLogical(position.Axis(Location) - position.Axis(standard.Location));
        }

        protected override void OnMouseUp(MouseEventArgs args)
        {
            base.OnMouseUp(args);
            if (args.Button == MouseButtons.Left && dragging)
                Capture = false;
        }

        protected override void OnMouseCaptureChanged(EventArgs args)
        {
            base.OnMouseCaptureChanged(args);
            if (Capture || !dragging)
                return;
            dragging = false;
            if (moved)
                saveOffset(offset);
        }

        protected override void OnSizeChanged(EventArgs args)
        {
            base.OnSizeChanged(args);
            if (ClientSize.Width < 10 || ClientSize.Height < 10)
                return;
            float corner = Math.Min(ClientSize.Height * 0.42f, ClientSize.Width * 0.42f);
            using (var path = RoundedRectangle(ClientSize.Width, ClientSize.Height, corner))
            {
                var old = Region;
                Region = new Region(path);
                if (old != null)
                    old.Dispose();
            }
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            base.OnPaint(args);
            var graphics = args.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            float scale = Math.Min(ClientSize.Height / 30f, ClientSize.Width / 48f);
            if (scale <= 0)
                return;
            graphics.ScaleTransform(scale, scale);
            float width = ClientSize.Width / scale;
            float height = ClientSize.Height / scale;
            float center = height / 2;
            bool light = appearance == PanelAppearance.Light;
            bool mint = appearance == PanelAppearance.Mint;
            bool compact = appearance == PanelAppearance.Compact;
            Color muted = light ? Color.FromArgb(84, 98, 116) : Color.FromArgb(176, 193, 208);
            Color accent = GetAccent(light, muted);
            Color edge = light ? Color.FromArgb(171, 183, 197) : mint ? Color.FromArgb(81, 141, 121) : Color.FromArgb(78, 89, 103);
            Color numberColor = light ? Color.FromArgb(28, 38, 53) : Color.FromArgb(248, 250, 252);
            int contentLeft = width >= 89 ? 9 : 6;
            using (var border = new Pen(edge))
            using (var accentPen = new Pen(accent, 1.1f))
            using (var accentBrush = new SolidBrush(accent))
            using (var foreground = new SolidBrush(numberColor))
            using (var secondary = new SolidBrush(muted))
            using (var label = new Font("Segoe UI", 10, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var number = new Font("Segoe UI", compact ? 16 : width >= 64 ? 14 : 11, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var labelFormat = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
            using (var valueFormat = new StringFormat { LineAlignment = StringAlignment.Center, Alignment = compact ? StringAlignment.Center : StringAlignment.Far, FormatFlags = StringFormatFlags.NoWrap })
            using (var outline = RoundedRectangle(width - 1, height - 1, Math.Min(height * 0.42f, width * 0.42f)))
            {
                graphics.DrawPath(border, outline);
                if (!compact && width >= 62)
                {
                    graphics.DrawRectangle(accentPen, contentLeft, center - 4.5f, 14, 9);
                    graphics.FillRectangle(accentBrush, contentLeft + 15, center - 2, 1.5f, 4);
                    if (charging)
                    {
                        float x = contentLeft + 7;
                        graphics.FillPolygon(accentBrush, new[] { new PointF(x + 2, center - 4), new PointF(x - 3, center + 1),
                            new PointF(x, center + 1), new PointF(x - 2, center + 4), new PointF(x + 3, center - 1), new PointF(x, center - 1) });
                    }
                    else if (percent.HasValue && percent.Value > 0)
                    {
                        graphics.FillRectangle(accentBrush, contentLeft + 2, center - 2.5f, Math.Max(1f, percent.Value / 10f), 5);
                    }
                }
                if (!compact && width >= 89)
                    graphics.DrawString("G502", label, secondary, new RectangleF(29, 0, 29, height), labelFormat);
                string text = percent.HasValue ? percent.Value.ToString(CultureInfo.InvariantCulture) + "%" : "--";
                var valueBounds = new RectangleF(0, 0, compact ? width : width - contentLeft, height);
                if (stale)
                    DrawStalePercentage(graphics, text, number, valueBounds, valueFormat, numberColor);
                else
                    graphics.DrawString(text, number, foreground, valueBounds, valueFormat);
            }
        }

        private Color GetAccent(bool light, Color muted)
        {
            if (stale || !percent.HasValue)
                return muted;
            if (charging)
                return light ? Color.FromArgb(10, 110, 148) : Color.FromArgb(115, 218, 249);
            if (percent.Value <= 15)
                return light ? Color.FromArgb(171, 45, 60) : Color.FromArgb(255, 139, 147);
            if (percent.Value <= 30)
                return light ? Color.FromArgb(145, 82, 11) : Color.FromArgb(255, 211, 127);
            return light ? Color.FromArgb(14, 115, 80) : Color.FromArgb(130, 226, 188);
        }

        private static void DrawStalePercentage(Graphics graphics, string text, Font number, RectangleF bounds, StringFormat format, Color color)
        {
            using (var path = new GraphicsPath())
            using (var softFill = new SolidBrush(Color.FromArgb(65, color)))
            using (var dashes = new SolidBrush(color))
            {
                path.AddString(text, number.FontFamily, (int)number.Style, number.Size, bounds, format);
                var ink = path.GetBounds();
                graphics.FillPath(softFill, path);
                var state = graphics.Save();
                graphics.SetClip(path, CombineMode.Intersect);
                for (float y = ink.Top; y < ink.Bottom; y += 3.2f)
                    graphics.FillRectangle(dashes, ink.Left, y, ink.Width, 2.05f);
                graphics.Restore(state);
            }
        }

        private static GraphicsPath RoundedRectangle(float width, float height, float diameter)
        {
            var path = new GraphicsPath();
            path.AddArc(0, 0, diameter, diameter, 180, 90);
            path.AddArc(width - diameter, 0, diameter, diameter, 270, 90);
            path.AddArc(width - diameter, height - diameter, diameter, diameter, 0, 90);
            path.AddArc(0, height - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                tracking = false;
                positionTimer.Dispose();
                tooltip.Dispose();
            }
            base.Dispose(disposing);
        }

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    }

    internal sealed class TaskbarPosition
    {
        private readonly int dpi;
        private readonly bool horizontal;
        private int anchor;
        private bool measured;
        internal readonly IntPtr Handle;
        internal readonly Rectangle Bounds;
        internal readonly IntPtr FullscreenWindow;

        internal TaskbarPosition(IntPtr handle, Rectangle bounds, int dpi, IntPtr fullscreenWindow = default(IntPtr))
        {
            Handle = handle;
            Bounds = bounds;
            FullscreenWindow = fullscreenWindow;
            this.dpi = dpi;
            horizontal = bounds.Width >= bounds.Height;
            anchor = Axis(bounds.Location) + AxisLength(bounds) - Math.Min(AxisLength(bounds) / 3, Scale(horizontal ? 353 : 168));
        }

        internal static TaskbarPosition Read(bool hideInFullscreen)
        {
            IntPtr taskbar = FindWindow("Shell_TrayWnd", null);
            Rect raw;
            if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out raw))
                return null;
            Rectangle bounds = raw.ToRectangle();
            Rectangle screen = Screen.FromHandle(taskbar).Bounds;
            Rectangle visible = Rectangle.Intersect(bounds, screen);
            int dpi = (int)GetDpiForWindow(taskbar);
            dpi = dpi == 0 ? 96 : dpi;
            IntPtr fullscreen = FindFullscreenWindow(taskbar, screen);
            if (hideInFullscreen && fullscreen != IntPtr.Zero)
                return null;
            if (!IsWindowVisible(taskbar) || Math.Min(visible.Width, visible.Height) < Math.Min(bounds.Width, bounds.Height) * 0.65 ||
                Math.Min(visible.Width, visible.Height) < 16 * dpi / 96)
            {
                if (fullscreen == IntPtr.Zero)
                    return null;
                bounds = FullscreenBand(bounds, screen, dpi);
            }

            var position = new TaskbarPosition(taskbar, bounds, dpi, fullscreen);
            IntPtr tray = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            if (tray != IntPtr.Zero && IsWindowVisible(tray) && GetWindowRect(tray, out raw))
            {
                var trayBounds = raw.ToRectangle();
                if (position.IsTrayRectangle(trayBounds))
                    position.UseMeasuredAnchor(position.Axis(trayBounds.Location));
            }
            return position;
        }

        internal static Rectangle FullscreenBand(Rectangle taskbar, Rectangle screen, int dpi)
        {
            bool horizontal = taskbar.Width >= taskbar.Height;
            int thickness = horizontal ? taskbar.Height : taskbar.Width;
            if (thickness < 16 * dpi / 96)
                thickness = 48 * dpi / 96;
            if (horizontal)
            {
                int top = taskbar.Top + taskbar.Height / 2 < screen.Top + screen.Height / 2 ? screen.Top : screen.Bottom - thickness;
                return new Rectangle(screen.Left, top, screen.Width, thickness);
            }
            int left = taskbar.Left + taskbar.Width / 2 < screen.Left + screen.Width / 2 ? screen.Left : screen.Right - thickness;
            return new Rectangle(left, screen.Top, thickness, screen.Height);
        }

        private static IntPtr FindFullscreenWindow(IntPtr taskbar, Rectangle screen)
        {
            IntPtr window = GetForegroundWindow();
            Rect raw;
            if (window == IntPtr.Zero || window == taskbar || IsZoomed(window) || !GetWindowRect(window, out raw) ||
                !raw.ToRectangle().Contains(screen))
                return IntPtr.Zero;
            var name = new System.Text.StringBuilder(64);
            GetClassName(window, name, name.Capacity);
            string className = name.ToString();
            return className == "Progman" || className == "WorkerW" ? IntPtr.Zero : window;
        }

        internal int? FindAutomationAnchor()
        {
            try
            {
                var root = AutomationElement.FromHandle(Handle);
                if (root == null)
                    return null;
                string[] matchIds = { "SystemTrayFrame", "NotifyIconStack", "NotificationAreaIcons", "ShowHiddenIconsButton", "ChevronIconView", "SystemTrayIcon" };
                string[] matchClasses = { "SystemTray.SystemTrayFrame", "SystemTrayFrame", "SystemTray.StackListView", "SystemTray.ChevronIconView", "ChevronIconView" };
                var conditions = new Condition[matchIds.Length + matchClasses.Length];
                for (int i = 0; i < matchIds.Length; i++)
                    conditions[i] = new PropertyCondition(AutomationElement.AutomationIdProperty, matchIds[i]);
                for (int i = 0; i < matchClasses.Length; i++)
                    conditions[matchIds.Length + i] = new PropertyCondition(AutomationElement.ClassNameProperty, matchClasses[i]);
                int? start = null;
                foreach (AutomationElement element in root.FindAll(TreeScope.Descendants, new OrCondition(conditions)))
                {
                    var rectangle = element.Current.BoundingRectangle;
                    if (rectangle.IsEmpty)
                        continue;
                    var candidate = Rectangle.FromLTRB((int)rectangle.Left, (int)rectangle.Top, (int)rectangle.Right, (int)rectangle.Bottom);
                    if (IsTrayRectangle(candidate))
                        start = Math.Min(start ?? int.MaxValue, Axis(candidate.Location));
                }
                return start;
            }
            catch (Exception error)
            {
                if (!(error is ElementNotAvailableException || error is COMException || error is InvalidOperationException ||
                      error is TimeoutException || error is UnauthorizedAccessException))
                    throw;
                return null;
            }
        }

        private bool IsTrayRectangle(Rectangle candidate)
        {
            var intersection = Rectangle.Intersect(candidate, Bounds);
            return intersection.Width > 0 && intersection.Height > 0 &&
                Axis(candidate.Location) >= Axis(Bounds.Location) + AxisLength(Bounds) / 2 &&
                Axis(candidate.Location) + AxisLength(candidate) <= Axis(Bounds.Location) + AxisLength(Bounds) + Scale(4);
        }

        internal void UseMeasuredAnchor(int start)
        {
            // A native tray frame can include more icons than the accessible tree exposes.
            anchor = measured ? Math.Min(anchor, start) : start;
            measured = true;
        }

        internal Rectangle PanelBounds(int offset, bool compact = false)
        {
            int standardWidth = Scale(compact ? 66 : 100);
            int width = horizontal ? standardWidth : Math.Min(standardWidth, Bounds.Width - Scale(6));
            int height = horizontal ? Math.Min(Scale(30), Bounds.Height - Scale(4)) : Scale(30);
            int length = horizontal ? width : height;
            int preferred = anchor - length - Scale(10);
            int first = Axis(Bounds.Location) + Scale(4);
            int farthest = measured ? anchor - Scale(3) : Axis(Bounds.Location) + AxisLength(Bounds) - Scale(horizontal ? 132 : 60);
            int origin = Math.Max(first, Math.Min(farthest - length, preferred + Scale(Math.Max(-2000, Math.Min(2000, offset)))));
            return horizontal ? new Rectangle(origin, Bounds.Top + (Bounds.Height - height) / 2, width, height) :
                new Rectangle(Bounds.Left + (Bounds.Width - width) / 2, origin, width, height);
        }

        internal int Axis(Point point) { return horizontal ? point.X : point.Y; }
        internal bool SharesTrack(Rectangle other) { return Axis(other.Location) == Axis(Bounds.Location) && AxisLength(other) == AxisLength(Bounds); }
        internal int ToLogical(int value) { return (int)Math.Round(value * 96.0 / dpi); }
        private int Scale(int value) { return (int)Math.Round(value * dpi / 96.0); }
        private int AxisLength(Rectangle rectangle) { return horizontal ? rectangle.Width : rectangle.Height; }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            internal int Left, Top, Right, Bottom;
            internal Rectangle ToRectangle() { return Rectangle.FromLTRB(Left, Top, Right, Bottom); }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rectangle);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int capacity);
    }
}
