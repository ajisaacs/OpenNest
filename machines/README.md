# Machine configurations

Ready-made machines to import into OpenNest, so you don't have to enter every material and
thickness by hand.

**These are starting points, not proven cutting data.** Kerf, feeds, leads and gas depend on
your machine, its power, nozzle and material. Check every value you'll use, then make a test cut.

| File | Machine | Units | Materials | Post | Status |
|---|---|---|---|---|---|
| [cincinnati-ci-fiber-8kw.json](cincinnati-ci-fiber-8kw.json) | Cincinnati CI Fiber, 8 kW fiber laser | inches | Mild steel (A36, HR), stainless 304, aluminum 5052 | Cincinnati CI Fiber | Values set on one machine's control in December 2026; kerf and cut times not measured |
| [cincinnati-cl-707-4kw.json](cincinnati-cl-707-4kw.json) | Cincinnati CL-707, 4 kW CO2 laser | inches | Mild steel (CR, HR P&O, HR), stainless 304, aluminum 5052 | Cincinnati CL-707 | From Cincinnati's published settings (EM-512, 2005); not confirmed by test cuts |
| [cincinnati-cl-960-6kw.json](cincinnati-cl-960-6kw.json) | Cincinnati CL-960, 6 kW fiber laser | inches | Mild steel (A36, HR), stainless 304, aluminum 5052 | Cincinnati CL-707 (covers the CL-900 series) | From Cincinnati's published [CL-960 parameter tables](https://wwwassets.e-ci.com/PDF/Preinstallation/Laser/cl-960-cutting-parameters.pdf) (2016); not confirmed by test cuts |
| [hypertherm-hpr260xd-edge-pro.json](hypertherm-hpr260xd-edge-pro.json) | Hypertherm HPR260XD plasma, EDGE Pro (Phoenix) control | inches | Mild steel (A36, HR), stainless 304 | Hypertherm Phoenix | Values from the Hypertherm Phoenix post's cut table and Hypertherm's cut chart; the post hasn't been run on a machine yet |

Kerf, gas, feeds and pierce times come from the source in the table. The lasers' pierce
times include cooling and the dwell before the cut.

- **Processes:** where Cincinnati's tables give more than one way to cut a thickness, such as another
  gas or nozzle, each is on the thickness's **Cut Profiles** tab. Pick one per nest in the status bar. The
  first is the default, and uses the thickness's own values.
- **CL-707:** mild steel is set up for oxygen, except 20 and 22 ga, which use nitrogen. From 18 ga to
  1/4", nitrogen is a second profile with its own lead-ins. EM-512 prints its 18 ga feed as 290 in/min;
  the file has 390, which matches the rest of that table. HR covers
  5/8" and up. Pierce times are for the normal pierce (`G84`), not rapid pierce. Lead-ins are from
  EM-512 too. No sheet sizes are listed, so add the ones you stock.
- **CL-960:** mild steel is set up for nitrogen up to 1/4" and oxygen above that. Profiles add air,
  oxygen and, with the 062 shr nozzle, nitrogen for a better edge. They all use the 194 mm lens and
  the same leads, since Cincinnati lists none. The acceleration is
  for the 6 x 12 ft machine; the 5 x 10 ft one is faster (1.35 G, or 521 in/s²).
- **CI Fiber:** the control cuts with its own material library, so the feeds, pierce times and kerf here
  only drive OpenNest's cut times, spacing and common lines; changing them doesn't change the cut. Mild steel is set up
  for nitrogen, except 5/16" and 1/2" and up, which use oxygen. From 3/16" to 3/8", oxygen is a second
  profile. The control lists metric thicknesses, and each gauge has its nearest one (20 ga has 1 mm).
  Where the library leaves the cutting kerf at 0, the file has its general kerf. Acceleration and rapid
  speed are the control's axis limits, so real times will be somewhat longer. Leads are straight, like
  those in the vendor's own programs.
- **CI Fiber material codes:** the post comes with a code for each material here. If its settings were
  saved in version 0.9.0 or earlier, they keep their own list: add `Mild Steel, O2` with code `MS`, or
  mild steel cut with oxygen names the nitrogen library, and `Aluminum` with code `AL`, or the post
  refuses it.
- **HPR260XD:** kerf, feeds and pierce times come from the Hypertherm Phoenix post for the amperage
  each nest is cut with, so pick the amperage in the status bar; the values here are the post's
  defaults. Part and edge spacing follow Hypertherm's separations. Enter your table's rapid speed
  and acceleration, and set up its slats.
- **All three lasers:** the cut-off settings and densities, and the CL-960's and CI Fiber's leads and sheet sizes, are typical
  values, not Cincinnati's. The HPR260XD's leads, cut-off settings and densities are typical values too.

Cut-offs also cut the short pieces between parts: the lasers' minimum length of 0.2" suits parts 0.25"
or more apart. If you nest closer, set **Min Segment** below your part spacing less twice the **Part
Clearance**. On the HPR260XD the part clearance is as wide as the part spacing, to keep pierces away
from parts, so only gaps wider than that are cut.

## Import one

1. In OpenNest, open **Tools > Machine Configuration...** and click **Import...**. It opens on
   these files, which are installed with OpenNest.
2. Pick the file, check the values, then click **Save**.

If a file isn't there, your version is older than the file: open it above, download it
(**Download raw file**) and pick it from where you saved it.

Importing always adds a new machine; it never replaces one you have.

## What a file doesn't include

- **Post settings.** A file names its post, but the post's own settings (cut libraries, macros,
  machine options) are separate. Set those up before you post.
- **Tabs, part labels and grain marks.** Until you set them on each thickness's **Tabs & Pierce**
  tab, OpenNest uses the settings last used on your PC.
- **Support bed and clamps**, which depend on how your machine is set up.

## Add yours

1. In **Tools > Machine Configuration...**, select the machine and click **Export...**.
2. Name the file `maker-model.json`, in lowercase, and give the machine its make and model as its name.
3. Remove anything specific to your shop, such as customer names and private material names.
4. Include kerf, gas, leads, feeds and pierce times for every thickness you can, so others don't
   have to type them. Don't add the manufacturer's documents themselves.
5. Add a row to the table above, saying whether the values have been used in production.
6. Run `dotnet test tests/OpenNest.Tests/OpenNest.Tests.csproj --filter MachineLibraryTests`,
   then open a pull request.
