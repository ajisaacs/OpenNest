# Drawing Library

The Drawing Library keeps your parts on the [nest server](nest-server.md), so every PC
in the shop uses the same drawings. Each part is saved once with its customer,
material, thickness and nesting settings. Add it to any nest instead of importing the
DXF again.

The Drawing Library needs Database mode. In File mode its commands are grayed out; point
at one to see **Database mode only**.

## Browse the library {#browse}

Choose **File > Drawing Library...**. The library opens in its own window, beside the
main window.

![Drawing Library window with a part selected](images/drawing-library.png)

1. **Search.** Type part of a drawing's name, customer or notes. **Filter...** beside
   it narrows the list by size, holes, thickness and more ([below](#filter)).
2. **Drawing list.** Every active drawing with its customer, material, grade,
   thickness, cut type, **Size (in)** and **Holes**. Click a column header to sort by
   it. **< Previous** and **Next >** page through a large library.
3. **Preview and details.** The selected drawing, its details, the last revision
   (when, and who saved it) and its notes.
4. **Add to Release.** Adds the selected drawing to the release panel on the right, at
   the **Quantity** you enter. You can also double-click the drawing. See
   [Releases](releases.md).
5. **Edit Drawing...** changes the drawing's details and nesting settings (below).
   **Export...** saves the selected drawing as a DXF (pick the version, R14 through 2018,
   in the save window's file type), an SVG or an OpenNest nest file; the save window
   starts on the type you picked last time. Right-click the list and choose
   **Export Listed Drawings** to save every drawing on the page to a folder, one file
   each, as DXF 2004, SVG or nest files.
6. **Release panel.** Turns drawings and [drawing sets](drawing-sets.md) into nests.

The window also has the **Sets** and **Releases** tabs, covered on their own pages.

**Size (in)** is the drawing's longer side by its shorter side, for example `3.5 x 2`,
and **Holes** counts the closed cutouts inside its outline. The nest server measures
every library drawing in the background, so a newly saved drawing shows them within
about a minute. Until then both are blank; a **?** means the drawing could not be
measured.

## Filter the library {#filter}

To find parts by size, holes or thickness instead of by name, click **Filter...**
beside the search box. It works the same in **File > Drawing Library...** and in
**Nest > Add from Drawing Library...**.

![Filter Drawing Library dialog](images/library-filter.png)

1. **Customer.** One customer, matched exactly. The list offers the customers on the
   page you were looking at.
2. **Thickness (in).** Type inches, a fraction such as `3/16` or a gauge such as
   `16 ga`. **Include drawings saved without a thickness** (on to start with) keeps
   drawings that suit any thickness, like a test square.
3. **Longer side** and **Shorter side (in).** Inches or fractions such as `3-1/2`.
4. **Holes.** Whole numbers.
5. **Saved.** Tick a date to use it. This is when the drawing was saved to the
   library; drawings brought over from PEP all carry the date they were imported, and
   their PEP dates are in their notes.
6. **Clear** empties every box. **OK** applies the filter; **Cancel** keeps the one
   you had.

Leave a box blank for no limit. Every limit includes its value, so Holes from `2`
means 2 or more. If a box doesn't read, or a range runs high to low, the dialog stays
open and says why in red.

Size and hole limits leave out drawings the server hasn't measured yet.

While a filter is on, the button reads **Filter (on)...** and the gray line under the
search box ends with what it holds, for example
*Filter: Thickness 0.0598-0.1875 in (or none); Length up to 4 in; Holes 2+.* The
filter works together with the search box and, when adding to a nest, with the nest's
material.

### Example: small parts with two or more holes

To find parts no bigger than 4 in square, 16 ga to 3/16 thick, with at least 2 holes:

1. Click **Filter...**.
2. **Thickness:** `16 ga` to `3/16`.
3. **Longer side:** leave the first box blank and type `4` in the second. The shorter
   side can't be longer, so it needs no limit.
4. **Holes:** `2` in the first box, the second blank.
5. Click **OK**.

![Drawing Library filtered to small parts with two or more holes](images/library-filtered.png)

To go back to the whole library, open **Filter (on)...**, click **Clear**, then **OK**.

## Print labels for library parts {#labels}

To label parts that are already cut, add their drawings to the label queue (right-click,
**Add to Label Queue**) from as many searches as you need, then click **Label Queue (N)...**
to print all their labels in one run. See [Label parts from the library](part-labels.md#library).

## Add library drawings to a nest {#add-to-nest}

With a nest open, choose **Nest > Add from Drawing Library...**, or click the
**Library** button above the drawing list.

![Add from Drawing Library dialog, Drawings tab](images/add-from-library.png)

1. **Search.** The list starts with drawings of the nest's material, grade and
   thickness. Tick **Show all materials** to see the rest. **Filter...** narrows it
   further ([Filter the library](#filter)).
2. **Drawing list.** Click a drawing to select it. **Size (in)** and **Holes** show
   each drawing's measured size and hole count.
3. **Preview and details** of the selected drawing.
4. Enter a **Quantity** and click **Add to Nest** (or double-click the drawing).
5. **In This Nest** lists what the nest already holds.

Before adding, OpenNest checks the drawing against the nest:

- **Different material, grade or thickness:** OpenNest names the differences and asks
  first. If you add it anyway, the nest's cutting settings are used for it.
- **Nest with no material or thickness yet:** the nest takes them from the drawing, along
  with the [machine's spacing](machines.md#machine-spacing) for them.
- **Different units** (inches and millimeters): it isn't added.
- **Already in the nest:** only its quantity goes up.
- **Another drawing with the same name** in the nest: it isn't added. Rename one of
  them first.
- **An older revision already in the nest:** it isn't added. Use
  [Update Drawings](#update-drawings) to bring in the newer one.

A drawing saved with no material or grade, or with a thickness of 0, suits every nest,
for example a test square you cut before each job. It's listed whatever the nest's
material, adding it isn't counted as a difference, and it takes the nest's material for
what it left blank.

The drawing in the nest is a copy. Editing it in the nest never changes the library.

![Add from Drawing Library dialog, In This Nest tab](images/add-from-library-in-nest.png)

1. Every drawing in the nest with its library revision, and how many are
   **Required**, **Nested** and **Remaining**. Click a **Required** number to change
   it. The change applies to the nest right away.
2. The totals for the whole nest.

## Update drawings to the latest revision {#update-drawings}

A nest keeps the revision of a library drawing it was made with. When someone saves a
newer revision, bring it into the nest without laying out the parts again: choose
**Nest > Update Drawings...**, or right-click a drawing in the drawing list and choose
**Update Drawings...**.

![Update Drawings dialog](images/update-drawings.png)

1. **Update.** Check the drawings to update. From the Nest menu, every drawing with a
   newer revision starts checked; from the right-click menu, only the drawing you clicked.
   **Check All** checks the rest.
2. **In Nest** and **Latest** are the revision this nest has and the newest one in the
   library. **Placed** is how many parts are on the plates.
3. **Status** says when a newer revision is available, or why a drawing is skipped: it isn't
   from the library, came from another server, is archived, is already the latest, or is
   drawn in other units.
4. Click **Update**.

Placed parts stay where they are, at the same rotation and place in the cutting order, and
the drawing keeps its quantity and color in this nest. Its other details and nesting settings
come from the library. Any edits made to the drawing in this nest are replaced.

OpenNest asks before updating when you should know something first:

- **The size changed.** Each part keeps its drawing's lower-left corner in place, so it may
  now overlap a neighbor or leave a gap.
- **Placed parts have lead-ins.** They are removed, because they were made for the old
  outline. Run [Plan Cutting](cutting-planner.md) again before posting.
- **The material, grade or thickness differs** from the nest's. The nest's cutting settings
  are used, as when you add a drawing.
- **The drawing was renamed** in the library.

After the update OpenNest checks the plates that changed and tells you about parts that
overlap, sit too close together or run off the plate, and about parts it couldn't check. To go
back, choose **Edit > Undo Update Drawings**; one undo puts every updated drawing back.
Save the nest to keep the update.

## Import files into the library {#import-files}

To put new parts into the library without making a nest first, click
**Import Files...** on the library's Library tab (**File > Drawing Library...**). Pick one or more DXF, DWG or SVG files, or drop them on the dialog.

1. Fill in **Customer**, **Material**, **Grade** and **Thickness** at the top. Files
   you add get these details. **Apply to All** or **Apply to Selected** sets them again
   on rows already listed.
2. Change any row's name or details in the list. The name starts as the file name.
   **Material**, **Grade** and **Thickness** cells are drop-downs listing what the boxes
   at the top list; you can still type one that is not listed. To set them on several
   rows at once, select the rows, right-click and choose from **Material**, **Grade** or
   **Thickness**.
3. Check the **Save As** column. When no library drawing has the name, the file is saved
   as a **New drawing**. When one already has it, the file is saved as its
   **New revision**. When several have it, the row is skipped unless you choose
   **New drawing**. Choose **Skip** to leave a file out.
4. Click **Import**.

Every row needs a material and a thickness, so Make Nests can group the drawing with
others. If a material or grade isn't used by any library drawing yet, OpenNest asks
before saving, in case it's a typo. Files are read in the new-nest units, and the
thickness is in those units.

The **Library** column shows what happened to each file. Rows already imported are
locked, so you can fix the rest and click **Import** again.

## Save a drawing to the library {#save-to-library}

To put a drawing from the open nest into the library, right-click it in the drawing
list and choose **Save to Drawing Library...**.

The dialog fills in the name and customer from the drawing, and the material, grade,
thickness and units from the nest. Check them, choose the cut type and add any notes.
The drawing's nesting settings (Cut first, priority, rotation and color) are saved
with it.

OpenNest looks for library drawings with the same customer, name, material, grade,
thickness, units and cut type, and offers a choice in **Save as**:

- **No match:** it's saved as a new library drawing.
- **One match:** it's saved as the next revision of that drawing.
- **Several matches:** choose which one, or save a separate drawing.

If someone else saved that drawing after you opened the dialog, OpenNest says so and
saves nothing. Check the choices again and save.

## Edit a library drawing {#edit-drawing}

Click **Edit Drawing...** in the library, or right-click a drawing and choose
**Edit Drawing...**.

![Edit Drawing dialog](images/library-edit-drawing.png)

1. **Drawing:** name, customer, material, grade, thickness and cut type. Customer,
   material, grade and thickness list the values the library and the machines already
   use, so pick one to keep spellings matching; you can still type a new one. Units
   can't be changed, because that would change what the geometry means.
2. **Nesting**, used whenever the drawing is added to a nest:
    - **Cut first** sequences its parts before the others, for example a test square.
    - **Priority** works as it does in [Auto Nest](auto-nest.md).
    - **Color** is how its parts are drawn in the nest. Click the swatch to pick a color
      used in every color scheme; **Automatic** lets each nest's color scheme pick it
      again, and **Reset** puts back the color the drawing had.

3. **Rotation:** the angles the nesting engines may turn its parts to. Set **Start**,
   **End** and **Step**, or drag the dial's handles; the dial shades the range and ticks
   each angle tried, and the line below it says what the engines will do. With a
   **Step** of 0 the engines try 0°, 90°, 180° and 270°. **Allow 180° equivalent** also
   tries each angle turned half a turn.
4. **Save to Library** saves a new revision. It stays grayed out until you change
   something.

If your changes would make the drawing match another library drawing, OpenNest names
it and asks before saving. Nests that already hold the drawing keep their copy until you
[update it](#update-drawings).
[Drawing sets](drawing-sets.md) always use the newest revision, so their next release
gets your changes.
