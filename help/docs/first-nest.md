# Your first nest

This guide walks through a whole job: four parts, 72 pieces in total, nested on one
60 × 120 sheet and posted for the laser. The numbered markers on each picture match the
numbered steps under it.

## The main window {#main-window}

![OpenNest main window with its areas numbered](images/main-window.png)

1. **Menu bar.** Every command lives here. **Help** opens this guide.
2. **Toolbar.** Shortcuts for common jobs:
    - **New**, **Open**, **Save** and **Save As**
    - The nesting **Engine**, **Auto Nest** and **Remnants**
    - **Sheet Cut-Off**, **Trim/Extend Cut-Off**, **Sequence by Path**, **Plan Cutting**
      and **Simulate Cutting**
    - **Post**
3. **Drawings and Plates tabs.** **Drawings** lists the parts in this nest and how many
   are nested; a number in brackets first, such as **[12]**, is how many are on the plate
   you're looking at. **Plates** lists the sheets. **Progress**, under both tabs, tracks
   the job: how much is nested, planned and posted. A red step needs redoing: a plate
   changed after it was planned or posted. Hover a step for the details.
4. **Plate view.** The current sheet, drawn to scale, with rulers along the left and
   bottom edges. Scroll to zoom. Use the arrows above it to move between plates.
5. **Status bar.** The cursor position, the nest's machine and material, the
   plate's utilization (how much of the sheet is used by parts) and the
   [layout check](validate.md#overlap-check).

OpenNest opens a new, empty nest when it starts. Its name is in the
title bar. To start another, use **File > New** (++ctrl+n++).

A **\*** after the name means the nest has changes you haven't saved. Closing it, or
OpenNest, then asks whether to save them: **Yes** saves, **No** throws the changes
away, and **Cancel** keeps the nest open.

## Open a recent nest {#recent-nests}

Press ++r++, or choose **File > Recent Nests...**, to see the nests you opened or saved
lately, newest first. Each shows a picture of its first plate with parts, and its name.
Click a nest to see where it is saved and when you last used it. Double-click it, or press
++enter++, to open it. If it is already open, OpenNest shows its tab.

- **Browse...** opens the usual **Open** window instead.
- Right-click a nest and choose **Remove from List**, or press ++delete++, to take it off
  the list. The nest itself isn't deleted.
- OpenNest keeps the last 30 nests used on this PC. Nests on the
  [nest server](nest-server.md) are listed only while this PC uses that server.
- The picture is from the last time you opened or saved the nest on this PC.

++r++ does nothing while you type in a text or number box or pick from a list. Click the
plate first.

## Undo a change {#undo}

**Edit > Undo** (++ctrl+z++) takes back the last change to the nest, and **Edit > Redo**
(++ctrl+y++ or ++ctrl+shift+z++) puts it back. The menu names the step, for example
**Undo Rotate** or **Redo Auto Nest**. Each nest keeps up to its last 50 steps while it is
open; saving doesn't clear them.

Almost anything you do to the nest can be undone: moving, rotating, adding or deleting
parts, fills and Auto Nest, **Clear Nest**, plates and their settings, clamps and the
support bed, cut-offs, the cut order and lead-ins, applying a cutting plan, and adding,
editing or deleting drawings.

Some things can't be undone:

- Saving, posting and exporting, and anything saved on the nest server: releases (use
  [Undo Release](releases.md#releases-tab)) and the Drawing Library.
- **Machine Configuration**, **Save as Machine Defaults** and nest defaults. (Picking
  the nest's machine can be undone.)
- Zoom, pan, the view options and what is selected.
- The nest's name, status and who made it.

Undo and Redo are grayed out while Auto Nest, a fill or the **Plan Cutting** panel is
open. Wait for the job to finish or close the panel first. In a text or number box,
++ctrl+z++ undoes your typing in that box.

## Import the drawings {#import-drawings}

![Drawings tab with the Import Drawings button and the imported parts](images/first-nest-import.png)

1. On the **Drawings** tab, click **Import Drawings**.
2. After you import them, the drawings appear in this list.

![Windows Open dialog with four DXF files selected](images/first-nest-open-dialog.png)

1. Select the DXF, DWG or SVG files for the job. Hold ++ctrl++ to pick several, or press
   ++ctrl+a++ to pick the whole folder.
2. Click **Open**. The files open in the CAD Converter.

### Check each part and set its quantity

![CAD Converter showing the mounting plate, with the quantity field](images/first-nest-converter.png)

1. **Drawing list.** Click a drawing to check it. The number on the right (for
   example ×10) is how many you need.
2. **Qty.** Type how many of the selected drawing to make. Do this for each drawing.
3. **Preview.** Shows the geometry OpenNest will cut. Check that holes and outlines look
   right. Use the panel to the left of the preview to hide layers or colors you don't
   want cut, such as dimensions or title blocks.
4. Click **Accept** to add the drawings to the nest.

The [CAD Converter](cad-converter.md) page covers the rest of this window.

![Drawings tab listing the four parts, none nested yet](images/first-nest-drawings.png)

1. Each drawing shows **0 of 30 nested** (or its own quantity) until it is placed on
   a sheet.
2. Click **Auto Nest** on the toolbar to nest them.

## Run Auto Nest {#run-auto-nest}

![Auto Nest dialog](images/first-nest-autonest.png)

1. **Nest** is how many of each part to nest, from the quantities you gave in the CAD
   Converter. Change it here if you need to. **Priority** and **Rotation** set which parts
   go first and how each may be turned. The defaults suit most jobs.
2. **Choose from these sheet sizes.** Turn this on to offer several sheet sizes, with
   their costs. Leave it off to nest on the nest's default sheet.
3. **Nest Engine.** Different engines suit different jobs. The engine chosen on the
   toolbar is selected here.
4. **Common Lines.** Leave it **Off** for this tutorial. See
   [Common lines](auto-nest.md#common-lines) for parts that share an edge.
5. Click **Start Nesting**.

While it runs, the **Nesting Progress** window lists the best layouts found so far under
**TOP LAYOUTS**. **Stop** throws the run away and leaves your nest as it was. When the
search ends, the window is titled **Nesting Finished**:

![Nesting Finished window with two layouts to pick from](images/first-nest-progress.png)

1. **Best** is the engine's pick, already selected. Each layout shows its sheets, part
   count and how much of the sheet is used. The blue arrow marks the free strip left on
   the last sheet.
2. Another layout the engine found. Click it to pick it instead.
3. The bottom line turns green when the search is finished.
4. Click **Use This Layout** to put the picked layout on the nest. **Discard** throws
   all of them away.

You can also pick a layout and click **Use This Layout** while the search is still
running; that stops the search. See [Pick a layout](auto-nest.md#pick-layout). When a
run finds only one layout, Auto Nest shows a [review](auto-nest.md#review) instead, where
you **Keep** or **Discard** it.

For priorities, rotation limits, engines and sheet costs, see [Auto Nest](auto-nest.md).

![Main window with the nested sheet](images/first-nest-result.png)

1. **Plate 1 of 1 | 60 x 120:** the sheet you're looking at, and its size.
2. Each drawing now shows its count, such as **[30] 30 of 30 nested**: 30 on this sheet,
   and 30 of the 30 you need in the whole nest.
3. Arrows to move between sheets when a job needs more than one.
4. **Util:** how much of this sheet the parts use.

## Plan the cutting {#plan-cutting}

Plan Cutting chooses the order parts and holes are cut in, where each cut starts, and
the rapid moves between them. The head never travels across parts that are already
cut.

![Cutting Inspection panel with a plan ready to apply](images/first-nest-plan-cutting.png)

1. Click **Plan Cutting** on the toolbar (or **Plate > Plan Cutting...**). Planning starts
   at once.
2. The panel on the right reports whether the plan is ready: **Ready to apply.**
3. **Leads & Tabs…** sets the lead-ins and lead-outs for outside edges and holes
   (round holes included). They start from the nest's
   [machine](machines.md#machine-lead-ins) when it has settings for the material and
   thickness. Check them before you apply the plan.
4. Click **Apply** to put the plan on the plate. **Plan cut paths** under **Progress**
   then counts the plate as planned. After you change settings, click **Replan** to plan
   again.
5. **Issues** lists anything the plan couldn't solve, such as a part with no safe
   place to start a cut. This plan has none. On a tightly packed sheet it can also list
   rapids that raise the head over parts already cut, because no order keeps the head
   down for them. The plan is still ready: the machine makes each one with the head raised.
   The Hypertherm Phoenix post, whose control has no head raise, refuses the nest.

!!! note "Lead-ins start from the machine"
    If the nest's machine has no settings for its material and thickness (both set in
    **Nest > Edit**), Plan Cutting starts from the settings last used on this PC. On a PC
    that has never saved any, outside edges start with no lead-ins, and the check before
    posting reports **Missing lead-ins** for them. Check **Leads & Tabs…** before you apply
    the plan.

[Plan the cutting](cutting-planner.md) covers the panel and its settings in full.

## Post the program {#post}

![Post button and its list of machines](images/first-nest-post-menu.png)

1. Click the arrow beside **Post** on the toolbar (or use **Nest > Post**).
2. Pick the machine's post processor. If one you need isn't listed, it may be hidden in
   [**Tools > Options > Post Processors**](nest-settings.md#options).

Once the machine has [its own post](machines.md#machine-post), just click **Post**: there's
nothing to pick.

![Post processor settings](images/first-nest-post-settings.png)

1. The post's settings. Pick a section on the left (program output, sheets, libraries,
   kerf, head raise and more) to see its settings. OpenNest saves them for next time.
2. Click **OK** to continue.

### Check the nest before it is written

OpenNest checks the nest before it writes any CNC code.

![Verify Nest Before Posting window](images/first-nest-verify.png)

1. A summary of the checks. A green check means that check found nothing.
2. Each finding, by plate and part. Click one to read it in full. This nest has none.
3. [Where the program goes](#post-folder): the machine's folder and the file name.
4. **Continue Posting** writes the program. **Cancel** goes back without writing
   anything.

When the check does find something, the button reads **Post Anyway** instead. To post
despite the findings, tick the box saying you understand the risks; it accepts them for
this one post only. Otherwise click **Cancel** and fix the problems.

[Check a nest](validate.md#before-posting) explains every check.

### Where the program goes {#post-folder}

The first time you post for a machine, OpenNest asks which folder its programs go to. This PC
remembers it, so from then on **Continue Posting** writes the program straight there.

- **Change Folder…** picks another folder for this machine and remembers it.
- **Save Elsewhere…** saves this one program somewhere else, such as a USB stick. The machine's
  folder stays the same.
- **File name** starts as the nest's name. Type another if you need to.

If a program with that name is already in the folder, OpenNest asks before replacing it. If the
folder can't be found, nothing is written.

OpenNest asks where to save every time when the nest has no machine, or when you picked a post
that isn't the machine's own.

Remember to save the nest itself with **File > Save** (++ctrl+s++).
