using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace UsagePeek
{
    internal enum UsageSource
    {
        Codex,
        Antigravity,
        ClaudeCode,
        UstcDeepSeek
    }

    internal sealed class UsageSourceButton : Button
    {
        private readonly Bitmap mark;
        private readonly Rectangle artwork;
        private readonly bool circular;
        private Bitmap bakedDockIcon;
        private float bakedIconScale;
        private int bakedIconLogicalSize;
        private bool hovered;
        private bool selected;

        public UsageSourceButton(string name, string resource, Rectangle artwork, bool circular)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint, true);
            Text = name;
            AccessibleName = name;
            AccessibleRole = AccessibleRole.PageTab;
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            SetStyle(ControlStyles.Opaque, false);
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Size = new Size(42, 42);

            this.artwork = artwork;
            this.circular = circular;
            using (Stream stream = typeof(UsageSourceButton).Assembly.GetManifestResourceStream("UsagePeek.Assets." + resource))
            {
                if (stream != null)
                using (Image original = Image.FromStream(stream))
                    mark = new Bitmap(original);
            }
        }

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

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new SourceAccessibleObject(this);
        }

        private sealed class SourceAccessibleObject : ControlAccessibleObject
        {
            private readonly UsageSourceButton button;

            public SourceAccessibleObject(UsageSourceButton owner) : base(owner) { button = owner; }

            public override AccessibleStates State
            {
                get { return base.State | AccessibleStates.Selectable |
                    (button.Selected ? AccessibleStates.Selected : AccessibleStates.None); }
            }

            public override string DefaultAction { get { return "切换来源"; } }

            public override void DoDefaultAction()
            {
                if (button.IsHandleCreated) button.BeginInvoke(new MethodInvoker(button.PerformClick));
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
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

        public bool DockMode { get; set; }
        public bool ExternalDockThumb { get; set; }

        protected override void OnPaint(PaintEventArgs e)
        {
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int width = UiDrawing.LogicalWidth(this);
            int height = UiDrawing.LogicalHeight(this);
            if (width < 2 || height < 2) return;

            if (DockMode)
            {
                PaintDockPill(e.Graphics, width, height);
                return;
            }

            using (GraphicsPath tile = UiDrawing.RoundedRectangle(new Rectangle(2, 1, width - 4, height - 2), 11))
            {
                if (selected)
                {
                    using (SolidBrush background = new SolidBrush(UiColors.Selection))
                        e.Graphics.FillPath(background, tile);
                    using (Pen outline = new Pen(UiDrawing.WithAlpha(UiColors.Accent, UiTheme.IsDark ? 65 : 42)))
                        e.Graphics.DrawPath(outline, tile);
                    using (GraphicsPath marker = UiDrawing.RoundedRectangle(new Rectangle(2, 11, 3, height - 22), 2))
                    using (SolidBrush tint = new SolidBrush(UiColors.Accent))
                        e.Graphics.FillPath(tint, marker);
                }
                else if (hovered)
                {
                    using (SolidBrush background = new SolidBrush(UiColors.Field))
                        e.Graphics.FillPath(background, tile);
                }

                if (Focused && ShowFocusCues)
                using (Pen outline = new Pen(UiColors.Accent)) e.Graphics.DrawPath(outline, tile);
            }

            bool withLabel = width >= 104;
            int iconCenter = withLabel ? 23 : width / 2;
            if (withLabel)
            {
                using (Font label = UiDrawing.LogicalFont(this, "Microsoft YaHei UI", 8.5f,
                    selected ? FontStyle.Bold : FontStyle.Regular))
                using (SolidBrush ink = new SolidBrush(selected ? UiColors.Text : UiColors.Secondary))
                using (StringFormat format = new StringFormat
                {
                    LineAlignment = StringAlignment.Center,
                    Trimming = StringTrimming.EllipsisCharacter,
                    FormatFlags = StringFormatFlags.NoWrap
                })
                    e.Graphics.DrawString(Text, label, ink, new RectangleF(38, 0, width - 39, height), format);
            }

            if (mark != null)
            {
                float iconSize = circular ? 26 : 23;
                float scale = iconSize / Math.Max(artwork.Width, artwork.Height);
                float iconWidth = artwork.Width * scale;
                float iconHeight = artwork.Height * scale;
                RectangleF target = new RectangleF(iconCenter - iconWidth / 2f,
                    (height - iconHeight) / 2f, iconWidth, iconHeight);
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                if (circular)
                {
                    using (GraphicsPath circle = new GraphicsPath())
                    {
                        GraphicsState state = e.Graphics.Save();
                        circle.AddEllipse(target);
                        e.Graphics.SetClip(circle, CombineMode.Intersect);
                        e.Graphics.DrawImage(mark, target, artwork, GraphicsUnit.Pixel);
                        e.Graphics.Restore(state);
                    }
                }
                else e.Graphics.DrawImage(mark, target, artwork, GraphicsUnit.Pixel);
            }
            else
            {
                using (Font logicalFont = UiDrawing.LogicalFont(this, "Microsoft YaHei UI", 10, FontStyle.Bold))
                using (Brush foreground = new SolidBrush(UiColors.Text))
                using (StringFormat centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    e.Graphics.DrawString(Text.Substring(0, 1), logicalFont, foreground,
                        new Rectangle(iconCenter - 12, 0, 24, height), centered);
            }
        }

        private Bitmap EnsureBakedDockIcon(Control host, int logicalSize)
        {
            if (mark == null) return null;
            DpiAwareForm form = host as DpiAwareForm ?? (host == null ? null : host.FindForm() as DpiAwareForm);
            float dpiScale = form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
            if (bakedDockIcon != null && bakedIconLogicalSize == logicalSize &&
                Math.Abs(bakedIconScale - dpiScale) < 0.01f)
                return bakedDockIcon;

            if (bakedDockIcon != null)
            {
                bakedDockIcon.Dispose();
                bakedDockIcon = null;
            }
            float aspectScale = logicalSize / (float)Math.Max(artwork.Width, artwork.Height);
            int pixelW = Math.Max(1, (int)Math.Round(artwork.Width * aspectScale * dpiScale));
            int pixelH = Math.Max(1, (int)Math.Round(artwork.Height * aspectScale * dpiScale));
            Bitmap baked = new Bitmap(pixelW, pixelH, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(baked))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                if (circular)
                {
                    using (GraphicsPath circle = new GraphicsPath())
                    {
                        circle.AddEllipse(0f, 0f, pixelW, pixelH);
                        g.SetClip(circle, CombineMode.Intersect);
                        g.DrawImage(mark, new Rectangle(0, 0, pixelW, pixelH), artwork, GraphicsUnit.Pixel);
                    }
                }
                else
                {
                    g.DrawImage(mark, new Rectangle(0, 0, pixelW, pixelH), artwork, GraphicsUnit.Pixel);
                }
            }
            bakedDockIcon = baked;
            bakedIconLogicalSize = logicalSize;
            bakedIconScale = dpiScale;
            return bakedDockIcon;
        }

        private void PaintDockPill(Graphics graphics, int width, int height)
        {
            PaintDockContent(graphics, this, new RectangleF(0f, 0f, width, height), selected, hovered, !ExternalDockThumb, Focused && ShowFocusCues, false);
        }

        internal void PaintDockContent(
            Graphics graphics,
            Control host,
            RectangleF bounds,
            bool drawSelected,
            bool drawHovered,
            bool drawOwnPill,
            bool drawFocus,
            bool subpixelMotion)
        {
            float x = bounds.X;
            float y = bounds.Y;
            float width = bounds.Width;
            float height = bounds.Height;
            if (width < 2f || height < 2f) return;

            RectangleF pill = new RectangleF(x + 1f, y + 1f, width - 2f, height - 2f);
            if ((drawSelected && drawOwnPill) || (!drawSelected && drawHovered) || drawFocus)
            {
                using (GraphicsPath tile = UiDrawing.RoundedRectangleF(pill, 9f))
                {
                    if (drawSelected && drawOwnPill)
                    {
                        if (!UiTheme.IsDark)
                        {
                            using (GraphicsPath shadow = UiDrawing.RoundedRectangleF(
                                new RectangleF(pill.X, pill.Y + 1f, pill.Width, pill.Height), 9f))
                            using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(18, 15, 23, 42)))
                                graphics.FillPath(shadowBrush, shadow);
                        }
                        using (SolidBrush bg = new SolidBrush(UiColors.SegmentActive))
                            graphics.FillPath(bg, tile);
                        using (Pen outline = new Pen(UiTheme.IsDark
                            ? Color.FromArgb(26, 255, 255, 255)
                            : Color.FromArgb(20, 15, 23, 42)))
                            graphics.DrawPath(outline, tile);
                    }
                    else if (!drawSelected && drawHovered)
                    {
                        using (SolidBrush bg = new SolidBrush(UiDrawing.WithAlpha(UiColors.Surface, UiTheme.IsDark ? 75 : 140)))
                            graphics.FillPath(bg, tile);
                    }
                    if (drawFocus)
                    using (Pen focus = new Pen(UiColors.Accent))
                        graphics.DrawPath(focus, tile);
                }
            }

            float expandT = UiMotion.Clamp01((width - 38f) / 74f);
            int iconLogical = circular ? 19 : 18;
            float iconCenter = x + UiMotion.Lerp(width / 2f, 17f, expandT);
            Bitmap baked = EnsureBakedDockIcon(host, iconLogical);
            if (baked != null)
            {
                float scale = iconLogical / (float)Math.Max(artwork.Width, artwork.Height);
                float iw = artwork.Width * scale;
                float ih = artwork.Height * scale;
                RectangleF target = new RectangleF(iconCenter - iw / 2f, y + (height - ih) / 2f, iw, ih);
                InterpolationMode prevInterp = graphics.InterpolationMode;
                PixelOffsetMode prevOffset = graphics.PixelOffsetMode;
                graphics.InterpolationMode = InterpolationMode.Bilinear;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.DrawImage(baked, target);
                graphics.InterpolationMode = prevInterp;
                graphics.PixelOffsetMode = prevOffset;
            }

            if (width >= 54f)
            {
                float textFade = UiMotion.Clamp01((width - 52f) / 42f);
                string shortTitle = Text == "中科大 DeepSeek" ? "DeepSeek" : Text == "Claude Code" ? "Claude" : Text;
                if (subpixelMotion)
                {
                    int alpha = (int)Math.Round(255f * textFade);
                    if (alpha > 4)
                    {
                        System.Drawing.Text.TextRenderingHint prevHint = graphics.TextRenderingHint;
                        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                        Font f = UiDrawing.CachedLogicalFont("Microsoft YaHei UI", 9.0f, FontStyle.Bold);
                        using (SolidBrush brush = new SolidBrush(UiDrawing.WithAlpha(UiColors.Text, alpha)))
                        using (StringFormat fmt = new StringFormat(StringFormatFlags.NoWrap)
                        {
                            Alignment = StringAlignment.Near,
                            LineAlignment = StringAlignment.Center,
                            Trimming = StringTrimming.None
                        })
                        {
                            graphics.DrawString(shortTitle, f, brush,
                                new RectangleF(x + 28.5f, y, Math.Max(1f, width - 33f), height), fmt);
                        }
                        graphics.TextRenderingHint = prevHint;
                    }
                }
                else
                {
                    Color textColor = UiMotion.LerpColor(
                        drawSelected ? UiColors.SegmentActive : UiColors.Field, UiColors.Text, textFade);
                    TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                    if (width >= 106f) flags |= TextFormatFlags.EndEllipsis;
                    UiDrawing.DrawCrispText(host, graphics, shortTitle, "Microsoft YaHei UI", 9.0f, FontStyle.Bold,
                        textColor, new Rectangle((int)Math.Round(x + 30f), (int)Math.Round(y),
                            Math.Max(1, (int)Math.Round(width - 35f)), (int)Math.Round(height)), flags);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (bakedDockIcon != null) { bakedDockIcon.Dispose(); bakedDockIcon = null; }
                if (mark != null) mark.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
