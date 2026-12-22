using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace UsagePeek
{
    internal class DpiAwareForm : Form
    {
        internal const int DesignDpi = 96;
        private const int WmDpiChanged = 0x02E0;

        private readonly List<ControlLayout> designLayouts =
            new List<ControlLayout>();
        private readonly int designFontDpi = DpiNative.GetSystemDpi();
        private Size designClientSize;
        private int currentDpi = DesignDpi;
        private bool layoutInitialized;
        private bool initialScaleApplied;
        private readonly Stopwatch entranceWatch = new Stopwatch();
        private volatile bool entranceActive;
        private int entranceToken;
        private int entrancePending;
        private int entranceTargetTop;
        private int entranceStartTop;
        private bool modalEntrancePending;
        private Rectangle lastFittedWorkingArea;
        private int lastFittedDpi;
        private Size lastFittedClientSize;
        private bool atomicPresenting;

        [DllImport("dwmapi.dll")]
        private static extern int DwmFlush();

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(
            IntPtr handle, IntPtr updateRect, IntPtr updateRegion, uint flags);

        private const uint RdwInvalidate = 0x0001u;
        private const uint RdwAllChildren = 0x0080u;
        private const uint RdwUpdateNow = 0x0100u;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWaitableTimerEx(
            IntPtr attributes, string name, uint flags, uint desiredAccess);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetWaitableTimer(Microsoft.Win32.SafeHandles.SafeWaitHandle timer,
            ref long dueTime, int period, IntPtr callback, IntPtr state, bool resume);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(Microsoft.Win32.SafeHandles.SafeWaitHandle handle, uint milliseconds);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool EnumDisplaySettings(string deviceName, int modeNumber, ref NativeDisplayMode mode);

        [StructLayout(LayoutKind.Explicit, Size = 220)]
        private struct NativeDisplayMode
        {
            [FieldOffset(68)] internal ushort Size;
            [FieldOffset(184)] internal uint DisplayFrequency;
        }

        private static int QueryMonitorHz(Screen screen)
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

        protected bool EnableModalEntrance { get; set; }
        protected bool DisablePopoverEntrance { get; set; }
        protected bool UseGlassBackdrop { get; set; }
        protected bool AtomicFirstPaint { get; set; }
        protected bool IsAtomicPresenting { get { return atomicPresenting; } }
        protected virtual bool DrawGlassOuterRim { get { return true; } }
        internal bool IsGlassBackdropActive { get; private set; }

        public DpiAwareForm()
        {
            UiTheme.Changed += HandleThemeChanged;
        }

        private void HandleThemeChanged(object sender, ThemeChangedEventArgs args)
        {
            if (IsDisposed || Disposing) return;
            SuspendLayout();
            try
            {
                UiTheme.Apply(this, args.WasDark);
                SyncGlassBackdrop();
                OnThemeChanged(args.WasDark);
            }
            finally { ResumeLayout(true); }
            Invalidate(true);
            if (Visible && IsHandleCreated) Update();
        }

        protected virtual void OnThemeChanged(bool wasDark) { }

        protected void SyncGlassBackdrop()
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            UiTheme.ApplyTitleBar(this);
            if (UseGlassBackdrop) IsGlassBackdropActive = UiTheme.TryApplyGlassBackdrop(this);
        }

        internal int CurrentDpi
        {
            get { return currentDpi; }
        }

        internal float DpiScaleFactor
        {
            get { return currentDpi / (float)DesignDpi; }
        }

        protected int ScaleLogical(int value)
        {
            return ScaleDimension(value, DpiScaleFactor);
        }

        public void BringToForeground()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            bool wasVisible = Visible;
            bool keepOnTop = TopMost;
            try
            {
                if (!wasVisible) ShowWithPopoverEntrance();
                if (!keepOnTop) TopMost = true;
                BringToFront();
                Activate();
                DpiNative.ActivateWindow(Handle);
            }
            finally
            {
                if (!keepOnTop && !IsDisposed) TopMost = false;
            }
        }

        protected void ShowWithPopoverEntrance(int logicalSlideOffset = 8)
        {
            if (Visible || Opacity <= 0.01d || !SystemInformation.UIEffectsEnabled ||
                !SystemInformation.VirtualScreen.IntersectsWith(Bounds))
            {
                if (!Visible) Show();
                return;
            }
            if (UseGlassBackdrop || DisablePopoverEntrance)
            {
                // Keep Acrylic or instant-open dialogs stationary without fade/slide transitions.
                entranceActive = false;
                modalEntrancePending = false;
                if (!Visible) Show();
                return;
            }
            entranceTargetTop = Top;
            int offset = ScaleLogical(logicalSlideOffset);
            Rectangle workArea = Screen.FromPoint(Location).WorkingArea;
            entranceStartTop = Math.Min(workArea.Bottom - Height, entranceTargetTop + offset);
            Top = entranceStartTop;
            // Start at 0.06 so child controls immediately see Opacity > 0.01 and play synced entrances.
            Opacity = 0.06d;
            entranceActive = true;
            modalEntrancePending = false;
            Show();
            StartEntranceClock();
        }

        private void StartEntranceClock()
        {
            entranceWatch.Restart();
            Interlocked.Exchange(ref entrancePending, 0);
            int token = Interlocked.Increment(ref entranceToken);
            int primaryHz = QueryMonitorHz(Screen.PrimaryScreen);
            int targetHz = IsHandleCreated ? QueryMonitorHz(Screen.FromHandle(Handle)) : primaryHz;
            ThreadPool.QueueUserWorkItem(delegate
            {
                IntPtr rawTimer = IntPtr.Zero;
                try { rawTimer = CreateWaitableTimerEx(IntPtr.Zero, null, 2, 0x00100002); }
                catch { rawTimer = IntPtr.Zero; }
                using (Microsoft.Win32.SafeHandles.SafeWaitHandle timer = rawTimer != IntPtr.Zero
                    ? new Microsoft.Win32.SafeHandles.SafeWaitHandle(rawTimer, true) : null)
                {
                    long lastWake = 0;
                    while (entranceActive && Volatile.Read(ref entranceToken) == token && !IsDisposed && !Disposing)
                    {
                        if (targetHz > primaryHz && targetHz > 1)
                        {
                            double intervalMs = 1000.0d / targetHz;
                            double elapsedMs = lastWake == 0 ? intervalMs : (Stopwatch.GetTimestamp() - lastWake) * 1000d / Stopwatch.Frequency;
                            double waitMs = intervalMs - elapsedMs;
                            if (waitMs > 0.15d) SleepTimerMs(timer, waitMs);
                            lastWake = Stopwatch.GetTimestamp();
                        }
                        else
                        {
                            long before = Stopwatch.GetTimestamp();
                            int hr = -1;
                            try { hr = DwmFlush(); }
                            catch { hr = -1; }
                            long after = Stopwatch.GetTimestamp();
                            double blockMs = (after - before) * 1000d / Stopwatch.Frequency;
                            double sinceLast = lastWake == 0 ? 1000.0d / Math.Max(60, targetHz) : (after - lastWake) * 1000d / Stopwatch.Frequency;
                            if (hr != 0 || (blockMs < 0.2d && sinceLast < 0.5d))
                            {
                                double intervalMs = 1000.0d / Math.Max(60, targetHz);
                                SleepTimerMs(timer, Math.Max(0.5d, intervalMs - sinceLast));
                                after = Stopwatch.GetTimestamp();
                            }
                            lastWake = after;
                        }
                        if (!entranceActive || Volatile.Read(ref entranceToken) != token || IsDisposed || Disposing || !IsHandleCreated) break;
                        if (Interlocked.CompareExchange(ref entrancePending, 1, 0) != 0) continue;
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                try
                                {
                                    if (Volatile.Read(ref entranceToken) == token) StepPopoverEntrance();
                                }
                                finally { Interlocked.Exchange(ref entrancePending, 0); }
                            });
                        }
                        catch
                        {
                            Interlocked.Exchange(ref entrancePending, 0);
                            break;
                        }
                    }
                }
            });
        }

        private static void SleepTimerMs(Microsoft.Win32.SafeHandles.SafeWaitHandle timer, double ms)
        {
            if (timer != null && !timer.IsInvalid)
            {
                long due = -(long)Math.Ceiling(ms * 10000d);
                if (SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                {
                    WaitForSingleObject(timer, 50u);
                    return;
                }
            }
            Thread.Sleep(Math.Max(1, (int)Math.Round(ms)));
        }

        private void StepPopoverEntrance()
        {
            if (!entranceActive || IsDisposed || Disposing || !Visible)
            {
                StopPopoverEntrance(false);
                return;
            }
            const float durationSeconds = 0.17f;
            float raw = (float)(entranceWatch.Elapsed.TotalSeconds / durationSeconds);
            if (raw >= 1f)
            {
                Top = entranceTargetTop;
                if (!UseGlassBackdrop) Opacity = 1d;
                StopPopoverEntrance(false);
                return;
            }
            float clamped = raw < 0f ? 0f : raw > 1f ? 1f : raw;
            float inv = 1f - clamped;
            float eased = 1f - inv * inv * inv * inv;
            Top = (int)Math.Round(entranceStartTop + (entranceTargetTop - entranceStartTop) * eased);
            if (!UseGlassBackdrop) Opacity = 0.06d + 0.94d * eased;
        }

        protected void StopPopoverEntrance(bool snap = true)
        {
            if (!entranceActive) return;
            entranceActive = false;
            if (snap && !IsDisposed && !Disposing)
            {
                Top = entranceTargetTop;
                if (Opacity > 0.01d) Opacity = 1d;
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible && entranceActive) StopPopoverEntrance(true);
        }

        protected void InitializeDpiLayout()
        {
            if (layoutInitialized)
            {
                return;
            }

            designClientSize = ClientSize;
            designLayouts.Clear();
            CaptureLayouts(Controls);
            layoutInitialized = true;
        }

        protected void PrepareForScreen(Screen screen)
        {
            if (screen == null)
            {
                return;
            }

            Rectangle area = screen.WorkingArea;
            if (IsHandleCreated && layoutInitialized &&
                lastFittedDpi == currentDpi &&
                lastFittedWorkingArea == area &&
                ClientSize == lastFittedClientSize &&
                string.Equals(Screen.FromHandle(Handle).DeviceName, screen.DeviceName, StringComparison.OrdinalIgnoreCase))
            {
                SynchronizeDpiWithWindow();
                if (lastFittedDpi == currentDpi) return;
            }

            Point probe = new Point(
                area.Left + Math.Max(1, (area.Width - Width) / 2),
                area.Top + Math.Max(1, (area.Height - Height) / 2));

            if (!IsHandleCreated)
            {
                Location = probe;
                IntPtr unused = Handle;
            }
            else if (!string.Equals(Screen.FromHandle(Handle).DeviceName,
                screen.DeviceName, StringComparison.OrdinalIgnoreCase))
            {
                Location = probe;
            }

            SynchronizeDpiWithWindow();
            FitToWorkingArea(area);
        }

        protected static void CreateChildHandles(Control root)
        {
            if (!root.IsHandleCreated)
            {
                IntPtr unused = root.Handle;
            }
            foreach (Control child in root.Controls)
            {
                CreateChildHandles(child);
            }
        }

#if USAGEPEEK_QA
        internal void FitToWorkingAreaForTesting(Rectangle area)
        {
            FitToWorkingArea(area);
        }

        internal void ApplyDpiForTesting(int dpi)
        {
            if (!layoutInitialized)
            {
                InitializeDpiLayout();
            }
            ApplyDpi(dpi, null);
        }
#endif

        protected virtual void OnBeforeAtomicShow()
        {
            CreateChildHandles(this);
            PerformLayout();
        }

        protected void FlushAtomicPaint()
        {
            if (IsDisposed || Disposing || !IsHandleCreated || !Visible) return;
            RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, RdwInvalidate | RdwAllChildren | RdwUpdateNow);
        }

        protected override void SetVisibleCore(bool value)
        {
            if (AtomicFirstPaint && value && !Visible && !IsDisposed && !Disposing && !atomicPresenting)
            {
                atomicPresenting = true;
                bool cloaked = false;
                IntPtr cloakedHandle = IntPtr.Zero;
                try
                {
                    OnBeforeAtomicShow();
                    if (!IsHandleCreated)
                    {
                        IntPtr unused = Handle;
                    }
                    if (IsHandleCreated)
                    {
                        cloakedHandle = Handle;
                        cloaked = UiTheme.TrySetCloaked(this, true);
                    }
                    base.SetVisibleCore(true);
                    if (!IsDisposed && !Disposing && IsHandleCreated && Visible)
                    {
                        FlushAtomicPaint();
                    }
                }
                finally
                {
                    atomicPresenting = false;
                    if (cloaked)
                    {
                        if (!IsDisposed && IsHandleCreated)
                        {
                            UiTheme.TrySetCloaked(this, false);
                            if (cloakedHandle != IntPtr.Zero && cloakedHandle != Handle)
                                UiTheme.TrySetCloaked(cloakedHandle, false);
                        }
                        else if (cloakedHandle != IntPtr.Zero)
                        {
                            UiTheme.TrySetCloaked(cloakedHandle, false);
                        }
                    }
                }
                return;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!initialScaleApplied)
            {
                if (!layoutInitialized)
                {
                    InitializeDpiLayout();
                }
                ApplyDpi(DpiNative.GetWindowDpi(Handle), null);
                initialScaleApplied = true;
            }
            UiTheme.ApplyTitleBar(this);
            if (UseGlassBackdrop) IsGlassBackdropActive = UiTheme.TryApplyGlassBackdrop(this);
            else if (AtomicFirstPaint && FormBorderStyle == FormBorderStyle.None) UiTheme.TryDisableTransitions(this);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (!UseGlassBackdrop && EnableModalEntrance && !entranceActive && Opacity > 0.01d &&
                SystemInformation.UIEffectsEnabled &&
                SystemInformation.VirtualScreen.IntersectsWith(Bounds))
            {
                entranceTargetTop = Top;
                int offset = ScaleLogical(6);
                Rectangle workArea = Screen.FromPoint(Location).WorkingArea;
                entranceStartTop = Math.Min(workArea.Bottom - Height, entranceTargetTop + offset);
                Top = entranceStartTop;
                Opacity = 0.06d;
                entranceActive = true;
                modalEntrancePending = true;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Rectangle currentArea = Screen.FromControl(this).WorkingArea;
            if (lastFittedDpi != currentDpi || lastFittedWorkingArea != currentArea || ClientSize != lastFittedClientSize)
                FitToWorkingArea(currentArea);
            if (modalEntrancePending)
            {
                modalEntrancePending = false;
                if (entranceActive && Visible && !IsDisposed && !Disposing)
                    StartEntranceClock();
            }
        }

        protected override Size SizeFromClientSize(Size clientSize)
        {
            if (UseGlassBackdrop && FormBorderStyle == FormBorderStyle.None)
                return clientSize;
            return base.SizeFromClientSize(clientSize);
        }

        protected override void SetClientSizeCore(int x, int y)
        {
            if (UseGlassBackdrop && FormBorderStyle == FormBorderStyle.None)
            {
                if (IsHandleCreated)
                {
                    SetBoundsCore(Left, Top, x, y, BoundsSpecified.Size);
                }
                else
                {
                    Size = new Size(x, y);
                }
                UpdateBounds(Left, Top, x, y, x, y);
                return;
            }
            base.SetClientSizeCore(x, y);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                const int WsCaption = 0x00C00000;
                CreateParams parameters = base.CreateParams;
                if (UseGlassBackdrop && FormBorderStyle == FormBorderStyle.None)
                {
                    parameters.Style |= WsCaption;
                }
                return parameters;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (IsGlassBackdropActive)
            {
                System.Drawing.Drawing2D.CompositingMode prev = e.Graphics.CompositingMode;
                e.Graphics.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                using (SolidBrush tint = new SolidBrush(UiColors.GlassShellTint))
                    e.Graphics.FillRectangle(tint, e.ClipRectangle);
                e.Graphics.CompositingMode = prev;
                return;
            }
            base.OnPaintBackground(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!IsGlassBackdropActive || !DrawGlassOuterRim || FormBorderStyle != FormBorderStyle.None) return;
            Rectangle rect = ClientRectangle;
            if (rect.Width < 12 || rect.Height < 12) return;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int radius = Math.Max(6, (int)Math.Round(10 * DpiScaleFactor));
            int d = radius * 2;
            RectangleF b = new RectangleF(0.6f, 0.6f, rect.Width - 1.4f, rect.Height - 1.4f);
            using (System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath())
            {
                path.AddArc(b.X, b.Y, d, d, 180, 90);
                path.AddArc(b.Right - d, b.Y, d, d, 270, 90);
                path.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90);
                path.AddArc(b.X, b.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                using (System.Drawing.Drawing2D.LinearGradientBrush rim = new System.Drawing.Drawing2D.LinearGradientBrush(
                    rect, UiColors.GlassCardRimTop, UiColors.GlassCardRimBottom, 45f))
                {
                    System.Drawing.Drawing2D.ColorBlend blend = new System.Drawing.Drawing2D.ColorBlend
                    {
                        Colors = new[] { UiColors.GlassCardRimTop, UiColors.GlassCardRimMid, UiColors.GlassCardRimBottom },
                        Positions = new[] { 0f, 0.5f, 1f }
                    };
                    rim.InterpolationColors = blend;
                    using (Pen pen = new Pen(rim, 1.25f))
                        e.Graphics.DrawPath(pen, path);
                }
            }
        }

        protected override void WndProc(ref Message message)
        {
            const int WmNcCalcSize = 0x0083;
            const int WmNcPaint = 0x0085;
            const int WmNcActivate = 0x0086;
            const int WmPrint = 0x0317;
            const long PrfNonClient = 0x00000002L;
            if (UseGlassBackdrop && FormBorderStyle == FormBorderStyle.None)
            {
                if (message.Msg == WmNcCalcSize)
                {
                    message.Result = IntPtr.Zero;
                    return;
                }
                if (message.Msg == WmNcPaint)
                {
                    message.Result = IntPtr.Zero;
                    return;
                }
                if (message.Msg == WmNcActivate)
                {
                    message.Result = new IntPtr(1);
                    return;
                }
                if (message.Msg == WmPrint)
                {
                    message.LParam = new IntPtr(message.LParam.ToInt64() & ~PrfNonClient);
                }
            }
            if (message.Msg == 0x001A || message.Msg == 0x031A)
            {
                UiTheme.RefreshSystemTheme();
            }
            if (message.Msg == WmDpiChanged)
            {
                int newDpi = (int)(message.WParam.ToInt64() & 0xffff);
                Rectangle? suggested = message.LParam == IntPtr.Zero
                    ? (Rectangle?)null
                    : ReadSuggestedBounds(message.LParam);
                ApplyDpi(newDpi, suggested);
                message.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref message);
        }

        protected virtual void OnDpiScaleChanged()
        {
            Invalidate(true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                UiTheme.Changed -= HandleThemeChanged;
                entranceActive = false;
            }
            base.Dispose(disposing);
            if (disposing)
            {
                foreach (ControlLayout layout in designLayouts)
                {
                    layout.DisposeFont();
                }
            }
        }

        private void CaptureLayouts(Control.ControlCollection controls)
        {
            foreach (Control control in controls)
            {
                designLayouts.Add(new ControlLayout(control));
                // Native inputs manage the geometry and fonts of their internal controls.
                if (control.HasChildren && !(control is UpDownBase))
                {
                    CaptureLayouts(control.Controls);
                }
            }
        }

        private void SynchronizeDpiWithWindow()
        {
            if (!IsHandleCreated)
            {
                return;
            }

            int windowDpi = DpiNative.GetWindowDpi(Handle);
            if (windowDpi != currentDpi)
            {
                ApplyDpi(windowDpi, null);
            }
        }

        private void ApplyDpi(int requestedDpi, Rectangle? suggestedBounds)
        {
            int newDpi = requestedDpi > 0 ? requestedDpi : DesignDpi;
            float geometryScale = newDpi / (float)DesignDpi;
            float fontScale = newDpi / (float)Math.Max(1, designFontDpi);

            SuspendLayout();
            try
            {
                currentDpi = newDpi;
                if (AutoScroll)
                {
                    AutoScrollPosition = Point.Empty;
                    AutoScrollMinSize = Size.Empty;
                }

                if (suggestedBounds.HasValue)
                {
                    Location = suggestedBounds.Value.Location;
                }
                ClientSize = ScaleSize(designClientSize, geometryScale);

                foreach (ControlLayout layout in designLayouts)
                {
                    layout.Apply(geometryScale, fontScale);
                }
            }
            finally
            {
                ResumeLayout(true);
            }

            if (Visible || suggestedBounds.HasValue)
            {
                FitToWorkingArea(Screen.FromControl(this).WorkingArea);
            }
            OnDpiScaleChanged();
        }

        protected void FitToWorkingArea(Rectangle area)
        {
            if (!AutoScroll || !layoutInitialized || area.Width <= 0 || area.Height <= 0)
            {
                return;
            }

            // Windows may clamp a borderless window before WinForms refreshes
            // its cached client size; a non-client border cannot be negative.
            int availableWidth = Math.Max(1, area.Width - 16 -
                Math.Max(0, Width - ClientSize.Width));
            int availableHeight = Math.Max(1, area.Height - 16 -
                Math.Max(0, Height - ClientSize.Height));
            Size content = GetContentSize(ScaleSize(designClientSize, DpiScaleFactor),
                new Size(availableWidth, availableHeight));
            Size viewport = new Size(Math.Min(content.Width, availableWidth),
                Math.Min(content.Height, availableHeight));
            SuspendLayout();
            try
            {
                AutoScrollPosition = Point.Empty;
                ClientSize = viewport;
                OnWorkingAreaFitted();
                AutoScrollMinSize = new Size(viewport.Width < content.Width ? content.Width : 0,
                    viewport.Height < content.Height ? content.Height : 0);
                lastFittedWorkingArea = area;
                lastFittedDpi = currentDpi;
                lastFittedClientSize = ClientSize;
            }
            finally
            {
                ResumeLayout(true);
            }
        }

        protected virtual Size GetContentSize(Size scaledDesignSize, Size availableSize)
        {
            return scaledDesignSize;
        }

        protected virtual void OnWorkingAreaFitted() { }

        private static Rectangle ReadSuggestedBounds(IntPtr pointer)
        {
            NativeRectangle value = (NativeRectangle)Marshal.PtrToStructure(
                pointer, typeof(NativeRectangle));
            return Rectangle.FromLTRB(
                value.Left, value.Top, value.Right, value.Bottom);
        }

        private static Rectangle ScaleRectangle(Rectangle value, float factor)
        {
            return new Rectangle(
                ScaleDimension(value.X, factor),
                ScaleDimension(value.Y, factor),
                ScaleDimension(value.Width, factor),
                ScaleDimension(value.Height, factor));
        }

        private static Size ScaleSize(Size value, float factor)
        {
            return new Size(
                ScaleDimension(value.Width, factor),
                ScaleDimension(value.Height, factor));
        }

        private static Padding ScalePadding(Padding value, float factor)
        {
            return new Padding(
                ScaleDimension(value.Left, factor),
                ScaleDimension(value.Top, factor),
                ScaleDimension(value.Right, factor),
                ScaleDimension(value.Bottom, factor));
        }

        private static int ScaleDimension(int value, float factor)
        {
            return (int)Math.Round(value * factor,
                MidpointRounding.AwayFromZero);
        }

        private sealed class ControlLayout
        {
            private readonly Control control;
            private readonly Rectangle bounds;
            private readonly Padding margin;
            private readonly Padding padding;
            private readonly FontLayout font;
            private Font ownedFont;

            public ControlLayout(Control value)
            {
                control = value;
                bounds = value.Bounds;
                margin = value.Margin;
                padding = value.Padding;
                bool nativeText = value is Label || value is ButtonBase ||
                    value is ListControl || value is UpDownBase || value is TextBoxBase;
                font = nativeText ? new FontLayout(value.Font) : null;
            }

            public void Apply(float geometryScale, float fontScale)
            {
                if (font != null)
                {
                    Font replacement = font.Create(fontScale);
                    if (replacement.Equals(control.Font))
                    {
                        // WinForms retains its current Font when the new value is equal.
                        replacement.Dispose();
                    }
                    else
                    {
                        Font previous = ownedFont;
                        control.Font = replacement;
                        ownedFont = replacement;
                        if (previous != null) previous.Dispose();
                    }
                }

                control.Bounds = ScaleRectangle(bounds, geometryScale);
                control.Margin = ScalePadding(margin, geometryScale);
                control.Padding = ScalePadding(padding, geometryScale);
                control.Invalidate();
            }

            public void DisposeFont()
            {
                if (ownedFont != null)
                {
                    ownedFont.Dispose();
                    ownedFont = null;
                }
            }
        }

        private sealed class FontLayout
        {
            private readonly FontFamily family;
            private readonly float pointSize;
            private readonly FontStyle style;
            private readonly byte characterSet;
            private readonly bool vertical;

            public FontLayout(Font font)
            {
                family = font.FontFamily;
                pointSize = font.SizeInPoints;
                style = font.Style;
                characterSet = font.GdiCharSet;
                vertical = font.GdiVerticalFont;
            }

            public Font Create(float scale)
            {
                return new Font(family,
                    Math.Max(1f, pointSize * scale),
                    style, GraphicsUnit.Point, characterSet, vertical);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRectangle
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }
    }

    internal static class DpiNative
    {
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr windowHandle);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr windowHandle, out uint processId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint from, uint to, bool attach);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr windowHandle);

        [DllImport("user32.dll")]
        private static extern IntPtr SetFocus(IntPtr windowHandle);

        internal static bool ActivateWindow(IntPtr windowHandle)
        {
            if (SetForegroundWindow(windowHandle)) return true;
            uint foregroundProcess;
            uint foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out foregroundProcess);
            uint currentThread = GetCurrentThreadId();
            bool attached = foregroundThread != 0 && foregroundThread != currentThread &&
                AttachThreadInput(currentThread, foregroundThread, true);
            try
            {
                BringWindowToTop(windowHandle);
                bool activated = SetForegroundWindow(windowHandle);
                if (activated) SetFocus(windowHandle);
                return activated;
            }
            finally
            {
                if (attached) AttachThreadInput(currentThread, foregroundThread, false);
            }
        }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr windowHandle);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        internal static int GetWindowDpi(IntPtr windowHandle)
        {
            try
            {
                uint dpi = GetDpiForWindow(windowHandle);
                if (dpi > 0)
                {
                    return (int)dpi;
                }
            }
            catch (EntryPointNotFoundException)
            {
            }
            catch (DllNotFoundException)
            {
            }

            return GetSystemDpi();
        }

        internal static int GetSystemDpi()
        {
            try
            {
                uint dpi = GetDpiForSystem();
                if (dpi > 0)
                {
                    return (int)dpi;
                }
            }
            catch (EntryPointNotFoundException)
            {
            }
            catch (DllNotFoundException)
            {
            }

            using (Graphics graphics = Graphics.FromHwnd(IntPtr.Zero))
            {
                return Math.Max(1, (int)Math.Round(graphics.DpiX));
            }
        }
    }
}
