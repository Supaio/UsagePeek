using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace UsagePeek
{
    internal sealed class UsageCardControl : Control
    {
        internal const int RowHeight = 120;
        private readonly string windowTitle;
        private readonly Stopwatch staggerWatch = new Stopwatch();
        private SpringFloat ringPercent = new SpringFloat(0f, 300f, 30f, 0.08f);
        private SpringFloat hoverBlend = new SpringFloat(0f, 380f, 34f, 0.01f);
        private int staggerDelayMs;
        private bool hovered;
        private bool hasDisplayedInitial;
        private UsageWindowSnapshot window;

        public bool ShowPendingSyncOnExpiry { get; set; }
        public string ExpiredSyncHint { get; set; }

        public UsageCardControl(string title)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor |
                ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            Size = new Size(225, RowHeight);
            AccessibleRole = AccessibleRole.StaticText;
            windowTitle = title;
            SetWindow(null);
        }

        internal static decimal ResolveRemainingExact(UsageWindowSnapshot value)
        {
            if (value == null) return 0m;
            decimal raw = value.RemainingPercentExact ?? value.RemainingPercent;
            return Math.Max(0m, Math.Min(100m, raw));
        }

        internal static string FormatRemainingPercent(UsageWindowSnapshot value)
        {
            if (value == null) return "—";
            decimal exact = ResolveRemainingExact(value);
            if (exact == 0m) return "0%";
            if (exact > 0m && exact < 1m) return "<1%";
            return Math.Round(exact, 0, MidpointRounding.AwayFromZero)
                .ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
        }

        internal float DisplayedRingPercentForTesting
        {
            get { return window == null ? 0f : (float)ResolveRemainingExact(window); }
        }

        public void SetWindow(UsageWindowSnapshot value)
        {
            window = value;
            UpdateAccessibility();
            float target = value == null ? 0f : (float)ResolveRemainingExact(value);
            if (UiMotion.ShouldAnimate(this) && value != null)
            {
                if (!hasDisplayedInitial)
                {
                    hasDisplayedInitial = true;
                    ringPercent.Snap(0f);
                }
                ringPercent.Target = target;
                staggerDelayMs = 0;
                StartAnimClock();
            }
            else
            {
                hasDisplayedInitial = value != null;
                ringPercent.Snap(target);
                staggerDelayMs = 0;
                if (hoverBlend.IsSettled) UiMotionHub.Unregister(this);
            }
            Invalidate();
        }

        public void ReplayEntrance(int delayMs)
        {
            float target = window == null ? 0f : (float)ResolveRemainingExact(window);
            if (!UiMotion.ShouldAnimate(this) || window == null)
            {
                ringPercent.Snap(target);
                staggerDelayMs = 0;
                Invalidate();
                return;
            }
            hasDisplayedInitial = true;
            ringPercent.Snap(0f);
            ringPercent.Target = target;
            staggerDelayMs = Math.Max(0, delayMs);
            staggerWatch.Restart();
            StartAnimClock();
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            if (UiMotion.ShouldAnimate(this))
            {
                hoverBlend.Target = 1f;
                StartAnimClock();
            }
            else
            {
                hoverBlend.Snap(1f);
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            if (UiMotion.ShouldAnimate(this))
            {
                hoverBlend.Target = 0f;
                StartAnimClock();
            }
            else
            {
                hoverBlend.Snap(0f);
                Invalidate();
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                UiMotionHub.Unregister(this);
                staggerDelayMs = 0;
                ringPercent.Snap(window == null ? 0f : (float)ResolveRemainingExact(window));
                hoverBlend.Snap(0f);
                hovered = false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) UiMotionHub.Unregister(this);
            base.Dispose(disposing);
        }

        private void StartAnimClock()
        {
            if (IsDisposed || Disposing) return;
            UiMotionHub.Register(this, this, StepAnimation);
        }

        private Rectangle RingClipPhysicalRect()
        {
            int width = UiDrawing.LogicalWidth(this);
            int height = UiDrawing.LogicalHeight(this);
            if (width < 20 || height < 20) return Rectangle.Empty;
            bool wide = width >= 300;
            int ringSize = wide ? 86 : 62;
            int ringX = wide ? 20 : 7;
            int ringY = (height - 2 - ringSize) / 2;
            DpiAwareForm form = FindForm() as DpiAwareForm;
            float scale = form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
            int x = Math.Max(0, (int)Math.Floor((ringX - 2) * scale));
            int y = Math.Max(0, (int)Math.Floor((ringY - 2) * scale));
            int right = Math.Min(Width, (int)Math.Ceiling((ringX + ringSize + 2) * scale));
            int bottom = Math.Min(Height, (int)Math.Ceiling((ringY + ringSize + 2) * scale));
            return Rectangle.FromLTRB(x, y, Math.Max(x, right), Math.Max(y, bottom));
        }

        private bool IsRingOnlyClip(Rectangle clip)
        {
            if (clip.IsEmpty || clip.Width >= Width || clip.Height >= Height) return false;
            Rectangle ringRect = RingClipPhysicalRect();
            return !ringRect.IsEmpty && ringRect.Contains(clip);
        }

        private bool StepAnimation(float dt)
        {
            if (IsDisposed || Disposing || !UiMotion.ShouldAnimate(this)) return false;
            bool hoverMoving = hoverBlend.Step(dt);
            bool ringMoving = false;
            if (staggerDelayMs > 0 && staggerWatch.Elapsed.TotalMilliseconds < staggerDelayMs)
            {
                ringMoving = true;
            }
            else
            {
                staggerDelayMs = 0;
                ringMoving = ringPercent.Step(dt);
            }
            bool moving = hoverMoving || ringMoving;
            if (!hoverMoving && ringMoving)
            {
                Rectangle ringRect = RingClipPhysicalRect();
                if (!ringRect.IsEmpty) Invalidate(ringRect);
                else Invalidate();
            }
            else
            {
                Invalidate();
            }
            return moving;
        }

        private string WindowLabel
        {
            get { return window == null || string.IsNullOrWhiteSpace(window.Label) ? windowTitle : window.Label; }
        }

        private string DisplayWindowLabel
        {
            get
            {
                string raw = WindowLabel;
                if (raw.EndsWith("窗口", StringComparison.Ordinal) && raw.Length > 2)
                    return raw.Substring(0, raw.Length - 2) + "剩余";
                return raw;
            }
        }

        private bool IsExpiredReset(DateTime nowUtc)
        {
            return ShowPendingSyncOnExpiry && window != null &&
                window.ResetsAtUtc.HasValue && window.ResetsAtUtc.Value <= nowUtc;
        }

        internal string FormatResetText(DateTime nowUtc)
        {
            if (window == null) return "暂无额度数据";
            if (!window.ResetsAtUtc.HasValue) return "重置时间未知";
            TimeSpan remaining = window.ResetsAtUtc.Value - nowUtc;
            if (remaining <= TimeSpan.Zero)
                return ShowPendingSyncOnExpiry ? "已到点 · 待同步" : "等待额度重置";
            int totalDays = (int)remaining.TotalDays;
            if (totalDays > 0)
            {
                return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}天 {1:D2}:{2:D2}:{3:D2} 后重置", totalDays, remaining.Hours, remaining.Minutes, remaining.Seconds);
            }
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0:D2}:{1:D2}:{2:D2} 后重置", remaining.Hours, remaining.Minutes, remaining.Seconds);
        }

        private static string FormatPaceSummary(UsageWindowSnapshot value)
        {
            if (value == null) return string.Empty;
            decimal remaining = ResolveRemainingExact(value);
            if (remaining <= 0m) return "额度已耗尽";
            if (value.UsedPercent <= 0 && remaining >= 100m) return "尚未产生用量";
            UsageProjectionSnapshot projection = DisplayFormatting.ProjectUsage(value, DateTime.UtcNow);
            if (!projection.CanProject) return "正在积累节奏";
            if (projection.PredictedRunoutUtc.HasValue)
                return DisplayFormatting.FormatRunout(value);
            return DisplayFormatting.FormatPace(value);
        }

        public void RefreshCountdown()
        {
            UpdateAccessibility();
            Invalidate();
        }

        private void UpdateAccessibility()
        {
            if (window == null)
            {
                AccessibleName = WindowLabel + "，暂无额度数据";
                AccessibleDescription = "暂无额度数据";
                return;
            }
            string resetText = FormatResetText(DateTime.UtcNow);
            string percentText = FormatRemainingPercent(window);
            AccessibleName = WindowLabel + "，剩余 " + percentText;
            AccessibleDescription = "剩余 " + percentText + "，" + resetText;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle, IsRingOnlyClip(e.ClipRectangle));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            bool ringOnly = IsRingOnlyClip(e.ClipRectangle);
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            int width = UiDrawing.LogicalWidth(this);
            int height = UiDrawing.LogicalHeight(this);
            if (width < 20 || height < 20)
            {
                graphics.Restore(state);
                return;
            }

            bool animate = UiMotion.ShouldAnimate(this);
            float cardHighlight = animate ? hoverBlend.Value : (hovered ? 1f : 0f);
            decimal exactRemaining = ResolveRemainingExact(window);
            float displayedPercent = window == null ? 0f
                : animate ? Math.Max(0f, Math.Min(100f, ringPercent.Value))
                : (float)exactRemaining;
            bool animatingRing = animate && (!ringPercent.IsSettled || staggerDelayMs > 0);

            if (!ringOnly)
                UiDrawing.DrawAppleCard(graphics, new Rectangle(0, 0, width - 1, height - 2), 15, cardHighlight);

            UsageProjectionSnapshot projection = window == null
                ? null
                : DisplayFormatting.ProjectUsage(window, DateTime.UtcNow);

            Color startColor;
            Color endColor;
            ResolveGradient(window, out startColor, out endColor);

            bool wide = width >= 300;
            int ringSize = wide ? 86 : 62;
            int ringX = wide ? 20 : 7;
            int ringY = (height - 2 - ringSize) / 2;
            DrawRingArc(graphics, new RectangleF(ringX, ringY, ringSize, ringSize), startColor, endColor, projection, exactRemaining, displayedPercent);
            graphics.Restore(state);

            DrawRingLabels(graphics, new Rectangle(ringX, ringY, ringSize, ringSize), animatingRing ? (float?)displayedPercent : null);
            if (!ringOnly)
                DrawTelemetry(graphics, ringX + ringSize + (wide ? 20 : 7), width - 4, height - 2, wide);
        }

        private static void ResolveGradient(UsageWindowSnapshot value, out Color start, out Color end)
        {
            if (value == null)
            {
                start = end = UiColors.Muted;
                return;
            }
            decimal remaining = ResolveRemainingExact(value);
            if (remaining <= 10m)
            {
                start = UiColors.Warning;
                end = UiColors.Danger;
                return;
            }
            if (remaining <= 25m)
            {
                start = UiColors.Warning;
                end = Color.FromArgb(245, 118, 28);
                return;
            }
            if (value.Key == "secondary")
            {
                start = UiColors.WeeklyIndigo;
                end = UiColors.WeeklyQuota;
                return;
            }
            start = UiColors.AccentCyan;
            end = UiColors.Accent;
        }

        private void DrawRingArc(
            Graphics graphics,
            RectangleF bounds,
            Color startColor,
            Color endColor,
            UsageProjectionSnapshot projection,
            decimal actualRemaining,
            float displayedPercent)
        {
            float stroke = bounds.Width >= 76f ? 6.8f : 6.2f;
            RectangleF arcBounds = RectangleF.Inflate(bounds, -stroke / 2f - 1f, -stroke / 2f - 1f);
            using (Pen track = new Pen(UiColors.Track, stroke))
                graphics.DrawEllipse(track, arcBounds);

            if (window != null && actualRemaining > 0m && displayedPercent > 0f)
            {
                float sweep = Math.Max(0.5f, 360f * Math.Min(100f, displayedPercent) / 100f);
                using (LinearGradientBrush gradient = new LinearGradientBrush(bounds, startColor, endColor, 45f))
                using (Pen arcPen = new Pen(gradient, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    graphics.DrawArc(arcPen, arcBounds, -90f, sweep);
            }

            if (projection != null && projection.ExpectedUsedPercent > 0 && projection.ExpectedUsedPercent < 100)
            {
                int expectedRemaining = 100 - projection.ExpectedUsedPercent;
                double radians = (-90d + expectedRemaining * 3.6d) * Math.PI / 180d;
                float cx = arcBounds.Left + arcBounds.Width / 2f;
                float cy = arcBounds.Top + arcBounds.Height / 2f;
                float rx = arcBounds.Width / 2f;
                float ry = arcBounds.Height / 2f;
                float mx = cx + (float)(rx * Math.Cos(radians));
                float my = cy + (float)(ry * Math.Sin(radians));
                using (SolidBrush halo = new SolidBrush(UiColors.Surface))
                using (SolidBrush dot = new SolidBrush(UiColors.Secondary))
                {
                    graphics.FillEllipse(halo, mx - 4.4f, my - 4.4f, 8.8f, 8.8f);
                    graphics.FillEllipse(dot, mx - 2.3f, my - 2.3f, 4.6f, 4.6f);
                }
            }
        }

        private void DrawRingLabels(Graphics graphics, Rectangle bounds, float? animatedPercent)
        {
            string valueText;
            if (window == null)
            {
                valueText = "—";
            }
            else if (animatedPercent.HasValue)
            {
                float clamped = Math.Max(0f, Math.Min(100f, animatedPercent.Value));
                valueText = clamped > 0f && clamped < 1f
                    ? "<1%"
                    : ((int)Math.Round(clamped)).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
            }
            else
            {
                valueText = FormatRemainingPercent(window);
            }
            Color numberColor = window != null && ResolveRemainingExact(window) <= 10m ? UiColors.Danger : UiColors.Text;
            bool wide = bounds.Width >= 76;
            bool compactText = valueText.Length >= 4 || valueText == "<1%";
            float numberSize = wide
                ? (compactText ? 15.2f : 18.2f)
                : (compactText ? 11.8f : 14.5f);
            TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            UiDrawing.DrawCrispText(this, graphics, valueText, "Segoe UI", numberSize, FontStyle.Bold,
                window == null ? UiColors.Muted : numberColor, bounds, center);
        }

        private void DrawTelemetry(Graphics graphics, int left, int right, int height, bool wide)
        {
            int width = Math.Max(1, right - left);
            TextFormatFlags leftFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            float titleSize = wide ? 11.2f : 10.2f;
            float detailSize = wide ? 9.4f : 8.6f;
            float paceSize = wide ? 9.4f : 8.4f;

            if (window == null)
            {
                UiDrawing.DrawCrispText(this, graphics, DisplayWindowLabel, "Microsoft YaHei UI", titleSize, FontStyle.Bold,
                    UiColors.Text, new Rectangle(left, 34, width, 22), leftFlags);
                UiDrawing.DrawCrispText(this, graphics, "暂无额度数据", "Microsoft YaHei UI", detailSize, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(left, 60, width, 20), leftFlags);
                return;
            }

            DateTime nowUtc = DateTime.UtcNow;
            bool expiredSync = IsExpiredReset(nowUtc);
            decimal remainingExact = ResolveRemainingExact(window);
            string resetText = FormatResetText(nowUtc);
            string expiredHint = string.IsNullOrEmpty(ExpiredSyncHint) ? "等待状态栏下次同步" : ExpiredSyncHint;
            string paceText = expiredSync ? expiredHint : FormatPaceSummary(window);

            bool exhausting = !expiredSync && (remainingExact <= 0m || paceText.IndexOf("耗尽", StringComparison.Ordinal) >= 0);
            bool faster = !expiredSync && paceText.IndexOf("快", StringComparison.Ordinal) >= 0;
            bool slower = !expiredSync && paceText.IndexOf("慢", StringComparison.Ordinal) >= 0;

            Color countdownColor = expiredSync ? UiColors.Warning
                : remainingExact <= 25m && window.ResetsAtUtc.HasValue ? UiColors.Warning
                : UiColors.Secondary;
            Color paceColor = expiredSync ? UiColors.Muted
                : remainingExact <= 10m ? UiColors.Danger
                : exhausting || faster ? UiColors.Warning
                : slower ? UiColors.Success : UiColors.Muted;
            FontStyle paceStyle = !expiredSync && (exhausting || faster || slower || remainingExact <= 10m)
                ? FontStyle.Bold : FontStyle.Regular;

            int titleY = wide ? 20 : 20;
            int resetY = wide ? 50 : 49;
            int paceY = wide ? 77 : 75;
            int titleH = wide ? 26 : 24;
            int lineH = wide ? 24 : 22;

            UiDrawing.DrawCrispText(this, graphics, DisplayWindowLabel, "Microsoft YaHei UI", titleSize, FontStyle.Bold,
                UiColors.Text, new Rectangle(left, titleY, width, titleH), leftFlags);
            UiDrawing.DrawCrispText(this, graphics, resetText, "Microsoft YaHei UI", detailSize,
                expiredSync ? FontStyle.Bold : FontStyle.Regular,
                countdownColor, new Rectangle(left, resetY, width, lineH), leftFlags);
            UiDrawing.DrawCrispText(this, graphics, paceText, "Microsoft YaHei UI", paceSize, paceStyle,
                paceColor, new Rectangle(left, paceY, width, lineH), leftFlags);
        }
    }
}
