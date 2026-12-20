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
                case PanelAppearance.Navy: return Color.FromArgb(19, 39, 70);
                case PanelAppearance.Sand: return Color.FromArgb(251, 235, 206);
                case PanelAppearance.Lavender: return Color.FromArgb(235, 227, 251);
                case PanelAppearance.Coral: return Color.FromArgb(255, 222, 214);
                case PanelAppearance.Graphite: return Color.FromArgb(33, 33, 33);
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
            if (settings.Border.HasValue)
                return settings.Border.Value;
            switch (settings.Appearance)
            {
                case PanelAppearance.Mint: return Color.FromArgb(81, 141, 121);
                case PanelAppearance.Navy: return Color.FromArgb(95, 141, 218);
                case PanelAppearance.Sand: return Color.FromArgb(191, 148, 91);
                case PanelAppearance.Lavender: return Color.FromArgb(166, 137, 209);
                case PanelAppearance.Coral: return Color.FromArgb(209, 126, 111);
                case PanelAppearance.Graphite: return Color.FromArgb(118, 118, 118);
                default: return IsLight(Background(settings)) ? Color.FromArgb(171, 183, 197) : Color.FromArgb(78, 89, 103);
            }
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

        private const int Padding = 8;

        private struct ContentLayout
        {
            internal Size Size;
            internal int Start;
            internal int LabelStart;
            internal int LabelWidth;
            internal int NumberStart;
            internal int NumberWidth;
        }

        private static ContentLayout Measure(PanelSettings settings, Font number, Font label, string reading)
        {
            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            string text = settings.LabelText ?? string.Empty;
            bool hasLabel = settings.ShowModel && text.Length != 0;
            int labelWidth = hasLabel ? TextRenderer.MeasureText(text, label, Size.Empty, flags).Width + 2 : 0;
            int numberWidth = TextRenderer.MeasureText(reading, number, Size.Empty, flags).Width + 3;
            int labelStart = Padding + (settings.ShowIcon ? settings.IconSize + (hasLabel ? 5 : 0) : 0);
            int prefixEnd = labelStart + labelWidth;
            int numberStart = prefixEnd + (settings.ShowIcon || hasLabel ? settings.NumberGap : 0) + settings.NumberOffsetX;
            int left = Math.Min(0, numberStart - Padding);
            int width = Math.Max(prefixEnd, numberStart + numberWidth) + settings.TrailingGap - left;
            int height = Math.Max(28, Math.Max(number.Height + 8 + Math.Abs(settings.NumberOffsetY) * 2,
                Math.Max(hasLabel ? label.Height + 7 : 0, settings.ShowIcon ? settings.IconSize * 2 / 3 + 8 : 0)));
            return new ContentLayout
            {
                Size = new Size(width, height), Start = Padding - left, LabelStart = labelStart - left,
                LabelWidth = labelWidth, NumberStart = numberStart - left, NumberWidth = numberWidth
            };
        }

        internal static Size LogicalSize(PanelSettings settings, int? percent)
        {
            using (var font = MakeNumberFont(settings))
            using (var label = new Font("Segoe UI", settings.LabelSize, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                var design = Measure(settings, font, label, FormatReading(percent)).Size;
                return new Size(design.Width * settings.Scale / 100, design.Height * settings.Scale / 100);
            }
        }

        internal static Size Fit(Size requested, Size limit)
        {
            double factor = Math.Min(1, Math.Min((double)limit.Width / requested.Width, (double)limit.Height / requested.Height));
            return new Size(Math.Max(1, (int)Math.Round(requested.Width * factor)), Math.Max(1, (int)Math.Round(requested.Height * factor)));
        }

        private static string FormatReading(int? percent)
        {
            return percent.HasValue ? percent.Value.ToString(CultureInfo.InvariantCulture) + "%" : "--";
        }

        internal static float Corner(PanelSettings settings, Size size)
        {
            float ratio;
            switch (settings.Appearance)
            {
                case PanelAppearance.Navy: ratio = 0.24f; break;
                case PanelAppearance.Graphite: ratio = 0.08f; break;
                case PanelAppearance.Compact: ratio = 0.32f; break;
                case PanelAppearance.Lavender: ratio = 0.87f; break;
                case PanelAppearance.Coral: ratio = 0.68f; break;
                default: ratio = 0.42f; break;
            }
            return Math.Max(1f, Math.Min(size.Width, size.Height) * ratio);
        }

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
            using (var shape = Outline(bounds.Width - 1, bounds.Height - 1, Corner(settings, bounds.Size)))
            using (var fill = new SolidBrush(background))
            using (var edge = new Pen(Border(settings)))
            {
                graphics.FillPath(fill, shape);
                if (settings.ShowBorder)
                    graphics.DrawPath(edge, shape);
            }

            using (var number = MakeNumberFont(settings))
            using (var label = new Font("Segoe UI", settings.LabelSize, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                string reading = FormatReading(percent);
                var layout = Measure(settings, number, label, reading);
                var design = layout.Size;
                var scale = Math.Min((float)bounds.Width / design.Width, (float)bounds.Height / design.Height);
                graphics.TranslateTransform((bounds.Width - design.Width * scale) / 2, (bounds.Height - design.Height * scale) / 2);
                graphics.ScaleTransform(scale, scale);
                DrawContents(graphics, layout, number, label, settings, reading, percent, charging, stale);
            }
            graphics.Restore(state);
        }

        private static void DrawContents(Graphics graphics, ContentLayout layout, Font number, Font label, PanelSettings settings, string reading, int? percent, bool charging, bool stale)
        {
            int height = layout.Size.Height;
            if (settings.ShowIcon)
                DrawBattery(graphics, layout.Start, height / 2f, settings.IconSize, settings.IconStyle, percent, charging, Accent(settings, percent, charging, stale));
            using (var secondary = new SolidBrush(ReadingColor(settings, true)))
            using (var foreground = new SolidBrush(ReadingColor(settings, stale)))
            using (var format = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip })
            {
                if (layout.LabelWidth > 0)
                    graphics.DrawString(settings.LabelText, label, secondary, new RectangleF(layout.LabelStart, 0, layout.LabelWidth, height), format);
                graphics.DrawString(reading, number, foreground, new RectangleF(layout.NumberStart, settings.NumberOffsetY, layout.NumberWidth, height), format);
            }
        }

        private static void DrawBattery(Graphics graphics, int left, float center, int size, BatteryIconStyle style, int? percent, bool charging, Color accent)
        {
            var state = graphics.Save();
            graphics.TranslateTransform(left, center);
            graphics.ScaleTransform(size / 18f, size / 18f);
            float fraction = (percent ?? 0) / 100f;
            using (var pen = new Pen(accent, 1.1f))
            using (var fill = new SolidBrush(accent))
            using (var dim = new SolidBrush(Color.FromArgb(45, accent)))
            {
                switch (style)
                {
                    case BatteryIconStyle.Vertical:
                        graphics.DrawRectangle(pen, 5, -4.5f, 8, 10);
                        graphics.FillRectangle(fill, 7, -6.5f, 4, 1.4f);
                        if (charging) DrawBolt(graphics, fill, 9, 0);
                        else if (fraction > 0) graphics.FillRectangle(fill, 6.7f, 3.9f - 6.7f * fraction, 4.6f, 6.7f * fraction);
                        break;
                    case BatteryIconStyle.Ring:
                        using (var track = new Pen(Color.FromArgb(70, accent), 1.8f))
                        using (var arc = new Pen(accent, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        {
                            graphics.DrawEllipse(track, 3, -6, 12, 12);
                            if (fraction > 0) graphics.DrawArc(arc, 3, -6, 12, 12, -90, fraction * 360);
                        }
                        if (charging) DrawBolt(graphics, fill, 9, 0);
                        break;
                    case BatteryIconStyle.Bolt:
                        graphics.FillEllipse(dim, 2, -7, 14, 14);
                        DrawBolt(graphics, fill, 9, 0);
                        break;
                    default:
                        DrawHorizontalBattery(graphics, style, pen, fill, dim, fraction, charging);
                        break;
                }
            }
            graphics.Restore(state);
        }

        private static void DrawHorizontalBattery(Graphics graphics, BatteryIconStyle style, Pen pen, Brush fill, Brush dim, float fraction, bool charging)
        {
            var body = new RectangleF(1, -4.5f, 13.4f, 9);
            if (style == BatteryIconStyle.Capsule)
            {
                var state = graphics.Save();
                graphics.TranslateTransform(body.X, body.Y);
                using (var outline = Outline(body.Width, body.Height, 8)) graphics.DrawPath(pen, outline);
                graphics.Restore(state);
            }
            else
            {
                if (style == BatteryIconStyle.Solid) graphics.FillRectangle(dim, body);
                graphics.DrawRectangle(pen, body.X, body.Y, body.Width, body.Height);
            }
            graphics.FillRectangle(fill, 15.5f, -2, 1.5f, 4);
            if (charging)
            {
                DrawBolt(graphics, fill, 7.7f, 0);
                return;
            }
            if (style == BatteryIconStyle.Segments)
            {
                for (int i = 0; i < 3; i++)
                {
                    float portion = Math.Max(0, Math.Min(1, fraction * 3 - i));
                    float x = 2.8f + i * 3.4f;
                    graphics.FillRectangle(dim, x, -2.5f, 2.7f, 5);
                    if (portion > 0) graphics.FillRectangle(fill, x, -2.5f, 2.7f * portion, 5);
                }
            }
            else if (fraction > 0)
            {
                graphics.FillRectangle(fill, 2.8f, -2.5f, Math.Max(0.7f, 9.8f * fraction), 5);
            }
        }

        private static void DrawBolt(Graphics graphics, Brush fill, float x, float y)
        {
            graphics.FillPolygon(fill, new[] { new PointF(x + 2, y - 4), new PointF(x - 3, y + 1),
                new PointF(x, y + 1), new PointF(x - 2, y + 4), new PointF(x + 3, y - 1), new PointF(x, y - 1) });
        }
    }
}
