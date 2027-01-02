using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.CNC.Reading;

/// <summary>
/// A posted program as a reader found it: sheets, the parts on each in the order they are cut,
/// and every cut with its sheet-absolute moves. Dialect-neutral, so one nest builder and one
/// comparison serve every reader.
/// </summary>
public sealed class PostedProgram
{
    /// <summary>The file or stream the program came from, for messages.</summary>
    public string SourceName { get; set; } = "";

    /// <summary>
    /// The SHA-256 of the exact bytes parsed, as lowercase hex, when the program was read from a
    /// file (<see cref="PostedProgramFiles.Read"/>); blank otherwise. Tells whether the file
    /// changed after it was read (<see cref="PostedProgramFiles.ChangedSince"/>).
    /// </summary>
    public string Sha256 { get; set; } = "";

    /// <summary>The nest or job name the program's header gives; blank when it gives none.</summary>
    public string Name { get; set; } = "";

    public Units Units { get; set; } = Units.Inches;

    /// <summary>The material name, from the post's material table; the code itself when no row has it.</summary>
    public string MaterialName { get; set; } = "";

    /// <summary>The machine's material code as written, such as "MSN"; blank when none.</summary>
    public string MaterialCode { get; set; } = "";

    /// <summary>The assist gas the material code names through a gas row ("N2", "O2", "Air"); blank when unknown.</summary>
    public string AssistGas { get; set; } = "";

    /// <summary>Sheet thickness in the program's units; 0 when not written.</summary>
    public double Thickness { get; set; }

    public List<PostedSheet> Sheets { get; } = new();

    /// <summary>Lines the reader did not understand, or understood only partly.</summary>
    public List<PostedProgramWarning> Warnings { get; } = new();

    /// <summary>
    /// Dialect differences that are understood and harmless, such as a code another program
    /// writes and this post does not (each kind once, with its first line).
    /// </summary>
    public List<PostedProgramWarning> Notes { get; } = new();

    public void Warn(int line, string message) => Warnings.Add(new PostedProgramWarning(line, message));

    /// <summary>Records a note once per <paramref name="message"/>.</summary>
    public void Note(int line, string message)
    {
        if (!Notes.Any(note => note.Message == message))
            Notes.Add(new PostedProgramWarning(line, message));
    }
}

/// <summary>A line number (1-based; 0 for the whole file) and what about it.</summary>
public sealed record PostedProgramWarning(int Line, string Message)
{
    public override string ToString() => Line > 0 ? $"line {Line}: {Message}" : Message;
}

/// <summary>One sheet layout, cut <see cref="Quantity"/> times.</summary>
public sealed class PostedSheet
{
    /// <summary>The sheet's X extent, as <c>Plate.Size.Length</c>.</summary>
    public double Length { get; set; }

    /// <summary>The sheet's Y extent, as <c>Plate.Size.Width</c>.</summary>
    public double Width { get; set; }

    public int Quantity { get; set; } = 1;

    /// <summary>The line the sheet starts on.</summary>
    public int FirstLine { get; set; }

    /// <summary>Parts in cut order. A part whose <see cref="PostedPart.IsSheetCuts"/> holds cuts no part owns.</summary>
    public List<PostedPart> Parts { get; } = new();

    /// <summary>Every cut in the order the program makes it.</summary>
    public IEnumerable<PostedCut> Cuts => Parts.SelectMany(part => part.Cuts);
}

/// <summary>One placed part: its cuts in the order they are made.</summary>
public sealed class PostedPart
{
    /// <summary>The part's name from the program (a file name, without folder or extension); blank when none.</summary>
    public string Name { get; set; } = "";

    /// <summary>The program's own part number on its sheet (CI Fiber <c>V.E.R4</c>); 0 when none.</summary>
    public int Number { get; set; }

    /// <summary>
    /// True for cuts that belong to no part: sheet cut-offs, common-line shared cuts, or anything
    /// outside every part. Kept in place so the cut order stays whole.
    /// </summary>
    public bool IsSheetCuts { get; set; }

    public List<PostedCut> Cuts { get; } = new();
}

public enum PostedCutKind
{
    /// <summary>A closed or open through cut made with compensation: a part's outside, hole or remainder.</summary>
    Through,

    /// <summary>An etch or scribe mark.</summary>
    Mark,

    /// <summary>A cut made on the beam centerline with no compensation, such as a cut-off or a shared common-line cut.</summary>
    Open,
}

public enum PostedCompensation
{
    None,

    /// <summary>G41: the beam left of travel.</summary>
    Left,

    /// <summary>G42: the beam right of travel.</summary>
    Right,
}

/// <summary>
/// One pierce and everything cut from it until the beam goes off. <see cref="Moves"/> start at
/// <see cref="Pierce"/>, are sheet-absolute and are <see cref="LinearMove"/> or <see cref="ArcMove"/>
/// with their layer set: <see cref="LayerType.Leadin"/>, <see cref="LayerType.Cut"/>,
/// <see cref="LayerType.Leadout"/> (past the point a closed contour closes on) or
/// <see cref="LayerType.Scribe"/> for marks.
/// </summary>
public sealed class PostedCut
{
    public PostedCutKind Kind { get; set; }

    /// <summary>Where the rapid before the cut ends: the pierce point.</summary>
    public Vector Pierce { get; set; }

    public List<Motion> Moves { get; } = new();

    /// <summary>The cutting condition as written (CI Fiber macro name such as "L4"); blank when none.</summary>
    public string Condition { get; set; } = "";

    public PostedCompensation Compensation { get; set; }

    /// <summary>The restart label the program gives the cut; 0 when none.</summary>
    public int RestartLabel { get; set; }

    /// <summary>True when the program raises the head before the rapid to this cut.</summary>
    public bool RaisedBefore { get; set; }

    /// <summary>
    /// True when the program locks or unlocks the head height before or during this cut (a
    /// cut-off's overcut past the far sheet edge). Where the lock starts and ends is not kept, so
    /// <see cref="PostedNestBuilder"/> leaves such a cut out of the rebuilt nest rather than post
    /// it unlocked.
    /// </summary>
    public bool HeadHeightLocked { get; set; }

    /// <summary>
    /// Where the program locks (<c>Lock</c>) or unlocks the head height: before the move at
    /// <c>Before</c> in <see cref="Moves"/> (its count: after the last move; -1: before the pierce).
    /// </summary>
    public List<(int Before, bool Lock)> HeadLocks { get; } = new();

    /// <summary>
    /// How far the program lifts the head after the cut, in millimeters, when it sets that itself;
    /// null when the material's lift is used, and not a number when the value cannot be read.
    /// </summary>
    public double? LiftAfter { get; set; }

    /// <summary>The line the cut starts on (its label or first macro).</summary>
    public int FirstLine { get; set; }

    /// <summary>Where the beam goes off.</summary>
    public Vector End => Moves.Count > 0 ? Moves[^1].EndPoint : Pierce;

    /// <summary>The moves on <paramref name="layer"/>.</summary>
    public IEnumerable<Motion> MovesOn(LayerType layer) => Moves.Where(move => LayerOf(move) == layer);

    public static LayerType LayerOf(Motion move) => move switch
    {
        LinearMove line => line.Layer,
        ArcMove arc => arc.Layer,
        _ => LayerType.Cut,
    };
}

/// <summary>A file that cannot be read as a program at all.</summary>
public sealed class PostedProgramReadException : Exception
{
    public PostedProgramReadException(string message)
        : base(message) { }

    public PostedProgramReadException(string message, Exception cause)
        : base(message, cause) { }
}
