using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace UsagePeek
{
    internal sealed class ModernSelectControl : Control
    {
        private readonly List<object> items = new List<object>();
        private int selectedIndex = -1;
        private bool hovered;
        private ContextMenuStrip popup;
        private Font popupFont;

        public ModernSelectControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.Opaque | ControlStyles.UserPaint, true);
            BackColor = UiColors.Surface;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.ComboBox;
            Size = new Size(152, 30);
        }

        public List<object> Items { get { return items; } }
        internal bool UseCapsule { get; set; }
        public event EventHandler SelectedIndexChanged;
        public int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                int next = Math.Max(-1, Math.Min(items.Count - 1, value));
                if (next == selectedIndex) return;
                selectedIndex = next;
                Text = next >= 0 ? Convert.ToString(items[next], CultureInfo.CurrentCulture) : string.Empty;
                Invalidate();
                EventHandler handler = SelectedIndexChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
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

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Focus();
            OpenList();
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            return key == Keys.Up || key == Keys.Down || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space ||
                e.KeyCode == Keys.F4 || (e.Alt && e.KeyCode == Keys.Down))
            {
                e.SuppressKeyPress = true;
                OpenList();
            }
            else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                e.SuppressKeyPress = true;
                SelectedIndex = Math.Max(0, selectedIndex + (e.KeyCode == Keys.Up ? -1 : 1));
            }
        }

        private void OpenList()
        {
            if (!Enabled || items.Count == 0) return;
            if (popup != null && popup.Visible) { popup.Close(); return; }
            if (popup == null)
            {
                popup = new ContextMenuStrip();
                popup.ShowImageMargin = false;
                popup.ShowCheckMargin = true;
                popup.DropShadowEnabled = true;
                popup.AutoClose = true;
                popup.Renderer = new GlassMenuRenderer(true);
                popup.HandleCreated += delegate { UiTheme.TryApplyPopupChrome(popup); };
                popup.Closed += delegate { if (!IsDisposed && !Disposing) Invalidate(); };
            }
            ContextMenuStrip menu = popup;
            while (menu.Items.Count > 0)
            {
                ToolStripItem previous = menu.Items[0];
                menu.Items.RemoveAt(0);
                previous.Dispose();
            }
            menu.BackColor = GlassMenuRenderer.SurfaceColor;
            menu.ForeColor = UiColors.Text;
            DpiAwareForm form = FindForm() as DpiAwareForm;
            float dpi = form == null ? DpiNative.GetSystemDpi() : form.CurrentDpi;
            float scale = Math.Max(1f, dpi / 96f);
            Font previousFont = popupFont;
            popupFont = UiFonts.Create("Microsoft YaHei UI",
                8.6f * dpi / Math.Max(1, DpiNative.GetSystemDpi()), FontStyle.Regular);
            menu.Font = popupFont;
            if (previousFont != null) previousFont.Dispose();
            int padOuter = Math.Max(4, (int)Math.Round(4f * scale));
            int padVert = Math.Max(5, (int)Math.Round(5f * scale));
            menu.Padding = new Padding(padOuter);
            menu.MinimumSize = new Size(Width, 0);
            if (items.Count > 12)
            {
                Rectangle area = Screen.FromControl(this).WorkingArea;
                int maxHeight = Math.Max((int)Math.Round(240f * scale), area.Height * 2 / 3);
                menu.MaximumSize = new Size(0, maxHeight);
            }
            else
            {
                menu.MaximumSize = Size.Empty;
            }
            for (int index = 0; index < items.Count; index++)
            {
                int choice = index;
                ToolStripMenuItem item = new ToolStripMenuItem(
                    Convert.ToString(items[index], CultureInfo.CurrentCulture));
                item.Checked = index == selectedIndex;
                item.ForeColor = UiColors.Text;
                item.Padding = new Padding(0, padVert, 0, padVert);
                item.Click += delegate { SelectedIndex = choice; };
                menu.Items.Add(item);
            }
            menu.PerformLayout();
            int maxItemWidth = 0;
            int[] itemHeights = new int[menu.Items.Count];
            for (int index = 0; index < menu.Items.Count; index++)
            {
                ToolStripItem entry = menu.Items[index];
                Size preferred = entry.GetPreferredSize(Size.Empty);
                itemHeights[index] = Math.Max(entry.Height, preferred.Height);
                int needed = Math.Max(entry.Width, preferred.Width);
                if (needed > maxItemWidth) maxItemWidth = needed;
            }
            int targetMenuWidth = Math.Max(Width, maxItemWidth + padOuter * 2 + 2);
            int rowWidth = Math.Max(16, targetMenuWidth - padOuter * 2 - 2);
            for (int index = 0; index < menu.Items.Count; index++)
            {
                menu.Items[index].AutoSize = false;
                menu.Items[index].Size = new Size(rowWidth, itemHeights[index]);
            }
            menu.MinimumSize = new Size(targetMenuWidth, 0);
            UiTheme.TryApplyPopupChrome(menu);
            menu.Show(this, new Point(0, Height + Math.Max(4, (int)Math.Round(4f * scale))));
            UiTheme.TryApplyPopupChrome(menu);
            if (selectedIndex >= 0 && selectedIndex < menu.Items.Count)
            {
                menu.Items[selectedIndex].Select();
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
            bool glass = UiDrawing.IsGlassHost(this);
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int width = UiDrawing.LogicalWidth(this);
            int height = UiDrawing.LogicalHeight(this);
            bool open = popup != null && popup.Visible;
            if (glass || UseCapsule)
            {
                RectangleF pill = new RectangleF(1f, 1f, Math.Max(4f, width - 2f), Math.Max(4f, height - 2f));
                Color fillCol = open ? UiColors.GlassPillActive
                    : hovered ? UiColors.GlassPillHover : UiColors.GlassPillFill;
                Color borderCol = Focused || open ? UiColors.Accent
                    : (UiTheme.IsDark ? Color.FromArgb(64, 255, 255, 255) : Color.FromArgb(44, 15, 23, 42));
                using (GraphicsPath path = UiDrawing.RoundedRectangleF(pill, UseCapsule ? pill.Height / 2f : 8f))
                using (SolidBrush fill = new SolidBrush(fillCol))
                using (Pen border = new Pen(borderCol, Focused || open ? 1.25f : 1f))
                using (Pen chevron = new Pen(open ? UiColors.Accent : UiColors.Secondary, 1.45f))
                {
                    if (UseCapsule) UiDrawing.DrawGlassCapsule(e.Graphics, pill, open, hovered && Enabled, false);
                    else e.Graphics.FillPath(fill, path);
                    if (!UseCapsule || open || (Focused && ShowFocusCues)) e.Graphics.DrawPath(border, path);
                    chevron.StartCap = chevron.EndCap = LineCap.Round;
                    chevron.LineJoin = LineJoin.Round;
                    float cy = height / 2f;
                    float dir = open ? -2f : 2f;
                    e.Graphics.DrawLines(chevron, new[]
                    {
                        new PointF(width - 23, cy - dir),
                        new PointF(width - 19, cy + dir),
                        new PointF(width - 15, cy - dir)
                    });
                }
                e.Graphics.Restore(state);
                UiDrawing.DrawCrispText(this, e.Graphics, Text, "Microsoft YaHei UI", UseCapsule ? 9.5f : 8.6f,
                    UseCapsule ? FontStyle.Bold : FontStyle.Regular,
                    Enabled ? UiColors.Text : UiColors.Muted, new Rectangle(UseCapsule ? 16 : 10, 0, Math.Max(1, width - 36), height),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                return;
            }
            using (GraphicsPath path = UiDrawing.RoundedRectangle(
                new Rectangle(1, 1, width - 2, height - 2), 8))
            using (SolidBrush fill = new SolidBrush(hovered || open
                ? UiColors.FieldHover : UiColors.Surface))
            using (Pen border = new Pen(Focused || open
                ? UiColors.Accent : UiColors.Border))
            using (Pen chevron = new Pen(open ? UiColors.Accent : UiColors.Secondary, 1.4f))
            {
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(border, path);
                chevron.StartCap = chevron.EndCap = LineCap.Round;
                chevron.LineJoin = LineJoin.Round;
                float cy = height / 2f;
                float dir = open ? -2f : 2f;
                e.Graphics.DrawLines(chevron, new[]
                {
                    new PointF(width - 23, cy - dir),
                    new PointF(width - 19, cy + dir),
                    new PointF(width - 15, cy - dir)
                });
            }
            e.Graphics.Restore(state);
            UiDrawing.DrawCrispText(this, e.Graphics, Text, "Microsoft YaHei UI", 8.6f, FontStyle.Regular,
                Enabled ? UiColors.Text : UiColors.Muted, new Rectangle(10, 0, Math.Max(1, width - 36), height),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new SelectAccessibleObject(this);
        }

        private sealed class SelectAccessibleObject : ControlAccessibleObject
        {
            private readonly ModernSelectControl owner;
            public SelectAccessibleObject(ModernSelectControl control) : base(control) { owner = control; }
            public override string Value { get { return owner.Text; } }
            public override string DefaultAction { get { return "展开选项"; } }
            public override void DoDefaultAction()
            {
                if (owner.IsHandleCreated) owner.BeginInvoke(new MethodInvoker(owner.OpenList));
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (popup != null)
                {
                    popup.Dispose();
                    popup = null;
                }
                if (popupFont != null)
                {
                    popupFont.Dispose();
                    popupFont = null;
                }
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class ModernNumberControl : Control
    {
        private readonly TextBox input;
        private readonly GlyphButtonControl decrease;
        private readonly GlyphButtonControl increase;
        private decimal minimum = 50;
        private decimal maximum = 200;
        private decimal number = 100;
        private bool updating;

        public ModernNumberControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);
            AccessibleRole = AccessibleRole.SpinButton;
            TabStop = false;
            Increment = 5;
            input = new TextBox();
            input.BorderStyle = BorderStyle.None;
            input.BackColor = UiColors.Surface;
            input.ForeColor = UiColors.Text;
            input.TextAlign = HorizontalAlignment.Center;
            input.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            input.AccessibleName = "桌宠缩放百分比";
            input.Text = "100";
            input.TextChanged += delegate
            {
                decimal parsed;
                if (!updating && decimal.TryParse(input.Text, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out parsed) && parsed >= minimum && parsed <= maximum)
                    Value = parsed;
            };
            input.Leave += delegate { CommitText(); };
            input.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode == Keys.Up || args.KeyCode == Keys.Down)
                {
                    args.SuppressKeyPress = true;
                    Step(args.KeyCode == Keys.Up ? 1 : -1);
                }
                else if (args.KeyCode == Keys.Enter)
                {
                    args.SuppressKeyPress = true;
                    CommitText();
                }
            };
            decrease = new GlyphButtonControl("−", false);
            increase = new GlyphButtonControl("+", false);
            decrease.UseOpaqueSurfaceBackdrop = true;
            increase.UseOpaqueSurfaceBackdrop = true;
            decrease.AccessibleName = "缩小桌宠";
            increase.AccessibleName = "放大桌宠";
            decrease.Font = increase.Font = new Font("Segoe UI", 11f);
            decrease.Click += delegate { Step(-1); };
            increase.Click += delegate { Step(1); };
            Controls.Add(input);
            Controls.Add(decrease);
            Controls.Add(increase);
            Size = new Size(152, 30);
            UpdateButtons();
        }

        public event EventHandler ValueChanged;
        public decimal Minimum { get { return minimum; } set { minimum = value; Value = number; } }
        public decimal Maximum { get { return maximum; } set { maximum = value; Value = number; } }
        public decimal Increment { get; set; }
        public HorizontalAlignment TextAlign { get { return input.TextAlign; } set { input.TextAlign = value; } }
        public decimal Value
        {
            get { return number; }
            set
            {
                decimal next = Math.Max(minimum, Math.Min(maximum, decimal.Truncate(value)));
                bool changed = number != next;
                number = next;
                updating = true;
                try { input.Text = number.ToString("0", CultureInfo.InvariantCulture); }
                finally { updating = false; }
                UpdateButtons();
                Invalidate();
                EventHandler handler = ValueChanged;
                if (changed && handler != null) handler(this, EventArgs.Empty);
            }
        }

        internal void Step(int direction) { Value = number + direction * Increment; }

        internal void SyncThemeColors()
        {
            BackColor = UiColors.Surface;
            ForeColor = UiColors.Text;
            if (input != null)
            {
                input.BackColor = UiColors.Surface;
                input.ForeColor = UiColors.Text;
                input.Invalidate();
            }
            if (decrease != null)
            {
                decrease.ForeColor = UiColors.Secondary;
                decrease.Invalidate();
            }
            if (increase != null)
            {
                increase.ForeColor = UiColors.Secondary;
                increase.Invalidate();
            }
            Invalidate(true);
        }

        private void CommitText()
        {
            decimal parsed;
            Value = decimal.TryParse(input.Text, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out parsed) ? parsed : number;
        }

        private void UpdateButtons()
        {
            if (decrease == null || increase == null) return;
            decrease.Enabled = number > minimum;
            increase.Enabled = number < maximum;
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (input != null) input.Font = Font;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (input == null || decrease == null || increase == null) return;
            DpiAwareForm form = FindForm() as DpiAwareForm;
            float scale = form == null ? 1f : form.DpiScaleFactor;
            int buttonWidth = (int)Math.Round(24 * scale);
            int horizontalInset = (int)Math.Round(5 * scale);
            int verticalInset = (int)Math.Round(4 * scale);
            int buttonHeight = Math.Max(1, Height - verticalInset * 2);
            decrease.Bounds = new Rectangle(horizontalInset, verticalInset, buttonWidth, buttonHeight);
            increase.Bounds = new Rectangle(Math.Max(horizontalInset, Width - buttonWidth - horizontalInset),
                verticalInset, buttonWidth, buttonHeight);
            int textHeight = input.PreferredHeight;
            int textInset = buttonWidth + horizontalInset;
            input.Bounds = new Rectangle(textInset, (Height - textHeight) / 2,
                Math.Max(1, Width - textInset * 2 - (int)Math.Round(20 * scale)), textHeight);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int width = UiDrawing.LogicalWidth(this);
            int height = UiDrawing.LogicalHeight(this);
            bool glass = UiDrawing.IsGlassHost(this);
            using (GraphicsPath path = UiDrawing.RoundedRectangle(
                new Rectangle(1, 1, width - 2, height - 2), 8))
            using (SolidBrush fill = new SolidBrush(UiColors.Surface))
            using (Pen border = new Pen(glass
                ? (UiTheme.IsDark ? Color.FromArgb(64, 255, 255, 255) : Color.FromArgb(44, 15, 23, 42))
                : UiColors.Border))
            {
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(border, path);
            }
            e.Graphics.Restore(state);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                const int WsClipChildren = 0x02000000;
                CreateParams parameters = base.CreateParams;
                parameters.Style |= WsClipChildren;
                return parameters;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int width = UiDrawing.LogicalWidth(this);
            int height = UiDrawing.LogicalHeight(this);
            UiDrawing.DrawCrispText(this, e.Graphics, "%", "Segoe UI", 8.5f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(Math.Max(0, width - 49), 0, 18, height),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }
}
