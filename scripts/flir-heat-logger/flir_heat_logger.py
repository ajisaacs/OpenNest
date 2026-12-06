#!/usr/bin/env python3
"""Record timestamped thermal frames from a FLIR ONE (USB 09cb:1996) for heat-map calibration.

Standard library only; talks to the system's libusb-1.0 through ctypes. Linux needs root (or a
udev rule) to open the camera. See docs/heat-calibration.md for the procedure and file format.

  sudo python3 -I flir_heat_logger.py record <session-dir> [--interval 0.5] [--duration S]
      While recording, type a label and press Enter to mark the moment ("baseline",
      "cut end", ...). Ctrl-C stops.
  python3 -I flir_heat_logger.py snapshot <session-dir> <out.png> [--seconds S] [--emissivity E]
      Writes one frame enlarged with a pixel grid (thin line every 10 px, bold every 40)
      for reading probe pixel coordinates.
  python3 -I flir_heat_logger.py probe <session-dir> X Y [--emissivity E] [--every S]
      Prints a pixel's temperature over the recording.
"""
import argparse
import array
import ctypes as C
import json
import math
import os
import struct
import sys
import threading
import time
import zlib

VENDOR, PRODUCT = 0x09CB, 0x1996
WIDTH, HEIGHT = 160, 120
ROW_WORDS = 164  # each row: 80 pixels, 2 padding words, 80 pixels, 2 padding words
MAGIC = b"\xef\xbe\x00\x00"
HEADER = 28
RECORD = struct.Struct("<df")  # unix time, shutter temperature (K); then WIDTH*HEIGHT uint16
RECORD_SIZE = RECORD.size + WIDTH * HEIGHT * 2

# Typical FLIR ONE Planck constants (the camera's own are in its CameraFiles.zip). Raw counts
# are scaled by RAW_SCALE before use. A contact thermocouple checks the absolute values; the
# calibration fits temperature rises against a per-probe baseline, so a small offset cancels.
PLANCK = {"R1": 16528.178, "B": 1427.5, "F": 1.0, "O": -1307.0, "R2": 0.012258549, "rawScale": 4}


def celsius(raw, emissivity=1.0, reflected_c=20.0, planck=PLANCK):
    r1, b, f, o, r2 = planck["R1"], planck["B"], planck["F"], planck["O"], planck["R2"]
    s = raw * planck["rawScale"]
    if emissivity < 1:
        reflected = r1 / (r2 * (math.exp(b / (reflected_c + 273.15)) - f)) - o
        s = (s - (1 - emissivity) * reflected) / emissivity
    value = r1 / (r2 * (s + o)) + f
    return b / math.log(value) - 273.15 if s + o > 0 and value > 0 else float("nan")


# ---------------------------------------------------------------- camera

class Camera:
    def __init__(self):
        lib = C.CDLL("libusb-1.0.so.0")
        lib.libusb_open_device_with_vid_pid.restype = C.c_void_p
        lib.libusb_open_device_with_vid_pid.argtypes = [C.c_void_p, C.c_uint16, C.c_uint16]
        for name in ("libusb_set_configuration", "libusb_claim_interface", "libusb_release_interface",
                     "libusb_set_auto_detach_kernel_driver"):
            getattr(lib, name).argtypes = [C.c_void_p, C.c_int]
        lib.libusb_control_transfer.argtypes = [C.c_void_p, C.c_uint8, C.c_uint8, C.c_uint16,
                                                C.c_uint16, C.c_char_p, C.c_uint16, C.c_uint]
        lib.libusb_bulk_transfer.argtypes = [C.c_void_p, C.c_uint8, C.c_void_p, C.c_int,
                                             C.POINTER(C.c_int), C.c_uint]
        lib.libusb_close.argtypes = [C.c_void_p]
        lib.libusb_error_name.restype = C.c_char_p
        self.lib = lib
        self.buf = C.create_string_buffer(1 << 20)
        self.got = C.c_int()
        self.data = bytearray()
        self.check(lib.libusb_init(None), "libusb init")
        self.handle = lib.libusb_open_device_with_vid_pid(None, VENDOR, PRODUCT)
        if not self.handle:
            sys.exit("Cannot open the FLIR ONE: not plugged in, or run with sudo.")
        lib.libusb_set_auto_detach_kernel_driver(self.handle, 1)
        self.check(lib.libusb_set_configuration(self.handle, 3), "set configuration")
        for interface in (0, 1, 2):
            self.check(lib.libusb_claim_interface(self.handle, interface), f"claim interface {interface}")
        self.control(0, 2, b"", 100)
        self.control(0, 1, b"", 100)
        self.check(self.control(1, 1, b"", 100), "start file interface")
        self.check(self.control(1, 2, b"\0\0", 200), "start frames")

    def check(self, result, what):
        if result < 0:
            sys.exit(f"FLIR ONE: {what} failed: {self.lib.libusb_error_name(result).decode()}")

    def control(self, value, index, data, timeout):
        return self.lib.libusb_control_transfer(self.handle, 1, 0x0B, value, index, data, len(data), timeout)

    def frames(self):
        """Yields (unix time, status dict, 160x120 raw counts as array('H')) for each frame."""
        lib, buf, got = self.lib, self.buf, self.got
        failures = 0
        while True:
            for endpoint in (0x81, 0x83):  # drained so the camera never stalls on them
                lib.libusb_bulk_transfer(self.handle, endpoint, buf, len(buf), C.byref(got), 5)
            result = lib.libusb_bulk_transfer(self.handle, 0x85, buf, len(buf), C.byref(got), 500)
            if result < 0 and result != -7:  # -7: timeout
                failures += 1
                if failures > 20:
                    raise IOError("FLIR ONE stopped answering: " + lib.libusb_error_name(result).decode())
                continue
            failures = 0
            self.data += buf.raw[:got.value]
            while True:
                start = self.data.find(MAGIC)
                if start < 0:
                    del self.data[:-3]
                    break
                if start:
                    del self.data[:start]
                if len(self.data) < HEADER:
                    break
                size, thermal, jpeg, status = struct.unpack_from("<4I", self.data, 8)
                if len(self.data) < HEADER + size:
                    break
                frame = bytes(self.data[:HEADER + size])
                del self.data[:HEADER + size]
                stamp = time.time()
                if thermal < ROW_WORDS * HEIGHT * 2 + 4:
                    continue  # not a 160x120 sensor frame
                words = array.array("H")
                words.frombytes(frame[HEADER + 4:HEADER + 4 + ROW_WORDS * HEIGHT * 2])
                if sys.byteorder != "little":
                    words.byteswap()
                pixels = array.array("H")
                for row in range(HEIGHT):
                    base = row * ROW_WORDS
                    pixels.extend(words[base:base + 80])
                    pixels.extend(words[base + 82:base + 162])
                text = frame[HEADER + thermal + jpeg:HEADER + thermal + jpeg + status].split(b"\0")[0]
                try:
                    info = json.loads(text)
                except ValueError:
                    info = {}
                yield stamp, info, pixels

    def close(self):
        self.control(0, 2, b"", 100)
        for interface in (0, 1, 2):
            self.lib.libusb_release_interface(self.handle, interface)
        self.lib.libusb_close(self.handle)


# ---------------------------------------------------------------- session files

def write_session(folder, session):
    path = os.path.join(folder, "session.json")
    with open(path + ".tmp", "w") as stream:
        json.dump(session, stream, indent=2)
    os.replace(path + ".tmp", path)


def read_session(folder):
    with open(os.path.join(folder, "session.json")) as stream:
        session = json.load(stream)
    frames = []
    with open(os.path.join(folder, "frames.bin"), "rb") as stream:
        while True:
            record = stream.read(RECORD_SIZE)
            if len(record) < RECORD_SIZE:
                break
            stamp, shutter = RECORD.unpack_from(record)
            pixels = array.array("H")
            pixels.frombytes(record[RECORD.size:])
            frames.append((stamp, shutter, pixels))
    return session, frames


def give_back(folder):
    """Hands the files to the user who ran sudo."""
    uid, gid = os.environ.get("SUDO_UID"), os.environ.get("SUDO_GID")
    if uid is None:
        return
    for name in [""] + os.listdir(folder):
        os.chown(os.path.join(folder, name), int(uid), int(gid))


# ---------------------------------------------------------------- commands

def record(args):
    os.makedirs(args.folder, exist_ok=True)
    if os.path.exists(os.path.join(args.folder, "frames.bin")):
        sys.exit(f"{args.folder} already holds a recording; pick a new folder.")
    camera = Camera()
    started = time.time()
    session = {
        "format": 1,
        "camera": {"vendor": VENDOR, "product": PRODUCT},
        "width": WIDTH, "height": HEIGHT,
        "record": "little-endian float64 unix time, float32 shutter K, then width*height uint16 raw counts, row by row from the top",
        "planck": PLANCK,
        "started": started,
        "interval": args.interval,
        "frames": 0,
        "marks": [],
    }
    lock = threading.Lock()

    def read_marks():
        for line in sys.stdin:
            label = line.strip() or "mark"
            with lock:
                session["marks"].append({"label": label, "time": time.time()})
            print(f"  marked '{label}' at {time.time() - started:.1f} s", flush=True)

    threading.Thread(target=read_marks, daemon=True).start()
    print("Recording. Type a label and press Enter to mark a moment; Ctrl-C stops.", flush=True)
    frames = open(os.path.join(args.folder, "frames.bin"), "wb")
    status = open(os.path.join(args.folder, "status.jsonl"), "w")
    next_keep = 0.0
    next_report = 0.0
    seen = 0
    calibrating = 0
    try:
        for stamp, info, pixels in camera.frames():
            seen += 1
            if args.duration and stamp - started >= args.duration:
                break
            # While the shutter recalibrates (flat-field correction) the readings are off by degrees.
            if info.get("ffcState") == "FFC_PROGRESS" or info.get("shutterState") == "FFC":
                calibrating += 1
                continue
            if stamp < next_keep:
                continue
            next_keep = stamp + args.interval
            shutter = float(info.get("shutterTemperature", 0) or 0)
            frames.write(RECORD.pack(stamp, shutter))
            frames.write(pixels.tobytes() if sys.byteorder == "little" else _swapped(pixels))
            status.write(json.dumps({"time": stamp, **info}) + "\n")
            with lock:
                session["frames"] += 1
                kept = session["frames"]
            if stamp >= next_report:
                next_report = stamp + 2
                frames.flush()
                status.flush()
                with lock:
                    write_session(args.folder, session)
                center = pixels[(HEIGHT // 2) * WIDTH + WIDTH // 2]
                print(f"{stamp - started:7.1f} s  kept {kept:5d} of {seen:5d}  "
                      f"center {celsius(center):6.1f} C  min {celsius(min(pixels)):6.1f}  "
                      f"max {celsius(max(pixels)):6.1f}  {info.get('ffcState', '')}", flush=True)
    except KeyboardInterrupt:
        pass
    except IOError as error:
        print(error, file=sys.stderr)
    finally:
        frames.close()
        status.close()
        camera.close()
        with lock:
            session["stopped"] = time.time()
            write_session(args.folder, session)
        give_back(args.folder)
        print(f"\nSaved {session['frames']} frames and {len(session['marks'])} marks in {args.folder}; "
              f"skipped {calibrating} frames taken while the shutter recalibrated")


def _swapped(pixels):
    copy = array.array("H", pixels)
    copy.byteswap()
    return copy.tobytes()


def nearest(frames, session, seconds):
    if seconds is None:
        return frames[-1]
    target = session["started"] + seconds
    return min(frames, key=lambda frame: abs(frame[0] - target))


def snapshot(args):
    session, frames = read_session(args.folder)
    if not frames:
        sys.exit("No frames recorded.")
    stamp, _, pixels = nearest(frames, session, args.seconds)
    values = sorted(pixels)
    low, high = values[len(values) // 100], values[-len(values) // 100 - 1]
    scale = 5
    rows = bytearray()
    for y in range(HEIGHT * scale):
        rows.append(0)
        source_y = y // scale
        for x in range(WIDTH * scale):
            source_x = x // scale
            if y % scale == 0 and source_y % 10 == 0 or x % scale == 0 and source_x % 10 == 0:
                bold = (y % scale == 0 and source_y % 40 == 0) or (x % scale == 0 and source_x % 40 == 0)
                rows += b"\x00\xff\x00" if bold else b"\x00\x90\x00"
                continue
            t = (pixels[source_y * WIDTH + source_x] - low) / max(1, high - low)
            rows += _iron(max(0.0, min(1.0, t)))
    _write_png(args.out, WIDTH * scale, HEIGHT * scale, bytes(rows))
    print(f"Frame at {stamp - session['started']:.1f} s; colors span "
          f"{celsius(low, args.emissivity):.1f} to {celsius(high, args.emissivity):.1f} C "
          f"at emissivity {args.emissivity}. Grid: every 10 px, bold every 40, from the top-left.")


def probe(args):
    session, frames = read_session(args.folder)
    marks = sorted(session.get("marks", []), key=lambda mark: mark["time"])
    next_print = -1e9
    for stamp, shutter, pixels in frames:
        while marks and marks[0]["time"] <= stamp:
            mark = marks.pop(0)
            print(f"{mark['time'] - session['started']:8.1f} s  -- {mark['label']}")
        if stamp < next_print:
            continue
        next_print = stamp + args.every
        around = [pixels[y * WIDTH + x] for y in range(max(0, args.y - 1), min(HEIGHT, args.y + 2))
                  for x in range(max(0, args.x - 1), min(WIDTH, args.x + 2))]
        value = celsius(sum(around) / len(around), args.emissivity)
        print(f"{stamp - session['started']:8.1f} s  {value:6.1f} C")


def _iron(t):
    r = min(255, int(255 * min(1.0, t * 1.8)))
    g = min(255, int(255 * max(0.0, (t - 0.35) * 1.6)))
    b = int(255 * max(0.0, min(1.0, (0.5 - abs(t - 0.25)) * 2))) if t < 0.75 else int(255 * (t - 0.75) * 4)
    return bytes((r, g, min(255, b)))


def _write_png(path, width, height, rows):
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    with open(path, "wb") as stream:
        stream.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0))
                     + chunk(b"IDAT", zlib.compress(rows)) + chunk(b"IEND", b""))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    rec = commands.add_parser("record", help="record frames until Ctrl-C")
    rec.add_argument("folder")
    rec.add_argument("--interval", type=float, default=0.5, help="seconds between kept frames (default 0.5)")
    rec.add_argument("--duration", type=float, help="stop after this many seconds (default: at Ctrl-C)")
    snap = commands.add_parser("snapshot", help="write one frame with a pixel grid")
    snap.add_argument("folder")
    snap.add_argument("out")
    snap.add_argument("--seconds", type=float, help="seconds after the start (default: last frame)")
    snap.add_argument("--emissivity", type=float, default=1.0)
    prb = commands.add_parser("probe", help="print one pixel's temperature over time")
    prb.add_argument("folder")
    prb.add_argument("x", type=int)
    prb.add_argument("y", type=int)
    prb.add_argument("--emissivity", type=float, default=1.0)
    prb.add_argument("--every", type=float, default=5.0, help="seconds between lines (default 5)")
    args = parser.parse_args()
    {"record": record, "snapshot": snapshot, "probe": probe}[args.command](args)


if __name__ == "__main__":
    main()
