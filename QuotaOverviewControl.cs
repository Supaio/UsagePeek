using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace UsagePeek
{
    internal static class QuotaOverviewFormatting
    {
        public static string FormatRemainingPercent(QuotaOverviewWindow window)
        {
            if (window == null) return "—";
            decimal exact = Math.Max(0m, Math.Min(100m, window.RemainingPercent));
            if (exact == 0m) return "0%";
            if (exact > 0m && exact < 1m) return "<1%";
            decimal rounded = Math.Round(exact, 2, MidpointRounding.AwayFromZero);
            if (exact < 100m && rounded >= 100m) rounded = 99.99m;
            return rounded.ToString("0.##", CultureInfo.InvariantCulture) + "%";
        }

        public static string FormatStatusLabel(QuotaOverviewStatus status)
        {
            switch (status)
            {
                case QuotaOverviewStatus.Available: return "充足";
                case QuotaOverviewStatus.Low: return "偏低";
                case QuotaOverviewStatus.Exhausted: return "已耗尽";
                case QuotaOverviewStatus.AwaitingSync: return "待同步";
                default: return "未读取";
            }
        }

        public static Color ResolveStatusColor(QuotaOverviewStatus status)
        {
            switch (status)
            {
                case QuotaOverviewStatus.Available: return UiColors.Success;
                case QuotaOverviewStatus.Low: return UiColors.Warning;
                case QuotaOverviewStatus.Exhausted: return UiColors.Danger;
                case QuotaOverviewStatus.AwaitingSync: return UiColors.Warning;
                default: return UiColors.Muted;
            }
        }

        public static bool TryResolveUtc(DateTime? raw, out DateTime utc)
        {
            utc = default(DateTime);
            if (!raw.HasValue) return false;
            return TryResolveUtc(raw.Value, out utc);
        }

        public static bool TryResolveUtc(DateTime raw, out DateTime utc)
        {
            utc = default(DateTime);
            if (raw == DateTime.MinValue || raw == DateTime.MaxValue) return false;
            DateTime normalized = raw.Kind == DateTimeKind.Local
                ? raw.ToUniversalTime()
                : DateTime.SpecifyKind(raw, DateTimeKind.Utc);
            if (normalized.Year <= 1970) return false;
            utc = normalized;
            return true;
        }

        public static string FormatObservedLocalTime(DateTime? observedAtUtc, DateTime nowUtc)
        {
            DateTime utc;
            if (!TryResolveUtc(observedAtUtc, out utc)) return "未同步";
            DateTime local = utc.ToLocalTime();
            DateTime today = nowUtc.ToLocalTime().Date;
            if (local.Date == today)
            {
                return "同步 " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
            }
            return "同步 " + local.ToString("M/d HH:mm", CultureInfo.InvariantCulture);
        }

        public static string FormatLocalClock(DateTime resetUtc, DateTime nowUtc)
        {
            DateTime local = resetUtc.ToLocalTime();
            DateTime today = nowUtc.ToLocalTime().Date;
            if (local.Date == today)
            {
                return "今天 " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
            }
            if (local.Date == today.AddDays(1))
            {
                return "明天 " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
            }
            return local.ToString("M/d HH:mm", CultureInfo.InvariantCulture);
        }

        public static string FormatShortClock(DateTime resetUtc, DateTime nowUtc)
        {
            DateTime local = resetUtc.ToLocalTime();
            DateTime today = nowUtc.ToLocalTime().Date;
            if (local.Date == today)
            {
                return local.ToString("HH:mm", CultureInfo.InvariantCulture);
            }
            return local.ToString("M/d HH:mm", CultureInfo.InvariantCulture);
        }

        public static string FormatCountdown(TimeSpan remaining)
        {
            if (remaining <= TimeSpan.Zero) return "待同步";
            long totalSeconds = (long)Math.Floor(remaining.TotalSeconds);
            long totalHours = totalSeconds / 3600L;
            long minutes = (totalSeconds % 3600L) / 60L;
            long seconds = totalSeconds % 60L;
            if (totalHours >= 24L)
            {
                long days = totalHours / 24L;
                long hours = totalHours % 24L;
                return string.Format(CultureInfo.InvariantCulture,
                    "{0}天{1:00}:{2:00}", days, hours, minutes);
            }
            return string.Format(CultureInfo.InvariantCulture,
                "{0:00}:{1:00}:{2:00}", totalHours, minutes, seconds);
        }

        public static string FormatResetDetail(QuotaOverviewWindow window, DateTime nowUtc, bool compact)
        {
            if (window == null) return "—";
            QuotaOverviewStatus status = window.GetStatus(nowUtc);
            DateTime resetUtc;
            bool hasReset = TryResolveUtc(window.ResetsAtUtc, out resetUtc);
            if (hasReset && resetUtc <= nowUtc)
            {
                return compact ? "待同步" : "已到点 · 待同步";
            }

            if (status == QuotaOverviewStatus.AwaitingSync)
            {
                if (!hasReset) return "待同步";
                return compact
                    ? "待同步"
                    : "待同步 · " + FormatShortClock(resetUtc, nowUtc);
            }

            if (status == QuotaOverviewStatus.Unavailable)
            {
                return "—";
            }

            if (!hasReset)
            {
                if (status == QuotaOverviewStatus.Exhausted) return "已耗尽";
                if (status == QuotaOverviewStatus.Low) return "偏低";
                return "—";
            }

            string countdown = FormatCountdown(resetUtc - nowUtc);
            if (status == QuotaOverviewStatus.Exhausted)
            {
                return compact ? countdown + " 后重置" : "已耗尽 · " + countdown;
            }
            if (status == QuotaOverviewStatus.Low)
            {
                return compact ? countdown + " 后重置" : "偏低 · " + countdown;
            }
            if (compact)
            {
                return countdown + " 后重置";
            }
            return countdown + " · " + FormatShortClock(resetUtc, nowUtc);
        }

        public static string FormatWindowTag(QuotaOverviewEntry entry, QuotaOverviewWindow window)
        {
            if (entry == null || window == null) return string.Empty;
            if (ReferenceEquals(window, entry.FiveHours)) return "5h";
            if (ReferenceEquals(window, entry.Weekly)) return "7d";
            return string.Empty;
        }
    }

    internal sealed class QuotaOverviewEntryEventArgs : EventArgs
    {
        public QuotaOverviewEntry Entry { get; private set; }

        public QuotaOverviewEntryEventArgs(QuotaOverviewEntry entry)
        {
            Entry = entry;
        }
    }

    internal sealed class GlassQuotaOverviewControl : Control
    {
        private const int SummaryCardHeight = 64;
        private const int SectionGap = 10;
        private const int RowHeight = 86;
        private const int RowGap = 8;

        private readonly List<QuotaOverviewEntry> entries = new List<QuotaOverviewEntry>();
        private readonly Dictionary<QuotaOverviewSource, Bitmap> sourceArtworks =
            new Dictionary<QuotaOverviewSource, Bitmap>();
        private readonly Dictionary<QuotaOverviewSource, Rectangle> sourceCrops =
            new Dictionary<QuotaOverviewSource, Rectangle>();
        private readonly Dictionary<QuotaOverviewSource, Bitmap> bakedIcons =
            new Dictionary<QuotaOverviewSource, Bitmap>();
        private float bakedIconDpiScale;

        private QuotaOverviewSnapshot snapshot;
        private bool loading;
        private string loadError;
        private int hoveredIndex = -1;
        private int pressedIndex = -1;
        private int focusedIndex = -1;

        public event EventHandler<QuotaOverviewEntryEventArgs> EntryActivated;
        public event MouseEventHandler BackgroundDragRequested;

        public GlassQuotaOverviewControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.Selectable |
                ControlStyles.UserPaint, true);
            BackColor = UiColors.Background;
            TabStop = true;
            AccessibleRole = AccessibleRole.List;
            AccessibleName = "多平台额度总览";
            AccessibleDescription = "按上下方向键选择平台，按 Enter 打开对应详情";
            LoadProviderArtworks();
        }

        public int EntryCount
        {
            get { return entries.Count; }
        }

        public bool HasSnapshot
        {
            get { return snapshot != null; }
        }

#if USAGEPEEK_QA
        internal int FocusedIndexForTesting
        {
            get { return focusedIndex; }
        }

        internal string NextResetSummaryForTesting
        {
            get
            {
                DateTime nowUtc = DateTime.UtcNow;
                QuotaOverviewReset next = snapshot == null ? null : snapshot.GetNextReset(nowUtc);
                if (next == null || next.Entry == null) return "最早重置 · —";
                string tag = QuotaOverviewFormatting.FormatWindowTag(next.Entry, next.Window);
                string label = string.IsNullOrEmpty(tag) ? next.Entry.Label : next.Entry.Label + " · " + tag;
                DateTime resetUtc;
                if (!QuotaOverviewFormatting.TryResolveUtc(next.ResetsAtUtc, out resetUtc) || resetUtc <= nowUtc)
                    return "最早重置 · " + label + " · 待同步";
                return "最早重置 · " + label + " · " +
                    QuotaOverviewFormatting.FormatCountdown(resetUtc - nowUtc) + " · " +
                    QuotaOverviewFormatting.FormatLocalClock(resetUtc, nowUtc);
            }
        }

        internal string FormatEntrySummaryForTesting(int index)
        {
            if (index < 0 || index >= entries.Count) return string.Empty;
            DateTime nowUtc = DateTime.UtcNow;
            QuotaOverviewEntry entry = entries[index];
            string status = QuotaOverviewFormatting.FormatStatusLabel(entry.GetStatus(nowUtc));
            string five = entry.FiveHours == null ? "—" : QuotaOverviewFormatting.FormatRemainingPercent(entry.FiveHours);
            string week = entry.Weekly == null ? "—" : QuotaOverviewFormatting.FormatRemainingPercent(entry.Weekly);
            string sync = QuotaOverviewFormatting.FormatObservedLocalTime(entry.ObservedAtUtc, nowUtc);
            return entry.Label + " | " + status + " | 5h " + five + " | 7d " + week + " | " + sync;
        }

        internal void ActivateEntryForTesting(int index)
        {
            if (index >= 0 && index < entries.Count)
            {
                focusedIndex = index;
                RaiseEntryActivated(entries[index]);
            }
        }
#endif

        public void SetLoading(bool value)
        {
            if (loading == value) return;
            loading = value;
            Invalidate();
        }

        public void SetLoadError(string message)
        {
            loading = false;
            loadError = message;
            Invalidate();
        }

        public void SetSnapshot(QuotaOverviewSnapshot value)
        {
            loading = false;
            loadError = null;
            snapshot = value;
            entries.Clear();
            if (value != null && value.Entries != null)
            {
                foreach (QuotaOverviewEntry entry in value.Entries)
                {
                    if (entry != null) entries.Add(entry);
                }
            }
            if (entries.Count == 0)
            {
                hoveredIndex = -1;
                pressedIndex = -1;
                focusedIndex = -1;
            }
            else
            {
                if (hoveredIndex >= entries.Count) hoveredIndex = -1;
                if (pressedIndex >= entries.Count) pressedIndex = -1;
                if (focusedIndex >= entries.Count) focusedIndex = entries.Count - 1;
            }
            UpdateAccessibilityDescription();
            Invalidate();
        }

        private void UpdateAccessibilityDescription()
        {
            if (entries.Count == 0)
            {
                AccessibleDescription = loading ? "正在读取多平台额度总览" : "暂无可显示的平台额度";
                return;
            }
            DateTime nowUtc = DateTime.UtcNow;
            QuotaOverviewReset next = snapshot == null ? null : snapshot.GetNextReset(nowUtc);
            string summary = "共 " + entries.Count + " 组额度";
            DateTime resetUtc;
            if (next != null && next.Entry != null &&
                QuotaOverviewFormatting.TryResolveUtc(next.ResetsAtUtc, out resetUtc) &&
                resetUtc > nowUtc)
            {
                string tag = QuotaOverviewFormatting.FormatWindowTag(next.Entry, next.Window);
                summary += "，最早重置：" + next.Entry.Label + (string.IsNullOrEmpty(tag) ? string.Empty : " " + tag) +
                    " " + QuotaOverviewFormatting.FormatLocalClock(resetUtc, nowUtc);
            }
            AccessibleDescription = summary + "。使用上下方向键选择平台，按 Enter 打开详情。";
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new OverviewAccessibleObject(this);
        }

        private sealed class OverviewAccessibleObject : ControlAccessibleObject
        {
            private readonly GlassQuotaOverviewControl owner;

            public OverviewAccessibleObject(GlassQuotaOverviewControl control)
                : base(control)
            {
                owner = control;
            }

            public override int GetChildCount()
            {
                return owner.entries.Count;
            }

            public override AccessibleObject GetChild(int index)
            {
                if (index < 0 || index >= owner.entries.Count) return null;
                return new OverviewRowAccessibleObject(this, owner, index);
            }
        }

        private sealed class OverviewRowAccessibleObject : AccessibleObject
        {
            private readonly AccessibleObject parent;
            private readonly GlassQuotaOverviewControl owner;
            private readonly int index;

            public OverviewRowAccessibleObject(
                AccessibleObject parentObject,
                GlassQuotaOverviewControl control,
                int rowIndex)
            {
                parent = parentObject;
                owner = control;
                index = rowIndex;
            }

            public override AccessibleObject Parent { get { return parent; } }
            public override AccessibleRole Role { get { return AccessibleRole.ListItem; } }
            public override string DefaultAction { get { return "查看详情"; } }

            public override string Name
            {
                get
                {
                    if (index < 0 || index >= owner.entries.Count) return string.Empty;
                    DateTime nowUtc = DateTime.UtcNow;
                    QuotaOverviewEntry entry = owner.entries[index];
                    string text = (entry.Label ?? string.Empty) + "，" +
                        QuotaOverviewFormatting.FormatStatusLabel(entry.GetStatus(nowUtc));
                    if (entry.FiveHours != null)
                    {
                        text += "，5 小时剩余 " + QuotaOverviewFormatting.FormatRemainingPercent(entry.FiveHours) +
                            " " + QuotaOverviewFormatting.FormatResetDetail(entry.FiveHours, nowUtc, true);
                    }
                    if (entry.Weekly != null)
                    {
                        text += "，7 天剩余 " + QuotaOverviewFormatting.FormatRemainingPercent(entry.Weekly) +
                            " " + QuotaOverviewFormatting.FormatResetDetail(entry.Weekly, nowUtc, true);
                    }
                    text += "，" + QuotaOverviewFormatting.FormatObservedLocalTime(entry.ObservedAtUtc, nowUtc);
                    return text;
                }
            }

            public override AccessibleStates State
            {
                get
                {
                    AccessibleStates state = AccessibleStates.Focusable | AccessibleStates.Selectable;
                    if (owner.Focused && owner.focusedIndex == index)
                        state |= AccessibleStates.Focused | AccessibleStates.Selected;
                    return state;
                }
            }

            public override Rectangle Bounds
            {
                get
                {
                    if (!owner.IsHandleCreated || owner.IsDisposed) return Rectangle.Empty;
                    Rectangle logical = owner.GetRowLogicalRect(index, UiDrawing.LogicalWidth(owner), UiDrawing.LogicalHeight(owner));
                    if (logical.IsEmpty) return Rectangle.Empty;
                    float scale = owner.ResolveDpiScale();
                    Rectangle client = new Rectangle(
                        (int)Math.Round(logical.X * scale),
                        (int)Math.Round(logical.Y * scale),
                        (int)Math.Round(logical.Width * scale),
                        (int)Math.Round(logical.Height * scale));
                    return owner.RectangleToScreen(client);
                }
            }

            public override void Select(AccessibleSelection flags)
            {
                if (index < 0 || index >= owner.entries.Count) return;
                if ((flags & AccessibleSelection.TakeFocus) != 0) owner.Focus();
                owner.focusedIndex = index;
                owner.Invalidate();
            }

            public override void DoDefaultAction()
            {
                if (index < 0 || index >= owner.entries.Count) return;
                if (owner.IsHandleCreated)
                {
                    owner.BeginInvoke((MethodInvoker)delegate
                    {
                        if (!owner.IsDisposed && index < owner.entries.Count)
                            owner.RaiseEntryActivated(owner.entries[index]);
                    });
                }
                else
                {
                    owner.RaiseEntryActivated(owner.entries[index]);
                }
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Up || code == Keys.Down || code == Keys.Home ||
                code == Keys.End || code == Keys.Enter || code == Keys.Space)
            {
                return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            if (entries.Count > 0 && focusedIndex < 0)
            {
                focusedIndex = 0;
            }
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (entries.Count == 0) return;

            if (e.KeyCode == Keys.Down)
            {
                focusedIndex = focusedIndex < 0 ? 0 : (focusedIndex + 1) % entries.Count;
                NotifyRowFocus(focusedIndex);
                Invalidate();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Up)
            {
                focusedIndex = focusedIndex <= 0 ? entries.Count - 1 : focusedIndex - 1;
                NotifyRowFocus(focusedIndex);
                Invalidate();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Home)
            {
                focusedIndex = 0;
                NotifyRowFocus(focusedIndex);
                Invalidate();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.End)
            {
                focusedIndex = entries.Count - 1;
                NotifyRowFocus(focusedIndex);
                Invalidate();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                int target = focusedIndex >= 0 && focusedIndex < entries.Count ? focusedIndex : 0;
                e.Handled = true;
                e.SuppressKeyPress = true;
                RaiseEntryActivated(entries[target]);
            }
        }

        private void NotifyRowFocus(int index)
        {
            if (IsHandleCreated && index >= 0 && index < entries.Count)
            {
                AccessibilityNotifyClients(AccessibleEvents.Focus, index);
                AccessibilityNotifyClients(AccessibleEvents.Selection, index);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hit = HitTestRow(e.Location);
            if (hit != hoveredIndex)
            {
                hoveredIndex = hit;
                Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoveredIndex != -1 || pressedIndex != -1)
            {
                hoveredIndex = -1;
                pressedIndex = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int hit = HitTestRow(e.Location);
            if (hit >= 0)
            {
                pressedIndex = hit;
                focusedIndex = hit;
                Focus();
                Invalidate();
                return;
            }
            MouseEventHandler drag = BackgroundDragRequested;
            if (drag != null) drag(this, e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int pressed = pressedIndex;
            pressedIndex = -1;
            int hit = HitTestRow(e.Location);
            Invalidate();
            if (pressed >= 0 && pressed == hit && pressed < entries.Count)
            {
                RaiseEntryActivated(entries[pressed]);
            }
        }

        private void RaiseEntryActivated(QuotaOverviewEntry entry)
        {
            if (entry == null) return;
            EventHandler<QuotaOverviewEntryEventArgs> handler = EntryActivated;
            if (handler != null) handler(this, new QuotaOverviewEntryEventArgs(entry));
        }

        private float ResolveDpiScale()
        {
            DpiAwareForm form = FindForm() as DpiAwareForm;
            return form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
        }

        private int HitTestRow(Point clientPoint)
        {
            if (entries.Count == 0) return -1;
            float scale = ResolveDpiScale();
            float lx = clientPoint.X / scale;
            float ly = clientPoint.Y / scale;
            int w = UiDrawing.LogicalWidth(this);
            int h = UiDrawing.LogicalHeight(this);
            for (int i = 0; i < entries.Count; i++)
            {
                Rectangle row = GetRowLogicalRect(i, w, h);
                if (!row.IsEmpty && lx >= row.Left && lx <= row.Right && ly >= row.Top && ly <= row.Bottom)
                    return i;
            }
            return -1;
        }

        private Rectangle GetRowLogicalRect(int index, int logicalWidth, int logicalHeight)
        {
            if (index < 0 || index >= entries.Count || logicalWidth < 40) return Rectangle.Empty;
            int listTop = SummaryCardHeight + SectionGap;
            int count = entries.Count;
            int available = Math.Max(64, logicalHeight - listTop);
            int gap = count >= 5 && available < count * RowHeight + (count - 1) * RowGap ? 6 : RowGap;
            int rowH = RowHeight;
            int needed = count * rowH + (count - 1) * gap;
            if (needed > available && count > 0)
            {
                rowH = Math.Max(68, (available - (count - 1) * gap) / count);
            }
            int y = listTop + index * (rowH + gap);
            return new Rectangle(0, y, logicalWidth, rowH);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int w = UiDrawing.LogicalWidth(this);
            int h = UiDrawing.LogicalHeight(this);
            if (w < 60 || h < 60) return;

            DateTime nowUtc = DateTime.UtcNow;
            PaintSummaryCard(g, w, nowUtc);

            if (entries.Count == 0)
            {
                PaintEmptyState(g, w, h);
                return;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                Rectangle row = GetRowLogicalRect(i, w, h);
                if (row.IsEmpty) continue;
                PaintEntryRow(g, row, entries[i], i, nowUtc);
            }
        }

        private void PaintSummaryCard(Graphics g, int w, DateTime nowUtc)
        {
            QuotaOverviewReset next = snapshot == null ? null : snapshot.GetNextReset(nowUtc);
            DateTime resetUtc = default(DateTime);
            bool hasReset = next != null && next.Entry != null &&
                QuotaOverviewFormatting.TryResolveUtc(next.ResetsAtUtc, out resetUtc);
            bool resetArrived = hasReset && resetUtc <= nowUtc;

            int exhaustedCount = 0;
            int lowCount = 0;
            int awaitingCount = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                QuotaOverviewStatus st = entries[i].GetStatus(nowUtc);
                if (st == QuotaOverviewStatus.Exhausted) exhaustedCount++;
                else if (st == QuotaOverviewStatus.Low) lowCount++;
                else if (st == QuotaOverviewStatus.AwaitingSync) awaitingCount++;
            }

            Color accentColor = exhaustedCount > 0 ? UiColors.Danger
                : (lowCount > 0 || awaitingCount > 0) ? UiColors.Warning
                : entries.Count > 0 ? UiColors.Success : UiColors.Accent;

            GraphicsState state = g.Save();
            UiDrawing.BeginLogicalPaint(this, g);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF card = new RectangleF(0.5f, 0.5f, w - 1.5f, SummaryCardHeight - 1.5f);
            UiDrawing.DrawGlassCard(g, card, 14f, 0f);
            using (GraphicsPath bar = UiDrawing.RoundedRectangleF(new RectangleF(6f, 12f, 3f, SummaryCardHeight - 24f), 1.5f))
            using (SolidBrush barBrush = new SolidBrush(accentColor))
                g.FillPath(barBrush, bar);
            g.Restore(state);

            TextFormatFlags left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            TextFormatFlags right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

            int leftX = 18;
            int rightColW = Math.Min(210, Math.Max(136, (int)(w * 0.42f)));
            int leftColW = Math.Max(100, w - leftX - rightColW - 18);

            // Top-left kicker + factual attention summary (never aggregates percentages)
            string subSummary = BuildAttentionSummary(exhaustedCount, lowCount, awaitingCount);
            string kicker = string.IsNullOrEmpty(subSummary) ? "最早重置" : "最早重置 · " + subSummary;
            UiDrawing.DrawCrispText(this, g, kicker, "Microsoft YaHei UI", 8.8f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(leftX, 9, leftColW, 20), left);

            if (hasReset)
            {
                string winTag = QuotaOverviewFormatting.FormatWindowTag(next.Entry, next.Window);
                string targetLabel = string.IsNullOrEmpty(winTag)
                    ? (next.Entry.Label ?? "—")
                    : (next.Entry.Label ?? "—") + " · " + winTag;
                UiDrawing.DrawCrispText(this, g, targetLabel, "Microsoft YaHei UI", 11.4f, FontStyle.Bold,
                    UiColors.Text, new Rectangle(leftX, 30, leftColW, 24), left);

                string countdown = resetArrived
                    ? "已到点 · 待同步"
                    : QuotaOverviewFormatting.FormatCountdown(resetUtc - nowUtc) + " 后重置";
                Color countdownColor = resetArrived ? UiColors.Warning : UiColors.Accent;
                UiDrawing.DrawCrispText(this, g, countdown, "Microsoft YaHei UI", 11.6f, FontStyle.Bold,
                    countdownColor, new Rectangle(w - 14 - rightColW, 10, rightColW, 24), right);

                string clockText = QuotaOverviewFormatting.FormatLocalClock(resetUtc, nowUtc);
                UiDrawing.DrawCrispText(this, g, clockText, "Microsoft YaHei UI", 8.8f, FontStyle.Regular,
                    UiColors.Secondary, new Rectangle(w - 14 - rightColW, 35, rightColW, 19), right);
            }
            else
            {
                bool hasAvailableWindow = false;
                for (int i = 0; i < entries.Count; i++)
                {
                    if ((entries[i].FiveHours != null && entries[i].FiveHours.GetStatus(nowUtc) == QuotaOverviewStatus.Available) ||
                        (entries[i].Weekly != null && entries[i].Weekly.GetStatus(nowUtc) == QuotaOverviewStatus.Available))
                    {
                        hasAvailableWindow = true;
                        break;
                    }
                }
                string emptyHeadline = loading && entries.Count == 0 ? "正在读取本地额度快照…"
                    : !string.IsNullOrEmpty(loadError) ? loadError
                    : hasAvailableWindow ? "当前暂无待重置窗口"
                    : awaitingCount > 0 ? "重置时间待同步确认"
                    : "暂无可确认的窗口重置时间";
                UiDrawing.DrawCrispText(this, g, emptyHeadline, "Microsoft YaHei UI", 10.6f, FontStyle.Bold,
                    UiColors.Secondary, new Rectangle(leftX, 30, leftColW, 24), left);
                UiDrawing.DrawCrispText(this, g, "—", "Segoe UI", 13.0f, FontStyle.Bold,
                    UiColors.Muted, new Rectangle(w - 14 - rightColW, 16, rightColW, 32), right);
            }
        }

        private string BuildAttentionSummary(int exhaustedCount, int lowCount, int awaitingCount)
        {
            if (entries.Count == 0) return string.Empty;
            if (exhaustedCount > 0) return exhaustedCount + " 组已耗尽";
            if (lowCount > 0 && awaitingCount > 0) return lowCount + " 组偏低 / " + awaitingCount + " 组待同步";
            if (lowCount > 0) return lowCount + " 组偏低";
            if (awaitingCount > 0) return awaitingCount + " 组待同步";
            return "全部状态正常";
        }

        private void PaintEmptyState(Graphics g, int w, int h)
        {
            int top = SummaryCardHeight + SectionGap;
            int cardH = Math.Min(120, Math.Max(76, h - top));
            GraphicsState state = g.Save();
            UiDrawing.BeginLogicalPaint(this, g);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            UiDrawing.DrawGlassCard(g, new RectangleF(0.5f, top + 0.5f, w - 1.5f, cardH - 1.5f), 14f, 0f);
            g.Restore(state);

            TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            string message = loading ? "正在读取各平台本地额度…"
                : !string.IsNullOrEmpty(loadError) ? loadError
                : "暂未读取到任何平台额度，点击右下角刷新或切换到对应来源接入";
            UiDrawing.DrawCrispText(this, g, message, "Microsoft YaHei UI", 9.6f, FontStyle.Regular,
                UiColors.Secondary, new Rectangle(16, top, w - 32, cardH), center);
        }

        private void PaintEntryRow(Graphics g, Rectangle row, QuotaOverviewEntry entry, int index, DateTime nowUtc)
        {
            bool isHovered = index == hoveredIndex;
            bool isPressed = index == pressedIndex;
            bool isFocused = Focused && index == focusedIndex;
            QuotaOverviewStatus entryStatus = entry.GetStatus(nowUtc);
            Color statusColor = QuotaOverviewFormatting.ResolveStatusColor(entryStatus);
            string statusText = QuotaOverviewFormatting.FormatStatusLabel(entryStatus);
            string syncText = QuotaOverviewFormatting.FormatObservedLocalTime(entry.ObservedAtUtc, nowUtc);

            bool hasFive = entry.FiveHours != null;
            bool hasWeekly = entry.Weekly != null;
            bool dual = hasFive && hasWeekly;
            bool compact = row.Width < 450;

            int padX = 14;
            int innerW = Math.Max(60, row.Width - padX * 2);
            int headerY = row.Top + 7;
            int headerH = 22;

            // Measure right-side metadata first so plan badge and label never collide
            int chevronW = 14;
            bool showSyncInHeader = row.Width >= 320;
            int syncW = showSyncInHeader
                ? Math.Min(108, UiDrawing.MeasureCrispText(syncText, "Microsoft YaHei UI", 8.4f, FontStyle.Regular).Width + 4)
                : 0;
            int statusPillW = UiDrawing.MeasureCrispText(statusText, "Microsoft YaHei UI", 8.2f, FontStyle.Bold).Width + 20;
            int rightBlockStart = row.Right - 10 - chevronW - (showSyncInHeader ? (6 + syncW + 8) : 6) - statusPillW;

            string labelText = string.IsNullOrWhiteSpace(entry.Label) ? "—" : entry.Label.Trim();
            string planText = string.IsNullOrWhiteSpace(entry.PlanType) ? entry.PlanEstimate : entry.PlanType.Trim();
            if (planText == null && (entry.Source == QuotaOverviewSource.GeminiWeb ||
                entry.Source == QuotaOverviewSource.AntigravityGemini || entry.Source == QuotaOverviewSource.AntigravityClaudeGpt))
                planText = "会员待验证";
            int iconX = row.Left + padX;
            int labelX = iconX + 22;
            int labelMeasuredW = UiDrawing.MeasureCrispText(labelText, "Microsoft YaHei UI", 10.0f, FontStyle.Bold).Width + 4;
            int planPillW = planText == null ? 0 : Math.Min(110, UiDrawing.MeasureCrispText(planText, "Microsoft YaHei UI", 8.0f, FontStyle.Bold).Width + 14);
            int availLabelAndPlan = Math.Max(20, rightBlockStart - labelX - 6);
            bool showPlan = planText != null && availLabelAndPlan >= labelMeasuredW + planPillW + 6;
            int labelW = showPlan ? labelMeasuredW : Math.Min(availLabelAndPlan, labelMeasuredW);
            int planX = labelX + labelW + 6;

            int statusPillX = rightBlockStart;
            int syncX = statusPillX + statusPillW + 8;
            int chevronX = row.Right - 10 - chevronW;

            // 1. Vector layer: Glass card, focus ring, icon, badges, divider, progress bars, chevron
            GraphicsState state = g.Save();
            UiDrawing.BeginLogicalPaint(this, g);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float highlight = isPressed ? 1.0f : isHovered ? 0.85f : isFocused ? 0.55f : 0f;
            RectangleF cardRect = new RectangleF(row.Left + 0.5f, row.Top + 0.5f, row.Width - 1.5f, row.Height - 1.5f);
            UiDrawing.DrawGlassCard(g, cardRect, 14f, highlight);

            if (isFocused)
            {
                using (GraphicsPath focusPath = UiDrawing.RoundedRectangleF(
                    new RectangleF(row.Left + 1.2f, row.Top + 1.2f, row.Width - 2.6f, row.Height - 2.6f), 13.5f))
                using (Pen focusPen = new Pen(UiColors.Accent, 1.5f))
                    g.DrawPath(focusPen, focusPath);
            }

            // Provider icon (16x16)
            PaintEntryIcon(g, entry.Source, iconX, headerY + (headerH - 16) / 2f, 16f);

            // Optional plan badge pill
            if (showPlan)
            {
                RectangleF planRect = new RectangleF(planX, headerY + 2f, planPillW, 18f);
                using (GraphicsPath pp = UiDrawing.RoundedRectangleF(planRect, 9f))
                using (SolidBrush pb = new SolidBrush(UiTheme.IsDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(22, 15, 23, 42)))
                    g.FillPath(pb, pp);
            }

            // Status pill (color + dot + text)
            RectangleF statusRect = new RectangleF(statusPillX, headerY + 2f, statusPillW, 18f);
            using (GraphicsPath sp = UiDrawing.RoundedRectangleF(statusRect, 9f))
            using (SolidBrush sb = new SolidBrush(UiDrawing.WithAlpha(statusColor, UiTheme.IsDark ? 34 : 24)))
            using (Pen sr = new Pen(UiDrawing.WithAlpha(statusColor, UiTheme.IsDark ? 82 : 58), 1f))
            using (SolidBrush dot = new SolidBrush(statusColor))
            {
                g.FillPath(sb, sp);
                g.DrawPath(sr, sp);
                g.FillEllipse(dot, statusRect.Left + 6f, statusRect.Top + (statusRect.Height - 5f) / 2f, 5f, 5f);
            }

            // Right drill-down chevron
            float chx = chevronX + chevronW * 0.55f;
            float chy = headerY + headerH * 0.5f;
            using (Pen chPen = new Pen(isHovered || isFocused ? UiColors.Text : UiColors.Muted, 1.45f))
            {
                chPen.StartCap = LineCap.Round;
                chPen.EndCap = LineCap.Round;
                chPen.LineJoin = LineJoin.Round;
                g.DrawLines(chPen, new[]
                {
                    new PointF(chx - 2.2f, chy - 3.6f),
                    new PointF(chx + 1.8f, chy),
                    new PointF(chx - 2.2f, chy + 3.6f)
                });
            }

            // Thin top divider between row header and window metrics
            int bodyTop = row.Top + 34;
            using (Pen hDiv = new Pen(UiTheme.IsDark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(18, 15, 23, 42), 1f))
                g.DrawLine(hDiv, row.Left + padX, bodyTop - 1, row.Right - padX, bodyTop - 1);

            int barY = row.Height < 78 ? row.Bottom - 12 : row.Bottom - 15;
            if (dual)
            {
                int colGap = 16;
                int colW = (innerW - colGap) / 2;
                int leftColX = row.Left + padX;
                int rightColX = leftColX + colW + colGap;
                int midX = leftColX + colW + colGap / 2;
                using (Pen vDiv = new Pen(UiTheme.IsDark ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(20, 15, 23, 42), 1f))
                    g.DrawLine(vDiv, midX, bodyTop + 4, midX, row.Bottom - 9);
                PaintWindowBar(g, leftColX, barY, colW, entry.FiveHours, false, nowUtc);
                PaintWindowBar(g, rightColX, barY, row.Right - padX - rightColX, entry.Weekly, true, nowUtc);
            }
            else if (hasFive || hasWeekly)
            {
                QuotaOverviewWindow singleWin = hasWeekly ? entry.Weekly : entry.FiveHours;
                PaintWindowBar(g, row.Left + padX, barY, innerW, singleWin, hasWeekly, nowUtc);
            }
            else
            {
                PaintWindowBar(g, row.Left + padX, barY, innerW, null, true, nowUtc);
            }

            g.Restore(state);

            // 2. Crisp text layer (outside graphics transform for sharp ClearType / AntiAliasGridFit)
            TextFormatFlags left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            TextFormatFlags right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

            UiDrawing.DrawCrispText(this, g, labelText, "Microsoft YaHei UI", 10.0f, FontStyle.Bold,
                UiColors.Text, new Rectangle(labelX, headerY, Math.Max(1, labelW), headerH), left);

            if (showPlan)
            {
                UiDrawing.DrawCrispText(this, g, planText, "Microsoft YaHei UI", 8.0f, FontStyle.Bold,
                    UiColors.Secondary, new Rectangle(planX, headerY + 2, planPillW, 18), center);
            }

            UiDrawing.DrawCrispText(this, g, statusText, "Microsoft YaHei UI", 8.2f, FontStyle.Bold,
                UiTheme.IsDark ? statusColor : ResolveLightBadgeTextColor(entryStatus, statusColor),
                new Rectangle(statusPillX + 14, headerY + 2, Math.Max(1, statusPillW - 18), 18), left);

            if (showSyncInHeader)
            {
                UiDrawing.DrawCrispText(this, g, syncText, "Microsoft YaHei UI", 8.4f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(syncX, headerY, Math.Max(1, syncW), headerH), right);
            }

            int metricY = row.Height < 78 ? bodyTop + 2 : bodyTop + 5;
            int metricH = Math.Max(18, barY - metricY - 4);
            if (dual)
            {
                int colGap = 16;
                int colW = (innerW - colGap) / 2;
                int leftColX = row.Left + padX;
                int rightColX = leftColX + colW + colGap;
                PaintWindowText(g, leftColX, metricY, colW, metricH, "5h", entry.FiveHours, nowUtc, compact, left, right);
                PaintWindowText(g, rightColX, metricY, row.Right - padX - rightColX, metricH, "7d", entry.Weekly, nowUtc, compact, left, right);
            }
            else if (hasFive || hasWeekly)
            {
                QuotaOverviewWindow singleWin = hasWeekly ? entry.Weekly : entry.FiveHours;
                string singleTag = hasWeekly ? "7d" : "5h";
                PaintWindowText(g, row.Left + padX, metricY, innerW, metricH, singleTag, singleWin, nowUtc, false, left, right);
            }
            else
            {
                int leftHintW = Math.Min(116, innerW / 2);
                UiDrawing.DrawCrispText(this, g, "5h —  ·  7d —", "Segoe UI", 9.4f, FontStyle.Regular,
                    UiColors.Muted, new Rectangle(row.Left + padX, metricY, leftHintW, metricH), left);
                int rightHintX = row.Left + padX + leftHintW + 8;
                int rightHintW = Math.Max(1, row.Right - padX - rightHintX);
                string emptyHint = entryStatus == QuotaOverviewStatus.AwaitingSync
                    ? "等待同步最新额度，点击查看来源"
                    : "暂未读取到本地额度，点击查看来源";
                UiDrawing.DrawCrispText(this, g, emptyHint, "Microsoft YaHei UI", 8.6f, FontStyle.Regular,
                    entryStatus == QuotaOverviewStatus.AwaitingSync ? UiColors.Warning : UiColors.Muted,
                    new Rectangle(rightHintX, metricY, rightHintW, metricH), right);
            }
        }

        private static Color ResolveLightBadgeTextColor(QuotaOverviewStatus status, Color fallback)
        {
            if (status == QuotaOverviewStatus.Available) return Color.FromArgb(20, 128, 56);
            if (status == QuotaOverviewStatus.Low || status == QuotaOverviewStatus.AwaitingSync)
                return Color.FromArgb(166, 94, 0);
            if (status == QuotaOverviewStatus.Exhausted) return Color.FromArgb(196, 36, 30);
            return fallback;
        }

        private static void PaintWindowBar(
            Graphics g, int x, int y, int w, QuotaOverviewWindow win, bool weekly, DateTime nowUtc)
        {
            if (w < 10) return;
            float frac = 0f;
            Color start;
            Color end;
            Color glow;
            if (win == null)
            {
                start = end = UiColors.Muted;
                glow = Color.Transparent;
            }
            else
            {
                decimal rem = Math.Max(0m, Math.Min(100m, win.RemainingPercent));
                frac = (float)(rem / 100m);
                QuotaOverviewStatus st = win.GetStatus(nowUtc);
                if (st == QuotaOverviewStatus.Exhausted || rem <= 0m)
                {
                    start = Color.FromArgb(245, 72, 62);
                    end = Color.FromArgb(255, 118, 92);
                    glow = Color.FromArgb(62, 255, 76, 66);
                }
                else if (st == QuotaOverviewStatus.AwaitingSync)
                {
                    start = UiTheme.IsDark ? Color.FromArgb(182, 146, 86) : Color.FromArgb(198, 148, 66);
                    end = UiTheme.IsDark ? Color.FromArgb(216, 178, 112) : Color.FromArgb(222, 172, 88);
                    glow = Color.FromArgb(36, 218, 168, 72);
                }
                else if (st == QuotaOverviewStatus.Low)
                {
                    start = Color.FromArgb(236, 152, 16);
                    end = Color.FromArgb(255, 206, 54);
                    glow = Color.FromArgb(58, 255, 184, 24);
                }
                else if (st == QuotaOverviewStatus.Unavailable)
                {
                    start = end = UiColors.Muted;
                    glow = Color.Transparent;
                    frac = 0f;
                }
                else
                {
                    GlassFormatting.ResolveQuotaBarPalette(rem, weekly, out start, out end, out glow);
                }
            }
            UiDrawing.DrawGlowingProgressBar(g, new RectangleF(x, y, w, 6.5f), frac, start, end, glow);
        }

        private void PaintWindowText(
            Graphics g, int x, int y, int w, int h, string tag,
            QuotaOverviewWindow win, DateTime nowUtc, bool compact,
            TextFormatFlags left, TextFormatFlags right)
        {
            const int tagW = 20;
            UiDrawing.DrawCrispText(this, g, tag, "Segoe UI", 8.8f, FontStyle.Bold,
                UiColors.Muted, new Rectangle(x, y + 1, tagW, h), left);

            string pct = QuotaOverviewFormatting.FormatRemainingPercent(win);
            QuotaOverviewStatus st = win == null ? QuotaOverviewStatus.Unavailable : win.GetStatus(nowUtc);
            Color pctColor = st == QuotaOverviewStatus.Exhausted ? UiColors.Danger
                : st == QuotaOverviewStatus.Low ? UiColors.Warning
                : st == QuotaOverviewStatus.Unavailable ? UiColors.Muted
                : UiColors.Text;
            int pctW = Math.Max(38, UiDrawing.MeasureCrispText(pct, "Segoe UI", 12.0f, FontStyle.Bold).Width + 4);
            UiDrawing.DrawCrispText(this, g, pct, "Segoe UI", 12.0f, FontStyle.Bold,
                pctColor, new Rectangle(x + tagW + 2, y - 1, pctW, h + 1), left);

            int detailX = x + tagW + pctW + 6;
            int detailW = Math.Max(20, x + w - detailX);
            bool tight = compact || detailW < 126;
            string detail = QuotaOverviewFormatting.FormatResetDetail(win, nowUtc, tight);

            DateTime resetUtc;
            bool expired = win != null && QuotaOverviewFormatting.TryResolveUtc(win.ResetsAtUtc, out resetUtc) && resetUtc <= nowUtc;
            Color detailColor = (expired || st == QuotaOverviewStatus.AwaitingSync) ? UiColors.Warning
                : st == QuotaOverviewStatus.Exhausted ? UiColors.Danger
                : st == QuotaOverviewStatus.Low ? UiColors.Warning
                : st == QuotaOverviewStatus.Unavailable ? UiColors.Muted
                : UiColors.Secondary;
            float detailPt = detail.Length >= 17 ? 8.1f : 8.6f;
            UiDrawing.DrawCrispText(this, g, detail, "Microsoft YaHei UI", detailPt, FontStyle.Regular,
                detailColor, new Rectangle(detailX, y + 1, detailW, h), right);
        }

        private void PaintEntryIcon(Graphics g, QuotaOverviewSource source, float x, float y, float size)
        {
            Bitmap icon = EnsureBakedIcon(source, (int)Math.Round(size));
            if (icon != null)
            {
                InterpolationMode prevInterp = g.InterpolationMode;
                PixelOffsetMode prevOffset = g.PixelOffsetMode;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(icon, new RectangleF(x, y, size, size));
                g.InterpolationMode = prevInterp;
                g.PixelOffsetMode = prevOffset;
            }
            if (source == QuotaOverviewSource.AntigravityGemini || source == QuotaOverviewSource.AntigravityClaudeGpt)
            {
                Color groupDot = source == QuotaOverviewSource.AntigravityGemini ? UiColors.Accent : UiColors.WeeklyQuota;
                using (SolidBrush ring = new SolidBrush(UiTheme.IsDark ? Color.FromArgb(20, 22, 30) : Color.White))
                using (SolidBrush dot = new SolidBrush(groupDot))
                {
                    g.FillEllipse(ring, x + size - 6.2f, y + size - 6.2f, 6.8f, 6.8f);
                    g.FillEllipse(dot, x + size - 5.2f, y + size - 5.2f, 4.8f, 4.8f);
                }
            }
        }

        private void LoadProviderArtworks()
        {
            LoadResourceArtwork(QuotaOverviewSource.Codex, "ProviderCodex.png", new Rectangle(6, 6, 91, 92));
            LoadResourceArtwork(QuotaOverviewSource.AntigravityGemini, "ProviderAntigravity.png", new Rectangle(67, 84, 404, 372));
            LoadResourceArtwork(QuotaOverviewSource.AntigravityClaudeGpt, "ProviderAntigravity.png", new Rectangle(67, 84, 404, 372));
            LoadResourceArtwork(QuotaOverviewSource.ClaudeCode, "ProviderClaude.png", new Rectangle(4, 2, 933, 935));
        }

        private void LoadResourceArtwork(QuotaOverviewSource source, string resource, Rectangle crop)
        {
            try
            {
                using (Stream stream = typeof(GlassQuotaOverviewControl).Assembly.GetManifestResourceStream("UsagePeek.Assets." + resource))
                {
                    if (stream == null) return;
                    using (Image img = Image.FromStream(stream))
                    {
                        sourceArtworks[source] = new Bitmap(img);
                        sourceCrops[source] = crop;
                    }
                }
            }
            catch { }
        }

        private Bitmap EnsureBakedIcon(QuotaOverviewSource source, int logicalSize)
        {
            float dpiScale = ResolveDpiScale();
            if (Math.Abs(bakedIconDpiScale - dpiScale) > 0.01f)
            {
                ClearBakedIcons();
                bakedIconDpiScale = dpiScale;
            }
            Bitmap existing;
            if (bakedIcons.TryGetValue(source, out existing)) return existing;

            int side = Math.Max(16, (int)Math.Round(logicalSize * dpiScale));
            if (source == QuotaOverviewSource.GeminiWeb)
            {
                Bitmap sparkle = UsageSourceButton.CreateGeminiSparkleIcon(side);
                bakedIcons[source] = sparkle;
                return sparkle;
            }

            Bitmap raw;
            Rectangle crop;
            if (!sourceArtworks.TryGetValue(source, out raw) || !sourceCrops.TryGetValue(source, out crop))
                return null;

            Bitmap baked = new Bitmap(side, side, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(baked))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                float aspect = crop.Width / (float)Math.Max(1, crop.Height);
                float drawW = aspect >= 1f ? side : side * aspect;
                float drawH = aspect >= 1f ? side / aspect : side;
                RectangleF dest = new RectangleF((side - drawW) * 0.5f, (side - drawH) * 0.5f, drawW, drawH);
                g.DrawImage(raw, dest, crop, GraphicsUnit.Pixel);
            }
            bakedIcons[source] = baked;
            return baked;
        }

        private void ClearBakedIcons()
        {
            foreach (KeyValuePair<QuotaOverviewSource, Bitmap> pair in bakedIcons)
            {
                if (pair.Value != null) pair.Value.Dispose();
            }
            bakedIcons.Clear();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ClearBakedIcons();
                foreach (KeyValuePair<QuotaOverviewSource, Bitmap> pair in sourceArtworks)
                {
                    if (pair.Value != null) pair.Value.Dispose();
                }
                sourceArtworks.Clear();
            }
            base.Dispose(disposing);
        }
    }
}
