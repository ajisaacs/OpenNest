using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using OpenNest.Engine;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Math;
using OpenNest.Undo;

namespace OpenNest.Forms
{
    /// <summary>A drawing offered as a filler part, with its share of a set.</summary>
    public sealed class FillerRow
    {
        /// <summary>The largest ratio taken, far past any real one.</summary>
        public const int MaxRatio = 999;

        private int ratio = 1;

        public FillerRow(Drawing drawing)
        {
            Drawing = drawing ?? throw new ArgumentNullException(nameof(drawing));
        }

        public Drawing Drawing { get; }

        public bool Picked { get; set; }

        public string DrawingName => Drawing.Name;

        public int Required => Drawing.Quantity.Required;

        public int Nested => Drawing.Quantity.Nested;

        /// <summary>Copies of the part in one set.</summary>
        public int Ratio
        {
            get => ratio;
            set => ratio = value is >= 1 and <= MaxRatio
                ? value
                : throw new ArgumentOutOfRangeException(nameof(value), RatioError);
        }

        /// <summary>What a refused ratio tells the user.</summary>
        public static string RatioError => $"Enter a whole number from 1 to {MaxRatio}.";

        /// <summary>Reads a typed ratio; false for anything <see cref="Ratio"/> refuses.</summary>
        public static bool TryParseRatio(string text, out int ratio) =>
            int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out ratio)
            && ratio is >= 1 and <= MaxRatio;

        /// <summary>The part as the search takes it, turned only as its drawing allows. Priority
        /// is left out: the ratio says how the fillers share the space.</summary>
        internal FillerPart ToFiller() => new(
            new NestItem
            {
                Drawing = Drawing,
                RotationStart = Drawing.Constraints.StartAngle,
                RotationEnd = Drawing.Constraints.EndAngle,
                StepAngle = Drawing.Constraints.StepAngle,
            },
            Ratio);
    }

    /// <summary>
    /// One part's <b>Room for</b> count, ready to run. It holds the plates as they were chosen, so
    /// <see cref="Run"/> can work off the UI thread while the nest is left alone.
    /// </summary>
    public sealed class FillerRoomCount
    {
        private readonly IReadOnlyList<Plate> plates;
        private readonly string strategy;

        internal FillerRoomCount(FillerRow row, bool oneOfSeveralPlates,
            IReadOnlyList<Plate> plates, string strategy)
        {
            Row = row;
            OneOfSeveralPlates = oneOfSeveralPlates;
            this.plates = plates;
            this.strategy = strategy;
        }

        public FillerRow Row { get; }

        /// <summary>True when the count leaves out other plates that could be filled.</summary>
        internal bool OneOfSeveralPlates { get; }

        /// <summary>The copies <b>Fill</b> places with only this part ticked.</summary>
        public int Run(CancellationToken token)
        {
            var filler = Row.ToFiller() with { Ratio = 1 };
            var result = FillerSearch.Run(plates, new[] { filler }, strategy, null, null, token);
            return result.Layout.Placed().GetValueOrDefault(Row.Drawing);
        }
    }

    /// <summary>
    /// Nest > Fill Remaining Space without its windows: which drawings and plates can be used,
    /// what the user is told, and the one undoable step that keeps the result.
    /// </summary>
    public sealed class FillRemainingSpace
    {
        /// <summary>The command's name, on its windows and its undo record.</summary>
        public const string Title = "Fill Remaining Space";

        /// <summary>The slower search that also moves the parts already placed.</summary>
        public const string RenestTitle = "Renest with Fillers";

        /// <summary>The most parts the unfinished order warning names; it must fit a screen.</summary>
        private const int MostNamed = 10;

        /// <summary>The most <b>Room for</b> counts worth running at once. Each already spreads
        /// over several cores and the slowest part sets the finish, so more gain nothing.</summary>
        private const int MostCountsAtOnce = 4;

        /// <summary>Processor threads one count keeps busy.</summary>
        private const int ThreadsPerCount = 4;

        private readonly Nest nest;
        private readonly Plate currentPlate;
        private readonly bool hasOtherPlates;

        /// <summary>The finished counts, null for one that failed, for each row and choice of
        /// plates: switching <see cref="ThisPlateOnly"/> back shows them again.</summary>
        private readonly Dictionary<(FillerRow Row, bool OneOfSeveralPlates), int?> rooms = new();

        private bool thisPlateOnly;

        /// <param name="currentPlate">The plate shown; <see cref="ThisPlateOnly"/> fills it.</param>
        public FillRemainingSpace(Nest nest, Plate currentPlate)
        {
            this.nest = nest ?? throw new ArgumentNullException(nameof(nest));
            this.currentPlate = currentPlate;
            hasOtherPlates = nest.Plates.Any(plate =>
                !ReferenceEquals(plate, currentPlate) && PlateLeftoverFill.CanFill(plate));
            var skipped = new List<string>();
            var rows = new List<FillerRow>();
            foreach (var drawing in nest.Drawings)
            {
                if (WhyNotAFiller(drawing) is { } reason)
                    skipped.Add($"{drawing.Name} is not listed: {reason}.");
                else
                    rows.Add(new FillerRow(drawing));
            }
            Rows = rows;
            SkippedDrawings = skipped;
        }

        /// <summary>True when the fill can use a plate of <paramref name="nest"/>.</summary>
        public static bool CanFill(Nest nest) =>
            nest?.Plates.Any(PlateLeftoverFill.CanFill) == true;

        /// <summary>The drawings that can be fillers, in the nest's order.</summary>
        public IReadOnlyList<FillerRow> Rows { get; }

        /// <summary>A sentence for each drawing left out of <see cref="Rows"/>.</summary>
        public IReadOnlyList<string> SkippedDrawings { get; }

        public bool CanFillThisPlate => PlateLeftoverFill.CanFill(currentPlate);

        /// <summary>Fills only the plate shown; stays off when it cannot be filled.</summary>
        public bool ThisPlateOnly
        {
            get => thisPlateOnly;
            set => thisPlateOnly = value && CanFillThisPlate;
        }

        public bool HasFillers => Picked.Any();

        private IEnumerable<FillerRow> Picked => Rows.Where(row => row.Picked);

        /// <summary>A sentence for each plate that holds parts but cannot be filled; none with
        /// <see cref="ThisPlateOnly"/>.</summary>
        public IReadOnlyList<string> SkippedPlates => ThisPlateOnly
            ? Array.Empty<string>()
            : nest.Plates
                .Select((plate, index) => (Plate: plate, Number: index + 1))
                .Where(p => PlateLeftoverFill.HasParts(p.Plate)
                    && !PlateLeftoverFill.CanFill(p.Plate))
                .Select(p => $"Plate {p.Number} is not filled: {WhyNotFilled(p.Plate)}.")
                .ToList();

        /// <summary>
        /// Warns that parts on the order, other than the fillers, still have to be placed and
        /// may need the space; null when every one is placed.
        /// </summary>
        public string UnfinishedOrderWarning()
        {
            var fillers = Picked.Select(row => row.Drawing).ToHashSet();
            var missing = nest.Drawings
                .Where(d => !d.IsCutOff && d.Quantity.Remaining > 0 && !fillers.Contains(d))
                .Select(d => $"{d.Name}: {d.Quantity.Remaining} of {d.Quantity.Required} "
                    + "not placed")
                .ToList();
            if (missing.Count > MostNamed)
            {
                var more = missing.Count - MostNamed + 1;
                missing.RemoveRange(MostNamed - 1, more);
                missing.Add($"and {more} more drawings");
            }
            return missing.Count == 0
                ? null
                : "The order is not all placed yet:\n\n" + string.Join("\n", missing)
                    + "\n\nFilling now may use the space these parts need. Fill anyway?";
        }

        /// <summary>How many <b>Room for</b> counts to run at once on a computer with
        /// <paramref name="processors"/> threads.</summary>
        public static int CountsAtOnce(int processors) =>
            System.Math.Clamp(processors / ThreadsPerCount, 1, MostCountsAtOnce);

        /// <summary>The next <b>Room for</b> count to run on the chosen plates, ticked parts
        /// first; null when every part has one or is among <paramref name="running"/>. Counts of
        /// different parts can run at the same time.</summary>
        public FillerRoomCount NextRoomCount(string strategy, IEnumerable<FillerRow> running)
        {
            var busy = running.ToHashSet();
            var row = Rows
                .Where(r => !busy.Contains(r) && !rooms.ContainsKey((r, OneOfSeveralPlates)))
                .OrderByDescending(r => r.Picked)
                .FirstOrDefault();
            return row == null
                ? null
                : new FillerRoomCount(row, OneOfSeveralPlates, PlatesToSearch(), strategy);
        }

        /// <summary>Records what <paramref name="count"/> came to; null when it failed.</summary>
        public void SetRoom(FillerRoomCount count, int? copies)
        {
            ArgumentNullException.ThrowIfNull(count);
            rooms[(count.Row, count.OneOfSeveralPlates)] = copies;
        }

        /// <summary>What <b>Room for</b> shows for <paramref name="row"/> on the chosen plates:
        /// the count, "..." until it is known, or "?" when it failed.</summary>
        public string RoomText(FillerRow row) =>
            !rooms.TryGetValue((row, OneOfSeveralPlates), out var copies) ? "..."
            : copies?.ToString(CultureInfo.CurrentCulture) ?? "?";

        private bool OneOfSeveralPlates => ThisPlateOnly && hasOtherPlates;

        /// <summary>Finds the most sets of the ticked parts that fit. Changes nothing, so it can
        /// run off the UI thread while the nest is left alone.</summary>
        public FillerFillResult Run(string strategy, IProgress<NestProgress> progress,
            CancellationToken token) =>
            FillerSearch.Run(PlatesToSearch(), Fillers(), strategy, progress, null, token);

        /// <summary>What <paramref name="result"/> places, such as "8 sets: 8 Bracket A + 8
        /// Bracket B, 1 extra Bracket B", or "14 Bracket A" for one filler. Counts are totals
        /// over every copy of a plate.</summary>
        public string Describe(FillerFillResult result)
        {
            ArgumentNullException.ThrowIfNull(result);
            return Describe(result.Layout.Placed(), result.Sets);
        }

        /// <summary>As <see cref="Describe(FillerFillResult)"/>, for a renest.</summary>
        public string Describe(FillerRenestResult result)
        {
            ArgumentNullException.ThrowIfNull(result);
            return Describe(result.Placed, result.Sets);
        }

        private string Describe(IReadOnlyDictionary<Drawing, int> placed, int sets)
        {
            var fillers = Fillers();
            string Counted(FillerPart filler, int count) => $"{count} {filler.Item.Drawing.Name}";
            if (fillers.Count == 1)
                return Counted(fillers[0], placed.GetValueOrDefault(fillers[0].Item.Drawing));

            int Extra(FillerPart filler) =>
                placed.GetValueOrDefault(filler.Item.Drawing) - sets * filler.Ratio;
            var extra = fillers.Where(f => Extra(f) > 0).ToList();
            if (sets == 0)
                return "No whole set: "
                    + string.Join(" + ", extra.Select(f => Counted(f, Extra(f))));

            var whole = string.Join(" + ", fillers.Select(f => Counted(f, sets * f.Ratio)));
            var text = $"{sets} {(sets == 1 ? "set" : "sets")}: {whole}";
            return text + string.Concat(extra.Select(
                f => $", {Extra(f)} extra {f.Item.Drawing.Name}"));
        }

        /// <summary>True when a plate being filled can be renested with the fillers.</summary>
        public bool CanRenest => PlatesToSearch().Any(plate =>
            PlateLeftoverFill.HasParts(plate) && FillerRenest.WhyNot(plate) == null);

        /// <summary>A sentence for each plate being filled that a renest leaves as it is.</summary>
        public IReadOnlyList<string> PlatesNotRenested => PlatesToSearch()
            .Select((plate, index) => (Plate: plate, Number: index + 1))
            .Where(p => PlateLeftoverFill.CanFill(p.Plate))
            .Select(p => (p.Number, Reason: FillerRenest.WhyNot(p.Plate)))
            .Where(p => p.Reason != null)
            .Select(p => $"Plate {p.Number} can't be renested: it {p.Reason}.")
            .ToList();

        /// <summary>Nests the parts already placed again together with the ticked parts, to fit
        /// more sets than <paramref name="quick"/>. Changes nothing, so it can run off the UI
        /// thread. Canceling <paramref name="stop"/> returns the best so far.</summary>
        public FillerRenestResult Renest(FillerFillResult quick, FillerRenest.Solver solve,
            CancellationToken stop) =>
            FillerRenest.Run(PlatesToSearch(), Fillers(), quick, solve, stop);

        /// <summary>Why <paramref name="result"/> holds no new layout: stopped, no room or an
        /// engine error, and that the fill is still there.</summary>
        public string NoBetterMessage(FillerRenestResult result)
        {
            ArgumentNullException.ThrowIfNull(result);
            var why = RenestErrors(result).ToList();
            if (result.Stopped)
                why.Insert(0, "Stopped before a layout with more parts was found.");
            else if (why.Count == 0)
                why.Add("No layout with more parts was found.");
            return string.Join("\n", why)
                + "\n\nThe fill you just reviewed is still there to keep.";
        }

        /// <summary>What the review of a renest says below its counts.</summary>
        public IReadOnlyList<string> RenestNotes(FillerRenestResult result, FillerFillResult quick)
        {
            ArgumentNullException.ThrowIfNull(result);
            var numbers = result.Plates.Select(p => nest.Plates.IndexOf(p.Plate) + 1)
                .Select(number => number.ToString(CultureInfo.CurrentCulture))
                .ToList();
            var plates = numbers.Count == 1 ? "Plate" : "Plates";
            return new[]
                {
                    $"Without moving parts it was {Describe(quick)}. Discard goes back to that.",
                    $"{plates} {Join(numbers, "and")}: the parts already there moved too, and are "
                        + "counted as placed above.",
                }
                .Concat(RenestErrors(result))
                .ToList();
        }

        private IEnumerable<string> RenestErrors(FillerRenestResult result) =>
            result.Errors.Select(e =>
                $"Plate {nest.Plates.IndexOf(e.Plate) + 1} could not be renested: {e.Error}");

        /// <summary>The job options of a renest: one sheet, turned as the nest asks.</summary>
        public NestJobOptions RenestOptions => new(maxPlates: 1, salvageRate: 0)
        {
            PartOrientation = nest.PartOrientation,
        };

        /// <summary>Says that nothing was placed, and why.</summary>
        public string NothingFitsMessage()
        {
            var names = Join(Picked.Select(row => row.DrawingName).ToList(), "or");
            var numbers = nest.Plates
                .Select((plate, index) => (Plate: plate, Number: index + 1))
                .Where(p => IsSearched(p.Plate) && PlateLeftoverFill.CanFill(p.Plate))
                .Select(p => p.Number.ToString(CultureInfo.CurrentCulture))
                .ToList();
            var where = $"{(numbers.Count == 1 ? "plate" : "plates")} {Join(numbers, "and")}";
            return string.Join("\n\n", SkippedPlates.Prepend(
                $"Nothing was placed. No room was found for {names} on {where} "
                + "with the part spacing and edge spacing set there."));
        }

        /// <summary>The proposal to review and give to <see cref="Keep"/>.</summary>
        public CurrentPlatesProposal Propose(FillerFillResult result)
        {
            ArgumentNullException.ThrowIfNull(result);
            return CurrentPlatesNest.ProposeFill(nest, result.Layout);
        }

        /// <summary>As <see cref="Propose(FillerFillResult)"/>, for a renest.</summary>
        public CurrentPlatesProposal Propose(FillerRenestResult result)
        {
            ArgumentNullException.ThrowIfNull(result);
            return CurrentPlatesNest.ProposeRenest(nest, result);
        }

        /// <summary>
        /// Adds the proposal's parts to the plates as one undoable step, which also raises the
        /// Required of each part it placed past the order, so reports count no extra parts.
        /// Refuses, changing nothing, when a plate changed since the proposal.
        /// </summary>
        public void Keep(CurrentPlatesProposal proposal, PlateManager manager,
            Func<string, ChangeScope> beginChange)
        {
            ArgumentNullException.ThrowIfNull(proposal);
            ArgumentNullException.ThrowIfNull(manager);
            ArgumentNullException.ThrowIfNull(beginChange);
            using var change = beginChange(Title);
            change.MarkChanged();
            var filled = CurrentPlatesNest.Commit(proposal, nest, manager, allowInvalid: false,
                CancellationToken.None, out _);
            var placed = proposal.Leftover.Placed().Keys
                .Concat(proposal.Renested.SelectMany(r => r.Parts).Select(p => p.BaseDrawing))
                .ToHashSet();
            RaiseRequired(Picked.Select(row => row.Drawing).Where(placed.Contains));
            // Stay on the plate shown when it received parts.
            if (filled.Count > 0 && !filled.Contains(currentPlate))
                manager.LoadAt(nest.Plates.IndexOf(filled[0]));
            change.Complete();
        }

        private static void RaiseRequired(IEnumerable<Drawing> drawings)
        {
            foreach (var drawing in drawings)
                drawing.Quantity.Required =
                    System.Math.Max(drawing.Quantity.Required, drawing.Quantity.Nested);
        }

        private List<FillerPart> Fillers() => Picked.Select(row => row.ToFiller()).ToList();

        /// <summary>
        /// Every plate in the nest's order, as the search names a plate by its place in the list.
        /// With <see cref="ThisPlateOnly"/> a blank sheet stands in for each other plate: the
        /// search passes over sheets without parts, and the plate shown keeps its number.
        /// </summary>
        internal IReadOnlyList<Plate> PlatesToSearch() =>
            nest.Plates.Select(plate => IsSearched(plate) ? plate : new Plate()).ToList();

        private bool IsSearched(Plate plate) =>
            !ThisPlateOnly || ReferenceEquals(plate, currentPlate);

        private static string WhyNotAFiller(Drawing drawing)
        {
            if (drawing.IsCutOff)
                return "it is a cut-off line";
            return drawing.Area > Tolerance.Epsilon ? null : "it has no area";
        }

        private static string WhyNotFilled(Plate plate) => plate.Outline != null
            ? "it is an outlined sheet"
            : "it holds cut-off lines that cannot be trimmed around new parts";

        /// <summary>"A", "A or B", "A, B or C".</summary>
        private static string Join(IReadOnlyList<string> items, string word) => items.Count < 2
            ? string.Concat(items)
            : $"{string.Join(", ", items.Take(items.Count - 1))} {word} {items[^1]}";
    }
}
