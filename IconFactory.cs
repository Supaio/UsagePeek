using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace UsagePeek
{
    internal static class IconFactory
    {
        private static readonly Lazy<Bitmap> logoBitmap = new Lazy<Bitmap>(LoadLogoBitmap);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        internal static Bitmap LogoBitmap
        {
            get { return logoBitmap.Value; }
        }

        public static Icon Create()
        {
            try
            {
                Assembly entryAssembly = Assembly.GetEntryAssembly();
                string executablePath = entryAssembly == null
                    ? null
                    : entryAssembly.Location;
                if (!string.IsNullOrEmpty(executablePath) && File.Exists(executablePath))
                {
                    using (Icon executableIcon = Icon.ExtractAssociatedIcon(executablePath))
                    {
                        if (executableIcon != null)
                        {
                            return (Icon)executableIcon.Clone();
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Keep the tray usable even if Windows cannot read the executable icon.
            }

            return CreateFallback();
        }

        private static Bitmap LoadLogoBitmap()
        {
            using (Stream stream = typeof(IconFactory).Assembly.GetManifestResourceStream("UsagePeek.Assets.Logo.png"))
            {
                if (stream == null)
                {
                    return null;
                }

                using (Image image = Image.FromStream(stream))
                {
                    return new Bitmap(image);
                }
            }
        }

        private static Icon CreateFallback()
        {
            Bitmap logo = LogoBitmap;
            if (logo == null)
            {
                return (Icon)SystemIcons.Application.Clone();
            }

            using (Bitmap bitmap = new Bitmap(logo, 32, 32))
            {
                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (Icon temporary = Icon.FromHandle(handle))
                    {
                        return (Icon)temporary.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(handle);
                }
            }
        }
    }
}
