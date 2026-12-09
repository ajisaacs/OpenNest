"""Recapture help screenshots from the flow files in shots/flows/ (Windows only).

Each shots/flows/<flow>.yaml starts OpenNest, drives it and saves captures to
shots/raw/<name>.png; afterwards the manifests using those captures are rendered. The run
happens on a hidden desktop (scripts/Run-Hidden.ps1) with a private copy of your OpenNest
settings, so nothing shows on screen and %APPDATA%\\OpenNest is never changed. Step
reference: help/README.md, "Flow files".

Usage:
    python tools/run_flows.py                  # every flow
    python tools/run_flows.py first-nest       # some flows
    python tools/run_flows.py --list           # flows and the captures they make
    python tools/run_flows.py --check          # captures without manifests and the reverse
"""

import argparse
import json
import re
import subprocess
import sys
import time
from pathlib import Path

import yaml

TOOLS = Path(__file__).resolve().parent
HELP = TOOLS.parent
REPO = HELP.parent
FLOWS = HELP / "shots" / "flows"
SHOTS = HELP / "shots"
DEFAULT_SERVER = "http://127.0.0.1:8095"

sys.path.insert(0, str(TOOLS))
import hidden  # noqa: E402

# Fields each step accepts; "window" is a title regex, an alias from wait_window's "as",
# or "main" (the default).
SELECTORS = {"button", "control", "id", "type", "index", "menu", "at", "tab"}
STEPS = {
    "launch": {"mode", "server", "nest", "size", "settings", "files", "exe"},
    "wait_window": {"title", "timeout", "as"},
    "wait": {"seconds", "window", "element", "gone", "timeout"},
    "click": SELECTORS | {"window", "double", "right", "wait"},
    "hover": SELECTORS | {"window", "wait"},
    "menu": {"window", "path", "leave_open", "wait"},
    "select_tab": {"window", "tab", "wait"},
    "keys": {"window", "text", "control", "id", "type", "index", "wait"},
    "set_text": {"window", "text", "control", "id", "type", "index", "edit", "wait"},
    "move_window": {"window", "x", "y", "width", "height"},
    "close_window": {"window"},
    "capture": {"name", "window", "margin", "blur", "include_popups", "activate", "delay"},
    "branch": {"cases", "timeout"},
    "dump": {"window", "popups"},
}
# A bare value stands for this field: "wait: 2", "keys: ^a", "capture: first-nest-empty".
SHORTHAND = {"wait": "seconds", "wait_window": "title", "keys": "text", "capture": "name", "menu": "path",
             "select_tab": "tab", "close_window": "window", "launch": "mode", "dump": "window"}


class FlowError(Exception):
    pass


def expand(text):
    """{repo} and {help} in typed text become those folders' full paths."""
    return str(text).replace("{repo}", str(REPO)).replace("{help}", str(HELP))


def flow_files(names=None):
    files = sorted(FLOWS.glob("*.yaml"))
    # A path to a .yaml file elsewhere runs that file (scratch flows while writing one).
    extra = [Path(n).resolve() for n in names or [] if n.endswith(".yaml") and Path(n).is_file()]
    names = [n for n in names or [] if not (n.endswith(".yaml") and Path(n).is_file())]
    if extra and not names:
        return extra
    if names:
        wanted = {n.removesuffix(".yaml") for n in names}
        missing = wanted - {f.stem for f in files}
        if missing:
            raise FlowError(f"No flow file for: {', '.join(sorted(missing))} (in {FLOWS})")
        files = [f for f in files if f.stem in wanted]
    return files + extra


def normalize(step, where):
    if not isinstance(step, dict) or len(step) != 1:
        raise FlowError(f"{where}: a step is one 'type: fields' mapping, got {step!r}")
    kind, fields = next(iter(step.items()))
    if kind not in STEPS:
        raise FlowError(f"{where}: unknown step {kind!r}; steps are {', '.join(STEPS)}")
    if fields is None:
        fields = {}
    if not isinstance(fields, dict):
        if kind not in SHORTHAND:
            raise FlowError(f"{where}: {kind} needs fields")
        fields = {SHORTHAND[kind]: fields}
    unknown = set(fields) - STEPS[kind]
    if unknown:
        raise FlowError(f"{where}: {kind} has no field(s) {', '.join(sorted(unknown))}; "
                        f"it takes {', '.join(sorted(STEPS[kind]))}")
    if kind == "branch":
        for i, case in enumerate(fields.get("cases") or []):
            if set(case) - {"window", "steps"} or "window" not in case:
                raise FlowError(f"{where}: each branch case has 'window' (title regex) and 'steps'")
            case["steps"] = [normalize(s, f"{where} case {i + 1} step {j + 1}")
                             for j, s in enumerate(case.get("steps") or [])]
    return kind, fields


def load(path):
    try:
        data = yaml.safe_load(path.read_text(encoding="utf-8")) or {}
    except yaml.YAMLError as error:
        raise FlowError(f"{path.name}: {error}") from None
    if set(data) - {"description", "steps"}:
        raise FlowError(f"{path.name}: top-level keys are 'description' and 'steps'")
    steps = [normalize(s, f"{path.name} step {i + 1}") for i, s in enumerate(data.get("steps") or [])]
    if not steps or steps[0][0] != "launch":
        raise FlowError(f"{path.name}: the first step must be launch")
    return steps


def captures(steps):
    names = []
    for kind, fields in steps:
        if kind == "capture":
            names.append(fields["name"])
        elif kind == "branch":
            for case in fields["cases"]:
                names += captures(case["steps"])
    return names


def manifests_by_source():
    """{raw capture name: [manifest names]}"""
    found = {}
    for manifest in sorted(SHOTS.glob("*.json")):
        source = json.loads(manifest.read_text(encoding="utf-8")).get("source", "")
        found.setdefault(Path(source).stem, []).append(manifest.stem)
    return found


# ---------------------------------------------------------------- running

class Runner:
    def __init__(self, exe):
        self.exe = exe
        self.app = None
        self.aliases = {}
        self.captured = []

    def win(self, ref, timeout=30):
        if ref in (None, "main"):
            if not self.app:
                raise FlowError("no app yet: the flow must start with launch")
            return self.app.main
        if ref in self.aliases:
            return self.aliases[ref]
        return hidden.window(ref, self.app.pid, timeout=timeout)

    def find(self, hwnd, f):
        """The selected UI element: (kind, value) where kind is 'element' or 'hwnd'."""
        if "button" in f:
            return hidden.control(hwnd, f["button"], cls=r"(?i)button", index=f.get("index", 0))
        if "edit" in f:
            return hidden.control(hwnd, cls=r"(?i)edit", index=f["edit"])
        if any(k in f for k in ("control", "id", "type", "tab")):
            name = f.get("control", f.get("tab"))
            kind = f.get("type", "TabItem" if "tab" in f else None)
            return hidden.element(hwnd, name, kind, f.get("id"), index=f.get("index", 0))
        return None

    def point_at(self, hwnd, f, action):
        target = self.find(hwnd, f)
        double, right = f.get("double", False), f.get("right", False)
        wait = f.get("wait", 0.6 if action == "click" else 1.0)
        if "menu" in f:
            hidden.menu(hwnd, f["menu"], leave_open=action == "hover", wait=wait)
        elif target is None:
            if "at" not in f:
                raise FlowError(f"{action} needs button, control, id, type, tab, menu or at")
            x, y = f["at"]
            if action == "hover":
                hidden.hover(hwnd, x, y, wait=wait)
            else:
                hidden.click(hwnd, x, y, double=double, right=right, wait=wait)
        elif isinstance(target, int):
            if action == "hover":
                l, t, r, b = hidden.window_rect(target)
                hidden._click_screen((l + r) // 2, (t + b) // 2, move_only=True)
                time.sleep(wait)
            else:
                hidden.click_control(target, double=double, wait=wait)
        elif action == "hover":
            hidden.hover_element(target, wait=wait)
        else:
            hidden.click_element(target, double=double, right=right, wait=wait)

    def text_target(self, hwnd, f):
        target = self.find(hwnd, f)
        if target is None:
            return None
        if isinstance(target, int):
            return target
        handle = target.element_info.handle
        if not handle:
            raise FlowError("that element has no window handle; select it by id or use keys")
        return handle

    def text_step(self, kind, f):
        hwnd = self.win(f.get("window"))
        target = self.text_target(hwnd, f)
        if kind == "keys":
            if target:
                hidden.focus(target)
            hidden.keys(hwnd, f["text"], wait=f.get("wait", 0.4))
        else:
            hidden.set_text(target or hidden.focused(hwnd), f["text"], wait=f.get("wait", 0.3))

    def step(self, kind, f):
        if kind == "launch":
            mode = f.get("mode", "file")
            if mode not in ("file", "database"):
                raise FlowError("launch mode is file or database")
            server = f.get("server", DEFAULT_SERVER) if mode == "database" else None
            width, height = f.get("size", (1280, 820))
            nest = f.get("nest")
            if nest:
                nest = (REPO / nest).resolve()
                if not nest.is_file():
                    raise FlowError(f"start nest {nest} not found")
            files = {}
            for name, source in (f.get("files") or {}).items():
                path = (REPO / source).resolve()
                if not path.is_file():
                    raise FlowError(f"settings file {path} not found")
                files[name] = path
            if self.app:
                self.app.close()
            self.app = hidden.launch(f.get("exe") or self.exe, server_url=server, settings=f.get("settings"),
                                     width=width, height=height, nest=nest, files=files)
            self.aliases = {}
        elif kind == "wait_window":
            hwnd = hidden.window(f["title"], self.app.pid, timeout=f.get("timeout", 30))
            if "as" in f:
                self.aliases[f["as"]] = hwnd
        elif kind == "wait":
            if "seconds" in f:
                time.sleep(float(f["seconds"]))
            if "window" in f and "element" not in f:
                self.win(f["window"], timeout=f.get("timeout", 30))
            if "element" in f:
                hidden.element(self.win(f.get("window")), f["element"], timeout=f.get("timeout", 30))
            if "gone" in f:
                deadline = time.time() + f.get("timeout", 30)
                rx = re.compile(f["gone"])
                while any(rx.search(t) for _, t, _ in hidden.windows(self.app.pid)):
                    if time.time() > deadline:
                        raise FlowError(f"window {f['gone']!r} still open")
                    time.sleep(0.25)
        elif kind in ("click", "hover"):
            self.point_at(self.win(f.get("window")), f, kind)
        elif kind == "select_tab":
            self.point_at(self.win(f.get("window")), {"tab": f["tab"], "wait": f.get("wait", 0.6)}, "click")
        elif kind == "menu":
            hidden.menu(self.win(f.get("window")), f["path"], leave_open=f.get("leave_open", True),
                        wait=f.get("wait", 0.8))
        elif kind in ("keys", "set_text"):
            f = dict(f, text=expand(f["text"]))
            self.text_step(kind, f)
        elif kind == "move_window":
            hidden.move(self.win(f.get("window")), f.get("x", 40), f.get("y", 40), f["width"], f["height"])
        elif kind == "close_window":
            hidden.close(self.win(f.get("window")))
        elif kind == "capture":
            hidden.capture(f["name"], self.win(f.get("window")), margin=tuple(f.get("margin", (0, 0, 0, 0))),
                           blur=[tuple(b) for b in f.get("blur", [])], include_popups=f.get("include_popups", True),
                           activate=f.get("activate", True), delay=f.get("delay", 0.4))
            self.captured.append(f["name"])
        elif kind == "dump":
            hidden.dump(self.win(f.get("window")), popups=f.get("popups", True))
        elif kind == "branch":
            deadline = time.time() + f.get("timeout", 30)
            while True:
                titles = [t for _, t, _ in hidden.windows(self.app.pid)]
                case = next((c for c in f["cases"] if any(re.search(c["window"], t) for t in titles)), None)
                if case:
                    break
                if time.time() > deadline:
                    raise FlowError(f"none of {[c['window'] for c in f['cases']]} appeared; windows: {titles}")
                time.sleep(0.25)
            for sub in case["steps"]:
                self.step(*sub)

    def run(self, path, steps):
        print(f"== {path.stem}")
        try:
            for i, (kind, fields) in enumerate(steps, 1):
                print(f"  {i}. {kind} {fields if fields else ''}")
                self.step(kind, fields)
        finally:
            if self.app:
                self.app.close()
                self.app = None


def check(files):
    by_source = manifests_by_source()
    produced, problems = {}, []
    for path in files:
        for name in captures(load(path)):
            produced.setdefault(name, path.stem)
            # Scratch flows (outside shots/flows) may capture names no manifest uses yet.
            if name not in by_source and path.parent == FLOWS:
                problems.append(f"{path.name}: capture {name!r} has no manifest using raw/{name}.png")
    return produced, by_source, problems


def main():
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", errors="replace")
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("flows", nargs="*", help="flow names (default: all)")
    parser.add_argument("--list", action="store_true", help="list flows and their captures")
    parser.add_argument("--check", action="store_true",
                        help="report captures without a manifest and manifests no flow produces")
    parser.add_argument("--exe", help="OpenNest.exe (default: $OPENNEST_EXE or this checkout's Release build)")
    parser.add_argument("--no-render", action="store_true", help="don't render the manifests afterwards")
    parser.add_argument("--timeout", type=int, default=30, help="minutes before the hidden run is stopped")
    args = parser.parse_args()

    try:
        files = flow_files(args.flows)
        if args.list:
            for path in files:
                print(f"{path.stem}: {', '.join(captures(load(path)))}")
            return 0
        produced, by_source, problems = check(files)
        if args.check:
            if not args.flows:
                problems += [f"manifest {m}.json uses raw/{source}.png, which no flow captures"
                             for source, ms in by_source.items() if source not in produced for m in ms]
            print("\n".join(problems) or "Every capture has a manifest and every manifest a flow.")
            return 1 if problems else 0
        if problems:
            raise FlowError("\n".join(problems))
    except FlowError as error:
        print(error, file=sys.stderr)
        return 2

    if hidden.desktop_name().lower() == "default" and not hidden.os.environ.get("OPENNEST_CAPTURE_VISIBLE"):
        # Start again on a hidden desktop; everything below runs there.
        runner = REPO / "scripts" / "Run-Hidden.ps1"
        command = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(runner),
                   "-HiddenTimeoutMinutes", str(args.timeout), sys.executable, str(Path(__file__).resolve()),
                   *args.flows]
        if args.exe:
            command += ["--exe", args.exe]
        if args.no_render:
            command.append("--no-render")
        return subprocess.call(command)

    runner = Runner(args.exe)
    failed = []
    for path in files:
        try:
            runner.run(path, load(path))
        except (FlowError, SystemExit) as error:
            print(f"FAILED {path.stem}: {error}", file=sys.stderr)
            failed.append(path.stem)
    if runner.captured and not args.no_render:
        names = sorted({m for c in runner.captured for m in by_source.get(c, [])})
        subprocess.run([sys.executable, str(TOOLS / "render_shots.py"), *names], check=False)
    if failed:
        print(f"Failed flows: {', '.join(failed)}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
