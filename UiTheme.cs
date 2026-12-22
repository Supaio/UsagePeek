using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace UsagePeek
{
    internal static class UiColors
    {
        private static readonly Color[] light =
        {
            Color.FromArgb(245, 246, 250), Color.White,
            Color.FromArgb(29, 29, 31), Color.FromArgb(81, 81, 84),
            Color.FromArgb(134, 134, 139), Color.FromArgb(224, 228, 236),
            Color.FromArgb(0, 122, 255), Color.FromArgb(232, 242, 255),
            Color.FromArgb(30, 174, 72), Color.FromArgb(217, 130, 0),
            Color.FromArgb(230, 56, 49), Color.FromArgb(232, 234, 240),
            Color.FromArgb(233, 236, 242), Color.FromArgb(222, 227, 236),
            Color.FromArgb(0, 121, 254), Color.FromArgb(0, 106, 230),
            Color.FromArgb(0, 90, 200), Color.FromArgb(206, 210, 219),
            Color.FromArgb(164, 82, 222)
        };
        private static readonly Color[] dark =
        {
            Color.FromArgb(18, 20, 27), Color.FromArgb(22, 24, 32),
            Color.FromArgb(245, 247, 250), Color.FromArgb(196, 201, 212),
            Color.FromArgb(138, 144, 158), Color.FromArgb(56, 60, 74),
            Color.FromArgb(24, 144, 255), Color.FromArgb(28, 52, 86),
            Color.FromArgb(40, 224, 108), Color.FromArgb(255, 196, 26),
            Color.FromArgb(255, 76, 66), Color.FromArgb(46, 50, 62),
            Color.FromArgb(34, 37, 46), Color.FromArgb(48, 52, 64),
            Color.FromArgb(24, 136, 255), Color.FromArgb(46, 154, 255),
            Color.FromArgb(12, 114, 228), Color.FromArgb(72, 76, 90),
            Color.FromArgb(191, 96, 248)
        };
        private static Color Get(int index) { return (UiTheme.IsDark ? dark : light)[index]; }
        public static Color Background { get { return Get(0); } }
        public static Color Surface { get { return Get(1); } }
        public static Color Text { get { return Get(2); } }
        public static Color Secondary { get { return Get(3); } }
        public static Color Muted { get { return Get(4); } }
        public static Color Border { get { return Get(5); } }
        public static Color Accent { get { return Get(6); } }
        public static Color Selection { get { return Get(7); } }
        public static Color Success { get { return Get(8); } }
        public static Color Warning { get { return Get(9); } }
        public static Color Danger { get { return Get(10); } }
        public static Color Track { get { return Get(11); } }
        public static Color Field { get { return Get(12); } }
        public static Color FieldHover { get { return Get(13); } }
        public static Color Primary { get { return Get(14); } }
        public static Color PrimaryHover { get { return Get(15); } }
        public static Color PrimaryPressed { get { return Get(16); } }
        public static Color SwitchOff { get { return Get(17); } }
        public static Color WeeklyQuota { get { return Get(18); } }
        public static Color AccentCyan { get { return UiTheme.IsDark ? Color.FromArgb(100, 210, 255) : Color.FromArgb(50, 173, 230); } }
        public static Color WeeklyIndigo { get { return UiTheme.IsDark ? Color.FromArgb(94, 92, 230) : Color.FromArgb(88, 86, 214); } }
        public static Color Sidebar { get { return UiTheme.IsDark ? Color.FromArgb(17, 18, 22) : Color.FromArgb(236, 239, 245); } }
        public static Color SegmentActive { get { return UiTheme.IsDark ? Color.FromArgb(62, 66, 80) : Color.White; } }
#if USAGEPEEK_QA
        internal static Color? GlassShellTintOverrideForTesting { get; set; }
        public static Color GlassShellTint { get { return GlassShellTintOverrideForTesting ?? (UiTheme.IsDark ? Color.FromArgb(200, 7, 8, 13) : Color.FromArgb(0, 0, 0, 0)); } }
#else
        public static Color GlassShellTint { get { return UiTheme.IsDark ? Color.FromArgb(200, 7, 8, 13) : Color.FromArgb(0, 0, 0, 0); } }
#endif
        public static Color GlassCardFill { get { return UiTheme.IsDark ? Color.FromArgb(145, 9, 11, 17) : Color.FromArgb(92, 255, 255, 255); } }
        public static Color GlassCardHoverFill { get { return UiTheme.IsDark ? Color.FromArgb(168, 16, 19, 28) : Color.FromArgb(132, 255, 255, 255); } }
        public static Color GlassCardRimTop { get { return UiTheme.IsDark ? Color.FromArgb(66, 255, 255, 255) : Color.FromArgb(245, 255, 255, 255); } }
        public static Color GlassCardRimMid { get { return UiTheme.IsDark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(46, 15, 23, 42); } }
        public static Color GlassCardRimBottom { get { return UiTheme.IsDark ? Color.FromArgb(38, 255, 255, 255) : Color.FromArgb(195, 255, 255, 255); } }
        public static Color GlassPillFill { get { return UiTheme.IsDark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(118, 255, 255, 255); } }
        public static Color GlassPillHover { get { return UiTheme.IsDark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(168, 255, 255, 255); } }
        public static Color GlassPillActive { get { return UiTheme.IsDark ? Color.FromArgb(52, 255, 255, 255) : Color.FromArgb(228, 255, 255, 255); } }
        public static Color GlassNeonGreenStart { get { return UiTheme.IsDark ? Color.FromArgb(20, 202, 84) : Color.FromArgb(22, 186, 78); } }
        public static Color GlassNeonGreenEnd { get { return UiTheme.IsDark ? Color.FromArgb(66, 246, 126) : Color.FromArgb(46, 214, 102); } }
        public static Color GlassNeonGreenGlow { get { return UiTheme.IsDark ? Color.FromArgb(72, 36, 228, 106) : Color.FromArgb(48, 30, 190, 86); } }
        public static Color GlassDivider { get { return UiTheme.IsDark ? Color.FromArgb(28, 255, 255, 255) : Color.FromArgb(34, 15, 23, 42); } }

        internal static Color Map(Color value, bool wasDark)
        {
            if (value.A == 0) return value;
            Color oldSidebar = wasDark ? Color.FromArgb(17, 18, 22) : Color.FromArgb(236, 239, 245);
            if (value.ToArgb() == oldSidebar.ToArgb()) return Sidebar;
            Color oldSeg = wasDark ? Color.FromArgb(56, 60, 72) : Color.White;
            if (wasDark && value.ToArgb() == oldSeg.ToArgb()) return SegmentActive;
            Color[] old = wasDark ? dark : light;
            Color[] next = UiTheme.IsDark ? dark : light;
            for (int index = 0; index < old.Length; index++)
                if (value.ToArgb() == old[index].ToArgb()) return next[index];
            return value;
        }

        public static Color Normalize(Color value)
        {
            Color mapped = Map(value, false);
            return mapped.ToArgb() != value.ToArgb() ? mapped : Map(value, true);
        }
    }

    internal sealed class ThemeChangedEventArgs : EventArgs
    {
        public bool WasDark { get; private set; }
        public ThemeChangedEventArgs(bool wasDark) { WasDark = wasDark; }
    }

    internal static class UiTheme
    {
        private static UsageThemeMode mode = UsageThemeMode.System;
        private static bool dark = ReadSystemDark();
        public static bool IsDark { get { return dark; } }
        public static UsageThemeMode Mode { get { return mode; } }
        public static event EventHandler<ThemeChangedEventArgs> Changed;

        public static void SetMode(UsageThemeMode value)
        {
            mode = value;
            UpdateSystemTheme(ReadSystemDark());
        }

        public static void RefreshSystemTheme()
        {
            if (mode == UsageThemeMode.System) UpdateSystemTheme(ReadSystemDark());
        }

        internal static void UpdateSystemTheme(bool systemDark)
        {
            bool resolved = mode == UsageThemeMode.Dark ||
                (mode == UsageThemeMode.System && systemDark);
            if (dark == resolved) return;
            bool previous = dark;
            dark = resolved;
            EventHandler<ThemeChangedEventArgs> handler = Changed;
            if (handler != null) handler(null, new ThemeChangedEventArgs(previous));
        }

        private static bool ReadSystemDark()
        {
            try
            {
                object value = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1);
                return value is int && (int)value == 0;
            }
            catch { return false; }
        }

        public static void Apply(Control root, bool wasDark)
        {
            root.BackColor = UiColors.Map(root.BackColor, wasDark);
            if (root.ForeColor.ToArgb() != Color.White.ToArgb())
                root.ForeColor = UiColors.Map(root.ForeColor, wasDark);
            Button button = root as Button;
            if (button != null)
            {
                bool primary = button.Tag is bool && (bool)button.Tag;
                if (primary)
                {
                    button.BackColor = UiColors.Primary;
                    button.ForeColor = Color.White;
                    button.FlatAppearance.MouseOverBackColor = UiColors.PrimaryHover;
                    button.FlatAppearance.MouseDownBackColor = UiColors.PrimaryPressed;
                }
                else
                {
                    button.FlatAppearance.MouseOverBackColor = UiColors.Selection;
                    button.FlatAppearance.MouseDownBackColor = UiColors.FieldHover;
                }
            }
            LinkLabel link = root as LinkLabel;
            if (link != null)
            {
                link.LinkColor = UiColors.Accent;
                link.ActiveLinkColor = UiColors.Accent;
            }
            foreach (Control child in root.Controls) Apply(child, wasDark);
            root.Invalidate();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DwmMargins
        {
            public int Left;
            public int Right;
            public int Top;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public uint GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(
            IntPtr window, int attribute, ref int value, int size);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(
            IntPtr window, ref DwmMargins margins);

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(
            IntPtr hwnd, ref WindowCompositionAttributeData data);

        public static bool TryApplyGlassBackdrop(Form form)
        {
            if (form == null || !form.IsHandleCreated) return false;
            try
            {
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(form.Handle, 33, ref round, sizeof(int));
                if (form.FormBorderStyle == FormBorderStyle.None)
                {
                    // Disable slow Windows 11 WS_CAPTION open/close DWM transitions (~250-350ms)
                    // so borderless glass popovers appear instantaneously while keeping Acrylic + rounded corners.
                    int disableTransitions = 1;
                    DwmSetWindowAttribute(form.Handle, 3, ref disableTransitions, sizeof(int));
                }
                int darkMode = dark ? 1 : 0;
                if (DwmSetWindowAttribute(form.Handle, 20, ref darkMode, sizeof(int)) != 0)
                    DwmSetWindowAttribute(form.Handle, 19, ref darkMode, sizeof(int));

                // Official Windows 11 22H2/24H2/26H2 hardware Acrylic backdrop (requires WS_CAPTION + WM_NCCALCSIZE=0 + DwmExtendFrameIntoClientArea(-1)).
                // SetWindowCompositionAttribute is deprecated/broken on Win11 24H2+ and used only as a Windows 10 fallback.
                int acrylic = 3; // DWMSBT_TRANSIENTWINDOW
                bool appliedBackdrop = DwmSetWindowAttribute(form.Handle, 38, ref acrylic, sizeof(int)) == 0;
                if (!appliedBackdrop)
                {
                    AccentPolicy accent = new AccentPolicy
                    {
                        AccentState = 4, // ACCENT_ENABLE_ACRYLICBLURBEHIND (Windows 10 fallback)
                        AccentFlags = 2,
                        GradientColor = dark ? 0x401A1410u : 0x36FAF6F2u,
                        AnimationId = 0
                    };
                    int size = Marshal.SizeOf(accent);
                    IntPtr ptr = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.StructureToPtr(accent, ptr, false);
                        WindowCompositionAttributeData data = new WindowCompositionAttributeData
                        {
                            Attribute = 19, // WCA_ACCENT_POLICY
                            Data = ptr,
                            SizeOfData = size
                        };
                        appliedBackdrop = SetWindowCompositionAttribute(form.Handle, ref data) != 0;
                    }
                    finally { Marshal.FreeHGlobal(ptr); }
                }
                if (!appliedBackdrop) return false;

                DwmMargins margins = new DwmMargins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                return DwmExtendFrameIntoClientArea(form.Handle, ref margins) == 0;
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
            catch (System.Security.SecurityException) { return false; }
        }

        public static bool TryApplyRoundedCorners(Form form)
        {
            if (!form.IsHandleCreated) return false;
            try
            {
                // Windows 11 clips these edges in the compositor, preserving
                // antialiasing that a WinForms Region cannot provide.
                int preference = 2; // DWMWCP_ROUND
                return DwmSetWindowAttribute(form.Handle, 33, ref preference,
                    sizeof(int)) == 0;
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
        }

        public static void ApplyTitleBar(Form form)
        {
            if (!form.IsHandleCreated) return;
            try
            {
                int value = dark ? 1 : 0;
                if (DwmSetWindowAttribute(form.Handle, 20, ref value, sizeof(int)) != 0)
                    DwmSetWindowAttribute(form.Handle, 19, ref value, sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        public static bool TrySetCloaked(Form form, bool cloaked)
        {
            if (form == null || form.IsDisposed || !form.IsHandleCreated) return false;
            return TrySetCloaked(form.Handle, cloaked);
        }

        internal static bool TrySetCloaked(IntPtr handle, bool cloaked)
        {
            if (handle == IntPtr.Zero) return false;
            try
            {
                int value = cloaked ? 1 : 0; // DWMWA_CLOAK
                return DwmSetWindowAttribute(handle, 13, ref value, sizeof(int)) == 0;
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
            catch (System.Security.SecurityException) { return false; }
        }

        public static void TryDisableTransitions(Form form)
        {
            if (form == null || form.IsDisposed || !form.IsHandleCreated) return;
            try
            {
                int disableTransitions = 1; // DWMWA_TRANSITIONS_FORCEDISABLED
                DwmSetWindowAttribute(form.Handle, 3, ref disableTransitions, sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (System.Security.SecurityException) { }
        }

        public static void TryApplyPopupChrome(Control popup)
        {
            if (popup == null || popup.IsDisposed || !popup.IsHandleCreated) return;
            try
            {
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(popup.Handle, 33, ref round, sizeof(int));
                int darkMode = dark ? 1 : 0;
                if (DwmSetWindowAttribute(popup.Handle, 20, ref darkMode, sizeof(int)) != 0)
                    DwmSetWindowAttribute(popup.Handle, 19, ref darkMode, sizeof(int));
                int disableTransitions = 1; // DWMWA_TRANSITIONS_FORCEDISABLED
                DwmSetWindowAttribute(popup.Handle, 3, ref disableTransitions, sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            catch (System.Security.SecurityException) { }
        }
    }
}
