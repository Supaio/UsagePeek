using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;

namespace UsagePeek
{
    // The on-screen report and the exported PNG use the same logical coordinates.
    internal sealed class AnnualReportPoster
    {
        internal const int Width = 540;
        private const int Left = 36, Right = Width - Left, Span = Right - Left;
        private readonly AnnualUsage data;
        private readonly int[] active;
        private readonly KeyValuePair<string, long>[] top;
        private readonly bool dark;
        private readonly Color ink, muted, rule, blue, signal;
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        internal AnnualReportPoster(AnnualUsage data, bool dark)
        {
            this.data = data;
            this.dark = dark;
            active = Enumerable.Range(0, data.Platforms.Length).Where(i => data.Platforms[i] > 0).ToArray();
            top = data.Models.Where(p => p.Key != "未知模型").OrderByDescending(p => p.Value)
                .ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
            ink = dark ? Rgb(0xF6F9FF) : Rgb(0x101F35);
            muted = dark ? Rgb(0xB7C9E1) : Rgb(0x435B75);
            rule = Color.FromArgb(dark ? 32 : 34, dark ? Color.White : Rgb(0x31476A));
            blue = dark ? Rgb(0x62BDFF) : Rgb(0x0066D0);
            signal = dark ? Rgb(0x54E7C0) : Rgb(0x087A63);
        }

        private int ModelsTop { get { return 657 + active.Length * 36; } }
        private int EstimateTop { get { return ModelsTop + 56 + Math.Max(1, top.Length) * 37; } }
        internal int Height { get { return EstimateTop + (string.IsNullOrEmpty(data.PartialSources) ? 176 : 200); } }

        internal Bitmap Render(int width)
        {
            var image = new Bitmap(width, (int)Math.Round(Height * width / (double)Width), PixelFormat.Format32bppPArgb);
            try
            {
                using (Graphics g = Graphics.FromImage(image))
                {
                    g.ScaleTransform(width / (float)Width, width / (float)Width);
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    Backdrop(g);
                    Header(g);
                    Activity(g);
                    Calendar(g);
                    Platforms(g);
                    Models(g);
                    Footer(g);
                }
                return image;
            }
            catch { image.Dispose(); throw; }
        }

        private void Backdrop(Graphics g)
        {
            // Paint the same wallpaper at two resolutions. Only the glass samples the softened
            // version. The exported image never captures the desktop or blurs the text.
            Wallpaper(g);
            using (var background = new Bitmap(Width / 2, Height / 2, PixelFormat.Format32bppPArgb))
            using (var frost = new Bitmap(22, Height / 24, PixelFormat.Format32bppPArgb))
            {
                using (Graphics small = Graphics.FromImage(background))
                {
                    small.ScaleTransform(.5f, .5f);
                    Wallpaper(small);
                }
                using (Graphics blur = Graphics.FromImage(frost))
                {
                    blur.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    blur.PixelOffsetMode = PixelOffsetMode.Half;
                    blur.DrawImage(background, 0, 0, frost.Width, frost.Height);
                }
                using (var texture = new TextureBrush(frost, WrapMode.TileFlipXY))
                {
                    texture.ScaleTransform(Width / (float)frost.Width, Height / (float)frost.Height);
                    Glass(g, texture, 194, 362);
                    Glass(g, texture, 569, EstimateTop - 582);
                    Glass(g, texture, EstimateTop, 92);
                }
            }
        }

        private void Wallpaper(Graphics g)
        {
            g.Clear(dark ? Rgb(0x0B1528) : Rgb(0xDCEAFB));
            // Broad, overlapping arcs leave the center open for the year total.
            Lens(g, -110, 546, 512, 624, dark ? 0x131F38 : 0xEAF3FF,
                dark ? 0x16365B : 0xBEDBF9, dark ? 0x2964AB : 0x93C3FD);
            Lens(g, 636, 760, 459, 624, dark ? 0x16213E : 0xE4ECFA,
                dark ? 0x223963 : 0xB2CDF1, dark ? 0x275AA3 : 0x9DC4FA);
            Lens(g, 458, -216, 543, 528, dark ? 0x0A172C : 0xE9F4FF,
                dark ? 0x124374 : 0xBBDFFD, dark ? 0x5FAAF3 : 0x7BB5F2);
            Lens(g, 184, -251, 505, 488, dark ? 0x0A172B : 0xEAF4FF,
                dark ? 0x142F58 : 0xD1E5FA, dark ? 0x467AB5 : 0xA2CBFA);
            Color baseColor = dark ? Rgb(0x12213A) : Rgb(0xDAE9FC);
            var footer = new Rectangle(-1, EstimateTop + 18, Width + 2, 112);
            using (var fade = new LinearGradientBrush(footer, Color.FromArgb(0, baseColor), baseColor, 90f))
                g.FillRectangle(fade, footer);
            using (var fill = new SolidBrush(baseColor))
                g.FillRectangle(fill, 0, footer.Bottom, Width, Height - footer.Bottom);
        }

        private static void Lens(Graphics g, int x, int y, int rx, int ry, int core, int band, int edge)
        {
            var rect = new Rectangle(x - rx, y - ry, rx * 2, ry * 2);
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(rect);
                using (var brush = new PathGradientBrush(path))
                using (var rim = new Pen(Color.FromArgb(106, Color.White), 1.1f))
                {
                    brush.InterpolationColors = new ColorBlend
                    {
                        Colors = new[] { Rgb(edge), Rgb(band), Rgb(core), Rgb(core) },
                        Positions = new[] { 0f, .11f, .42f, 1f }
                    };
                    g.FillPath(brush, path);
                    g.DrawPath(rim, path);
                }
            }
        }

        private void Glass(Graphics g, TextureBrush frost, int top, int height)
        {
            var bounds = new RectangleF(16, top, Width - 32, height);
            using (var path = UiDrawing.RoundedRectangleF(bounds, 24))
            using (var tint = new SolidBrush(dark ? Color.FromArgb(163, 10, 18, 33) : Color.FromArgb(147, Color.White)))
            using (var sheen = new LinearGradientBrush(bounds, Color.FromArgb(dark ? 15 : 40, Color.White),
                Color.FromArgb(0, Color.White), 90f))
            using (var rim = new LinearGradientBrush(bounds, Color.White, Color.Transparent, 48f))
            {
                rim.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(dark ? 98 : 250, Color.White), Color.FromArgb(dark ? 20 : 72, Color.White),
                        Color.FromArgb(dark ? 50 : 207, Color.White) },
                    Positions = new[] { 0f, .57f, 1f }
                };
                Block(g, bounds.X, top + 2, bounds.Width, height, Color.FromArgb(14, 14, 32, 65), 24);
                g.FillPath(frost, path);
                g.FillPath(tint, path);
                g.FillPath(sheen, path);
                using (var pen = new Pen(rim, .95f)) g.DrawPath(pen, path);
            }
        }

        private void Header(Graphics g)
        {
            g.DrawImage(IconFactory.LogoBitmap, 23, 20, 24, 24);
            Text(g, "UsagePeek", 54, 19, 160, 17, ink, true, false, true);
            Text(g, data.Year + " 年度报告", 274, 21, 243, 15, ink, true, true);
            string total = TokenCount(data.Total);
            float size = Math.Min(88, 708f / total.Length);
            Text(g, total, 8, 39 + (88 - size) * .7f, Width - 16, size, ink, true, latin: true, center: true);
            Text(g, data.Total < 1000 ? "Tokens" : data.Total.ToString("N0", Invariant) + " Tokens",
                Left, 148, Span, 17, ink, latin: true, center: true);
        }

        private void Activity(Graphics g)
        {
            HourDial(g);
            string duration = data.LongestRun.TotalSeconds <= 0 ? "暂无连续记录" :
                data.LongestRun.TotalMinutes < 1 ? "不足 1 分钟" :
                ((int)data.LongestRun.TotalHours > 0 ? (int)data.LongestRun.TotalHours + " 小时 " : "") +
                    data.LongestRun.Minutes + " 分钟";
            string[] names = { "活跃天数", "最长连续天数", "单次最长活跃" };
            string[] values = { data.ActiveDays + " 天", data.LongestStreak + " 天", duration };
            for (int i = 0; i < names.Length; i++)
            {
                int y = 228 + 46 * i;
                Text(g, names[i], 213, y, 110, 14, muted);
                Text(g, values[i], 323, y - 5, 181, values[i].Length > 11 ? 16 : 20, ink, true, true);
                if (i < 2) Rule(g, y + 33, 213);
            }
            Rule(g, 373);
        }

        private void HourDial(Graphics g)
        {
            // One rounded radial bar per hour, clockwise from local midnight.
            const int cx = 113, cy = 283;
            long max = data.Hourly.Max();
            int peak = Array.IndexOf(data.Hourly, max);
            GraphicsState state = g.Save();
            g.TranslateTransform(cx, cy);
            for (int h = 0; h < 24; h++)
            {
                float fraction = data.Hourly[h] / (float)max;
                Block(g, -4, -64, 8, 24, rule, 4);
                if (fraction > 0)
                {
                    float length = Math.Max(2, 24 * fraction);
                    Block(g, -4, -40 - length, 8, length, h == peak ? signal : blue, Math.Min(4, length / 2));
                }
                g.RotateTransform(15);
            }
            g.Restore(state);
            Text(g, "00", cx - 12, cy - 82, 24, 10, muted, latin: true, center: true);
            Text(g, "06", cx + 65, cy - 7, 21, 10, muted, latin: true, center: true);
            Text(g, "12", cx - 12, cy + 66, 24, 10, muted, latin: true, center: true);
            Text(g, "18", cx - 86, cy - 7, 21, 10, muted, latin: true, center: true);
            Text(g, "用量高峰", cx - 38, cy - 20, 76, 11, muted, center: true);
            Text(g, peak.ToString("00") + "–" + (peak + 1).ToString("00") + " 时",
                cx - 38, cy - 5, 76, 15, ink, true, center: true);
        }

        private void Calendar(Graphics g)
        {
            Text(g, "活跃日历", Left, 386, 160, 18, ink, true);
            string range = data.FirstDay == data.LastDay ? data.FirstDay.ToString("M 月 d 日") :
                data.FirstDay.ToString("M 月 d 日") + " – " + data.LastDay.ToString("M 月 d 日");
            Text(g, range, 206, 390, Right - 206, 13, muted, false, true);
            DateTime first = new DateTime(data.Year, 1, 1);
            int offset = ((int)first.DayOfWeek + 6) % 7;
            float step = Span / (float)((offset + data.Daily.Length + 6) / 7);
            for (int m = 1; m <= 12; m++)
            {
                int column = (first.AddMonths(m - 1).DayOfYear - 1 + offset) / 7;
                Text(g, m + "月", Left + column * step, 420, 32, 10.5f, muted);
            }
            long max = data.Daily.Max();
            Color inactive = Color.FromArgb(dark ? 30 : 24, dark ? Color.White : Rgb(0x233D65));
            Color baseBlue = dark ? Rgb(0x164777) : Rgb(0xBAD9FF);
            for (int day = 0; day < data.Daily.Length; day++)
            {
                float x = Left + (day + offset) / 7 * step;
                float y = 440 + (day + offset) % 7 * step;
                if (day + 1 < data.FirstDay.DayOfYear || day + 1 > data.LastDay.DayOfYear)
                {
                    float inset = (step - 4) / 2;
                    Block(g, x + inset, y + inset, 2.4f, 2.4f, Color.FromArgb(92, muted), 1.2f);
                    continue;
                }
                double ratio = data.Daily[day] / (double)max;
                Color shade = ratio == 0 ? inactive : Mix(baseBlue, blue, Math.Sqrt(ratio));
                Block(g, x, y, step - 1.6f, step - 1.6f, day + 1 == data.PeakDay.DayOfYear ? signal : shade, 1.9f);
            }
            Block(g, Left, 523, 9, 9, signal, 3);
            Text(g, data.PeakDay.ToString("M 月 d 日") + " 单日最高", 52, 517, 177, 13, muted);
            Text(g, TokenCount(max) + " Tokens", 246, 514, Right - 246, 16, ink, true, true, true);
        }

        private void Platforms(Graphics g)
        {
            Text(g, "平台用量", Left, 584, 162, 18, ink, true);
            Text(g, "Token", 338, 589, 88, 13, muted, false, true, true);
            Text(g, "占比", 437, 589, 67, 13, muted, false, true);
            Color[] colors = { dark ? Rgb(0x64ABFF) : Rgb(0x187AF5), dark ? Rgb(0x37DE99) : Rgb(0x13B877), Rgb(0xF18853) };
            string[] resources = { "ProviderCodex.png", "ProviderAntigravity.png", "ProviderClaude.png" };
            Rectangle[] crops = { new Rectangle(6, 6, 91, 92), new Rectangle(67, 84, 404, 372), new Rectangle(4, 2, 933, 935) };
            float start = Left;
            for (int index = 0; index < active.Length; index++)
            {
                int i = active[index];
                long count = data.Platforms[i];
                float width = (float)(Span * ((double)count / data.Total));
                if (width > .25f) Block(g, start, 619, width, 7, colors[i], Math.Min(width / 2, 3.5f));
                start += width;
                int y = 643 + 36 * index;
                using (var stream = typeof(AnnualReportPoster).Assembly.GetManifestResourceStream("UsagePeek.Assets." + resources[i]))
                {
                    if (stream != null)
                    {
                        using (Image icon = Image.FromStream(stream))
                            g.DrawImage(icon, new Rectangle(Left, y, 22, 22), crops[i], GraphicsUnit.Pixel);
                    }
                    else Block(g, Left + 5, y + 5, 12, 12, colors[i], 6);
                }
                Text(g, AnnualUsage.Sources[i], 68, y, 240, 16, ink, true, false, true);
                Text(g, TokenCount(count), 314, y, 112, 16, ink, true, true, true);
                Text(g, Percent(count), 431, y + 1, 73, 14, muted, false, true, true);
            }
            Rule(g, ModelsTop - 14);
        }

        private void Models(Graphics g)
        {
            Text(g, "常用模型", Left, ModelsTop, 152, 18, ink, true);
            if (top.Length == 0) Text(g, "这段时间的记录未标注模型。", Left, ModelsTop + 36, Span, 14, muted);
            for (int i = 0; i < top.Length; i++)
            {
                int y = ModelsTop + 35 + 37 * i;
                Text(g, (i + 1).ToString(), Left + 1, y + 1, 21, 14, muted, latin: true, center: true);
                Text(g, top[i].Key, 68, y, 183, 15, ink, true);
                Block(g, 256, y + 9, 79, 5, rule, 2.5f);
                float length = 79 * (float)((double)top[i].Value / data.Total);
                if (length > .3f) Block(g, 256, y + 9, length, 5, blue, Math.Min(2.5f, length / 2));
                Text(g, TokenCount(top[i].Value), 338, y, 88, 15, ink, true, true, true);
                Text(g, Percent(top[i].Value), 431, y + 1, 73, 14, muted, false, true, true);
            }
        }

        private void Footer(Graphics g)
        {
            string money = data.Priced == 0 ? "暂无定价" : (data.Priced < data.Total ? "≥ $" : "≈ $") +
                data.CostUsd.ToString("N2", Invariant);
            Text(g, "API 等价估值", Left, EstimateTop + 22, 166, 18, ink, true);
            Text(g, money, 196, EstimateTop + (data.Priced == 0 ? 19 : 10), 308,
                data.Priced == 0 ? 21 : Math.Min(30, 480f / money.Length),
                ink, true, true, data.Priced > 0);
            string estimate = data.Priced == 0 ? "本年度记录暂无可用价格。" :
                "按 API 单价估算（美元），与实际账单可能不同。" +
                (data.Priced == data.Total ? "" : "未计价 " + (data.Total - data.Priced).ToString("N0", Invariant) + " Token。");
            Text(g, estimate, Left, EstimateTop + 58, Span, 12, muted);
            Text(g, "仅汇总本机有日期的 Token 记录，按本地时间统计。未计入官方累计值。", Left, EstimateTop + 110, Span, 12, muted);
            Text(g, "相邻两条记录间隔不超过 30 分钟，计作同一次活跃。", Left, EstimateTop + 132, Span, 12, muted);
            if (!string.IsNullOrEmpty(data.PartialSources))
                Text(g, "部分记录无法读取或来自备份 · " + data.PartialSources, Left, EstimateTop + 155, Span, 12, ink, true);
        }

        private static string TokenCount(long value)
        {
            return value >= 1000000000000L ? (value / 1e12).ToString("0.##", Invariant) + "T" :
                DisplayFormatting.FormatTokens(value);
        }

        private string Percent(long value)
        {
            double percent = value * 100d / data.Total;
            if (percent > 0 && percent < .1) return "<0.1%";
            if (value < data.Total && percent > 99.95) return ">99.9%";
            return percent.ToString("0.#", Invariant) + "%";
        }

        private static Color Rgb(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }

        private static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        private void Rule(Graphics g, int y, int x = Left)
        {
            using (var pen = new Pen(rule, .75f)) g.DrawLine(pen, x, y, Right, y);
        }

        private static void Block(Graphics g, float x, float y, float w, float h, Color color, float radius)
        {
            using (var brush = new SolidBrush(color))
            using (var path = UiDrawing.RoundedRectangleF(new RectangleF(x, y, w, h), radius))
                g.FillPath(brush, path);
        }

        private static void Text(Graphics g, string value, float x, float y, float width, float size,
            Color color, bool bold = false, bool right = false, bool latin = false, bool center = false)
        {
            string family = latin ? (size >= 18 ? UiFonts.DisplayFamily : UiFonts.NumericFamily) : UiFonts.UiFamily;
            using (var font = new Font(family, size,
                bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.FormatFlags |= StringFormatFlags.NoWrap;
                format.Trimming = StringTrimming.EllipsisCharacter;
                if (right) format.Alignment = StringAlignment.Far;
                else if (center) format.Alignment = StringAlignment.Center;
                g.DrawString(value, font, brush, new RectangleF(x, y, width, size * 1.75f), format);
            }
        }
    }
}
