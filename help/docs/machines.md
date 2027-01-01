# Machines

Every nest is cut on one machine. The machine you pick for a nest decides:

- the **support bed** its sheets rest on, used to judge whether cut parts can tip
- the **lead-ins, lead-outs, kerf, tabs and pierce** for the nest's material and
  thickness
- the **cut-off** clearance, overtravel and direction

Machines and their settings for each material and thickness are set up in
**Tools > Machine Configuration...**. A new install starts with one machine, **Generic
Laser**: mild steel (CR, HR, HR P&O), stainless (304, 316) and aluminum (5052, 6061) in
gauge and plate thicknesses, with fiber-laser kerfs, line lead-ins and the usual plate
sizes up to 72 × 144. Change its values, or add your own machines, before you cut.
To start a machine from one you already have, right-click it and choose **Copy
Machine**: the copy, named like `Generic Laser (copy)`, has every setting of the original,
ready to rename and change. **Save** keeps it.
OpenNest also comes with [ready-made machines](https://github.com/ajisaacs/OpenNest/tree/master/machines)
for some Cincinnati lasers and a Hypertherm plasma: click **Import...**, pick one and click
**Save**. Check its values before you cut, and read the notes on that page: the Cincinnati
CI Fiber needs material codes added to its post for aluminum and for mild steel cut with oxygen.
Each thickness can have a **Name / Gauge**, such as `16 ga`, shown beside its value in
the list and in the **Thickness** list of [Edit Nest](nest-settings.md#nest-info), which
gives a nest that name. In Database mode every PC shares one set of machines
from the nest server; see [Shared settings](nest-server.md#shared-settings).

## Choose the nest's machine {#nest-machine}

A new nest gets the machine chosen in **Tools > Nest Defaults...** (see below). To change it:

![Nest menu with the Machine list open](images/nest-machine-menu.png)

1. Open the **Nest** menu.
2. Point to **Machine**.
3. Click the machine. The checked one is this nest's machine.

The status bar at the bottom of the window shows **Machine:** and the nest's machine.
Click or right-click it for the same list. It shows in red while the nest has no machine.

To see the machine's settings for the nest's material, right-click the material in the
status bar and choose **Show in Machine Configuration...**. **Tools > Machine
Configuration...** opens with the nest's machine and the matching thickness selected, or the
grade, the material or the machine when nothing closer is on file. It's grayed out when
the nest has no machine.

The nest file remembers its machine. When you change it:

- Every sheet moves to the new machine's support bed, or has none if that machine
  gives nests no bed.
- The new machine's cut-off settings apply the next time cut-offs are made or moved.
- Plates you've already planned keep their lead-ins. To use the new machine's, remove the
  lead-ins (**Nest > Remove Lead-ins (All Plates)**) and plan the cutting again.

!!! note "Machine not on file"
    A nest made on another PC may name a machine this PC doesn't have. It's shown grayed
    out with **(not on file)**. Pick one of your machines to use its settings.

## Machine for new nests {#default-machine}

![Nest Defaults dialog with the Machine list](images/nest-defaults.png)

1. In **Tools > Nest Defaults...**, pick the **Machine** that new nests use. **File > New**
   and BOM import both use it.
2. Click **Save**.

If you never pick one, new nests use the first machine in alphabetical order.

## Support bed {#support-grid}

The support bed is what the sheet rests on while it's cut: a grid of points, as on a laser
table, or straight slats, as on a plasma table. OpenNest uses it to warn when a cut part
can tip, and Plan Cutting can tab those parts in place and
[slice slugs](cutting-planner.md#slug-slices) that would tip. Open it with
**Nest > Support Bed...**. The machine's own bed is also set on the **Support Bed** tab in
**Tools > Machine Configuration...**.

![Support Bed dialog](images/support-grid.png)

1. **This nest's sheets rest on a support bed.** Turn the bed on or off for this nest
   only.
2. Pick **Grid of points** or **Slats**. Only that kind's settings can be changed.
3. For a grid: the distance between points along X and Y (**Pitch**), and how far the
   first point is from the plate origin. The bed starts there: no points lie between the
   origin and the first.
4. For slats: whether they run along X (the full length) or Y (the full width), the
   distance between slats, how wide each slat is (**Slat thickness**), and how far the
   first slat's center is from the origin; there are no slats before it.
5. **Registration tolerance** allows for a sheet loaded a little off its place.
   **Stability margin** is how far inside its supports a part's center of gravity must
   be for it to stay level. A part balanced on one slat can't meet it.
6. **Give nests on this machine this bed.** When ticked, every new nest on this machine,
   and every nest you switch to it, gets this bed. The box's title names the machine.
7. **Save as Machine Defaults** saves the values above as this machine's bed straight
   away; **Cancel** doesn't undo it. **Load Machine Defaults** puts the machine's saved
   bed back into the boxes.
8. Click **OK** to apply the bed to this nest.

The machine-defaults buttons are grayed out when the nest has no machine. Pick one
with **Nest > Machine** first. **How the support bed works** opens this page.

To see the bed, turn on **View > Draw Support**. It draws the points or slats, the
points each part rests on and each part's balance point: green when the part is held
level, red when it can tip. A red part also shows an orange diamond where one tab would
steady it best.

## Material heat properties {#material-heat}

Select a grade in **Tools > Machine Configuration...** to set its **Thermal conductivity
(W/m·K)** and **Specific heat (J/kg·K)**. With the grade's **Density** (kg/m³ on a
millimeter machine, lb/in³ on an inch one), they drive the
[heat map](sequencing.md#simulate-heat) and the part order when a heat start limit is set.
A value left at 0 uses a typical one for mild steel, stainless or aluminum, shown under
the boxes. After changing them, plan the cutting again to reorder the parts.

## Cutting settings from the machine {#machine-lead-ins}

Each thickness of a machine's material keeps its own cutting settings. When you plan
the cutting (or place lead-ins by hand), OpenNest uses the settings of the nest's
machine for the nest's material and thickness, which come from **Nest > Edit**. Change
them in **Leads & Tabs…** in the Plan Cutting panel, or in **Tools > Machine
Configuration...**; either way they're saved on the machine.

- The [**Cut Profiles**](#cut-profiles) tab holds the kerf and the leads. Inside it, the
  **Outside Cuts** tab sets the lead-in and lead-out for outside edges, and the **Inside Cuts**
  tab sets them for holes,
  round holes included. While **Same as outside cuts** is ticked, holes use the outside
  settings; clear it to give holes their own.
- The **Tabs & Pierce** tab sets lead-in angle rounding,
  [**Tabs**](cutting-planner.md#cutting-settings),
  [**Cutouts**](cutting-planner.md#slug-slices) (slicing slugs that would tip),
  [**Marks**](cutting-planner.md#part-labels) (**Etch part label** and
  [**Etch the grain on drops**](cutting-planner.md#grain-marks)), **Pierce**,
  [**Heat**](cutting-planner.md#cutting-settings) (**Don't start above**, the heat start
  limit) and **Head raise** for the thickness. Tick **Use for this thickness** to give it its own; unticked, nests of
  that thickness use the settings last used on each PC.
- To give several thicknesses the same tabs, cutouts, marks, pierce, heat and head raise, right-click the
  thickness in the list and choose **Copy Tabs & Pierce To...**. Tick the thicknesses
  to copy to (**Thinner**, **Thicker**, **All** and **None** tick them for you), then
  click **Copy**. For example, set tabs on 1/4" and copy them to every thinner
  thickness. A thickness with no settings of its own on this tab copies that too, so the
  others go back to each PC's settings.
- **Clean Hole** is offered on the **Inside Cuts** tab only. An **Arc** lead-in is a
  half circle, and a machine thickness can't hold a **Line + Line** lead-in.
- If the machine has nothing on file for that material and thickness, the settings you
  used last on this PC are used as they are, and **Leads & Tabs…** can use every
  lead type.
- Plates you've already planned keep their lead-ins until you apply a new plan.

## Cut-time rates from the machine {#machine-process}

The **Cutting** tab inside a thickness's **Cut Profiles** can set the rates cut-time estimates use for it:
**Feed**, **Hole feed**, **Etch feed** and **Pierce time**. Feeds are in in/min on an inch
machine and mm/s on a metric one; pierce time is in seconds. [Calculate Cut Time](sequencing.md#cut-time), the
[cut simulator](sequencing.md#simulate-cutting), the [cost estimate](cost-estimate.md) and the
nest report use them for nests of
that material and thickness on this machine. Leave a box blank to use the
cut-time settings on each PC instead; a blank **Hole feed** or **Etch feed** uses the
**Feed**. Feeds go from 1 to 9999 and pierce time up to 100 seconds. A box turns red when
its text isn't a valid number in that range, and keeps its last valid value until you fix it. **Leads & Tabs…** doesn't change these rates.

The speed the head travels between cuts is the same for every thickness, so it's set once:
select the machine and enter **Rapid speed** on its **General** tab, in the same units as the
feeds. Leave it blank to use the cut-time settings on each PC.

**Head raise time**, on the same tab, is how many seconds the machine takes to raise the head and
lower it again for one rapid, from 0 to 60. Cut times add it to every rapid made with the head
raised. Time it on the machine: run the same long rapid with and without a head raise, and enter
the difference. Leave it blank to add nothing. With a heat start limit set, Plan Cutting also uses it
to choose which part to cut next.

## Amperage {#amperage}

On a plasma machine whose post has more than one amperage for the nest's material and
thickness, the status bar shows the one the nest is cut with, such as **130 A**. To cut the
nest with the consumables already on the machine:

1. Click the amperage in the status bar and pick another.
2. Post the nest again.

The amperage brings its own kerf, feeds and pierce time, from the post's settings, so cut
times follow it and there's nothing to change in Machine Configuration. Parts and lead-ins
stay where they are. If common lines or the part spacing no longer fit the new kerf, a
message says which plates to nest again.

A laser never shows an amperage; it shows its [cut profile](#cut-profiles) instead. **No post**
means the plasma machine has no [post](#machine-post) set.

## Cut profiles {#cut-profiles}

A laser thickness can be cut more than one way: with a different lens, nozzle or gas. Each way is a
cut profile, and the thickness's **Cut Profiles** tab holds everything about it. Pick one in the
**Profile** list, then change it on the tabs below:

- **Cutting** has its **Assist gas**, **Lens** and **Nozzle**, which name it, such as **O2, 7.5 lens,
  2.0 nozzle**, and its kerf, feeds and pierce time. **Library** is the Cincinnati CL control's cut
  library for it. Leave it blank to pick the library by material, thickness and gas as usual.
- **Outside Cuts** and **Inside Cuts** have its lead-ins and lead-outs.

Each profile keeps its own values, so changing one never changes another. The list only picks which
profile you're looking at; it doesn't change what any nest is cut with. The other tabs, such as
**Tabs & Pierce** and **Spacing**, apply to every profile of the thickness.

- **Add** starts an empty profile. **Copy** starts one with the values of the profile you're looking at;
  give it a different gas, lens or nozzle. Both are grayed out until the thickness has a gas.
- **Make Default** makes the profile the one used by every nest that hasn't picked one. It's marked
  **(default)** in the list.
- **Remove** takes the profile away. Removing the last one keeps its values for the thickness.

A thickness with only one way to cut it shows **Standard** in the list. Set its values the same way;
typing a lens, nozzle or library turns it into a named profile. A message under the list says when no
nest can pick the profile.

Nests remember their profile by its gas, lens and nozzle. If you change one of those, or remove the
profile, **Save** lists it and asks first, because nests that picked it can't be posted until you pick
another for them.

A plasma machine has no **Cut Profiles** tab. Its **Cutting**, **Outside Cuts** and **Inside Cuts** tabs
are beside **General**, and its [amperages](#amperage) come from the post.

To open the profile a nest is cut with, click the profile in the status bar and choose
**Show in Machine Configuration...**.

To cut a nest with the setup already on the machine:

1. Click the profile in the status bar and pick another, or open **Nest > Edit** and pick it under **Process**.
2. Post the nest again.

Cut times, planning and common lines follow the profile's kerf, feeds and pierce time. The program
uses the profile's gas and starts with a comment naming what to load, such as
`( LENS 7.5 NOZZLE 2.0 GAS O2 )`. If the machine no longer has the nest's profile, the status bar
shows it as a warning and the post refuses the nest until you pick another.

If the new profile has different leads, plan the cutting again. Until you do, the check before posting
lists the plates whose lead-ins were placed for another process. The first time you change a profile's
leads, that check can also list plates planned earlier, because those didn't record their profile.

## The machine's post {#machine-post}

**Post**, on the machine's **General** tab, is the post processor that writes this machine's
programs. Pick it once and click **Save**. After that:

- The toolbar's **Post** button posts every nest on this machine with it.
- The arrow beside **Post**, and **Nest > Post**, still list the other posts. The machine's own
  is checked, and is listed even when it's hidden in
  [**Tools > Options > Post Processors**](nest-settings.md#options).
- Picking a different post asks first, so a nest isn't posted for the wrong machine by mistake.
- Each PC remembers [the folder this machine's programs go to](first-nest.md#post-folder).

While it's **Not set**, the **Post** button opens the list for you to pick from, and the status
bar says why. The same happens when the nest has no machine, or when this PC doesn't have the
machine's post, shown as **(not installed)**.

## Table: two pallets or single table {#table-type}

**Table**, on the machine's **General** tab, says how sheets get onto the machine. The
[cost estimate](cost-estimate.md#idle) uses it to charge the time the machine stands waiting
while sheets are loaded and parts unloaded:

- **Two pallets (shuttle)**: the operator loads and unloads one pallet while the other cuts,
  so the machine waits only when that takes longer than the cut. New machines start here.
- **Single table**: the machine has no pallet changer, so it stands still through every
  sheet load and every unload, and all of that time is charged as machine idle.

Click **Save** to keep the change.

## Tread plate {#tread-up}

Check **Cuts tread side up**, on the machine's **General** tab, once you know its head can follow
the raised pattern of tread plate. Until then, OpenNest warns before posting a nest with parts cut
tread side up, since a head that can't react in time can crash. Flip those parts in the
[CAD Converter](cad-converter.md#tread-side) to cut them tread side down instead.

## Spacing from the machine {#machine-spacing}

The **Spacing** tab of a thickness can set its **Part Spacing** and **Edge Spacing**. Tick
**Use for this thickness** for each one you want to set; the others come from
[**Tools > Nest Defaults...**](nest-settings.md#nest-defaults).

A nest takes this spacing when you change its material or thickness in **Nest > Edit**, when
you change **Nest > Machine**, and when a drawing set release creates it. BOM import starts
each nest from it. **File > New** has no material yet, so it starts from the nest defaults.
Spacing you change in the same **Nest > Edit** stays. Plates with parts keep their spacing,
and so does any plate you've edited; only an untouched empty last plate follows.
