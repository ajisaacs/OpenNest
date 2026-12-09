# Cost estimate

**Nest > Cost Estimate...** works out what a nest costs to cut: machine time, the sheets
it uses and the money they add up to, for the whole nest, for each drawing and for each
plate. The money comes from your [shop rates](#shop-rates).

The estimate never changes your nest. A plate without a cutting plan is planned on a copy
only, so its leads and cut order are the ones [Plan Cutting](cutting-planner.md) would
choose, but nothing on screen moves.

## Run an estimate {#run}

![Cost Estimate dialog with the totals and the Drawings tab](images/cost-estimate.png)

1. Open the nest and choose **Nest > Cost Estimate...**. The estimate starts at once.
   Plates that need a plan can take a while; click **Cancel** beside the progress bar to
   stop.
2. Read the banner at the top. Green **Complete** means every part is placed, every plate
   was timed with a plan and every price is known. Yellow means complete, but some money
   is unknown. Red **Not complete** says why: parts not placed, plates timed without a
   plan (their time reads low), or plates that could not be timed. When there are
   warnings, the **Show ... warnings** link on the right opens the **Warnings** tab.
3. The line under it shows the rates used: the machine's hourly rate, the
   material markup, the setup minutes and the remnant credit.
4. **Nest totals** lists the machine time and the number of sheets, then the money:
   **Sheets cost**, **Remnant credit** (only while the credit is on), **Material**,
   **Machine** and **Setup**, with the **Total** in large type at the bottom.
5. The **Drawings** tab shows each drawing's quantity, time per piece, material, machine
   and setup money, its total and its price per piece. A quantity such as **4 (1
   unplaced)** means one required copy is on no plate. Point at a **Time per piece** cell
   to see it split into cutting, holes, leads, pierces, travel and the piece's share of the
   cut-offs and clamp removal.
6. The **Plates** tab shows each plate's quantity, how it was timed (**Plan**), its time
   over every copy, one sheet's cost and where that came from (**Basis**), whether the
   sheet is charged in full and the plate's cost. Point at a **Plan** cell for details.
7. The **Time** tab splits the machine time by what the machine is doing: cutting outside
   and holes, lead-ins and lead-outs, pierces, etching, travel, travel with the head raised
   and clamp removal. It shows the same lines as the **Breakdown** tab of
   [Calculate Cut Time](sequencing.md#cut-time) for the plan and settings the estimate
   used. Calculate Cut Time can read differently: it skips etch-only contours unless you
   untick that box, times a plate without a plan as it is (no leads), and uses the feeds
   you last entered there.
8. The **Warnings** tab lists anything the estimate could not price or time.

Money shows as **—** when it can't be worked out, for example when the machine has no
hourly rate or a plate has no sheet cost. It never shows as $0.00 unless it really is
free. Totals that include a **—** are **—** too.

**Copy** puts the whole estimate on the clipboard as tab-separated text; paste it into a
spreadsheet. **Shop Rates...** opens the [shop rates](#shop-rates); after you save them
the estimate runs again.

### How a plate is timed {#plan}

![The Plates tab of the Cost Estimate dialog](images/cost-estimate-plates.png)

| Plan | Meaning |
| --- | --- |
| **Planned** | The plate's own cutting plan was timed. **(unverified)** means the plan was applied with warnings. |
| **Planned for estimate** | The plate had no plan, so a copy was planned for the estimate. |
| **As sequenced** | The plate has lead-ins from elsewhere (an imported or older nest), so it was timed as it would be posted. |
| **Unplanned** | The plate could not be planned and was timed without leads, so its time is low. |

Etching is always timed, because it takes machine time.

### Where the time goes {#time}

![The Time tab of the Cost Estimate dialog](images/cost-estimate-time.png)

The **Time** tab lists the machine time over every sheet by what the machine is doing, with
each line's share of the total and its distance or count. **Of which acceleration and
corners** is the time lost speeding up and slowing down; it is already inside the lines
above it, so it is not added again. The cost of each drawing spreads the same total: each
piece carries its own cutting and travel, a share of any cut-offs and clamp removal by its
area, and half of any common line it shares.

## Sheet cost {#sheet-cost}

One sheet's cost comes from the first of these that is set (**Basis**):

1. **plate cost**: the cost typed in **Plate > Edit**. Zero is a sheet the customer
   supplied.
2. **nest default**: the nest's default sheet cost from **Nest > Edit**, **Defaults** tab,
   for plates of the default size (either way round).
3. **by weight**: the sheet's weight (its area, the nest's thickness and the material's
   density) times the material's price per pound in the shop rates.
4. **none**: nothing above is set, so the sheet's money is **—**.

Each part carries a share of its sheet in proportion to its area, so the scrap is shared
too.

### Charge full sheet {#charge-full-sheet}

![Edit Plate dialog with the Cost box](images/edit-plate-cost.png)

A sheet charged in full gives its parts its whole cost, with no remnant credit: its drop
isn't stock you can reuse, such as a custom-ordered oversize sheet or a grade you don't
stock. In **Plate > Edit**, **Charge full sheet** is:

- **Automatic**: charged in full when the sheet isn't a size the nest's machine lists in
  **Plate Sizes** for the nest's material, grade and thickness
  ([Machines](machines.md)). The choice shows what it means for this plate now, for
  example **Automatic (now Yes: not a stocked sheet)**. Without Plate Sizes it stays off.
- **Yes** or **No**: always or never.

## Shop rates {#shop-rates}

![Shop Rates dialog with made-up rates](images/shop-rates.png)

**Tools > Shop Rates...** (or **Shop Rates...** in the estimate) holds the figures the
estimate turns into money. The line at the top says where they are saved: on this PC, or
on the nest server for every workstation ([Shared settings](nest-server.md#shared-settings)).
While the server can't be reached the shared rates are read-only and **Save** is off.

- **Machines:** an **Hourly rate** for each machine on file, charged for the estimated
  cutting time and for setup; blank means none. A machine no longer on file keeps its row
  until you delete it. Older versions also had an **Efficiency** for each machine; it is no
  longer used, so if you set one, divide the hourly rate by it instead (100/h at 0.8
  becomes 125/h).
- **Material prices:** a **Price per lb** for each material and grade. Leave **Grade**
  blank to price every grade of that material that has no price of its own.
- **Material markup:** what material money is multiplied by; **1** adds nothing.
- **Setup per program:** minutes charged at the hourly rate once for the whole nest, which
  posts as one program with pallet changes between sheets. The setup is shared across the
  plates by sheet area, so a layout cut three times takes three times the share.
- **Labor rate:** saved for later; estimates don't use it yet.
- **Remnant credit:** when checked, a stocked sheet that leaves a usable drop is credited
  the **Salvage rate** (0 to 1) of the drop's share of the sheet cost. A drop counts when
  both its sides are at least **Smallest side kept** (inches).

Click **Save**. Values that aren't allowed (a negative price or rate, the same material
and grade twice) are listed and nothing is saved.

!!! note "An estimate, not a quote"
    The machine time comes from the same simulation as
    [Calculate Cut Time](sequencing.md#cut-time), with the machine's acceleration. Minimum
    charges, adjustments and quotes are not part of it.
