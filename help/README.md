# OpenNest Help

User guides for [OpenNest](https://github.com/ajisaacs/OpenNest), written in Markdown
and built with MkDocs Material into plain HTML. OpenNest ships the built site in its
`Help` folder and shows it in a WebView2 window (Help menu). Commands below run from this
`help/` folder.

## Layout

| Path | What it is |
| --- | --- |
| `docs/*.md` | Pages. Add new ones to `nav` in `mkdocs.yml`. |
| `docs/topics.json` | Stable topic IDs the app opens. Never rename or remove an ID. |
| `shots/raw/*.png` | Unedited captures of the app (committed). |
| `shots/*.json` | Markup for each published image: crop, boxes, numbered callouts, arrows, labels, masks. |
| `docs/images/` | Generated from `shots/` by the build; not committed. |
| `samples/*.dxf` | Parts used by the tutorials (`tools/make_samples.py`). |
| `tools/` | Build, capture, markup and tutorial replay scripts. |
| `tools/seed/` | Made-up data and loaders for the throwaway screenshot server. |

## Build

```sh
pip install -r requirements.txt
python tools/build.py           # site/ (strict: broken links fail the build)
python tools/build.py --serve   # live preview at http://127.0.0.1:8000
python tools/build.py --zip     # also dist/opennest-help.zip
```

A Windows `dotnet build` of the app builds this site when its pages, shots or markup
change and copies it to the app's `Help` folder; to preview pages in an app built
elsewhere, set `OPENNEST_HELP_DIR` to this folder's `site`.

## Screenshots

Captures are scripted: each `shots/flows/<flow>.yaml` starts OpenNest, drives it and
saves `shots/raw/<name>.png`, one flow per group of shots that share state (a tutorial's
steps run in order). Needs Windows, `pip install pywinauto pyyaml` and a Release build
(`dotnet build src/OpenNest/OpenNest.csproj -c Release`, or pass `--exe`).

```sh
python tools/run_flows.py               # every flow, then renders their manifests
python tools/run_flows.py first-nest    # some flows
python tools/run_flows.py --list        # flows and their captures
python tools/run_flows.py --check       # captures without manifests, and the reverse
python tools/run_flows.py scratch.yaml  # a flow file anywhere (no manifest needed)
```

The run happens on a hidden desktop (`../scripts/Run-Hidden.ps1`), so nothing appears on
screen or takes focus, and several runs can go at once. Each launch gets a private copy of
your `%APPDATA%\OpenNest` (machines, cutting settings, defaults) through
`OPENNEST_APPDATA`, set to File storage mode with a new empty nest at startup; your own
settings are never changed. Windows are captured with PrintWindow, so a capture shows the
window's own pixels plus the app's open menus and drop-downs over it, never other apps.
The display is 96 DPI and the main window 1280×820 at 40,40.

Every capture name must be the `source` of a manifest in `shots/<name>.json`: mark the
image up there in raw-capture pixel coordinates (see `tools/render_shots.py`). Blur
anything personal or customer-specific with the capture's `blur` or a manifest `mask`.

### Flow files

```yaml
description: What the flow shows and which page uses it.
steps:
  - launch: {nest: test-data/help-tutorial/first-nest.nest}
  - menu: {path: [Nest, Machine]}          # left open, last item highlighted
  - capture: {name: nest-machine-menu, margin: [0, 0, 0, 300]}
```

A step is `type: {fields}`; a bare value fills the field marked *. `window` is a title
regex, a name given by `wait_window`'s `as`, or `main` (the default). Selectors, best
first: `id` (the control's automation id, the WinForms control name), `control` (its text
or accessible name; `&` and a trailing `...` ignored) with optional `type` (Button,
MenuItem, TabItem, CheckBox, Edit...) and `index`, `button` (button text), and last `at:
[x, y]`, pixels from the window's top-left as in its capture. Add a `dump` step to print a
window's elements with their ids, names and positions.

| Step | Fields |
| --- | --- |
| `launch` | `mode`* (`file` or `database`), `server` (database; default `http://127.0.0.1:8095`, this PC only), `nest` (a `.nest` under the repository, opened instead of a new nest), `size` (`[1280, 820]`), `settings` (user-settings values), `files` (settings-folder names mapped to repository files copied over them, such as made-up shop rates), `exe` |
| `wait_window` | `title`* (regex), `timeout` (30 s), `as` |
| `wait` | `seconds`*, `window` (until it opens), `element` (until it shows in `window`), `gone` (until a title regex closes), `timeout` |
| `click` | a selector, `menu: [path]` (clicks the last item), `double`, `right`, `wait`, `window` |
| `hover` | as `click`; moves the mouse without clicking |
| `menu` | `path`* such as `[File, Open...]`, `leave_open` (default true: highlights the last item for a capture; false clicks it), `wait`, `window`. The first entry is a menu bar item or a tool bar drop-down (`Post`); later entries are names or 0-based positions |
| `select_tab` | `tab`*, `window` |
| `keys` | `text`* (`^a` Ctrl+A, `+` Shift, `%` Alt, `{TAB}`, `{ENTER}`, `{DOWN}`...), a selector to focus first, `window` |
| `set_text` | `text`, a selector or `edit: <n>` (nth edit box), `window`; `{repo}` and `{help}` become those folders |
| `move_window` | `x`, `y`, `width`, `height`, `window` |
| `close_window` | `window`* |
| `capture` | `name`*, `window`, `margin` (`[left, top, right, bottom]`, e.g. room below for a menu), `blur` (`[[x, y, w, h], ...]`), `include_popups` (true), `activate` (true; false for a window behind a dialog), `delay` |
| `branch` | `cases: [{window: regex, steps: [...]}]`, `timeout`: runs the steps of whichever window opens first |
| `dump` | `window`*, `popups` |

Prefer a short flow starting from a saved nest (`help/samples/` or `test-data/`) over a
long replay. Limits of a hidden desktop: tooltips never show (they follow the real
cursor), menus highlight items with the keyboard rather than the mouse, windows sized
from the screen's working area come out larger (there is no taskbar), and drags that
check the real mouse buttons don't work. `tools/launch-app.ps1 -Exe <OpenNest.exe>` starts
the same isolated app on your own desktop for looking around.

### Database-mode screens

The Drawing Library, drawing sets, releases and **File > Open** pictures need a nest
server. Never capture them against a real or shared test server: customer names, job
numbers and notes show in nearly every column. Use a throwaway server on this PC filled
with made-up parts, customers and sets (`tools/seed/catalog.py`). Don't invent people:
saved-by and made-by are `SAVED_BY` in that file, the initials of whoever takes the
captures.

Needs the .NET 8 SDK and `pip install ezdxf`.

1. `tools/seed-server.ps1 -Reset` builds this checkout's OpenNest.Server, runs it at
   `http://127.0.0.1:8095` with a new, empty database in `.seed/` (ignored), and adds 24
   library drawings, 6 sets and the material list. It also measures each drawing's size
   and holes, which the server's worker would do (the seed server runs no worker).
2. `python tools/run_flows.py library sets releases`. These flows start with
   `launch: database`, which connects to that server (any server that isn't on this PC
   is refused), and answer **No** when OpenNest offers to upload its settings to it.
   `releases` makes two releases in one session, the second while the first one's drafts
   are still open in tabs. It makes nests, so run it once per reset; the library and
   sets pictures don't change with it. Run `update-drawings` after them: it saves new
   revisions of two library drawings, so run it once per reset too.
3. `python tools/seed/copy_nests.py http://127.0.0.1:8095 .seed/catalog.json` adds six
   saved nests in every status by copying the drafts' layouts, for **File > Open**.
4. `python tools/run_flows.py nest-server`.
5. `tools/seed-server.ps1 -Stop`.

To capture again, start over at step 1: the releases and nest numbers depend on a fresh
server.

`tools/seed/Seeder` refuses a server that already has library drawings, and
`copy_nests.py` refuses one that isn't on this PC.

## Releases

Help has no releases of its own: the app's packaging scripts build this folder and ship
it with the app (`build-info.json` records the help commit). Commit page changes with the
app change they describe, so the shipped help never describes unreleased behavior.
