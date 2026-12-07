#if USAGEPEEK_QA
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UsagePeek
{
    internal sealed class PetSizeDialog : DpiAwareForm
    {
        private const int WmNclButtonDown = 0xA1;
        private const int HtCaption = 0x2;

        private readonly ModernNumberControl sizeInput;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(
            IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

        public PetSizeDialog(int initialPercent)
        {
            Text = "自定义桌宠大小";
            ClientSize = new Size(320, 176);
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = UiColors.Background;
            ForeColor = UiColors.Text;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            AutoScroll = true;
            DoubleBuffered = true;
            UseGlassBackdrop = true;

            GlassLabel titleLabel = new GlassLabel();
            titleLabel.BackColor = Color.Transparent;
            titleLabel.Font = new Font("Microsoft YaHei UI", 11f,
                FontStyle.Bold);
            titleLabel.ForeColor = ForeColor;
            titleLabel.Location = new Point(22, 18);
            titleLabel.Size = new Size(242, 28);
            titleLabel.Text = "桌宠缩放比例";

            GlyphButtonControl closeButton = new GlyphButtonControl("×", false);
            closeButton.VisualStyle = GlyphButtonStyle.CircleIcon;
            closeButton.IconKind = "close";
            closeButton.Size = new Size(28, 28);
            closeButton.Location = new Point(274, 16);
            closeButton.Font = new Font("Segoe UI", 12f, FontStyle.Regular);
            closeButton.ForeColor = UiColors.Muted;
            closeButton.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            GlassLabel hintLabel = new GlassLabel();
            hintLabel.BackColor = Color.Transparent;
            hintLabel.Font = new Font("Microsoft YaHei UI", 7.8f,
                FontStyle.Regular);
            hintLabel.ForeColor = UiColors.Muted;
            hintLabel.Location = new Point(22, 48);
            hintLabel.Size = new Size(276, 22);
            hintLabel.Text = "可设置 50%–200%，多显示器缩放仍会自动适配";

            sizeInput = new ModernNumberControl();
            sizeInput.Minimum = DisplayModePreference.MinimumPetScalePercent;
            sizeInput.Maximum = DisplayModePreference.MaximumPetScalePercent;
            sizeInput.Increment = 5;
            sizeInput.Value = Math.Max((int)sizeInput.Minimum,
                Math.Min((int)sizeInput.Maximum, initialPercent));
            sizeInput.TextAlign = HorizontalAlignment.Center;
            sizeInput.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
            sizeInput.BackColor = UiColors.Surface;
            sizeInput.ForeColor = UiColors.Text;
            sizeInput.Location = new Point(22, 80);
            sizeInput.Size = new Size(152, 32);

            Button cancelButton = CreateButton("取消", false);
            cancelButton.Location = new Point(126, 128);
            cancelButton.DialogResult = DialogResult.Cancel;

            Button confirmButton = CreateButton("应用", true);
            confirmButton.Location = new Point(218, 128);
            confirmButton.DialogResult = DialogResult.OK;

            Controls.Add(titleLabel);
            Controls.Add(closeButton);
            Controls.Add(hintLabel);
            Controls.Add(sizeInput);
            Controls.Add(cancelButton);
            Controls.Add(confirmButton);

            MouseDown += DragWindow;
            titleLabel.MouseDown += DragWindow;
            hintLabel.MouseDown += DragWindow;
            AcceptButton = confirmButton;
            CancelButton = cancelButton;
            InitializeDpiLayout();
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, WmNclButtonDown, new IntPtr(HtCaption), IntPtr.Zero);
        }

        public int SelectedPercent
        {
            get { return Decimal.ToInt32(sizeInput.Value); }
        }

        public void PlaceNearCursor()
        {
            Screen screen = Screen.FromPoint(Cursor.Position);
            PrepareForScreen(screen);
            Rectangle area = screen.WorkingArea;
            Location = new Point(
                area.Left + Math.Max(8, (area.Width - Width) / 2),
                area.Top + Math.Max(8, (area.Height - Height) / 2));
        }

        private static Button CreateButton(string text, bool accent)
        {
            Button button = new RoundedButton();
            UiDrawing.StyleButton(button, accent);
            button.Font = new Font("Microsoft YaHei UI", 8.2f,
                FontStyle.Regular);
            button.Size = new Size(80, 32);
            button.Text = text;
            return button;
        }
    }
}
#endif
