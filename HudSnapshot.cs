using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace KeyWindow
{
    // Detached from the preview on save. No window or capture session access
    // is needed to finish the pair, even after the next frame or a close.
    internal sealed class HudSnapshot
    {
        internal static readonly string Folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "capture");
        internal DateTimeOffset Captured, Requested;
        internal int[] Pixels;
        internal int Width, Height;
        internal HudHistory.Frame[] History;
        internal int PreviewMs, FrameNumber;
        internal double BarOffsetY;
        internal InputState InputStatus;
        internal HudSettings Settings;
        internal bool Overlay, UsedBarEnds, UsedInnerBarEnds;

        internal sealed class InputState
        {
            internal bool foreground, running, paused, sequenceOnly, monitoring;
            internal string status, block;
            internal HudHistory.Frame[] History;

            internal object Describe(long stamp)
            {
                var latest = History == null || History.Length == 0 ? (HudHistory.Frame?)null : History[History.Length - 1];
                return new {
                    foreground, running, paused, sequenceOnly, monitoring, status,
                    autoReading = latest.HasValue ? latest.Value.Reading.ToString() : null,
                    autoConsecutive = latest.HasValue ? (int?)latest.Value.Consecutive : null,
                    block, history = DescribeHistory(History, stamp)
                };
            }
        }

        // Use the saved preview frame as the time origin for both independent feeds.
        static object[] DescribeHistory(HudHistory.Frame[] history, long stamp)
        {
            if (history == null) return new object[0];
            return Array.ConvertAll(history, f => new {
                offsetMs = f.Stamp - stamp, final = f.Reading.ToString(), hud = f.Hud.ToString(),
                layout = f.Layout, consecutive = f.Consecutive
            });
        }

        string Describe(IntPtr pixels, int stride)
        {
            const string time = "yyyy-MM-dd'T'HH:mm:ss.fffzzz";
            var s = Settings;
            var current = History[History.Length - 1];
            var fields = new Dictionary<string, object> {
                { "schema", 2 }, { "version", BuildVersion.Number },
                { "result", new { final = current.Reading.ToString(), hud = current.Hud.ToString(),
                    layout = current.Layout, consecutive = current.Consecutive, barOffsetY = BarOffsetY,
                    usedBarEnds = UsedBarEnds, usedInnerBarEnds = UsedInnerBarEnds } },
                { "history", DescribeHistory(History, current.Stamp) },
                { "frame", new {
                    capturedAt = Captured.ToString(time, CultureInfo.InvariantCulture),
                    requestedAt = Requested.ToString(time, CultureInfo.InvariantCulture),
                    width = Width, height = Height, index = FrameNumber, previewMs = PreviewMs, overlay = Overlay
                } },
                { "input", InputStatus == null ? null : InputStatus.Describe(current.Stamp) },
                { "settings", s == null ? null : new {
                    enabled = s.Enabled, intervalMs = s.IntervalMs, confirmations = s.Confirmations, osd = s.ShowOsd,
                    pauseTown = s.PauseTown, pauseMounted = s.PauseMounted, pauseMissing = s.PauseMissing,
                    pauseInventory = s.PauseInventory, pauseMenu = s.PauseMenu, autoResume = s.AutoResume,
                    stopOnDeath = s.StopOnDeath, verifyReturn = s.VerifyReturn
                } },
                { "columns", new {
                    barEnds = new[] { "left", "right", "dy" },
                    barInnerEnds = new[] { "left", "right", "dy" },
                    peak = new[] { "score", "dx", "dy" }, cooldown = new[] { "score", "dx", "dy", "pattern" },
                    scene = new[] { "score", "state", "x", "y", "width", "height" }, slotPixels = 784
                } }
            };
            new HudDetector().MeasureFrame(pixels, stride, Width, Height, fields);
            fields["scenes"] = new HudScene().MeasureFrame(pixels, stride, Width, Height);

            // One section per line. The serializer handles escaping and invariant numbers.
            var json = new JavaScriptSerializer();
            var text = new StringBuilder("{");
            string separator = "\n";
            foreach (var item in fields)
            {
                text.Append(separator).Append("  ").Append(json.Serialize(item.Key)).Append(": ").Append(json.Serialize(item.Value));
                separator = ",\n";
            }
            return text.Append("\n}\n").ToString();
        }

        internal string Save(string folder)
        {
            Directory.CreateDirectory(folder);
            string prefix = Requested.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            string temp = Path.Combine(folder, "." + Guid.NewGuid().ToString("N"));
            string image = temp + ".png.tmp", note = temp + ".json.tmp";
            try
            {
                var pinned = GCHandle.Alloc(Pixels, GCHandleType.Pinned);
                string report;
                try
                {
                    var ptr = pinned.AddrOfPinnedObject();
                    int stride = checked(Width * 4);
                    report = Describe(ptr, stride);
                    using (var bitmap = new Bitmap(Width, Height, stride, PixelFormat.Format32bppRgb, ptr))
                        bitmap.Save(image, ImageFormat.Png);
                }
                finally { pinned.Free(); }
                File.WriteAllText(note, report, new UTF8Encoding(false));

                // Never overwrite a previous pair or an orphaned file, even
                // when another helper saves in the same millisecond.
                for (int i = 0; ; i++)
                {
                    string name = i == 0 ? prefix : prefix + "-" + i;
                    string path = Path.Combine(folder, name);
                    if (File.Exists(path + ".json") || File.Exists(path + ".png") || File.Exists(path + ".txt")) continue;
                    try { File.Move(image, path + ".png"); }
                    catch (IOException) { if (File.Exists(path + ".png")) continue; throw; }
                    try { File.Move(note, path + ".json"); }
                    catch { File.Delete(path + ".png"); throw; }
                    return name;
                }
            }
            finally
            {
                if (File.Exists(image)) File.Delete(image);
                if (File.Exists(note)) File.Delete(note);
            }
        }
    }
}
