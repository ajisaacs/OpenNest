# Part symmetry

**View > Symmetry** in the CAD Converter checks the shown part for mirror symmetry and draws each
line of symmetry as a centerline, with the result in words in the preview's corner. It only shows:
nothing is stored on the drawing or in a `.nest`, and nesting and cutting do not read it. The same
finder decides which flat [tread plate](tread-plate.md) parts need their tread side set.

`SymmetryFinder` (Core, `Symmetry/`) works on what is cut, as the view's roles, filters and
exclusions leave it. Etch marks do not count.

- **Center.** Every line of symmetry passes through the centroid of the cut length. Edges lying
  along each other, exactly or within half the tolerance, count as one, and how an edge is split
  into entities does not matter.
- **Angles.** `AngularHarmonic` sums the geometry around the center. A line of symmetry can only
  lie at the angles the strongest harmonics allow, up to 64 lines, or 360 when no harmonic up to 64
  is there at all (a gear).
- **Proof.** Each angle is accepted only when every edge, mirrored, lands on an edge within the
  tolerance: 0.005 in or 0.1 mm, and never more than 1/500 of the part's radius. The harmonics
  only propose; they never decide.
- **Round parts** mirror across any line through the center (`IsRound`), so two are drawn: along
  and across the first bend, or level and upright.
- **Bends** never add or remove a line. A line across which every bend has a bend with the same
  direction and angle is drawn full strength, any other fainter, and the summary says so.

A drawing holding several parts is checked as one; separate it first. Rotational symmetry without
a mirror line (a parallelogram) is reported as no line of symmetry.
