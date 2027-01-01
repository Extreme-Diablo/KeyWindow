using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace KeyWindow
{
    internal enum HudReading { NoHud, Mounted, BarMissing, Empty, Town, Uncertain, Field, Death, Inventory, Menu }

    // One detector per capture worker. Scratch space contains only the sampled regions.
    internal sealed class HudDetector
    {
        sealed class Template
        {
            internal readonly int Width, Height;
            readonly double[] weights;

            internal Template(BinaryReader reader, int width, int height)
            {
                Width = width;
                Height = height;
                weights = new double[width * height];
                for (int i = 0; i < weights.Length; i++) weights[i] = reader.ReadInt16();
                Normalize();
            }

            internal Template(Template source, int x, int y, int width, int height)
            {
                Width = width;
                Height = height;
                weights = new double[width * height];
                for (int row = 0; row < height; row++)
                    Array.Copy(source.weights, (y + row) * source.Width + x, weights, row * width, width);
                Normalize();
            }

            void Normalize()
            {
                double mean = 0, variance = 0;
                for (int i = 0; i < weights.Length; i++) mean += weights[i];
                mean /= weights.Length;
                for (int i = 0; i < weights.Length; i++)
                {
                    weights[i] -= mean;
                    variance += weights[i] * weights[i];
                }
                if (variance == 0) throw new InvalidDataException();
                double scale = 1 / Math.Sqrt(variance);
                for (int i = 0; i < weights.Length; i++) weights[i] *= scale;
            }

            // Normalized cross-correlation. Template weights already sum to zero.
            internal double Score(double[] samples, int pitch, int offset = 0, int step = 1)
            {
                double sum = 0, squares = 0, dot = 0;
                int k = 0;
                for (int y = 0; y < Height; y++, offset += step * pitch)
                {
                    int p = offset;
                    for (int x = 0; x < Width; x++, p += step)
                    {
                        double a = samples[p];
                        sum += a;
                        squares += a * a;
                        dot += weights[k++] * a;
                    }
                }
                double variance = squares - sum * sum / weights.Length;
                return variance > 1e-9 ? dot / Math.Sqrt(variance) : 0;
            }

            internal bool Match(double[] samples, int pitch, int x, int y, int radius, double minimum)
            {
                for (int j = y - radius; j <= y + radius; j++)
                    for (int i = x - radius; i <= x + radius; i++)
                        if (Score(samples, pitch, j * pitch + i) >= minimum) return true;
                return false;
            }
        }

        sealed class Layout
        {
            internal readonly bool Center;
            internal readonly int SlotX, SlotY;
            internal readonly Template Potion, Ornament, Bar, BarLeft, BarRight, InnerLeft, InnerRight;

            internal Layout(BinaryReader reader, bool center)
            {
                Center = center;
                SlotX = center ? 535 : 254;
                SlotY = center ? 669 : 670;
                Potion = new Template(reader, 22, 22);
                Ornament = new Template(reader, center ? 42 : 50, center ? 26 : 28);
                Bar = new Template(reader, 239, 10);
                // Effect messages cover the middle, cooldown colors the lower rows.
                int right = Bar.Width - BarEndWidth;
                BarLeft = new Template(Bar, 0, 0, BarEndWidth, BarEndHeight);
                BarRight = new Template(Bar, right, 0, BarEndWidth, BarEndHeight);
                // The top row can contain the partially filled gauge above the slots.
                InnerLeft = new Template(Bar, 0, InnerBarRow, BarEndWidth, BarEndHeight);
                InnerRight = new Template(Bar, right, InnerBarRow, BarEndWidth, BarEndHeight);
            }
        }

        readonly Layout left, middle;
        readonly Template clock, horse, empty, mountFifth, mountSixth;
        readonly Template[] cooldown = new Template[12];
        internal const int BarEndWidth = 48, BarEndHeight = 5, InnerBarRow = 1;
        internal double BarOffsetY { get; private set; }
        internal bool UsedBarEnds { get; private set; }
        internal bool UsedInnerBarEnds { get; private set; }
        internal bool RecoveredBar { get { return BarOffsetY != 0 || UsedBarEnds; } }

        internal HudDetector()
        {
            using (var reader = new BinaryReader(typeof(HudDetector).Assembly.GetManifestResourceStream("HudTemplates.bin")))
            {
                if (reader.ReadUInt32() != 0x3248574b) throw new InvalidDataException();
                clock = new Template(reader, 7, 8);
                left = new Layout(reader, false);
                middle = new Layout(reader, true);
                horse = new Template(reader, 20 * 3, 20);
                empty = new Template(reader, 28, 28);
                for (int i = 0; i < cooldown.Length; i++) cooldown[i] = new Template(reader, 16, 14);
                mountFifth = new Template(reader, 20, 20);
                mountSixth = new Template(reader, 20, 20);
                if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException();
            }
        }

        // Width and height describe mapped BGRA pixels. The archived strips are
        // bottom-aligned, horizontally centered crops of a larger client.
        struct Frame
        {
            internal readonly IntPtr Pixels;
            internal readonly int Stride, Width, Height;
            internal readonly double Scale, Left, Center, Right, Top;

            internal Frame(IntPtr pixels, int stride, int width, int height, int clientWidth, int clientHeight)
            {
                Pixels = pixels;
                Stride = stride;
                Width = width;
                Height = height;
                double active = Math.Min(clientHeight, clientWidth / 1.6);
                Scale = active / 720;
                double inset = Math.Max(0, (clientWidth - 3 * active) / 2);
                int cropX = (clientWidth - width) / 2;
                Left = inset - cropX;
                Center = clientWidth * .5 - cropX - 640 * Scale;
                Right = clientWidth - inset - cropX;
                Top = (clientHeight - active) / 2 - (clientHeight - height);
            }
        }

        internal HudReading Read(IntPtr pixels, int stride, int width, int height)
        {
            bool center;
            return Read(pixels, stride, width, height, out center);
        }

        internal HudReading Read(IntPtr pixels, int stride, int width, int height, out bool center)
        {
            return Classify(new Frame(pixels, stride, width, height, width, height), false, null, out center);
        }

        // Fixed layout and strip entry points are for offline comparisons only.
        internal HudReading Read(IntPtr pixels, int stride, int width, int height, bool center)
        {
            return Classify(new Frame(pixels, stride, width, height, width, height), false, center, out center);
        }

        internal HudReading ReadStrip(IntPtr pixels, int stride, int width, int height, bool center,
            int clientWidth = 1280, int clientHeight = 720)
        {
            return Classify(new Frame(pixels, stride, width, height, clientWidth, clientHeight), true, center, out center);
        }

        internal HudReading ReadStrip(IntPtr pixels, int stride, int width, int height, out bool center,
            int clientWidth = 1280, int clientHeight = 720)
        {
            return Classify(new Frame(pixels, stride, width, height, clientWidth, clientHeight), true, null, out center);
        }

        static bool Valid(Frame f)
        {
            return f.Pixels != IntPtr.Zero && f.Width > 0 && f.Height > 0 &&
                Math.Abs((long)f.Stride) >= 4L * f.Width && Math.Abs((long)f.Stride) * f.Height <= int.MaxValue &&
                f.Scale > 0;
        }

        HudReading Classify(Frame f, bool strip, bool? fixedLayout, out bool center)
        {
            BarOffsetY = 0;
            UsedBarEnds = false;
            UsedInnerBarEnds = false;
            center = fixedLayout ?? true;
            if (!Valid(f)) return HudReading.NoHud;
            if (!strip && !ClockVisible(f)) return HudReading.NoHud;

            double leftBar = fixedLayout == true ? -2 : BarScore(f, left);
            double middleBar = fixedLayout == false ? -2 : BarScore(f, middle);
            center = fixedLayout ?? (middleBar >= leftBar);
            Layout layout = center ? middle : left;
            bool bar = (center ? middleBar : leftBar) >= .60;
            if (!strip && !LowerVisible(f, layout, bar))
            {
                // If neither bar is visible the potion can still identify a mount.
                if (fixedLayout.HasValue || bar) return HudReading.NoHud;
                layout = center ? left : middle;
                if (!LowerVisible(f, layout, false)) return HudReading.NoHud;
                center = layout.Center;
            }
            if (Mounted(f, layout)) return HudReading.Mounted;
            if (!bar)
            {
                if (strip && !fixedLayout.HasValue && Mounted(f, center ? left : middle))
                {
                    center = !center;
                    return HudReading.Mounted;
                }
                // At fractional UI scales the narrow stripe can move relative to
                // the slots. Only retry the selected HUD after the mount checks.
                var match = SearchBar(f, layout);
                if (match.FullPassed) BarOffsetY = match.FullY;
                else
                {
                    if (!match.Ends.Passed && !match.Inner.Passed) return HudReading.BarMissing;
                    UsedBarEnds = true;
                    UsedInnerBarEnds = !match.Ends.Passed;
                    BarOffsetY = UsedInnerBarEnds ? match.Inner.Y : match.Ends.Y;
                }
            }
            return Skills(f, layout);
        }

        double BarScore(Frame f, Layout layout, double dy = 0)
        {
            if (!Sample(f, layout, layout.SlotX - 13, layout.SlotY - 30 + dy, 239, 10)) return -2;
            return layout.Bar.Score(gray, 239);
        }

        struct EndMatch
        {
            internal double Left, Right, Y;
            internal bool Passed { get { return Left >= .85 && Right >= .85; } }

            internal void Add(double left, double right, double dy)
            {
                // Never combine independent peaks from different heights.
                if (Math.Min(left, right) <= Math.Min(Left, Right)) return;
                Left = left;
                Right = right;
                Y = dy;
            }

            internal double[] Values()
            {
                return Left == -2 ? null : new[] { Math.Round(Left, 6), Math.Round(Right, 6), Y };
            }
        }

        struct BarMatch
        {
            internal double Full, FullY;
            internal EndMatch Ends, Inner;
            internal bool FullPassed { get { return Full >= .80; } }
        }

        BarMatch SearchBar(Frame f, Layout layout)
        {
            var none = new EndMatch { Left = -2, Right = -2 };
            var match = new BarMatch { Full = -2, Ends = none, Inner = none };
            ScanBar(f, layout, -2, ref match);
            // At larger scales adjacent reference rows can straddle the
            // rendered stripe. Only retry the midpoints after both checks fail.
            if (f.Scale > 1 && !match.FullPassed && !match.Ends.Passed)
                ScanBar(f, layout, -1.5, ref match);
            return match;
        }

        void ScanBar(Frame f, Layout layout, double first, ref BarMatch match)
        {
            for (double dy = first; dy <= 2; dy++)
            {
                double score = BarScore(f, layout, dy);
                if (score == -2) continue;
                if (score > match.Full || (dy == 0 && score == match.Full))
                {
                    match.Full = score;
                    match.FullY = dy;
                }
                int pitch = layout.Bar.Width, right = pitch - BarEndWidth;
                match.Ends.Add(layout.BarLeft.Score(gray, pitch), layout.BarRight.Score(gray, pitch, right), dy);
                // Reuse the same samples. Only try the inner strip at the nominal
                // height and its immediate half steps, after checking both layouts.
                if (Math.Abs(dy) <= .5)
                {
                    int offset = pitch * InnerBarRow;
                    match.Inner.Add(layout.InnerLeft.Score(gray, pitch, offset),
                        layout.InnerRight.Score(gray, pitch, offset + right), dy);
                }
            }
        }

        bool LowerVisible(Frame f, Layout layout, bool bar)
        {
            if (SamplePotion(f, layout) && layout.Potion.Match(mean, 34, 6, 6, 2, .90)) return true;
            return bar && SampleOrnament(f, layout) && layout.Ornament.Match(gray, layout.Ornament.Width + 4, 2, 2, 2, .90);
        }

        bool SamplePotion(Frame f, Layout layout)
        {
            // Six pixels leave two for the search and four for the blur kernel.
            bool c = layout.Center;
            if (!Sample(f, layout, (c ? 436 : 88) - 6, (c ? 597 : 496) - 6, 34, 34)) return false;
            Blur(gray, mean, 34, 34, 1);
            return true;
        }

        bool SampleOrnament(Frame f, Layout layout)
        {
            bool c = layout.Center;
            return Sample(f, layout, (c ? 415 : 68) - 2, (c ? 647 : 652) - 2,
                layout.Ornament.Width + 4, layout.Ornament.Height + 4);
        }

        // The left and center mount badges sit at different heights relative to
        // their bars. These are 720-unit coordinates, scaled by Sample and the preview.
        internal static int MountTop(bool center) { return center ? 637 : 639; }

        // A mounted bar can still have both a stripe and colored skills. Match
        // the badge first. The left layout also uses the row above its anchor.
        internal static int MountRadius(double scale) { return scale > 1 ? 2 : 0; }

        bool Mounted(Frame f, Layout layout, Peak detail = null)
        {
            int x = layout.SlotX - 15, y = MountTop(layout.Center);
            int below = MountRadius(f.Scale), above = below + (layout.Center ? 0 : 1);
            int half = below == 0 ? 0 : 1;
            // Reuse each sampled block for all integer row shifts. At larger
            // scales a second grid covers the half-row positions in between.
            for (int phase = 0; phase <= half; phase++)
                for (int i = -half; i <= half; i++)
                {
                    double dx = i * .5, dy = phase * .5 - above;
                    int rows = above + below - phase;
                    if (!SampleMount(f, layout, x + dx, y + dy, 20 + rows)) continue;
                    for (int j = 0; j <= rows; j++)
                    {
                        double score = horse.Score(gray, 60, j * 60);
                        if (detail != null) detail.Add(score, dx, dy + j);
                        else if (score >= .80) return true;
                    }
                }
            return false;
        }

        bool SampleMount(Frame f, Layout layout, double x, double y, int height)
        {
            if (!Sample(f, layout, x, y, 20, height)) return false;
            for (int i = 0; i < 20 * height; i++)
            {
                gray[3 * i] = packed[i] & 255;
                gray[3 * i + 1] = (packed[i] >> 8) & 255;
                gray[3 * i + 2] = (packed[i] >> 16) & 255;
            }
            return true;
        }

        bool SampleSlot(Frame f, Layout layout, int slot)
        {
            return Sample(f, layout, layout.SlotX + 42 * slot - 14, layout.SlotY - 14, 28, 28);
        }

        double MountControl(Frame f, Layout layout, int slot, Template icon)
        {
            if (!SampleSlot(f, layout, slot)) return -2;
            Blur(gray, mean, 28, 28, 1);
            return icon.Score(mean, 28, 4 * 28 + 4);
        }

        int SlotColors()
        {
            int colored = 0;
            for (int i = 0; i < 28 * 28; i++)
            {
                int b = packed[i] & 255, g = (packed[i] >> 8) & 255, r = (packed[i] >> 16) & 255;
                if (Math.Max(b, Math.Max(g, r)) - Math.Min(b, Math.Min(g, r)) >= 35) colored++;
                gray[i] = .114 * b + .587 * g + .299 * r;
            }
            return colored;
        }

        HudReading Skills(Frame f, Layout layout)
        {
            const int area = 28 * 28;
            int equipped = 0, totalColor = 0;
            bool cooling = false;
            for (int slot = 0; slot < 6; slot++)
            {
                if (!SampleSlot(f, layout, slot)) return HudReading.NoHud;
                if (empty.Score(gray, 28) >= .90) continue;
                equipped++;
                int colored = SlotColors();
                if (colored * 5 >= area)
                {
                    // During mounting the badge may lag the bar. Only override color
                    // for three empty slots, a colored fourth and both mount controls.
                    if (slot == 3 && equipped == 1 && MountControl(f, layout, 4, mountFifth) >= .90 &&
                        MountControl(f, layout, 5, mountSixth) >= .90)
                        return HudReading.Mounted;
                    return HudReading.Field;
                }
                totalColor += colored;
                for (int i = 0; !cooling && i < cooldown.Length; i++)
                    cooling = cooldown[i].Match(gray, 28, 6, 9, 1, .50);
            }
            if (equipped == 0) return HudReading.Empty;
            if (!cooling && totalColor * 20 < equipped * area) return HudReading.Town;
            return HudReading.Uncertain;
        }

        int[] native = new int[4096];
        readonly int[] packed = new int[2390];
        readonly int[] xs = new int[239];
        double[] gray = new double[4096], mean = new double[4096], second = new double[4096];
        double[] temp = new double[4096], kernel = new double[9];
        readonly double[] grid = new double[121 * 45];

        bool Copy(Frame f, int x, int y, int width, int height)
        {
            if (x < 0 || y < 0 || width <= 0 || height <= 0 ||
                x > f.Width - width || y > f.Height - height) return false;
            if (native.Length < width * height) native = new int[width * height];
            int offset = f.Stride * y + 4 * x;
            for (int j = 0; j < height; j++, offset += f.Stride)
                Marshal.Copy(IntPtr.Add(f.Pixels, offset), native, j * width, width);
            return true;
        }

        static int Gray(int pixel)
        {
            return (3735 * (pixel & 255) + 19235 * ((pixel >> 8) & 255) +
                9798 * ((pixel >> 16) & 255) + 16384) >> 15;
        }

        // OpenCV linear remapping uses 32 fractional steps per native pixel.
        static int Fixed(double position) { return (int)Math.Round((float)position * 32); }

        bool Sample(Frame f, Layout layout, double x, double y, int width, int height)
        {
            double u = (layout.Center ? f.Center : f.Left) + (x + .5) * f.Scale - .5;
            double v = f.Top + (y + .5) * f.Scale - .5;
            int x0 = Fixed(u) >> 5, y0 = Fixed(v) >> 5;
            if (f.Scale == 1 && u == x0 && v == y0)
            {
                if (!Copy(f, x0, y0, width, height)) return false;
                Array.Copy(native, packed, width * height);
            }
            else
            {
                int pitch = (Fixed(u + (width - 1) * f.Scale) >> 5) + 2 - x0;
                int rows = (Fixed(v + (height - 1) * f.Scale) >> 5) + 2 - y0;
                if (!Copy(f, x0, y0, pitch, rows)) return false;
                for (int i = 0; i < width; i++) xs[i] = Fixed(u + i * f.Scale) - x0 * 32;
                for (int j = 0; j < height; j++)
                {
                    int sy = Fixed(v + j * f.Scale) - y0 * 32, fy = sy & 31;
                    for (int i = 0; i < width; i++)
                    {
                        int p = (sy >> 5) * pitch + (xs[i] >> 5), fx = xs[i] & 31;
                        int pixel = 0;
                        for (int k = 0; k < 24; k += 8)
                        {
                            int a = ((native[p] >> k) & 255) * (32 - fx) + ((native[p + 1] >> k) & 255) * fx;
                            int b = ((native[p + pitch] >> k) & 255) * (32 - fx) + ((native[p + pitch + 1] >> k) & 255) * fx;
                            pixel |= ((a * (32 - fy) + b * fy + 512) >> 10) << k;
                        }
                        packed[j * width + i] = pixel;
                    }
                }
            }
            for (int i = 0; i < width * height; i++) gray[i] = Gray(packed[i]);
            return true;
        }

        void Blur(double[] input, double[] output, int width, int height, double sigma)
        {
            int radius = (int)Math.Round(8 * sigma + 1) / 2;
            if (kernel.Length < radius + 1) kernel = new double[radius + 1];
            double sum = 0;
            for (int i = 0; i <= radius; i++)
            {
                kernel[i] = Math.Exp(-.5 * i * i / (sigma * sigma));
                sum += (i == 0 ? 1 : 2) * kernel[i];
            }
            for (int i = 0; i <= radius; i++) kernel[i] /= sum;
            // Only the interior, with a full kernel on both axes, is sampled.
            for (int y = 0; y < height; y++)
                for (int x = radius; x < width - radius; x++)
                {
                    int p = y * width + x;
                    double v = input[p] * kernel[0];
                    for (int k = 1; k <= radius; k++) v += (input[p - k] + input[p + k]) * kernel[k];
                    temp[p] = v;
                }
            for (int y = radius; y < height - radius; y++)
                for (int x = radius; x < width - radius; x++)
                {
                    int p = y * width + x;
                    double v = temp[p] * kernel[0];
                    for (int k = 1; k <= radius; k++) v += (temp[p - k * width] + temp[p + k * width]) * kernel[k];
                    output[p] = v;
                }
        }

        bool ClockVisible(Frame f)
        {
            if (!SampleClock(f)) return false;
            for (int j = 0; j <= 16; j++)
                for (int i = 0; i <= 96; i++)
                    if (clock.Score(grid, 121, j * 121 + i, 4) >= .80) return true;
            return false;
        }

        bool SampleClock(Frame f)
        {
            // Normalize contrast in native pixels before resampling the Korean clock.
            double sigma = .75 * f.Scale;
            int radius = (int)Math.Round(8 * sigma + 1) / 2;
            int x0 = (int)Math.Round(f.Right - 80 * f.Scale), y0 = (int)Math.Round(f.Top);
            int width = (int)Math.Round(f.Right - 24 * f.Scale) - x0;
            int height = (int)Math.Round(f.Top + 32 * f.Scale) - y0;
            if (!Copy(f, x0, y0, width, height)) return false;
            int count = width * height;
            if (gray.Length < count)
            {
                gray = new double[count];
                mean = new double[count];
                second = new double[count];
                temp = new double[count];
            }
            for (int i = 0; i < count; i++)
            {
                gray[i] = Gray(native[i]);
                second[i] = gray[i] * gray[i];
            }
            Blur(gray, mean, width, height, sigma);
            Blur(second, second, width, height, sigma);
            for (int i = 0; i < count; i++)
                gray[i] = (gray[i] - mean[i]) / Math.Sqrt(Math.Max(0, second[i] - mean[i] * mean[i]) + 25);

            // The 7 by 8 template starts at (1225,9) on the 720-unit reference.
            // Search +/-12 horizontally and +/-2 vertically in quarter-unit steps.
            for (int i = 0; i < 121; i++)
            {
                xs[i] = Fixed(f.Right + (1213.5 + .25 * i - 1280) * f.Scale - .5 - x0);
                if ((xs[i] >> 5) < radius || (xs[i] >> 5) + 1 >= width - radius) return false;
            }
            for (int j = 0; j < 45; j++)
            {
                int sy = Fixed(f.Top + (7.5 + .25 * j) * f.Scale - .5 - y0), fy = sy & 31;
                if ((sy >> 5) < radius || (sy >> 5) + 1 >= height - radius) return false;
                for (int i = 0; i < 121; i++)
                {
                    int p = (sy >> 5) * width + (xs[i] >> 5), fx = xs[i] & 31;
                    double a = gray[p] * (32 - fx) + gray[p + 1] * fx;
                    double b = gray[p + width] * (32 - fx) + gray[p + width + 1] * fx;
                    grid[j * 121 + i] = (a * (32 - fy) + b * fy) / 1024;
                }
            }
            return true;
        }

        // Report only. Keep the live detector's first-hit searches short. On a saved
        // frame we can also measure rejected layouts and slots after the first hit.
        sealed class Peak
        {
            internal double Score = -2;
            double dx, dy;
            int pattern;

            internal void Add(double score, double x, double y, int index = 0)
            {
                if (score <= Score) return;
                Score = score;
                dx = x;
                dy = y;
                pattern = index;
            }

            internal void Search(Template template, double[] samples, int pitch, int x, int y,
                int rx, int ry, int step = 1, int index = 0)
            {
                for (int j = -ry; j <= ry; j++)
                    for (int i = -rx; i <= rx; i++)
                        Add(template.Score(samples, pitch, (y + j) * pitch + x + i, step),
                            (double)i / step, (double)j / step, index);
            }

            internal double[] Values()
            {
                if (Score == -2) return null;
                return pattern == 0 ? new[] { Math.Round(Score, 6), dx, dy } :
                    new[] { Math.Round(Score, 6), dx, dy, pattern };
            }
        }

        static double? ScoreValue(double score)
        {
            return score == -2 ? (double?)null : Math.Round(score, 6);
        }

        // Saved-frame diagnostics only. Keep the actual decision from the
        // preview, and separately measure all candidates for comparison.
        internal void MeasureFrame(IntPtr pixels, int stride, int width, int height, Dictionary<string, object> fields)
        {
            Frame f = new Frame(pixels, stride, width, height, width, height);
            if (!Valid(f)) throw new InvalidDataException("게임 화면 크기를 확인하세요.");
            var clockPeak = new Peak();
            if (SampleClock(f)) clockPeak.Search(clock, grid, 121, 48, 8, 48, 8, 4);
            fields["scale"] = Math.Round(f.Scale, 6);
            fields["clock"] = clockPeak.Values();
            fields["left"] = MeasureLayout(f, left);
            fields["center"] = MeasureLayout(f, middle);
        }

        object MeasureLayout(Frame f, Layout layout)
        {
            double bar = BarScore(f, layout);
            var stripe = SearchBar(f, layout);
            var potion = new Peak();
            var ornament = new Peak();
            var badge = new Peak();
            if (SamplePotion(f, layout)) potion.Search(layout.Potion, mean, 34, 6, 6, 2, 2);
            if (SampleOrnament(f, layout)) ornament.Search(layout.Ornament, gray, layout.Ornament.Width + 4, 2, 2, 2, 2);
            Mounted(f, layout, badge);
            // All arrays retain slot order, including nulls for unavailable samples.
            var emptyScores = new double?[6];
            var colorPixels = new int?[6];
            var timers = new double[6][];
            bool transition = true;
            for (int slot = 0; slot < 6; slot++)
            {
                if (!SampleSlot(f, layout, slot))
                {
                    transition = false;
                    continue;
                }
                double vacant = empty.Score(gray, 28);
                int colors = SlotColors();
                var timer = new Peak();
                for (int k = 0; k < cooldown.Length; k++)
                    timer.Search(cooldown[k], gray, 28, 6, 9, 1, 1, 1, k + 1);
                emptyScores[slot] = ScoreValue(vacant);
                colorPixels[slot] = colors;
                timers[slot] = timer.Values();
                if (slot < 3) transition &= vacant >= .90;
                if (slot == 3) transition &= vacant < .90 && colors * 5 >= 784;
            }
            double fifth = MountControl(f, layout, 4, mountFifth);
            double sixth = MountControl(f, layout, 5, mountSixth);
            return new {
                bar = ScoreValue(bar),
                barPeak = stripe.Full == -2 ? null : new[] { Math.Round(stripe.Full, 6), 0, stripe.FullY },
                barEnds = stripe.Ends.Values(), barInnerEnds = stripe.Inner.Values(),
                potion = potion.Values(), ornament = ornament.Values(),
                lower = potion.Score >= .90 || (bar >= .60 && ornament.Score >= .90),
                mount = badge.Values(), mountIcons = new[] { ScoreValue(fifth), ScoreValue(sixth) },
                transition = transition && fifth >= .90 && sixth >= .90,
                empty = emptyScores, colorPixels, cooldown = timers
            };
        }
    }
}
