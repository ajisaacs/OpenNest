# Desktop help

User guides live in [`help/`](../help/README.md): Markdown pages plus annotated
screenshots, built with MkDocs into offline HTML. They were merged from the archived
`ajisaacs/opennest-help` repository with its history.

## In the app

- **Help > OpenNest Help** opens the home topic; **Help > Your First Nest** opens the
  tutorial. Help has no hotkey: F1 belongs to the Clone tool, where it sets the part in
  place.
- Support Bed links its topic in place of inline explanation, through
  `HelpTopics.Show(this, HelpTopics.SupportGrid)`.
- `HelpForm` is a single WebView2 window on its own STA thread, so modal dialogs never
  disable it. It serves the help folder from the private virtual host
  `https://help.opennest.local/`; off-site links open in the default browser. WebView2
  data goes to `%LOCALAPPDATA%\OpenNest\WebView2`.
- The help folder is `Help\` beside `OpenNest.exe`. Set `OPENNEST_HELP_DIR` to a
  `help\site\` build to show other pages. Without either, the menu explains that help is
  not installed.
- A Windows `dotnet build` of `OpenNest.csproj` runs `python help/tools/build.py` when the
  pages, shots or markup change (`pip install -r help/requirements.txt` once) and copies
  `help\site\` to the build output's `Help\`. A failed help build only warns. CI
  (`CI=true`) skips it; pass `-p:InstallHelp=false` to skip it. It never reaches
  `dotnet publish` output.

## Topic IDs

`HelpTopics` constants are IDs, not file names. `help/docs/topics.json` maps each ID to a
page or `page.html#anchor`, and the help build fails if a mapped page is missing. An
unknown ID falls back to the home page. Add the ID to `topics.json` with any new
constant (`HelpTopicsTests` fails on an unmapped one), and never rename an existing ID.

## Packaging

`scripts/Install-Help.ps1` builds `help/` and copies its site into the package's `Help\`
folder; both `Publish-Windows.ps1` and `Deploy-OpenNest.ps1` call it, and
`Publish-Windows.ps1` records the help commit in `build-info.json`. Pass `-HelpDirectory <site folder>` to either
script to package an already built site instead. The release workflows install the help
build's Python packages first; the Help workflow builds the site on every change under
`help/`, so a broken link or unmapped topic fails before packaging.

When a UI change alters a documented screen or workflow, update or recapture the
affected pages in `help/` in the same change (its README covers capture and markup).
