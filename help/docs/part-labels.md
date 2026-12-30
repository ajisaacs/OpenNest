# Part labels

**File > Part Labels...** prints a stick-on label for every part of a nest, on standard laser
label sheets. Stick each label on its part as it comes off the sheet. Parts too small for a
label get a label for their box instead, with how many go in it. Labels are an option
beside etched part numbers ([Plan the cutting](cutting-planner.md)), not a replacement:

- A label carries more than an etched number (customer, job, nest, plate, material), takes
  no laser time and leaves no mark on the part.
- An etched number survives forming, deburring and handling better, and costs nothing to
  apply at unload.

Labels never change the nest, its cut order or what gets posted.

## Print labels {#print}

![Part Labels dialog](images/part-labels.png)

1. Open the nest and choose **File > Part Labels...**.
2. Pick the **Label sheet**:
    - **Avery 5160 / 5520** (1" x 2-5/8", 30 per sheet). 5520 is the weatherproof label
      with the same layout.
    - **Avery 5163** (2" x 4", 10 per sheet). These have room for a picture of the plate
      with the part shown in black, which helps find it on a crowded sheet.
3. On the **Sheet** tab, under **Plates**, keep **All plates** or choose **These plates** and tick the ones to
   print.
4. Tick **Barcode of the part name (Code 128)** to print the part name as a barcode. It is off unless
   you need it: a barcode only helps once something scans it.
5. **Labels per part** prints more than one label for each part, side by side.
6. Under **Start at**, click the first unused label on your sheet, so a partly used sheet
   gets used up. Labels before it are grayed out. Later sheets start at their first label.
7. On the **Parts** tab, check what each part gets (see [Part or box labels](#box)). Change
   a part's **Label** when you know better.
8. The line above the buttons counts the labels and sheets, for example
   **112 part labels + 6 box labels on 4 sheets**. Click **View Labels**: the
   labels open in the report viewer, where you print them or save the PDF.

The dialog remembers the label sheet, the barcode, the start, the weight per box and each
part's **Label** choice (except **Skip once**) for next time, in any nest that uses the same
part name.

## Part or box labels {#box}

A label only goes on a part with a clear flat spot the size of the label, away from its
edges, holes and bend lines. A small part, or a large one that is mostly holes, has no such
spot, so its parts share one **box label** for the box or tote they go in.

![Parts tab of the Part Labels dialog](images/part-labels-parts.png)

The **Parts** tab lists every part in the nest with its quantity; the tab's name says how
many there are. Drag the dialog's edge to make it taller when a nest has a long list.

- **Label** is your choice. **Auto** decides from the part's shape. **Per part** puts a
  label on every piece even where it does not fit well. **Box** always gives one box label.
  **Skip once** and **Never** print none (see [Leave parts out](#skip)).
- **Prints** shows what each part will get. **(auto)** means Auto decided it. A part can
  change when you change the label sheet: a 2" x 4" label needs a bigger spot than a 1" one.
- **Box labels** shows how many box labels a part gets and how many pieces go on each, for
  example **3 (40 each)**.

A box label has a black **BOX** tag beside the part name and **Qty 24** (how many pieces go in
the box) in place of the piece count. On 2" x 4" labels it shows a picture of the part.

### Leave parts out {#skip}

Two **Label** choices print no labels for a part:

- **Skip once** leaves it out of this print only, for example when its labels are already
  printed. Next time it is labeled as before.
- **Never** leaves it out of every print, in any nest with the same part name, for example a
  test square that goes straight to scrap. Pick another choice to label it again.

**Prints** then says **No labels**, and the count line says how many parts were left out, for
example **5 box labels on 1 sheet, 2 drawings skipped**.

### Weight per box {#weight}

**Most per box label** (40 lb unless you change it) keeps each box liftable: a part's pieces
are split over as many box labels as it takes to keep each one's pieces under that weight.
The labels read **1 of 3 · Qty 40**, **2 of 3 · Qty 40** and **3 of 3 · Qty 12**: full
boxes first, the last taking what is left over. Set it to **0** for one box label per part.
You pick the box or bag that fits; the label only says how many go in it.

- Parts are weighed from the nest's material and thickness, as on the nest report. When the
  material has no density, the parts cannot be weighed: their box label is not split, the
  **Box labels** column says **no weight: not split**, and the count line says so too.
- A single piece heavier than the limit gets a label of its own, and the column says so.

By default each part gets one box label for the whole nest, and box labels print first, so
the boxes are labeled before unloading starts. Tick **Box labels per plate, before each
plate's part labels** to print each
plate's box labels just before that plate's part labels, with that plate's quantity (all its
sheets together), split by weight on its own.

## Label parts from the library {#library}

For parts that are already cut and sitting unlabeled, such as parts on a skid, print labels
straight from the drawing library, with no nest. Gather every part you need first, so they
all print in one run through the printer.

1. Open **File > Drawing Library...**.
2. Find a part, select it (Ctrl+click or Shift+click selects several), right-click and choose
   **Add to Label Queue**. Search for the next part and add it the same way. The queue keeps
   them while you search, page and even close the library, until OpenNest closes.
3. Click **Label Queue (N)...** at the top right. The Part Labels dialog opens on the
   **Parts** tab, one row per queued part.
4. Type how many of each part to label in **Qty**. A part set to **0** gets no labels.
5. Choose the label sheet, start position and the rest as for a nest, then click
   **View Labels**.

All the queued parts print together, one part after another. A part label reads
**1 of 12** to **12 of 12** with the part's own customer and material; on 2" x 4" labels
it shows a picture of the part. Box labels and the weight split work as for a nest, weighed
from each part's material and thickness in the library. Printed parts leave the queue. The
labels stay open in the viewer to print again. Cancel keeps the queue and the quantities
you typed. Right-click and choose **Clear Label Queue** to start over.

## What a label shows {#content}

Each label has the part name in large type, then:

- the customer and job number (on a 5160 sheet a barcode takes this line's place),
- the nest name, the plate number and, when the plate runs more than once, which sheet
  (**sheet 2/3**), then **3 of 12**: this is the 3rd of the 12 pieces of this part in the
  whole nest,
- the thickness and material, with **TREAD UP** or **TREAD DOWN** first on tread plate when the
  part's [tread side](cad-converter.md#tread-side) is set.

A black **F** in the corner marks a part that goes to forming, as on the nest report. Text
too long for its line gets smaller, then is cut off with "...".

## Label order {#order}

Box labels print first (or before each plate's labels, with **Box labels per plate**). Then
labels print one plate at a time, in the order the parts come off: the cut order once
[Plan Cutting](cutting-planner.md) has run, otherwise the order the parts were placed. A
plate that runs on several sheets repeats its labels for each sheet. Peel them off in
order as you unload. Cut-offs get no label.

## Line up the printer {#alignment}

Printers often shift the page a little. Before printing on a new box of labels:

1. Click **Alignment Page...**. A page with the outline of every label opens.
2. Print it on plain paper at actual size (100%, not "fit to page"). Label PDFs ask the
   print dialog for actual size, so it should already be chosen; check it anyway.
3. Hold it against a label sheet up to a light. Each outline should sit on its label.
4. If every outline is off by the same amount, measure how far and enter it under
   **Printer offset** on the Sheet tab: **Move right** and **Move down**, in inches
   (negative moves left or up). For outlines printed 1/16" too high, enter 0.0625 in
   **Move down**. Labels and the alignment page both move, and the offset is remembered.
5. Print the alignment page again to check. If the shift changes from sheet to sheet,
   snug the paper tray's guides instead: an offset cannot fix a sheet that feeds crooked.
