"""Build the small scene signatures from the SHA-verified local HUD archive.

Run without options to regenerate. --check compares the binary. --verify also
runs the offline C# classifier on every full frame and size-study frame.
"""

import argparse
import csv
import hashlib
import io
import os
from pathlib import Path
import struct
import subprocess
import tempfile

import cv2 as cv
import numpy as np


PROJECT = Path(__file__).resolve().parents[1]
OUTPUT = PROJECT / "resources" / "HudScenes.bin"
INDEX = Path("p1-integrated-20270101-221803/run-20270101-222557-349863")
FULL_HASH = "bc38a816858a4e952a026f7103660b19bad92acdfb99c0ee61fd01f782f9284e"
SIZE_HASH = "7a8b918d1b7eaeb5f60ad49c27dbd2ca7b11131647de422d25a154c92d16ff14"

# Optional full-size regression set. The templates still come only from the
# original 720p archive. If present, require all four WGC samples.
PANEL_DIR = "hud-panel-20270102-030355-301"
PANEL_HASHES = {
    "screen-20270102-030355-494.png": "48d3a3ee15bba25a954c706bcf4525fbafd8a63047698fbb33fcd27bd7d2cfee",
    "screen-20270102-030534-435.png": "539414d1001cf2ad758525c3cc0a3b0f001e4753d01b861e293ee13b52c578d5",
    "screen-20270102-030534-866.png": "b7ec69002f5724e367ce98dd9a8a3df52d015df1f462a1994560be2955e465d4",
    "screen-20270102-030535-334.png": "52ce39f6ae859e9bf819582eb147f204bd4086f8358bc6fe5968ea590c3912f5",
}
MOUNT_DIR = "hud-mounted-20270102-030704-276"
MOUNT_HASHES = {
    "screen-20270102-030704-495.png": "cea430a67a51f3e476161142fd76120d256861a8a028a18afddf3af2804725de",
    "screen-20270102-030704-948.png": "e1884e706d346198f751de65c3f8eabbb54013aa307ecde80fe6fe5bb6f9c860",
    "screen-20270102-030705-490.png": "9eb943c3d3da45885f6983067fedeed29fdd792935f16f85e32abd3f48c789d2",
    "screen-20270102-030705-926.png": "67a85f96174d9d42754d32f94295c2e5579a86c176c810be3af1801c580a80c7",
}
LEFT_MOUNT_DIR = "hud-mounted-recheck-20270102-031844-942"
LEFT_MOUNT_HASHES = {
    "screen-20270102-031845-126.png": "40031e0999a3e866658a425a8d2a732345a59e50a87b59de7879969bf7708c81",
    "screen-20270102-031845-406.png": "94c8160490d973dbd9831411c4cd21034c24d6cd579da681dc36f8710f63b645",
    "screen-20270102-031845-687.png": "6604cfc1a2f930ef734ad2000db14a5540399cce3f5d0a24d1cf34830de2dba7",
    "screen-20270102-031845-981.png": "c737dcf9c62fa2f071b1a16f19f171c145725e36a16d3cac7eb4d9289572a91d",
}
TRADE_DIR = "hud-trade-20270102-032101-492"
TRADE_HASHES = {
    "screen-20270102-032101-711.png": "505eec53dead1e4a460bb0ad849d441d0b17b9110f7229402d1f0e5798ad5102",
    "screen-20270102-032102-116.png": "aea94afe4084f79f7a799f6b7bd7d0166f58bf53c0ff4e6b01f76ebcfc26e949",
    "screen-20270102-032102-522.png": "ea3ba117ba5b0e97d1ca56160cd43e18368f8ef03d5b163118305e4810a36485",
    "screen-20270102-032102-924.png": "e8a38b4ab5aa3ab57bb66e14701a26a3e02201648167f862e6e409b769d8beab",
}

GLOW_TRADE_DIR = "trade148-20270102-060247-202"
GLOW_TRADE_HASHES = {
    "screen-20270102-060247-451.png": "ed223540da2558d9e425f0689b35bfe6ec60b3fd72dd1885a307a26fd9be6722",
    "screen-20270102-060255-652.png": "e156e8dd7e236a3794035e96014c32d335bcca6f3023b4dfa2452f65686aa57c",
    "screen-20270102-060256-208.png": "d02be3b856c4ea6354a42b39f46b5cdc725fdfce7a73b534270edcf5aab6369f",
    "screen-20270102-060256-957.png": "31b0e2905fe8fb5dfe429eed7179753282c535ecb616373a033b4be0fd0c9bcc",
}

PLAIN_TRADE_DIR = "trade-ok148-20270102-060641-262"
PLAIN_TRADE_HASHES = {
    "screen-20270102-060641-537.png": "28b12168398e4b7d9faa70c04c0e9fc655d0d9b47d74d6ecb55df884f09a0162",
    "screen-20270102-060642-066.png": "dce1e1c2f4ee914b775f78e719e3aeb08565fe587e7da4891af7bde1e380a1e2",
    "screen-20270102-060642-609.png": "f426bcafd7f9e3eba63201b1171e81aea983ba69322dbf355911c0b8db2fbf05",
    "screen-20270102-060643-123.png": "673dd860057283b166243914e89867311bdf3b491939ab73b96a885e2dea6414",
}

# Two independent static features per scene. All samples use 720-unit geometry.
FEATURES = (
    ("F002", 622, 55, 36, 44),     # Death emblem
    ("F002", 566, 114, 148, 26),   # Korean death message, excluding the timer
    ("F010", 1253, 38, 24, 24),    # Inventory close button
    ("F010", 1226, 450, 24, 24),   # Keys tab on the inventory
    ("F012", 414, 9, 56, 26),      # Main navigation
    ("F012", 662, 9, 110, 26),
    ("F014", 520, 8, 36, 20),      # Settings tabs
    ("F014", 692, 8, 96, 20),
)


def verified(path, expected):
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != expected:
        raise ValueError(f"Unexpected SHA-256 for {path}")
    return data


def index(path, digest):
    text = verified(path, digest).decode("utf-8-sig")
    return list(csv.DictReader(io.StringIO(text)))


def build(archive, full):
    output = bytearray(b"KWS1")
    records = {row["id"]: row for row in full}
    for name, x, y, w, h in FEATURES:
        row = records[name]
        raw = verified(archive / row["file"], row["sha256"])
        frame = cv.imdecode(np.frombuffer(raw, np.uint8), cv.IMREAD_COLOR)
        gray = cv.cvtColor(frame[y:y+h, x:x+w], cv.COLOR_BGR2GRAY)
        # Mean of each 2x2 block, centered and quantized to signed byte weights.
        tile = gray.reshape(h//2, 2, w//2, 2).mean(axis=(1, 3))
        tile -= tile.mean()
        output += struct.pack("<4H", x, y, w, h)
        output += np.rint(tile * (127 / np.abs(tile).max())).astype(np.int8).tobytes()
    return bytes(output)


# Exercise the actual production classifier rather than duplicating it in Python.
# The harness receives only paths. Expected labels stay in the verification code.
HARNESS = r"""
using System;
using System.Drawing;
using System.Drawing.Imaging;
using KeyWindow;

class SceneReplay
{
    static void Main()
    {
        var hud = new HudDetector();
        var scene = new HudScene();
        string path;
        while ((path = Console.ReadLine()) != null)
        using (var image = new Bitmap(path))
        {
            var rect = new Rectangle(0, 0, image.Width, image.Height);
            var frame = image.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var p = frame.Scan0;
                int s = frame.Stride, w = image.Width, h = image.Height;
                bool center;
                var reading = hud.Read(p, s, w, h, out center);
                var refined = scene.Refine(reading, p, s, w, h, hud.RecoveredBar);
                var forced = scene.Refine(HudReading.NoHud, p, s, w, h);
                var missing = scene.Refine(HudReading.BarMissing, p, s, w, h);
                Console.WriteLine("{0} {1} {2} {3} {4}", reading, refined, forced, missing, center ? "C" : "L");
                foreach (HudReading state in Enum.GetValues(typeof(HudReading)))
                {
                    if (state == HudReading.NoHud || state == HudReading.BarMissing) continue;
                    bool overlay = state == HudReading.Field || state == HudReading.Town ||
                                   state == HudReading.Uncertain || state == HudReading.Empty;
                    var expected = overlay && forced == HudReading.Inventory ? HudReading.Inventory : state;
                    if (scene.Refine(state, p, s, w, h) != expected)
                        throw new Exception("Incorrect panel priority for " + state);
                    var recovered = overlay && forced != HudReading.NoHud ? forced : state;
                    if (scene.Refine(state, p, s, w, h, true) != recovered)
                        throw new Exception("Incorrect scene priority after a stripe offset for " + state);
                }
            }
            finally { image.UnlockBits(frame); }
        }
    }
}
"""


def verify(archive, full):
    sizes = index(archive / INDEX / "sizes.csv", SIZE_HASH)
    extra = []
    for folder, hashes, group in ((PANEL_DIR, PANEL_HASHES, "inventory"),
                                  (MOUNT_DIR, MOUNT_HASHES, "center_mount"),
                                  (LEFT_MOUNT_DIR, LEFT_MOUNT_HASHES, "left_mount"),
                                  (TRADE_DIR, TRADE_HASHES, "trade_over_town"),
                                  (GLOW_TRADE_DIR, GLOW_TRADE_HASHES, "trade_over_town"),
                                  (PLAIN_TRADE_DIR, PLAIN_TRADE_HASHES, "inventory")):
        if (archive / folder).is_dir():
            extra.extend({"file": f"{folder}/{name}", "sha256": digest, "group": group}
                         for name, digest in hashes.items())
    records = full + sizes + extra
    paths = []
    for row in records:
        verified(archive / row["file"], row["sha256"])
        paths.append(row["file"])
    compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    with tempfile.TemporaryDirectory(dir=PROJECT / "build", prefix="hud-scene-") as tmp:
        source, exe = Path(tmp) / "Replay.cs", Path(tmp) / "Replay.exe"
        source.write_text(HARNESS, encoding="utf-8")
        subprocess.run([compiler, "/nologo", "/optimize+", "/warnaserror+", "/codepage:65001",
                        "/resource:resources/HudTemplates.bin,HudTemplates.bin",
                        "/resource:resources/HudScenes.bin,HudScenes.bin", "/out:" + str(exe),
                        "HudDetector.cs", "HudScene.cs", source], cwd=PROJECT, check=True)
        result = subprocess.run([exe], cwd=archive, check=True, text=True,
                                input="\n".join(paths) + "\n", stdout=subprocess.PIPE)
    labels = {"death": "Death", "inventory": "Inventory", "panels": "Inventory", "trade_over_town": "Inventory",
              "PM2_panel": "Inventory", "menu": "Menu", "settings": "Menu"}
    lines = result.stdout.splitlines()
    if len(lines) != len(records):
        raise ValueError("Incomplete replay")
    counts = {}
    for row, line in zip(records, lines):
        initial, refined, forced, missing, layout = line.split()
        if row.get("group") == "trade_over_town" and initial != "Town":
            raise ValueError((row["file"], "expected town under trading panel", line))
        mount_layout = {"center_mount": "C", "left_mount": "L"}.get(row.get("group"))
        if mount_layout and (initial, layout) != ("Mounted", mount_layout):
            raise ValueError((row["file"], "expected mount " + mount_layout, line))
        expected = labels.get(row.get("group"))
        category = expected or (row["group"] if mount_layout else "Unchanged")
        counts[category] = counts.get(category, 0) + 1
        if (refined, forced, missing) != (expected or initial, expected or "NoHud", expected or "BarMissing"):
            raise ValueError((row["file"], expected, line))
    print(f"Verified {len(full)} full, {len(sizes)} size-study and {len(extra)} extra frames, including forced missing HUD")
    print(counts)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, default=PROJECT / "build" / "capture-probe")
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--verify", action="store_true")
    args = parser.parse_args()
    full = index(args.archive / INDEX / "full.csv", FULL_HASH)
    data = build(args.archive, full)
    if args.check or args.verify:
        if OUTPUT.read_bytes() != data:
            raise SystemExit("HudScenes.bin differs from the verified P1 sources")
    else:
        OUTPUT.write_bytes(data)
    print(OUTPUT.name, len(data), hashlib.sha256(data).hexdigest())
    if args.verify:
        verify(args.archive, full)
