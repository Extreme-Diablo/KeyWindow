"""Rebuild the embedded HUD correlation weights from the local P1 archive.

Run python -B tools/generate_hud_templates.py --check to check the binary,
or omit --check to regenerate it. Only this offline tool uses NumPy and
OpenCV. The application and its build do not require the archive or Python.
"""

import argparse
import csv
import hashlib
import io
from pathlib import Path

import cv2 as cv
import numpy as np


PROJECT = Path(__file__).resolve().parents[1]
OUTPUT = PROJECT / "resources" / "HudTemplates.bin"
INDEX = ("p1-integrated-20270101-221803/"
         "run-20270101-222557-349863/templates.csv")
INDEX_SHA256 = "c581e958deedc430d593078fd2c90e185e7f632c5a02b7093a3a1c6c36298ccd"


def verified(path, sha256):
    raw = path.read_bytes()
    if hashlib.sha256(raw).hexdigest() != sha256:
        raise ValueError(f"Unexpected source hash for {path}")
    return raw


def weights(tile):
    # Pearson correlation is invariant to a constant offset and positive gain.
    # Store only signed, centered sample weights, with no screenshot metadata.
    v = tile.astype(np.float64)
    v -= v.mean()
    peak = np.max(np.abs(v))
    if not peak:
        raise ValueError("Constant feature")
    return np.rint(v * (32767.0 / peak)).astype("<i2").tobytes()


def build(archive):
    cv.setNumThreads(1)
    cv.setUseOptimized(False)
    table = verified(archive / INDEX, INDEX_SHA256).decode("utf-8-sig")
    records = {r["kind"]: r for r in csv.DictReader(io.StringIO(table))}

    def source(kind):
        record = records[kind]
        raw = verified(archive / record["file"], record["sha256"])
        return cv.imdecode(np.frombuffer(raw, np.uint8), cv.IMREAD_COLOR)

    def gray(bgr):
        return cv.cvtColor(bgr, cv.COLOR_BGR2GRAY)

    def blur(a, sigma):
        return cv.GaussianBlur(a, (0, 0), sigma)

    # Versioned order and dimensions are paired with the HudDetector constructor.
    out = bytearray(b"KWH2")
    left, center = gray(source("hud_L")), gray(source("hud_C"))
    g = center[:48, 1152:1280].astype(np.float64)
    mean = blur(g, .75)
    z = (g - mean) / np.sqrt(np.maximum(0, blur(g * g, .75) - mean * mean) + 25)
    out += weights(z[9:17, 73:80])
    for a, px, py, ox, oy, ow, oh, sx, sy in (
        (left, 88, 496, 68, 652, 50, 28, 241, 640),
        (center, 436, 597, 415, 647, 42, 26, 522, 639),
    ):
        out += weights(blur(a.astype(np.float64), 1)[py:py+22, px:px+22])
        out += weights(a[oy:oy+oh, ox:ox+ow])
        out += weights(a[sy:sy+10, sx:sx+239])
    mount = source("mount")
    out += weights(mount[637:657, 520:540])
    out += weights(gray(source("empty"))[656:684, 366:394])
    for index in (121, 124, 127, 129, 132, 135, 137, 140, 142, 144, 147, 150):
        # Centered strip, first skill, 16 by 14 cooldown digit region.
        b, g, r = cv.split(source(f"cooldown_{index}")[104:118, 527:543].astype(np.float64))
        out += weights(.114 * b + .587 * g + .299 * r)
    # The two rightmost mount controls can appear before the horse badge.
    for x in (689, 731):
        slot = gray(mount[655:683, x:x+28]).astype(np.float64)
        out += weights(blur(slot, 1)[4:24, 4:24])
    return bytes(out)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, default=PROJECT / "build" / "capture-probe")
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    data = build(args.archive)
    if args.check:
        if OUTPUT.read_bytes() != data:
            raise SystemExit("HudTemplates.bin differs from the verified P1 sources")
    else:
        OUTPUT.write_bytes(data)
    print(OUTPUT.name, len(data), hashlib.sha256(data).hexdigest())
