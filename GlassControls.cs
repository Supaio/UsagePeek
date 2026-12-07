using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace UsagePeek
{
    internal static class GlassFormatting
    {
        public static string FormatMoney(decimal usdAmount, CurrencyDisplayState cur, string prefix = "")
        {
            if (cur != null && cur.ShowCny && cur.UsdToCnyRate.HasValue)
                return prefix + "CNY " + (usdAmount * cur.UsdToCnyRate.Value).ToString("N2", CultureInfo.InvariantCulture);
            return prefix + "USD " + usdAmount.ToString("N2", CultureInfo.InvariantCulture);
        }

        public static string FormatResetShort(DateTime? resetsAtUtc, DateTime nowUtc, bool pendingSyncOnExpiry)
        {
            if (!resetsAtUtc.HasValue) return "—";
            TimeSpan span = resetsAtUtc.Value - nowUtc;
            if (span <= TimeSpan.Zero) return pendingSyncOnExpiry ? "已到点 · 待同步" : "即将重置";
            long totalSeconds = (long)Math.Floor(span.TotalSeconds);
            long totalHours = totalSeconds / 3600;
            long minutes = (totalSeconds % 3600) / 60;
            long seconds = totalSeconds % 60;
            if (totalHours >= 24)
            {
                long days = totalHours / 24;
                long hours = totalHours % 24;
                return string.Format(CultureInfo.InvariantCulture, "{0:00}天{1:00}:{2:00}:{3:00}后重置", days, hours, minutes, seconds);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}后重置", totalHours, minutes, seconds);
        }

        public static string FormatUsedPercentComplement(UsageWindowSnapshot value)
        {
            if (value == null) return "—";
            decimal exact = UsageCardControl.ResolveRemainingExact(value);
            if (exact <= 0m) return "100%";
            if (exact < 1m) return ">99%";
            int displayedRemaining = (int)Math.Round(exact, 0, MidpointRounding.AwayFromZero);
            int used = Math.Max(0, Math.Min(100, 100 - displayedRemaining));
            return used.ToString("0", CultureInfo.InvariantCulture) + "%";
        }

        public static void ResolveQuotaBarPalette(decimal? remainingPercent, bool weekly, out Color start, out Color end, out Color glow)
        {
            if (!remainingPercent.HasValue)
            {
                start = end = UiColors.Muted;
                glow = Color.Transparent;
                return;
            }
            decimal rem = Math.Max(0m, Math.Min(100m, remainingPercent.Value));
            if (rem <= 10m)
            {
                start = Color.FromArgb(245, 72, 62);
                end = Color.FromArgb(255, 118, 92);
                glow = Color.FromArgb(68, 255, 76, 66);
                return;
            }
            if (rem <= 25m)
            {
                start = Color.FromArgb(236, 152, 16);
                end = Color.FromArgb(255, 206, 54);
                glow = Color.FromArgb(64, 255, 184, 24);
                return;
            }
            if (weekly)
            {
                start = UiColors.GlassNeonGreenStart;
                end = UiColors.GlassNeonGreenEnd;
                glow = UiColors.GlassNeonGreenGlow;
                return;
            }
            start = Color.FromArgb(20, 198, 134);
            end = Color.FromArgb(64, 240, 178);
            glow = Color.FromArgb(62, 32, 218, 148);
        }

        public static void DrawChevron(Graphics g, float cx, float cy, bool up, Color color)
        {
            const float hw = 3.0f;
            const float hh = 1.6f;
            using (Pen pen = new Pen(color, 1.35f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                PointF[] pts = up
                    ? new[] { new PointF(cx - hw, cy + hh), new PointF(cx, cy - hh), new PointF(cx + hw, cy + hh) }
                    : new[] { new PointF(cx - hw, cy - hh), new PointF(cx, cy + hh), new PointF(cx + hw, cy - hh) };
                g.DrawLines(pen, pts);
            }
        }
    }

    internal sealed class GlassQuotaHeroCard : Control
    {
        private UsageSnapshot snapshot;
        private SpringFloat primaryFill = new SpringFloat(0f, 320f, 30f, 0.002f);
        private SpringFloat secondaryFill = new SpringFloat(0f, 320f, 30f, 0.002f);
        private SpringFloat hoverBlend = new SpringFloat(0f, 380f, 34f, 0.01f);
        private bool hovered;
        private bool initialized;

        public bool ShowPendingSyncOnExpiry { get; set; }

        public GlassQuotaHeroCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);
            BackColor = UiColors.Background;
            AccessibleRole = AccessibleRole.Grouping;
            AccessibleName = "额度与 Token 概览";
        }

#if USAGEPEEK_QA
        internal float PrimaryPercentForTesting
        {
            get { return snapshot != null && snapshot.Primary != null ? (float)UsageCardControl.ResolveRemainingExact(snapshot.Primary) : 0f; }
        }

        internal float SecondaryPercentForTesting
        {
            get { return snapshot != null && snapshot.Secondary != null ? (float)UsageCardControl.ResolveRemainingExact(snapshot.Secondary) : 0f; }
        }
#endif

        public void SetSnapshot(UsageSnapshot value)
        {
            snapshot = value;
            float pTarget = value != null && value.Primary != null
                ? (float)(UsageCardControl.ResolveRemainingExact(value.Primary) / 100m) : 0f;
            float sTarget = value != null && value.Secondary != null
                ? (float)(UsageCardControl.ResolveRemainingExact(value.Secondary) / 100m) : 0f;
            if (UiMotion.ShouldAnimate(this) && value != null)
            {
                if (!initialized)
                {
                    initialized = true;
                    primaryFill.Snap(0f);
                    secondaryFill.Snap(0f);
                }
                primaryFill.Target = pTarget;
                secondaryFill.Target = sTarget;
                UiMotionHub.Register(this, this, StepMotion);
            }
            else
            {
                initialized = value != null;
                primaryFill.Snap(pTarget);
                secondaryFill.Snap(sTarget);
            }
            UpdateAccessibility();
            Invalidate();
        }

        public void ReplayEntrance()
        {
            if (!UiMotion.ShouldAnimate(this) || snapshot == null)
            {
                Invalidate();
                return;
            }
            float pTarget = snapshot.Primary != null
                ? (float)(UsageCardControl.ResolveRemainingExact(snapshot.Primary) / 100m) : 0f;
            float sTarget = snapshot.Secondary != null
                ? (float)(UsageCardControl.ResolveRemainingExact(snapshot.Secondary) / 100m) : 0f;
            initialized = true;
            primaryFill.Snap(0f);
            secondaryFill.Snap(0f);
            primaryFill.Target = pTarget;
            secondaryFill.Target = sTarget;
            UiMotionHub.Register(this, this, StepMotion);
            Invalidate();
        }

        private bool StepMotion(float dt)
        {
            if (IsDisposed || Disposing || !UiMotion.ShouldAnimate(this)) return false;
            bool moving = hoverBlend.Step(dt) | primaryFill.Step(dt) | secondaryFill.Step(dt);
            Invalidate();
            return moving;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            if (UiMotion.ShouldAnimate(this))
            {
                hoverBlend.Target = 1f;
                UiMotionHub.Register(this, this, StepMotion);
            }
            else { hoverBlend.Snap(1f); Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            if (UiMotion.ShouldAnimate(this))
            {
                hoverBlend.Target = 0f;
                UiMotionHub.Register(this, this, StepMotion);
            }
            else { hoverBlend.Snap(0f); Invalidate(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) UiMotionHub.Unregister(this);
            base.Dispose(disposing);
        }

        private void UpdateAccessibility()
        {
            if (snapshot == null || (snapshot.Primary == null && snapshot.Secondary == null))
            {
                AccessibleDescription = "暂无额度数据";
                return;
            }
            DateTime nowUtc = DateTime.UtcNow;
            string parts = string.Empty;
            if (snapshot.Primary != null)
                parts += "5 小时剩余 " + UsageCardControl.FormatRemainingPercent(snapshot.Primary) + "，" +
                    GlassFormatting.FormatResetShort(snapshot.Primary.ResetsAtUtc, nowUtc, ShowPendingSyncOnExpiry) + "；";
            if (snapshot.Secondary != null)
                parts += "每周剩余 " + UsageCardControl.FormatRemainingPercent(snapshot.Secondary) + "，" +
                    GlassFormatting.FormatResetShort(snapshot.Secondary.ResetsAtUtc, nowUtc, ShowPendingSyncOnExpiry) + "；";
            AccessibleDescription = parts;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int w = UiDrawing.LogicalWidth(this);
            int h = UiDrawing.LogicalHeight(this);
            if (w < 40 || h < 40)
            {
                g.Restore(state);
                return;
            }

            bool animate = UiMotion.ShouldAnimate(this);
            float hl = animate ? hoverBlend.Value : (hovered ? 1f : 0f);
            UiDrawing.DrawGlassCard(g, new RectangleF(0.5f, 0.5f, w - 1.5f, h - 1.5f), 16f, hl);

            int pad = 16;
            int innerW = w - pad * 2;
            DateTime nowUtc = DateTime.UtcNow;
            bool hasPrimary = snapshot != null && snapshot.Primary != null;
            bool hasSecondary = snapshot != null && snapshot.Secondary != null;
            bool dualWindow = hasPrimary && hasSecondary;

            if (dualWindow)
            {
                float pFrac = animate ? primaryFill.Value : (float)(UsageCardControl.ResolveRemainingExact(snapshot.Primary) / 100m);
                float sFrac = animate ? secondaryFill.Value : (float)(UsageCardControl.ResolveRemainingExact(snapshot.Secondary) / 100m);
                DrawCompactBar(g, pad, 14, innerW, snapshot.Primary, pFrac, false);
                DrawCompactBar(g, pad, 63, innerW, snapshot.Secondary, sFrac, true);
            }
            else
            {
                UsageWindowSnapshot hero = hasSecondary ? snapshot.Secondary : hasPrimary ? snapshot.Primary : null;
                float frac = hero == null ? 0f
                    : animate ? (hasSecondary ? secondaryFill.Value : primaryFill.Value)
                    : (float)(UsageCardControl.ResolveRemainingExact(hero) / 100m);
                DrawHeroSingleBar(g, pad, 14, innerW, hero, frac);
            }

            int dividerY = 114;
            using (Pen div = new Pen(UiTheme.IsDark
                ? Color.FromArgb(28, 255, 255, 255)
                : Color.FromArgb(26, 15, 23, 42), 1f))
                g.DrawLine(div, pad, dividerY, w - pad, dividerY);

            g.Restore(state);

            TextFormatFlags left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            TextFormatFlags right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

            if (dualWindow)
            {
                DrawCompactBarText(g, pad, 14, innerW, "5 小时额度", snapshot.Primary, nowUtc, left, right);
                DrawCompactBarText(g, pad, 63, innerW, "每周额度", snapshot.Secondary, nowUtc, left, right);
            }
            else
            {
                UsageWindowSnapshot hero = hasSecondary ? snapshot.Secondary : hasPrimary ? snapshot.Primary : null;
                string title = hero == null ? "每周额度" : (hero.WindowDurationMinutes > 0 && hero.WindowDurationMinutes <= 360 ? "5 小时额度" : "每周额度");
                DrawHeroSingleBarText(g, pad, 14, innerW, title, hero, nowUtc, left, right);
            }

            long? todayTokens = ResolveTodayTokens(snapshot);
            long? monthTokens = snapshot != null && snapshot.LocalTokenUsage != null && snapshot.LocalTokenUsage.Last30Days != null && snapshot.LocalTokenUsage.Last30Days.HasData
                ? (long?)snapshot.LocalTokenUsage.Last30Days.TotalTokens : null;
            long? lifeTokens = ResolveLifetimeTokens(snapshot);

            int col1 = 114;
            int col2 = 104;
            int col3 = Math.Max(68, innerW - col1 - col2);
            int kpiLabelY = dividerY + 9;
            int kpiValY = dividerY + 31;
            DrawKpi(g, pad, kpiLabelY, kpiValY, col1, "最近一天 Tokens", FormatKpiTokens(todayTokens), left);
            DrawKpi(g, pad + col1, kpiLabelY, kpiValY, col2, "30 天 Tokens", FormatKpiTokens(monthTokens), left);
            DrawKpi(g, pad + col1 + col2, kpiLabelY, kpiValY, col3, "累计 Tokens", FormatKpiTokens(lifeTokens), left);
        }

        private void DrawHeroSingleBar(Graphics g, int x, int y, int w, UsageWindowSnapshot win, float frac)
        {
            Color start, end, glow;
            bool weekly = win == null || win.Key == "secondary" || (win.WindowDurationMinutes.HasValue && win.WindowDurationMinutes.Value > 360);
            decimal? rem = win == null ? (decimal?)null : UsageCardControl.ResolveRemainingExact(win);
            GlassFormatting.ResolveQuotaBarPalette(rem, weekly, out start, out end, out glow);
            UiDrawing.DrawGlowingProgressBar(g, new RectangleF(x, y + 73f, w, 10f), frac, start, end, glow);
        }

        private void DrawHeroSingleBarText(Graphics g, int x, int y, int w, string title, UsageWindowSnapshot win, DateTime nowUtc,
            TextFormatFlags left, TextFormatFlags right)
        {
            UiDrawing.DrawCrispText(this, g, title, "Microsoft YaHei UI", 10.2f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(x, y, w / 2 - 20, 22), left);
            string resetText = GlassFormatting.FormatResetShort(win == null ? (DateTime?)null : win.ResetsAtUtc, nowUtc, ShowPendingSyncOnExpiry);
            UiDrawing.DrawCrispText(this, g, resetText, "Microsoft YaHei UI", 10.6f, FontStyle.Regular,
                UiColors.Secondary, new Rectangle(x + w / 2 - 48, y, w / 2 + 48, 22), right);

            string pct = win == null ? "—" : UsageCardControl.FormatRemainingPercent(win);
            UiDrawing.DrawCrispText(this, g, pct, "Segoe UI", 26.0f, FontStyle.Bold,
                UiColors.Text, new Rectangle(x - 1, y + 22, 112, 44), left);
            Size pctSize = UiDrawing.MeasureCrispText(pct, "Segoe UI", 26.0f, FontStyle.Bold);
            if (win != null)
            {
                UiDrawing.DrawCrispText(this, g, "剩余", "Microsoft YaHei UI", 10.0f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(x + Math.Min(96, pctSize.Width + 2), y + 40, 48, 22), left);
                string usedText = "已使用 " + GlassFormatting.FormatUsedPercentComplement(win);
                UiDrawing.DrawCrispText(this, g, usedText, "Microsoft YaHei UI", 9.6f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(x + w - 120, y + 40, 120, 22), right);
            }
        }

        private void DrawCompactBar(Graphics g, int x, int y, int w, UsageWindowSnapshot win, float frac, bool weekly)
        {
            Color start, end, glow;
            decimal? rem = win == null ? (decimal?)null : UsageCardControl.ResolveRemainingExact(win);
            GlassFormatting.ResolveQuotaBarPalette(rem, weekly, out start, out end, out glow);
            UiDrawing.DrawGlowingProgressBar(g, new RectangleF(x, y + 29f, w, 8.5f), frac, start, end, glow);
        }

        private void DrawCompactBarText(Graphics g, int x, int y, int w, string title, UsageWindowSnapshot win, DateTime nowUtc,
            TextFormatFlags left, TextFormatFlags right)
        {
            string pct = win == null ? "—" : UsageCardControl.FormatRemainingPercent(win);
            UiDrawing.DrawCrispText(this, g, title, "Microsoft YaHei UI", 9.8f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(x, y, 74, 22), left);
            UiDrawing.DrawCrispText(this, g, pct, "Segoe UI", 13.0f, FontStyle.Bold,
                UiColors.Text, new Rectangle(x + 75, y - 1, 52, 24), left);
            Size pctSize = UiDrawing.MeasureCrispText(pct, "Segoe UI", 13.0f, FontStyle.Bold);
            if (win != null)
            {
                UiDrawing.DrawCrispText(this, g, "剩余", "Microsoft YaHei UI", 9.2f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(x + 75 + Math.Min(48, pctSize.Width + 2), y + 1, 32, 21), left);
            }
            string resetText = GlassFormatting.FormatResetShort(win == null ? (DateTime?)null : win.ResetsAtUtc, nowUtc, ShowPendingSyncOnExpiry);
            UiDrawing.DrawCrispText(this, g, resetText, "Microsoft YaHei UI", 10.2f, FontStyle.Regular,
                UiColors.Secondary, new Rectangle(x + w - 174, y, 174, 22), right);
        }

        private void DrawKpi(Graphics g, int x, int labelY, int valueY, int w, string label, string value, TextFormatFlags left)
        {
            UiDrawing.DrawCrispText(this, g, label, "Microsoft YaHei UI", 9.2f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(x, labelY, w - 4, 21), left);
            UiDrawing.DrawCrispText(this, g, value, "Segoe UI", 16.5f, FontStyle.Bold,
                UiColors.Text, new Rectangle(x, valueY, w - 4, 30), left);
        }

        private static long? ResolveTodayTokens(UsageSnapshot s)
        {
            if (s == null) return null;
            if (s.AccountTokenUsage != null && s.AccountTokenUsage.DailyTokens != null)
            {
                long today;
                string key = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (s.AccountTokenUsage.DailyTokens.TryGetValue(key, out today) && today >= 0) return today;
            }
            if (s.LocalTokenUsage != null && s.LocalTokenUsage.Today != null && s.LocalTokenUsage.Today.HasData)
                return s.LocalTokenUsage.Today.TotalTokens;
            return null;
        }

        private static long? ResolveLifetimeTokens(UsageSnapshot s)
        {
            if (s == null) return null;
            if (s.AccountTokenUsage != null && s.AccountTokenUsage.LifetimeTokens.HasValue)
                return s.AccountTokenUsage.LifetimeTokens.Value;
            if (s.LocalTokenUsage != null && s.LocalTokenUsage.Lifetime != null && s.LocalTokenUsage.Lifetime.HasData)
                return s.LocalTokenUsage.Lifetime.TotalTokens;
            return null;
        }

        private static string FormatKpiTokens(long? tokens)
        {
            return tokens.HasValue ? DisplayFormatting.FormatTokens(tokens.Value) : "—";
        }
    }

    internal sealed class GlassAntigravityHeroCard : Control
    {
        private SourceQuotaWindow gemini5h;
        private SourceQuotaWindow gemini7d;
        private SourceQuotaWindow claude5h;
        private SourceQuotaWindow claude7d;
        private LocalTokenUsageSnapshot localUsage;
        private AntigravityQuotaGroup selectedGroup = AntigravityQuotaGroup.Gemini;
        private SpringFloat hoverBlend = new SpringFloat(0f, 380f, 34f, 0.01f);
        private bool hovered;

        public event EventHandler<AntigravityQuotaGroup> GroupSelected;

        public AntigravityQuotaGroup SelectedGroup
        {
            get { return selectedGroup; }
            set
            {
                if (selectedGroup == value) return;
                selectedGroup = value;
                Invalidate();
            }
        }

        public GlassAntigravityHeroCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);
            BackColor = UiColors.Background;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.Grouping;
            AccessibleName = "Antigravity 双模型组额度与 Token 概览";
            UpdateAccessibility();
        }

        public void SetData(SourceQuotaWindow g5h, SourceQuotaWindow g7d, SourceQuotaWindow c5h, SourceQuotaWindow c7d, LocalTokenUsageSnapshot usage)
        {
            gemini5h = g5h;
            gemini7d = g7d;
            claude5h = c5h;
            claude7d = c7d;
            localUsage = usage;
            UpdateAccessibility();
            Invalidate();
        }

        public void SetLocalUsage(LocalTokenUsageSnapshot usage)
        {
            localUsage = usage;
            Invalidate();
        }

        private void UpdateAccessibility()
        {
            DateTime nowUtc = DateTime.UtcNow;
            AccessibleDescription =
                "Gemini 5h " + AntigravityQuotaGroupCard.FormatPercent(gemini5h) + " " + AntigravityQuotaGroupCard.FormatCountdown(gemini5h, nowUtc) +
                " 7d " + AntigravityQuotaGroupCard.FormatPercent(gemini7d) + " " + AntigravityQuotaGroupCard.FormatCountdown(gemini7d, nowUtc) +
                "；Claude/GPT 5h " + AntigravityQuotaGroupCard.FormatPercent(claude5h) + " " + AntigravityQuotaGroupCard.FormatCountdown(claude5h, nowUtc) +
                " 7d " + AntigravityQuotaGroupCard.FormatPercent(claude7d) + " " + AntigravityQuotaGroupCard.FormatCountdown(claude7d, nowUtc);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            DpiAwareForm form = FindForm() as DpiAwareForm;
            float scale = form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
            float lx = e.X / scale;
            float ly = e.Y / scale;
            if (ly > 114f) return;
            int w = UiDrawing.LogicalWidth(this);
            AntigravityQuotaGroup next = lx < w * 0.5f ? AntigravityQuotaGroup.Gemini : AntigravityQuotaGroup.ClaudeGpt;
            selectedGroup = next;
            Invalidate();
            EventHandler<AntigravityQuotaGroup> handler = GroupSelected;
            if (handler != null) handler(this, next);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            if (UiMotion.ShouldAnimate(this)) { hoverBlend.Target = 1f; UiMotionHub.Register(this, this, StepMotion); }
            else { hoverBlend.Snap(1f); Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            if (UiMotion.ShouldAnimate(this)) { hoverBlend.Target = 0f; UiMotionHub.Register(this, this, StepMotion); }
            else { hoverBlend.Snap(0f); Invalidate(); }
        }

        private bool StepMotion(float dt)
        {
            if (IsDisposed || Disposing || !UiMotion.ShouldAnimate(this)) return false;
            bool moving = hoverBlend.Step(dt);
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
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int w = UiDrawing.LogicalWidth(this);
            int h = UiDrawing.LogicalHeight(this);
            if (w < 60 || h < 60) { g.Restore(state); return; }

            float hl = UiMotion.ShouldAnimate(this) ? hoverBlend.Value : (hovered ? 1f : 0f);
            UiDrawing.DrawGlassCard(g, new RectangleF(0.5f, 0.5f, w - 1.5f, h - 1.5f), 16f, hl);

            int pad = 11;
            int dividerY = 114;
            int midX = w / 2;

            // Subtle selection pill behind active model group header
            RectangleF activePill = selectedGroup == AntigravityQuotaGroup.Gemini
                ? new RectangleF(pad - 2, 9, midX - pad - 3, 22)
                : new RectangleF(midX + 4, 9, w - pad - midX - 2, 22);
            using (GraphicsPath ap = UiDrawing.RoundedRectangleF(activePill, 11f))
            using (SolidBrush ab = new SolidBrush(UiTheme.IsDark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(115, 255, 255, 255)))
                g.FillPath(ab, ap);

            using (SolidBrush gDot = new SolidBrush(UiColors.Accent))
                g.FillEllipse(gDot, pad + 3, 16.5f, 7f, 7f);
            using (SolidBrush cDot = new SolidBrush(UiColors.WeeklyQuota))
                g.FillEllipse(cDot, midX + 9, 16.5f, 7f, 7f);

            using (Pen vDiv = new Pen(UiTheme.IsDark ? Color.FromArgb(24, 255, 255, 255) : Color.FromArgb(24, 15, 23, 42), 1f))
            {
                g.DrawLine(vDiv, midX, 12, midX, dividerY - 8);
                g.DrawLine(vDiv, pad, dividerY, w - pad, dividerY);
            }

            int colW = midX - pad - 5;
            DrawGroupBars(g, pad, colW, gemini5h, gemini7d);
            DrawGroupBars(g, midX + 6, w - midX - pad - 6, claude5h, claude7d);

            g.Restore(state);

            TextFormatFlags left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            TextFormatFlags right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

            UiDrawing.DrawCrispText(this, g, "Gemini", "Segoe UI", 9.8f, FontStyle.Bold,
                selectedGroup == AntigravityQuotaGroup.Gemini ? UiColors.Text : UiColors.Secondary,
                new Rectangle(pad + 14, 10, colW - 14, 20), left);
            UiDrawing.DrawCrispText(this, g, "Claude / GPT", "Segoe UI", 9.8f, FontStyle.Bold,
                selectedGroup == AntigravityQuotaGroup.ClaudeGpt ? UiColors.Text : UiColors.Secondary,
                new Rectangle(midX + 20, 10, w - midX - pad - 20, 20), left);

            DateTime nowUtc = DateTime.UtcNow;
            DrawGroupText(g, pad, colW, gemini5h, gemini7d, nowUtc, left, right);
            DrawGroupText(g, midX + 6, w - midX - pad - 6, claude5h, claude7d, nowUtc, left, right);

            // Bottom 3-column Token KPIs
            int innerW = w - pad * 2;
            long? todayT = localUsage != null && localUsage.Today != null && localUsage.Today.HasData ? (long?)localUsage.Today.TotalTokens : null;
            long? monthT = localUsage != null && localUsage.Last30Days != null && localUsage.Last30Days.HasData ? (long?)localUsage.Last30Days.TotalTokens : null;
            long? lifeT = localUsage != null && localUsage.Lifetime != null && localUsage.Lifetime.HasData ? (long?)localUsage.Lifetime.TotalTokens : null;

            int c1 = 114;
            int c2 = 104;
            int c3 = Math.Max(68, innerW - c1 - c2);
            DrawKpi(g, pad, dividerY + 9, dividerY + 31, c1, "最近一天 Tokens", todayT.HasValue ? DisplayFormatting.FormatTokens(todayT.Value) : "—", left);
            DrawKpi(g, pad + c1, dividerY + 9, dividerY + 31, c2, "30 天 Tokens", monthT.HasValue ? DisplayFormatting.FormatTokens(monthT.Value) : "—", left);
            DrawKpi(g, pad + c1 + c2, dividerY + 9, dividerY + 31, c3, "累计 Tokens", lifeT.HasValue ? DisplayFormatting.FormatTokens(lifeT.Value) : "—", left);
        }

        private static void DrawGroupBars(Graphics g, int x, int w, SourceQuotaWindow w5h, SourceQuotaWindow w7d)
        {
            DrawSmallWindowBar(g, x, 58f, w, w5h, false);
            DrawSmallWindowBar(g, x, 96f, w, w7d, true);
        }

        private static void DrawSmallWindowBar(Graphics g, int x, float y, int w, SourceQuotaWindow win, bool weekly)
        {
            Color s, e, glow;
            decimal? rem = win == null ? null : win.RemainingPercent;
            GlassFormatting.ResolveQuotaBarPalette(rem, weekly, out s, out e, out glow);
            float frac = rem.HasValue ? (float)(Math.Max(0m, Math.Min(100m, rem.Value)) / 100m) : 0f;
            UiDrawing.DrawGlowingProgressBar(g, new RectangleF(x, y, Math.Max(10, w), 6.5f), frac, s, e, glow);
        }

        private void DrawGroupText(Graphics g, int x, int w, SourceQuotaWindow w5h, SourceQuotaWindow w7d, DateTime nowUtc,
            TextFormatFlags left, TextFormatFlags right)
        {
            DrawGroupRowText(g, x, 35, w, "5h", w5h, nowUtc, left, right);
            DrawGroupRowText(g, x, 73, w, "7d", w7d, nowUtc, left, right);
        }

        private void DrawGroupRowText(Graphics g, int x, int y, int w, string label, SourceQuotaWindow win, DateTime nowUtc,
            TextFormatFlags left, TextFormatFlags right)
        {
            string pct = AntigravityQuotaGroupCard.FormatPercent(win);
            UiDrawing.DrawCrispText(this, g, label, "Segoe UI", 8.6f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(x, y, 16, 20), left);
            UiDrawing.DrawCrispText(this, g, pct, "Segoe UI", 9.6f, FontStyle.Bold,
                win != null && win.RemainingPercent.HasValue && win.RemainingPercent.Value <= 10m ? UiColors.Danger : UiColors.Text,
                new Rectangle(x + 16, y - 1, 35, 21), left);
            string cd = FormatCompactAgCountdown(win, nowUtc);
            float cdFontPt = cd.Length >= 13 ? 8.1f : 8.6f;
            UiDrawing.DrawCrispText(this, g, cd, "Microsoft YaHei UI", cdFontPt, FontStyle.Regular,
                UiColors.Secondary, new Rectangle(x + 48, y, Math.Max(10, w - 48), 20), right);
        }

        private static string FormatCompactAgCountdown(SourceQuotaWindow win, DateTime nowUtc)
        {
            if (win == null) return "—";
            TimeSpan? rem = win.GetResetCountdown(nowUtc);
            if (!rem.HasValue) return "—";
            if (rem.Value <= TimeSpan.Zero) return "待同步";
            long totalSeconds = (long)Math.Floor(rem.Value.TotalSeconds);
            long totalHours = totalSeconds / 3600;
            long minutes = (totalSeconds % 3600) / 60;
            long seconds = totalSeconds % 60;
            if (totalHours >= 24)
            {
                long days = totalHours / 24;
                long hours = totalHours % 24;
                return string.Format(CultureInfo.InvariantCulture, "{0:00}天{1:00}:{2:00}:{3:00}后重置", days, hours, minutes, seconds);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}后重置", totalHours, minutes, seconds);
        }

        private void DrawKpi(Graphics g, int x, int labelY, int valueY, int w, string label, string value, TextFormatFlags left)
        {
            UiDrawing.DrawCrispText(this, g, label, "Microsoft YaHei UI", 9.2f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(x, labelY, w - 4, 21), left);
            UiDrawing.DrawCrispText(this, g, value, "Segoe UI", 16.5f, FontStyle.Bold,
                UiColors.Text, new Rectangle(x, valueY, w - 4, 30), left);
        }
    }

    internal sealed class GlassWindowQuotaCard : Control
    {
        private readonly string windowTitle;
        private readonly bool weeklyStyle;
        private UsageWindowSnapshot window;
        private SpringFloat fillSpring = new SpringFloat(0f, 320f, 30f, 0.002f);
        private SpringFloat hoverBlend = new SpringFloat(0f, 380f, 34f, 0.01f);
        private bool hovered;
        private bool initialized;

        public bool ShowPendingSyncOnExpiry { get; set; }
        public string ExpiredSyncHint { get; set; }

#if USAGEPEEK_QA
        internal float DisplayedPercentForTesting
        {
            get { return window == null ? 0f : (float)UsageCardControl.ResolveRemainingExact(window); }
        }
#endif

        public GlassWindowQuotaCard(string title, bool weekly)
        {
            windowTitle = title;
            weeklyStyle = weekly;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);
            BackColor = UiColors.Background;
            AccessibleRole = AccessibleRole.StaticText;
            SetWindow(null);
        }

        public void SetWindow(UsageWindowSnapshot value)
        {
            window = value;
            UpdateAccessibility();
            float target = value == null ? 0f : (float)(UsageCardControl.ResolveRemainingExact(value) / 100m);
            if (UiMotion.ShouldAnimate(this) && value != null)
            {
                if (!initialized)
                {
                    initialized = true;
                    fillSpring.Snap(0f);
                }
                fillSpring.Target = target;
                UiMotionHub.Register(this, this, StepMotion);
            }
            else
            {
                initialized = value != null;
                fillSpring.Snap(target);
            }
            Invalidate();
        }

        public void RefreshCountdown()
        {
            UpdateAccessibility();
            Invalidate();
        }

        public void ReplayEntrance()
        {
            if (!UiMotion.ShouldAnimate(this) || window == null) { Invalidate(); return; }
            initialized = true;
            fillSpring.Snap(0f);
            fillSpring.Target = (float)(UsageCardControl.ResolveRemainingExact(window) / 100m);
            UiMotionHub.Register(this, this, StepMotion);
            Invalidate();
        }

        private void UpdateAccessibility()
        {
            if (window == null)
            {
                AccessibleName = windowTitle + "，暂无额度数据";
                AccessibleDescription = "暂无额度数据";
                return;
            }
            string pct = UsageCardControl.FormatRemainingPercent(window);
            string reset = GlassFormatting.FormatResetShort(window.ResetsAtUtc, DateTime.UtcNow, ShowPendingSyncOnExpiry);
            AccessibleName = windowTitle + "，剩余 " + pct;
            AccessibleDescription = "剩余 " + pct + "，" + reset;
        }

        private bool StepMotion(float dt)
        {
            if (IsDisposed || Disposing || !UiMotion.ShouldAnimate(this)) return false;
            bool moving = hoverBlend.Step(dt) | fillSpring.Step(dt);
            Invalidate();
            return moving;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            if (UiMotion.ShouldAnimate(this)) { hoverBlend.Target = 1f; UiMotionHub.Register(this, this, StepMotion); }
            else { hoverBlend.Snap(1f); Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            if (UiMotion.ShouldAnimate(this)) { hoverBlend.Target = 0f; UiMotionHub.Register(this, this, StepMotion); }
            else { hoverBlend.Snap(0f); Invalidate(); }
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
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int w = UiDrawing.LogicalWidth(this);
            int h = UiDrawing.LogicalHeight(this);
            if (w < 40 || h < 40) { g.Restore(state); return; }

            bool animate = UiMotion.ShouldAnimate(this);
            float hl = animate ? hoverBlend.Value : (hovered ? 1f : 0f);
            UiDrawing.DrawGlassCard(g, new RectangleF(0.5f, 0.5f, w - 1.5f, h - 1.5f), 16f, hl);

            int pad = 16;
            int innerW = w - pad * 2;
            decimal? rem = window == null ? (decimal?)null : UsageCardControl.ResolveRemainingExact(window);
            float frac = window == null ? 0f : (animate ? fillSpring.Value : (float)(rem.Value / 100m));
            Color start, end, glow;
            GlassFormatting.ResolveQuotaBarPalette(rem, weeklyStyle, out start, out end, out glow);
            UiDrawing.DrawGlowingProgressBar(g, new RectangleF(pad, 92f, innerW, 9.5f), frac, start, end, glow);

            using (Pen div = new Pen(UiTheme.IsDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(24, 15, 23, 42), 1f))
                g.DrawLine(div, pad, 114, w - pad, 114);

            g.Restore(state);

            TextFormatFlags left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            TextFormatFlags right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

            UiDrawing.DrawCrispText(this, g, windowTitle, "Microsoft YaHei UI", 10.2f, FontStyle.Bold,
                UiColors.Text, new Rectangle(pad, 14, innerW, 22), left);

            string pct = window == null ? "—" : UsageCardControl.FormatRemainingPercent(window);
            Color numColor = rem.HasValue && rem.Value <= 10m ? UiColors.Danger : UiColors.Text;
            UiDrawing.DrawCrispText(this, g, pct, "Segoe UI", 25.0f, FontStyle.Bold,
                window == null ? UiColors.Muted : numColor, new Rectangle(pad - 1, 38, 116, 44), left);
            Size pctSize = UiDrawing.MeasureCrispText(pct, "Segoe UI", 25.0f, FontStyle.Bold);
            if (window != null)
            {
                UiDrawing.DrawCrispText(this, g, "剩余", "Microsoft YaHei UI", 9.8f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(pad + Math.Min(96, pctSize.Width + 2), 56, 42, 22), left);
                string usedText = "已用 " + GlassFormatting.FormatUsedPercentComplement(window);
                UiDrawing.DrawCrispText(this, g, usedText, "Microsoft YaHei UI", 9.4f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(pad + innerW - 86, 56, 86, 22), right);
            }

            DateTime nowUtc = DateTime.UtcNow;
            bool expired = ShowPendingSyncOnExpiry && window != null && window.ResetsAtUtc.HasValue && window.ResetsAtUtc.Value <= nowUtc;
            string resetText = window == null ? "暂无额度数据"
                : GlassFormatting.FormatResetShort(window.ResetsAtUtc, nowUtc, ShowPendingSyncOnExpiry);
            UiDrawing.DrawCrispText(this, g, resetText, "Microsoft YaHei UI", 10.4f,
                expired ? FontStyle.Bold : FontStyle.Regular,
                expired ? UiColors.Warning : UiColors.Secondary,
                new Rectangle(pad, 119, innerW, 22), left);

            string paceText = FormatPace(window, expired);
            if (!string.IsNullOrEmpty(paceText))
            {
                bool warn = !expired && (paceText.IndexOf("耗尽", StringComparison.Ordinal) >= 0 || paceText.IndexOf("快", StringComparison.Ordinal) >= 0);
                bool slow = !expired && paceText.IndexOf("慢", StringComparison.Ordinal) >= 0;
                Color paceColor = expired ? UiColors.Muted : (rem.HasValue && rem.Value <= 10m) ? UiColors.Danger : warn ? UiColors.Warning : slow ? UiColors.Success : UiColors.Muted;
                UiDrawing.DrawCrispText(this, g, paceText, "Microsoft YaHei UI", 9.6f,
                    warn || slow ? FontStyle.Bold : FontStyle.Regular,
                    paceColor, new Rectangle(pad, 141, innerW, 20), left);
            }
        }

        private string FormatPace(UsageWindowSnapshot value, bool expired)
        {
            if (value == null) return string.Empty;
            if (expired) return string.IsNullOrEmpty(ExpiredSyncHint) ? "等待状态栏下次同步" : ExpiredSyncHint;
            decimal remaining = UsageCardControl.ResolveRemainingExact(value);
            if (remaining <= 0m) return "额度已耗尽";
            if (value.UsedPercent <= 0 && remaining >= 100m) return "尚未产生用量";
            UsageProjectionSnapshot projection = DisplayFormatting.ProjectUsage(value, DateTime.UtcNow);
            if (!projection.CanProject) return "正在积累节奏";
            if (projection.PredictedRunoutUtc.HasValue) return DisplayFormatting.FormatRunout(value);
            return DisplayFormatting.FormatPace(value);
        }
    }

    internal enum CostCardSourceMode
    {
        Codex,
        Antigravity,
        ClaudeCode
    }

    internal sealed class GlassAccountCard : Control
    {
        private string planText = "—";
        private string midLabel = "Credits";
        private string midValue = "0";
        private string bottomLabel = "重置卡";
        private string bottomValue = "0 张";
        private string extraLabel = string.Empty;
        private string extraValue = string.Empty;
        private DateTime? nextResetExpiryUtc;
        private bool expiryDetailExpanded;
        private bool expiryHovered;
        private UsageSnapshot codexSnapshot;
        private SourceQuotaSnapshot claudeQuota;
        private AntigravityCreditsSnapshot agCredits;
        private bool agCreditsLoading;
        private string mode = "codex";
        private AntigravityQuotaGroup agGroup = AntigravityQuotaGroup.Gemini;
        private CurrencyDisplayState currency = new CurrencyDisplayState();
        private bool hovered;
        private SpringFloat hoverBlend = new SpringFloat(0f, 380f, 34f, 0.01f);

        private bool CanToggleExpiryDetail
        {
            get { return nextResetExpiryUtc.HasValue; }
        }

#if USAGEPEEK_QA
        internal bool ExpiryDetailExpandedForTesting { get { return expiryDetailExpanded; } }
        internal bool CanToggleExpiryForTesting { get { return CanToggleExpiryDetail; } }
        internal string ExpiryDisplayTextForTesting { get { return extraValue; } }

        internal void ToggleExpiryDetailForTesting()
        {
            ToggleExpiryDetail();
        }
#endif

        public GlassAccountCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);
            BackColor = UiColors.Background;
            AccessibleRole = AccessibleRole.Grouping;
            AccessibleName = "账户与额度概览";
        }

        public void SetSnapshot(UsageSnapshot value)
        {
            mode = "codex";
            codexSnapshot = value;
            RefreshFields();
            Invalidate();
        }

        public void SetAntigravityData(string plan, AntigravityCreditsSnapshot credits, bool loading, AntigravityQuotaGroup activeGroup)
        {
            mode = "antigravity";
            planText = string.IsNullOrWhiteSpace(plan) ? "—" : plan;
            agCredits = credits;
            agCreditsLoading = loading;
            agGroup = activeGroup;
            RefreshFields();
            Invalidate();
        }

        public void SetClaudeCodeData(UsageSnapshot snapshot, SourceQuotaSnapshot quota)
        {
            mode = "claude";
            codexSnapshot = snapshot;
            claudeQuota = quota;
            RefreshFields();
            Invalidate();
        }

        public void SetCurrency(CurrencyDisplayState value)
        {
            currency = value ?? new CurrencyDisplayState();
            RefreshFields();
            Invalidate();
        }

        private void ToggleExpiryDetail()
        {
            if (!CanToggleExpiryDetail) return;
            expiryDetailExpanded = !expiryDetailExpanded;
            RefreshFields();
            Invalidate();
        }

        private void RefreshFields()
        {
            if (mode == "antigravity")
            {
                nextResetExpiryUtc = null;
                expiryDetailExpanded = false;
                midLabel = "AI Credits";
                midValue = agCreditsLoading ? "读取中…"
                    : agCredits != null
                        ? agCredits.RemainingCredits.ToString("#,##0.##", CultureInfo.InvariantCulture)
                        : "桌面版";
                bottomLabel = "当前分组";
                bottomValue = agGroup == AntigravityQuotaGroup.Gemini ? "Gemini" : "Claude / GPT";
                extraLabel = string.Empty;
                extraValue = string.Empty;
                UpdateInteractionAndAccessibility();
                return;
            }
            if (mode == "claude")
            {
                planText = codexSnapshot == null || string.IsNullOrWhiteSpace(codexSnapshot.PlanType) ? "—" : codexSnapshot.PlanType;
                ClaudeCodeSpendLimit spend = claudeQuota == null ? null : claudeQuota.ClaudeSpendLimit;
                if (spend != null && spend.LimitUsd.HasValue && spend.LimitUsd.Value > 0m && spend.UsedUsd.HasValue)
                {
                    nextResetExpiryUtc = null;
                    expiryDetailExpanded = false;
                    decimal rem = Math.Max(0m, spend.LimitUsd.Value - spend.UsedUsd.Value);
                    midLabel = "支出余量";
                    midValue = GlassFormatting.FormatMoney(rem, currency);
                    bottomLabel = "本月已用";
                    bottomValue = spend.UsedPercent.HasValue
                        ? Math.Round(spend.UsedPercent.Value, 0, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%"
                        : GlassFormatting.FormatMoney(spend.UsedUsd.Value, currency);
                    extraLabel = "月上限";
                    extraValue = GlassFormatting.FormatMoney(spend.LimitUsd.Value, currency);
                    UpdateInteractionAndAccessibility();
                    return;
                }
                RefreshCreditsAndResetFields(codexSnapshot);
                UpdateInteractionAndAccessibility();
                return;
            }
            planText = codexSnapshot == null || string.IsNullOrWhiteSpace(codexSnapshot.PlanType) ? "—" : codexSnapshot.PlanType;
            RefreshCreditsAndResetFields(codexSnapshot);
            UpdateInteractionAndAccessibility();
        }

        private void RefreshCreditsAndResetFields(UsageSnapshot snapshot)
        {
            midLabel = "Credits";
            midValue = FormatCredits(snapshot, currency);
            int resets = snapshot == null ? 0
                : snapshot.RateLimitResetCreditsAvailable.HasValue ? snapshot.RateLimitResetCreditsAvailable.Value
                : snapshot.ResetCredits != null ? snapshot.ResetCredits.Count : 0;
            bottomLabel = "重置卡";
            bottomValue = resets > 0 ? (resets + " 张") : "0 张";
            DateTime? nextExpiry = snapshot == null ? (DateTime?)null : snapshot.GetNextResetCreditExpiryUtc(DateTime.UtcNow);
            nextResetExpiryUtc = nextExpiry;
            if (!nextExpiry.HasValue) expiryDetailExpanded = false;
            if (nextExpiry.HasValue)
            {
                DateTime local = nextExpiry.Value.ToLocalTime();
                extraLabel = "最近到期";
                extraValue = expiryDetailExpanded
                    ? local.ToString("yyyy年M月d日 HH:mm", CultureInfo.CurrentCulture)
                    : local.ToString("MM/dd", CultureInfo.InvariantCulture);
            }
            else if (resets > 0)
            {
                extraLabel = "最近到期";
                extraValue = "未返回";
            }
            else
            {
                extraLabel = string.Empty;
                extraValue = string.Empty;
            }
        }

        private void UpdateInteractionAndAccessibility()
        {
            TabStop = CanToggleExpiryDetail;
            Cursor = CanToggleExpiryDetail ? Cursors.Hand : Cursors.Default;
            if (!CanToggleExpiryDetail) expiryHovered = false;
            string desc = planText + "；" + midLabel + " " + midValue + "；" + bottomLabel + " " + bottomValue;
            if (!string.IsNullOrEmpty(extraLabel) && !string.IsNullOrEmpty(extraValue))
                desc += "；" + extraLabel + " " + extraValue;
            AccessibleDescription = desc;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (CanToggleExpiryDetail)
            {
                ToggleExpiryDetail();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool nextHover = CanToggleExpiryDetail;
            if (expiryHovered != nextHover)
            {
                expiryHovered = nextHover;
                Invalidate();
            }
            Cursor target = CanToggleExpiryDetail ? Cursors.Hand : Cursors.Default;
            if (Cursor != target) Cursor = target;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (CanToggleExpiryDetail && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space))
            {
                e.SuppressKeyPress = true;
                ToggleExpiryDetail();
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

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            if (CanToggleExpiryDetail) expiryHovered = true;
            if (UiMotion.ShouldAnimate(this)) { hoverBlend.Target = 1f; UiMotionHub.Register(this, this, StepMotion); }
            else { hoverBlend.Snap(1f); Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            expiryHovered = false;
            if (UiMotion.ShouldAnimate(this)) { hoverBlend.Target = 0f; UiMotionHub.Register(this, this, StepMotion); }
            else { hoverBlend.Snap(0f); Invalidate(); }
        }

        private bool StepMotion(float dt)
        {
            if (IsDisposed || Disposing || !UiMotion.ShouldAnimate(this)) return false;
            bool moving = hoverBlend.Step(dt);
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
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int w = UiDrawing.LogicalWidth(this);
            int h = UiDrawing.LogicalHeight(this);
            if (w < 40 || h < 40) { g.Restore(state); return; }

            float hl = UiMotion.ShouldAnimate(this) ? hoverBlend.Value : (hovered ? 1f : 0f);
            UiDrawing.DrawGlassCard(g, new RectangleF(0.5f, 0.5f, w - 1.5f, h - 1.5f), 16f, hl);

            int pad = w < 155 ? 12 : 15;
            int dividerY = 78;
            bool dark = UiTheme.IsDark;
            using (Pen div = new Pen(dark
                ? Color.FromArgb(26, 255, 255, 255)
                : Color.FromArgb(24, 15, 23, 42), 1f))
                g.DrawLine(div, pad, dividerY, w - pad, dividerY);

            bool hasExtra = !string.IsNullOrEmpty(extraLabel) && !string.IsNullOrEmpty(extraValue);
            bool showFullExpiry = expiryDetailExpanded && CanToggleExpiryDetail;
            if (showFullExpiry)
            {
                RectangleF box = new RectangleF(pad - 4f, 128f, Math.Max(20f, w - (pad - 4f) * 2f), 42f);
                using (GraphicsPath boxPath = UiDrawing.RoundedRectangleF(box, 9f))
                using (SolidBrush boxFill = new SolidBrush(dark
                    ? Color.FromArgb(24, 255, 255, 255)
                    : Color.FromArgb(14, 15, 23, 42)))
                using (Pen boxRim = new Pen(UiDrawing.WithAlpha(UiColors.Accent, dark ? 110 : 76), 1f))
                {
                    g.FillPath(boxFill, boxPath);
                    g.DrawPath(boxRim, boxPath);
                }
                GlassFormatting.DrawChevron(g, w - pad - 4.5f, 139f, true, UiColors.Accent);
            }
            else if (CanToggleExpiryDetail)
            {
                if (expiryHovered || (Focused && ShowFocusCues))
                {
                    RectangleF rowPill = new RectangleF(pad - 4f, 143f, Math.Max(20f, w - (pad - 4f) * 2f), 25f);
                    using (GraphicsPath pillPath = UiDrawing.RoundedRectangleF(rowPill, 7f))
                    using (SolidBrush pillFill = new SolidBrush(dark
                        ? Color.FromArgb(22, 255, 255, 255)
                        : Color.FromArgb(14, 15, 23, 42)))
                        g.FillPath(pillFill, pillPath);
                }
                GlassFormatting.DrawChevron(g, w - pad - 4.5f, 156.5f, false,
                    expiryHovered ? UiColors.Accent : UiColors.Secondary);
            }

            g.Restore(state);

            TextFormatFlags left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            TextFormatFlags right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

            UiDrawing.DrawCrispText(this, g, "账户", "Microsoft YaHei UI", 9.6f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(pad, 13, w - pad * 2, 22), left);
            UiDrawing.DrawCrispText(this, g, planText, "Segoe UI", 17.5f, FontStyle.Bold,
                UiColors.Text, new Rectangle(pad, 37, w - pad * 2, 32), left);

            int innerW = w - pad * 2;
            int labelColW = Math.Min(64, Math.Max(52, innerW / 2 - 4));
            float midValPt = midValue.Length > 10 ? 9.2f : midValue.Length > 8 ? 10.0f : 11.0f;
            float botValPt = bottomValue.Length > 10 ? 9.4f : bottomValue.Length > 8 ? 10.2f : 11.2f;

            if (showFullExpiry)
            {
                UiDrawing.DrawCrispText(this, g, midLabel, "Microsoft YaHei UI", 9.0f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(pad, 83, labelColW, 20), left);
                UiDrawing.DrawCrispText(this, g, midValue, "Segoe UI", Math.Min(midValPt, 10.4f), FontStyle.Bold,
                    UiColors.Text, new Rectangle(pad + labelColW - 4, 82, innerW - labelColW + 4, 21), right);

                UiDrawing.DrawCrispText(this, g, bottomLabel, "Microsoft YaHei UI", 9.0f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(pad, 105, labelColW, 20), left);
                UiDrawing.DrawCrispText(this, g, bottomValue, "Microsoft YaHei UI", Math.Min(botValPt, 10.4f), FontStyle.Bold,
                    UiColors.Text, new Rectangle(pad + labelColW - 4, 104, innerW - labelColW + 4, 21), right);

                UiDrawing.DrawCrispText(this, g, extraLabel, "Microsoft YaHei UI", 8.0f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(pad, 131, innerW - 46, 16), left);
                UiDrawing.DrawCrispText(this, g, "收起", "Microsoft YaHei UI", 7.8f, FontStyle.Bold,
                    UiColors.Accent, new Rectangle(pad + innerW - 48, 131, 36, 16), right);
                float fullPt = w < 158 ? 7.8f : 8.4f;
                UiDrawing.DrawCrispText(this, g, extraValue, "Microsoft YaHei UI", fullPt, FontStyle.Bold,
                    UiColors.Text, new Rectangle(pad, 148, innerW, 19), left);
                return;
            }

            int row1Y = hasExtra ? 88 : 94;
            int row2Y = hasExtra ? 117 : 132;
            int row3Y = 146;

            UiDrawing.DrawCrispText(this, g, midLabel, "Microsoft YaHei UI", 9.4f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(pad, row1Y, labelColW, 22), left);
            UiDrawing.DrawCrispText(this, g, midValue, "Segoe UI", midValPt, FontStyle.Bold,
                UiColors.Text, new Rectangle(pad + labelColW - 4, row1Y - 1, innerW - labelColW + 4, 24), right);

            UiDrawing.DrawCrispText(this, g, bottomLabel, "Microsoft YaHei UI", 9.4f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(pad, row2Y, labelColW, 22), left);
            UiDrawing.DrawCrispText(this, g, bottomValue, "Microsoft YaHei UI", botValPt, FontStyle.Bold,
                UiColors.Text, new Rectangle(pad + labelColW - 4, row2Y - 1, innerW - labelColW + 4, 24), right);

            if (hasExtra)
            {
                Color extraColor = CanToggleExpiryDetail
                    ? (expiryHovered ? UiColors.Accent : UiColors.Secondary)
                    : (extraValue == "未返回" ? UiColors.Muted : UiColors.Secondary);
                int chevronReserve = CanToggleExpiryDetail ? 12 : 0;
                float extValPt = extraValue.Length > 10 ? 9.0f : 9.8f;
                string extraFont = extraValue == "未返回" ? "Microsoft YaHei UI" : "Segoe UI";
                UiDrawing.DrawCrispText(this, g, extraLabel, "Microsoft YaHei UI", 9.2f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(pad, row3Y, labelColW, 21), left);
                UiDrawing.DrawCrispText(this, g, extraValue, extraFont, extValPt,
                    CanToggleExpiryDetail ? FontStyle.Bold : FontStyle.Regular,
                    extraColor, new Rectangle(pad + labelColW - 4, row3Y - 1, Math.Max(12, innerW - labelColW + 4 - chevronReserve), 23), right);
            }
        }

        private static string FormatCredits(UsageSnapshot s, CurrencyDisplayState cur)
        {
            if (s == null) return "—";
            if (s.UnlimitedCredits == true) return "无限";
            decimal bal = s.CreditBalance.GetValueOrDefault();
            if (s.HasCredits == false || bal <= 0m) return "0";
            return GlassFormatting.FormatMoney(bal, cur);
        }
    }

    internal sealed class GlassCostSparklineCard : Control
    {
        internal const int CollapsedHeight = 110;
        private const int ExpandedBaseHeight = 248;
        private const int ExtraDetailRowHeight = 24;
        private const int BarCount = 18;

        private CostCardSourceMode sourceMode = CostCardSourceMode.Codex;
        private UsageSnapshot snapshot;
        private CurrencyDisplayState currency = new CurrencyDisplayState();
        private bool currencyLoading;
        private AntigravityCreditsSnapshot antigravityCredits;
        private bool antigravityCreditsLoading;
        private SourceQuotaSnapshot claudeQuota;
        private DateTime? ledgerUpdatedAtUtc;
        private readonly Dictionary<DateTime, long> allDailyTokens = new Dictionary<DateTime, long>();
        private readonly long[] sparkValues = new long[BarCount];
        private long sparkMax;
        private long globalMax;
        private int endOffsetDays;
        private int maxEndOffsetDays = 72;
        private int hoveredBar = -1;
        private bool hovered;
        private bool scrubberHovered;
        private bool draggingScrubber;
        private bool auditHovered;
        private bool currencyHovered;
        private bool currencyPressed;
        private bool detailsHovered;
        private bool detailsPressed;
        private bool detailsExpanded;
        private int lastNotifiedHeight = CollapsedHeight;
        private float dragGrabOffsetX;
        private SpringFloat hoverBlend = new SpringFloat(0f, 380f, 34f, 0.01f);

        public CostCardSourceMode SourceMode
        {
            get { return sourceMode; }
            set
            {
                if (sourceMode == value) return;
                sourceMode = value;
                UpdateAccessibility();
                NotifyHeightIfChanged();
                Invalidate();
            }
        }

        public bool DetailsExpanded { get { return detailsExpanded; } }

        public int PreferredLogicalHeight
        {
            get { return CalculatePreferredHeight(); }
        }

        public event EventHandler CurrencyToggleRequested;
        public event EventHandler EstimateAuditRequested;
        public event EventHandler DetailsExpandedChanged;

#if USAGEPEEK_QA
        internal int EndOffsetDaysForTesting { get { return endOffsetDays; } }
        internal bool DetailsExpandedForTesting { get { return detailsExpanded; } }

        internal RectangleF DetailsButtonBoundsForTesting
        {
            get
            {
                float sparkX, sparkW, scrubY, thumbX, thumbW;
                RectangleF currencyRect, detailsRect;
                GetHeaderLayout(Math.Max(320, UiDrawing.LogicalWidth(this)), out sparkX, out sparkW, out scrubY, out thumbX, out thumbW, out currencyRect, out detailsRect);
                return detailsRect;
            }
        }

        internal RectangleF CurrencyButtonBoundsForTesting
        {
            get
            {
                float sparkX, sparkW, scrubY, thumbX, thumbW;
                RectangleF currencyRect, detailsRect;
                GetHeaderLayout(Math.Max(320, UiDrawing.LogicalWidth(this)), out sparkX, out sparkW, out scrubY, out thumbX, out thumbW, out currencyRect, out detailsRect);
                return currencyRect;
            }
        }

        internal void ToggleDetailsForTesting()
        {
            ToggleDetails();
        }

        internal void ClickEstimateAuditForTesting()
        {
            EventHandler audit = EstimateAuditRequested;
            if (audit != null) audit(this, EventArgs.Empty);
        }

        internal void ClickCurrencyToggleForTesting()
        {
            if (currencyLoading) return;
            EventHandler toggle = CurrencyToggleRequested;
            if (toggle != null) toggle(this, EventArgs.Empty);
        }

        internal string DescribeDetailsForTesting()
        {
            List<string> parts = new List<string>();
            parts.Add("expanded:" + (detailsExpanded ? "true" : "false"));
            parts.Add("currency:" + FormatCurrencyPillText());
            TokenPeriodSnapshot lifetime = snapshot == null || snapshot.LocalTokenUsage == null
                ? null : snapshot.LocalTokenUsage.Lifetime;
            TokenPeriodSnapshot today = snapshot == null || snapshot.LocalTokenUsage == null
                ? null : snapshot.LocalTokenUsage.Today;
            TokenPeriodSnapshot yesterday = snapshot == null || snapshot.LocalTokenUsage == null
                ? null : snapshot.LocalTokenUsage.Yesterday;
            TokenPeriodSnapshot last30 = snapshot == null || snapshot.LocalTokenUsage == null
                ? null : snapshot.LocalTokenUsage.Last30Days;
            parts.Add("lifetime:" + FormatDetailPeriodCost(lifetime, currency) + "|" + FormatLifetimeCostNote(lifetime));
            parts.Add("today:" + FormatPeriodTokens(today) + "|" + FormatDetailPeriodCost(today, currency));
            parts.Add("yesterday:" + FormatPeriodTokens(yesterday) + "|" + FormatDetailPeriodCost(yesterday, currency));
            parts.Add("last30:" + FormatPeriodTokens(last30) + "|" + FormatDetailPeriodCost(last30, currency));
            parts.Add("scope:" + FormatScopeText());
            if (lifetime != null && lifetime.HasData && lifetime.TotalTokens > 0)
            {
                long unpriced = Math.Max(0L, lifetime.TotalTokens - lifetime.PricedTokens);
                parts.Add("unpriced:" + unpriced);
            }
            else
            {
                parts.Add("unpriced:none");
            }
            if (sourceMode == CostCardSourceMode.Antigravity)
            {
                parts.Add("agyCredits:" + FormatAntigravityCreditsLine());
            }
            else if (sourceMode == CostCardSourceMode.ClaudeCode)
            {
                if (claudeQuota != null && claudeQuota.ClaudeSpendLimit != null)
                    parts.Add("spend:" + UsageDetailsControl.FormatClaudeSpendLimit(claudeQuota.ClaudeSpendLimit, currency, DateTime.UtcNow));
                string planType = ResolveClaudePlanType();
                if (!string.IsNullOrWhiteSpace(planType))
                    parts.Add("plan:" + planType);
                if (HasClaudeCreditBalance())
                    parts.Add("credits:" + FormatClaudeCreditsText());
                if (HasClaudeResetCredits())
                    parts.Add("reset:" + FormatClaudeResetSummary());
            }
            return string.Join(";", parts.ToArray());
        }
#endif

        public GlassCostSparklineCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);
            BackColor = UiColors.Background;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.Grouping;
            AccessibleName = "成本估算与近 18 天趋势";
        }

        public void SetDetailsExpanded(bool expanded)
        {
            if (detailsExpanded == expanded) return;
            detailsExpanded = expanded;
            UpdateAccessibility();
            NotifyHeightIfChanged();
            Invalidate();
        }

        public void ToggleDetails()
        {
            SetDetailsExpanded(!detailsExpanded);
        }

        public void SetSnapshot(UsageSnapshot value)
        {
            snapshot = value;
            RebuildAllDays();
            if (endOffsetDays > maxEndOffsetDays) endOffsetDays = maxEndOffsetDays;
            RebuildWindow();
            UpdateAccessibility();
            NotifyHeightIfChanged();
            Invalidate();
        }

        public void SetCurrency(CurrencyDisplayState value)
        {
            currency = value ?? new CurrencyDisplayState();
            currencyLoading = false;
            UpdateAccessibility();
            Invalidate();
        }

        public void SetCurrencyLoading(bool loading)
        {
            if (currencyLoading == loading) return;
            currencyLoading = loading;
            Invalidate();
        }

        public void SetAntigravityContext(AntigravityCreditsSnapshot credits, bool creditsLoading, DateTime? ledgerObservedUtc)
        {
            antigravityCredits = credits;
            antigravityCreditsLoading = creditsLoading;
            if (ledgerObservedUtc.HasValue) ledgerUpdatedAtUtc = ledgerObservedUtc;
            UpdateAccessibility();
            NotifyHeightIfChanged();
            Invalidate();
        }

        public void SetClaudeCodeContext(SourceQuotaSnapshot quota, DateTime? ledgerObservedUtc)
        {
            claudeQuota = quota;
            if (ledgerObservedUtc.HasValue) ledgerUpdatedAtUtc = ledgerObservedUtc;
            UpdateAccessibility();
            NotifyHeightIfChanged();
            Invalidate();
        }

        private int CalculatePreferredHeight()
        {
            if (!detailsExpanded) return CollapsedHeight;
            int height = ExpandedBaseHeight;
            if (sourceMode == CostCardSourceMode.Antigravity)
            {
                height += ExtraDetailRowHeight;
            }
            else if (sourceMode == CostCardSourceMode.ClaudeCode)
            {
                if (claudeQuota != null && claudeQuota.ClaudeSpendLimit != null)
                    height += ExtraDetailRowHeight;
                if (HasClaudeCreditBalance() || HasClaudeResetCredits())
                    height += ExtraDetailRowHeight;
            }
            return height;
        }

        private void NotifyHeightIfChanged()
        {
            int nextHeight = CalculatePreferredHeight();
            if (nextHeight == lastNotifiedHeight) return;
            lastNotifiedHeight = nextHeight;
            EventHandler handler = DetailsExpandedChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void UpdateAccessibility()
        {
            TokenPeriodSnapshot pTotal = snapshot != null && snapshot.LocalTokenUsage != null
                ? (snapshot.LocalTokenUsage.Lifetime ?? snapshot.LocalTokenUsage.Last30Days) : null;
            TokenPeriodSnapshot pToday = snapshot != null && snapshot.LocalTokenUsage != null
                ? snapshot.LocalTokenUsage.Today : null;
            string desc = "累计总估算 " + FormatPeriodCost(pTotal, currency) +
                "；最近一天 " + FormatPeriodCost(pToday, currency) +
                "；币种 " + FormatCurrencyPillText();
            if (detailsExpanded)
            {
                TokenPeriodSnapshot yesterday = snapshot != null && snapshot.LocalTokenUsage != null
                    ? snapshot.LocalTokenUsage.Yesterday : null;
                TokenPeriodSnapshot last30 = snapshot != null && snapshot.LocalTokenUsage != null
                    ? snapshot.LocalTokenUsage.Last30Days : null;
                desc += "；明细已展开：今天 " + FormatPeriodTokens(pToday) + " " + FormatDetailPeriodCost(pToday, currency) +
                    "，昨天 " + FormatPeriodTokens(yesterday) + " " + FormatDetailPeriodCost(yesterday, currency) +
                    "，近 30 天 " + FormatPeriodTokens(last30) + " " + FormatDetailPeriodCost(last30, currency);
            }
            AccessibleDescription = desc;
        }

        private void RebuildAllDays()
        {
            allDailyTokens.Clear();
            globalMax = 0;
            DateTime today = DateTime.Today;
            DateTime earliest = today.AddDays(-89);
            if (snapshot != null)
            {
                Dictionary<DateTime, LocalUsageDay> localDays = snapshot.LocalTokenUsage == null ? null : snapshot.LocalTokenUsage.DailyHistory;
                if (localDays != null)
                {
                    foreach (KeyValuePair<DateTime, LocalUsageDay> pair in localDays)
                    {
                        if (pair.Value == null || pair.Value.TotalTokens <= 0) continue;
                        DateTime d = pair.Key.Date;
                        if (d > today) continue;
                        allDailyTokens[d] = pair.Value.TotalTokens;
                        if (pair.Value.TotalTokens > globalMax) globalMax = pair.Value.TotalTokens;
                        if (d < earliest) earliest = d;
                    }
                }
                Dictionary<string, long> officialDays = snapshot.AccountTokenUsage == null ? null : snapshot.AccountTokenUsage.DailyTokens;
                if (officialDays != null)
                {
                    foreach (KeyValuePair<string, long> pair in officialDays)
                    {
                        DateTime d;
                        if (pair.Value <= 0 || !DateTime.TryParseExact(pair.Key, "yyyy-MM-dd",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                        d = d.Date;
                        if (d > today) continue;
                        allDailyTokens[d] = pair.Value;
                        if (pair.Value > globalMax) globalMax = pair.Value;
                        if (d < earliest) earliest = d;
                    }
                }
            }
            int spanDays = (int)(today - earliest).TotalDays + 1;
            maxEndOffsetDays = Math.Max(42, Math.Min(365, Math.Max(0, spanDays - BarCount)));
        }

        private void RebuildWindow()
        {
            Array.Clear(sparkValues, 0, sparkValues.Length);
            sparkMax = 0;
            DateTime windowEnd = DateTime.Today.AddDays(-endOffsetDays);
            for (int i = 0; i < BarCount; i++)
            {
                DateTime day = windowEnd.AddDays(i - (BarCount - 1));
                long val;
                if (allDailyTokens.TryGetValue(day, out val) && val > 0)
                {
                    sparkValues[i] = val;
                    if (val > sparkMax) sparkMax = val;
                }
            }
            if (globalMax > sparkMax) sparkMax = Math.Max(sparkMax, globalMax / 4);
        }

        private string FormatCurrencyPillText()
        {
            if (currencyLoading) return "汇率…";
            if (currency != null && currency.ShowCny)
            {
                return currency.UsdToCnyRate.HasValue
                    ? "CNY " + currency.UsdToCnyRate.Value.ToString("0.00", CultureInfo.InvariantCulture)
                    : "CNY · 换算";
            }
            return "USD · 换算";
        }

        private void GetHeaderLayout(
            int w,
            out float sparkX,
            out float sparkW,
            out float scrubY,
            out float thumbX,
            out float thumbW,
            out RectangleF currencyRect,
            out RectangleF detailsRect)
        {
            const int pad = 16;
            if (w >= 500)
            {
                sparkX = 176f;
                sparkW = Math.Max(60f, w - 344f);
            }
            else
            {
                int leftW = Math.Max(112, Math.Min(154, (int)Math.Round(w * 0.30f)));
                int rightW = Math.Max(130, Math.Min(154, (int)Math.Round(w * 0.34f)));
                sparkX = pad + leftW + 6f;
                sparkW = Math.Max(44f, w - pad * 2 - leftW - rightW - 12f);
            }
            scrubY = CollapsedHeight - 15f;
            float ratio = BarCount / (float)(BarCount + Math.Max(1, maxEndOffsetDays));
            thumbW = Math.Max(28f, Math.Min(sparkW * 0.58f, sparkW * Math.Max(0.24f, ratio * 2.2f)));
            float pos = maxEndOffsetDays <= 0 ? 1f : 1f - (endOffsetDays / (float)maxEndOffsetDays);
            thumbX = sparkX + (sparkW - thumbW) * UiMotion.Clamp01(pos);

            const float pillY = 75f;
            const float pillH = 24f;
            const float detailW = 54f;
            float detailX = w - pad - detailW;
            detailsRect = new RectangleF(detailX, pillY, detailW, pillH);

            string currText = FormatCurrencyPillText();
            int measuredCurrW = UiDrawing.MeasureCrispText(currText, "Microsoft YaHei UI", 8.2f, FontStyle.Bold).Width + 14;
            float maxCurrW = Math.Max(52f, detailX - 6f - (sparkX + sparkW + 4f));
            float currW = Math.Max(54f, Math.Min(maxCurrW, measuredCurrW));
            currencyRect = new RectangleF(detailX - 6f - currW, pillY, currW, pillH);
        }

        private void SetOffsetFromThumbX(float desiredThumbX, float sparkX, float sparkW, float thumbW)
        {
            float travel = Math.Max(1f, sparkW - thumbW);
            float pos = UiMotion.Clamp01((desiredThumbX - sparkX) / travel);
            int nextOffset = (int)Math.Round((1f - pos) * maxEndOffsetDays);
            nextOffset = Math.Max(0, Math.Min(maxEndOffsetDays, nextOffset));
            if (nextOffset != endOffsetDays)
            {
                endOffsetDays = nextOffset;
                RebuildWindow();
                Invalidate();
            }
        }

        private void ToLogical(int px, int py, out float lx, out float ly)
        {
            DpiAwareForm form = FindForm() as DpiAwareForm;
            float scale = form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
            lx = px / scale;
            ly = py / scale;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            float lx, ly;
            ToLogical(e.X, e.Y, out lx, out ly);
            int lw = UiDrawing.LogicalWidth(this);
            float sparkX, sparkW, scrubY, thumbX, thumbW;
            RectangleF currencyRect, detailsRect;
            GetHeaderLayout(lw, out sparkX, out sparkW, out scrubY, out thumbX, out thumbW, out currencyRect, out detailsRect);

            if (detailsRect.Contains(lx, ly))
            {
                detailsPressed = true;
                ToggleDetails();
                return;
            }
            if (currencyRect.Contains(lx, ly))
            {
                if (!currencyLoading)
                {
                    currencyPressed = true;
                    Invalidate();
                    EventHandler toggle = CurrencyToggleRequested;
                    if (toggle != null) toggle(this, EventArgs.Empty);
                }
                return;
            }

            if (ly > CollapsedHeight) return;

            if (lx >= sparkX - 10f && lx <= sparkX + sparkW + 10f && ly >= scrubY - 12f)
            {
                draggingScrubber = true;
                Capture = true;
                if (lx >= thumbX - 4f && lx <= thumbX + thumbW + 4f)
                    dragGrabOffsetX = lx - thumbX;
                else
                {
                    dragGrabOffsetX = thumbW * 0.5f;
                    SetOffsetFromThumbX(lx - dragGrabOffsetX, sparkX, sparkW, thumbW);
                }
                Invalidate();
                return;
            }

            if (lx < sparkX)
            {
                EventHandler audit = EstimateAuditRequested;
                if (audit != null) audit(this, EventArgs.Empty);
            }
            else if (lx >= sparkX && lx <= sparkX + sparkW)
            {
                draggingScrubber = true;
                Capture = true;
                dragGrabOffsetX = thumbW * 0.5f;
                SetOffsetFromThumbX(lx - dragGrabOffsetX, sparkX, sparkW, thumbW);
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            float lx, ly;
            ToLogical(e.X, e.Y, out lx, out ly);
            int lw = UiDrawing.LogicalWidth(this);
            float sparkX, sparkW, scrubY, thumbX, thumbW;
            RectangleF currencyRect, detailsRect;
            GetHeaderLayout(lw, out sparkX, out sparkW, out scrubY, out thumbX, out thumbW, out currencyRect, out detailsRect);

            if (draggingScrubber)
            {
                SetOffsetFromThumbX(lx - dragGrabOffsetX, sparkX, sparkW, thumbW);
                return;
            }

            bool onDetails = detailsRect.Contains(lx, ly);
            bool onCurrency = !onDetails && currencyRect.Contains(lx, ly);
            bool onScrub = !onDetails && !onCurrency && ly <= CollapsedHeight &&
                lx >= sparkX - 8f && lx <= sparkX + sparkW + 8f && ly >= scrubY - 10f;
            bool onAudit = !onDetails && !onCurrency && !onScrub && ly <= CollapsedHeight && lx < sparkX;
            int nextBar = -1;
            if (!onDetails && !onCurrency && !onScrub && lx >= sparkX && lx <= sparkX + sparkW && ly >= 16f && ly <= CollapsedHeight - 24f)
            {
                float slot = sparkW / BarCount;
                int idx = (int)Math.Floor((lx - sparkX) / slot);
                if (idx >= 0 && idx < BarCount) nextBar = idx;
            }
            bool changed = onScrub != scrubberHovered || nextBar != hoveredBar ||
                onDetails != detailsHovered || onCurrency != currencyHovered || onAudit != auditHovered;
            scrubberHovered = onScrub;
            hoveredBar = nextBar;
            detailsHovered = onDetails;
            currencyHovered = onCurrency;
            auditHovered = onAudit;
            Cursor targetCursor = onScrub ? Cursors.SizeWE
                : (onDetails || (onCurrency && !currencyLoading) || onAudit || nextBar >= 0) ? Cursors.Hand
                : Cursors.Default;
            if (Cursor != targetCursor) Cursor = targetCursor;
            if (changed) Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool changed = draggingScrubber || detailsPressed || currencyPressed;
            if (draggingScrubber)
            {
                draggingScrubber = false;
                Capture = false;
            }
            detailsPressed = false;
            currencyPressed = false;
            if (changed) Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (draggingScrubber)
            {
                draggingScrubber = false;
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            float lx, ly;
            ToLogical(e.X, e.Y, out lx, out ly);
            int lw = UiDrawing.LogicalWidth(this);
            float sparkX, sparkW, scrubY, thumbX, thumbW;
            RectangleF currencyRect, detailsRect;
            GetHeaderLayout(lw, out sparkX, out sparkW, out scrubY, out thumbX, out thumbW, out currencyRect, out detailsRect);
            if (ly > CollapsedHeight || lx < sparkX - 10f || lx > sparkX + sparkW + 10f) return;
            int step = e.Delta > 0 ? -3 : 3;
            int next = Math.Max(0, Math.Min(maxEndOffsetDays, endOffsetDays + step));
            if (next != endOffsetDays)
            {
                endOffsetDays = next;
                RebuildWindow();
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            if (UiMotion.ShouldAnimate(this)) { hoverBlend.Target = 1f; UiMotionHub.Register(this, this, StepMotion); }
            else { hoverBlend.Snap(1f); Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            scrubberHovered = false;
            auditHovered = false;
            currencyHovered = false;
            detailsHovered = false;
            currencyPressed = false;
            detailsPressed = false;
            hoveredBar = -1;
            if (Cursor != Cursors.Default) Cursor = Cursors.Default;
            if (UiMotion.ShouldAnimate(this)) { hoverBlend.Target = 0f; UiMotionHub.Register(this, this, StepMotion); }
            else { hoverBlend.Snap(0f); Invalidate(); }
        }

        private bool StepMotion(float dt)
        {
            if (IsDisposed || Disposing || !UiMotion.ShouldAnimate(this)) return false;
            bool moving = hoverBlend.Step(dt);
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
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int w = UiDrawing.LogicalWidth(this);
            int h = UiDrawing.LogicalHeight(this);
            if (w < 60 || h < 40) { g.Restore(state); return; }

            float hl = UiMotion.ShouldAnimate(this) ? hoverBlend.Value : (hovered ? 1f : 0f);
            UiDrawing.DrawGlassCard(g, new RectangleF(0.5f, 0.5f, w - 1.5f, h - 1.5f), 16f, hl);

            // Center monochrome vertical bar sparkline (fixed inside top CollapsedHeight band)
            float sparkX, sparkW, scrubY, thumbX, thumbW;
            RectangleF currencyRect, detailsRect;
            GetHeaderLayout(w, out sparkX, out sparkW, out scrubY, out thumbX, out thumbW, out currencyRect, out detailsRect);
            int sparkTop = 20;
            int sparkH = CollapsedHeight - 46;
            float slot = sparkW / BarCount;
            float barW = Math.Max(3.6f, Math.Min(6.8f, slot * 0.56f));
            bool dark = UiTheme.IsDark;
            for (int i = 0; i < BarCount; i++)
            {
                float ratio = sparkMax > 0 ? Math.Min(1f, (float)sparkValues[i] / sparkMax) : 0f;
                float bh = ratio <= 0f ? 3.8f : Math.Max(5.5f, ratio * sparkH);
                float bx = sparkX + i * slot + (slot - barW) * 0.5f;
                float by = sparkTop + sparkH - bh;
                bool isBarHot = i == hoveredBar;
                int alpha = ratio <= 0f ? (dark ? 44 : 42)
                    : (int)Math.Round((dark ? 86 : 82) + ratio * (dark ? 162 : 155));
                Color barColor = isBarHot
                    ? UiColors.Accent
                    : dark
                        ? Color.FromArgb(alpha, 236, 240, 248)
                        : Color.FromArgb(alpha, 26, 34, 52);
                using (GraphicsPath bp = UiDrawing.RoundedRectangleF(new RectangleF(bx, by, barW, bh), barW * 0.45f))
                using (SolidBrush br = new SolidBrush(barColor))
                    g.FillPath(br, bp);
            }

            // Interactive scrubber track + draggable thumb
            float trackH = 3.8f;
            float thumbH = (scrubberHovered || draggingScrubber) ? 5.2f : 4.0f;
            float thumbY = scrubY - (thumbH - trackH) * 0.5f;
            using (GraphicsPath trackPath = UiDrawing.RoundedRectangleF(new RectangleF(sparkX, scrubY, sparkW, trackH), trackH * 0.5f))
            using (SolidBrush trackBrush = new SolidBrush(dark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(26, 15, 23, 42)))
                g.FillPath(trackBrush, trackPath);
            using (GraphicsPath thumbPath = UiDrawing.RoundedRectangleF(new RectangleF(thumbX, thumbY, thumbW, thumbH), thumbH * 0.5f))
            using (SolidBrush thumbBrush = new SolidBrush(draggingScrubber
                ? UiColors.Accent
                : scrubberHovered
                    ? (dark ? Color.FromArgb(165, 255, 255, 255) : Color.FromArgb(128, 15, 23, 42))
                    : (dark ? Color.FromArgb(98, 255, 255, 255) : Color.FromArgb(74, 15, 23, 42))))
                g.FillPath(thumbBrush, thumbPath);

            // Right-bottom interactive glass capsules: Currency toggle + Details toggle
            bool showCny = currency != null && currency.ShowCny;
            UiDrawing.DrawGlassCapsule(g, currencyRect, showCny && !currencyLoading, currencyHovered && !currencyLoading, currencyPressed);
            UiDrawing.DrawGlassCapsule(g, detailsRect, detailsExpanded, detailsHovered, detailsPressed);
            Color detailChevronColor = (detailsExpanded || detailsHovered) ? UiColors.Accent : UiColors.Text;
            GlassFormatting.DrawChevron(g, detailsRect.Right - 10.5f, detailsRect.Top + detailsRect.Height * 0.5f + 0.5f,
                detailsExpanded, detailChevronColor);

            // Expanded details dividers
            if (detailsExpanded && h >= CollapsedHeight + 24)
            {
                int padLine = 16;
                using (Pen div = new Pen(dark
                    ? Color.FromArgb(26, 255, 255, 255)
                    : Color.FromArgb(24, 15, 23, 42), 1f))
                {
                    g.DrawLine(div, padLine, CollapsedHeight, w - padLine, CollapsedHeight);
                    if (h >= 220)
                        g.DrawLine(div, padLine, 214, w - padLine, 214);
                }
            }

            g.Restore(state);

            TextFormatFlags left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            TextFormatFlags right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

            // Live date/token caption above sparkline when dragging, scrolled back, or hovering a bar
            if (hoveredBar >= 0 && hoveredBar < BarCount)
            {
                DateTime windowEnd = DateTime.Today.AddDays(-endOffsetDays);
                DateTime day = windowEnd.AddDays(hoveredBar - (BarCount - 1));
                long val = sparkValues[hoveredBar];
                string barTip = day.ToString("MM/dd", CultureInfo.InvariantCulture) + " · " +
                    (val > 0 ? DisplayFormatting.FormatTokens(val) : "无记录");
                UiDrawing.DrawCrispText(this, g, barTip, "Microsoft YaHei UI", 8.6f, FontStyle.Bold,
                    UiColors.Accent, new Rectangle((int)sparkX - 4, 3, (int)sparkW + 8, 17), center);
            }
            else if (endOffsetDays > 0 || draggingScrubber)
            {
                DateTime windowEnd = DateTime.Today.AddDays(-endOffsetDays);
                DateTime windowStart = windowEnd.AddDays(-(BarCount - 1));
                string rangeText = windowStart.ToString("MM/dd", CultureInfo.InvariantCulture) + " – " +
                    windowEnd.ToString("MM/dd", CultureInfo.InvariantCulture);
                UiDrawing.DrawCrispText(this, g, rangeText, "Segoe UI", 8.6f, FontStyle.Bold,
                    draggingScrubber ? UiColors.Accent : UiColors.Secondary,
                    new Rectangle((int)sparkX - 4, 3, (int)sparkW + 8, 17), center);
            }

            int pad = 16;
            int leftW = Math.Max(100, (int)sparkX - pad - 4);
            int rightX = (int)Math.Ceiling(sparkX + sparkW + 4f);
            int rightW = Math.Max(100, w - pad - rightX);

            TokenPeriodSnapshot pTotal = snapshot != null && snapshot.LocalTokenUsage != null
                ? (snapshot.LocalTokenUsage.Lifetime ?? snapshot.LocalTokenUsage.Last30Days) : null;
            TokenPeriodSnapshot pToday = snapshot != null && snapshot.LocalTokenUsage != null
                ? snapshot.LocalTokenUsage.Today : null;

            string totalPrice = FormatPeriodCost(pTotal, currency);
            string todayPrice = FormatPeriodCost(pToday, currency);
            bool totalChinese = totalPrice == "价格待补充";
            bool todayChinese = todayPrice == "价格待补充";
            float totalPt = totalChinese ? 13.0f : totalPrice.Length >= 13 ? 14.2f : totalPrice.Length >= 11 ? 15.6f : 17.0f;
            float todayPt = todayChinese ? 13.0f : todayPrice.Length >= 13 ? 14.2f : todayPrice.Length >= 11 ? 15.6f : 17.0f;

            bool partialTotal = pTotal != null && pTotal.HasData && !pTotal.HasCompleteCostEstimate;
            string leftFoot = partialTotal ? "部分待补价 · 对账 ›" : "累计总估算 · 对账 ›";
            Color leftFootColor = auditHovered ? UiColors.Accent : (partialTotal ? UiColors.Warning : UiColors.Muted);

            UiDrawing.DrawCrispText(this, g, "本机成本估算", "Microsoft YaHei UI", 9.4f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(pad, 13, leftW, 20), left);
            UiDrawing.DrawCrispText(this, g, totalPrice, totalChinese ? "Microsoft YaHei UI" : "Segoe UI", totalPt, FontStyle.Bold,
                UiColors.Text, new Rectangle(pad, 37, leftW, 33), left);
            UiDrawing.DrawCrispText(this, g, leftFoot, "Microsoft YaHei UI", 9.0f,
                auditHovered ? FontStyle.Bold : FontStyle.Regular,
                leftFootColor, new Rectangle(pad, 77, leftW, 21), left);

            UiDrawing.DrawCrispText(this, g, "最近一天", "Microsoft YaHei UI", 9.4f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(rightX, 13, rightW, 20), right);
            UiDrawing.DrawCrispText(this, g, todayPrice, todayChinese ? "Microsoft YaHei UI" : "Segoe UI", todayPt, FontStyle.Bold,
                UiColors.Text, new Rectangle(rightX, 37, rightW, 33), right);

            // Pill labels
            string currLabel = FormatCurrencyPillText();
            Color currTextColor = currencyLoading ? UiColors.Muted
                : (showCny || currencyHovered) ? UiColors.Accent : UiColors.Text;
            UiDrawing.DrawCrispText(this, g, currLabel, "Microsoft YaHei UI", 8.2f, FontStyle.Bold,
                currTextColor, Rectangle.Round(currencyRect), center);

            string detailLabel = detailsExpanded ? "收起" : "明细";
            Color detailTextColor = (detailsExpanded || detailsHovered) ? UiColors.Accent : UiColors.Text;
            Rectangle detailTextRect = Rectangle.Round(new RectangleF(detailsRect.X + 4f, detailsRect.Y, Math.Max(10f, detailsRect.Width - 16f), detailsRect.Height));
            UiDrawing.DrawCrispText(this, g, detailLabel, "Microsoft YaHei UI", 8.4f, FontStyle.Bold,
                detailTextColor, detailTextRect, center);

            if (detailsExpanded && h >= CollapsedHeight + 90)
            {
                PaintExpandedDetails(g, w, pad, left, right);
            }
        }

        private void PaintExpandedDetails(Graphics g, int w, int pad, TextFormatFlags left, TextFormatFlags right)
        {
            int contentRight = w - pad;
            int tokenEnd = Math.Max(pad + 148, (int)Math.Round(w * 0.56f));
            int labelW = 68;
            int tokenX = pad + labelW + 4;
            int tokenW = Math.Max(48, tokenEnd - tokenX);
            int costX = tokenEnd + 8;
            int costW = Math.Max(72, contentRight - costX);

            UiDrawing.DrawCrispText(this, g, "本机周期", "Microsoft YaHei UI", 8.4f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(pad, 118, labelW, 18), left);
            UiDrawing.DrawCrispText(this, g, "Token", "Segoe UI", 8.4f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(tokenX, 118, tokenW, 18), right);
            UiDrawing.DrawCrispText(this, g, "API 等价估值", "Microsoft YaHei UI", 8.4f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(costX, 118, costW, 18), right);

            TokenPeriodSnapshot today = snapshot != null && snapshot.LocalTokenUsage != null ? snapshot.LocalTokenUsage.Today : null;
            TokenPeriodSnapshot yesterday = snapshot != null && snapshot.LocalTokenUsage != null ? snapshot.LocalTokenUsage.Yesterday : null;
            TokenPeriodSnapshot last30 = snapshot != null && snapshot.LocalTokenUsage != null ? snapshot.LocalTokenUsage.Last30Days : null;

            PaintPeriodRow(g, "今天", today, 140, pad, labelW, tokenX, tokenW, costX, costW, left, right);
            PaintPeriodRow(g, "昨天", yesterday, 164, pad, labelW, tokenX, tokenW, costX, costW, left, right);
            PaintPeriodRow(g, "近 30 天", last30, 188, pad, labelW, tokenX, tokenW, costX, costW, left, right);

            // Scope & pricing coverage distinction row
            string scopeText = FormatScopeText();
            bool coverageWarning;
            string coverageText = FormatCoverageNote(out coverageWarning);
            int rightNoteW = Math.Min(210, Math.Max(120, (w - pad * 2) * 44 / 100));
            int leftScopeW = Math.Max(100, (w - pad * 2) - rightNoteW - 8);
            UiDrawing.DrawCrispText(this, g, scopeText, "Microsoft YaHei UI", 8.4f, FontStyle.Regular,
                UiColors.Secondary, new Rectangle(pad, 219, leftScopeW, 19), left);
            UiDrawing.DrawCrispText(this, g, coverageText, "Microsoft YaHei UI", 8.4f,
                coverageWarning ? FontStyle.Bold : FontStyle.Regular,
                coverageWarning ? UiColors.Warning : UiColors.Muted,
                new Rectangle(contentRight - rightNoteW, 219, rightNoteW, 19), right);

            int extraY = 243;
            if (sourceMode == CostCardSourceMode.Antigravity)
            {
                string creditsText = FormatAntigravityCreditsLine();
                Color creditsColor = antigravityCredits != null && antigravityCredits.RemainingCredits > 0m
                    ? UiColors.Success : antigravityCredits != null ? UiColors.Text : UiColors.Muted;
                UiDrawing.DrawCrispText(this, g, "AGY Credits", "Segoe UI", 8.6f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(pad, extraY, 96, 20), left);
                UiDrawing.DrawCrispText(this, g, creditsText, "Microsoft YaHei UI", 8.6f,
                    antigravityCredits != null ? FontStyle.Bold : FontStyle.Regular,
                    creditsColor, new Rectangle(pad + 98, extraY, contentRight - pad - 98, 20), right);
            }
            else if (sourceMode == CostCardSourceMode.ClaudeCode)
            {
                ClaudeCodeSpendLimit spend = claudeQuota == null ? null : claudeQuota.ClaudeSpendLimit;
                if (spend != null)
                {
                    string spendText = UsageDetailsControl.FormatClaudeSpendLimit(spend, currency, DateTime.UtcNow);
                    decimal? spendPct = UsageDetailsControl.ResolveSpendPercent(spend);
                    Color spendColor = !spendPct.HasValue ? UiColors.Text
                        : spendPct.Value >= 90m ? UiColors.Danger
                        : spendPct.Value >= 75m ? UiColors.Warning : UiColors.Text;
                    UiDrawing.DrawCrispText(this, g, "网关支出上限", "Microsoft YaHei UI", 8.6f, FontStyle.Regular,
                        UiColors.Muted, new Rectangle(pad, extraY, 96, 20), left);
                    UiDrawing.DrawCrispText(this, g, spendText, "Microsoft YaHei UI", 8.5f, FontStyle.Bold,
                        spendColor, new Rectangle(pad + 98, extraY, contentRight - pad - 98, 20), right);
                    extraY += ExtraDetailRowHeight;
                }
                if (HasClaudeCreditBalance() || HasClaudeResetCredits())
                {
                    string label = HasClaudeCreditBalance() && HasClaudeResetCredits()
                        ? "充值与重置卡"
                        : HasClaudeCreditBalance() ? "充值余额" : "重置卡";
                    string value = FormatClaudeAccountExtrasLine();
                    Color valColor = snapshot != null && snapshot.RateLimitResetCreditsAvailable.GetValueOrDefault() > 0
                        ? UiColors.Success : UiColors.Text;
                    UiDrawing.DrawCrispText(this, g, label, "Microsoft YaHei UI", 8.6f, FontStyle.Regular,
                        UiColors.Muted, new Rectangle(pad, extraY, 96, 20), left);
                    UiDrawing.DrawCrispText(this, g, value, "Microsoft YaHei UI", 8.5f, FontStyle.Regular,
                        valColor, new Rectangle(pad + 98, extraY, contentRight - pad - 98, 20), right);
                }
            }
        }

        private void PaintPeriodRow(
            Graphics g,
            string title,
            TokenPeriodSnapshot period,
            int y,
            int pad,
            int labelW,
            int tokenX,
            int tokenW,
            int costX,
            int costW,
            TextFormatFlags left,
            TextFormatFlags right)
        {
            bool hasData = period != null && period.HasData;
            string tokensText = FormatPeriodTokens(period);
            string costText = FormatDetailPeriodCost(period, currency);
            bool partialOrPending = hasData && !period.HasCompleteCostEstimate;

            UiDrawing.DrawCrispText(this, g, title, "Microsoft YaHei UI", 9.0f, FontStyle.Regular,
                UiColors.Secondary, new Rectangle(pad, y, labelW, 20), left);
            UiDrawing.DrawCrispText(this, g, tokensText, "Segoe UI", 9.2f, FontStyle.Bold,
                hasData ? UiColors.Text : UiColors.Muted, new Rectangle(tokenX, y, tokenW, 20), right);
            UiDrawing.DrawCrispText(this, g, costText,
                (costText == "暂无数据" || costText == "价格待补充") ? "Microsoft YaHei UI" : "Segoe UI",
                9.2f, hasData ? FontStyle.Bold : FontStyle.Regular,
                !hasData ? UiColors.Muted : partialOrPending ? UiColors.Warning : UiColors.Text,
                new Rectangle(costX, y, costW, 20), right);
        }

        private string FormatScopeText()
        {
            if (sourceMode == CostCardSourceMode.Codex &&
                snapshot != null && snapshot.AccountTokenUsage != null &&
                snapshot.AccountTokenUsage.LifetimeTokens.HasValue)
            {
                string official = DisplayFormatting.FormatTokens(snapshot.AccountTokenUsage.LifetimeTokens.Value);
                TokenPeriodSnapshot local = snapshot.LocalTokenUsage == null ? null : snapshot.LocalTokenUsage.Lifetime;
                string localText = local != null && local.HasData
                    ? " · 本机 " + DisplayFormatting.FormatTokens(local.TotalTokens)
                    : " · 本机估算";
                return "官方累计 " + official + localText;
            }
            if (sourceMode == CostCardSourceMode.ClaudeCode &&
                (snapshot == null || snapshot.LocalTokenUsage == null ||
                 snapshot.LocalTokenUsage.Lifetime == null || !snapshot.LocalTokenUsage.Lifetime.HasData))
            {
                return "暂无本机记录";
            }
            return DisplayFormatting.FormatLifetimeScope(snapshot);
        }

        private string FormatCoverageNote(out bool warning)
        {
            TokenPeriodSnapshot lifetime = snapshot != null && snapshot.LocalTokenUsage != null
                ? snapshot.LocalTokenUsage.Lifetime : null;
            if (lifetime != null && lifetime.HasData && !lifetime.HasCompleteCostEstimate)
            {
                warning = true;
                long unpriced = Math.Max(0L, lifetime.TotalTokens - lifetime.PricedTokens);
                return unpriced > 0 ? "待补价 " + DisplayFormatting.FormatTokens(unpriced) : "部分模型待补价";
            }
            warning = false;
            if (currency != null && currency.ShowCny && currency.UsdToCnyRate.HasValue)
            {
                return "汇率 1 USD = " + currency.UsdToCnyRate.Value.ToString("0.00", CultureInfo.InvariantCulture) + " CNY";
            }
            if (ledgerUpdatedAtUtc.HasValue && (sourceMode == CostCardSourceMode.Antigravity || sourceMode == CostCardSourceMode.ClaudeCode))
            {
                return "本机估值更新 " + ledgerUpdatedAtUtc.Value.ToLocalTime().ToString("MM/dd HH:mm", CultureInfo.InvariantCulture);
            }
            return "本机 API 等价估值（非账单）";
        }

        private string FormatAntigravityCreditsLine()
        {
            if (antigravityCredits != null)
            {
                string amount = antigravityCredits.RemainingCredits.ToString("#,0.##", CultureInfo.CurrentCulture) + " Credits";
                if (antigravityCredits.ObservedAtUtc != default(DateTime))
                    return amount + " · " + antigravityCredits.ObservedAtUtc.ToLocalTime().ToString("MM/dd HH:mm", CultureInfo.InvariantCulture);
                return amount;
            }
            return antigravityCreditsLoading ? "读取中…" : "请打开并登录桌面版后刷新";
        }

#if USAGEPEEK_QA
        private string ResolveClaudePlanType()
        {
            if (claudeQuota != null && !string.IsNullOrWhiteSpace(claudeQuota.PlanType))
                return claudeQuota.PlanType.Trim();
            if (snapshot != null && !string.IsNullOrWhiteSpace(snapshot.PlanType))
                return snapshot.PlanType.Trim();
            return null;
        }
#endif

        private bool HasClaudeCreditBalance()
        {
            return snapshot != null &&
                (snapshot.UnlimitedCredits == true || snapshot.CreditBalance.HasValue || snapshot.HasCredits == true);
        }

        private bool HasClaudeResetCredits()
        {
            return snapshot != null &&
                (snapshot.RateLimitResetCreditsAvailable.HasValue ||
                 (snapshot.ResetCredits != null && snapshot.ResetCredits.Count > 0));
        }

        private string FormatClaudeCreditsText()
        {
            if (snapshot == null) return "—";
            if (snapshot.UnlimitedCredits == true) return "无限额度";
            if (snapshot.CreditBalance.HasValue)
                return DisplayFormatting.FormatCreditMoney(snapshot.CreditBalance.Value, currency);
            return snapshot.HasCredits == true ? "已启用" : "未启用";
        }

        private string FormatClaudeResetSummary()
        {
            int count = snapshot.RateLimitResetCreditsAvailable.HasValue
                ? snapshot.RateLimitResetCreditsAvailable.Value
                : (snapshot.ResetCredits == null ? 0 : snapshot.ResetCredits.Count);
            DateTime? nextExpiry = snapshot.GetNextResetCreditExpiryUtc(DateTime.UtcNow);
            string baseText = count + " 张可用";
            if (nextExpiry.HasValue)
                return baseText + " · " + nextExpiry.Value.ToLocalTime().ToString("yyyy年M月d日 HH:mm", CultureInfo.CurrentCulture) + " 到期";
            return baseText;
        }

        private string FormatClaudeAccountExtrasLine()
        {
            bool hasCredits = HasClaudeCreditBalance();
            bool hasReset = HasClaudeResetCredits();
            if (hasCredits && hasReset)
                return FormatClaudeCreditsText() + " · " + FormatClaudeResetSummary();
            if (hasCredits)
                return FormatClaudeCreditsText();
            if (hasReset)
                return FormatClaudeResetSummary();
            return string.Empty;
        }

#if USAGEPEEK_QA
        private static string FormatLifetimeCostNote(TokenPeriodSnapshot lifetime)
        {
            return lifetime != null && lifetime.HasData && !lifetime.HasCompleteCostEstimate
                ? "部分模型待补价"
                : "API 等价估值";
        }
#endif

        private static string FormatPeriodTokens(TokenPeriodSnapshot period)
        {
            return period != null && period.HasData
                ? DisplayFormatting.FormatTokens(period.TotalTokens)
                : "—";
        }

        private static string FormatDetailPeriodCost(TokenPeriodSnapshot period, CurrencyDisplayState cur)
        {
            if (period == null || !period.HasData) return "暂无数据";
            if (period.HasCompleteCostEstimate)
                return DisplayFormatting.FormatEstimatedMoney(period.EstimatedCostUsd, cur);
            if (period.PricedTokens > 0 || period.EstimatedCostUsd > 0m)
                return DisplayFormatting.FormatPartialEstimatedMoney(period.EstimatedCostUsd, cur);
            return "价格待补充";
        }

        private static string FormatPeriodCost(TokenPeriodSnapshot period, CurrencyDisplayState cur)
        {
            if (period == null || !period.HasData) return "—";
            if (!period.HasCompleteCostEstimate && period.PricedTokens <= 0 && period.EstimatedCostUsd <= 0m) return "价格待补充";
            string prefix = period.HasCompleteCostEstimate ? string.Empty : "≥";
            return GlassFormatting.FormatMoney(period.EstimatedCostUsd, cur, prefix);
        }
    }

    internal sealed class GlassHeatmapControl : Control
    {
        private const int Columns = 28;
        private const int Rows = 7;
        private readonly Dictionary<DateTime, long> allDailyTokens = new Dictionary<DateTime, long>();
        private readonly long[] cellTokens = new long[Columns * Rows];
        private DateTime gridStartDate;
        private long maxDayTokens;
        private long globalMaxTokens;
        private int endWeekOffset;
        private int maxEndWeekOffset = 24;
        private int hoveredIndex = -1;
        private bool scrubberHovered;
        private bool draggingScrubber;
        private float dragGrabOffsetX;

#if USAGEPEEK_QA
        internal int EndWeekOffsetForTesting { get { return endWeekOffset; } }
#endif

        public GlassHeatmapControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);
            BackColor = UiColors.Surface;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = "Token 活动热力图";
            RebuildAllDays(null, null);
            RebuildVisibleGrid();
        }

        public void SetSnapshot(UsageSnapshot snapshot)
        {
            Dictionary<DateTime, LocalUsageDay> localDays = snapshot != null && snapshot.LocalTokenUsage != null
                ? snapshot.LocalTokenUsage.DailyHistory : null;
            Dictionary<string, long> officialDays = snapshot != null && snapshot.AccountTokenUsage != null
                ? snapshot.AccountTokenUsage.DailyTokens : null;
            RebuildAllDays(localDays, officialDays);
            if (endWeekOffset > maxEndWeekOffset) endWeekOffset = maxEndWeekOffset;
            RebuildVisibleGrid();
            Invalidate();
        }

        public void SetLocalDays(IDictionary<DateTime, long> dailyTokens)
        {
            allDailyTokens.Clear();
            globalMaxTokens = 0;
            DateTime today = DateTime.Today;
            DateTime earliest = today.AddDays(-(Columns + 24) * 7);
            if (dailyTokens != null)
            {
                foreach (KeyValuePair<DateTime, long> pair in dailyTokens)
                {
                    if (pair.Value <= 0) continue;
                    DateTime d = pair.Key.Date;
                    if (d > today) continue;
                    allDailyTokens[d] = pair.Value;
                    if (pair.Value > globalMaxTokens) globalMaxTokens = pair.Value;
                    if (d < earliest) earliest = d;
                }
            }
            int spanWeeks = (int)Math.Ceiling(((today - earliest).TotalDays + 1d) / 7d);
            maxEndWeekOffset = Math.Max(24, Math.Min(104, Math.Max(0, spanWeeks - Columns)));
            if (endWeekOffset > maxEndWeekOffset) endWeekOffset = maxEndWeekOffset;
            RebuildVisibleGrid();
            Invalidate();
        }

        private void RebuildAllDays(Dictionary<DateTime, LocalUsageDay> localDays, Dictionary<string, long> officialDays)
        {
            allDailyTokens.Clear();
            globalMaxTokens = 0;
            DateTime today = DateTime.Today;
            DateTime earliest = today.AddDays(-(Columns + 24) * 7);
            if (localDays != null)
            {
                foreach (KeyValuePair<DateTime, LocalUsageDay> pair in localDays)
                {
                    if (pair.Value == null || pair.Value.TotalTokens <= 0) continue;
                    DateTime d = pair.Key.Date;
                    if (d > today) continue;
                    allDailyTokens[d] = pair.Value.TotalTokens;
                    if (pair.Value.TotalTokens > globalMaxTokens) globalMaxTokens = pair.Value.TotalTokens;
                    if (d < earliest) earliest = d;
                }
            }
            if (officialDays != null)
            {
                foreach (KeyValuePair<string, long> pair in officialDays)
                {
                    DateTime d;
                    if (pair.Value <= 0 || !DateTime.TryParseExact(pair.Key, "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                    d = d.Date;
                    if (d > today) continue;
                    allDailyTokens[d] = pair.Value;
                    if (pair.Value > globalMaxTokens) globalMaxTokens = pair.Value;
                    if (d < earliest) earliest = d;
                }
            }
            int spanWeeks = (int)Math.Ceiling(((today - earliest).TotalDays + 1d) / 7d);
            maxEndWeekOffset = Math.Max(24, Math.Min(104, Math.Max(0, spanWeeks - Columns)));
        }

        private void RebuildVisibleGrid()
        {
            Array.Clear(cellTokens, 0, cellTokens.Length);
            maxDayTokens = 0;
            DateTime today = DateTime.Today;
            int dow = ((int)today.DayOfWeek + 6) % 7;
            gridStartDate = today.AddDays(-dow - (Columns - 1 + endWeekOffset) * 7);

            for (int col = 0; col < Columns; col++)
            {
                for (int row = 0; row < Rows; row++)
                {
                    DateTime day = gridStartDate.AddDays(col * 7 + row);
                    if (day > today) continue;
                    long total;
                    if (allDailyTokens.TryGetValue(day, out total) && total > 0)
                    {
                        cellTokens[col * Rows + row] = total;
                        if (total > maxDayTokens) maxDayTokens = total;
                    }
                }
            }
            if (globalMaxTokens > 0) maxDayTokens = Math.Max(maxDayTokens, globalMaxTokens);
        }

        private void GetScrubberGeometry(int w, int h, out float trackX, out float trackW, out float scrubY, out float thumbX, out float thumbW)
        {
            const float topY = 2f;
            const float pitchY = 16.0f;
            trackX = 4f;
            trackW = Math.Max(10f, w - 8f);
            scrubY = Math.Min(h - 9, (int)Math.Round(topY + Rows * pitchY + 38f));
            float ratio = Columns / (float)(Columns + Math.Max(1, maxEndWeekOffset));
            thumbW = Math.Max(40f, Math.Min(trackW * 0.64f, trackW * Math.Max(0.24f, ratio)));
            float pos = maxEndWeekOffset <= 0 ? 1f : 1f - (endWeekOffset / (float)maxEndWeekOffset);
            thumbX = trackX + (trackW - thumbW) * UiMotion.Clamp01(pos);
        }

        private void SetWeekOffsetFromThumbX(float desiredThumbX, float trackX, float trackW, float thumbW)
        {
            float travel = Math.Max(1f, trackW - thumbW);
            float pos = UiMotion.Clamp01((desiredThumbX - trackX) / travel);
            int nextOffset = (int)Math.Round((1f - pos) * maxEndWeekOffset);
            nextOffset = Math.Max(0, Math.Min(maxEndWeekOffset, nextOffset));
            if (nextOffset != endWeekOffset)
            {
                endWeekOffset = nextOffset;
                RebuildVisibleGrid();
                Invalidate();
            }
        }

        private void ToLogical(int px, int py, out float lx, out float ly)
        {
            DpiAwareForm form = FindForm() as DpiAwareForm;
            float scale = form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
            lx = px / scale;
            ly = py / scale;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            float lx, ly;
            ToLogical(e.X, e.Y, out lx, out ly);
            int w = UiDrawing.LogicalWidth(this);
            int h = UiDrawing.LogicalHeight(this);
            float trackX, trackW, scrubY, thumbX, thumbW;
            GetScrubberGeometry(w, h, out trackX, out trackW, out scrubY, out thumbX, out thumbW);

            if (ly >= scrubY - 12f)
            {
                draggingScrubber = true;
                Capture = true;
                if (lx >= thumbX - 6f && lx <= thumbX + thumbW + 6f)
                    dragGrabOffsetX = lx - thumbX;
                else
                {
                    dragGrabOffsetX = thumbW * 0.5f;
                    SetWeekOffsetFromThumbX(lx - dragGrabOffsetX, trackX, trackW, thumbW);
                }
                hoveredIndex = -1;
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            float lx, ly;
            ToLogical(e.X, e.Y, out lx, out ly);
            int w = UiDrawing.LogicalWidth(this);
            int h = UiDrawing.LogicalHeight(this);
            float trackX, trackW, scrubY, thumbX, thumbW;
            GetScrubberGeometry(w, h, out trackX, out trackW, out scrubY, out thumbX, out thumbW);

            if (draggingScrubber)
            {
                SetWeekOffsetFromThumbX(lx - dragGrabOffsetX, trackX, trackW, thumbW);
                return;
            }

            bool onScrub = ly >= scrubY - 10f;
            int next = onScrub ? -1 : HitTestCell(e.X, e.Y);
            bool changed = onScrub != scrubberHovered || next != hoveredIndex;
            scrubberHovered = onScrub;
            hoveredIndex = next;
            Cursor targetCursor = onScrub ? Cursors.SizeWE : Cursors.Hand;
            if (Cursor != targetCursor) Cursor = targetCursor;
            if (changed) Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (draggingScrubber)
            {
                draggingScrubber = false;
                Capture = false;
                Invalidate();
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (draggingScrubber)
            {
                draggingScrubber = false;
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int step = e.Delta > 0 ? -2 : 2;
            int next = Math.Max(0, Math.Min(maxEndWeekOffset, endWeekOffset + step));
            if (next != endWeekOffset)
            {
                endWeekOffset = next;
                RebuildVisibleGrid();
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            bool changed = hoveredIndex >= 0 || scrubberHovered;
            hoveredIndex = -1;
            scrubberHovered = false;
            if (Cursor != Cursors.Hand) Cursor = Cursors.Hand;
            if (changed) Invalidate();
        }

        private static void GetVerticalMetrics(int h, out float pitchY, out float cellH, out int monthY)
        {
            const float topY = 2f;
            if (h >= 166)
            {
                pitchY = 16.0f;
                cellH = 12.2f;
                monthY = (int)Math.Round(topY + Rows * pitchY + 8f);
                return;
            }
            float avail = Math.Max(63f, h - 42f);
            pitchY = Math.Min(16.0f, avail / Rows);
            cellH = Math.Max(7.2f, Math.Min(12.2f, pitchY - 3.2f));
            monthY = (int)Math.Round(topY + Rows * pitchY + 3f);
        }

        private int HitTestCell(int px, int py)
        {
            float lx, ly;
            ToLogical(px, py, out lx, out ly);
            int w = UiDrawing.LogicalWidth(this);
            int h = UiDrawing.LogicalHeight(this);
            float pitchY, cellH;
            int monthY;
            GetVerticalMetrics(h, out pitchY, out cellH, out monthY);
            float cellPitch = w / (float)Columns;
            int col = (int)Math.Floor(lx / cellPitch);
            int row = (int)Math.Floor((ly - 2f) / pitchY);
            if (col < 0 || col >= Columns || row < 0 || row >= Rows) return -1;
            DateTime day = gridStartDate.AddDays(col * 7 + row);
            if (day > DateTime.Today) return -1;
            return col * Rows + row;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int w = UiDrawing.LogicalWidth(this);
            int h = UiDrawing.LogicalHeight(this);
            if (w < 60 || h < 60) { g.Restore(state); return; }

            float pitchX = w / (float)Columns;
            float cellW = Math.Max(7f, Math.Min(13.0f, pitchX - 3.4f));
            float pitchY, cellH;
            int monthY;
            GetVerticalMetrics(h, out pitchY, out cellH, out monthY);
            float topY = 2f;
            DateTime today = DateTime.Today;
            bool dark = UiTheme.IsDark;

            Color[] ramp = dark
                ? new[]
                {
                    Color.FromArgb(24, 255, 255, 255),
                    Color.FromArgb(255, 14, 54, 104),
                    Color.FromArgb(255, 18, 94, 174),
                    Color.FromArgb(255, 26, 138, 236),
                    Color.FromArgb(255, 72, 182, 255),
                    Color.FromArgb(255, 162, 222, 255)
                }
                : new[]
                {
                    Color.FromArgb(22, 15, 23, 42),
                    Color.FromArgb(255, 190, 222, 255),
                    Color.FromArgb(255, 126, 188, 255),
                    Color.FromArgb(255, 56, 150, 255),
                    Color.FromArgb(255, 16, 112, 228),
                    Color.FromArgb(255, 10, 74, 174)
                };

            for (int col = 0; col < Columns; col++)
            {
                for (int row = 0; row < Rows; row++)
                {
                    DateTime day = gridStartDate.AddDays(col * 7 + row);
                    if (day > today) continue;
                    int idx = col * Rows + row;
                    long tokens = cellTokens[idx];
                    int tier = ResolveTier(tokens, maxDayTokens);
                    float cx = col * pitchX + (pitchX - cellW) * 0.5f;
                    float cy = topY + row * pitchY;
                    RectangleF cell = new RectangleF(cx, cy, cellW, cellH);

                    if (dark && tier >= 4)
                    {
                        RectangleF bloom = RectangleF.Inflate(cell, 1.6f, 1.6f);
                        using (GraphicsPath bp = UiDrawing.RoundedRectangleF(bloom, 3.4f))
                        using (SolidBrush bb = new SolidBrush(Color.FromArgb(tier == 5 ? 66 : 40, 68, 184, 255)))
                            g.FillPath(bb, bp);
                    }
                    using (GraphicsPath cp = UiDrawing.RoundedRectangleF(cell, 2.8f))
                    using (SolidBrush cb = new SolidBrush(ramp[tier]))
                    {
                        g.FillPath(cb, cp);
                        if (idx == hoveredIndex)
                        using (Pen hp = new Pen(dark ? Color.White : UiColors.Text, 1.3f))
                            g.DrawPath(hp, cp);
                    }
                }
            }

            float trackX, trackW, scrubY, thumbX, thumbW;
            GetScrubberGeometry(w, h, out trackX, out trackW, out scrubY, out thumbX, out thumbW);
            float trackH = 4f;
            float thumbH = (scrubberHovered || draggingScrubber) ? 5.2f : 4f;
            float thumbY = scrubY - (thumbH - trackH) * 0.5f;
            using (GraphicsPath track = UiDrawing.RoundedRectangleF(new RectangleF(trackX, scrubY, trackW, trackH), trackH * 0.5f))
            using (SolidBrush tb = new SolidBrush(dark ? Color.FromArgb(28, 255, 255, 255) : Color.FromArgb(24, 15, 23, 42)))
                g.FillPath(tb, track);
            using (GraphicsPath thumb = UiDrawing.RoundedRectangleF(new RectangleF(thumbX, thumbY, thumbW, thumbH), thumbH * 0.5f))
            using (SolidBrush hb = new SolidBrush(draggingScrubber
                ? UiColors.Accent
                : scrubberHovered
                    ? (dark ? Color.FromArgb(170, 255, 255, 255) : Color.FromArgb(132, 15, 23, 42))
                    : (dark ? Color.FromArgb(104, 255, 255, 255) : Color.FromArgb(80, 15, 23, 42))))
                g.FillPath(hb, thumb);

            g.Restore(state);

            int monthH = h < 166 ? 18 : 22;
            TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            int lastMonth = -1;
            int lastLabelRight = -100;
            bool showRightInfo = (hoveredIndex >= 0 && hoveredIndex < cellTokens.Length) || endWeekOffset > 0;
            int monthMaxX = showRightInfo ? (w - 148) : w;
            for (int col = 0; col < Columns; col++)
            {
                DateTime colDate = gridStartDate.AddDays(col * 7);
                if (col == 0 && colDate.Day > 20)
                {
                    lastMonth = colDate.Month;
                    continue;
                }
                if (colDate.Month != lastMonth)
                {
                    lastMonth = colDate.Month;
                    int labelX = (int)Math.Round(col * pitchX);
                    if (labelX >= lastLabelRight + 6 && labelX + 30 <= monthMaxX)
                    {
                        UiDrawing.DrawCrispText(this, g, colDate.Month + "月", "Microsoft YaHei UI", h < 166 ? 8.8f : 9.4f, FontStyle.Regular,
                            UiColors.Muted, new Rectangle(labelX, monthY, 34, monthH), center);
                        lastLabelRight = labelX + 32;
                    }
                }
            }

            if (hoveredIndex >= 0 && hoveredIndex < cellTokens.Length)
            {
                int col = hoveredIndex / Rows;
                int row = hoveredIndex % Rows;
                DateTime day = gridStartDate.AddDays(col * 7 + row);
                long tokens = cellTokens[hoveredIndex];
                string tip = day.ToString("MM/dd", CultureInfo.InvariantCulture) + " · " +
                    (tokens > 0 ? DisplayFormatting.FormatTokens(tokens) + " Token" : "无记录");
                UiDrawing.DrawCrispText(this, g, tip, "Microsoft YaHei UI", 9.2f, FontStyle.Bold,
                    UiColors.Text, new Rectangle(w - 168, monthY, 166, 22),
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            }
            else if (endWeekOffset > 0)
            {
                DateTime endDay = gridStartDate.AddDays(Columns * 7 - 1);
                if (endDay > today) endDay = today;
                string span = gridStartDate.ToString("yyyy/MM", CultureInfo.InvariantCulture) + " – " +
                    endDay.ToString("yyyy/MM", CultureInfo.InvariantCulture);
                UiDrawing.DrawCrispText(this, g, span, "Segoe UI", 9.0f, FontStyle.Bold,
                    draggingScrubber ? UiColors.Accent : UiColors.Secondary,
                    new Rectangle(w - 148, monthY, 146, 22),
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            }
        }

        private static int ResolveTier(long tokens, long max)
        {
            if (tokens <= 0 || max <= 0) return 0;
            double ratio = Math.Sqrt((double)tokens / max);
            if (ratio >= 0.85d) return 5;
            if (ratio >= 0.62d) return 4;
            if (ratio >= 0.38d) return 3;
            if (ratio >= 0.16d) return 2;
            return 1;
        }
    }
}
