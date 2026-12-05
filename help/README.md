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

Captures come from a running OpenNest on Windows at 100% display scaling.

1. Start the app with `tools/launch-app.ps1 -Exe <path to OpenNest.exe>`. It sizes the
   window to 1280×820 and starts the app in File storage mode, so captures never take
   nest numbers from the shared nest server. Your storage setting is restored as soon
   as the app has started.
2. Replay a tutorial with `python tools/flows/first_nest.py` (it recaptures every step),
   or capture one window with `python tools/capture.py <name> --title "<window regex>"`.
   `capture.py --list` shows window titles.
3. Mark up the image in `shots/<name>.json` using raw-capture pixel coordinates (see
   `tools/render_shots.py`), then run `python tools/render_shots.py <name>` and check the
   result in `docs/images/`.

Blur anything personal or customer-specific with a `mask` annotation before committing a
raw capture.

### Database-mode screens

The Drawing Library, drawing sets, releases and **File > Open** pictures need a nest
server. Never capture them against a real or shared test server: customer names, job
numbers and notes show in nearly every column. Use a throwaway server on this PC filled
with made-up parts, customers and sets (`tools/seed/catalog.py`). Don't invent people:
saved-by and made-by are `SAVED_BY` in that file, the initials of whoever takes the
captures.

Needs the .NET 8 SDK and `pip install ezdxf`.

1. `tools/seed-server.ps1` builds this checkout's OpenNest.Server, runs it
   at `http://127.0.0.1:8095` with its own database in `.seed/` (ignored), and adds 24
   library drawings, 6 sets and the material list. `-Reset` starts it empty again.
2. `tools/launch-app.ps1 -Exe <OpenNest.exe> -ServerUrl http://127.0.0.1:8095` starts the
   app in Database mode against it. It refuses any server that isn't on this PC.
3. Make two releases in **File > Drawing Sets...** (find each set with **Search**):
    - **Utility trailer fender kit**, double-clicked twice (×2). Capture
      `release-new-nests`, then **Make Nests**.
    - With the two new drafts still open in tabs: **Tongue jack mount**, **Dock cleat
      backing** twice, and **Test Square 1 in** from the **Library** tab. Capture
      `release-draft-open`. Close the draft tabs, type the notes
      "Week 44 trailer and dock orders", capture `release-panel`, then **Make Nests**.
4. `python tools/seed/copy_nests.py http://127.0.0.1:8095 .seed/catalog.json` adds six
   saved nests in every status by copying the drafts' layouts, for **File > Open**.
5. Capture the other screens, then `tools/seed-server.ps1 -Stop`.

`tools/seed/Seeder` refuses a server that already has library drawings, and
`copy_nests.py` refuses one that isn't on this PC.

## Releases

Help has no releases of its own: the app's packaging scripts build this folder and ship
it with the app (`build-info.json` records the help commit). Commit page changes with the
app change they describe, so the shipped help never describes unreleased behavior.
