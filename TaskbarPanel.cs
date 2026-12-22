using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Forms;

namespace G502Battery
{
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
        private PanelSettings settings;
        private Size logicalSize;

        internal TaskbarPanel(PanelSettings settings, Action<int> saveOffset)
        {
            this.saveOffset = saveOffset;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            Text = "G502 滑鼠電量";
            ApplyAppearance(settings);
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
            bool changed = this.percent != percent;
            this.percent = percent;
            this.charging = charging;
            this.stale = stale;
            tooltip.SetToolTip(this, description);
            if (changed)
            {
                logicalSize = PanelDrawing.LogicalSize(settings, percent);
                UpdatePosition();
            }
            Invalidate();
        }

        internal void ApplySettings(PanelSettings value)
        {
            ApplyAppearance(value);
            SetEnabled(value.Visible);
            Invalidate();
        }

        private void ApplyAppearance(PanelSettings value)
        {
            settings = value;
            offset = value.Offset;
            logicalSize = PanelDrawing.LogicalSize(value, percent);
            BackColor = PanelDrawing.Background(value);
            UpdateRegion();
        }

        private void UpdatePosition()
        {
            if (!tracking)
                return;

            var taskbar = TaskbarPosition.Read(settings.HideFullscreen);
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
            return position.PanelBounds(offset, logicalSize, settings.Placement);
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
            UpdateRegion();
        }

        private void UpdateRegion()
        {
            if (settings == null || ClientSize.Width < 10 || ClientSize.Height < 10)
                return;
            using (var path = PanelDrawing.Outline(ClientSize.Width, ClientSize.Height, PanelDrawing.Corner(settings, ClientSize)))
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
            if (settings != null)
                PanelDrawing.Draw(args.Graphics, ClientRectangle, settings, percent, charging, stale);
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
            IntPtr fullscreen = FindFullscreenWindow(taskbar, screen, dpi);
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

        private static IntPtr FindFullscreenWindow(IntPtr taskbar, Rectangle screen, int dpi)
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero)
                return IntPtr.Zero;

            int tolerance = Math.Max(2, (int)Math.Ceiling(3 * dpi / 96.0));
            if (IsFullscreenWindow(window, taskbar, screen, tolerance))
                return window;

            // A game or media player can give focus to a separate owned window.
            IntPtr owner = GetAncestor(window, 3); // GA_ROOTOWNER
            if (owner != window && IsFullscreenWindow(owner, taskbar, screen, tolerance))
                return owner;

            // Exclusive Direct3D can enter fullscreen without changing its Win32 frame.
            int notificationState;
            const int runningExclusiveDirect3D = 3;
            if (Screen.FromHandle(window).Bounds == screen &&
                SHQueryUserNotificationState(out notificationState) == 0 && notificationState == runningExclusiveDirect3D)
                return window;
            return IntPtr.Zero;
        }

        private static bool IsFullscreenWindow(IntPtr window, IntPtr taskbar, Rectangle screen, int tolerance)
        {
            if (window == IntPtr.Zero || window == taskbar || !IsWindowVisible(window) || IsIconic(window))
                return false;

            var name = new System.Text.StringBuilder(64);
            GetClassName(window, name, name.Capacity);
            string className = name.ToString();
            if (className == "Progman" || className == "WorkerW" || className == "Shell_TrayWnd" || className == "Shell_SecondaryTrayWnd")
                return false;

            Rect frame;
            const int extendedFrameBounds = 9;
            if (DwmGetWindowAttribute(window, extendedFrameBounds, out frame, Marshal.SizeOf(typeof(Rect))) != 0 &&
                !GetWindowRect(window, out frame))
                return false;

            Rectangle client = Rectangle.Empty;
            Rect rawClient;
            NativePoint topLeft = new NativePoint();
            if (GetClientRect(window, out rawClient) && ClientToScreen(window, ref topLeft))
                client = new Rectangle(topLeft.X, topLeft.Y, rawClient.Right, rawClient.Bottom);

            const int windowStyle = -16;
            const int captionStyle = 0x00C00000;
            bool zoomedWithCaption = IsZoomed(window) && (GetWindowLong(window, windowStyle) & captionStyle) == captionStyle;
            return IsFullscreenLayout(frame.ToRectangle(), client, screen, zoomedWithCaption, tolerance);
        }

        internal static bool IsFullscreenLayout(Rectangle frame, Rectangle client, Rectangle screen, bool zoomedWithCaption, int tolerance)
        {
            return CoversScreen(client, screen, tolerance) || (!zoomedWithCaption && CoversScreen(frame, screen, tolerance));
        }

        private static bool CoversScreen(Rectangle bounds, Rectangle screen, int tolerance)
        {
            return bounds.Width > 0 && bounds.Height > 0 &&
                bounds.Left <= screen.Left + tolerance && bounds.Top <= screen.Top + tolerance &&
                bounds.Right >= screen.Right - tolerance && bounds.Bottom >= screen.Bottom - tolerance;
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

        internal Rectangle PanelBounds(int offset, Size size, PanelPlacement placement)
        {
            var fitted = PanelDrawing.Fit(new Size(Scale(size.Width), Scale(size.Height)), new Size(Bounds.Width - Scale(6), Bounds.Height - Scale(4)));
            int width = fitted.Width;
            int height = fitted.Height;
            int length = horizontal ? width : height;
            int start = Axis(Bounds.Location);
            int preferred = anchor - length - Scale(10);
            if (placement == PanelPlacement.Center)
                preferred = start + (AxisLength(Bounds) - length) / 2;
            else if (placement == PanelPlacement.Start)
                preferred = start + Scale(48);
            int first = start + Scale(4);
            int farthest = measured ? anchor - Scale(3) : start + AxisLength(Bounds) - Scale(horizontal ? 132 : 60);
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

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { internal int X, Y; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rectangle);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rectangle);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int capacity);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect value, int size);
        [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    }
}
