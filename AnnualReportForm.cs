using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsagePeek
{
    internal sealed class AnnualReportForm : DpiAwareForm, IControlBackdrop
    {
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly RoundedButton previous, next, export;
        private readonly ModernSelectControl year;
        private readonly Label status;
        private readonly ReportView page;
        private List<AnnualUsage> reports;
        protected override bool DrawGlassOuterRim { get { return false; } }

        internal static void OpenFor(Form owner)
        {
            using (var report = new AnnualReportForm())
                report.ShowDialog(owner);
        }

        internal AnnualReportForm()
        {
            Text = "UsagePeek · 年度报告";
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            AutoScroll = true;
            UseGlassBackdrop = true;
            AtomicFirstPaint = true;
            DoubleBuffered = true;
            BackColor = UiColors.Background;
            ForeColor = UiColors.Text;
            ClientSize = new Size(560, 720);
            previous = Button("‹", 16, 32, false);
            previous.AccessibleName = "上一份年度报告";
            next = Button("›", 168, 32, false);
            next.AccessibleName = "下一份年度报告";
            year = new ModernSelectControl
            {
                Bounds = new Rectangle(54, 10, 104, 32), Text = "选择年份", Enabled = false, UseCapsule = true,
                AccessibleName = "回顾年份", AccessibleDescription = "切换至有本机用量记录的年份"
            };
            Controls.Add(year);
            export = Button("导出长图", 404, 98, true);
            var close = Button("×", 512, 32, false);
            close.AccessibleName = "关闭年度报告";
            close.Enabled = true;
            close.Click += delegate { Close(); };
            MouseDown += DragWindow;
            year.SelectedIndexChanged += delegate { ShowSelectedYear(); };
            previous.Click += delegate { year.SelectedIndex++; };
            next.Click += delegate { year.SelectedIndex--; };
            export.Click += delegate { Export(); };
            page = new ReportView { Bounds = new Rectangle(0, 52, 560, 668),
                AccessibleRole = AccessibleRole.Graphic, AccessibleName = "年度用量长图" };
            Controls.Add(page);
            status = new Label
            {
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
                Font = UiFonts.Create("Microsoft YaHei UI", 10), ForeColor = UiColors.Secondary,
                Text = "正在汇总本机用量…"
            };
            page.Controls.Add(status);
            InitializeDpiLayout();
            LayoutYearPicker();
        }

        // Extend the poster's top edge through the toolbar, including behind each glass control.
        public void PaintBackdrop(Graphics graphics, Point origin)
        {
            if (page == null || page.Image == null)
            {
                using (var fill = new SolidBrush(UiColors.Background))
                    graphics.FillRectangle(fill, 0, 0, ClientSize.Width, ClientSize.Height);
                return;
            }
            GraphicsState state = graphics.Save();
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(page.Image, new Rectangle(-origin.X, -origin.Y, ClientSize.Width, page.Top),
                0, 0, page.Image.Width, 1, GraphicsUnit.Pixel);
            graphics.Restore(state);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            PaintBackdrop(e.Graphics, Point.Empty);
        }

        private void LayoutYearPicker()
        {
            bool multiple = year.Items.Count > 1;
            previous.Visible = next.Visible = multiple;
            year.Left = ScaleLogical(multiple ? 54 : 20);
        }

        protected override void OnDpiScaleChanged()
        {
            base.OnDpiScaleChanged();
            LayoutYearPicker();
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            var control = (Control)sender;
            Point cursor = control.PointToScreen(e.Location);
            control.Capture = false;
            // Pass the drag to Windows as a title-bar press.
            var message = Message.Create(Handle, 0x00A1, new IntPtr(2),
                new IntPtr((cursor.X & 0xffff) | (cursor.Y << 16)));
            DefWndProc(ref message);
        }

        private RoundedButton Button(string text, int x, int width, bool primary)
        {
            var button = new RoundedButton { Text = text, Bounds = new Rectangle(x, 10, width, 32),
                Enabled = false, Font = width == 32 ? UiFonts.Create("Segoe UI", 14) :
                    UiFonts.Create("Microsoft YaHei UI", 9, FontStyle.Bold) };
            UiDrawing.StyleButton(button, primary);
            Controls.Add(button);
            return button;
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (reports != null) return;
            CancellationToken token = lifetime.Token;
            try
            {
                var result = await Task.Run(() => AnnualUsage.ReadLocal(token), token);
                if (token.IsCancellationRequested || IsDisposed) return;
                SetReports(result);
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                if (!IsDisposed && !token.IsCancellationRequested)
                    status.Text = "暂时无法生成年度报告，请稍后重新打开。";
            }
        }

        internal void SetReports(List<AnnualUsage> result)
        {
            year.SelectedIndex = -1;
            year.Items.Clear();
            reports = result;
            foreach (var report in reports) year.Items.Add(report.Year + " 年");
            // AnnualUsage returns recorded years newest first, or a single empty placeholder.
            year.Enabled = reports.Count > 1 || (reports.Count == 1 && reports[0].Total > 0);
            LayoutYearPicker();
            year.SelectedIndex = 0;
        }

        private void ShowSelectedYear()
        {
            int selected = year.SelectedIndex;
            if (reports == null || selected < 0 || selected >= reports.Count) return;
            var data = reports[selected];
            previous.Enabled = selected + 1 < reports.Count;
            next.Enabled = selected > 0;
            export.Enabled = data.Total > 0;
            if (data.Total == 0)
            {
                status.Visible = true;
                page.SetImage(null);
                Invalidate(true);
                status.Text = string.IsNullOrEmpty(data.PartialSources)
                    ? "本机还没有带日期的 Token 记录。同步用量后再来看看。"
                    : "未能读取完整账本，请稍后重试。";
                page.AccessibleDescription = status.Text;
                return;
            }
            var poster = new AnnualReportPoster(data, UiTheme.IsDark);
            page.SetImage(poster.Render(AnnualReportPoster.Width * 2));
            page.AccessibleDescription = data.Year + " 年，累计 " + data.Total + " Token，活跃 " +
                data.ActiveDays + " 天，最长连续 " + data.LongestStreak + " 天。";
            status.Visible = false;
            Invalidate(true);
        }

        protected override Size GetContentSize(Size design, Size available)
        {
            return new Size(design.Width, Math.Min(design.Height, available.Height));
        }

        protected override void OnWorkingAreaFitted()
        {
            page.Height = Math.Max(1, ClientSize.Height - page.Top);
        }

        protected override void OnThemeChanged(bool wasDark)
        {
            int offset = page.Offset;
            ShowSelectedYear();
            page.ScrollTo(offset, false);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (!page.ScrollWheel(e)) base.OnMouseWheel(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool selectYear = year.Focused && (keyData == Keys.Up || keyData == Keys.Down);
            if (!selectYear && page.Image != null && page.ScrollKey(keyData)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessDialogKey(keyData);
        }

        private void Export()
        {
            using (var save = new SaveFileDialog
            {
                Filter = "PNG 图片 (*.png)|*.png", DefaultExt = "png", AddExtension = true,
                FileName = "UsagePeek-" + reports[year.SelectedIndex].Year + "-年度报告.png",
                Title = "导出年度报告", OverwritePrompt = true, RestoreDirectory = true
            })
            {
                if (save.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    page.Image.Save(save.FileName, ImageFormat.Png);
                    return;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ExternalException) { }
                MessageBox.Show(this, "无法保存图片，请检查文件位置和写入权限。", "年度报告",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !lifetime.IsCancellationRequested)
            {
                lifetime.Cancel();
                lifetime.Dispose();
            }
            base.Dispose(disposing);
        }

        // The indicator is painted over the visible page. It never changes the layout or exported image.
        internal sealed class ReportView : Control
        {
            private readonly System.Windows.Forms.Timer hideThumb = new System.Windows.Forms.Timer { Interval = 900 };
            private readonly ImageAttributes edges = new ImageAttributes();
            private int dragY, dragOffset;
            private bool draggingThumb;
            internal Bitmap Image { get; private set; }
            internal int Offset { get; private set; }
            internal int ContentHeight { get { return Image == null ? 0 : (int)Math.Round(Width * (double)Image.Height / Image.Width); } }
            private int Limit { get { return Math.Max(0, ContentHeight - Height); } }
            private int Px(int units) { return Math.Max(1, (int)Math.Round(units * Width / 560d)); }

            internal ReportView()
            {
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                    ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
                edges.SetWrapMode(WrapMode.TileFlipXY);
                hideThumb.Tick += delegate { hideThumb.Stop(); Invalidate(); };
            }

            internal void SetImage(Bitmap image)
            {
                hideThumb.Stop();
                if (Image != null) Image.Dispose();
                Image = image;
                Offset = 0;
                Invalidate();
            }

            internal void ScrollTo(int position, bool showThumb)
            {
                int target = Math.Max(0, Math.Min(Limit, position));
                bool redraw = target != Offset || (showThumb && !hideThumb.Enabled);
                Offset = target;
                if (showThumb && Limit > 0)
                {
                    hideThumb.Stop();
                    hideThumb.Start();
                }
                if (redraw) Invalidate();
            }

            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);
                Offset = Math.Min(Offset, Limit);
            }

            internal bool ScrollWheel(MouseEventArgs e)
            {
                if (Limit == 0 || e.Delta == 0) return false;
                int lines = SystemInformation.MouseWheelScrollLines;
                int step = lines < 0 ? Height : Px(22) * lines;
                ScrollTo(Offset - (int)Math.Round(e.Delta * (double)step / 120), true);
                var wheel = e as HandledMouseEventArgs;
                if (wheel != null) wheel.Handled = true;
                return true;
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                if (!ScrollWheel(e)) base.OnMouseWheel(e);
            }

            internal bool ScrollKey(Keys key)
            {
                switch (key)
                {
                    case Keys.Home: ScrollTo(0, true); break;
                    case Keys.End: ScrollTo(Limit, true); break;
                    case Keys.PageUp: ScrollTo(Offset - Height, true); break;
                    case Keys.PageDown: ScrollTo(Offset + Height, true); break;
                    case Keys.Up: ScrollTo(Offset - Px(32), true); break;
                    case Keys.Down: ScrollTo(Offset + Px(32), true); break;
                    default: return false;
                }
                return true;
            }

            private int Track { get { return Math.Max(1, Height - 2 * Px(7)); } }
            private int ThumbHeight { get { return Math.Min(Track, Math.Max(Px(28), Track * Height / Math.Max(1, ContentHeight))); } }
            private int Travel { get { return Math.Max(1, Track - ThumbHeight); } }
            private int ThumbTop { get { return Px(7) + (int)Math.Round(Travel * (double)Offset / Math.Max(1, Limit)); } }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left || Limit == 0) return;
                Focus();
                draggingThumb = e.X >= Width - Px(16);
                if (draggingThumb && (e.Y < ThumbTop || e.Y >= ThumbTop + ThumbHeight))
                    ScrollTo((int)Math.Round((e.Y - Px(7) - ThumbHeight / 2d) * Limit / Travel), true);
                dragY = e.Y;
                dragOffset = Offset;
                Capture = true;
                Invalidate();
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (Capture && e.Button == MouseButtons.Left)
                {
                    double factor = draggingThumb ? Limit / (double)Travel : -1d;
                    ScrollTo(dragOffset + (int)Math.Round((e.Y - dragY) * factor), true);
                }
                else if (e.X >= Width - Px(16) && Limit > 0)
                    ScrollTo(Offset, true);
            }

            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                base.OnMouseCaptureChanged(e);
                if (!Capture && !IsDisposed && !Disposing) ScrollTo(Offset, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Image == null || ContentHeight < Height) e.Graphics.Clear(BackColor);
                if (Image == null) return;
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
                e.Graphics.DrawImage(Image, new Rectangle(0, -Offset, Width, ContentHeight),
                    0, 0, Image.Width, Image.Height, GraphicsUnit.Pixel, edges);
                if (Limit <= 0 || (!hideThumb.Enabled && !Capture)) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int width = Px(Capture && draggingThumb ? 5 : 3);
                var thumb = new RectangleF(Width - Px(4) - width, ThumbTop, width, ThumbHeight);
                using (var shape = UiDrawing.RoundedRectangleF(thumb, width / 2f))
                using (var ink = new SolidBrush(Color.FromArgb(Capture ? 152 : 100,
                    UiTheme.IsDark ? Color.White : Color.FromArgb(24, 51, 88))))
                    e.Graphics.FillPath(ink, shape);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    hideThumb.Dispose();
                    edges.Dispose();
                    if (Image != null) { Image.Dispose(); Image = null; }
                }
                base.Dispose(disposing);
            }
        }
    }
}
