# Releases

A release turns [drawing sets](drawing-sets.md) and
[library drawings](drawing-library.md) into nests, ready to cut. OpenNest groups the
parts by material and makes one nest per material. Where a **Draft** nest of that
material is waiting, the parts go into it instead of a new nest. Every release is
recorded, so you can see what it made and undo it.

Releases need Database mode and the [nest server](nest-server.md).

## Build a release {#release-panel}

The release panel is on the right of the **Library** and **Sets** tabs in
**File > Drawing Sets...**.

- **Add a set:** double-click it on the **Sets** tab, or select it and click
  **Add to Release**. Each double-click adds one to its **Qty**.
- **Add a drawing on its own:** double-click it on the **Library** tab. It's added at
  the **Quantity** under the preview.

![Release panel with two sets and a drawing, merging into two drafts](images/release-panel.png)

1. **What's in the release.** The heading sums it up. Click a **Qty** to change it:
   how many of a set (**sets**), or pieces (**pcs**) of a drawing. **✕** removes a line.
2. **Customer** is filled in when every line has the same customer. **Notes** are
   saved with the release.
3. **Nests it will make.** One row per material, with how many parts it gets and
   **What happens**:
    - **merges into** a Draft nest of the same material, grade and thickness. The
      whole draft is nested again with the new parts.
    - **new Draft nest** when no draft matches.

    When several drafts match, the newest is chosen. Pick another, or
    **New Draft nest**, in the **Nest** list. Untick a row to leave that material out.

4. **Nest after release** runs Auto Nest on every nest the release makes or changes,
   on [MaterialLedger stock](#ledger-stock) first, then on the
   [machine's plate sizes](#plate-sizes). Untick it to make the nests without
   sheets and nest them yourself later.
5. **Make Nests** makes the release. The number is how many nests it will make or
   change.

In this first release no drafts were waiting yet, so each material gets a new Draft
nest:

![Release panel making two new Draft nests](images/release-new-nests.png)

1. Two of one set.
2. Each row says **new Draft nest**.
3. **Make Nests (2)** makes both.

### When a draft is open {#draft-open}

A draft open in a tab of the main window might have changes that aren't saved yet,
so the release won't merge into it:

![Release panel waiting because the drafts are open in tabs](images/release-draft-open.png)

1. **What happens** names the open nest. Save and close its tab, or choose
   **New Draft nest** for that row.
2. **Make Nests** is greyed out until no row is waiting. The panel checks again when
   you come back to the window.

Rows that are refused say why, for example two drawings with the same name, or a
drawing with no material or thickness. Select the row and click **Fix Drawings...**
to [edit the drawings](drawing-library.md#edit-drawing).

## Make the nests {#make-nests}

Click **Make Nests**. With **Nest after release** ticked:

1. The main window comes forward. Each nest opens in its own tab and Auto Nest runs
   on it, one at a time, with the usual progress window. A nest that uses ledger stock
   can show two runs: one on the ledger's sheets, then one on the
   [machine's plate sizes](#plate-sizes) for what's left.
2. When all of them are done, OpenNest saves them to the server and records the
   release.
3. Each row in **Nests it will make** shows what happened: **Created** or
   **Merged into** with the nest name, or why it failed.

### Pick a layout while it nests {#pick-layout}

The progress window shows the best layouts found so far as cards, as Auto Nest does.

- To go on with one, click its card and click **Use This Layout**, or double-click the
  card. That nest's search stops there and the release goes on to the next nest.
- When a search finishes with more than one layout, the window says **Search finished.
  Using the best layout in 5 s; pick a layout to choose.** and counts down, then goes on
  with the layout marked **Best**. Leave it alone to let the release run by itself.
- Clicking a card stops the countdown, and the window waits for **Use This Layout** or
  **Discard**. **Discard** stops the release, as **Stop** does.

**Stop**, in the progress window or the panel, stops the whole release before
anything is saved. Once saving has started it stops between nests, never halfway
through one.

New nests get the next nest number, the release's material and customer, and the
**Draft** status. Change the status in **Nest > Edit** when the nest is ready to cut.

### Stock from MaterialLedger {#ledger-stock}

When the PC is set up for [MaterialLedger](auto-nest.md#materialledger), each nest is
nested first on the free sheets and drops of its material, grade and thickness that
**Load from ledger** in Auto Nest would offer, substitutes included. Whatever doesn't
fit goes on the [machine's plate sizes](#plate-sizes).

- Stock already coded on another open nest on the server isn't offered, and neither is
  stock an earlier nest of the same release took.
- Each sheet cut from ledger stock remembers its item code, as it does after Auto Nest;
  point at the plate in the **Plates** list to see it.
- The nest's row says how many sheets came from MaterialLedger, or, after
  **MaterialLedger not used:**, why not: for example, the ledger can't be reached, has
  no mapping for the material, or has no free stock of it.
- **Nothing is reserved.** Hold the sheets in MaterialLedger before cutting.

### Sheet sizes from the machine {#plate-sizes}

With **Nest after release** ticked, parts that aren't on ledger stock are nested on the
sheet sizes listed for the nest's material, grade and thickness on the **Plate Sizes**
tab in **Tools > Machine Configuration**, for the nest's machine. Auto Nest chooses
among them, and the nest keeps them as its sheet sizes (a merged draft's own list is
replaced). If the machine lists no sizes for that thickness, the nest's default sheet
is used, as set on the **Defaults** tab of **Nest > Edit**, along with any sheet sizes
saved with the nest.

## See and undo past releases {#releases-tab}

The **Releases** tab lists every release, newest first. **File > Releases...** opens
the window straight on it.

![Releases tab with a release selected and its nests listed](images/releases-tab.png)

1. **Releases.** When, who, what was released, how many nests and how many are cut
   so far, and the notes.
2. **Nests of the release.** Each nest's material, whether the release **Created** it
   or **Merged** into it, and its current status.
3. **Undo Release...** deletes the nests the release created and puts back the drafts
   it merged into. Deleted nests can still be recovered from **Deleted nests...** in
   **File > Open**.

**New Release**, beside it, goes back to the **Sets** tab to start the next release.

If a nest was changed after the release, OpenNest lists it and offers to undo the
rest, leaving that nest as it is. Undo releases that share a nest newest first.

To see only the releases of one set, select it on the **Sets** tab and choose
**More > Releases...**. For a drawing released on its own, right-click it on the
**Library** tab and choose **Releases...**. **Clear Filter** shows every release again.

**Nest > Edit** shows which release made or last merged into the open nest.
