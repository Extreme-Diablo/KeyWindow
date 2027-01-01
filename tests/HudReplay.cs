using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;

namespace KeyWindow
{
    // Optional offline test. Run at the project root with the private capture fixtures.
    // & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /codepage:65001 /out:build\HudReplay.exe /resource:resources\HudTemplates.bin,HudTemplates.bin HudDetector.cs HudPolicy.cs tests\HudReplay.cs
    // .\build\HudReplay.exe .\build\capture-probe\p1-one-color-20270101-223515\run-20270101-223723-898228
    internal static class HudReplay
    {
        sealed class Counts
        {
            public int Frames, ReadingMatches, PolicyMatches, Allowed, Layouts, CorrectLayouts;
        }

        sealed class Pass
        {
            readonly string name;
            readonly SortedDictionary<string, Counts> groups = new SortedDictionary<string, Counts>();
            HudPolicy policy;
            bool previousAllowed;
            int differences;

            public Pass(string name) { this.name = name; }

            public void Reset()
            {
                policy = new HudPolicy();
                previousAllowed = false;
            }

            public void Check(Dictionary<string, string> row, long now, HudReading expected,
                bool expectedAllowed, HudReading reading, bool? inferredCenter)
            {
                // A short grace (e.g. 1.5 s) can lapse between two passing samples.
                bool gap = previousAllowed && expectedAllowed && !policy.Allows(now - 1);
                bool allowed = policy.Update(reading, now);
                previousAllowed = expectedAllowed;
                string group = row["scope"] + "/" + row["reference"];
                Counts c;
                if (!groups.TryGetValue(group, out c)) groups.Add(group, c = new Counts());
                c.Frames++;
                if (reading == expected) c.ReadingMatches++;
                if (allowed == expectedAllowed && !gap) c.PolicyMatches++;
                if (allowed) c.Allowed++;
                bool wrongLayout = false;
                if (inferredCenter.HasValue && expected != HudReading.NoHud && expected != HudReading.BarMissing)
                {
                    c.Layouts++;
                    wrongLayout = inferredCenter.Value != (row["layout"] == "C");
                    if (!wrongLayout) c.CorrectLayouts++;
                }
                if (reading == expected && allowed == expectedAllowed && !gap && !wrongLayout) return;
                if (++differences <= 20)
                    Console.Error.WriteLine("{0} {1} expected {2}/{3}, got {4}/{5}{6}{7}",
                        name, row["id"], expected, expectedAllowed, reading, allowed,
                        gap ? " (interrupted before this frame)" : "",
                        wrongLayout ? " (wrong HUD layout, expected " + row["layout"] + ")" : "");
            }

            public int Report()
            {
                foreach (var pair in groups)
                {
                    Counts c = pair.Value;
                    Console.WriteLine("{0} {1,-20} n={2,4} readings={3,4} policy={4,4} allowed={5,4} layout={6}/{7}",
                        name, pair.Key, c.Frames, c.ReadingMatches, c.PolicyMatches, c.Allowed,
                        c.CorrectLayouts, c.Layouts);
                }
                return differences;
            }
        }

        static HudReading Expected(string decision, string reason)
        {
            switch (decision)
            {
                case "field": return HudReading.Field;
                case "town": return HudReading.Town;
                case "mounted": return HudReading.Mounted;
                case "no_hud": return HudReading.NoHud;
                case "hold":
                    if (reason == "bar") return HudReading.BarMissing;
                    if (reason == "empty") return HudReading.Empty;
                    if (reason == "insufficient") return HudReading.Uncertain;
                    break;
            }
            throw new InvalidDataException("Unknown decision " + decision + "/" + reason);
        }

        struct Predictions
        {
            public HudReading Known, Automatic;
            public bool Center, Cropped;
        }

        static Predictions ReadFrame(HudDetector detector, SHA256 hash, string root,
            Dictionary<string, string> row, bool strip, bool auxiliary)
        {
            using (var file = File.OpenRead(Path.Combine(root, row["file"])))
            {
                string digest = BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "");
                if (!digest.Equals(row["sha256"], StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-256 mismatch for " + row["id"]);
                file.Position = 0;
                using (var image = new Bitmap(file))
                {
                    int w = image.Width, h = image.Height;
                    bool center = row["layout"] == "C";
                    if (!center && row["layout"] != "L") throw new InvalidDataException(row["id"]);
                    var data = image.LockBits(new Rectangle(0, 0, w, h),
                        ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        var result = new Predictions();
                        if (!strip)
                        {
                            result.Automatic = detector.Read(data.Scan0, data.Stride, w, h, out result.Center);
                            result.Known = detector.Read(data.Scan0, data.Stride, w, h, center);
                        }
                        else
                        {
                            // Bottom-center crops 576 pixels wide omit the left HUD entirely.
                            int cw = auxiliary ? 1920 : 1280, ch = auxiliary ? 1111 : 720;
                            result.Cropped = w == 576;
                            if (!result.Cropped)
                                result.Automatic = detector.ReadStrip(data.Scan0, data.Stride, w, h,
                                    out result.Center, cw, ch);
                            result.Known = detector.ReadStrip(data.Scan0, data.Stride, w, h, center, cw, ch);
                        }
                        return result;
                    }
                    finally { image.UnlockBits(data); }
                }
            }
        }

        static int Replay(DirectoryInfo run, bool auxiliary, HudDetector detector, SHA256 hash)
        {
            string root = run.Parent.Parent.FullName;
            string table = auxiliary ? "auxiliary.csv" : "comparison.csv";
            var known = new Pass("known");
            var auto = new Pass("auto ");
            string series = null;
            int frames = 0, cropped = 0, index = 0, graceFrames = 0;
            long previous = -1;
            using (var input = File.OpenText(Path.Combine(run.FullName, table)))
            {
                // Both fixture tables have a fixed schema and only unquoted fields.
                var headers = input.ReadLine().Split(',');
                var row = new Dictionary<string, string>();
                string line;
                while ((line = input.ReadLine()) != null)
                {
                    string[] cells = line.Split(',');
                    if (line.Contains("\"") || cells.Length != headers.Length)
                        throw new InvalidDataException("Invalid row in " + table);
                    for (int i = 0; i < headers.Length; i++) row[headers[i]] = cells[i];
                    bool strip = row["scope"] == "strip";
                    if (!strip && row["scope"] != "full") throw new InvalidDataException(row["id"]);
                    bool timed = strip && !auxiliary;
                    if (!timed || row["series"] != series)
                    {
                        // Independent stills and the start of each series have no prior state.
                        known.Reset();
                        auto.Reset();
                        series = timed ? row["series"] : null;
                        previous = -1;
                        index = 0;
                    }
                    long now = 0;
                    if (timed)
                    {
                        now = (long)decimal.Parse(row["ms"], CultureInfo.InvariantCulture);
                        if (now <= previous || int.Parse(row["ix"], CultureInfo.InvariantCulture) != index++)
                            throw new InvalidDataException("Out of order frame " + row["id"]);
                        previous = now;
                    }
                    Predictions result = ReadFrame(detector, hash, root, row, strip, auxiliary);
                    string reference = auxiliary && !strip ? row["local_one"] : row["one"];
                    HudReading expected = Expected(reference, row["reason"]);
                    bool expectedAllowed = (timed ? Expected(row["keep_2000"], row["reason"]) : expected)
                        == HudReading.Field;
                    // The archived keep_2000 column covers unclear colors only.
                    // After B0216 (Field), B0217 is the first missing stripe at
                    // 27348 ms. B0222 at 29364 ms must already be blocked.
                    if (timed && series == "max" && now >= 27348 && now < 29348)
                    {
                        if (expected != HudReading.BarMissing || expectedAllowed ||
                            row["id"] != "B" + (217 + graceFrames).ToString("D4", CultureInfo.InvariantCulture))
                            throw new InvalidDataException("Unexpected missing-bar baseline " + row["id"]);
                        expectedAllowed = true;
                        graceFrames++;
                    }
                    // The original one-color study did not recognize this mounting
                    // frame. Both mount controls precede the horse badge in B0605.
                    if (row["sha256"] == "7fec80da63321ca5bfcbc54e10d64be30bca08c1e4e7d80c98993ff5c7982965")
                    {
                        if (row["id"] != "B0604" || expected != HudReading.Field || !expectedAllowed)
                            throw new InvalidDataException("Unexpected mounting transition baseline");
                        expected = HudReading.Mounted;
                        expectedAllowed = false;
                        Console.WriteLine("B0604 mounting transition: require Mounted instead of the original Field");
                    }
                    known.Check(row, now, expected, expectedAllowed, result.Known, null);
                    if (result.Cropped) cropped++;
                    else auto.Check(row, now, expected, expectedAllowed, result.Automatic, result.Center);
                    frames++;
                }
            }
            if (!auxiliary && graceFrames != 5) throw new InvalidDataException("Incomplete missing-bar interval");
            if (frames != (auxiliary ? 71 : 3211) || cropped != (auxiliary ? 0 : 1284))
                throw new InvalidDataException("Incomplete " + table);
            int differences = known.Report() + auto.Report();
            Console.WriteLine("{0} checked {1} hashes, auto {2}, center-only crop {3}, differences {4}",
                table, frames, frames - cropped, cropped, differences);
            return differences;
        }

        public static int Main(string[] args)
        {
            if (args.Length != 1)
            {
                Console.Error.WriteLine("Usage: HudReplay.exe <one-color run directory>");
                return 2;
            }
            try
            {
                var run = new DirectoryInfo(args[0]);
                var detector = new HudDetector();
                using (var hash = SHA256.Create())
                {
                    int differences = Replay(run, false, detector, hash);
                    differences += Replay(run, true, detector, hash);
                    return differences == 0 ? 0 : 1;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 2;
            }
        }
    }
}
