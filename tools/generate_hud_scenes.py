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
                var refined = scene.Refine(reading, p, s, w, h);
                var forced = scene.Refine(HudReading.NoHud, p, s, w, h);
                var missing = scene.Refine(HudReading.BarMissing, p, s, w, h);
                Console.WriteLine("{0} {1} {2} {3} {4}", reading, refined, forced, missing, center ? "C" : "L");
                foreach (HudReading state in Enum.GetValues(typeof(HudReading)))
                {
                    if (state == HudReading.NoHud || state == HudReading.BarMissing) continue;
                    if (scene.Refine(state, p, s, w, h) != state)
                        throw new Exception("Unexpected HUD override for " + state);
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
    labels = {"death": "Death", "inventory": "Inventory", "panels": "Inventory",
              "PM2_panel": "Inventory", "menu": "Menu", "settings": "Menu"}
    lines = result.stdout.splitlines()
    if len(lines) != len(records):
        raise ValueError("Incomplete replay")
    counts = {}
    for row, line in zip(records, lines):
        initial, refined, forced, missing, layout = line.split()
        expected = labels.get(row.get("group"))
        category = expected or "Unchanged"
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
