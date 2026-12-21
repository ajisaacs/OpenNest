# Cost estimate

**Nest > Cost Estimate...** works out what a nest costs to cut: machine time, the sheets
it uses, the operator's time loading sheets and unloading parts, and the money they add up to, for the whole nest, for each drawing and for each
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
   material markup, the setup minutes (the machine's own when it has them), the labor rate with the minutes to load a sheet and
   to unload a part (1 person / 2 people / crane), the packing rate when the machine has one,
   and the remnant credit.
4. **Nest totals** lists the machine time, the **Handling time** (loading sheets and
   unloading parts), the **Idle time** (the machine waiting on handling, see
   [Loading and unloading](#handling)) and the number of sheets. Below a rule, the material is
   worked out step by step: **Sheets cost**, less the **Remnant credit** (only while the credit
   is on), plus the **Markup** (only when the material markup isn't 1), indented in gray, gives
   **Material** (**Material (with markup)** when there is a markup). Below another rule come
   **Machine**, **Setup**, **Handling** and **Idle**, with the **Total** in large type at the
   bottom. When the machine has a packing rate, **Packing (in handling)** below **Handling**
   shows how much of it is packing.
5. The **Drawings** tab shows each drawing's quantity, time per piece, how its parts are
   unloaded (**Unload**), material, machine, setup, handling and idle money, its total and its
   price per piece. A quantity such as **4 (1 unplaced)** means one required copy is on no
   plate. Point at a **Time per piece** cell to see it split into cutting, holes, leads,
   pierces, travel and the piece's share of the cut-offs and clamp removal. Point at an
   **Unload** cell to see the part's weight and why it unloads that way (**(set)** means
   the drawing's own choice), and at a **Handling** cell to see loading, unloading and any
   packing apart.
6. The **Plates** tab shows each plate's quantity, how it was timed (**Plan**), its time
   over every copy, one sheet's cost and where that came from (**Basis**), whether the
   sheet is charged in full and the plate's cost. Point at a **Plan** cell for details.
7. The **Time** tab splits the machine time by what the machine is doing: cutting outside
   and holes, lead-ins and lead-outs, pierces, etching, travel, travel with the head raised
   and clamp removal. It shows the same lines as the **Breakdown** tab of
   [Calculate Cut Time](sequencing.md#cut-time) for the plan and settings the estimate
   used. Calculate Cut Time can read differently: it skips etch-only contours unless you
   untick that box, times a plate without a plan as it is (no leads), and uses any feeds
   you change there. Closing that window keeps the changes your machine has no rate for,
   and the next estimate then uses them.
8. The **Warnings** tab lists anything the estimate could not price or time.

Money shows as **—** when it can't be worked out, for example when the machine has no
hourly rate or a plate has no sheet cost. It never shows as $0.00 unless it really is
free, or the labor rate is 0 (see **Labor rate** under [Shop rates](#shop-rates)). Totals that include a **—** are **—** too.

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
   density) times the material's price by weight in the shop rates.
4. **none**: nothing above is set, so the sheet's money is **—**.

Each part carries a share of its sheet in proportion to its area, so the scrap is shared
too.

## Loading and unloading {#handling}

Loading sheets and unloading parts is the operator's time, charged at the **Labor rate**.
Any time the machine stands waiting for it is charged separately as
[idle](#idle):

- **Loading**: the **Load per sheet** minutes for every sheet cut, so a plate cut three
  times loads three sheets. Each part carries a share by its area, as with the sheet cost.
- **Unloading**: each part's own minutes, by how it comes off the sheet:

| Unload | When |
| --- | --- |
| **1 person** | Every other part. |
| **2 people** | **When heavier than** the weight beside **Unload, 2 people**, or long and flimsy: its longest side divided by the sheet thickness is over the **or long side ÷ thickness over** limit (a 48" part in 0.12" sheet is 400). |
| **Crane** | **When heavier than** the weight beside **Unload, crane**. |

A part's weight is its area times the nest's thickness and the material's density, as for
a sheet's weight. When the weight isn't known (no density for the material), only the
length can make it **2 people**, and a warning says so.

To choose for a drawing yourself, double-click it on the main window's **Drawings** tab to open
**Drawing Properties** and pick **Unload**: **1 person**, **2 people** or **Crane**.
**Automatic (shop rates)** goes back to the limits above. The choice is saved with the nest.

### Machine waiting on handling {#idle}

The machine's hourly rate is also charged, as **Idle**, for the **Idle time**: the time the
machine stands waiting on loading and unloading. How much that is depends on the nest
machine's **Table** ([Machines](machines.md#table-type)):

- **Two pallets (shuttle)**: while one sheet cuts, the operator loads the next sheet and
  unloads the last one. When that takes longer than the sheet now cutting, the machine sits
  waiting for the pallet change. For example, a sheet that cuts in 4 minutes while its
  neighbor's 30 parts take 15 minutes to unload leaves the machine idle about 11 minutes, plus
  the time to load the next sheet. The first sheet is loaded before the program starts and the
  last sheet is unloaded after it ends, so neither makes the machine wait.
- **Single table**: nothing is loaded or unloaded while the machine cuts, so every minute of
  loading and unloading is idle. Three sheets at 4 minutes to load and 10 minutes to unload
  leave the machine idle 42 minutes. The rates line under the totals ends with
  **single table**.

Either way the wait is charged to the parts whose loading and unloading caused it:
slow-to-unload parts carry more of it. A nest with no machine, or one not on file, is
estimated as two pallets.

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

- **Weights in:** **Pounds (lb)** or **Kilograms (kg)**, for the material prices, packing
  rates and weight limits here and the weights in estimates. Changing it converts the
  figures already entered, so estimates stay the same. It is saved with the rates, for
  everyone who uses them.
- **Machines:** an **Hourly rate** for each machine on file, charged for the estimated
  cutting time and for setup; blank means none. A machine no longer on file keeps its row
  until you delete it. Older versions also had an **Efficiency** for each machine; it is no
  longer used, so if you set one, divide the hourly rate by it instead (100/h at 0.8
  becomes 125/h). While a machine's rates still hold one, Shop Rates says so under
  **Machines** and estimates warn; click **Fold into hourly rate** there, then **Save**.
  The folded rate also prices setup and machine idle, which the old efficiency never
  touched, so those come out slightly higher than before.
  **Packing / lb** (or **/ kg**) charges the weight of the finished parts for skidding and wrapping them to
  ship, as an outside shop does; it is added to **Handling**. Blank means none. Use it on a
  machine that stands for an outside laser shop, to compare its quotes; a part whose weight
  is unknown (no density for its material) leaves handling and the total as **—**.
  **Setup min** sets the setup minutes per program for that machine alone, for a machine
  whose setup is longer or shorter than the shop's (a manual lens change against a quick
  nozzle swap); **0** charges no setup on it. Blank uses **Setup per program** below.
- **Material prices:** a **Price per lb** (or **per kg**) for each material and grade. Leave **Grade**
  blank to price every grade of that material that has no price of its own.
- **Material markup:** what material money is multiplied by; **1** adds nothing.
- **Setup per program:** the shop's setup minutes, used by every machine without its own
  **Setup min**, charged at the machine's hourly rate once for the whole nest, which
  posts as one program, the operator confirming each next sheet. The setup is shared across the
  plates by sheet area, so a layout cut three times takes three times the share.
- **Labor rate:** charged for loading sheets and unloading parts (see
  [Loading and unloading](#handling)). Leave it at **0** if your hourly rates already pay
  the operators: loading and unloading are then not charged separately (handling money is
  $0.00), and the **Warnings** tab says so.
- **Handling (at the labor rate):** **Load per sheet**, then the minutes to unload one part
  by **1 person**, **2 people** or **crane**. Beside each unload time is the rule that picks
  it: **when heavier than** a part weight in pounds, and for 2 people also **or long side ÷
  thickness over** a ratio, so a long, thin part takes two people however light it is. Any
  other part takes 1 person. **0** turns a limit off, and the crane weight must be above the
  two-people weight when both are set.
- **Remnant credit:** when **Credit the drop a sheet leaves** is ticked, a stocked sheet
  that leaves a usable drop is credited
  the **Salvage rate** (0 to 1) of the drop's share of the sheet cost. A drop counts when
  both its sides are at least **Smallest side kept** (inches).

Click **Save**. Values that aren't allowed (a negative price or rate, the same material
and grade twice) are listed and nothing is saved.

!!! note "An estimate, not a quote"
    The machine time comes from the same simulation as
    [Calculate Cut Time](sequencing.md#cut-time), with the machine's acceleration. Minimum
    charges, adjustments and quotes are not part of it.
