using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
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
        private Rectangle lastFittedWorkingArea;
        private int lastFittedDpi;
        private Size lastFittedClientSize;
        private bool atomicPresenting;
        private int atomicCloakDepth;

        [DllImport("dwmapi.dll")]
        private static extern int DwmFlush();

        [DllImport("gdi32.dll")]
        private static extern bool GdiFlush();

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(
            IntPtr handle, IntPtr updateRect, IntPtr updateRegion, uint flags);

        private const uint RdwInvalidate = 0x0001u;
        private const uint RdwErase = 0x0004u;
        private const uint RdwAllChildren = 0x0080u;
        private const uint RdwUpdateNow = 0x0100u;
        private const uint RdwFrame = 0x0400u;

        protected bool UseGlassBackdrop { get; set; }
        protected bool AtomicFirstPaint { get; set; }
        protected bool IsAtomicPresenting { get { return atomicPresenting || atomicCloakDepth > 0; } }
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
            if (Visible && IsHandleCreated)
            {
                if (AtomicFirstPaint && !IsAtomicPresenting)
                {
                    FlushAtomicPaint();
                }
                else
                {
                    Invalidate(true);
                    Update();
                }
            }
            else
            {
                Invalidate(true);
            }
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
            bool holdCloak = AtomicFirstPaint && !wasVisible && !IsDisposed && !Disposing;
            bool cloaked = false;
            IntPtr cloakedHandle = IntPtr.Zero;
            if (holdCloak)
            {
                atomicCloakDepth++;
            }
            try
            {
                if (holdCloak)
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
                }
                if (!wasVisible) Show();
                if (!keepOnTop) TopMost = true;
                BringToFront();
                Activate();
                DpiNative.ActivateWindow(Handle);
            }
            finally
            {
                if (!keepOnTop && !IsDisposed) TopMost = false;
                if (holdCloak)
                {
                    try
                    {
                        if (!IsDisposed && !Disposing && IsHandleCreated && Visible)
                        {
                            FlushAtomicPaint();
                            if (cloaked && ShouldFlushDwmOnUncloak())
                            {
                                try { DwmFlush(); }
                                catch { }
                            }
                        }
                    }
                    finally
                    {
                        atomicCloakDepth = Math.Max(0, atomicCloakDepth - 1);
                        if (cloaked)
                        {
                            UncloakWindow(cloakedHandle);
                        }
                    }
                }
            }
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
            RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero,
                RdwInvalidate | RdwErase | RdwAllChildren | RdwUpdateNow | RdwFrame);
            GdiFlush();
        }

        private bool ShouldFlushDwmOnUncloak()
        {
            return Opacity > 0.01d && SystemInformation.VirtualScreen.IntersectsWith(Bounds);
        }

        private void UncloakWindow(IntPtr cloakedHandle)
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

        protected override void SetVisibleCore(bool value)
        {
            if (AtomicFirstPaint && value && !Visible && !IsDisposed && !Disposing && !atomicPresenting)
            {
                atomicPresenting = true;
                bool manageCloak = atomicCloakDepth == 0;
                bool cloaked = false;
                IntPtr cloakedHandle = IntPtr.Zero;
                try
                {
                    if (manageCloak)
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
                    }
                    base.SetVisibleCore(true);
                    if (manageCloak && !IsDisposed && !Disposing && IsHandleCreated && Visible)
                    {
                        FlushAtomicPaint();
                        if (cloaked && ShouldFlushDwmOnUncloak())
                        {
                            try { DwmFlush(); }
                            catch { }
                        }
                    }
                }
                finally
                {
                    atomicPresenting = false;
                    if (cloaked)
                    {
                        UncloakWindow(cloakedHandle);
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

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Rectangle currentArea = Screen.FromControl(this).WorkingArea;
            if (lastFittedDpi != currentDpi || lastFittedWorkingArea != currentArea || ClientSize != lastFittedClientSize)
                FitToWorkingArea(currentArea);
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
