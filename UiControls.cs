using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace UsagePeek
{
    internal static class UiMotion
    {
        public static bool ShouldAnimate(Control control)
        {
            if (control == null || control.IsDisposed || control.Disposing ||
                !control.IsHandleCreated || !control.Visible || !SystemInformation.UIEffectsEnabled)
                return false;
            Form form = control as Form ?? control.FindForm();
            return form != null && !form.IsDisposed && !form.Disposing &&
                form.Visible && form.Opacity > 0.01d &&
                SystemInformation.VirtualScreen.IntersectsWith(form.Bounds);
        }

        public static float Clamp01(float value)
        {
            return value < 0f ? 0f : value > 1f ? 1f : value;
        }

        public static double Clamp01(double value)
        {
            return value < 0d ? 0d : value > 1d ? 1d : value;
        }

        public static float EaseOutQuint(float t)
        {
            float inv = 1f - Clamp01(t);
            return 1f - inv * inv * inv * inv;
        }

        public static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * t;
        }

        public static Color LerpColor(Color a, Color b, float t)
        {
            float c = Clamp01(t);
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * c),
                (int)Math.Round(a.R + (b.R - a.R) * c),
                (int)Math.Round(a.G + (b.G - a.G) * c),
                (int)Math.Round(a.B + (b.B - a.B) * c));
        }
    }

    internal static class UiMotionHub
    {
        private sealed class Entry
        {
            public object Key;
            public Control Owner;
            public Func<float, bool> Step;
            public bool ImmediateFlush;
        }

        private static readonly List<Entry> Entries = new List<Entry>();
        private static readonly Stopwatch Clock = new Stopwatch();
        private static readonly ManualResetEventSlim WakeEvent = new ManualResetEventSlim(false);
        private static readonly object Sync = new object();
        private static Control marshalControl;
        private static Thread pacerThread;
        private static int framePending;
        private static long lastTick;

        [DllImport("dwmapi.dll")]
        private static extern int DwmFlush();

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

        private const uint RdwUpdateNow = 0x0100;
        private const uint RdwAllChildren = 0x0080;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWaitableTimerEx(
            IntPtr attributes, string name, uint flags, uint desiredAccess);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetWaitableTimer(SafeWaitHandle timer,
            ref long dueTime, int period, IntPtr callback, IntPtr state, bool resume);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint milliseconds);

        public static void Register(object key, Control owner, Func<float, bool> step, bool immediateFlush = true)
        {
            if (key == null || owner == null || step == null) return;
            bool wasEmpty = Entries.Count == 0;
            bool found = false;
            for (int i = 0; i < Entries.Count; i++)
            {
                if (ReferenceEquals(Entries[i].Key, key))
                {
                    Entries[i].Owner = owner;
                    Entries[i].Step = step;
                    Entries[i].ImmediateFlush = immediateFlush;
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                Entries.Add(new Entry { Key = key, Owner = owner, Step = step, ImmediateFlush = immediateFlush });
            }
            if (wasEmpty)
            {
                Clock.Restart();
                lastTick = 0;
            }
            EnsurePacer(owner);
        }

        public static void Unregister(object key)
        {
            if (key == null) return;
            for (int i = Entries.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(Entries[i].Key, key))
                    Entries.RemoveAt(i);
            }
            if (Entries.Count == 0)
            {
                lock (Sync)
                {
                    WakeEvent.Reset();
                }
            }
        }

        private static void EnsurePacer(Control owner)
        {
            lock (Sync)
            {
                if (owner != null && !owner.IsDisposed && owner.IsHandleCreated)
                    marshalControl = owner;
                if (pacerThread == null)
                {
                    pacerThread = new Thread(PacerLoop)
                    {
                        IsBackground = true,
                        Priority = ThreadPriority.AboveNormal,
                        Name = "UsagePeek VSync Motion Hub"
                    };
                    pacerThread.Start();
                }
                WakeEvent.Set();
            }
        }

        private static void PacerLoop()
        {
            IntPtr rawTimer = IntPtr.Zero;
            try { rawTimer = CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x00100002); }
            catch { rawTimer = IntPtr.Zero; }
            SafeWaitHandle fallbackTimer = rawTimer != IntPtr.Zero ? new SafeWaitHandle(rawTimer, true) : null;
            try
            {
                while (true)
                {
                    WakeEvent.Wait();
                    long before = Stopwatch.GetTimestamp();
                    int hr = -1;
                    try { hr = DwmFlush(); }
                    catch { hr = -1; }
                    double elapsedMs = (Stopwatch.GetTimestamp() - before) * 1000d / Stopwatch.Frequency;
                    if (hr != 0 || elapsedMs < 3.2d)
                    {
                        // Guard against headless/DWM-off/360Hz busy spin: pace cleanly at ~120-165Hz.
                        double padMs = hr != 0 ? 8.0d : Math.Max(1.0d, 6.0d - elapsedMs);
                        SleepHighRes(fallbackTimer, padMs);
                    }
                    if (!WakeEvent.IsSet) continue;
                    QueueFrame();
                }
            }
            finally
            {
                if (fallbackTimer != null) fallbackTimer.Dispose();
            }
        }

        private static void SleepHighRes(SafeWaitHandle timer, double milliseconds)
        {
            if (timer != null && !timer.IsInvalid)
            {
                long due = -(long)Math.Ceiling(milliseconds * 10000d);
                if (SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                {
                    WaitForSingleObject(timer, 50u);
                    return;
                }
            }
            Thread.Sleep(Math.Max(1, (int)Math.Round(milliseconds)));
        }

        private static void QueueFrame()
        {
            Control target;
            lock (Sync)
            {
                target = marshalControl;
            }
            if (target == null || target.IsDisposed || !target.IsHandleCreated)
            {
                lock (Sync) { WakeEvent.Reset(); }
                return;
            }
            if (Interlocked.CompareExchange(ref framePending, 1, 0) != 0) return;
            try
            {
                target.BeginInvoke((MethodInvoker)OnVSyncFrame);
            }
            catch
            {
                Interlocked.Exchange(ref framePending, 0);
            }
        }

        private static void OnVSyncFrame()
        {
            try
            {
                if (Entries.Count == 0)
                {
                    lock (Sync) { WakeEvent.Reset(); }
                    return;
                }
                long now = Clock.ElapsedTicks;
                float dt = lastTick == 0
                    ? 1f / 120f
                    : (float)((now - lastTick) / (double)Stopwatch.Frequency);
                lastTick = now;
                if (dt < 0.001f) dt = 1f / 120f;
                if (dt > 0.05f) dt = 0.05f;

                Entry[] snapshot = Entries.ToArray();
                List<Control> toFlush = null;
                Control nextMarshal = null;
                for (int i = 0; i < snapshot.Length; i++)
                {
                    Entry entry = snapshot[i];
                    bool keep = false;
                    if (entry.Owner != null && !entry.Owner.IsDisposed && !entry.Owner.Disposing &&
                        entry.Owner.IsHandleCreated && entry.Owner.Visible)
                    {
                        keep = entry.Step(dt);
                        if (entry.ImmediateFlush && !entry.Owner.IsDisposed && entry.Owner.Visible)
                        {
                            if (toFlush == null) toFlush = new List<Control>(4);
                            if (!toFlush.Contains(entry.Owner)) toFlush.Add(entry.Owner);
                        }
                        if (keep && nextMarshal == null) nextMarshal = entry.Owner;
                    }
                    if (!keep) Unregister(entry.Key);
                }

                if (toFlush != null)
                {
                    for (int i = 0; i < toFlush.Count; i++)
                    {
                        Control c = toFlush[i];
                        if (!c.IsDisposed && !c.Disposing && c.IsHandleCreated && c.Visible)
                            RedrawWindow(c.Handle, IntPtr.Zero, IntPtr.Zero, RdwUpdateNow | RdwAllChildren);
                    }
                }

                lock (Sync)
                {
                    if (nextMarshal != null) marshalControl = nextMarshal;
                    if (Entries.Count == 0) WakeEvent.Reset();
                }
            }
            finally
            {
                Interlocked.Exchange(ref framePending, 0);
            }
        }
    }

    internal struct SpringFloat
    {
        public float Value;
        public float Target;
        public float Velocity;
        public float Stiffness;
        public float Damping;

        public SpringFloat(float initial, float stiffness = 320f, float damping = 30f)
        {
            Value = initial;
            Target = initial;
            Velocity = 0f;
            Stiffness = stiffness;
            Damping = damping;
        }

        public bool IsSettled
        {
            get { return Math.Abs(Target - Value) < 0.004f && Math.Abs(Velocity) < 0.02f; }
        }

        public void Snap(float value)
        {
            Value = Target = value;
            Velocity = 0f;
        }

        public bool Step(float dt)
        {
            if (dt <= 0f) return !IsSettled;
            float remaining = Math.Min(dt, 0.08f);
            while (remaining > 0f)
            {
                float step = Math.Min(remaining, 0.012f);
                float force = (Target - Value) * Stiffness - Velocity * Damping;
                Velocity += force * step;
                Value += Velocity * step;
                remaining -= step;
            }
            if (IsSettled)
            {
                Value = Target;
                Velocity = 0f;
                return false;
            }
            return true;
        }
    }

    internal sealed class AnimatedSegmentChrome : IDisposable
    {
        private readonly Control owner;
        private readonly Action invalidate;
        private SpringFloat thumbX;
        private SpringFloat thumbW;
        private bool initialized;
        private bool disposed;

        public AnimatedSegmentChrome(Control owner, Action invalidateRegion, float stiffness = 280f, float damping = 28f)
        {
            this.owner = owner;
            invalidate = invalidateRegion;
            thumbX = new SpringFloat(0f, stiffness, damping);
            thumbW = new SpringFloat(0f, stiffness, damping);
        }

        public bool HasThumb { get { return initialized && thumbW.Value > 1f; } }

        public RectangleF CurrentThumb(int y, int height)
        {
            return new RectangleF(thumbX.Value, y, Math.Max(1f, thumbW.Value), Math.Max(1f, height));
        }

        public void SetTargetExternal(float x, float width, bool snap)
        {
            UiMotionHub.Unregister(this);
            if (!initialized || snap)
            {
                initialized = true;
                thumbX.Snap(x);
                thumbW.Snap(width);
                return;
            }
            thumbX.Target = x;
            thumbW.Target = width;
        }

        public bool StepExternal(float dt)
        {
            if (!initialized) return false;
            bool movingX = thumbX.Step(dt);
            bool movingW = thumbW.Step(dt);
            return movingX || movingW;
        }

        public void SetTarget(float x, float width, bool allowAnimate)
        {
            if (!initialized || !allowAnimate || !UiMotion.ShouldAnimate(owner))
            {
                initialized = true;
                thumbX.Snap(x);
                thumbW.Snap(width);
                UiMotionHub.Unregister(this);
                if (invalidate != null) invalidate();
                return;
            }
            thumbX.Target = x;
            thumbW.Target = width;
            if (thumbX.IsSettled && thumbW.IsSettled)
            {
                thumbX.Snap(x);
                thumbW.Snap(width);
                UiMotionHub.Unregister(this);
                if (invalidate != null) invalidate();
                return;
            }
            UiMotionHub.Register(this, owner, StepFrame);
        }

        public void Paint(Graphics graphics, Rectangle trackBounds, int trackRadius, int pillRadius)
        {
            if (trackBounds.Width < 4 || trackBounds.Height < 4) return;
            PixelOffsetMode prevOffset = graphics.PixelOffsetMode;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (GraphicsPath track = UiDrawing.RoundedRectangle(trackBounds, trackRadius))
            using (SolidBrush trackFill = new SolidBrush(UiColors.Field))
                graphics.FillPath(trackFill, track);

            if (!HasThumb)
            {
                graphics.PixelOffsetMode = prevOffset;
                return;
            }
            RectangleF pill = new RectangleF(
                thumbX.Value,
                trackBounds.Y + 2f,
                Math.Max(4f, thumbW.Value),
                Math.Max(4f, trackBounds.Height - 4f));
            float radius = Math.Max(1f, Math.Min((float)pillRadius, pill.Height / 2f));
            if (!UiTheme.IsDark)
            {
                using (GraphicsPath shadow = UiDrawing.RoundedRectangleF(
                    new RectangleF(pill.X, pill.Y + 1f, pill.Width, pill.Height), radius))
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(18, 15, 23, 42)))
                    graphics.FillPath(sb, shadow);
            }
            using (GraphicsPath pillPath = UiDrawing.RoundedRectangleF(pill, radius))
            using (SolidBrush fill = new SolidBrush(UiColors.SegmentActive))
            using (Pen border = new Pen(UiTheme.IsDark
                ? Color.FromArgb(34, 255, 255, 255)
                : Color.FromArgb(18, 15, 23, 42)))
            {
                graphics.FillPath(fill, pillPath);
                graphics.DrawPath(border, pillPath);
            }
            float sheenInset = Math.Min(radius, pill.Width / 2f);
            if (pill.Width > sheenInset * 2f + 2f)
            {
                using (Pen sheen = new Pen(UiTheme.IsDark
                    ? Color.FromArgb(26, 255, 255, 255)
                    : Color.FromArgb(190, 255, 255, 255), 1f))
                    graphics.DrawLine(sheen, pill.Left + sheenInset, pill.Top + 1f, pill.Right - sheenInset, pill.Top + 1f);
            }
            graphics.PixelOffsetMode = prevOffset;
        }

        private bool StepFrame(float dt)
        {
            if (disposed || owner.IsDisposed || owner.Disposing) return false;
            bool movingX = thumbX.Step(dt);
            bool movingW = thumbW.Step(dt);
            if (invalidate != null) invalidate();
            return movingX || movingW;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            UiMotionHub.Unregister(this);
        }
    }

    internal static class UiDrawing
    {
        public static float BeginLogicalPaint(Control control, Graphics graphics)
        {
            // These controls paint onto an opaque window background. Request
            // font smoothing explicitly instead of inheriting a system default
            // that can rasterize custom DrawString text with hard pixel edges.
            graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float scale = GetScale(control);
            using (Matrix transform = graphics.Transform)
            {
                float currentScale = Math.Max(0.001f,
                    (float)Math.Sqrt(
                        transform.Elements[0] * transform.Elements[0] +
                        transform.Elements[1] * transform.Elements[1]));
                float relativeScale = scale / currentScale;
                if (Math.Abs(relativeScale - 1f) > 0.001f)
                {
                    graphics.ScaleTransform(relativeScale, relativeScale,
                        MatrixOrder.Prepend);
                }
            }
            return scale;
        }

        public static int LogicalWidth(Control control)
        {
            return LogicalDimension(control.ClientSize.Width, GetScale(control));
        }

        public static int LogicalHeight(Control control)
        {
            return LogicalDimension(control.ClientSize.Height, GetScale(control));
        }

        public static Font LogicalFont(
            Control control,
            string family,
            float pointSize,
            FontStyle style)
        {
            // The graphics transform handles DPI; pixel fonts avoid a second
            // conversion through the drawing surface's own DPI.
            FontStyle resolvedStyle = style;
            float adjustedPointSize;
            string resolvedFamily = UiFonts.Resolve(family, pointSize, ref resolvedStyle, out adjustedPointSize);
            float pixelSize = Math.Max(1f, adjustedPointSize * 96f / 72f);
            return new Font(resolvedFamily, pixelSize,
                resolvedStyle, GraphicsUnit.Pixel);
        }

        public static Font LogicalFont(Control control, Font source)
        {
            return new Font(source.FontFamily,
                Math.Max(1f, source.SizeInPoints * 96f / 72f),
                source.Style, GraphicsUnit.Pixel,
                source.GdiCharSet, source.GdiVerticalFont);
        }

        public static void StyleButton(Button button, bool primary)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.Tag = primary;
            button.BackColor = primary ? UiColors.Primary : UiColors.Surface;
            button.ForeColor = primary ? Color.White : UiColors.Secondary;
            button.FlatAppearance.MouseOverBackColor = primary
                ? UiColors.PrimaryHover : UiColors.Selection;
            button.FlatAppearance.MouseDownBackColor = primary
                ? UiColors.PrimaryPressed : UiColors.FieldHover;
            button.UseVisualStyleBackColor = false;
            button.Cursor = Cursors.Hand;
        }

        public static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
        {
            int safeRadius = Math.Max(1, Math.Min(radius,
                Math.Min(bounds.Width, bounds.Height) / 2));
            int diameter = safeRadius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter,
                diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter,
                diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static GraphicsPath RoundedRectangleF(RectangleF bounds, float radius)
        {
            float safeRadius = Math.Max(0.5f, Math.Min(radius,
                Math.Min(bounds.Width, bounds.Height) / 2f));
            float diameter = safeRadius * 2f;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180f, 90f);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270f, 90f);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter,
                diameter, diameter, 0f, 90f);
            path.AddArc(bounds.Left, bounds.Bottom - diameter,
                diameter, diameter, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        public static Color UsageColor(int usedPercent)
        {
            if (usedPercent >= 90)
            {
                return UiColors.Danger;
            }

            if (usedPercent >= 75)
            {
                return UiColors.Warning;
            }

            return UiColors.Success;
        }

        public static Color WithAlpha(Color color, int alpha)
        {
            return Color.FromArgb(alpha, color.R, color.G, color.B);
        }

        public static void DrawAppleCard(Graphics graphics, Rectangle bounds, int radius, bool hovered = false)
        {
            DrawAppleCard(graphics, bounds, radius, hovered ? 1f : 0f);
        }

        public static void DrawAppleCard(Graphics graphics, Rectangle bounds, int radius, float highlightBlend)
        {
            if (bounds.Width < 4 || bounds.Height < 4) return;
            bool dark = UiTheme.IsDark;
            float blend = UiMotion.Clamp01(highlightBlend);
            if (!dark)
            {
                Rectangle shadow = new Rectangle(bounds.X, bounds.Y + 1, bounds.Width, bounds.Height);
                using (GraphicsPath shadowPath = RoundedRectangle(shadow, radius))
                using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(13, 15, 23, 42)))
                    graphics.FillPath(shadowBrush, shadowPath);
            }
            Color restBorder = dark ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(18, 15, 23, 42);
            Color activeBorder = WithAlpha(UiColors.Accent, dark ? 150 : 120);
            Color borderColor = blend <= 0.001f ? restBorder
                : blend >= 0.999f ? activeBorder
                : UiMotion.LerpColor(restBorder, activeBorder, blend);
            using (GraphicsPath path = RoundedRectangle(bounds, radius))
            using (SolidBrush fill = new SolidBrush(UiColors.Surface))
            using (Pen border = new Pen(borderColor))
            {
                graphics.FillPath(fill, path);
                graphics.DrawPath(border, path);
            }
            int inset = Math.Min(radius, bounds.Width / 2);
            if (bounds.Width > inset * 2 + 2)
            {
                int sheenAlpha = dark
                    ? (int)Math.Round(24 + 16 * blend)
                    : (int)Math.Round(215 + 30 * blend);
                using (Pen sheen = new Pen(Color.FromArgb(sheenAlpha, 255, 255, 255), 1f))
                    graphics.DrawLine(sheen, bounds.Left + inset, bounds.Top + 1, bounds.Right - inset, bounds.Top + 1);
            }
        }

        public static Color BackdropColor(Control control)
        {
            for (Control parent = control.Parent; parent != null; parent = parent.Parent)
            {
                SurfacePanel surface = parent as SurfacePanel;
                if (surface != null && surface.ShowSoftCard) return UiColors.Surface;
                if (parent.BackColor.A == 255) return parent.BackColor;
            }
            return UiColors.Background;
        }

        private static readonly Dictionary<string, Font> CrispFontCache =
            new Dictionary<string, Font>(StringComparer.Ordinal);

        internal static Font CachedLogicalFont(string family, float pointSize, FontStyle style)
        {
            return GetCachedCrispFont(family, pointSize, 1f, style);
        }

        private static Font GetCachedCrispFont(string family, float logicalPointSize, float scale, FontStyle style)
        {
            FontStyle resolvedStyle = style;
            float adjustedPointSize;
            string resolvedFamily = UiFonts.Resolve(family, logicalPointSize, ref resolvedStyle, out adjustedPointSize);
            float clamped = Math.Max(1f, adjustedPointSize * 96f / 72f * Math.Max(1f, scale));
            int keySize = (int)Math.Round(clamped * 10f);
            string key = resolvedFamily + "|" + keySize + "|" + (int)resolvedStyle;
            lock (CrispFontCache)
            {
                Font cached;
                if (CrispFontCache.TryGetValue(key, out cached)) return cached;
                Font created = new Font(resolvedFamily, clamped, resolvedStyle, GraphicsUnit.Pixel);
                if (CrispFontCache.Count < 128) CrispFontCache[key] = created;
                return created;
            }
        }

        public static void DrawCrispText(
            Control control,
            Graphics graphics,
            string text,
            string family,
            float pointSize,
            FontStyle style,
            Color color,
            Rectangle logicalBounds,
            TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text) || logicalBounds.Width <= 0 || logicalBounds.Height <= 0) return;
            float scale = GetScale(control);
            Rectangle physical = new Rectangle(
                (int)Math.Round(logicalBounds.X * scale, MidpointRounding.AwayFromZero),
                (int)Math.Round(logicalBounds.Y * scale, MidpointRounding.AwayFromZero),
                Math.Max(1, (int)Math.Round(logicalBounds.Width * scale, MidpointRounding.AwayFromZero)),
                Math.Max(1, (int)Math.Round(logicalBounds.Height * scale, MidpointRounding.AwayFromZero)));
            Font font = GetCachedCrispFont(family, pointSize, scale, style);
            TextRenderer.DrawText(graphics, text, font, physical, color, flags | TextFormatFlags.NoPrefix);
        }

        public static Size MeasureCrispText(
            string text,
            string family,
            float pointSize,
            FontStyle style)
        {
            if (string.IsNullOrEmpty(text)) return Size.Empty;
            Font font = GetCachedCrispFont(family, pointSize, 1f, style);
            return TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        private static float GetScale(Control control)
        {
            DpiAwareForm dpiForm = control as DpiAwareForm;
            if (dpiForm == null && control != null)
            {
                dpiForm = control.FindForm() as DpiAwareForm;
            }
            return dpiForm == null
                ? 1f
                : Math.Max(1f, dpiForm.DpiScaleFactor);
        }

        private static int LogicalDimension(int value, float scale)
        {
            return (int)Math.Round(value / Math.Max(1f, scale),
                MidpointRounding.AwayFromZero);
        }
    }

    internal static class UiFonts
    {
        public static readonly string UiFamily = ResolveFirst(
            "PingFang SC", "HarmonyOS Sans SC", "MiSans", "Noto Sans SC", "Microsoft YaHei UI");
        public static readonly string UiMediumFamily = ResolveFirst(
            "PingFang SC Medium", "HarmonyOS Sans SC Medium", "MiSans Medium", "Noto Sans SC Medium", UiFamily);
        public static readonly string NumericFamily = ResolveFirst(
            "Segoe UI Variable Text", "Segoe UI");
        public static readonly string DisplayFamily = ResolveFirst(
            "Segoe UI Variable Display", "Segoe UI");

        private static string ResolveFirst(params string[] candidates)
        {
            try
            {
                using (System.Drawing.Text.InstalledFontCollection installed = new System.Drawing.Text.InstalledFontCollection())
                {
                    HashSet<string> available = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (FontFamily family in installed.Families)
                        available.Add(family.Name);
                    foreach (string candidate in candidates)
                        if (!string.IsNullOrEmpty(candidate) && available.Contains(candidate))
                            return candidate;
                }
            }
            catch { }
            return candidates[candidates.Length - 1];
        }

        private static readonly bool UsesModernUiFont =
            !string.Equals(UiFamily, "Microsoft YaHei UI", StringComparison.OrdinalIgnoreCase);
        private static readonly bool UsesModernNumericFont =
            !string.Equals(NumericFamily, "Segoe UI", StringComparison.OrdinalIgnoreCase);

        public static string Resolve(string requested, float logicalPointSize, ref FontStyle style, out float adjustedPointSize)
        {
            adjustedPointSize = logicalPointSize;
            if (string.Equals(requested, "Microsoft YaHei UI", StringComparison.OrdinalIgnoreCase))
            {
                if (UsesModernUiFont && logicalPointSize <= 11.5f)
                    adjustedPointSize = logicalPointSize + 0.6f;
                return UiFamily;
            }
            if (string.Equals(requested, "Segoe UI", StringComparison.OrdinalIgnoreCase))
            {
                if (logicalPointSize >= 13.5f) return DisplayFamily;
                if (UsesModernNumericFont) adjustedPointSize = logicalPointSize + 0.4f;
                return NumericFamily;
            }
            return requested;
        }

        public static Font Create(string requested, float pointSize, FontStyle style = FontStyle.Regular)
        {
            FontStyle resolvedStyle = style;
            float adjustedPointSize;
            string family = Resolve(requested, pointSize, ref resolvedStyle, out adjustedPointSize);
            return new Font(family, adjustedPointSize, resolvedStyle);
        }
    }

    internal enum GlyphButtonStyle
    {
        Default,
        Subtle,
        Segment,
        PillTab,
        Ghost
    }

    internal sealed class RoundedButton : Button
    {
        private bool hovered;
        private bool pressed;

        public bool ShowBorder { get; set; }
        public bool ShowActiveIndicator { get; set; }
        public Color NavBadgeColor { get; set; }
        public string NavBadgeGlyph { get; set; }

        public RoundedButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            SetStyle(ControlStyles.Opaque, false);
            NavBadgeColor = Color.Empty;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush background = new SolidBrush(UiDrawing.BackdropColor(this)))
                e.Graphics.FillRectangle(background, ClientRectangle);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovered = true;
            base.OnMouseEnter(e);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovered = false;
            pressed = false;
            base.OnMouseLeave(e);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            pressed = e.Button == MouseButtons.Left;
            base.OnMouseDown(e);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            pressed = false;
            base.OnMouseUp(e);
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!pressed || Capture) return;
            pressed = false;
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            System.Drawing.Drawing2D.GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle bounds = new Rectangle(1, 1,
                UiDrawing.LogicalWidth(this) - 2, UiDrawing.LogicalHeight(this) - 2);
            Color fill = !Enabled ? UiColors.Border : pressed
                ? FlatAppearance.MouseDownBackColor : hovered
                    ? FlatAppearance.MouseOverBackColor : BackColor;
            using (GraphicsPath path = UiDrawing.RoundedRectangle(bounds, 9))
            using (SolidBrush background = new SolidBrush(fill))
            {
                e.Graphics.FillPath(background, path);
                if (ShowBorder && Enabled && !(Tag is bool && (bool)Tag))
                {
                    using (Pen outline = new Pen(UiTheme.IsDark
                        ? Color.FromArgb(26, 255, 255, 255)
                        : Color.FromArgb(24, 15, 23, 42)))
                        e.Graphics.DrawPath(outline, path);
                }
                if (ShowActiveIndicator && Enabled && NavBadgeColor.IsEmpty)
                {
                    using (GraphicsPath bar = UiDrawing.RoundedRectangle(
                        new Rectangle(bounds.Left + 2, bounds.Top + 8, 3, Math.Max(6, bounds.Height - 16)), 2))
                    using (SolidBrush indicator = new SolidBrush(UiColors.Accent))
                        e.Graphics.FillPath(indicator, bar);
                }
                if (!NavBadgeColor.IsEmpty)
                {
                    int badgeSize = 20;
                    int badgeY = (UiDrawing.LogicalHeight(this) - badgeSize) / 2;
                    Rectangle badge = new Rectangle(9, badgeY, badgeSize, badgeSize);
                    using (GraphicsPath badgePath = UiDrawing.RoundedRectangle(badge, 6))
                    using (SolidBrush badgeBrush = new SolidBrush(NavBadgeColor))
                    {
                        e.Graphics.FillPath(badgeBrush, badgePath);
                    }
                    if (!string.IsNullOrEmpty(NavBadgeGlyph))
                    {
                        using (Font glyphFont = UiDrawing.LogicalFont(this, "Segoe UI Symbol", 9f, FontStyle.Bold))
                        using (SolidBrush glyphBrush = new SolidBrush(Color.White))
                        using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            e.Graphics.DrawString(NavBadgeGlyph, glyphFont, glyphBrush, badge, center);
                    }
                }
                if (Focused && ShowFocusCues)
                {
                    using (Pen focus = new Pen(UiColors.Accent))
                        e.Graphics.DrawPath(focus, path);
                }
            }
            e.Graphics.Restore(state);
            Rectangle textBounds = new Rectangle(Padding.Left, Padding.Top,
                Math.Max(1, Width - Padding.Horizontal), Math.Max(1, Height - Padding.Vertical));
            TextFormatFlags flags = TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            flags |= TextAlign == ContentAlignment.MiddleLeft
                ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(e.Graphics, Text, Font, textBounds,
                Enabled ? ForeColor : UiColors.Muted, flags);
        }
    }

    internal sealed class SurfacePanel : Panel
    {
        public bool ShowTopRule { get; set; }
        public bool ShowSoftCard { get; set; }
        public int CardRadius { get; set; }
        public Color AccentStripeColor { get; set; }

        public SurfacePanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor |
                ControlStyles.UserPaint, true);
            BackColor = UiColors.Background;
            ShowTopRule = true;
            CardRadius = 14;
            AccentStripeColor = Color.Empty;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            if (!ShowTopRule && !ShowSoftCard) return;
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int w = UiDrawing.LogicalWidth(this);
            int h = UiDrawing.LogicalHeight(this);
            if (ShowSoftCard && w > 4 && h > 4)
            {
                Rectangle card = new Rectangle(0, 0, w - 1, h - 2);
                UiDrawing.DrawAppleCard(e.Graphics, card, CardRadius);
                if (!AccentStripeColor.IsEmpty)
                {
                    Color stripe = UiColors.Normalize(AccentStripeColor);
                    using (GraphicsPath bar = UiDrawing.RoundedRectangle(
                        new Rectangle(5, 12, 3, Math.Max(8, h - 25)), 2))
                    using (SolidBrush brush = new SolidBrush(stripe))
                        e.Graphics.FillPath(brush, bar);
                }
            }
            else if (ShowTopRule)
            {
                using (Pen divider = new Pen(UiDrawing.WithAlpha(UiColors.Border, UiTheme.IsDark ? 120 : 155)))
                    e.Graphics.DrawLine(divider, 0, 1, w, 1);
            }
            e.Graphics.Restore(state);
        }
    }

    internal sealed class SwitchCheckBox : CheckBox
    {
        private SpringFloat knob = new SpringFloat(0f, 380f, 32f);
        private bool pressed;

        public SwitchCheckBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.Opaque |
                ControlStyles.UserPaint, true);
            AutoSize = false;
            BackColor = UiColors.Surface;
            Cursor = Cursors.Hand;
        }

        protected override void OnCheckedChanged(EventArgs e)
        {
            base.OnCheckedChanged(e);
            float target = Checked ? 1f : 0f;
            if (!UiMotion.ShouldAnimate(this))
            {
                knob.Snap(target);
                UiMotionHub.Unregister(this);
                Invalidate();
                return;
            }
            knob.Target = target;
            UiMotionHub.Register(this, this, StepSwitch);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            if (mevent.Button == MouseButtons.Left && Enabled) { pressed = true; Invalidate(); }
            base.OnMouseDown(mevent);
        }

        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            if (pressed) { pressed = false; Invalidate(); }
            base.OnMouseUp(mevent);
        }

        protected override void OnMouseLeave(EventArgs eventargs)
        {
            if (pressed) { pressed = false; Invalidate(); }
            base.OnMouseLeave(eventargs);
        }

        private bool StepSwitch(float dt)
        {
            if (IsDisposed || Disposing) return false;
            bool moving = knob.Step(dt);
            Invalidate();
            return moving;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) UiMotionHub.Unregister(this);
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (SolidBrush background = new SolidBrush(BackColor))
                e.Graphics.FillRectangle(background, ClientRectangle);
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int width = UiDrawing.LogicalWidth(this);
            int height = UiDrawing.LogicalHeight(this);
            float progress = UiMotion.ShouldAnimate(this) ? UiMotion.Clamp01(knob.Value) : (Checked ? 1f : 0f);
            Rectangle track = new Rectangle(width - 42, (height - 22) / 2, 40, 22);
            Color trackColor = !Enabled ? UiColors.Border
                : UiMotion.LerpColor(UiColors.SwitchOff, UiColors.Success, progress);
            using (GraphicsPath path = UiDrawing.RoundedRectangle(track, 11))
            using (SolidBrush fill = new SolidBrush(trackColor))
            using (SolidBrush knobBrush = new SolidBrush(Color.White))
            using (Font font = UiDrawing.LogicalFont(this,
                "Microsoft YaHei UI", 8.5f, FontStyle.Regular))
            using (SolidBrush text = new SolidBrush(Enabled ? UiColors.Text : UiColors.Muted))
            using (StringFormat format = new StringFormat())
            {
                e.Graphics.FillPath(fill, path);
                float knobW = pressed && Enabled ? 20f : 16f;
                float knobTravel = track.Width - 6f - knobW;
                float knobX = track.Left + 3f + knobTravel * progress;
                float knobY = track.Top + 3f;
                if (knobW > 16.5f)
                {
                    Rectangle pillRect = new Rectangle((int)Math.Round(knobX), (int)Math.Round(knobY),
                        (int)Math.Round(knobW), 16);
                    using (GraphicsPath pill = UiDrawing.RoundedRectangle(pillRect, 8))
                    {
                        e.Graphics.FillPath(knobBrush, pill);
                        if (!UiTheme.IsDark)
                        using (Pen rim = new Pen(Color.FromArgb(26, 0, 0, 0), 0.75f))
                            e.Graphics.DrawPath(rim, pill);
                    }
                }
                else
                {
                    e.Graphics.FillEllipse(knobBrush, knobX, knobY, 16f, 16f);
                    if (!UiTheme.IsDark)
                    {
                        using (Pen rim = new Pen(Color.FromArgb(26, 0, 0, 0), 0.75f))
                            e.Graphics.DrawEllipse(rim, knobX, knobY, 16f, 16f);
                    }
                }
                format.LineAlignment = StringAlignment.Center;
                format.FormatFlags = StringFormatFlags.NoWrap;
                format.Trimming = StringTrimming.EllipsisCharacter;
                e.Graphics.DrawString(Text, font, text,
                    new RectangleF(0, 0, Math.Max(1, width - 54), height), format);
                if (Focused && ShowFocusCues)
                {
                    using (Pen focus = new Pen(UiColors.Accent))
                    {
                        focus.DashStyle = DashStyle.Dot;
                        Rectangle outline = Rectangle.Inflate(track, 1, 2);
                        using (GraphicsPath focusRing = UiDrawing.RoundedRectangle(outline, 13))
                            e.Graphics.DrawPath(focus, focusRing);
                    }
                }
            }
        }
    }

    internal sealed class UsageMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return UiColors.Surface; } }
        public override Color ImageMarginGradientBegin { get { return UiColors.Surface; } }
        public override Color ImageMarginGradientMiddle { get { return UiColors.Surface; } }
        public override Color ImageMarginGradientEnd { get { return UiColors.Surface; } }
        public override Color MenuItemSelected { get { return UiColors.Selection; } }
        public override Color MenuItemBorder { get { return UiColors.Selection; } }
        public override Color MenuBorder { get { return UiColors.Border; } }
        public override Color SeparatorDark { get { return UiColors.Border; } }
        public override Color SeparatorLight { get { return UiColors.Surface; } }
        public override Color CheckBackground { get { return UiColors.Selection; } }
        public override Color CheckSelectedBackground { get { return UiColors.Selection; } }
        public override Color CheckPressedBackground { get { return UiColors.Selection; } }
    }

    internal sealed class BrandMarkControl : Control
    {
        public BrandMarkControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.SupportsTransparentBackColor |
                ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            Size = new Size(40, 40);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int logicalWidth = UiDrawing.LogicalWidth(this);
            int logicalHeight = UiDrawing.LogicalHeight(this);
            Rectangle bounds = new Rectangle(
                1, 1, logicalWidth - 3, logicalHeight - 3);

            using (GraphicsPath path = UiDrawing.RoundedRectangle(bounds, 12))
            using (LinearGradientBrush gradient = new LinearGradientBrush(
                bounds,
                Color.FromArgb(45, 212, 191),
                Color.FromArgb(56, 189, 248),
                45f))
            {
                e.Graphics.FillPath(gradient, path);
            }

            Rectangle inner = new Rectangle(
                9, 9, logicalWidth - 18, logicalHeight - 18);
            using (Pen ring = new Pen(Color.FromArgb(235, 255, 255, 255), 2.2f))
            using (Pen tail = new Pen(Color.FromArgb(120, 255, 255, 255), 2.2f))
            using (SolidBrush center = new SolidBrush(Color.FromArgb(230, 8, 18, 27)))
            {
                ring.StartCap = LineCap.Round;
                ring.EndCap = LineCap.Round;
                tail.StartCap = LineCap.Round;
                tail.EndCap = LineCap.Round;
                e.Graphics.DrawArc(ring, inner, -86, 225);
                e.Graphics.DrawArc(tail, inner, 154, 78);
                e.Graphics.FillEllipse(center,
                    logicalWidth / 2 - 3, logicalHeight / 2 - 3, 6, 6);
            }
        }
    }

    internal sealed class PillLabelControl : Control
    {
        private Color accent = Color.FromArgb(45, 212, 191);

        public PillLabelControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.SupportsTransparentBackColor |
                ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            Font = UiFonts.Create("Segoe UI", 9.2f, FontStyle.Bold);
            Size = new Size(84, 28);
            Text = "--";
            AccessibleRole = AccessibleRole.StaticText;
        }

        public void SetValue(string value, Color valueAccent)
        {
            Text = string.IsNullOrWhiteSpace(value) ? "--" : value;
            AccessibleName = "方案 · " + Text;
            accent = valueAccent;
            Invalidate();
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int logicalWidth = UiDrawing.LogicalWidth(this);
            int logicalHeight = UiDrawing.LogicalHeight(this);
            Color stateColor = UiColors.Normalize(accent);
            Size measured = UiDrawing.MeasureCrispText(Text, Font.FontFamily.Name, Font.SizeInPoints, Font.Style);
            int pillWidth = Math.Min(logicalWidth - 2, Math.Max(50, measured.Width + 26));
            int pillHeight = Math.Min(logicalHeight - 2, 24);
            int pillY = (logicalHeight - pillHeight) / 2;
            Rectangle pillRect = new Rectangle(0, pillY, pillWidth, pillHeight);
            using (GraphicsPath pill = UiDrawing.RoundedRectangle(pillRect, pillHeight / 2))
            using (SolidBrush fill = new SolidBrush(UiDrawing.WithAlpha(stateColor, UiTheme.IsDark ? 34 : 22)))
            using (Pen border = new Pen(UiDrawing.WithAlpha(stateColor, UiTheme.IsDark ? 72 : 52)))
            using (SolidBrush dot = new SolidBrush(stateColor))
            {
                e.Graphics.FillPath(fill, pill);
                e.Graphics.DrawPath(border, pill);
                e.Graphics.FillEllipse(dot, 9, pillY + (pillHeight - 5) / 2f, 5, 5);
            }
            e.Graphics.Restore(state);
            UiDrawing.DrawCrispText(this, e.Graphics, Text, Font.FontFamily.Name, Font.SizeInPoints, Font.Style,
                UiTheme.IsDark ? stateColor : UiColors.Secondary,
                new Rectangle(18, pillY, Math.Max(1, pillWidth - 22), pillHeight),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    internal sealed class GlyphButtonControl : Control
    {
        private bool hovered;
        private bool pressed;
        private bool selected;
        private string displayText;

        public GlyphButtonControl(string text, bool primary)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.SupportsTransparentBackColor |
                ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            Primary = primary;
            Flat = !primary;
            displayText = text;
            Text = text;
            AccessibleName = text;
            Font = UiFonts.Create("Microsoft YaHei UI", 9.2f, FontStyle.Regular);
            ForeColor = primary ? Color.White : UiColors.Secondary;
        }

        public bool Primary { get; private set; }
        public bool Flat { get; set; }
        public GlyphButtonStyle VisualStyle { get; set; }
        public bool ExternalSegmentThumb { get; set; }
        public bool Selected
        {
            get { return selected; }
            set
            {
                if (selected == value) return;
                selected = value;
                if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
                Invalidate();
            }
        }

        public string DisplayText
        {
            get { return displayText; }
            set
            {
                displayText = value ?? string.Empty;
                Text = displayText;
                AccessibleName = displayText;
                Invalidate();
            }
        }

        public void PerformClick()
        {
            if (Enabled) OnClick(EventArgs.Empty);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Enabled && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space))
            {
                e.SuppressKeyPress = true;
                PerformClick();
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new ButtonAccessibleObject(this);
        }

        private sealed class ButtonAccessibleObject : ControlAccessibleObject
        {
            private readonly GlyphButtonControl button;

            public ButtonAccessibleObject(GlyphButtonControl owner) : base(owner)
            {
                button = owner;
            }

            public override string DefaultAction { get { return "按下"; } }
            public override AccessibleStates State
            {
                get { return base.State | (button.Selected ? AccessibleStates.Selected : AccessibleStates.None); }
            }

            public override void DoDefaultAction()
            {
                if (button.IsHandleCreated)
                    button.BeginInvoke(new MethodInvoker(button.PerformClick));
                else
                    button.PerformClick();
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovered = false;
            pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled)
            {
                pressed = true;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int logicalWidth = UiDrawing.LogicalWidth(this);
            int logicalHeight = UiDrawing.LogicalHeight(this);

            Rectangle bounds;
            int radius;
            Color border = Color.Transparent;
            Color background = Color.Transparent;
            Color textColor = Enabled ? ForeColor : UiColors.Muted;
            bool boldText = false;
            bool drawUnderline = false;

            if (Primary)
            {
                bounds = new Rectangle(0, 0, logicalWidth - 1, logicalHeight - 1);
                radius = Math.Min(9, logicalHeight / 2);
                background = !Enabled ? UiColors.Track
                    : pressed ? UiColors.PrimaryPressed
                    : hovered ? UiColors.PrimaryHover : UiColors.Primary;
                textColor = Enabled ? Color.White : UiColors.Muted;
                boldText = true;
            }
            else if (VisualStyle == GlyphButtonStyle.Segment)
            {
                bounds = new Rectangle(2, 2, Math.Max(1, logicalWidth - 5), Math.Max(1, logicalHeight - 5));
                radius = Math.Min(7, bounds.Height / 2);
                if (Selected)
                {
                    if (!ExternalSegmentThumb)
                    {
                        if (!UiTheme.IsDark)
                        {
                            using (GraphicsPath shadow = UiDrawing.RoundedRectangle(
                                new Rectangle(bounds.X, bounds.Y + 1, bounds.Width, bounds.Height), Math.Max(1, radius)))
                            using (SolidBrush sb = new SolidBrush(Color.FromArgb(16, 15, 23, 42)))
                                e.Graphics.FillPath(sb, shadow);
                        }
                        background = UiColors.SegmentActive;
                        border = UiTheme.IsDark
                            ? Color.FromArgb(26, 255, 255, 255)
                            : Color.FromArgb(18, 15, 23, 42);
                    }
                    textColor = UiColors.Text;
                    boldText = true;
                }
                else
                {
                    background = pressed ? UiColors.FieldHover
                        : hovered ? UiDrawing.WithAlpha(UiColors.Surface, UiTheme.IsDark ? 60 : 120) : Color.Transparent;
                    textColor = hovered ? UiColors.Text : UiColors.Muted;
                }
            }
            else if (VisualStyle == GlyphButtonStyle.PillTab)
            {
                bounds = new Rectangle(1, 2, Math.Max(1, logicalWidth - 3), Math.Max(1, logicalHeight - 5));
                radius = Math.Min(7, bounds.Height / 2);
                if (Selected)
                {
                    background = UiColors.Selection;
                    border = UiDrawing.WithAlpha(UiColors.Accent, UiTheme.IsDark ? 72 : 48);
                    textColor = UiColors.Accent;
                    boldText = true;
                }
                else
                {
                    background = pressed ? UiColors.FieldHover : hovered ? UiColors.Field : Color.Transparent;
                    textColor = hovered ? UiColors.Secondary : UiColors.Muted;
                }
            }
            else if (VisualStyle == GlyphButtonStyle.Subtle)
            {
                bounds = new Rectangle(0, 1, Math.Max(1, logicalWidth - 1), Math.Max(1, logicalHeight - 3));
                radius = Math.Min(8, bounds.Height / 2);
                if (!Enabled)
                {
                    background = UiDrawing.WithAlpha(UiColors.Field, UiTheme.IsDark ? 140 : 180);
                    border = UiDrawing.WithAlpha(UiColors.Border, UiTheme.IsDark ? 90 : 120);
                    textColor = UiColors.Muted;
                }
                else
                {
                    background = pressed ? UiColors.FieldHover : hovered ? UiColors.Field : UiColors.Surface;
                    border = UiDrawing.WithAlpha(UiColors.Border, UiTheme.IsDark ? 165 : 205);
                    textColor = hovered ? UiColors.Text : UiColors.Secondary;
                }
            }
            else if (VisualStyle == GlyphButtonStyle.Ghost)
            {
                bounds = new Rectangle(1, 1, Math.Max(1, logicalWidth - 3), Math.Max(1, logicalHeight - 3));
                radius = Math.Min(8, bounds.Height / 2);
                background = !Enabled ? Color.Transparent
                    : pressed ? UiColors.FieldHover : hovered ? UiColors.Field : Color.Transparent;
                textColor = !Enabled ? UiColors.Muted : hovered ? UiColors.Text : ForeColor;
            }
            else
            {
                bounds = new Rectangle(0, 0, logicalWidth - 1, logicalHeight - 1);
                radius = Math.Min(10, logicalHeight / 2);
                background = !Enabled ? (Flat ? Color.Transparent : UiColors.Track)
                    : pressed ? UiColors.FieldHover : hovered ? UiColors.Track
                        : Flat ? Color.Transparent : UiColors.Surface;
                textColor = Enabled ? (Selected ? UiColors.Accent : ForeColor) : UiColors.Muted;
                drawUnderline = Selected;
            }

            using (GraphicsPath path = UiDrawing.RoundedRectangle(bounds, Math.Max(1, radius)))
            {
                if (background.A > 0)
                using (SolidBrush backgroundBrush = new SolidBrush(background))
                    e.Graphics.FillPath(backgroundBrush, path);
                if (border.A > 0)
                using (Pen borderPen = new Pen(border))
                    e.Graphics.DrawPath(borderPen, path);
                if (Focused && ShowFocusCues)
                {
                    using (Pen focus = new Pen(UiColors.Accent))
                    {
                        e.Graphics.DrawPath(focus, path);
                    }
                }
            }

            if (drawUnderline)
            using (Pen underline = new Pen(UiColors.Accent, 1.5f))
                e.Graphics.DrawLine(underline, 10, logicalHeight - 2, logicalWidth - 10, logicalHeight - 2);
            e.Graphics.Restore(state);

            FontStyle style = boldText ? FontStyle.Bold : Font.Style;
            UiDrawing.DrawCrispText(this, e.Graphics, displayText, Font.FontFamily.Name, Font.SizeInPoints, style,
                textColor, new Rectangle(2, 0, Math.Max(1, logicalWidth - 4), logicalHeight),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    internal sealed class StatusBannerControl : Control
    {
        private string headline = "准备读取额度";
        private string detail = "正在连接 Codex 本地接口";
        private Color accent = UiColors.Accent;

        public StatusBannerControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.SupportsTransparentBackColor |
                ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            Size = new Size(388, 64);
        }

        public void SetLoading()
        {
            headline = "正在同步额度";
            detail = "通过 Codex 本地只读接口获取最新数据";
            accent = UiColors.Accent;
            AccessibleName = headline + " · " + detail;
            Invalidate();
        }

        public void SetCustom(string title, string message, Color accentColor)
        {
            headline = title ?? string.Empty;
            detail = message ?? string.Empty;
            accent = accentColor;
            AccessibleName = string.IsNullOrEmpty(detail) ? headline : headline + " · " + detail;
            Invalidate();
        }

        public void SetSnapshot(UsageSnapshot snapshot, bool stale)
        {
            if (stale)
            {
                headline = "正在显示最近缓存";
                detail = "等待下一次同步，仍可查看最近额度";
                accent = UiColors.Warning;
                AccessibleName = headline + " · " + detail;
                Invalidate();
                return;
            }

            int highest = 0;
            if (snapshot != null && snapshot.Primary != null)
            {
                highest = Math.Max(highest, snapshot.Primary.UsedPercent);
            }
            if (snapshot != null && snapshot.Secondary != null)
            {
                highest = Math.Max(highest, snapshot.Secondary.UsedPercent);
            }

            if (highest >= 100)
            {
                headline = "额度已耗尽";
                detail = "请查看对应窗口的重置时间";
                accent = UiColors.Danger;
            }
            else if (highest >= 90)
            {
                headline = "剩余额度较低";
                detail = "建议留意最近的额度重置时间";
                accent = UiColors.Danger;
            }
            else if (highest >= 75)
            {
                headline = "剩余额度偏紧";
                detail = "仍可继续使用，注意长期窗口余量";
                accent = UiColors.Warning;
            }
            else if (snapshot == null || (snapshot.Primary == null && snapshot.Secondary == null))
            {
                headline = "暂无额度数据";
                detail = "可查看已同步的 Token 记录";
                accent = UiColors.Muted;
            }
            else
            {
                headline = "剩余额度充足";
                detail = snapshot != null && snapshot.Primary == null &&
                    snapshot.Secondary != null ?
                    (snapshot.Secondary.Label ?? "当前额度窗口") + "可正常使用" :
                    "短期与长期窗口均可正常使用";
                accent = UiColors.Success;
            }

            AccessibleName = headline + " · " + detail;
            Invalidate();
        }

        public void SetError(string message)
        {
            headline = "暂时无法读取额度";
            string value = message ?? string.Empty;
            if (value.IndexOf("Windows 桌面版", StringComparison.OrdinalIgnoreCase) >= 0 ||
                value.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                detail = "请打开或更新 Codex 桌面版，登录后返回刷新";
            }
            else if (value.IndexOf("未找到 Codex", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                detail = "未检测到 Codex 桌面版，请打开或更新后刷新";
            }
            else if (value.IndexOf("尚未登录", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                detail = "请先在 Codex 桌面版完成登录，再返回刷新";
            }
            else if (value.IndexOf("过旧", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                detail = "当前 Codex 桌面版过旧，请更新后返回刷新";
            }
            else
            {
                detail = "请打开或更新 Codex 桌面版，登录后返回刷新";
            }
            accent = UiColors.Danger;
            AccessibleName = headline + " · " + detail;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int logicalWidth = UiDrawing.LogicalWidth(this);
            int logicalHeight = UiDrawing.LogicalHeight(this);
            Color stateColor = UiColors.Normalize(accent);
            bool inline = logicalHeight < 40;

            if (inline && logicalWidth > 8 && logicalHeight > 6)
            {
                Rectangle pill = new Rectangle(0, 0, logicalWidth - 1, logicalHeight - 1);
                using (GraphicsPath path = UiDrawing.RoundedRectangle(pill, 8))
                using (SolidBrush fill = new SolidBrush(UiDrawing.WithAlpha(stateColor, UiTheme.IsDark ? 24 : 18)))
                using (Pen border = new Pen(UiDrawing.WithAlpha(stateColor, UiTheme.IsDark ? 52 : 40)))
                {
                    e.Graphics.FillPath(fill, path);
                    e.Graphics.DrawPath(border, path);
                }
            }

            float dotX = inline ? 11f : 1f;
            float dotY = inline ? (logicalHeight - 6f) / 2f : 7f;
            using (SolidBrush dot = new SolidBrush(stateColor))
            {
                e.Graphics.FillEllipse(dot, dotX, dotY, 6, 6);
            }
            e.Graphics.Restore(state);

            Color titleColor = inline ? stateColor : UiColors.Secondary;
            if (inline)
            {
                int titleX = 21;
                Size headlineSize = UiDrawing.MeasureCrispText(headline, "Microsoft YaHei UI", 9.2f, FontStyle.Bold);
                int titleW = Math.Min(logicalWidth - titleX - 8, headlineSize.Width + 2);
                UiDrawing.DrawCrispText(this, e.Graphics, headline, "Microsoft YaHei UI", 9.2f, FontStyle.Bold,
                    titleColor, new Rectangle(titleX, 0, titleW, logicalHeight),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                int detailX = titleX + titleW + 5;
                if (detailX < logicalWidth - 16)
                {
                    UiDrawing.DrawCrispText(this, e.Graphics, "· " + detail, "Microsoft YaHei UI", 9.0f, FontStyle.Regular,
                        UiColors.Muted, new Rectangle(detailX, 0, logicalWidth - detailX - 8, logicalHeight),
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                }
            }
            else
            {
                UiDrawing.DrawCrispText(this, e.Graphics, headline, "Microsoft YaHei UI", 9.2f, FontStyle.Bold,
                    titleColor, new Rectangle(12, 1, logicalWidth - 12, 20),
                    TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                UiDrawing.DrawCrispText(this, e.Graphics, detail, "Microsoft YaHei UI", 8.8f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(12, 22, logicalWidth - 12, 20),
                    TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }
        }
    }

    internal sealed class InfoRowControl : Control
    {
        private string valueText = "尚未读取";

        public InfoRowControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.SupportsTransparentBackColor |
                ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            Size = new Size(388, 42);
        }

        public void SetValue(string value)
        {
            valueText = string.IsNullOrWhiteSpace(value) ? "--" : value;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int logicalWidth = UiDrawing.LogicalWidth(this);
            int logicalHeight = UiDrawing.LogicalHeight(this);
            Rectangle bounds = new Rectangle(
                0, 0, logicalWidth - 1, logicalHeight - 1);

            using (GraphicsPath path = UiDrawing.RoundedRectangle(bounds, 11))
            using (SolidBrush background = new SolidBrush(Color.FromArgb(16, 23, 33)))
            using (Pen border = new Pen(Color.FromArgb(37, 48, 63)))
            {
                e.Graphics.FillPath(background, path);
                e.Graphics.DrawPath(border, path);
            }

            using (SolidBrush iconBackground = new SolidBrush(Color.FromArgb(26, 56, 61)))
            using (Pen iconPen = new Pen(Color.FromArgb(94, 234, 212), 1.5f))
            {
                e.Graphics.FillEllipse(iconBackground, 13, 10, 22, 22);
                e.Graphics.DrawEllipse(iconPen, 19, 15, 10, 10);
                e.Graphics.DrawLine(iconPen, 24, 17, 24, 23);
            }

            using (Font labelFont = UiDrawing.LogicalFont(
                this, "Microsoft YaHei UI", 8.5f, FontStyle.Regular))
            using (Font valueFont = UiDrawing.LogicalFont(
                this, "Microsoft YaHei UI", 8.5f, FontStyle.Bold))
            using (SolidBrush labelBrush = new SolidBrush(Color.FromArgb(138, 154, 175)))
            using (SolidBrush valueBrush = new SolidBrush(Color.FromArgb(209, 220, 233)))
            {
                e.Graphics.DrawString("额外额度", labelFont, labelBrush, 46, 12);
                SizeF valueSize = e.Graphics.MeasureString(valueText, valueFont);
                e.Graphics.DrawString(valueText, valueFont, valueBrush,
                    logicalWidth - valueSize.Width - 15, 12);
            }
        }
    }
}
