namespace OpenNest.Desktop;

/// <summary>The cutting settings editor's tooltips, the same in both desktops.</summary>
public static class CuttingSettingsTips
{
    public const string LeadTabs =
        "Outside: each part's perimeter. Holes: inner contours and circles.";

    public const string RoundLeadInAngles =
        "Snaps each lead-in's angle to a multiple of this many degrees.";

    public const string SupportTabs =
        "Plan Cutting tabs the parts chosen below; a tabbed part stays in the sheet on its tab.";

    public const string TabSupportGrid =
        "Plan Cutting tabs each part that would tip once cut free, "
        + "and its tab holds it wherever the tab goes. "
        + "A plate with no support bed tabs by the size range instead.";

    public const string TabBySize =
        "Ignores the support grid: tabs every part whose narrow side is in the range below.";

    public const string TabSizeRange =
        "By size, or on a plate with no support bed, "
        + "parts whose narrow side is in this range are tabbed. "
        + "The narrow side of the part's smallest bounding box, at any angle, "
        + "so its rotation does not matter. "
        + "A maximum of 0 tabs none.";

    public const string SliceSlugs =
        "Plan Cutting first cuts each cutout slug that would tip along the support grid's lines, "
        + "stopping a kerf short of the cutout, so its pieces drop between the supports.";

    public const string LabelMode =
        "Plan Cutting etches each part's number in the label box set in the CAD Converter, "
        + "alone or with each bend's group letter beside its bend line "
        + "(A across the grain, B with it, then C and on). "
        + "Down bends get no letter. "
        + "Parts with no label box get no part number.";

    public const string BendLabelHeight =
        "The largest circle, across, a bend group letter is etched in, at least 1/4 inch (6 mm). "
        + "Where it does not fit, the standard smaller sizes are tried "
        + "(3/8 and 1/4 inch, or 9 and 6 mm). "
        + "0 tries 1/2 inch (12 mm) first.";

    public const string GrainMarks =
        "Before anything on the sheet is cut, "
        + "etches a line with a barb at each end along the plate's grain "
        + "in the edge spacing of every drop the cut-offs free from the sheet, "
        + "so a drop cut down again still shows which way its grain runs "
        + "and no part nested on it later is etched.";

    public const string PierceClearance =
        "How far each pierce stays from the contour it leads into.";

    public const string PierceDiameter =
        "Diameter of the crater a pierce blows through the plate. "
        + "Each pierce keeps half of it from all part material.";

    public const string HeatStartLimit =
        "Before each part (or each line of a large grid), "
        + "Plan Cutting estimates how far the sheet where it starts has warmed "
        + "from the parts already cut. "
        + "Above this rise it goes to the nearest part that is cooler, "
        + "or the coolest when none is. "
        + "A move across parts already cut raises the head. "
        + "The estimate is uncalibrated: compare settings rather than trusting the degrees. "
        + "0 orders the parts by travel alone.";

    public const string LongRapidRaise =
        "Plan Cutting marks every rapid it plans that is longer than this "
        + "to raise the head clear of warped plate, "
        + "and the post writes its safety head raise before each one. "
        + "Shorter rapids keep the post's usual raise. "
        + "0 turns it off.";
}
