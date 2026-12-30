using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace UsagePeek
{
    internal enum PetHoliday
    {
        None, NewYear, SpringFestival, LanternFestival, DragonBoat, MidAutumn, NationalDay, Halloween, Christmas
    }

    internal static class PetHolidays
    {
        // Local decoration dates, independent of public holiday / working-day adjustments.
        internal static PetHoliday On(DateTime localDate)
        {
            int month = localDate.Month, day = localDate.Day;
            if ((month == 12 && day == 31) || (month == 1 && day <= 3)) return PetHoliday.NewYear;
            if (month == 12 && day >= 24) return PetHoliday.Christmas;
            if (month == 10 && day == 31) return PetHoliday.Halloween;

            var lunar = new ChineseLunisolarCalendar();
            if (localDate >= lunar.MinSupportedDateTime && localDate <= lunar.MaxSupportedDateTime)
            {
                int year = lunar.GetYear(localDate);
                int index = lunar.GetMonth(localDate);
                int leap = lunar.GetLeapMonth(year);
                int date = lunar.GetDayOfMonth(localDate);
                // New Year's Eve can be on the 29th or 30th. A leap month has its own index.
                if (lunar.GetDayOfYear(localDate) == lunar.GetDaysInYear(year)) return PetHoliday.SpringFestival;
                if (index != leap)
                {
                    int regular = leap > 0 && index > leap ? index - 1 : index;
                    if (regular == 1 && date <= 7) return PetHoliday.SpringFestival;
                    if (regular == 1 && date == 15) return PetHoliday.LanternFestival;
                    if (regular == 5 && date == 5) return PetHoliday.DragonBoat;
                    if (regular == 8 && date == 15) return PetHoliday.MidAutumn;
                }
            }
            // Mid-Autumn takes precedence if the two celebrations overlap.
            return month == 10 && day <= 7 ? PetHoliday.NationalDay : PetHoliday.None;
        }
    }

    // One transparent ornament for the active pet. Reuse it through every pose and GIF frame.
    internal sealed class HolidayOutfit : IDisposable
    {
        private readonly Bitmap ornament;
        private readonly bool pixel;
        private readonly float size, pivot;
        internal readonly PointF SourcePoint;
        internal readonly PetHoliday Holiday;
        internal readonly Color Tint;
        internal float Headroom { get { return size * pivot; } }

        internal HolidayOutfit(PetHoliday holiday, PetAppearance pet)
        {
            Holiday = holiday;
            pixel = pet == PetAppearance.Clawd;
            bool cap = holiday == PetHoliday.Christmas || holiday == PetHoliday.NewYear || holiday == PetHoliday.Halloween;
            // Anchors in original PNG pixels, upstream of pose, scaling, mirroring and head pats.
            pivot = .5f;
            switch (pet)
            {
                case PetAppearance.WhaleMaid: SourcePoint = new PointF(676, 239); size = 39; break;
                case PetAppearance.PhoebeChibi: SourcePoint = new PointF(131, 208); size = 43; break;
                case PetAppearance.ChatGptGirl: SourcePoint = new PointF(849, 281); size = 32; break;
                case PetAppearance.ClaudeGirl: SourcePoint = new PointF(781, 151); size = 30; break;
                case PetAppearance.MilkFrog:
                    SourcePoint = cap ? new PointF(655, 103) : new PointF(642, 347);
                    size = cap ? 35 : 31;
                    if (cap) pivot = .81f;
                    break;
                default: size = cap ? 48 : 40; pivot = cap ? .81f : .64f; break;
            }
            int ink;
            switch (holiday)
            {
                case PetHoliday.NewYear: ink = 0x294A91; break;
                case PetHoliday.SpringFestival: ink = 0xBB1831; break;
                case PetHoliday.LanternFestival: ink = 0xBD3F1C; break;
                case PetHoliday.DragonBoat: ink = 0x00735C; break;
                case PetHoliday.MidAutumn: ink = 0x43479C; break;
                case PetHoliday.NationalDay: ink = 0xC51D25; break;
                case PetHoliday.Halloween: ink = 0x63257F; break;
                default: ink = 0x00634F; break;
            }
            Tint = Color.FromArgb(255, Color.FromArgb(ink));
            if (pixel && cap)
            {
                ornament = PixelHat(holiday);
                return;
            }
            int resolution = pixel ? 16 : 160;
            ornament = new Bitmap(resolution, resolution, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(ornament))
            {
                g.SmoothingMode = pixel ? SmoothingMode.None : SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.ScaleTransform(resolution / 64f, resolution / 64f);
                if (!pixel && pet != PetAppearance.MilkFrog)
                {
                    g.TranslateTransform(32, 32);
                    g.RotateTransform(pet == PetAppearance.PhoebeChibi ? -10f : 9f);
                    g.TranslateTransform(-32, -32);
                }
                var art = new Art(g);
                switch (holiday)
                {
                    case PetHoliday.NewYear: art.PartyHat(); break;
                    case PetHoliday.SpringFestival: art.PlumKnot(); break;
                    case PetHoliday.LanternFestival: art.Lantern(); break;
                    case PetHoliday.DragonBoat: art.RiceDumpling(); break;
                    case PetHoliday.MidAutumn: art.MoonRabbit(pixel); break;
                    case PetHoliday.NationalDay: art.Rosette(); break;
                    case PetHoliday.Halloween: art.WitchHat(); break;
                    case PetHoliday.Christmas:
                        if (pet == PetAppearance.MilkFrog) art.SantaHat();
                        else art.Bells();
                        break;
                }
            }
        }

        // The brim occupies solid rows on the pixel grid, even on the smallest GIF frames.
        private static Bitmap PixelHat(PetHoliday holiday)
        {
            string[] rows;
            if (holiday == PetHoliday.Christmas)
                rows = new[] {
                    "............", ".....rrrr...", "....rprrrr..", "...rprrrdrr.",
                    "..rprrrddds.", "..rrrrrddwww", ".rrrrrdddwww", ".rrrrddddss.",
                    "ssssssssss..", "wwwwwwwwww..", "wwwwwwwwww..", "ssssssssss.." };
            else if (holiday == PetHoliday.NewYear)
                rows = new[] {
                    "......y.....", ".....yyy....", "......y.....", ".....bbb....",
                    ".....byb....", "....bbyyb...", "....yybbb...", "...bbbbyyb..",
                    "...byyybbb..", "..yybbbbbyb.", "..bbbbbyyyb.", ".ccccccccccc" };
            else rows = new[] {
                "............", "......kkkkk.", ".....kvvvk..", "....kvvvk...",
                "....kvvvk...", "...kvvvvk...", "...kvvvvvk..", "..kvooooovk.",
                "..kooyyyook.", "..kkkykykkk.", "kkkkkyyykkkk", "kkkkkkkkkkkk" };
            const string palette = "rpdwsybcvko";
            int[] colors = { 0xDF243A, 0xFF7673, 0xA71A34, 0xFFFDF4, 0xD5B4A7,
                0xFFCE51, 0x19447A, 0x57E6D1, 0x7654A1, 0x272041, 0xFF7927 };
            var image = new Bitmap(12, 12, PixelFormat.Format32bppPArgb);
            for (int y = 0; y < rows.Length; y++)
                for (int x = 0; x < rows[y].Length; x++)
                {
                    int ink = palette.IndexOf(rows[y][x]);
                    if (ink >= 0) image.SetPixel(x, y, Color.FromArgb(255, Color.FromArgb(colors[ink])));
                }
            return image;
        }

        internal void Draw(Graphics g, PointF at, float scaleX, float scaleY)
        {
            float w = size * scaleX, h = size * scaleY;
            float x = at.X - w * (pixel ? .75f : .5f), y = at.Y - h * pivot;
            if (pixel)
            {
                // Keep the GIF's nearest-neighbour sampling and integer edges.
                g.DrawImage(ornament, Rectangle.Round(new RectangleF(x, y, w, h)), 0, 0,
                    ornament.Width, ornament.Height, GraphicsUnit.Pixel);
            }
            else g.DrawImage(ornament, new RectangleF(x, y, w, h));
        }

        internal void DrawBubbleAccent(Graphics g, Rectangle capsule, float scale)
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(capsule.Left - 3f * scale, capsule.Top - 9f * scale);
            g.ScaleTransform(.41f * scale, .41f * scale);
            var art = new Art(g);
            switch (Holiday)
            {
                case PetHoliday.NewYear: art.Firework(); break;
                case PetHoliday.SpringFestival: art.Plum(); break;
                case PetHoliday.LanternFestival: art.Lantern(); break;
                case PetHoliday.DragonBoat: art.Bamboo(); break;
                case PetHoliday.MidAutumn: art.Moon(); break;
                case PetHoliday.NationalDay: art.Stars(); break;
                case PetHoliday.Halloween: art.Pumpkin(); break;
                case PetHoliday.Christmas: art.Holly(); break;
            }
            g.Restore(state);
        }

        public void Dispose() { ornament.Dispose(); }

        // Original miniature artwork, in a 64 x 64 design space. Never rasterized in the animation loop.
        private sealed class Art
        {
            private const int Gold = 0xFFC34E, Cream = 0xFFF2BB, Wine = 0x79202D, Red = 0xE73243;
            private const int Navy = 0x192843, Leaf = 0x137D63, Pine = 0x094337, Snow = 0xFFFAF0;
            private readonly Graphics g;
            internal Art(Graphics graphics) { g = graphics; }
            private static Color Rgb(int hex) { return Color.FromArgb(255, Color.FromArgb(hex)); }

            private void Oval(int color, float x, float y, float w, float h, int border = 0)
            {
                using (var fill = new SolidBrush(Rgb(color))) g.FillEllipse(fill, x, y, w, h);
                if (border != 0)
                    using (var pen = new Pen(Rgb(border), 2)) g.DrawEllipse(pen, x, y, w, h);
            }

            private static PointF[] Points(float[] xy)
            {
                var points = new PointF[xy.Length / 2];
                for (int i = 0; i < points.Length; i++) points[i] = new PointF(xy[2 * i], xy[2 * i + 1]);
                return points;
            }

            private void Shape(int color, int border, params float[] xy)
            {
                PointF[] points = Points(xy);
                using (var fill = new SolidBrush(Rgb(color))) g.FillPolygon(fill, points);
                if (border != 0)
                    using (var pen = new Pen(Rgb(border), 2) { LineJoin = LineJoin.Round }) g.DrawPolygon(pen, points);
            }

            private void Stroke(int color, float width, params float[] xy)
            {
                using (var pen = new Pen(Rgb(color), width) { StartCap = LineCap.Round,
                    EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawLines(pen, Points(xy));
            }

            private void Star(float x, float y, float radius)
            {
                var points = new float[20];
                for (int i = 0; i < 10; i++)
                {
                    double a = Math.PI * (.2 * i - .5);
                    float r = i % 2 == 0 ? radius : .48f * radius;
                    points[i * 2] = x + (float)Math.Cos(a) * r;
                    points[i * 2 + 1] = y + (float)Math.Sin(a) * r;
                }
                Shape(Gold, 0x9C551D, points);
                Stroke(Cream, 2, x - radius * .4f, y - radius * .23f, x - 1, y - radius * .32f, x, y - radius * .68f);
            }

            internal void SantaHat()
            {
                Shape(Red, Wine, 9,41, 13,26, 21,15, 33,9, 46,10, 57,26, 44,24, 48,41);
                Shape(0xAC1830, 0, 38,15, 55,25, 43,24, 47,40, 36,39);
                Stroke(0xFF7370, 4, 17,30, 21,22, 29,16);
                Oval(Snow, 48,21,14,14,0xA58582);
                Stroke(0x8B6565, 15, 10,45, 23,42, 35,42, 48,45);
                Stroke(0xFFFAF4, 12, 10,45, 23,42, 35,42, 48,45);
                Stroke(0xE9D7D1, 3, 10,49, 24,46, 35,46, 48,49);
            }

            internal void Holly()
            {
                Shape(Leaf, Pine, 32,36, 19,36, 17,29, 8,27, 11,21, 5,11, 16,14, 24,10, 25,19, 33,22);
                Shape(0x25A176, Pine, 32,36, 33,21, 43,19, 46,11, 51,16, 61,14, 56,25, 59,31, 49,32, 45,39);
                Stroke(0x9ED584, 3, 15,20, 31,37, 51,22);
                Oval(0xBD1F32, 15,31,18,18,Wine);
                Oval(Red, 32,28,18,18,Wine);
                Oval(0xF53D4C, 25,40,18,18,Wine);
                Oval(Snow, 20,34,5,5); Oval(Snow, 37,31,5,5); Oval(Snow, 29,44,5,5);
            }

            internal void Bells()
            {
                Shape(Leaf, Pine, 30,25, 16,26, 3,16, 10,15, 6,6, 20,10, 26,7);
                Shape(0x28A46F, Pine, 34,24, 38,9, 45,10, 56,4, 54,13, 61,15, 49,25);
                for (int side = -1; side <= 1; side += 2)
                {
                    GraphicsState state = g.Save();
                    g.TranslateTransform(32, 22);
                    g.RotateTransform(-side * 24);
                    Oval(Gold,-4,29,8,9,0x9A501E);
                    Shape(Gold,0x93501F, -13,30, -9,23, -9,13, -6,7, 0,5, 6,7, 9,14, 9,23, 13,30);
                    Stroke(Cream, 4, -5,20, -4,14, -2,11);
                    Stroke(0xFFF0A1, 3, -10,27, 10,27);
                    g.Restore(state);
                }
                Shape(Red, Wine, 33,21, 13,12, 10,22, 13,31, 32,25, 49,32, 54,20, 50,12);
                Stroke(0xFF8074, 3, 15,17, 30,23, 49,17);
                Oval(0xEF3548, 25,16,14,14,Wine);
                Oval(Snow, 29,19,5,4);
            }

            internal void PartyHat()
            {
                Shape(0x214379, Navy, 10,45, 35,7, 52,49, 31,53);
                Shape(0x4681C7, 0, 16,40, 33,14, 27,42);
                Shape(Gold, 0, 25,25, 30,17, 42,24, 45,32);
                Shape(Gold, 0, 15,39, 20,32, 48,42, 51,49, 40,49);
                Stroke(Navy, 9, 10,45, 29,49, 52,48);
                Stroke(0x80E6ED, 6, 10,45, 29,49, 52,48);
                Star(35,10,9);
                Star(10,19,6); Star(53,28,7);
            }

            internal void Firework()
            {
                for (int i = 0; i < 10; i++)
                {
                    double a = Math.PI * .2 * i;
                    float x = (float)Math.Cos(a), y = (float)Math.Sin(a);
                    Stroke(i % 2 == 0 ? 0x1295BC : 0xDD761F, 5, 32 + x*12, 31 + y*12, 32 + x*22, 31 + y*22);
                    Oval(i % 2 == 0 ? Gold : 0x62DBEB, 29 + x*29, 28 + y*29, 6, 6);
                }
                Star(32,31,11);
            }

            internal void Plum()
            {
                for (int i = 0; i < 5; i++)
                {
                    double a = Math.PI * (i * .4 - .5);
                    float x = 32 + (float)Math.Cos(a) * 15, y = 31 + (float)Math.Sin(a) * 15;
                    Oval(Red,x-13,y-13,26,26,Wine);
                    Oval(0xFF8780,x-7,y-9,10,6);
                }
                Oval(Gold,21,20,22,22,0xA53623);
                Oval(Cream,27,26,10,10);
            }

            internal void PlumKnot()
            {
                Stroke(Wine, 5, 23,29, 21,48, 17,57);
                Stroke(Red, 4, 23,31, 26,47, 24,59);
                Stroke(Wine, 5, 42,28, 40,47, 45,55);
                Stroke(Red, 4, 42,30, 36,45, 38,57);
                Stroke(Gold, 4, 14,24, 32,43, 51,24);
                Oval(Gold,27,39,10,10,Wine);
                Shape(0xAE0D2B,Wine, 30,22, 9,14, 3,24, 10,34, 31,26, 55,32, 61,21, 54,12);
                var state = g.Save();
                g.TranslateTransform(9,1);
                g.ScaleTransform(.72f,.72f);
                Plum();
                g.Restore(state);
            }

            internal void Lantern()
            {
                Stroke(0xAE2D22, 4, 32,4, 32,57);
                Stroke(Gold, 3, 28,47, 25,59);
                Stroke(Gold, 3, 36,47, 39,59);
                Oval(Red,7,11,50,36,Wine);
                Oval(0xFC5D2B,16,11,32,36,0xAE1D2D);
                Oval(0xFF9540,25,11,14,36,0xCE3929);
                Stroke(0x88202A, 9, 23,11, 41,11);
                Stroke(Gold, 5, 23,11, 41,11);
                Stroke(0x88202A, 8, 23,46, 41,46);
                Stroke(Gold, 4, 23,46, 41,46);
                Oval(Cream,15,19,6,8);
            }

            internal void Bamboo()
            {
                Shape(0x42AD77, Pine, 10,49, 14,28, 27,11, 39,4, 31,27);
                Shape(Leaf, Pine, 10,49, 27,31, 43,22, 61,21, 44,38, 24,45);
                Stroke(0xAEDB79, 3, 22,36, 45,29);
                Stroke(Pine, 4, 7,57, 19,36, 25,20);
                Oval(Gold,17,41,11,11,0x915023);
            }

            internal void RiceDumpling()
            {
                Shape(0xE9F5D0,Pine, 6,39, 24,12, 33,6, 39,10, 57,43, 31,55);
                Oval(Snow,28,12,9,7);
                Shape(0x37A977,Pine, 7,34, 22,20, 57,42, 47,51, 31,57, 10,49);
                Shape(Leaf,Pine, 6,36, 26,32, 48,22, 58,40, 54,49, 31,57, 12,49);
                Stroke(0x81D793,3, 15,42, 33,37, 47,30);
                Stroke(Gold,4, 26,13, 30,34, 38,54);
                Stroke(Cream,3, 8,37, 31,34, 53,29);
                Stroke(Gold,3, 31,34, 22,31, 19,25, 25,25, 31,34, 39,24, 44,26, 42,32, 31,34, 26,46);
                Oval(0xED5234,27,30,9,9,0x92361F);
            }

            internal void Moon(bool star = true)
            {
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(36,5, 1,2, -7,53, 29,58);
                    path.AddBezier(29,58, 43,60, 55,51, 57,39);
                    path.AddBezier(57,39, 33,53, 12,23, 36,5);
                    using (var fill = new SolidBrush(Rgb(Gold))) g.FillPath(fill,path);
                    using (var rim = new Pen(Rgb(0x955329),2)) g.DrawPath(rim,path);
                }
                Stroke(Cream,3, 18,14, 13,21, 11,30);
                if (star) Star(47,17,11);
            }

            internal void MoonRabbit(bool pixel)
            {
                Moon(false);
                Oval(Snow,29,10,9,25,0x735368);
                Oval(Snow,40,8,10,26,0x735368);
                Stroke(0xF9AAB0,3, 34,16, 34,25);
                Stroke(0xF9AAB0,3, 45,14, 45,24);
                Oval(Snow,23,25,33,24,0x735368);
                if (pixel)
                {
                    // One complete source pixel per eye at 16 x 16.
                    using (var eyes = new SolidBrush(Rgb(Navy)))
                    {
                        g.FillRectangle(eyes,28,32,4,4);
                        g.FillRectangle(eyes,44,32,4,4);
                    }
                    using (var nose = new SolidBrush(Rgb(0xEC8390))) g.FillRectangle(nose,36,36,4,4);
                }
                else
                {
                    Oval(Navy,30,34,4,5); Oval(Navy,45,34,4,5);
                    Oval(0xEC8390,38,39,4,3);
                }
                Star(18,46,8);
            }

            internal void Stars()
            {
                Star(25,34,21);
                Star(48,16,10);
                Star(50,49,7);
            }

            internal void Rosette()
            {
                Shape(Red,Wine, 22,28, 9,58, 22,54, 26,61, 34,39, 42,60, 46,53, 58,56, 44,28);
                Stroke(Gold,3, 24,38, 18,51); Stroke(Gold,3, 40,37, 47,50);
                Oval(0xB61C2F,7,2,50,45,Wine);
                Oval(Red,11,6,42,37,0xFF7857);
                Star(32,25,20);
            }

            internal void Pumpkin()
            {
                Stroke(Pine,7, 32,19, 35,9, 42,6);
                Oval(0xDC5419,4,15,56,40,0x663029);
                Oval(0xFF8B19,14,14,35,42,0xB74D16);
                Oval(0xFFAD2C,23,15,17,41);
                Shape(Navy,0, 11,33, 18,23, 26,33);
                Shape(Navy,0, 38,33, 46,23, 53,33);
                Stroke(Navy,4, 17,40, 25,46, 31,42, 38,46, 47,39);
            }

            internal void WitchHat()
            {
                Shape(0x4A3679,Navy, 12,42, 23,13, 31,7, 50,4, 39,15, 47,40);
                Shape(0x775BA1,0, 19,36, 27,16, 36,11, 28,30);
                Shape(0xFF782D,Navy, 16,31, 44,27, 47,39, 12,44);
                Oval(0x362456,3,36,58,16,Navy);
                Stroke(0x8263B3,3, 10,44, 26,42, 47,41);
                Star(33,35,10);
                Star(51,16,6);
            }
        }
    }
}
