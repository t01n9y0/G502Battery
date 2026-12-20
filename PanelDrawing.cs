using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace G502Battery
{
    internal static class PanelDrawing
    {
        internal static Color Background(PanelSettings settings)
        {
            if (settings.Background.HasValue)
                return settings.Background.Value;
            switch (settings.Appearance)
            {
                case PanelAppearance.Light: return Color.FromArgb(244, 246, 250);
                case PanelAppearance.Mint: return Color.FromArgb(17, 54, 47);
                case PanelAppearance.Compact: return Color.FromArgb(19, 22, 27);
                default: return Color.FromArgb(27, 32, 39);
            }
        }

        internal static Color ReadingColor(PanelSettings settings, bool stale)
        {
            bool light = IsLight(Background(settings));
            if (stale)
                return light ? Color.FromArgb(64, 64, 64) : Color.FromArgb(188, 188, 188);
            return settings.Text ?? (light ? Color.FromArgb(28, 38, 53) : Color.FromArgb(248, 250, 252));
        }

        internal static Color Border(PanelSettings settings)
        {
            return settings.Border ?? (IsLight(Background(settings)) ? Color.FromArgb(171, 183, 197) :
                settings.Appearance == PanelAppearance.Mint ? Color.FromArgb(81, 141, 121) : Color.FromArgb(78, 89, 103));
        }

        internal static Color Accent(PanelSettings settings, int? percent, bool charging, bool stale)
        {
            bool light = IsLight(Background(settings));
            if (stale || !percent.HasValue)
                return ReadingColor(settings, true);
            if (settings.Icon.HasValue)
                return settings.Icon.Value;
            if (charging)
                return light ? Color.FromArgb(10, 110, 148) : Color.FromArgb(115, 218, 249);
            if (percent.Value <= 15)
                return light ? Color.FromArgb(171, 45, 60) : Color.FromArgb(255, 139, 147);
            if (percent.Value <= 30)
                return light ? Color.FromArgb(145, 82, 11) : Color.FromArgb(255, 211, 127);
            return light ? Color.FromArgb(14, 115, 80) : Color.FromArgb(130, 226, 188);
        }

        private static bool IsLight(Color color)
        {
            return color.R * 299 + color.G * 587 + color.B * 114 >= 155000;
        }

        private static Font MakeNumberFont(PanelSettings settings)
        {
            try { return new Font(settings.FontName, settings.FontSize, FontStyle.Bold, GraphicsUnit.Pixel); }
            catch (ArgumentException) { return new Font("Segoe UI", settings.FontSize, FontStyle.Bold, GraphicsUnit.Pixel); }
        }

        private static Size DesignSize(PanelSettings settings, Font font)
        {
            int numberWidth = TextRenderer.MeasureText("100%", font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            int width = Math.Max(56, numberWidth + 21 + (settings.ShowIcon ? 22 : 0) + (settings.ShowModel ? 29 : 0));
            return new Size(width, Math.Max(30, settings.FontSize + 9));
        }

        internal static Size LogicalSize(PanelSettings settings)
        {
            using (var font = MakeNumberFont(settings))
            {
                var design = DesignSize(settings, font);
                return new Size(design.Width * settings.Scale / 100, design.Height * settings.Scale / 100);
            }
        }

        internal static float Corner(Size size) { return Math.Min(size.Width, size.Height) * 0.42f; }

        internal static GraphicsPath Outline(float width, float height, float diameter)
        {
            var path = new GraphicsPath();
            path.AddArc(0, 0, diameter, diameter, 180, 90);
            path.AddArc(width - diameter, 0, diameter, diameter, 270, 90);
            path.AddArc(width - diameter, height - diameter, diameter, diameter, 0, 90);
            path.AddArc(0, height - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void Draw(Graphics graphics, Rectangle bounds, PanelSettings settings, int? percent, bool charging, bool stale)
        {
            if (bounds.Width < 2 || bounds.Height < 2)
                return;
            var state = graphics.Save();
            graphics.TranslateTransform(bounds.X, bounds.Y);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            var background = Background(settings);
            using (var shape = Outline(bounds.Width - 1, bounds.Height - 1, Corner(bounds.Size)))
            using (var fill = new SolidBrush(background))
            using (var edge = new Pen(Border(settings)))
            {
                graphics.FillPath(fill, shape);
                if (settings.ShowBorder)
                    graphics.DrawPath(edge, shape);
            }

            using (var number = MakeNumberFont(settings))
            {
                var design = DesignSize(settings, number);
                var scale = Math.Min((float)bounds.Width / design.Width, (float)bounds.Height / design.Height);
                graphics.TranslateTransform((bounds.Width - design.Width * scale) / 2, (bounds.Height - design.Height * scale) / 2);
                graphics.ScaleTransform(scale, scale);
                DrawContents(graphics, design, number, settings, percent, charging, stale);
            }
            graphics.Restore(state);
        }

        private static void DrawContents(Graphics graphics, Size size, Font number, PanelSettings settings, int? percent, bool charging, bool stale)
        {
            const int padding = 9;
            int left = padding;
            if (settings.ShowIcon)
            {
                DrawBattery(graphics, left, size.Height / 2f, percent, charging, Accent(settings, percent, charging, stale));
                left += 22;
            }
            using (var label = new Font("Segoe UI", 10, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var secondary = new SolidBrush(ReadingColor(settings, true)))
            using (var foreground = new SolidBrush(ReadingColor(settings, stale)))
            using (var labelFormat = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
            using (var valueFormat = new StringFormat { LineAlignment = StringAlignment.Center, Alignment = !settings.ShowModel && !settings.ShowIcon ? StringAlignment.Center : StringAlignment.Far, FormatFlags = StringFormatFlags.NoWrap })
            {
                if (settings.ShowModel)
                {
                    graphics.DrawString("G502", label, secondary, new RectangleF(left, 0, 29, size.Height), labelFormat);
                    left += 29;
                }
                string text = percent.HasValue ? percent.Value.ToString(CultureInfo.InvariantCulture) + "%" : "--";
                graphics.DrawString(text, number, foreground, new RectangleF(left, 0, size.Width - left - padding, size.Height), valueFormat);
            }
        }

        private static void DrawBattery(Graphics graphics, int left, float center, int? percent, bool charging, Color accent)
        {
            using (var pen = new Pen(accent, 1.1f))
            using (var fill = new SolidBrush(accent))
            {
                graphics.DrawRectangle(pen, left, center - 4.5f, 14, 9);
                graphics.FillRectangle(fill, left + 15, center - 2, 1.5f, 4);
                if (charging)
                {
                    float x = left + 7;
                    graphics.FillPolygon(fill, new[] { new PointF(x + 2, center - 4), new PointF(x - 3, center + 1),
                        new PointF(x, center + 1), new PointF(x - 2, center + 4), new PointF(x + 3, center - 1), new PointF(x, center - 1) });
                }
                else if (percent.HasValue && percent.Value > 0)
                {
                    graphics.FillRectangle(fill, left + 2, center - 2.5f, Math.Max(1f, percent.Value / 10f), 5);
                }
            }
        }
    }
}
