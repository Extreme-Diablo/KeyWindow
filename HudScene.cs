using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;

namespace KeyWindow
{
    // Inventory panels can coexist with the clock and skill bar. Every scene
    // needs two distinct UI elements, even when the underlying HUD is visible.
    // One instance belongs to a single capture worker, like HudDetector.
    internal sealed class HudScene
    {
        // Only the explicit save command requests an exhaustive search.
        sealed class Measurement
        {
            internal bool Sampled, Passed;
            internal double Best = -2;
        }

        sealed class Feature
        {
            internal readonly int X, Y, Width, Height;
            readonly double[] weights;
            readonly double threshold = .80;

            internal Feature(BinaryReader reader)
            {
                X = reader.ReadUInt16();
                Y = reader.ReadUInt16();
                Width = reader.ReadUInt16();
                Height = reader.ReadUInt16();
                if (Width < 2 || Width > 160 || Height < 2 || Height > 48 ||
                    (Width | Height) % 2 != 0 || X + Width > 1280 || Y + Height > 720)
                    throw new InvalidDataException();
                weights = new double[Width * Height / 4];
                for (int i = 0; i < weights.Length; i++) weights[i] = reader.ReadSByte();
                Normalize();
            }

            // The glow on the keys tab changes the top half of the icon.
            // Reuse the lower blocks, normalized for their own contrast.
            internal Feature(Feature source, double lowerHalfThreshold)
            {
                X = source.X;
                Y = source.Y + source.Height / 2;
                Width = source.Width;
                Height = source.Height / 2;
                threshold = lowerHalfThreshold;
                weights = new double[Width * Height / 4];
                Array.Copy(source.weights, weights.Length, weights, 0, weights.Length);
                Normalize();
            }

            void Normalize()
            {
                double sum = 0, squares = 0;
                for (int i = 0; i < weights.Length; i++) sum += weights[i];
                for (int i = 0; i < weights.Length; i++)
                {
                    weights[i] -= sum / weights.Length;
                    squares += weights[i] * weights[i];
                }
                if (squares <= 0) throw new InvalidDataException();
                double scale = 1 / Math.Sqrt(squares);
                for (int i = 0; i < weights.Length; i++) weights[i] *= scale;
            }

            // Compare the normalized luminance pattern, allowing +/-2 reference
            // units. Each weight represents a 2x2 block of the original feature.
            internal bool Matches(double[] grid, int pitch, int positionsX, int positionsY, Measurement detail)
            {
                if (detail != null) detail.Sampled = true;
                for (int dy = 0; dy < positionsY; dy++)
                    for (int dx = 0; dx < positionsX; dx++)
                    {
                        int n = 0;
                        double sum = 0, squares = 0, dot = 0;
                        for (int y = 0; y < Height; y += 2)
                        {
                            int p = (y + dy) * pitch + dx;
                            for (int x = 0; x < Width; x += 2)
                            {
                                double v = grid[p + x];
                                sum += v;
                                squares += v * v;
                                dot += v * weights[n++];
                            }
                        }
                        double variance = squares - sum * sum / n;
                        if (variance < 64 * n) continue;
                        double norm = Math.Sqrt(variance);
                        if (detail == null)
                        {
                            if (dot >= threshold * norm) return true;
                        }
                        else
                        {
                            detail.Best = Math.Max(detail.Best, dot / norm);
                            detail.Passed |= dot >= threshold * norm;
                        }
                    }
                return false;
            }
        }

        readonly Feature skull, deathText, close, keys, keysLower, navigation, social, audio, controls;
        readonly double[] grid = new double[(160 + 3) * (48 + 3)];
        int[] native = new int[8192];
        internal Rectangle[] MatchedRegions { get; private set; }

        internal HudScene()
        {
            using (var reader = new BinaryReader(typeof(HudScene).Assembly.GetManifestResourceStream("HudScenes.bin")))
            {
                if (reader.ReadUInt32() != 0x3153574b) throw new InvalidDataException();
                skull = new Feature(reader);
                deathText = new Feature(reader);
                close = new Feature(reader);
                keys = new Feature(reader);
                keysLower = new Feature(keys, .90);
                navigation = new Feature(reader);
                social = new Feature(reader);
                audio = new Feature(reader);
                controls = new Feature(reader);
                if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException();
            }
        }

        struct Frame
        {
            internal IntPtr Pixels;
            internal int Stride, Width, Height;
            internal double Scale, Top, Center, Right;
        }

        internal HudReading Refine(HudReading reading, IntPtr pixels, int stride, int width, int height,
            bool recoveredBar = false)
        {
            MatchedRegions = null;
            bool missing = reading == HudReading.NoHud || reading == HudReading.BarMissing;
            if (!missing && reading != HudReading.Town && reading != HudReading.Field &&
                reading != HudReading.Uncertain && reading != HudReading.Empty) return reading;
            if (pixels == IntPtr.Zero || width <= 0 || height <= 0 ||
                Math.Abs((long)stride) < 4L * width || Math.Abs((long)stride) * height > int.MaxValue)
                return reading;
            Frame f = CreateFrame(pixels, stride, width, height);
            // A nearby stripe must not suppress the overlay checks that a
            // missing stripe would have received at the original position.
            if ((missing || recoveredBar) && Pair(f, skull, deathText, f.Center)) return HudReading.Death;
            if (Pair(f, close, keys, f.Right, keysLower)) return HudReading.Inventory;
            if (!missing && !recoveredBar) return reading;
            double? menu = NavigationAnchor(f);
            if (menu.HasValue)
            {
                MarkPair(f, navigation, social, menu.Value);
                return HudReading.Menu;
            }
            if (Pair(f, audio, controls, f.Center)) return HudReading.Menu;
            return reading;
        }

        double? NavigationAnchor(Frame f)
        {
            // Both groups of tabs move together when the top menu is re-centered.
            // Never combine one group from each layout.
            if (Match(f, navigation, f.Center) && Match(f, social, f.Center)) return f.Center;
            double shifted = f.Center + 11 * f.Scale;
            if (Match(f, navigation, shifted) && Match(f, social, shifted)) return shifted;
            return null;
        }

        static Frame CreateFrame(IntPtr pixels, int stride, int width, int height)
        {
            double active = Math.Min(height, width / 1.6);
            return new Frame
            {
                Pixels = pixels, Stride = stride, Width = width, Height = height,
                Scale = active / 720, Top = (height - active) / 2,
                Center = width * .5 - 640 * (active / 720),
                Right = width - Math.Max(0, (width - 3 * active) / 2) - 1280 * (active / 720)
            };
        }

        internal object MeasureFrame(IntPtr pixels, int stride, int width, int height)
        {
            Frame f = CreateFrame(pixels, stride, width, height);
            double menu = NavigationAnchor(f) ?? f.Center;
            return new {
                skull = Measure(f, skull, f.Center), deathText = Measure(f, deathText, f.Center),
                close = Measure(f, close, f.Right), keys = Measure(f, keys, f.Right),
                keysLower = Measure(f, keysLower, f.Right),
                navigation = Measure(f, navigation, menu), social = Measure(f, social, menu),
                audio = Measure(f, audio, f.Center), controls = Measure(f, controls, f.Center)
            };
        }

        object Measure(Frame f, Feature feature, double anchor)
        {
            var detail = new Measurement();
            Match(f, feature, anchor, detail);
            if (feature == close && !detail.Passed) RetryClose(f, detail);
            var area = Bounds(f, feature, anchor);
            string state = !detail.Sampled ? "outside" : detail.Best == -2 ? "lowContrast" :
                detail.Passed ? "pass" : "fail";
            return new object[] { detail.Best == -2 ? (double?)null : Math.Round(detail.Best, 6),
                state, area.X, area.Y, area.Width, area.Height };
        }

        bool Pair(Frame f, Feature first, Feature second, double anchor, Feature alternate = null)
        {
            if (!Match(f, first, anchor))
            {
                // The extra close-button search requires the entire keys tab.
                // Never combine it with the lower-half fallback.
                if (first != close || !RetryClose(f)) return false;
            }
            else if (!Match(f, second, anchor))
            {
                if (alternate == null || !Match(f, alternate, anchor)) return false;
                second = alternate;
            }
            MarkPair(f, first, second, anchor);
            return true;
        }

        void MarkPair(Frame f, Feature first, Feature second, double anchor)
        {
            MatchedRegions = new[] { Bounds(f, first, anchor), Bounds(f, second, anchor) };
        }

        static Rectangle Bounds(Frame f, Feature feature, double anchor)
        {
            return Rectangle.Round(new RectangleF((float)(anchor + feature.X * f.Scale),
                (float)(f.Top + feature.Y * f.Scale), (float)(feature.Width * f.Scale), (float)(feature.Height * f.Scale)));
        }

        static int Gray(int pixel)
        {
            return (3735 * (pixel & 255) + 19235 * ((pixel >> 8) & 255) +
                9798 * ((pixel >> 16) & 255) + 16384) >> 15;
        }

        bool RetryClose(Frame f, Measurement detail = null)
        {
            if (f.Scale <= 1 || !Match(f, keys, f.Right)) return false;
            // The normal averaged grid covers half-unit offsets on both axes.
            // Also center the 2x2 footprint at integer offsets on either or both
            // axes, including the outermost positions at +/-2.
            return Match(f, close, f.Right, detail, 1, 0) ||
                Match(f, close, f.Right, detail, 0, 1) ||
                Match(f, close, f.Right, detail, 1, 1);
        }

        bool Match(Frame f, Feature feature, double anchor, Measurement detail = null,
            int extraX = 0, int extraY = 0)
        {
            // Sample at block centers using bilinear interpolation. At 720 units
            // this is exactly the 2x2 mean used by generate_hud_scenes.py.
            // An extra sample extends that axis by half a unit on each side.
            int columns = feature.Width + 3 + extraX, rows = feature.Height + 3 + extraY;
            double u = anchor + (feature.X - 1 - .5 * extraX) * f.Scale - .5;
            double v = f.Top + (feature.Y - 1 - .5 * extraY) * f.Scale - .5;
            int x0 = (int)Math.Floor(u), y0 = (int)Math.Floor(v);
            int pitch = (int)Math.Floor(u + (columns - 1) * f.Scale) + 2 - x0;
            int lines = (int)Math.Floor(v + (rows - 1) * f.Scale) + 2 - y0;
            if (x0 < 0 || y0 < 0 || x0 > f.Width - pitch || y0 > f.Height - lines) return false;
            if (native.Length < pitch * lines) native = new int[pitch * lines];
            for (int j = 0; j < lines; j++)
                Marshal.Copy(IntPtr.Add(f.Pixels, (y0 + j) * f.Stride + 4 * x0), native, j * pitch, pitch);
            for (int i = 0; i < pitch * lines; i++) native[i] = Gray(native[i]);
            for (int y = 0; y < rows; y++)
            {
                double b = v + y * f.Scale;
                int iy = (int)b;
                double fy = b - iy;
                for (int x = 0; x < columns; x++)
                {
                    double a = u + x * f.Scale;
                    int ix = (int)a;
                    double fx = a - ix;
                    int p = (iy - y0) * pitch + ix - x0;
                    double first = native[p] * (1 - fx) + native[p + 1] * fx;
                    double next = native[p + pitch] * (1 - fx) + native[p + pitch + 1] * fx;
                    grid[y * columns + x] = first * (1 - fy) + next * fy;
                }
            }
            if (extraX == 0 && extraY == 0 && feature.Matches(grid, columns, 5, 5, detail)) return true;
            if (f.Scale <= 1 || (feature != close && feature != keys && feature != keysLower)) return false;

            // At larger scales a single sample can miss a narrow diagonal of the
            // inventory X. Average adjacent samples in place to recover the 2x2
            // template footprint at half-unit offsets (-1.5 through +1.5).
            for (int y = 0; y < rows - 1; y++)
                for (int x = 0; x < columns - 1; x++)
                {
                    int p = y * columns + x;
                    grid[p] = (grid[p] + grid[p + 1] + grid[p + columns] + grid[p + columns + 1]) * .25;
                }
            return feature.Matches(grid, columns, 4 + extraX, 4 + extraY, detail);
        }
    }
}
