using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace OpenNest.IO.Bom;

/// <summary>Whether a BOM row can be imported, and if not, why.</summary>
public enum BomRowStatus
{
    /// <summary>Drawing found and every value set: the row is imported.</summary>
    Ready,

    /// <summary>Drawing found but the material is blank.</summary>
    NeedsMaterial,

    /// <summary>Drawing found but the thickness is blank, zero or negative.</summary>
    NeedsThickness,

    /// <summary>Drawing found but the quantity is below 1.</summary>
    NeedsQuantity,

    /// <summary>Drawing found but the BOM's quantity is not a whole number, and none was given for it.</summary>
    UnreadQuantity,

    /// <summary>No drawing file matches the row's file name.</summary>
    NoDrawing,

    /// <summary>More than one subfolder holds a drawing of the row's file name.</summary>
    SeveralDrawings,

    /// <summary>The BOM row has no file name.</summary>
    NoFileName,
}

/// <summary>
/// One BOM line as the import dialog shows and edits it: the values read
/// from the BOM, the drawing file it resolved to and whether it can be
/// imported. Changing Material, Thickness, Qty or the drawing file raises
/// <see cref="PropertyChanged"/> for that value and for the status.
/// </summary>
public class BomPartRow : INotifyPropertyChanged
{
    private string material;
    private double? thickness;
    private int? qty;
    private string dxfPath;
    private bool severalDrawings;

    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>The worksheet row this line was read from; the header is row 1.</summary>
    public int SheetRow { get; set; }

    public int? ItemNum { get; set; }

    public string FileName { get; set; }

    /// <summary>The quantity the BOM gave, unchanged by edits; null when blank or unread.</summary>
    public int? BomQty { get; set; }

    /// <summary>
    /// The BOM's quantity text when it is not a whole number ("12 EA", 2.9), unchanged by edits;
    /// null otherwise. The row has no quantity until one is given.
    /// </summary>
    public string UnreadQty { get; set; }

    /// <summary>
    /// The quantity to import. Set it only to a value accepted by
    /// <see cref="BomQuantity.TryParse"/>, or use <see cref="TrySetQuantity"/>.
    /// Setting it clears <see cref="QtyAssumed"/>.
    /// </summary>
    public int? Qty
    {
        get => qty;
        set
        {
            QtyAssumed = false;
            Set(ref qty, value);
        }
    }

    /// <summary>True while Qty is the 1 used for a blank BOM quantity.</summary>
    public bool QtyAssumed { get; set; }

    public string Description { get; set; }

    public string Material
    {
        get => material;
        set => Set(ref material, value);
    }

    public double? Thickness
    {
        get => thickness;
        set => Set(ref thickness, value);
    }

    /// <summary>The matched drawing file, or null when none was found.</summary>
    public string DxfPath
    {
        get => dxfPath;
        set => Set(ref dxfPath, value);
    }

    /// <summary>True when several subfolders hold a drawing of this name, so none was matched.</summary>
    public bool SeveralDrawings
    {
        get => severalDrawings;
        set => Set(ref severalDrawings, value);
    }

    /// <summary>
    /// True once the operator chose the drawing file by hand
    /// (<see cref="ChooseDrawing"/>); matching leaves such a row alone.
    /// </summary>
    public bool DrawingChosen { get; private set; }

    /// <summary>
    /// True when the drawing was matched in a subfolder of the drawings folder, which held
    /// none itself.
    /// </summary>
    public bool FromSubfolder { get; internal set; }

    public BomRowStatus Status
    {
        get
        {
            if (string.IsNullOrWhiteSpace(FileName))
                return BomRowStatus.NoFileName;
            if (string.IsNullOrWhiteSpace(DxfPath))
                return SeveralDrawings ? BomRowStatus.SeveralDrawings : BomRowStatus.NoDrawing;
            if (string.IsNullOrWhiteSpace(Material))
                return BomRowStatus.NeedsMaterial;
            if (Thickness is not double t || !double.IsFinite(t) || t <= 0)
                return BomRowStatus.NeedsThickness;
            if (Qty is not int q)
                return UnreadQty == null ? BomRowStatus.NeedsQuantity : BomRowStatus.UnreadQuantity;
            if (q < 1)
                return BomRowStatus.NeedsQuantity;
            return BomRowStatus.Ready;
        }
    }

    public string StatusText =>
        Status == BomRowStatus.UnreadQuantity ? $"Qty \"{UnreadQty}\" not read" : Describe(Status);

    /// <summary>
    /// True when the row has a drawing, so the operator can complete its
    /// values; rows without one can never be imported.
    /// </summary>
    public bool IsEditable =>
        Status is not (BomRowStatus.NoFileName or BomRowStatus.NoDrawing or BomRowStatus.SeveralDrawings);

    /// <summary>
    /// Makes <paramref name="path"/> the row's drawing file, whatever its file name matched.
    /// A row with no file name is named after the file.
    /// </summary>
    public void ChooseDrawing(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (string.IsNullOrWhiteSpace(FileName))
            FileName = System.IO.Path.GetFileNameWithoutExtension(path);
        DrawingChosen = true;
        FromSubfolder = false;
        SeveralDrawings = false;
        DxfPath = path;
        // The file name may have changed with an unchanged path.
        OnPropertyChanged(nameof(FileName));
    }

    /// <summary>
    /// Sets Qty from typed text when <see cref="BomQuantity.TryParse"/>
    /// accepts it; otherwise leaves the row unchanged and returns false.
    /// </summary>
    public bool TrySetQuantity(string text)
    {
        if (!BomQuantity.TryParse(text, out var value))
            return false;

        Qty = value;
        return true;
    }

    public static string Describe(BomRowStatus status) =>
        status switch
        {
            BomRowStatus.Ready => "Ready",
            BomRowStatus.NeedsMaterial => "Needs material",
            BomRowStatus.NeedsThickness => "Needs thickness",
            BomRowStatus.NeedsQuantity => "Needs quantity",
            BomRowStatus.UnreadQuantity => "Quantity not read",
            BomRowStatus.NoDrawing => "No drawing found",
            BomRowStatus.SeveralDrawings => "Several drawings found",
            BomRowStatus.NoFileName => "No file name",
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
        };

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;

        field = value;
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(StatusText));
    }

    private void OnPropertyChanged(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
