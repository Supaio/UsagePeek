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
        private static volatile int targetRefreshHz = 60;
        private static volatile int primaryRefreshHz = 60;
        private static long lastRefreshProbeTicks;

        [DllImport("dwmapi.dll")]
        private static extern int DwmFlush();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettings(string deviceName, int modeNumber, ref NativeDisplayMode mode);

        [StructLayout(LayoutKind.Explicit, Size = 220)]
        private struct NativeDisplayMode
        {
            [FieldOffset(68)] internal ushort Size;
            [FieldOffset(184)] internal uint DisplayFrequency;
        }

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

        [DllImport("user32.dll")]
        private static extern uint GetQueueStatus(uint flags);

        private const uint RdwUpdateNow = 0x0100;
        private const uint RdwAllChildren = 0x0080;
        private const uint QsKey = 0x0001;
        private const uint QsMouseButton = 0x0004;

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

        internal static int QueryDisplayRefreshHz(Screen screen)
        {
            try
            {
                Screen target = screen ?? Screen.PrimaryScreen;
                if (target == null) return 60;
                NativeDisplayMode mode = new NativeDisplayMode();
                mode.Size = (ushort)Marshal.SizeOf(typeof(NativeDisplayMode));
                if (EnumDisplaySettings(target.DeviceName, -1, ref mode) && mode.DisplayFrequency > 1)
                    return (int)Math.Max(60u, mode.DisplayFrequency);
            }
            catch { }
            return 60;
        }

        private static void UpdateTargetRefreshRate(Control owner, bool force)
        {
            long now = Stopwatch.GetTimestamp();
            if (!force && lastRefreshProbeTicks != 0 &&
                (now - lastRefreshProbeTicks) * 1000d / Stopwatch.Frequency < 1500d)
                return;
            lastRefreshProbeTicks = now;
            int pHz = QueryDisplayRefreshHz(Screen.PrimaryScreen);
            int wHz = pHz;
            try
            {
                if (owner != null && !owner.IsDisposed && owner.IsHandleCreated)
                    wHz = QueryDisplayRefreshHz(Screen.FromHandle(owner.Handle));
            }
            catch { wHz = pHz; }
            primaryRefreshHz = pHz;
            targetRefreshHz = wHz;
        }

        private static void EnsurePacer(Control owner)
        {
            UpdateTargetRefreshRate(owner, true);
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
                long lastWakeTicks = 0;
                while (true)
                {
                    WakeEvent.Wait();
                    int targetHz = targetRefreshHz;
                    int primaryHz = primaryRefreshHz;
                    if (targetHz > primaryHz && targetHz > 1)
                    {
                        // Window sits on a higher-refresh secondary monitor (e.g., 300Hz secondary + 165Hz primary).
                        // Windows DwmFlush() only follows the primary monitor, so pace at the monitor's exact uncapped rate.
                        double intervalMs = 1000.0d / targetHz;
                        long nowTicks = Stopwatch.GetTimestamp();
                        double elapsedMs = lastWakeTicks == 0
                            ? intervalMs
                            : (nowTicks - lastWakeTicks) * 1000d / Stopwatch.Frequency;
                        double waitMs = intervalMs - elapsedMs;
                        if (waitMs > 0.15d) SleepHighRes(fallbackTimer, waitMs);
                        lastWakeTicks = Stopwatch.GetTimestamp();
                    }
                    else
                    {
                        long before = Stopwatch.GetTimestamp();
                        int hr = -1;
                        try { hr = DwmFlush(); }
                        catch { hr = -1; }
                        long after = Stopwatch.GetTimestamp();
                        double blockMs = (after - before) * 1000d / Stopwatch.Frequency;
                        double sinceLastMs = lastWakeTicks == 0
                            ? 1000.0d / Math.Max(60, targetHz)
                            : (after - lastWakeTicks) * 1000d / Stopwatch.Frequency;
                        if (hr != 0 || (blockMs < 0.2d && sinceLastMs < 0.5d))
                        {
                            // Guard ONLY against failed/headless DwmFlush (>2000Hz busy spin); zero FPS cap on real monitors.
                            double intervalMs = 1000.0d / Math.Max(60, targetHz);
                            double padMs = Math.Max(0.5d, intervalMs - sinceLastMs);
                            SleepHighRes(fallbackTimer, padMs);
                            after = Stopwatch.GetTimestamp();
                        }
                        lastWakeTicks = after;
                    }
                    if (!WakeEvent.IsSet) continue;
                    // If the previous frame is still painting, skip this beat cleanly instead of piling up BeginInvoke.
                    if (Volatile.Read(ref framePending) == 0)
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
                float defaultDt = 1f / Math.Max(60, targetRefreshHz);
                float dt = lastTick == 0
                    ? defaultDt
                    : (float)((now - lastTick) / (double)Stopwatch.Frequency);
                lastTick = now;
                if (dt < 0.0001f) dt = defaultDt;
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

                if (toFlush != null && (GetQueueStatus(QsKey | QsMouseButton) & 0xFFFFu) == 0)
                {
                    for (int i = 0; i < toFlush.Count; i++)
                    {
                        Control c = toFlush[i];
                        if (!c.IsDisposed && !c.Disposing && c.IsHandleCreated && c.Visible)
                        {
                            uint flags = c.HasChildren ? (RdwUpdateNow | RdwAllChildren) : RdwUpdateNow;
                            RedrawWindow(c.Handle, IntPtr.Zero, IntPtr.Zero, flags);
                        }
                    }
                }

                if (nextMarshal != null) UpdateTargetRefreshRate(nextMarshal, false);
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
        public float SettleEpsilon;

        public SpringFloat(float initial, float stiffness = 320f, float damping = 30f, float settleEpsilon = 0.004f)
        {
            Value = initial;
            Target = initial;
            Velocity = 0f;
            Stiffness = stiffness;
            Damping = damping;
            SettleEpsilon = settleEpsilon > 0f ? settleEpsilon : 0.004f;
        }

        public bool IsSettled
        {
            get
            {
                float eps = SettleEpsilon > 0f ? SettleEpsilon : 0.004f;
                return Math.Abs(Target - Value) < eps && Math.Abs(Velocity) < eps * 5f;
            }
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

        public AnimatedSegmentChrome(Control owner, Action invalidateRegion, float stiffness = 340f, float damping = 32f)
        {
            this.owner = owner;
            invalidate = invalidateRegion;
            thumbX = new SpringFloat(0f, stiffness, damping, 0.12f);
            thumbW = new SpringFloat(0f, stiffness, damping, 0.12f);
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
            bool glass = UiDrawing.IsGlassHost(owner);
            PixelOffsetMode prevOffset = graphics.PixelOffsetMode;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (GraphicsPath track = UiDrawing.RoundedRectangle(trackBounds, trackRadius))
            using (SolidBrush trackFill = new SolidBrush(glass
                ? (UiTheme.IsDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(120, 255, 255, 255))
                : UiColors.Field))
            {
                graphics.FillPath(trackFill, track);
                if (glass)
                using (Pen trackBorder = new Pen(UiTheme.IsDark
                    ? Color.FromArgb(44, 255, 255, 255)
                    : Color.FromArgb(32, 15, 23, 42), 1f))
                    graphics.DrawPath(trackBorder, track);
            }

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
            using (SolidBrush fill = new SolidBrush(glass ? UiColors.GlassPillActive : UiColors.SegmentActive))
            using (Pen border = new Pen(glass
                ? (UiTheme.IsDark ? Color.FromArgb(110, 255, 255, 255) : Color.FromArgb(220, 255, 255, 255))
                : (UiTheme.IsDark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(18, 15, 23, 42))))
            {
                graphics.FillPath(fill, pillPath);
                graphics.DrawPath(border, pillPath);
            }
            float sheenInset = Math.Min(radius, pill.Width / 2f);
            if (pill.Width > sheenInset * 2f + 2f)
            {
                using (Pen sheen = new Pen(UiTheme.IsDark
                    ? Color.FromArgb(glass ? 64 : 26, 255, 255, 255)
                    : Color.FromArgb(210, 255, 255, 255), 1f))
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
            // On DWM Acrylic glass surfaces, ClearType can zero alpha or leave
            // dark fringes; AntiAliasGridFit preserves clean premultiplied alpha.
            graphics.TextRenderingHint = IsGlassHost(control)
                ? TextRenderingHint.AntiAliasGridFit
                : TextRenderingHint.ClearTypeGridFit;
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
            GraphicsPath path = new GraphicsPath();
            if (bounds.Width <= 0 || bounds.Height <= 0) return path;
            if (bounds.Width < 2 || bounds.Height < 2 || radius <= 0)
            {
                path.AddRectangle(bounds);
                return path;
            }
            int safeRadius = Math.Min(radius,
                Math.Min(bounds.Width, bounds.Height) / 2);
            if (safeRadius < 1)
            {
                path.AddRectangle(bounds);
                return path;
            }
            int diameter = safeRadius * 2;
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
            GraphicsPath path = new GraphicsPath();
            if (float.IsNaN(bounds.X) || float.IsInfinity(bounds.X) ||
                float.IsNaN(bounds.Y) || float.IsInfinity(bounds.Y) ||
                float.IsNaN(bounds.Width) || float.IsInfinity(bounds.Width) ||
                float.IsNaN(bounds.Height) || float.IsInfinity(bounds.Height) ||
                bounds.Width <= 0f || bounds.Height <= 0f)
                return path;
            float maxRadius = Math.Min(bounds.Width, bounds.Height) * 0.5f;
            float safeRadius = float.IsNaN(radius) || float.IsInfinity(radius)
                ? 0f : Math.Min(radius, maxRadius);
            if (safeRadius < 0.25f || bounds.Width < 1f || bounds.Height < 1f)
            {
                path.AddRectangle(bounds);
                return path;
            }
            float diameter = safeRadius * 2f;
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

        public static bool IsGlassHost(Control control)
        {
            if (control == null) return false;
            DpiAwareForm form = control as DpiAwareForm ?? control.FindForm() as DpiAwareForm;
            return form != null && form.IsGlassBackdropActive;
        }

        private static bool IsInsideSoftCard(Control control)
        {
            if (control == null) return false;
            for (Control parent = control.Parent; parent != null; parent = parent.Parent)
            {
                SurfacePanel surface = parent as SurfacePanel;
                if (surface != null && surface.ShowSoftCard) return true;
            }
            return false;
        }

        internal static Color CompositeGlassCardFill()
        {
            return BlendOver(UiColors.GlassShellTint, UiColors.GlassCardFill);
        }

        private static Color BlendOver(Color dst, Color src)
        {
            float sa = src.A / 255f;
            float da = dst.A / 255f;
            float outA = sa + da * (1f - sa);
            if (outA <= 0.0001f) return Color.FromArgb(0, 0, 0, 0);
            int r = (int)Math.Round((src.R * sa + dst.R * da * (1f - sa)) / outA);
            int g = (int)Math.Round((src.G * sa + dst.G * da * (1f - sa)) / outA);
            int b = (int)Math.Round((src.B * sa + dst.B * da * (1f - sa)) / outA);
            int a = (int)Math.Round(outA * 255f);
            return Color.FromArgb(
                Math.Max(0, Math.Min(255, a)),
                Math.Max(0, Math.Min(255, r)),
                Math.Max(0, Math.Min(255, g)),
                Math.Max(0, Math.Min(255, b)));
        }

        public static void FillControlBackdrop(Control control, Graphics graphics, Rectangle clip, bool forceCardSurface = false)
        {
            if (graphics == null || clip.Width <= 0 || clip.Height <= 0) return;
            if (IsGlassHost(control))
            {
                Color fill = forceCardSurface || IsInsideSoftCard(control)
                    ? CompositeGlassCardFill()
                    : UiColors.GlassShellTint;
                CompositingMode prev = graphics.CompositingMode;
                graphics.CompositingMode = CompositingMode.SourceCopy;
                using (SolidBrush brush = new SolidBrush(fill))
                    graphics.FillRectangle(brush, clip);
                graphics.CompositingMode = prev;
                return;
            }
            using (SolidBrush bg = new SolidBrush(forceCardSurface ? UiColors.Surface : BackdropColor(control)))
                graphics.FillRectangle(bg, clip);
        }

        public static void DrawGlassCard(Graphics graphics, RectangleF bounds, float radius, float highlightBlend = 0f)
        {
            if (bounds.Width < 4f || bounds.Height < 4f) return;
            bool dark = UiTheme.IsDark;
            float blend = UiMotion.Clamp01(highlightBlend);
            Color fillColor = blend <= 0.001f ? UiColors.GlassCardFill
                : UiMotion.LerpColor(UiColors.GlassCardFill, UiColors.GlassCardHoverFill, blend);
            using (GraphicsPath path = RoundedRectangleF(bounds, radius))
            {
                if (!dark)
                {
                    GraphicsState shadowState = graphics.Save();
                    graphics.SetClip(path, CombineMode.Exclude);
                    RectangleF shadow = new RectangleF(bounds.X, bounds.Y + 1.5f, bounds.Width, bounds.Height);
                    using (GraphicsPath shadowPath = RoundedRectangleF(shadow, radius))
                    using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(18, 15, 23, 42)))
                        graphics.FillPath(shadowBrush, shadowPath);
                    graphics.Restore(shadowState);
                }

                using (SolidBrush fill = new SolidBrush(fillColor))
                    graphics.FillPath(fill, path);

                // Subtle 1px top inner glass edge highlight (keeps card interior uniform for child controls)
                float sheenInset = Math.Min(radius, bounds.Width * 0.45f);
                if (bounds.Width > sheenInset * 2f + 4f)
                {
                    using (Pen topSheen = new Pen(Color.FromArgb(dark ? (int)Math.Round(34 + 20 * blend) : 210, 255, 255, 255), 1f))
                        graphics.DrawLine(topSheen, bounds.Left + sheenInset, bounds.Top + 1f, bounds.Right - sheenInset, bounds.Top + 1f);
                }

                // 3-stop diagonal Liquid Glass specular refraction rim
                using (LinearGradientBrush rimBrush = new LinearGradientBrush(
                    new RectangleF(bounds.X - 1f, bounds.Y - 1f, bounds.Width + 2f, bounds.Height + 2f),
                    UiColors.GlassCardRimTop,
                    UiColors.GlassCardRimBottom,
                    48f))
                {
                    Color rimTop = blend > 0.01f
                        ? UiMotion.LerpColor(UiColors.GlassCardRimTop, WithAlpha(UiColors.Accent, dark ? 190 : 140), blend * 0.65f)
                        : UiColors.GlassCardRimTop;
                    Color rimBottom = blend > 0.01f
                        ? UiMotion.LerpColor(UiColors.GlassCardRimBottom, WithAlpha(UiColors.Accent, dark ? 130 : 95), blend * 0.55f)
                        : UiColors.GlassCardRimBottom;
                    ColorBlend colorBlend = new ColorBlend
                    {
                        Colors = new[] { rimTop, UiColors.GlassCardRimMid, rimBottom },
                        Positions = new[] { 0f, 0.52f, 1f }
                    };
                    rimBrush.InterpolationColors = colorBlend;
                    using (Pen rimPen = new Pen(rimBrush, 1.05f))
                        graphics.DrawPath(rimPen, path);
                }
            }
        }

        public static void DrawGlassCapsule(Graphics graphics, RectangleF bounds, bool active, bool hovered, bool pressed)
        {
            if (bounds.Width < 4f || bounds.Height < 4f) return;
            bool dark = UiTheme.IsDark;
            float radius = Math.Min(bounds.Width, bounds.Height) * 0.5f;
            Color fill = active ? UiColors.GlassPillActive
                : pressed ? UiColors.GlassPillActive
                : hovered ? UiColors.GlassPillHover
                : UiColors.GlassPillFill;
            using (GraphicsPath path = RoundedRectangleF(bounds, radius))
            {
                using (SolidBrush brush = new SolidBrush(fill))
                    graphics.FillPath(brush, path);
                using (LinearGradientBrush rim = new LinearGradientBrush(
                    new RectangleF(bounds.X - 1f, bounds.Y - 1f, bounds.Width + 2f, bounds.Height + 2f),
                    active
                        ? (dark ? Color.FromArgb(88, 255, 255, 255) : Color.FromArgb(245, 255, 255, 255))
                        : (dark ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(190, 255, 255, 255)),
                    active
                        ? (dark ? Color.FromArgb(36, 255, 255, 255) : Color.FromArgb(46, 15, 23, 42))
                        : (dark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(32, 15, 23, 42)),
                    52f))
                using (Pen pen = new Pen(rim, active ? 1.15f : 1.0f))
                    graphics.DrawPath(pen, path);
            }
        }

        public static void DrawGlowingProgressBar(
            Graphics graphics,
            RectangleF bounds,
            float fraction,
            Color startColor,
            Color endColor,
            Color glowColor)
        {
            if (bounds.Width < 6f || bounds.Height < 3f) return;
            float clamped = UiMotion.Clamp01(fraction);
            float radius = bounds.Height * 0.5f;
            using (GraphicsPath trackPath = RoundedRectangleF(bounds, radius))
            using (SolidBrush trackBrush = new SolidBrush(UiTheme.IsDark
                ? Color.FromArgb(40, 255, 255, 255)
                : Color.FromArgb(30, 15, 23, 42)))
                graphics.FillPath(trackBrush, trackPath);

            if (clamped <= 0.001f) return;
            float fillW = Math.Max(bounds.Height, bounds.Width * clamped);
            RectangleF fillRect = new RectangleF(bounds.X, bounds.Y, Math.Min(bounds.Width, fillW), bounds.Height);

            if (glowColor.A > 0)
            {
                RectangleF outerGlow = RectangleF.Inflate(fillRect, 2.5f, 3.2f);
                using (GraphicsPath gp = RoundedRectangleF(outerGlow, outerGlow.Height * 0.5f))
                using (SolidBrush gb = new SolidBrush(WithAlpha(glowColor, glowColor.A / 2)))
                    graphics.FillPath(gb, gp);
                RectangleF innerGlow = RectangleF.Inflate(fillRect, 1.2f, 1.6f);
                using (GraphicsPath gp2 = RoundedRectangleF(innerGlow, innerGlow.Height * 0.5f))
                using (SolidBrush gb2 = new SolidBrush(glowColor))
                    graphics.FillPath(gb2, gp2);
            }

            using (GraphicsPath fillPath = RoundedRectangleF(fillRect, radius))
            using (LinearGradientBrush grad = new LinearGradientBrush(
                new RectangleF(fillRect.X - 1f, fillRect.Y, fillRect.Width + 2f, fillRect.Height),
                startColor, endColor, 0f))
            {
                graphics.FillPath(grad, fillPath);
                if (fillRect.Height >= 6f && fillRect.Width > radius * 2f)
                {
                    using (Pen highlight = new Pen(Color.FromArgb(90, 255, 255, 255), 1f))
                        graphics.DrawLine(highlight, fillRect.Left + radius, fillRect.Top + 1f,
                            fillRect.Right - radius, fillRect.Top + 1f);
                }
            }
        }

        public static void DrawAppleCard(Graphics graphics, Rectangle bounds, int radius, bool hovered = false)
        {
            DrawAppleCard(graphics, bounds, radius, hovered ? 1f : 0f);
        }

        public static void DrawAppleCard(Graphics graphics, Rectangle bounds, int radius, float highlightBlend)
        {
            if (bounds.Width < 4 || bounds.Height < 4) return;
            DrawGlassCard(graphics, new RectangleF(bounds.X, bounds.Y, bounds.Width, bounds.Height), radius, highlightBlend);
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

        internal static Font CachedCrispFont(string family, float logicalPointSize, float scale, FontStyle style)
        {
            return GetCachedCrispFont(family, logicalPointSize, scale, style);
        }

        private static Font GetCachedCrispFont(string family, float logicalPointSize, float scale, FontStyle style)
        {
            FontStyle resolvedStyle = style;
            float adjustedPointSize;
            string resolvedFamily = UiFonts.Resolve(family, logicalPointSize, ref resolvedStyle, out adjustedPointSize);
            float rawPixels = Math.Max(1f, adjustedPointSize * 96f / 72f * Math.Max(1f, scale));
            int quarterPx = Math.Max(4, (int)Math.Round(rawPixels * 4f));
            float quantized = quarterPx / 4f;
            string key = resolvedFamily + "|" + quarterPx + "|" + (int)resolvedStyle;
            lock (CrispFontCache)
            {
                Font cached;
                if (CrispFontCache.TryGetValue(key, out cached)) return cached;
                Font created = new Font(resolvedFamily, quantized, resolvedStyle, GraphicsUnit.Pixel);
                if (CrispFontCache.Count < 512) CrispFontCache[key] = created;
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
            if (IsGlassHost(control))
            {
                // On DWM Acrylic / ExtendFrame surfaces, GDI TextRenderer zeroes the alpha byte.
                // Use GDI+ AntiAliasGridFit with explicit alpha so text stays 100% crisp and opaque.
                GraphicsState saved = graphics.Save();
                graphics.ResetTransform();
                graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using (StringFormat fmt = new StringFormat(StringFormat.GenericTypographic))
                {
                    fmt.FormatFlags = (fmt.FormatFlags & ~StringFormatFlags.LineLimit) |
                        StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces;
                    if ((flags & TextFormatFlags.HorizontalCenter) != 0) fmt.Alignment = StringAlignment.Center;
                    else if ((flags & TextFormatFlags.Right) != 0) fmt.Alignment = StringAlignment.Far;
                    else fmt.Alignment = StringAlignment.Near;
                    if ((flags & TextFormatFlags.VerticalCenter) != 0) fmt.LineAlignment = StringAlignment.Center;
                    else if ((flags & TextFormatFlags.Bottom) != 0) fmt.LineAlignment = StringAlignment.Far;
                    else fmt.LineAlignment = StringAlignment.Near;
                    fmt.Trimming = (flags & TextFormatFlags.EndEllipsis) != 0
                        ? StringTrimming.EllipsisCharacter : StringTrimming.None;
                    Color opaqueColor = color.A == 0 ? Color.Transparent : color;
                    using (SolidBrush brush = new SolidBrush(opaqueColor))
                        graphics.DrawString(text, font, brush,
                            new RectangleF(physical.X, physical.Y, physical.Width, physical.Height), fmt);
                }
                graphics.Restore(saved);
                return;
            }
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
        Ghost,
        GlassPill,
        CircleIcon
    }

    internal sealed class GlassLabel : Label
    {
        public bool CardSurface { get; set; }
        public bool Multiline { get; set; }

        public GlassLabel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);
            AutoSize = false;
            UseMnemonic = false;
            AutoEllipsis = true;
            TextAlign = ContentAlignment.MiddleLeft;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle, CardSurface);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int lw = UiDrawing.LogicalWidth(this);
            int lh = UiDrawing.LogicalHeight(this);
            if (lw < 1 || lh < 1 || string.IsNullOrEmpty(Text)) return;
            DpiAwareForm form = FindForm() as DpiAwareForm;
            float scale = form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
            float logicalPt = Font.SizeInPoints / scale;
            if (logicalPt < 6f) logicalPt = Font.SizeInPoints;

            if (Multiline)
            {
                e.Graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                Font font = UiDrawing.CachedCrispFont(Font.FontFamily.Name, logicalPt, scale, Font.Style);
                using (StringFormat fmt = new StringFormat())
                using (SolidBrush brush = new SolidBrush(ForeColor))
                {
                    fmt.Trimming = StringTrimming.EllipsisWord;
                    if (TextAlign == ContentAlignment.MiddleCenter || TextAlign == ContentAlignment.TopCenter || TextAlign == ContentAlignment.BottomCenter)
                        fmt.Alignment = StringAlignment.Center;
                    else if (TextAlign == ContentAlignment.MiddleRight || TextAlign == ContentAlignment.TopRight || TextAlign == ContentAlignment.BottomRight)
                        fmt.Alignment = StringAlignment.Far;
                    else
                        fmt.Alignment = StringAlignment.Near;
                    if (TextAlign == ContentAlignment.TopLeft || TextAlign == ContentAlignment.TopCenter || TextAlign == ContentAlignment.TopRight)
                        fmt.LineAlignment = StringAlignment.Near;
                    else if (TextAlign == ContentAlignment.BottomLeft || TextAlign == ContentAlignment.BottomCenter || TextAlign == ContentAlignment.BottomRight)
                        fmt.LineAlignment = StringAlignment.Far;
                    else
                        fmt.LineAlignment = StringAlignment.Center;
                    e.Graphics.DrawString(Text, font, brush, new RectangleF(0, 0, Width, Height), fmt);
                }
                return;
            }

            TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            if (AutoEllipsis) flags |= TextFormatFlags.EndEllipsis;
            if (TextAlign == ContentAlignment.MiddleCenter || TextAlign == ContentAlignment.TopCenter || TextAlign == ContentAlignment.BottomCenter)
                flags |= TextFormatFlags.HorizontalCenter;
            else if (TextAlign == ContentAlignment.MiddleRight || TextAlign == ContentAlignment.TopRight || TextAlign == ContentAlignment.BottomRight)
                flags |= TextFormatFlags.Right;
            else
                flags |= TextFormatFlags.Left;
            if (TextAlign == ContentAlignment.TopLeft || TextAlign == ContentAlignment.TopCenter || TextAlign == ContentAlignment.TopRight)
                flags |= TextFormatFlags.Top;
            else if (TextAlign == ContentAlignment.BottomLeft || TextAlign == ContentAlignment.BottomCenter || TextAlign == ContentAlignment.BottomRight)
                flags |= TextFormatFlags.Bottom;
            else
                flags |= TextFormatFlags.VerticalCenter;

            UiDrawing.DrawCrispText(this, e.Graphics, Text, Font.FontFamily.Name, logicalPt, Font.Style,
                ForeColor, new Rectangle(0, 0, lw, lh), flags);
        }
    }

    internal sealed class GlassLinkLabel : LinkLabel
    {
        private bool hovered;

        public GlassLinkLabel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);
            AutoSize = false;
            UseMnemonic = false;
            AutoEllipsis = true;
            TextAlign = ContentAlignment.MiddleLeft;
            Cursor = Cursors.Hand;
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
            base.OnMouseLeave(e);
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int lw = UiDrawing.LogicalWidth(this);
            int lh = UiDrawing.LogicalHeight(this);
            if (lw < 1 || lh < 1 || string.IsNullOrEmpty(Text)) return;
            TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            if (AutoEllipsis) flags |= TextFormatFlags.EndEllipsis;
            if (TextAlign == ContentAlignment.MiddleCenter || TextAlign == ContentAlignment.TopCenter || TextAlign == ContentAlignment.BottomCenter)
                flags |= TextFormatFlags.HorizontalCenter;
            else if (TextAlign == ContentAlignment.MiddleRight || TextAlign == ContentAlignment.TopRight || TextAlign == ContentAlignment.BottomRight)
                flags |= TextFormatFlags.Right;
            else
                flags |= TextFormatFlags.Left;
            if (TextAlign == ContentAlignment.TopLeft || TextAlign == ContentAlignment.TopCenter || TextAlign == ContentAlignment.TopRight)
                flags |= TextFormatFlags.Top;
            else if (TextAlign == ContentAlignment.BottomLeft || TextAlign == ContentAlignment.BottomCenter || TextAlign == ContentAlignment.BottomRight)
                flags |= TextFormatFlags.Bottom;
            else
                flags |= TextFormatFlags.VerticalCenter;

            DpiAwareForm form = FindForm() as DpiAwareForm;
            float scale = form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
            float logicalPt = Font.SizeInPoints / scale;
            if (logicalPt < 6f) logicalPt = Font.SizeInPoints;
            bool isLink = Enabled && LinkArea.Length > 0;
            Cursor = isLink ? Cursors.Hand : Cursors.Default;
            FontStyle style = isLink && hovered ? (Font.Style | FontStyle.Underline) : Font.Style;
            Color ink = !isLink ? ForeColor
                : hovered ? UiColors.Accent : (LinkColor.IsEmpty ? UiColors.Accent : LinkColor);
            UiDrawing.DrawCrispText(this, e.Graphics, Text, Font.FontFamily.Name, logicalPt, style,
                ink, new Rectangle(0, 0, lw, lh), flags);
        }
    }

    internal sealed class GlassDivider : Control
    {
        public bool CardSurface { get; set; }

        public GlassDivider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);
            TabStop = false;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle, CardSurface);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color lineColor = UiDrawing.IsGlassHost(this) ? UiColors.GlassDivider : UiColors.Border;
            using (SolidBrush brush = new SolidBrush(lineColor))
                e.Graphics.FillRectangle(brush, ClientRectangle);
        }
    }

    internal sealed class GlassFlowLayoutPanel : FlowLayoutPanel
    {
        public GlassFlowLayoutPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);
            DoubleBuffered = true;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (UiDrawing.IsGlassHost(this))
            {
                UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
                return;
            }
            base.OnPaintBackground(e);
        }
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
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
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
            int lw = UiDrawing.LogicalWidth(this);
            int lh = UiDrawing.LogicalHeight(this);
            bool glassCapsule = UiDrawing.IsGlassHost(this) && NavBadgeColor.IsEmpty;
            if (glassCapsule)
            {
                bool isPrimary = Tag is bool && (bool)Tag;
                bool isActive = (isPrimary || ShowActiveIndicator || BackColor == UiColors.Selection) && Enabled;
                bool flatInline = !ShowBorder && !isPrimary && TextAlign == ContentAlignment.MiddleLeft;
                RectangleF pill = new RectangleF(0.5f, 0.5f, Math.Max(4f, lw - 1.5f), Math.Max(4f, lh - 1.5f));
                if (!flatInline || isActive || hovered || pressed)
                {
                    if (flatInline)
                    {
                        Color fillFlat = isActive ? UiColors.GlassPillActive : UiColors.GlassPillHover;
                        using (GraphicsPath fpFlat = UiDrawing.RoundedRectangleF(pill, 6f))
                        using (SolidBrush brFlat = new SolidBrush(fillFlat))
                            e.Graphics.FillPath(brFlat, fpFlat);
                    }
                    else
                    {
                        UiDrawing.DrawGlassCapsule(e.Graphics, pill, isActive, hovered && Enabled, pressed && Enabled);
                    }
                }
                if (Focused && ShowFocusCues)
                using (GraphicsPath fp = UiDrawing.RoundedRectangleF(pill, flatInline ? 6f : Math.Min(pill.Width, pill.Height) * 0.5f))
                using (Pen focus = new Pen(UiColors.Accent, 1.2f))
                    e.Graphics.DrawPath(focus, fp);
                e.Graphics.Restore(state);
                DpiAwareForm form = FindForm() as DpiAwareForm;
                float scale = form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
                float pt = Math.Max(7.5f, Font.SizeInPoints / scale);
                int padLeft = Math.Max(4, (int)Math.Round(Padding.Left / scale));
                int padRight = Math.Max(4, (int)Math.Round(Padding.Right / scale));
                TextFormatFlags gFlags = TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
                gFlags |= TextAlign == ContentAlignment.MiddleLeft
                    ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter;
                Color textCol = !Enabled ? UiColors.Muted
                    : flatInline ? ForeColor
                    : isActive ? UiColors.Text
                    : hovered ? UiColors.Text : UiColors.Secondary;
                UiDrawing.DrawCrispText(this, e.Graphics, Text, Font.FontFamily.Name, pt,
                    isPrimary ? FontStyle.Bold : Font.Style,
                    textCol, new Rectangle(padLeft, 0, Math.Max(1, lw - padLeft - padRight), lh), gFlags);
                return;
            }
            Rectangle bounds = new Rectangle(1, 1,
                lw - 2, lh - 2);
            bool glassNav = UiDrawing.IsGlassHost(this) && !NavBadgeColor.IsEmpty;
            Color fill = glassNav
                ? (ShowActiveIndicator ? UiColors.GlassPillActive : hovered ? UiColors.GlassPillHover : Color.Transparent)
                : (!Enabled ? UiColors.Border : pressed
                    ? FlatAppearance.MouseDownBackColor : hovered
                        ? FlatAppearance.MouseOverBackColor : BackColor);
            using (GraphicsPath path = UiDrawing.RoundedRectangle(bounds, glassNav ? 10 : 9))
            using (SolidBrush background = new SolidBrush(fill))
            {
                if (fill.A > 0) e.Graphics.FillPath(background, path);
                if (glassNav && ShowActiveIndicator)
                {
                    using (Pen rim = new Pen(UiTheme.IsDark ? Color.FromArgb(95, 255, 255, 255) : Color.FromArgb(180, 255, 255, 255), 1f))
                        e.Graphics.DrawPath(rim, path);
                }
                else if (ShowBorder && Enabled && !(Tag is bool && (bool)Tag))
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
            if (UiDrawing.IsGlassHost(this))
            {
                DpiAwareForm form = FindForm() as DpiAwareForm;
                float scale = form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
                float pt = Math.Max(7.5f, Font.SizeInPoints / scale);
                int padLeft = Math.Max(2, (int)Math.Round(Padding.Left / scale));
                int padRight = Math.Max(2, (int)Math.Round(Padding.Right / scale));
                TextFormatFlags gFlags = TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
                gFlags |= TextAlign == ContentAlignment.MiddleLeft
                    ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter;
                Color navInk = !Enabled ? UiColors.Muted
                    : (glassNav && ShowActiveIndicator)
                        ? (UiTheme.IsDark ? UiColors.Text : UiColors.Accent)
                        : ForeColor;
                FontStyle navStyle = (glassNav && ShowActiveIndicator) ? FontStyle.Bold : Font.Style;
                UiDrawing.DrawCrispText(this, e.Graphics, Text, Font.FontFamily.Name, pt, navStyle,
                    navInk,
                    new Rectangle(padLeft, 0, Math.Max(1, lw - padLeft - padRight), lh), gFlags);
                return;
            }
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
            if (UiDrawing.IsGlassHost(this))
            {
                UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
            }
            else
            {
                base.OnPaintBackground(e);
            }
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
        private bool hovered;
        private bool pressed;

        public SwitchCheckBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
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

        protected override void OnMouseEnter(EventArgs eventargs)
        {
            if (!hovered) { hovered = true; Invalidate(); }
            base.OnMouseEnter(eventargs);
        }

        protected override void OnMouseLeave(EventArgs eventargs)
        {
            if (hovered || pressed) { hovered = false; pressed = false; Invalidate(); }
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

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            bool glass = UiDrawing.IsGlassHost(this);
            if (!glass)
            {
                using (SolidBrush background = new SolidBrush(BackColor))
                    e.Graphics.FillRectangle(background, ClientRectangle);
            }
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int width = UiDrawing.LogicalWidth(this);
            int height = UiDrawing.LogicalHeight(this);
            float progress = UiMotion.ShouldAnimate(this) ? UiMotion.Clamp01(knob.Value) : (Checked ? 1f : 0f);
            Rectangle track = new Rectangle(width - 42, (height - 22) / 2, 40, 22);
            Color offColor = glass && UiTheme.IsDark
                ? (hovered && Enabled ? Color.FromArgb(62, 255, 255, 255) : Color.FromArgb(44, 255, 255, 255))
                : (hovered && Enabled && !UiTheme.IsDark ? Color.FromArgb(190, 196, 208) : UiColors.SwitchOff);
            Color trackColor = !Enabled ? UiColors.Border
                : UiMotion.LerpColor(offColor, UiColors.Success, progress);
            using (GraphicsPath path = UiDrawing.RoundedRectangle(track, 11))
            using (SolidBrush fill = new SolidBrush(trackColor))
            using (SolidBrush knobBrush = new SolidBrush(Color.White))
            {
                e.Graphics.FillPath(fill, path);
                if (glass && Enabled)
                {
                    Color rimColor = progress > 0.5f
                        ? Color.FromArgb(UiTheme.IsDark ? 72 : 48, 255, 255, 255)
                        : (UiTheme.IsDark ? Color.FromArgb(56, 255, 255, 255) : Color.FromArgb(32, 15, 23, 42));
                    using (Pen trackRim = new Pen(rimColor, 1f))
                        e.Graphics.DrawPath(trackRim, path);
                }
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
                if (Focused && ShowFocusCues)
                {
                    using (Pen focus = new Pen(UiColors.Accent, 1.25f))
                    {
                        Rectangle outline = Rectangle.Inflate(track, 2, 2);
                        using (GraphicsPath focusRing = UiDrawing.RoundedRectangle(outline, 13))
                            e.Graphics.DrawPath(focus, focusRing);
                    }
                }
            }
            e.Graphics.Restore(state);
            UiDrawing.DrawCrispText(this, e.Graphics, Text, "Microsoft YaHei UI", 8.5f, FontStyle.Regular,
                Enabled ? UiColors.Text : UiColors.Muted,
                new Rectangle(0, 0, Math.Max(1, width - 54), height),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    internal sealed class UsageMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return GlassMenuRenderer.SurfaceColor; } }
        public override Color ImageMarginGradientBegin { get { return GlassMenuRenderer.SurfaceColor; } }
        public override Color ImageMarginGradientMiddle { get { return GlassMenuRenderer.SurfaceColor; } }
        public override Color ImageMarginGradientEnd { get { return GlassMenuRenderer.SurfaceColor; } }
        public override Color MenuItemSelected { get { return UiColors.Selection; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuBorder { get { return GlassMenuRenderer.BorderColor; } }
        public override Color SeparatorDark { get { return UiColors.GlassDivider; } }
        public override Color SeparatorLight { get { return Color.Transparent; } }
        public override Color CheckBackground { get { return Color.Transparent; } }
        public override Color CheckSelectedBackground { get { return Color.Transparent; } }
        public override Color CheckPressedBackground { get { return Color.Transparent; } }
    }

    internal sealed class GlassMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly bool selectListStyle;
        private readonly HashSet<Control> hookedScrollControls = new HashSet<Control>();

        public GlassMenuRenderer(bool selectListStyle = false)
            : base(new UsageMenuColors())
        {
            this.selectListStyle = selectListStyle;
            RoundedEdges = false;
        }

        public static Color SurfaceColor
        {
            get { return UiTheme.IsDark ? Color.FromArgb(20, 23, 33) : Color.FromArgb(248, 250, 254); }
        }

        public static Color BorderColor
        {
            get { return UiTheme.IsDark ? Color.FromArgb(62, 255, 255, 255) : Color.FromArgb(36, 15, 23, 42); }
        }

        protected override void Initialize(ToolStrip toolStrip)
        {
            base.Initialize(toolStrip);
            if (toolStrip == null) return;
            toolStrip.ControlAdded -= HandleToolStripControlAdded;
            toolStrip.ControlAdded += HandleToolStripControlAdded;
            foreach (Control child in toolStrip.Controls)
                HookScrollControl(toolStrip, child);
        }

        private void HandleToolStripControlAdded(object sender, ControlEventArgs e)
        {
            ToolStrip strip = sender as ToolStrip;
            if (strip != null && e != null && e.Control != null)
                HookScrollControl(strip, e.Control);
        }

        private void HookScrollControl(ToolStrip strip, Control control)
        {
            if (control == null || !(control is Label) || !hookedScrollControls.Add(control))
                return;
            control.Paint += delegate(object sender, PaintEventArgs args)
            {
                PaintScrollButton(strip, (Control)sender, args.Graphics);
            };
            control.Disposed += delegate { hookedScrollControls.Remove(control); };
        }

        private static void PaintScrollButton(ToolStrip strip, Control control, Graphics graphics)
        {
            if (control == null || control.IsDisposed || graphics == null) return;
            Rectangle bounds = control.ClientRectangle;
            if (bounds.Width < 4 || bounds.Height < 4) return;

            using (SolidBrush bg = new SolidBrush(SurfaceColor))
                graphics.FillRectangle(bg, bounds);

            bool isUp = strip != null && strip.ClientSize.Height > 0
                ? (control.Top + control.Height * 0.5f) < (strip.ClientSize.Height * 0.5f)
                : control.Top < 24;
            bool dark = UiTheme.IsDark;
            Color arrowColor = control.Enabled
                ? (dark ? Color.FromArgb(228, 234, 246) : Color.FromArgb(46, 56, 74))
                : (dark ? Color.FromArgb(72, 255, 255, 255) : Color.FromArgb(78, 15, 23, 42));

            float scale = ResolveScale(strip);
            float halfH = Math.Max(2.0f, Math.Min(bounds.Height * 0.24f, 3.0f * scale));
            float halfW = Math.Max(3.8f, Math.Min(bounds.Width * 0.16f, halfH * 1.85f));
            float cx = bounds.Left + bounds.Width * 0.5f;
            float cy = bounds.Top + bounds.Height * 0.5f;
            float yTip = isUp ? cy - halfH : cy + halfH;
            float yBase = isUp ? cy + halfH : cy - halfH;

            SmoothingMode prev = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float stroke = Math.Max(1.4f, Math.Min(bounds.Height * 0.15f, 1.85f * scale));
            using (Pen pen = new Pen(arrowColor, stroke))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                graphics.DrawLines(pen, new[]
                {
                    new PointF(cx - halfW, yBase),
                    new PointF(cx, yTip),
                    new PointF(cx + halfW, yBase)
                });
            }
            graphics.SmoothingMode = prev;
        }

        private static float ResolveScale(ToolStrip strip)
        {
            if (strip != null && !strip.IsDisposed && strip.IsHandleCreated)
                return Math.Max(1f, DpiNative.GetWindowDpi(strip.Handle) / 96f);
            return Math.Max(1f, DpiNative.GetSystemDpi() / 96f);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush bg = new SolidBrush(SurfaceColor))
                e.Graphics.FillRectangle(bg, e.AffectedBounds);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            // Keep a unified glass surface with no legacy left gutter bar.
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            Rectangle bounds = e.AffectedBounds;
            if (bounds.Width < 3 || bounds.Height < 3) return;
            SmoothingMode prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float scale = ResolveScale(e.ToolStrip);
            RectangleF rect = new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f,
                bounds.Width - 1.5f, bounds.Height - 1.5f);
            using (GraphicsPath path = UiDrawing.RoundedRectangleF(rect, 8f * scale))
            using (Pen border = new Pen(BorderColor, 1f))
                e.Graphics.DrawPath(border, path);
            e.Graphics.SmoothingMode = prev;
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item == null) return;
            ToolStripMenuItem menuItem = e.Item as ToolStripMenuItem;
            bool isChecked = menuItem != null && menuItem.Checked;
            bool isHot = e.Item.Enabled && e.Item.Selected;
            bool isPressed = e.Item.Enabled && e.Item.Pressed;
            bool showSelectedRow = selectListStyle && isChecked;
            if (!isHot && !isPressed && !showSelectedRow) return;

            float scale = ResolveScale(e.ToolStrip);
            float outerInset = Math.Max(4f, 4.5f * scale);
            float insetY = Math.Max(1.5f, 1.5f * scale);
            float left = outerInset;
            float right = e.Item.Width - outerInset;
            if (e.ToolStrip != null && e.ToolStrip.ClientRectangle.Width > 8)
            {
                Rectangle client = e.ToolStrip.ClientRectangle;
                float menuLeft = client.Left + outerInset - e.Item.Bounds.Left;
                float menuRight = client.Right - outerInset - e.Item.Bounds.Left;
                left = Math.Max(1.5f, menuLeft);
                right = Math.Min(e.Item.Width - 1.5f, menuRight);
            }
            if (right - left < 8f)
            {
                left = 1.5f;
                right = Math.Max(left + 4f, e.Item.Width - 1.5f);
            }
            RectangleF pill = new RectangleF(
                left,
                insetY,
                Math.Max(4f, right - left),
                Math.Max(4f, e.Item.Height - insetY * 2f));

            bool dark = UiTheme.IsDark;
            Color fill;
            Color rim;
            if (isPressed)
            {
                fill = UiDrawing.WithAlpha(UiColors.Accent, dark ? 56 : 36);
                rim = UiDrawing.WithAlpha(UiColors.Accent, dark ? 110 : 76);
            }
            else if (isHot && showSelectedRow)
            {
                fill = UiDrawing.WithAlpha(UiColors.Accent, dark ? 52 : 34);
                rim = UiDrawing.WithAlpha(UiColors.Accent, dark ? 105 : 70);
            }
            else if (isHot)
            {
                fill = dark ? Color.FromArgb(36, 255, 255, 255) : Color.FromArgb(232, 242, 255);
                rim = dark ? Color.FromArgb(58, 255, 255, 255) : Color.FromArgb(52, 0, 122, 255);
            }
            else
            {
                fill = UiDrawing.WithAlpha(UiColors.Accent, dark ? 30 : 18);
                rim = UiDrawing.WithAlpha(UiColors.Accent, dark ? 68 : 42);
            }

            SmoothingMode prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = UiDrawing.RoundedRectangleF(pill, 7f * scale))
            using (SolidBrush fillBrush = new SolidBrush(fill))
            using (Pen rimPen = new Pen(rim, 1f))
            {
                e.Graphics.FillPath(fillBrush, path);
                e.Graphics.DrawPath(rimPen, path);
            }
            e.Graphics.SmoothingMode = prev;
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            if (e.Item == null) return;
            float scale = ResolveScale(e.ToolStrip);
            Rectangle rect = e.ImageRectangle;
            float cx = rect.Width > 0 ? rect.X + rect.Width * 0.5f + 1.5f * scale : 13f * scale;
            float cy = rect.Height > 0 ? rect.Y + rect.Height * 0.5f : e.Item.Height * 0.5f;
            bool dark = UiTheme.IsDark;
            Color checkColor = e.Item.Enabled ? UiColors.Accent : UiColors.Muted;

            SmoothingMode prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (!selectListStyle)
            {
                float diameter = 15f * scale;
                RectangleF badge = new RectangleF(cx - diameter * 0.5f, cy - diameter * 0.5f, diameter, diameter);
                using (SolidBrush badgeFill = new SolidBrush(UiDrawing.WithAlpha(checkColor, dark ? 44 : 26)))
                using (Pen badgeRim = new Pen(UiDrawing.WithAlpha(checkColor, dark ? 96 : 62), 1f))
                {
                    e.Graphics.FillEllipse(badgeFill, badge);
                    e.Graphics.DrawEllipse(badgeRim, badge);
                }
            }
            float s = (selectListStyle ? 1.0f : 0.86f) * scale;
            PointF p1 = new PointF(cx - 4.2f * s, cy + 0.1f * s);
            PointF p2 = new PointF(cx - 1.1f * s, cy + 3.2f * s);
            PointF p3 = new PointF(cx + 4.4f * s, cy - 3.1f * s);
            using (Pen checkPen = new Pen(checkColor, Math.Max(1.4f, 1.85f * s)))
            {
                checkPen.StartCap = LineCap.Round;
                checkPen.EndCap = LineCap.Round;
                checkPen.LineJoin = LineJoin.Round;
                e.Graphics.DrawLines(checkPen, new[] { p1, p2, p3 });
            }
            e.Graphics.SmoothingMode = prev;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (e.Item == null)
            {
                base.OnRenderItemText(e);
                return;
            }
            ToolStripMenuItem menuItem = e.Item as ToolStripMenuItem;
            bool isChecked = menuItem != null && menuItem.Checked;
            if (!e.Item.Enabled)
            {
                e.TextColor = UiColors.Muted;
            }
            else if (selectListStyle && isChecked)
            {
                e.TextColor = UiTheme.IsDark ? Color.FromArgb(248, 250, 255) : UiColors.Accent;
            }
            else
            {
                e.TextColor = UiColors.Text;
            }
            e.TextFormat |= TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            float scale = ResolveScale(e.ToolStrip);
            float outerInset = Math.Max(8f, 10f * scale);
            float left = outerInset;
            float right = e.Item.Width - outerInset;
            if (e.ToolStrip != null && e.ToolStrip.ClientRectangle.Width > 8)
            {
                Rectangle client = e.ToolStrip.ClientRectangle;
                left = Math.Max(1f, client.Left + outerInset - e.Item.Bounds.Left);
                right = Math.Min(e.Item.Width - 1f, client.Right - outerInset - e.Item.Bounds.Left);
            }
            int y = e.Item.ContentRectangle.Top + e.Item.ContentRectangle.Height / 2;
            Color divider = UiTheme.IsDark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(32, 15, 23, 42);
            using (Pen pen = new Pen(divider, 1f))
                e.Graphics.DrawLine(pen, left, y, Math.Max(left, right), y);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item != null && e.Item.Enabled
                ? (UiTheme.IsDark ? Color.FromArgb(228, 234, 246) : UiColors.Secondary)
                : UiColors.Muted;
            base.OnRenderArrow(e);
        }
    }

    internal sealed class BrandMarkControl : Control
    {
        public BrandMarkControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor |
                ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            Size = new Size(40, 40);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Bitmap logo = IconFactory.LogoBitmap;
            if (logo != null && logo.Width > 0 && logo.Height > 0)
            {
                int side = Math.Min(ClientSize.Width, ClientSize.Height);
                if (side <= 0) return;
                Rectangle dest = new Rectangle(
                    (ClientSize.Width - side) / 2,
                    (ClientSize.Height - side) / 2,
                    side,
                    side);
                GraphicsState state = e.Graphics.Save();
                try
                {
                    e.Graphics.SmoothingMode = SmoothingMode.HighQuality;
                    e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    e.Graphics.CompositingQuality = CompositingQuality.HighQuality;
                    using (System.Drawing.Imaging.ImageAttributes attributes = new System.Drawing.Imaging.ImageAttributes())
                    {
                        attributes.SetWrapMode(WrapMode.TileFlipXY);
                        e.Graphics.DrawImage(
                            logo,
                            dest,
                            0,
                            0,
                            logo.Width,
                            logo.Height,
                            GraphicsUnit.Pixel,
                            attributes);
                    }
                }
                finally
                {
                    e.Graphics.Restore(state);
                }
                return;
            }

            GraphicsState fallbackState = e.Graphics.Save();
            try
            {
                UiDrawing.BeginLogicalPaint(this, e.Graphics);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int logicalWidth = UiDrawing.LogicalWidth(this);
                int logicalHeight = UiDrawing.LogicalHeight(this);
                int side = Math.Min(logicalWidth, logicalHeight);
                if (side <= 4) return;
                int x = (logicalWidth - side) / 2 + 1;
                int y = (logicalHeight - side) / 2 + 1;
                Rectangle bounds = new Rectangle(x, y, side - 2, side - 2);
                int radius = Math.Max(4, (int)Math.Round(bounds.Width * 0.24f));
                using (GraphicsPath path = UiDrawing.RoundedRectangle(bounds, radius))
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(18, 26, 40)))
                using (Pen border = new Pen(Color.FromArgb(62, 76, 98), 1f))
                {
                    e.Graphics.FillPath(fill, path);
                    e.Graphics.DrawPath(border, path);
                }
            }
            finally
            {
                e.Graphics.Restore(fallbackState);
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
            Font = UiFonts.Create("Microsoft YaHei UI", 8.8f, FontStyle.Bold);
            Size = new Size(92, 26);
            Text = "--";
            AccessibleRole = AccessibleRole.StaticText;
        }

        public int MeasureRequiredWidth()
        {
            Size measured = UiDrawing.MeasureCrispText(Text, Font.FontFamily.Name, 8.8f, FontStyle.Bold);
            return Math.Max(52, measured.Width + 28);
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

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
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
            float logicalPt = 8.8f;
            Size measured = UiDrawing.MeasureCrispText(Text, Font.FontFamily.Name, logicalPt, FontStyle.Bold);
            if (measured.Width + 24 > logicalWidth - 2)
            {
                logicalPt = 8.0f;
                measured = UiDrawing.MeasureCrispText(Text, Font.FontFamily.Name, logicalPt, FontStyle.Bold);
            }
            if (measured.Width + 22 > logicalWidth - 2)
            {
                logicalPt = 7.4f;
                measured = UiDrawing.MeasureCrispText(Text, Font.FontFamily.Name, logicalPt, FontStyle.Bold);
            }
            int pillWidth = Math.Min(logicalWidth - 2, Math.Max(50, measured.Width + 24));
            int pillHeight = Math.Min(logicalHeight - 2, 24);
            int pillY = (logicalHeight - pillHeight) / 2;
            Rectangle pillRect = new Rectangle(0, pillY, pillWidth, pillHeight);
            using (GraphicsPath pill = UiDrawing.RoundedRectangle(pillRect, pillHeight / 2))
            using (SolidBrush fill = new SolidBrush(UiDrawing.WithAlpha(stateColor, UiTheme.IsDark ? 36 : 24)))
            using (Pen border = new Pen(UiDrawing.WithAlpha(stateColor, UiTheme.IsDark ? 82 : 56)))
            using (SolidBrush dot = new SolidBrush(stateColor))
            {
                e.Graphics.FillPath(fill, pill);
                e.Graphics.DrawPath(border, pill);
                e.Graphics.FillEllipse(dot, 8, pillY + (pillHeight - 5) / 2f, 5, 5);
            }
            e.Graphics.Restore(state);
            UiDrawing.DrawCrispText(this, e.Graphics, Text, Font.FontFamily.Name, logicalPt, FontStyle.Bold,
                UiTheme.IsDark ? stateColor : UiColors.Secondary,
                new Rectangle(17, pillY, Math.Max(1, pillWidth - 20), pillHeight),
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
        public string IconKind { get; set; }
        public string VisualCaption { get; set; }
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

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (ExternalSegmentThumb)
            {
                base.OnPaintBackground(e);
                return;
            }
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled)
            {
                if (VisualStyle == GlyphButtonStyle.Segment)
                {
                    OnClick(EventArgs.Empty);
                    return;
                }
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
            else if (VisualStyle == GlyphButtonStyle.CircleIcon)
            {
                float side = Math.Min(logicalWidth, logicalHeight) - 2f;
                RectangleF circle = new RectangleF((logicalWidth - side) * 0.5f, (logicalHeight - side) * 0.5f, side, side);
                UiDrawing.DrawGlassCapsule(e.Graphics, circle, Selected, hovered, pressed);
                Color iconColor = !Enabled ? UiColors.Muted
                    : Selected ? UiColors.Accent
                    : hovered ? UiColors.Text : UiColors.Secondary;
                if (!string.IsNullOrEmpty(IconKind))
                {
                    PaintVectorIcon(e.Graphics, IconKind, circle, iconColor);
                    e.Graphics.Restore(state);
                    return;
                }
                e.Graphics.Restore(state);
                UiDrawing.DrawCrispText(this, e.Graphics, displayText, Font.FontFamily.Name, Font.SizeInPoints, Font.Style,
                    iconColor, new Rectangle(0, 0, logicalWidth, logicalHeight),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                return;
            }
            else if (VisualStyle == GlyphButtonStyle.GlassPill)
            {
                RectangleF pill = new RectangleF(0.5f, 1.5f, Math.Max(4f, logicalWidth - 1.5f), Math.Max(4f, logicalHeight - 3.5f));
                UiDrawing.DrawGlassCapsule(e.Graphics, pill, Selected, hovered, pressed);
                textColor = !Enabled ? UiColors.Muted
                    : Selected ? UiColors.Text
                    : hovered ? UiColors.Text : UiColors.Secondary;
                if (string.Equals(IconKind, "menu", StringComparison.Ordinal))
                {
                    float ix = 13f;
                    float cy = logicalHeight * 0.5f;
                    using (Pen bar = new Pen(textColor, 1.45f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        e.Graphics.DrawLine(bar, ix, cy - 3.6f, ix + 10.5f, cy - 3.6f);
                        e.Graphics.DrawLine(bar, ix, cy, ix + 10.5f, cy);
                        e.Graphics.DrawLine(bar, ix, cy + 3.6f, ix + 10.5f, cy + 3.6f);
                    }
                    e.Graphics.Restore(state);
                    string menuCaption = string.IsNullOrEmpty(VisualCaption) ? displayText : VisualCaption;
                    UiDrawing.DrawCrispText(this, e.Graphics, menuCaption, Font.FontFamily.Name, Font.SizeInPoints, Font.Style,
                        textColor, new Rectangle(28, 0, Math.Max(1, logicalWidth - 34), logicalHeight),
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                    return;
                }
                e.Graphics.Restore(state);
                string caption = string.IsNullOrEmpty(VisualCaption) ? displayText : VisualCaption;
                UiDrawing.DrawCrispText(this, e.Graphics, caption, Font.FontFamily.Name, Font.SizeInPoints, Font.Style,
                    textColor, new Rectangle(4, 0, Math.Max(1, logicalWidth - 8), logicalHeight),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                return;
            }
            else if (VisualStyle == GlyphButtonStyle.Subtle)
            {
                bool glass = UiDrawing.IsGlassHost(this);
                if (glass)
                {
                    RectangleF pill = new RectangleF(0.5f, 1.5f, Math.Max(4f, logicalWidth - 1.5f), Math.Max(4f, logicalHeight - 3.5f));
                    UiDrawing.DrawGlassCapsule(e.Graphics, pill, false, hovered && Enabled, pressed && Enabled);
                    textColor = !Enabled ? UiColors.Muted : hovered ? UiColors.Text : UiColors.Secondary;
                    e.Graphics.Restore(state);
                    UiDrawing.DrawCrispText(this, e.Graphics, displayText, Font.FontFamily.Name, Font.SizeInPoints, Font.Style,
                        textColor, new Rectangle(4, 0, Math.Max(1, logicalWidth - 8), logicalHeight),
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                    return;
                }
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
            string finalCaption = string.IsNullOrEmpty(VisualCaption) ? displayText : VisualCaption;
            UiDrawing.DrawCrispText(this, e.Graphics, finalCaption, Font.FontFamily.Name, Font.SizeInPoints, style,
                textColor, new Rectangle(2, 0, Math.Max(1, logicalWidth - 4), logicalHeight),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        private static void PaintVectorIcon(Graphics g, string kind, RectangleF circle, Color color)
        {
            float cx = circle.X + circle.Width * 0.5f;
            float cy = circle.Y + circle.Height * 0.5f;
            using (Pen pen = new Pen(color, 1.55f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (SolidBrush brush = new SolidBrush(color))
            {
                if (string.Equals(kind, "pin", StringComparison.Ordinal))
                {
                    g.DrawLine(pen, cx - 3.6f, cy - 4.2f, cx + 3.6f, cy - 4.2f);
                    g.DrawLine(pen, cx - 2.3f, cy - 4.0f, cx - 2.3f, cy - 0.5f);
                    g.DrawLine(pen, cx + 2.3f, cy - 4.0f, cx + 2.3f, cy - 0.5f);
                    g.DrawLine(pen, cx - 4.2f, cy + 0.8f, cx + 4.2f, cy + 0.8f);
                    g.DrawLine(pen, cx - 2.3f, cy - 0.5f, cx - 4.2f, cy + 0.8f);
                    g.DrawLine(pen, cx + 2.3f, cy - 0.5f, cx + 4.2f, cy + 0.8f);
                    g.DrawLine(pen, cx, cy + 0.8f, cx, cy + 5.2f);
                }
                else if (string.Equals(kind, "collapse", StringComparison.Ordinal))
                {
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cx - 4.2f, cy + 1.8f),
                        new PointF(cx, cy - 2.4f),
                        new PointF(cx + 4.2f, cy + 1.8f)
                    });
                }
                else if (string.Equals(kind, "close", StringComparison.Ordinal))
                {
                    g.DrawLine(pen, cx - 3.6f, cy - 3.6f, cx + 3.6f, cy + 3.6f);
                    g.DrawLine(pen, cx + 3.6f, cy - 3.6f, cx - 3.6f, cy + 3.6f);
                }
                else if (string.Equals(kind, "refresh", StringComparison.Ordinal))
                {
                    RectangleF arc = new RectangleF(cx - 5f, cy - 5f, 10f, 10f);
                    g.DrawArc(pen, arc, -55f, 290f);
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cx + 1.8f, cy - 5.4f),
                        new PointF(cx + 4.8f, cy - 4.2f),
                        new PointF(cx + 3.6f, cy - 1.2f)
                    });
                }
                else if (string.Equals(kind, "settings", StringComparison.Ordinal))
                {
                    const int teeth = 6;
                    PointF[] pts = new PointF[teeth * 4];
                    const float rValley = 4.9f;
                    const float rTooth = 6.9f;
                    double step = Math.PI * 2d / teeth;
                    for (int i = 0; i < teeth; i++)
                    {
                        double a = -Math.PI / 2d + i * step;
                        double[] angles = { a - 0.30d, a - 0.16d, a + 0.16d, a + 0.30d };
                        float[] radii = { rValley, rTooth, rTooth, rValley };
                        for (int j = 0; j < 4; j++)
                        {
                            pts[i * 4 + j] = new PointF(
                                cx + (float)Math.Cos(angles[j]) * radii[j],
                                cy + (float)Math.Sin(angles[j]) * radii[j]);
                        }
                    }
                    using (Pen gearPen = new Pen(color, 1.45f) { LineJoin = LineJoin.Round })
                    using (GraphicsPath gear = new GraphicsPath())
                    {
                        gear.AddPolygon(pts);
                        g.DrawPath(gearPen, gear);
                        g.DrawEllipse(gearPen, cx - 2.3f, cy - 2.3f, 4.6f, 4.6f);
                    }
                }
            }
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

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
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

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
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
