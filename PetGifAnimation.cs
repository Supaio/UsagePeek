using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace UsagePeek
{
    // Decode an embedded GIF once and preserve its frame delays, alpha, and body anchors.
    internal sealed class PetGifAnimation : IDisposable
    {
        private const string ResourcePrefix = "UsagePeek.Assets.Clawd.";
        private const int GifFrameDelay = 0x5100;
        private readonly Bitmap[] frames;
        private readonly Bitmap[] mirroredFrames;
        private readonly int[] frameEnds;
        private readonly float[] frameBodyCenterX;
        private readonly float[] frameHeadTopY;
        private readonly float[] frameBodyBottomY;
#if USAGEPEEK_QA
        private readonly int connectedLimbFrameCount;
        private readonly int mirroredSymbolFrameCount;
#endif

        internal readonly string FileName;
        internal readonly float DesignScale;
        internal readonly float CenterX;
        internal readonly float GroundY;
        internal readonly bool FacesLeft;
        internal readonly Rectangle ContentUnionBounds;

        internal PetGifAnimation(string file, float designScale, float centerX, float groundY,
            bool facesLeft = false, int goldEffectOffsetY = 0,
            bool connectDetachedLimbs = false, bool preserveMirroredSymbols = false)
        {
            FileName = file;
            DesignScale = designScale;
            CenterX = centerX;
            GroundY = groundY;
            FacesLeft = facesLeft;
            string resource = ResourcePrefix + file;
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                if (stream == null)
                    throw new InvalidOperationException("缺少桌宠动画资源：" + resource);
                using (Image gif = Image.FromStream(stream))
                {
                    FrameDimension dimension = FrameDimension.Time;
                    int count = gif.GetFrameCount(dimension);
                    byte[] delays = Array.Exists(gif.PropertyIdList, id => id == GifFrameDelay)
                        ? gif.GetPropertyItem(GifFrameDelay).Value : new byte[0];
                    frames = new Bitmap[count];
                    mirroredFrames = preserveMirroredSymbols ? new Bitmap[count] : null;
                    frameEnds = new int[count];
                    frameBodyCenterX = new float[count];
                    frameHeadTopY = new float[count];
                    frameBodyBottomY = new float[count];
                    int unionLeft = gif.Width;
                    int unionTop = gif.Height;
                    int unionRight = -1;
                    int unionBottom = -1;
                    float maxBodyBottom = 0f;
                    int end = 0;
                    int groundYLimit = (int)Math.Round(groundY, MidpointRounding.AwayFromZero);
#if USAGEPEEK_QA
                    int bridgedFrames = 0;
                    int mirroredFramesBuilt = 0;
#endif
                    try
                    {
                        for (int index = 0; index < count; index++)
                        {
                            gif.SelectActiveFrame(dimension, index);
                            Bitmap frame = new Bitmap(gif.Width, gif.Height, PixelFormat.Format32bppPArgb);
                            frames[index] = frame;
                            using (Graphics graphics = Graphics.FromImage(frame))
                            {
                                graphics.CompositingMode = CompositingMode.SourceCopy;
                                graphics.DrawImage(gif, new Rectangle(Point.Empty, frame.Size),
                                    0, 0, gif.Width, gif.Height, GraphicsUnit.Pixel);
                            }

                            int delay = index * 4 + 4 <= delays.Length
                                ? 10 * BitConverter.ToInt32(delays, index * 4) : 100;
                            end += delay > 0 ? delay : 100;
                            frameEnds[index] = end;

                            if (goldEffectOffsetY != 0)
                            {
                                ShiftSolidColorPixelsY(frame, 240, 240, 144, goldEffectOffsetY);
                            }

                            if (connectDetachedLimbs && ConnectDetachedLimbs(frame, groundYLimit))
                            {
#if USAGEPEEK_QA
                                bridgedFrames++;
#endif
                            }

                            float bodyCx, headTop, bodyBottom;
                            MeasureFrameMetrics(frame, centerX, groundY,
                                ref unionLeft, ref unionTop, ref unionRight, ref unionBottom,
                                out bodyCx, out headTop, out bodyBottom);
                            frameBodyCenterX[index] = bodyCx;
                            frameHeadTopY[index] = headTop;
                            frameBodyBottomY[index] = bodyBottom;
                            if (bodyBottom > maxBodyBottom) maxBodyBottom = bodyBottom;

                            if (mirroredFrames != null)
                            {
                                Bitmap mirrored = CreateMirroredSymbolFrame(frame);
                                if (mirrored != null)
                                {
                                    mirroredFrames[index] = mirrored;
#if USAGEPEEK_QA
                                    mirroredFramesBuilt++;
#endif
                                }
                                else
                                {
                                    mirroredFrames[index] = frame;
                                }
                            }
                        }

                        // Seated poses (e.g. typing behind the laptop) occlude the legs; align
                        // their resting ground offset to GroundY while keeping subtle body bob.
                        if (maxBodyBottom > 0f && maxBodyBottom < groundY - 4f)
                        {
                            float seatedShift = groundY - maxBodyBottom;
                            for (int index = 0; index < count; index++)
                                frameBodyBottomY[index] += seatedShift;
                        }
                    }
                    catch
                    {
                        Dispose();
                        throw;
                    }

#if USAGEPEEK_QA
                    connectedLimbFrameCount = bridgedFrames;
                    mirroredSymbolFrameCount = mirroredFramesBuilt;
#endif

                    ContentUnionBounds = unionRight >= unionLeft && unionBottom >= unionTop
                        ? Rectangle.FromLTRB(unionLeft, unionTop, unionRight + 1, unionBottom + 1)
                        : new Rectangle(0, 0, gif.Width, gif.Height);
                }
            }
        }

        private static void ShiftSolidColorPixelsY(
            Bitmap frame, byte targetR, byte targetG, byte targetB, int deltaY)
        {
            int width = frame.Width;
            int height = frame.Height;
            if (width <= 0 || height <= 0 || deltaY == 0) return;

            Rectangle bounds = new Rectangle(0, 0, width, height);
            BitmapData data = frame.LockBits(bounds, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            try
            {
                int stride = Math.Abs(data.Stride);
                int totalBytes = stride * height;
                byte[] source = new byte[totalBytes];
                byte[] destination = new byte[totalBytes];
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), source, y * stride, stride);
                }
                Buffer.BlockCopy(source, 0, destination, 0, totalBytes);

                bool shifted = false;
                for (int y = 0; y < height; y++)
                {
                    int rowOffset = y * stride;
                    for (int x = 0; x < width; x++)
                    {
                        int offset = rowOffset + x * 4;
                        if (source[offset + 3] == 255 &&
                            source[offset] == targetB &&
                            source[offset + 1] == targetG &&
                            source[offset + 2] == targetR)
                        {
                            destination[offset] = 0;
                            destination[offset + 1] = 0;
                            destination[offset + 2] = 0;
                            destination[offset + 3] = 0;
                            shifted = true;
                        }
                    }
                }
                if (!shifted) return;

                for (int y = 0; y < height; y++)
                {
                    int targetY = y + deltaY;
                    if (targetY < 0 || targetY >= height) continue;
                    int srcRowOffset = y * stride;
                    int dstRowOffset = targetY * stride;
                    for (int x = 0; x < width; x++)
                    {
                        int srcOffset = srcRowOffset + x * 4;
                        if (source[srcOffset + 3] == 255 &&
                            source[srcOffset] == targetB &&
                            source[srcOffset + 1] == targetG &&
                            source[srcOffset + 2] == targetR)
                        {
                            int dstOffset = dstRowOffset + x * 4;
                            if (destination[dstOffset + 3] < 16)
                            {
                                destination[dstOffset] = targetB;
                                destination[dstOffset + 1] = targetG;
                                destination[dstOffset + 2] = targetR;
                                destination[dstOffset + 3] = 255;
                            }
                        }
                    }
                }

                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(destination, y * stride, IntPtr.Add(data.Scan0, y * data.Stride), stride);
                }
            }
            finally
            {
                frame.UnlockBits(data);
            }
        }

        private struct BodyComponent
        {
            public List<int> Pixels;
            public int MinX;
            public int MaxX;
            public int MinY;
            public int MaxY;
            public int BodyPixels;
        }

        private static bool IsBodyColor(byte r, byte g, byte b, byte a)
        {
            if (a < 200) return false;
            return r >= 180 && r <= 235 && g >= 105 && g <= 155 &&
                b >= 75 && b <= 125 && (r - g) >= 55;
        }

        private static bool IsBodyOrShadeColor(byte r, byte g, byte b, byte a)
        {
            if (a < 180) return false;
            if (IsBodyColor(r, g, b, a)) return true;
            // Include opaque GIF-dithered terracotta leg-top transition shades.
            return r >= 175 && r <= 235 && g >= 115 && g <= 165 &&
                b >= 85 && b <= 145 && (r - g) >= 35 && (r - b) >= 45;
        }

        private static bool IsDarkFeatureColor(byte r, byte g, byte b, byte a)
        {
            if (a < 180) return false;
            return (r <= 55 && g <= 55 && b <= 55) ||
                (r >= 60 && r <= 195 && g >= 35 && g <= 130 &&
                 b >= 20 && b <= 105 && r >= g && g >= b - 10);
        }

        private static bool IsQuestionMarkCorePixel(byte r, byte g, byte b, byte a)
        {
            if (a < 16) return false;
            // Blue question mark pixels in clawd-working-confused.gif
            if (b >= 150 && (b - r) >= 20) return true;
            // Yellow question mark pixels in clawd-working-confused.gif
            if (r >= 220 && g >= 155 && b <= 60) return true;
            return false;
        }

        private static bool IsQuestionMarkFringePixel(bool blueGlyph, byte r, byte g, byte b, byte a)
        {
            if (a < 16) return false;
            if (blueGlyph)
            {
                if (b >= 150 && (b - r) >= 20) return true;
                return b >= 135 && g >= 135 && r <= 185 && !IsBodyColor(r, g, b, a);
            }
            if (r >= 220 && g >= 155 && b <= 60) return true;
            return r >= 215 && g >= 138 && b <= 75 && (r - b) >= 145;
        }

        private static byte[] CopyFrameBytes(Bitmap frame, out int stride)
        {
            int width = frame.Width;
            int height = frame.Height;
            Rectangle bounds = new Rectangle(0, 0, width, height);
            BitmapData data = frame.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                stride = Math.Abs(data.Stride);
                byte[] buffer = new byte[stride * height];
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), buffer, y * stride, stride);
                }
                return buffer;
            }
            finally
            {
                frame.UnlockBits(data);
            }
        }

        private static void WriteFrameBytes(Bitmap frame, byte[] buffer, int stride)
        {
            int width = frame.Width;
            int height = frame.Height;
            Rectangle bounds = new Rectangle(0, 0, width, height);
            BitmapData data = frame.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(buffer, y * stride, IntPtr.Add(data.Scan0, y * data.Stride), stride);
                }
            }
            finally
            {
                frame.UnlockBits(data);
            }
        }

        private static void FindDominantBodyColor(
            byte[] buffer, int width, int height, int stride,
            out byte outR, out byte outG, out byte outB)
        {
            Dictionary<int, int> counts = new Dictionary<int, int>();
            int bestKey = (208 << 16) | (128 << 8) | 96;
            int bestCount = 0;
            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * stride;
                for (int x = 0; x < width; x++)
                {
                    int offset = rowOffset + x * 4;
                    byte b = buffer[offset];
                    byte g = buffer[offset + 1];
                    byte r = buffer[offset + 2];
                    byte a = buffer[offset + 3];
                    if (!IsBodyColor(r, g, b, a)) continue;
                    int key = (r << 16) | (g << 8) | b;
                    int count;
                    counts.TryGetValue(key, out count);
                    count++;
                    counts[key] = count;
                    if (count > bestCount)
                    {
                        bestCount = count;
                        bestKey = key;
                    }
                }
            }
            outR = (byte)((bestKey >> 16) & 255);
            outG = (byte)((bestKey >> 8) & 255);
            outB = (byte)(bestKey & 255);
        }

        private static List<BodyComponent> FindBodyComponents(
            byte[] buffer, int width, int height, int stride, int groundYLimit)
        {
            int total = width * height;
            bool[] mask = new bool[total];
            bool[] bodyMask = new bool[total];
            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * stride;
                for (int x = 0; x < width; x++)
                {
                    int offset = rowOffset + x * 4;
                    byte b = buffer[offset];
                    byte g = buffer[offset + 1];
                    byte r = buffer[offset + 2];
                    byte a = buffer[offset + 3];
                    if (a < 180) continue;
                    int index = y * width + x;
                    if (IsBodyOrShadeColor(r, g, b, a))
                    {
                        mask[index] = true;
                        if (IsBodyColor(r, g, b, a)) bodyMask[index] = true;
                    }
                    else if (y < groundYLimit && IsDarkFeatureColor(r, g, b, a))
                    {
                        mask[index] = true;
                    }
                }
            }

            bool[] visited = new bool[total];
            int[] queue = new int[total];
            List<BodyComponent> components = new List<BodyComponent>();
            int[] dx = { -1, 1, 0, 0 };
            int[] dy = { 0, 0, -1, 1 };

            for (int start = 0; start < total; start++)
            {
                if (!mask[start] || visited[start]) continue;
                BodyComponent component = new BodyComponent();
                component.Pixels = new List<int>();
                component.MinX = width;
                component.MaxX = -1;
                component.MinY = height;
                component.MaxY = -1;
                int head = 0;
                int tail = 0;
                queue[tail++] = start;
                visited[start] = true;
                while (head < tail)
                {
                    int current = queue[head++];
                    component.Pixels.Add(current);
                    if (bodyMask[current]) component.BodyPixels++;
                    int cx = current % width;
                    int cy = current / width;
                    if (cx < component.MinX) component.MinX = cx;
                    if (cx > component.MaxX) component.MaxX = cx;
                    if (cy < component.MinY) component.MinY = cy;
                    if (cy > component.MaxY) component.MaxY = cy;
                    for (int dir = 0; dir < 4; dir++)
                    {
                        int nx = cx + dx[dir];
                        int ny = cy + dy[dir];
                        if (nx < 0 || nx >= width || ny < 0 || ny >= height) continue;
                        int next = ny * width + nx;
                        if (mask[next] && !visited[next])
                        {
                            visited[next] = true;
                            queue[tail++] = next;
                        }
                    }
                }
                if (component.BodyPixels >= 8) components.Add(component);
            }
            return components;
        }

        private static void SetTransparentPixel(
            byte[] buffer, int width, int height, int stride,
            int x, int y, byte r, byte g, byte b)
        {
            if (x < 0 || x >= width || y < 0 || y >= height) return;
            int offset = y * stride + x * 4;
            if (buffer[offset + 3] >= 16) return;
            buffer[offset] = b;
            buffer[offset + 1] = g;
            buffer[offset + 2] = r;
            buffer[offset + 3] = 255;
        }

        private static void FillTransparentRect(
            byte[] buffer, int width, int height, int stride,
            int x0, int y0, int x1, int y1, byte r, byte g, byte b)
        {
            int minX = Math.Max(0, Math.Min(x0, x1));
            int maxX = Math.Min(width - 1, Math.Max(x0, x1));
            int minY = Math.Max(0, Math.Min(y0, y1));
            int maxY = Math.Min(height - 1, Math.Max(y0, y1));
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    SetTransparentPixel(buffer, width, height, stride, x, y, r, g, b);
                }
            }
        }

        private static void DrawTransparentBridge(
            byte[] buffer, int width, int height, int stride,
            int x0, int y0, int x1, int y1,
            int halfWidthX, int halfWidthY, byte r, byte g, byte b)
        {
            int steps = Math.Max(1, Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) * 2);
            for (int step = 0; step <= steps; step++)
            {
                int px = (int)Math.Round(x0 + (x1 - x0) * (step / (double)steps), MidpointRounding.AwayFromZero);
                int py = (int)Math.Round(y0 + (y1 - y0) * (step / (double)steps), MidpointRounding.AwayFromZero);
                FillTransparentRect(buffer, width, height, stride,
                    px - halfWidthX, py - halfWidthY, px + halfWidthX, py + halfWidthY, r, g, b);
            }
        }

        // Connect detached terracotta claws/arms and legs back to the main torso using
        // only transparent pixels and the frame's dominant body color, keeping props,
        // question marks, ground shadows, and inter-leg spacing untouched.
        private static bool ConnectDetachedLimbs(Bitmap frame, int groundYLimit)
        {
            int width = frame.Width;
            int height = frame.Height;
            if (width <= 0 || height <= 0) return false;

            int stride;
            byte[] buffer = CopyFrameBytes(frame, out stride);
            List<BodyComponent> components = FindBodyComponents(buffer, width, height, stride, groundYLimit);
            if (components.Count <= 1) return false;

            int mainIndex = 0;
            for (int index = 1; index < components.Count; index++)
            {
                if (components[index].BodyPixels > components[mainIndex].BodyPixels)
                {
                    mainIndex = index;
                }
            }
            BodyComponent main = components[mainIndex];
            if (main.BodyPixels < 300) return false;

            bool[] mainMask = new bool[width * height];
            int[] torsoRowMinX = new int[height];
            int[] torsoRowMaxX = new int[height];
            int[] torsoRowCount = new int[height];
            for (int y = 0; y < height; y++)
            {
                torsoRowMinX[y] = width;
                torsoRowMaxX[y] = -1;
            }
            for (int index = 0; index < main.Pixels.Count; index++)
            {
                int pixel = main.Pixels[index];
                mainMask[pixel] = true;
                int px = pixel % width;
                int py = pixel / width;
                if (px < torsoRowMinX[py]) torsoRowMinX[py] = px;
                if (px > torsoRowMaxX[py]) torsoRowMaxX[py] = px;
                torsoRowCount[py]++;
            }

            int maxTorsoCount = 0;
            for (int y = main.MinY; y <= main.MaxY; y++)
            {
                if (torsoRowCount[y] > maxTorsoCount) maxTorsoCount = torsoRowCount[y];
            }

            int torsoBodyBottomY = main.MaxY;
            for (int y = main.MaxY; y >= main.MinY; y--)
            {
                if (torsoRowCount[y] >= maxTorsoCount * 0.60d)
                {
                    torsoBodyBottomY = y;
                    break;
                }
            }

            byte bodyR, bodyG, bodyB;
            FindDominantBodyColor(buffer, width, height, stride, out bodyR, out bodyG, out bodyB);

            bool modified = false;
            for (int index = 0; index < components.Count; index++)
            {
                if (index == mainIndex) continue;
                BodyComponent limb = components[index];
                if (limb.BodyPixels < 15 || limb.BodyPixels > main.BodyPixels / 3) continue;

                bool isLeg = limb.MinY > torsoBodyBottomY - 1 &&
                    limb.MaxX >= main.MinX - 10 && limb.MinX <= main.MaxX + 10;

                if (isLeg)
                {
                    int legTopY = limb.MinY;
                    int topMinX = width;
                    int topMaxX = -1;
                    for (int k = 0; k < limb.Pixels.Count; k++)
                    {
                        int pixel = limb.Pixels[k];
                        int px = pixel % width;
                        int py = pixel / width;
                        if (py <= legTopY + 1)
                        {
                            if (px < topMinX) topMinX = px;
                            if (px > topMaxX) topMaxX = px;
                        }
                    }
                    int legWidth = topMaxX - topMinX + 1;

                    int directColumns = 0;
                    int targetTorsoY = -1;
                    for (int x = topMinX; x <= topMaxX; x++)
                    {
                        for (int y = legTopY - 1; y >= Math.Max(0, legTopY - 22); y--)
                        {
                            if (mainMask[y * width + x])
                            {
                                directColumns++;
                                if (y > targetTorsoY) targetTorsoY = y;
                                break;
                            }
                        }
                    }

                    if (directColumns >= Math.Max(2, legWidth / 2))
                    {
                        for (int x = topMinX; x <= topMaxX; x++)
                        {
                            int hitY = -1;
                            for (int y = legTopY - 1; y >= Math.Max(0, legTopY - 22); y--)
                            {
                                if (mainMask[y * width + x])
                                {
                                    hitY = y;
                                    break;
                                }
                            }
                            if (hitY < 0) hitY = targetTorsoY;
                            if (hitY >= 0)
                            {
                                FillTransparentRect(buffer, width, height, stride,
                                    x, hitY + 1, x, legTopY, bodyR, bodyG, bodyB);
                                modified = true;
                            }
                        }
                    }
                    else
                    {
                        int bestDistSq = int.MaxValue;
                        int bestMainX = 0;
                        int bestMainY = 0;
                        for (int k = 0; k < limb.Pixels.Count; k++)
                        {
                            int lp = limb.Pixels[k];
                            int lx = lp % width;
                            int ly = lp / width;
                            if (ly > legTopY + 2) continue;
                            for (int m = 0; m < main.Pixels.Count; m++)
                            {
                                int mp = main.Pixels[m];
                                int mx = mp % width;
                                int my = mp / width;
                                if (my < torsoBodyBottomY - 4 || my > torsoBodyBottomY) continue;
                                int dx = lx - mx;
                                int dy = ly - my;
                                int distSq = dx * dx + dy * dy;
                                if (distSq < bestDistSq)
                                {
                                    bestDistSq = distSq;
                                    bestMainX = mx;
                                    bestMainY = my;
                                }
                            }
                        }
                        if (bestDistSq <= 12 * 12)
                        {
                            bool onLeftOfTorso = topMaxX < bestMainX;
                            int horizShiftNeeded = onLeftOfTorso ? (bestMainX - topMaxX) : (bestMainX - topMinX);
                            int rowSpan = Math.Max(1, legTopY - bestMainY);
                            for (int y = legTopY - 1; y >= bestMainY; y--)
                            {
                                double progress = (legTopY - y) / (double)rowSpan;
                                int shift = (int)Math.Round(horizShiftNeeded * progress, MidpointRounding.AwayFromZero);
                                int rx0 = topMinX + shift;
                                int rx1 = topMaxX + shift;
                                if (onLeftOfTorso)
                                {
                                    rx1 = Math.Min(rx1, bestMainX);
                                    if (y == bestMainY) rx0 = Math.Max(topMinX, bestMainX - 3);
                                }
                                else
                                {
                                    rx0 = Math.Max(rx0, bestMainX);
                                    if (y == bestMainY) rx1 = Math.Min(topMaxX, bestMainX + 3);
                                }
                                FillTransparentRect(buffer, width, height, stride,
                                    rx0, y, rx1, y, bodyR, bodyG, bodyB);
                            }
                            modified = true;
                        }
                    }
                }
                else
                {
                    int bestDistSq = int.MaxValue;
                    int bestMainX = 0;
                    int bestMainY = 0;
                    int bestLimbX = 0;
                    int bestLimbY = 0;
                    for (int k = 0; k < limb.Pixels.Count; k++)
                    {
                        int lp = limb.Pixels[k];
                        int lx = lp % width;
                        int ly = lp / width;
                        for (int m = 0; m < main.Pixels.Count; m++)
                        {
                            int mp = main.Pixels[m];
                            int mx = mp % width;
                            int my = mp / width;
                            if (my > torsoBodyBottomY) continue;
                            int dx = lx - mx;
                            int dy = ly - my;
                            int distSq = dx * dx + dy * dy;
                            if (distSq < bestDistSq)
                            {
                                bestDistSq = distSq;
                                bestMainX = mx;
                                bestMainY = my;
                                bestLimbX = lx;
                                bestLimbY = ly;
                            }
                        }
                    }
                    if (bestDistSq <= 16 * 16)
                    {
                        bool onLeft = (limb.MinX + limb.MaxX) < (main.MinX + main.MaxX);
                        int limbHeight = limb.MaxY - limb.MinY + 1;
                        int horizRows = 0;
                        int hMinY = height;
                        int hMaxY = -1;
                        int rowLimitY = Math.Min(limb.MaxY, torsoBodyBottomY);
                        for (int y = limb.MinY; y <= rowLimitY; y++)
                        {
                            if (torsoRowMaxX[y] < torsoRowMinX[y]) continue;
                            int tx = onLeft ? torsoRowMinX[y] : torsoRowMaxX[y];
                            int lx = onLeft ? -1 : width;
                            for (int k = 0; k < limb.Pixels.Count; k++)
                            {
                                int pixel = limb.Pixels[k];
                                if (pixel / width != y) continue;
                                int px = pixel % width;
                                if (onLeft ? px > lx : px < lx) lx = px;
                            }
                            bool facesTorso = onLeft
                                ? (lx >= 0 && tx > lx && tx - lx <= 10)
                                : (lx < width && lx > tx && lx - tx <= 10);
                            if (facesTorso)
                            {
                                horizRows++;
                                if (y < hMinY) hMinY = y;
                                if (y > hMaxY) hMaxY = y;
                            }
                        }

                        if (horizRows >= 4)
                        {
                            int trim = limbHeight >= 10 && horizRows <= 12 ? 1 : 0;
                            int yStart = Math.Min(hMaxY, hMinY + trim);
                            int yEnd = Math.Max(yStart, hMaxY - trim);
                            for (int y = yStart; y <= yEnd; y++)
                            {
                                if (torsoRowMaxX[y] < torsoRowMinX[y]) continue;
                                int tx = onLeft ? torsoRowMinX[y] : torsoRowMaxX[y];
                                int lx = onLeft ? -1 : width;
                                for (int k = 0; k < limb.Pixels.Count; k++)
                                {
                                    int pixel = limb.Pixels[k];
                                    if (pixel / width != y) continue;
                                    int px = pixel % width;
                                    if (onLeft ? px > lx : px < lx) lx = px;
                                }
                                if (onLeft && lx >= 0 && tx > lx)
                                {
                                    FillTransparentRect(buffer, width, height, stride,
                                        lx + 1, y, tx - 1, y, bodyR, bodyG, bodyB);
                                    modified = true;
                                }
                                else if (!onLeft && lx < width && lx > tx)
                                {
                                    FillTransparentRect(buffer, width, height, stride,
                                        tx + 1, y, lx - 1, y, bodyR, bodyG, bodyB);
                                    modified = true;
                                }
                            }
                        }
                        else
                        {
                            int stemHalfY = Math.Max(2, Math.Min(4, limbHeight / 4));
                            int anchorY = Math.Max(main.MinY + stemHalfY,
                                Math.Min(torsoBodyBottomY - stemHalfY, bestMainY + 2));
                            int anchorX = torsoRowMaxX[anchorY] >= torsoRowMinX[anchorY]
                                ? (onLeft ? torsoRowMinX[anchorY] : torsoRowMaxX[anchorY])
                                : bestMainX;
                            if (torsoRowMaxX[anchorY] < torsoRowMinX[anchorY]) anchorY = bestMainY;
                            DrawTransparentBridge(buffer, width, height, stride,
                                bestLimbX, bestLimbY, anchorX, anchorY, 1, stemHalfY, bodyR, bodyG, bodyB);
                            modified = true;
                        }
                    }
                }
            }

            if (modified) WriteFrameBytes(frame, buffer, stride);
            return modified;
        }

        // Pre-cache a counter-flipped copy of any floating/emerging question mark inside
        // its own horizontal bounding box so flipping the full frame in RenderScene moves
        // the symbol to the opposite side while preserving an upright '?' silhouette.
        private static Bitmap CreateMirroredSymbolFrame(Bitmap source)
        {
            int width = source.Width;
            int height = source.Height;
            if (width <= 0 || height <= 0) return null;

            int stride;
            byte[] buffer = CopyFrameBytes(source, out stride);

            int minX = width;
            int maxX = -1;
            int minY = height;
            int maxY = -1;
            int blueCount = 0;
            int yellowCount = 0;
            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * stride;
                for (int x = 0; x < width; x++)
                {
                    int offset = rowOffset + x * 4;
                    byte b = buffer[offset];
                    byte g = buffer[offset + 1];
                    byte r = buffer[offset + 2];
                    byte a = buffer[offset + 3];
                    if (!IsQuestionMarkCorePixel(r, g, b, a)) continue;
                    if (b >= 150 && (b - r) >= 20) blueCount++;
                    else yellowCount++;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
            if (blueCount + yellowCount < 20 || maxX <= minX) return null;

            bool blueGlyph = blueCount >= yellowCount;
            int searchMinX = Math.Max(0, minX - 1);
            int searchMaxX = Math.Min(width - 1, maxX + 1);
            int searchMinY = Math.Max(0, minY - 1);
            int searchMaxY = Math.Min(height - 1, maxY + 1);

            bool[] qMask = new bool[width * height];
            for (int y = searchMinY; y <= searchMaxY; y++)
            {
                int rowOffset = y * stride;
                for (int x = searchMinX; x <= searchMaxX; x++)
                {
                    int offset = rowOffset + x * 4;
                    if (IsQuestionMarkCorePixel(buffer[offset + 2], buffer[offset + 1], buffer[offset], buffer[offset + 3]))
                    {
                        qMask[y * width + x] = true;
                    }
                }
            }

            bool[] fringeMask = new bool[width * height];
            for (int y = searchMinY; y <= searchMaxY; y++)
            {
                int rowOffset = y * stride;
                for (int x = searchMinX; x <= searchMaxX; x++)
                {
                    int index = y * width + x;
                    if (qMask[index]) continue;
                    int offset = rowOffset + x * 4;
                    if (!IsQuestionMarkFringePixel(blueGlyph,
                            buffer[offset + 2], buffer[offset + 1], buffer[offset], buffer[offset + 3]))
                    {
                        continue;
                    }
                    bool touchesCore =
                        (x > 0 && qMask[index - 1]) ||
                        (x + 1 < width && qMask[index + 1]) ||
                        (y > 0 && qMask[index - width]) ||
                        (y + 1 < height && qMask[index + width]);
                    if (touchesCore) fringeMask[index] = true;
                }
            }

            byte bodyR, bodyG, bodyB;
            FindDominantBodyColor(buffer, width, height, stride, out bodyR, out bodyG, out bodyB);

            byte[] destination = new byte[buffer.Length];
            Buffer.BlockCopy(buffer, 0, destination, 0, buffer.Length);

            for (int y = searchMinY; y <= searchMaxY; y++)
            {
                for (int x = searchMinX; x <= searchMaxX; x++)
                {
                    int index = y * width + x;
                    if (!qMask[index] && !fringeMask[index]) continue;

                    bool bodyLeft = false;
                    bool bodyRight = false;
                    bool bodyUp = false;
                    bool bodyDown = false;
                    for (int sx = x - 1; sx >= Math.Max(0, x - 10); sx--)
                    {
                        int probe = y * width + sx;
                        if (qMask[probe] || fringeMask[probe]) continue;
                        int o = y * stride + sx * 4;
                        if (IsBodyColor(buffer[o + 2], buffer[o + 1], buffer[o], buffer[o + 3])) bodyLeft = true;
                        break;
                    }
                    for (int sx = x + 1; sx <= Math.Min(width - 1, x + 10); sx++)
                    {
                        int probe = y * width + sx;
                        if (qMask[probe] || fringeMask[probe]) continue;
                        int o = y * stride + sx * 4;
                        if (IsBodyColor(buffer[o + 2], buffer[o + 1], buffer[o], buffer[o + 3])) bodyRight = true;
                        break;
                    }
                    for (int sy = y - 1; sy >= Math.Max(0, y - 10); sy--)
                    {
                        int probe = sy * width + x;
                        if (qMask[probe] || fringeMask[probe]) continue;
                        int o = sy * stride + x * 4;
                        if (IsBodyColor(buffer[o + 2], buffer[o + 1], buffer[o], buffer[o + 3])) bodyUp = true;
                        break;
                    }
                    for (int sy = y + 1; sy <= Math.Min(height - 1, y + 10); sy++)
                    {
                        int probe = sy * width + x;
                        if (qMask[probe] || fringeMask[probe]) continue;
                        int o = sy * stride + x * 4;
                        if (IsBodyColor(buffer[o + 2], buffer[o + 1], buffer[o], buffer[o + 3])) bodyDown = true;
                        break;
                    }

                    int dstOffset = y * stride + x * 4;
                    bool insideBody = (bodyLeft && bodyRight) || (bodyUp && bodyDown) ||
                        (fringeMask[index] && (bodyLeft || bodyRight || bodyUp || bodyDown));
                    if (insideBody)
                    {
                        destination[dstOffset] = bodyB;
                        destination[dstOffset + 1] = bodyG;
                        destination[dstOffset + 2] = bodyR;
                        destination[dstOffset + 3] = 255;
                    }
                    else
                    {
                        destination[dstOffset] = 0;
                        destination[dstOffset + 1] = 0;
                        destination[dstOffset + 2] = 0;
                        destination[dstOffset + 3] = 0;
                    }
                }
            }

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    if (!qMask[y * width + x]) continue;
                    int mirroredX = minX + maxX - x;
                    int srcOffset = y * stride + x * 4;
                    int dstOffset = y * stride + mirroredX * 4;
                    destination[dstOffset] = buffer[srcOffset];
                    destination[dstOffset + 1] = buffer[srcOffset + 1];
                    destination[dstOffset + 2] = buffer[srcOffset + 2];
                    destination[dstOffset + 3] = buffer[srcOffset + 3];
                }
            }

            Bitmap result = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            WriteFrameBytes(result, destination, stride);
            return result;
        }

        private static void MeasureFrameMetrics(
            Bitmap frame,
            float fallbackCenterX,
            float fallbackGroundY,
            ref int unionLeft,
            ref int unionTop,
            ref int unionRight,
            ref int unionBottom,
            out float bodyCenterX,
            out float headTopY,
            out float bodyBottomY)
        {
            int width = frame.Width;
            int height = frame.Height;
            int[] rowMin = new int[height];
            int[] rowMax = new int[height];
            int[] rowCount = new int[height];
            int maxRowCount = 0;
            int detectedBottom = -1;

            Rectangle bounds = new Rectangle(0, 0, width, height);
            BitmapData data = frame.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                byte[] row = new byte[Math.Abs(data.Stride)];
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                    int rMin = width;
                    int rMax = -1;
                    int rCount = 0;
                    for (int x = 0; x < width; x++)
                    {
                        int offset = x * 4;
                        byte alpha = row[offset + 3];
                        if (alpha < 16) continue;
                        if (x < unionLeft) unionLeft = x;
                        if (y < unionTop) unionTop = y;
                        if (x > unionRight) unionRight = x;
                        if (y > unionBottom) unionBottom = y;

                        if (alpha < 200) continue;
                        byte b = row[offset];
                        byte g = row[offset + 1];
                        byte r = row[offset + 2];
                        if (r >= 180 && r <= 235 && g >= 105 && g <= 155 &&
                            b >= 75 && b <= 125 && (r - g) >= 55)
                        {
                            if (x < rMin) rMin = x;
                            if (x > rMax) rMax = x;
                            rCount++;
                        }
                    }
                    rowMin[y] = rMin;
                    rowMax[y] = rMax;
                    rowCount[y] = rCount;
                    if (rCount > maxRowCount) maxRowCount = rCount;
                    if (rCount > 0) detectedBottom = y + 1;
                }
            }
            finally
            {
                frame.UnlockBits(data);
            }

            int torsoThreshold = Math.Max(20, (int)Math.Round(maxRowCount * 0.52d, MidpointRounding.AwayFromZero));
            int detectedHeadTop = -1;
            double centerSum = 0d;
            int centerRows = 0;
            for (int y = 0; y < height; y++)
            {
                if (rowCount[y] < torsoThreshold) continue;
                if (detectedHeadTop < 0) detectedHeadTop = y;
                centerSum += (rowMin[y] + rowMax[y] + 1) * 0.5d;
                centerRows++;
            }

            bodyCenterX = centerRows > 0 ? (float)(centerSum / centerRows) : fallbackCenterX;
            headTopY = detectedHeadTop >= 0 ? (float)detectedHeadTop : Math.Max(0f, fallbackGroundY - 64f);
            bodyBottomY = detectedBottom > 0 ? (float)detectedBottom : fallbackGroundY;
        }

        internal int FrameIndexAt(double seconds)
        {
            int milliseconds = (int)(Math.Max(0d, seconds) * 1000d % frameEnds[frameEnds.Length - 1]);
            int index = Array.BinarySearch(frameEnds, milliseconds + 1);
            return index >= 0 ? index : ~index;
        }

        // The returned frame remains owned by this animation.
        internal Bitmap FrameAtIndex(int index, bool mirrored)
        {
            int clamped = Math.Max(0, Math.Min(frames.Length - 1, index));
            if (mirrored && mirroredFrames != null && mirroredFrames[clamped] != null)
            {
                return mirroredFrames[clamped];
            }
            return frames[clamped];
        }

#if USAGEPEEK_QA
        internal int ConnectedLimbFrameCountForTesting
        {
            get { return connectedLimbFrameCount; }
        }

        internal int MirroredSymbolFrameCountForTesting
        {
            get { return mirroredSymbolFrameCount; }
        }

        internal bool HasMirroredSymbolFrameForTesting(int index)
        {
            int clamped = Math.Max(0, Math.Min(frames.Length - 1, index));
            return mirroredFrames != null && mirroredFrames[clamped] != null &&
                !ReferenceEquals(mirroredFrames[clamped], frames[clamped]);
        }
#endif

        // The returned frame remains owned by this animation.
        internal Bitmap FrameAt(double seconds)
        {
            return frames[FrameIndexAt(seconds)];
        }

        internal float BodyCenterXAtFrame(int index)
        {
            int clamped = Math.Max(0, Math.Min(frameBodyCenterX.Length - 1, index));
            return frameBodyCenterX[clamped];
        }

        internal float BodyBottomYAtFrame(int index)
        {
            int clamped = Math.Max(0, Math.Min(frameBodyBottomY.Length - 1, index));
            return frameBodyBottomY[clamped];
        }

        internal PointF HeadAnchorAtFrame(int index)
        {
            int clamped = Math.Max(0, Math.Min(frameHeadTopY.Length - 1, index));
            return new PointF(frameBodyCenterX[clamped], frameHeadTopY[clamped]);
        }

        internal float ResolveDesignScale(
            float canvasWidth,
            float groundDesignY,
            float topSafeY,
            float bottomSafeY,
            float horizontalMargin)
        {
            float scale = DesignScale;
            float maxHalfReachX = Math.Max(
                Math.Max(0f, CenterX - ContentUnionBounds.Left),
                Math.Max(0f, ContentUnionBounds.Right - CenterX));
            float availableHalfX = Math.Max(1f, canvasWidth * 0.5f - horizontalMargin);
            if (maxHalfReachX > 0.001f)
            {
                scale = Math.Min(scale, availableHalfX / maxHalfReachX);
            }

            float upReachY = Math.Max(0f, GroundY - ContentUnionBounds.Top);
            float availableUpY = Math.Max(1f, groundDesignY - topSafeY);
            if (upReachY > 0.001f)
            {
                scale = Math.Min(scale, availableUpY / upReachY);
            }

            float downReachY = Math.Max(0f, ContentUnionBounds.Bottom - GroundY);
            float availableDownY = Math.Max(1f, bottomSafeY - groundDesignY);
            if (downReachY > 0.001f)
            {
                scale = Math.Min(scale, availableDownY / downReachY);
            }

            return Math.Max(0.25f, scale);
        }

        internal void GetSafeDesignShiftRange(
            float effectiveDesignScale,
            bool mirrored,
            float canvasWidth,
            float groundDesignY,
            float topSafeY,
            float bottomSafeY,
            float horizontalMargin,
            out float minShiftX,
            out float maxShiftX,
            out float minShiftY,
            out float maxShiftY)
        {
            float leftReach = mirrored
                ? ContentUnionBounds.Right - CenterX
                : CenterX - ContentUnionBounds.Left;
            float rightReach = mirrored
                ? CenterX - ContentUnionBounds.Left
                : ContentUnionBounds.Right - CenterX;
            float leftmost = canvasWidth * 0.5f - leftReach * effectiveDesignScale;
            float rightmost = canvasWidth * 0.5f + rightReach * effectiveDesignScale;
            minShiftX = horizontalMargin - leftmost;
            maxShiftX = (canvasWidth - horizontalMargin) - rightmost;
            if (minShiftX > maxShiftX)
            {
                minShiftX = 0f;
                maxShiftX = 0f;
            }
            else
            {
                minShiftX = Math.Min(0f, minShiftX);
                maxShiftX = Math.Max(0f, maxShiftX);
            }

            float topmost = groundDesignY - (GroundY - ContentUnionBounds.Top) * effectiveDesignScale;
            float bottommost = groundDesignY + (ContentUnionBounds.Bottom - GroundY) * effectiveDesignScale;
            minShiftY = topSafeY - topmost;
            maxShiftY = bottomSafeY - bottommost;
            if (minShiftY > maxShiftY)
            {
                minShiftY = 0f;
                maxShiftY = 0f;
            }
            else
            {
                minShiftY = Math.Min(0f, minShiftY);
                maxShiftY = Math.Max(0f, maxShiftY);
            }
        }

        public void Dispose()
        {
            if (mirroredFrames != null)
            {
                for (int index = 0; index < mirroredFrames.Length; index++)
                {
                    Bitmap mirrored = mirroredFrames[index];
                    if (mirrored != null && (index >= frames.Length || !ReferenceEquals(mirrored, frames[index])))
                    {
                        mirrored.Dispose();
                    }
                }
            }
            if (frames != null)
            {
                foreach (Bitmap frame in frames)
                    if (frame != null) frame.Dispose();
            }
        }
    }
}
