"""Drive and capture OpenNest on a hidden Win32 desktop (Windows only).

tools/run_flows.py runs the flow files with these helpers; a script can also import them
and run through scripts/Run-Hidden.ps1, which starts it on a fresh desktop nobody can
see, so nothing appears on screen or takes focus. Everything here works there:

- Captures use PrintWindow per window instead of screen pixels (a hidden desktop has
  none), composing the app's open menus and drop-downs over the capture area in z-order.
- Input is posted window messages instead of SendInput (which needs the visible
  desktop): clicks go to the control under the point, in its client coordinates.
  Elements are found by name or automation id through UI Automation.
- launch() starts OpenNest with its own copy of the settings folder (OPENNEST_APPDATA),
  so parallel captures never share or change %APPDATA%\\OpenNest.

Positions are window-relative pixels from the window's visible frame (the same origin
as the raw captures), at 96 DPI.

    from hidden import *
    app = launch()                       # File mode, your machines and settings
    click_element(element(app.main, "Import Drawings"))
    dialog = window(r"^Open$", app.pid)
    capture("first-nest-open-dialog", dialog, blur=[(0, 115, 240, 360)])
"""

import atexit
import ctypes
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
from ctypes import wintypes
from pathlib import Path

from PIL import Image, ImageFilter

HELP = Path(__file__).resolve().parent.parent
REPO = HELP.parent
RAW = HELP / "shots" / "raw"
DEFAULT_EXE = REPO / "src" / "OpenNest" / "bin" / "Release" / "net8.0-windows" / "OpenNest.exe"
MAIN_TITLE = r"^OpenNest - \["

user32 = ctypes.WinDLL("user32", use_last_error=True)
gdi32 = ctypes.WinDLL("gdi32", use_last_error=True)
kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
dwmapi = ctypes.WinDLL("dwmapi")

# OpenNest is DPI-unaware; matching it keeps every coordinate in the app's own pixels.
LPARAM = ctypes.c_ssize_t
WPARAM = ctypes.c_size_t
user32.SendMessageW.restype = LPARAM
user32.SendMessageW.argtypes = [wintypes.HWND, wintypes.UINT, WPARAM, LPARAM]
user32.PostMessageW.argtypes = [wintypes.HWND, wintypes.UINT, WPARAM, LPARAM]
user32.SendMessageTimeoutW.restype = LPARAM
user32.SendMessageTimeoutW.argtypes = [wintypes.HWND, wintypes.UINT, WPARAM, LPARAM, wintypes.UINT,
                                       wintypes.UINT, ctypes.POINTER(WPARAM)]
user32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
user32.ChildWindowFromPointEx.restype = wintypes.HWND
user32.ChildWindowFromPointEx.argtypes = [wintypes.HWND, wintypes.POINT, wintypes.UINT]
user32.GetWindow.restype = wintypes.HWND
user32.GetWindow.argtypes = [wintypes.HWND, wintypes.UINT]
user32.GetAncestor.restype = wintypes.HWND
user32.GetAncestor.argtypes = [wintypes.HWND, wintypes.UINT]
user32.WindowFromPoint.restype = wintypes.HWND
user32.WindowFromPoint.argtypes = [wintypes.POINT]
user32.GetThreadDesktop.restype = wintypes.HANDLE
user32.OpenInputDesktop.restype = wintypes.HANDLE
user32.PrintWindow.argtypes = [wintypes.HWND, wintypes.HDC, wintypes.UINT]
user32.GetDC.restype = wintypes.HDC
user32.GetDC.argtypes = [wintypes.HWND]
user32.ReleaseDC.argtypes = [wintypes.HWND, wintypes.HDC]
gdi32.CreateCompatibleDC.restype = wintypes.HDC
gdi32.CreateCompatibleDC.argtypes = [wintypes.HDC]
gdi32.CreateCompatibleBitmap.restype = wintypes.HBITMAP
gdi32.CreateCompatibleBitmap.argtypes = [wintypes.HDC, ctypes.c_int, ctypes.c_int]
gdi32.SelectObject.restype = wintypes.HGDIOBJ
gdi32.SelectObject.argtypes = [wintypes.HDC, wintypes.HGDIOBJ]
gdi32.DeleteObject.argtypes = [wintypes.HGDIOBJ]
gdi32.DeleteDC.argtypes = [wintypes.HDC]
gdi32.GetDIBits.argtypes = [wintypes.HDC, wintypes.HBITMAP, wintypes.UINT, wintypes.UINT, ctypes.c_void_p,
                            ctypes.c_void_p, wintypes.UINT]

WM_SETTEXT, WM_GETTEXT, WM_GETTEXTLENGTH = 0x000C, 0x000D, 0x000E
WM_KEYDOWN, WM_KEYUP, WM_CHAR = 0x0100, 0x0101, 0x0102
WM_SYSKEYDOWN, WM_SYSKEYUP = 0x0104, 0x0105
WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP, WM_LBUTTONDBLCLK = 0x0200, 0x0201, 0x0202, 0x0203
WM_RBUTTONDOWN, WM_RBUTTONUP = 0x0204, 0x0205
WM_MOUSEWHEEL = 0x020A
WM_CLOSE = 0x0010
WM_NCACTIVATE = 0x0086
MK_LBUTTON, MK_RBUTTON = 0x0001, 0x0002
PW_RENDERFULLCONTENT = 2
GW_HWNDNEXT, GW_OWNER = 2, 4
GA_ROOT = 2
CWP_SKIPINVISIBLE, CWP_SKIPDISABLED, CWP_SKIPTRANSPARENT = 1, 2, 4
SMTO_ABORTIFHUNG = 2

VK = {
    "TAB": 0x09, "ENTER": 0x0D, "ESC": 0x1B, "SPACE": 0x20, "BACKSPACE": 0x08, "DELETE": 0x2E,
    "LEFT": 0x25, "UP": 0x26, "RIGHT": 0x27, "DOWN": 0x28, "HOME": 0x24, "END": 0x23,
    "PGUP": 0x21, "PGDN": 0x22, "F1": 0x70, "F2": 0x71, "F4": 0x73, "F5": 0x74,
}
VK_SHIFT, VK_CONTROL, VK_MENU = 0x10, 0x11, 0x12
MODIFIERS = {"^": VK_CONTROL, "+": VK_SHIFT, "%": VK_MENU}

WNDENUMPROC = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)


# ---------------------------------------------------------------- desktop and launch

def desktop_name():
    """Name of the desktop this process runs on ("Default" is the one you see)."""
    handle = user32.GetThreadDesktop(kernel32.GetCurrentThreadId())
    buffer = ctypes.create_unicode_buffer(256)
    needed = wintypes.DWORD()
    user32.GetUserObjectInformationW(handle, 2, buffer, ctypes.sizeof(buffer), ctypes.byref(needed))
    return buffer.value


def require_hidden():
    """Stops unless running on a hidden desktop, so a flow never drives the visible one."""
    if desktop_name().lower() == "default" and not os.environ.get("OPENNEST_CAPTURE_VISIBLE"):
        sys.exit("Run this through scripts/Run-Hidden.ps1 (or set OPENNEST_CAPTURE_VISIBLE=1 to use "
                 "the visible desktop).")


class App:
    def __init__(self, process, main, appdata):
        self.process = process
        self.pid = process.pid
        self.main = main
        self.appdata = appdata

    def close(self):
        if self.process.poll() is None:
            self.process.kill()
            self.process.wait(10)


def seed_appdata(target, server_url=None, settings=None, files=None):
    """Copies your %APPDATA%\\OpenNest into target and sets its storage mode.

    File mode by default; Database mode only for a server on this PC. Your own folder is
    only read. settings overrides user-settings.json values (text, as the app stores them).
    files maps names in the folder to files copied over them (made-up shop rates, say).
    """
    target = Path(target)
    source = Path(os.environ["APPDATA"]) / "OpenNest"
    if target.exists():
        shutil.rmtree(target)
    if source.is_dir():
        # SharedSettings caches the shared server's settings; a capture must not see them.
        shutil.copytree(source, target, ignore=shutil.ignore_patterns("SharedSettings", "*.bak*", "*.tmp"))
    else:
        target.mkdir(parents=True)
    storage = '{ "mode": 0 }'
    if server_url:
        host = re.sub(r"^\w+://", "", server_url).split("/")[0].rsplit(":", 1)[0].strip("[]").lower()
        if host not in ("127.0.0.1", "localhost", "::1"):
            sys.exit(f"{server_url} is not on this PC. Capture only against tools/seed-server.ps1's server.")
        storage = '{ "mode": 1, "serverUrl": "%s" }' % server_url
    (target / "storage.json").write_text(storage, encoding="utf-8")

    # The tutorials start from the empty nest OpenNest opens by default, in a normal window,
    # with drawings listed by name as the pages describe them, whatever order you use.
    path = target / "user-settings.json"
    values = json.loads(path.read_text(encoding="utf-8-sig")) if path.is_file() else {}
    values.update(CreateNewNestOnOpen="True", MainWindowState="Normal", DrawingSortOrder="Name")
    # The heat jumps are opt-in; a capturer's own limit would fill the tutorials' plans
    # with head raises the pages don't describe.
    try:
        cutting = json.loads(values.get("CuttingParametersJson") or "null")
    except ValueError:
        cutting = None  # The app ignores an unreadable value too.
    if isinstance(cutting, dict):
        cutting["heatStartLimit"] = 0
        values["CuttingParametersJson"] = json.dumps(cutting, separators=(",", ":"))
    values.update(settings or {})
    path.write_text(json.dumps(values, indent=2), encoding="utf-8")
    for name, source in (files or {}).items():
        destination = target / name
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, destination)
    return target


def launch(exe=None, server_url=None, appdata=None, settings=None, width=1280, height=820, timeout=90,
           nest=None, files=None):
    """Starts OpenNest with a private settings folder and waits for its main window.

    exe defaults to $OPENNEST_EXE, else this checkout's Release build. appdata defaults to
    a new temporary folder (removed at exit); see seed_appdata for server_url and
    settings. With nest (a .nest file), that nest is opened instead of a new empty one.
    The main window is moved to 40,40 and sized width x height. The app is killed when the
    flow exits.
    """
    require_hidden()
    exe = Path(exe or os.environ.get("OPENNEST_EXE") or DEFAULT_EXE)
    if not exe.is_file():
        sys.exit(f"{exe} not found; build it with dotnet build src/OpenNest/OpenNest.csproj -c Release.")
    temporary = appdata is None
    if nest:
        settings = dict(settings or {}, CreateNewNestOnOpen="False")
    appdata = seed_appdata(appdata or tempfile.mkdtemp(prefix="opennest-capture-"), server_url, settings, files)
    env = dict(os.environ, OPENNEST_APPDATA=str(appdata), OPENNEST_HELP_DIR=str(HELP / "site"))
    process = subprocess.Popen([str(exe)], env=env, cwd=str(exe.parent))
    app = App(process, None, appdata)
    # atexit runs last-registered first: close the app before removing its settings.
    if temporary:
        atexit.register(shutil.rmtree, appdata, True)
    atexit.register(app.close)
    app.main = window(r"^OpenNest" if nest else MAIN_TITLE, process.pid, timeout=timeout)
    time.sleep(2)
    move(app.main, 40, 40, width, height)
    if nest:
        open_nest(app, nest)
    return app


def open_nest(app, path):
    """Opens a .nest file through File > Open and waits for its tab."""
    menu(app.main, ["File", "Open"])
    dialog = window(r"^Open$", app.pid)
    set_text(control(dialog, cls=r"^Edit$"), str(Path(path).resolve()))
    press(dialog, "Open")
    window(MAIN_TITLE, app.pid, timeout=60)
    time.sleep(1.5)


# ---------------------------------------------------------------- windows

def title(hwnd):
    buffer = ctypes.create_unicode_buffer(512)
    user32.GetWindowTextW(hwnd, buffer, 512)
    return buffer.value


def class_name(hwnd):
    buffer = ctypes.create_unicode_buffer(256)
    user32.GetClassNameW(hwnd, buffer, 256)
    return buffer.value


def pid_of(hwnd):
    pid = wintypes.DWORD()
    user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    return pid.value


def windows(pid=None, visible=True):
    """Top-level windows, topmost first: [(hwnd, title, class)]."""
    found = []

    @WNDENUMPROC
    def callback(hwnd, _):
        if (not visible or user32.IsWindowVisible(hwnd)) and (pid is None or pid_of(hwnd) == pid):
            found.append((hwnd, title(hwnd), class_name(hwnd)))
        return True

    user32.EnumWindows(callback, 0)
    return found


def window(title_re, pid=None, timeout=30):
    """The first visible top-level window whose title matches, waiting up to timeout seconds."""
    rx = re.compile(title_re)
    deadline = time.time() + timeout
    while True:
        for hwnd, text, _ in windows(pid):
            if rx.search(text):
                return hwnd
        if time.time() >= deadline:
            listing = "\n  ".join(f"{t!r} ({c})" for _, t, c in windows(pid) if t)
            sys.exit(f"Timed out waiting for window {title_re!r}. Visible windows:\n  {listing}")
        time.sleep(0.25)


def rect(hwnd):
    """Visible frame in screen pixels (left, top, right, bottom), without invisible borders."""
    r = wintypes.RECT()
    if dwmapi.DwmGetWindowAttribute(hwnd, 9, ctypes.byref(r), ctypes.sizeof(r)) != 0 or r.right <= r.left:
        user32.GetWindowRect(hwnd, ctypes.byref(r))
    return r.left, r.top, r.right, r.bottom


def window_rect(hwnd):
    r = wintypes.RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(r))
    return r.left, r.top, r.right, r.bottom


def move(hwnd, x, y, width, height):
    """Restores the window and puts its outer rectangle at x,y, width x height."""
    user32.ShowWindow(hwnd, 9)
    user32.MoveWindow(hwnd, x, y, width, height, True)
    time.sleep(0.5)


def close(hwnd):
    user32.PostMessageW(hwnd, WM_CLOSE, 0, 0)
    time.sleep(0.5)


def dpi(hwnd):
    return user32.GetDpiForWindow(hwnd)


# ---------------------------------------------------------------- controls

def children(hwnd):
    """All descendant windows: [(hwnd, text, class)]."""
    found = []

    @WNDENUMPROC
    def callback(child, _):
        found.append((child, text_of(child), class_name(child)))
        return True

    user32.EnumChildWindows(hwnd, callback, 0)
    return found


def text_of(hwnd):
    result = WPARAM()
    user32.SendMessageTimeoutW(hwnd, WM_GETTEXTLENGTH, 0, 0, SMTO_ABORTIFHUNG, 1000, ctypes.byref(result))
    length = int(result.value)
    buffer = ctypes.create_unicode_buffer(length + 1)
    user32.SendMessageTimeoutW(hwnd, WM_GETTEXT, length + 1, ctypes.addressof(buffer), SMTO_ABORTIFHUNG, 1000,
                               ctypes.byref(result))
    return buffer.value


def control(hwnd, text=None, cls=None, index=0, visible=True):
    """A descendant control by exact text (mnemonic & ignored) and/or class regex."""
    matches = [c for c, t, k in children(hwnd)
               if (text is None or t.replace("&", "") == text.replace("&", ""))
               and (cls is None or re.search(cls, k))
               and (not visible or user32.IsWindowVisible(c))]
    if len(matches) <= index:
        sys.exit(f"No control text={text!r} class={cls!r} in {title(hwnd)!r}")
    return matches[index]


def control_at(hwnd, x, y):
    """The deepest visible, enabled control at window-relative x,y."""
    left, top, _, _ = rect(hwnd)
    target = hwnd
    screen = wintypes.POINT(left + x, top + y)
    while True:
        point = wintypes.POINT(screen.x, screen.y)
        user32.ScreenToClient(target, ctypes.byref(point))
        child = user32.ChildWindowFromPointEx(target, point,
                                              CWP_SKIPINVISIBLE | CWP_SKIPDISABLED | CWP_SKIPTRANSPARENT)
        if not child or child == target:
            return target
        target = child


def _lparam(x, y):
    return (y & 0xFFFF) << 16 | (x & 0xFFFF)


def _client_point(target, screen_x, screen_y):
    point = wintypes.POINT(screen_x, screen_y)
    user32.ScreenToClient(target, ctypes.byref(point))
    return point.x, point.y


def _post_mouse(target, sx, sy, down, up, flag, double=False):
    cx, cy = _client_point(target, sx, sy)
    lp = _lparam(cx, cy)
    user32.PostMessageW(target, WM_MOUSEMOVE, 0, lp)
    user32.PostMessageW(target, down, flag, lp)
    user32.PostMessageW(target, up, 0, lp)
    if double:
        user32.PostMessageW(target, WM_LBUTTONDBLCLK, flag, lp)
        user32.PostMessageW(target, up, 0, lp)


def click(hwnd, x, y, double=False, right=False, wait=0.6):
    """Clicks at window-relative x,y with posted mouse messages to the control under it."""
    left, top, _, _ = rect(hwnd)
    target = control_at(hwnd, x, y)
    if right:
        _post_mouse(target, left + x, top + y, WM_RBUTTONDOWN, WM_RBUTTONUP, MK_RBUTTON)
    else:
        _post_mouse(target, left + x, top + y, WM_LBUTTONDOWN, WM_LBUTTONUP, MK_LBUTTON, double)
    time.sleep(wait)


def click_control(ctrl, double=False, wait=0.6):
    """Clicks the middle of a control (e.g. from control())."""
    l, t, r, b = window_rect(ctrl)
    _post_mouse(ctrl, (l + r) // 2, (t + b) // 2, WM_LBUTTONDOWN, WM_LBUTTONUP, MK_LBUTTON, double)
    time.sleep(wait)


def hover(hwnd, x, y, wait=1.0):
    """Moves the (message) mouse over window-relative x,y, e.g. to highlight a menu item."""
    left, top, _, _ = rect(hwnd)
    target = control_at(hwnd, x, y)
    user32.PostMessageW(target, WM_MOUSEMOVE, 0, _lparam(*_client_point(target, left + x, top + y)))
    time.sleep(wait)


def press(hwnd, text, wait=0.6):
    """Clicks a button by its text, so moved buttons need no re-measuring."""
    click_control(control(hwnd, text, cls=r"(?i)button"), wait=wait)


def set_text(ctrl, text, wait=0.3):
    """Replaces an edit control's text (WM_SETTEXT; WinForms raises TextChanged)."""
    buffer = ctypes.create_unicode_buffer(text)
    user32.SendMessageW(ctrl, WM_SETTEXT, 0, ctypes.addressof(buffer))
    time.sleep(wait)


def _thread_of(hwnd):
    return user32.GetWindowThreadProcessId(hwnd, None)


class _Attached:
    """Shares input state with a window's thread, for SetFocus and modifier keys."""

    def __init__(self, hwnd):
        self.mine = kernel32.GetCurrentThreadId()
        self.theirs = _thread_of(hwnd)

    def __enter__(self):
        user32.AttachThreadInput(self.mine, self.theirs, True)
        return self

    def __exit__(self, *_):
        user32.AttachThreadInput(self.mine, self.theirs, False)


def focus(ctrl):
    with _Attached(ctrl):
        user32.SetActiveWindow(user32.GetAncestor(ctrl, GA_ROOT))
        user32.SetFocus(ctrl)
    time.sleep(0.2)


class GUITHREADINFO(ctypes.Structure):
    _fields_ = [("cbSize", wintypes.DWORD), ("flags", wintypes.DWORD), ("hwndActive", wintypes.HWND),
                ("hwndFocus", wintypes.HWND), ("hwndCapture", wintypes.HWND), ("hwndMenuOwner", wintypes.HWND),
                ("hwndMoveSize", wintypes.HWND), ("hwndCaret", wintypes.HWND), ("rcCaret", wintypes.RECT)]


def focused(hwnd):
    """The control with keyboard focus in hwnd's thread."""
    info = GUITHREADINFO(cbSize=ctypes.sizeof(GUITHREADINFO))
    user32.GetGUIThreadInfo(_thread_of(hwnd), ctypes.byref(info))
    return info.hwndFocus or info.hwndActive or hwnd


def _parse_keys(text):
    """pywinauto-style keys: ^a (Ctrl+A), +{TAB}, %f, {ENTER}, plain text."""
    i, mods = 0, []
    while i < len(text):
        ch = text[i]
        if ch in MODIFIERS:
            mods.append(MODIFIERS[ch])
            i += 1
            continue
        if ch == "{":
            end = text.index("}", i + 1 if text[i + 1] != "}" else i + 2)
            name = text[i + 1:end]
            i = end + 1
            if name.upper() in VK:
                yield mods, VK[name.upper()], None
            else:
                yield mods, None, name
        else:
            yield mods, None, ch
            i += 1
        mods = []


def keys(hwnd, text, wait=0.4):
    """Types into the focused control of hwnd's window, e.g. keys(main, "^a12{TAB}").

    Keys are posted, so the app's message loop sees them as typed (Tab moves focus,
    Enter presses the default button); modifiers are set in the shared keyboard state.
    """
    with _Attached(hwnd):
        for mods, vk, chars in _parse_keys(text):
            target = focused(hwnd)
            if vk is None and not mods:
                for c in chars:
                    user32.PostMessageW(target, WM_CHAR, ord(c), 1)
                time.sleep(0.05)
                continue
            codes = [vk] if vk is not None else [user32.VkKeyScanW(ord(c)) & 0xFF for c in chars]
            state = (ctypes.c_ubyte * 256)()
            user32.GetKeyboardState(state)
            for m in mods:
                state[m] = 0x80
            user32.SetKeyboardState(state)
            down, up = (WM_SYSKEYDOWN, WM_SYSKEYUP) if VK_MENU in mods else (WM_KEYDOWN, WM_KEYUP)
            alt_flag = 0x20000000 if VK_MENU in mods else 0
            for m in mods:
                user32.PostMessageW(target, down, m, 1 | alt_flag)
            for code in codes:
                user32.PostMessageW(target, down, code, 1 | alt_flag)
                user32.PostMessageW(target, up, code, 0xC0000001 | alt_flag)
            for m in mods:
                user32.PostMessageW(target, up, m, 0xC0000001 | alt_flag)
            # The app reads the modifier state while it handles the posted keys.
            time.sleep(0.3)
            for m in mods:
                state[m] = 0
            user32.SetKeyboardState(state)
    time.sleep(wait)


# ---------------------------------------------------------------- capture

class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [("biSize", wintypes.DWORD), ("biWidth", wintypes.LONG), ("biHeight", wintypes.LONG),
                ("biPlanes", wintypes.WORD), ("biBitCount", wintypes.WORD), ("biCompression", wintypes.DWORD),
                ("biSizeImage", wintypes.DWORD), ("biXPelsPerMeter", wintypes.LONG),
                ("biYPelsPerMeter", wintypes.LONG), ("biClrUsed", wintypes.DWORD),
                ("biClrImportant", wintypes.DWORD)]


def snapshot(hwnd, flags=PW_RENDERFULLCONTENT):
    """The whole window (GetWindowRect area) rendered by PrintWindow, as a PIL image."""
    left, top, right, bottom = window_rect(hwnd)
    width, height = right - left, bottom - top
    screen = user32.GetDC(None)
    memory = gdi32.CreateCompatibleDC(screen)
    bitmap = gdi32.CreateCompatibleBitmap(screen, width, height)
    old = gdi32.SelectObject(memory, bitmap)
    try:
        if not user32.PrintWindow(hwnd, memory, flags):
            raise ctypes.WinError(ctypes.get_last_error())
        header = BITMAPINFOHEADER(biSize=ctypes.sizeof(BITMAPINFOHEADER), biWidth=width, biHeight=-height,
                                  biPlanes=1, biBitCount=32, biCompression=0)
        pixels = ctypes.create_string_buffer(width * height * 4)
        gdi32.GetDIBits(memory, bitmap, 0, height, pixels, ctypes.byref(header), 0)
        return Image.frombuffer("RGB", (width, height), pixels, "raw", "BGRX", 0, 1)
    finally:
        gdi32.SelectObject(memory, old)
        gdi32.DeleteObject(bitmap)
        gdi32.DeleteDC(memory)
        user32.ReleaseDC(None, screen)


def activate_frame(hwnd):
    """Paints hwnd's title bar and border as active; windows on a hidden desktop otherwise
    look inactive (white title bar, black 1px border)."""
    user32.SendMessageW(hwnd, WM_NCACTIVATE, 1, 0)
    time.sleep(0.2)


# Shell helper windows a process may own; never part of a picture.
# Tooltips are skipped too: they open at the real cursor, which never moves on a hidden desktop.
SKIP_CLASSES = re.compile(r"^(SysShadow|UAC_InputIndicatorOverlayWnd|UAC Input Indicator|IME|MSCTFIME UI)$"
                          r"|tooltips_class32")


def compose(hwnd, margin=(0, 0, 0, 0), include_popups=True, background=(255, 255, 255)):
    """hwnd's visible frame plus margin (left, top, right, bottom). With include_popups,
    every visible window of its process overlapping the area (menus, drop-downs,
    tooltips, dialogs) is drawn over it in z-order. Returns (image, screen origin)."""
    left, top, right, bottom = rect(hwnd)
    ml, mt, mr, mb = margin
    area = (left - ml, top - mt, right + mr, bottom + mb)
    image = Image.new("RGB", (area[2] - area[0], area[3] - area[1]), background)
    layers = [w for w, _, c in reversed(windows(pid_of(hwnd))) if not SKIP_CLASSES.search(c)]
    if not include_popups:
        layers = [hwnd]
    for other in layers:
        wl, wt, wr, wb = window_rect(other)
        if wr <= area[0] or wl >= area[2] or wb <= area[1] or wt >= area[3] or wr - wl <= 0 or wb - wt <= 0:
            continue
        shot = snapshot(other)
        # Keep only the visible frame: a top-level window's invisible resize border renders black.
        vl, vt, vr, vb = rect(other)
        shot = shot.crop((vl - wl, vt - wt, vr - wl, vb - wt))
        image.paste(shot, (vl - area[0], vt - area[1]))
    return image, (area[0], area[1])


def capture(name, hwnd, margin=(0, 0, 0, 0), blur=(), include_popups=True, activate=True, delay=0.4):
    """Saves shots/raw/<name>.png: hwnd's visible frame plus margin (left, top, right,
    bottom), composed with the app's open menus and popups. blur is a list of (x, y, w, h)
    image regions blurred before saving (personal data). activate paints the window's
    title bar as active; turn it off for a window that sits behind an open dialog."""
    if activate:
        activate_frame(hwnd)
    time.sleep(delay)
    image, origin = compose(hwnd, margin, include_popups)
    if max(image.convert("L").getextrema()) < 16:
        sys.exit(f"Capture of {title(hwnd)!r} is black; is the window minimized?")
    for x, y, w, h in blur:
        box = (x, y, x + w, y + h)
        image.paste(image.crop(box).filter(ImageFilter.GaussianBlur(8)), box[:2])
    RAW.mkdir(parents=True, exist_ok=True)
    target = RAW / f"{name}.png"
    image.save(target, optimize=True)
    print(f"{target} {image.width}x{image.height} origin={origin[0]},{origin[1]}")
    return target


# ---------------------------------------------------------------- UI Automation (names, menus)

def _norm(text):
    return (text or "").replace("&", "").strip().rstrip(".").rstrip("…").strip()


def _uia(hwnd):
    from pywinauto import Desktop
    return Desktop(backend="uia").window(handle=hwnd).wrapper_object()


def _matches(element, name, control_type, automation_id):
    info = element.element_info
    return ((name is None or _norm(info.name) == _norm(name))
            and (control_type is None or info.control_type == control_type)
            and (automation_id is None or info.automation_id == automation_id))


def popups_of(hwnd):
    """The process's open menus, drop-downs and tooltips: its untitled top-level windows."""
    return [w for w, t, c in windows(pid_of(hwnd)) if w != hwnd and not t and not SKIP_CLASSES.search(c)]


def element(hwnd, name=None, control_type=None, automation_id=None, index=0, timeout=10, popups=True,
            popups_first=False):
    """A UI Automation element of hwnd by name (its text; & and a trailing ... ignored),
    control type (Button, MenuItem, TabItem, Edit, CheckBox...) and/or automation id (the
    WinForms control Name). With popups, the process's open menus and drop-downs are searched
    too (first, with popups_first). Waits up to timeout seconds."""
    deadline = time.time() + timeout
    while True:
        roots = [hwnd]
        if popups:
            roots = popups_of(hwnd) + roots if popups_first else roots + popups_of(hwnd)
        found = []
        for root in roots:
            try:
                tree = _uia(root)
                found += [e for e in [tree] + tree.descendants() if _matches(e, name, control_type, automation_id)]
            except Exception:
                continue
            if len(found) > index:
                return found[index]
        if time.time() >= deadline:
            sys.exit(f"No element name={name!r} type={control_type!r} id={automation_id!r} in {title(hwnd)!r}")
        time.sleep(0.3)


def element_center(item):
    r = item.rectangle()
    return (r.left + r.right) // 2, (r.top + r.bottom) // 2


def _click_screen(sx, sy, double=False, right=False, move_only=False):
    point = wintypes.POINT(sx, sy)
    target = user32.WindowFromPoint(point)
    if move_only:
        user32.PostMessageW(target, WM_MOUSEMOVE, 0, _lparam(*_client_point(target, sx, sy)))
    elif right:
        _post_mouse(target, sx, sy, WM_RBUTTONDOWN, WM_RBUTTONUP, MK_RBUTTON)
    else:
        _post_mouse(target, sx, sy, WM_LBUTTONDOWN, WM_LBUTTONUP, MK_LBUTTON, double)


def click_element(item, double=False, right=False, wait=0.6):
    """Clicks the middle of a UI Automation element with posted mouse messages."""
    _click_screen(*element_center(item), double=double, right=right)
    time.sleep(wait)


def hover_element(item, wait=1.0):
    _click_screen(*element_center(item), move_only=True)
    time.sleep(wait)


def menu(hwnd, path, leave_open=False, wait=0.8):
    """Opens a menu path such as ["File", "Open..."] by clicking each item in turn.

    The first entry is a menu bar item or a tool bar button with a drop-down (such as
    "Post"; its drop-down is expanded, not clicked). Later entries are items of the open
    drop-down, by name or by 0-based position (int). With leave_open, the last item is only
    highlighted, for a capture of the open menu."""
    for i, name in enumerate(path):
        last = i == len(path) - 1
        if isinstance(name, int):
            item = _popup_items(hwnd)[name]
        else:
            item = element(hwnd, name, control_type="MenuItem" if i else None, popups_first=i > 0)
        if last and leave_open:
            highlight_menu_item(item, wait)
        elif i == 0 and item.element_info.control_type != "MenuItem" and hasattr(item, "expand"):
            item.expand()
            time.sleep(wait)
        else:
            click_element(item, wait=wait)


def highlight_menu_item(item, wait=0.8):
    """Highlights an item of an open drop-down with the Down key, as a hover would.

    Menus ignore posted mouse moves on a hidden desktop: they compare the real cursor
    position, which never moves there."""
    popup = user32.GetAncestor(user32.WindowFromPoint(wintypes.POINT(*element_center(item))), GA_ROOT)
    siblings = [e for e in _uia(popup).descendants()
                if e.element_info.control_type == "MenuItem" and e.is_enabled()]
    target = element_center(item)
    index = next(i for i, e in enumerate(siblings) if element_center(e) == target)
    for _ in range(index + 1):
        user32.PostMessageW(popup, WM_KEYDOWN, VK["DOWN"], 1)
        user32.PostMessageW(popup, WM_KEYUP, VK["DOWN"], 0xC0000001)
        time.sleep(0.1)
    time.sleep(wait)


def _popup_items(hwnd, timeout=10):
    """Menu items of the topmost open drop-down."""
    deadline = time.time() + timeout
    while True:
        for popup in popups_of(hwnd):
            items = [e for e in _uia(popup).descendants() if e.element_info.control_type == "MenuItem"]
            if items:
                return items
        if time.time() >= deadline:
            sys.exit(f"No open menu over {title(hwnd)!r}")
        time.sleep(0.3)


def dump(hwnd, popups=True):
    """Prints the UI Automation tree of hwnd (and its open popups): control type, name,
    automation id and window-relative rectangle, for writing flow selectors."""
    left, top, _, _ = rect(hwnd)
    roots = [hwnd] + (popups_of(hwnd) if popups else [])
    for root in roots:
        print(f"-- {title(root)!r} ({class_name(root)})")
        tree = _uia(root)
        for item in [tree] + tree.descendants():
            info = item.element_info
            r = info.rectangle
            if r.right <= r.left:
                continue
            print(f"  {info.control_type:<12} name={info.name!r:<32} id={info.automation_id!r:<28} "
                  f"at=[{r.left - left}, {r.top - top}, {r.right - r.left}, {r.bottom - r.top}]")
