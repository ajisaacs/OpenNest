using System.Windows.Forms;
using OpenNest.Engine;
using OpenNest.Engine.Jobs;
using OpenNest.Forms;
using OpenNest.Forms.Commands;
using OpenNest.Geometry;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>Nest > Fill Remaining Space: its dialog, menu item, review and undo record.</summary>
public class FillRemainingSpaceTests
{
    private const string MenuName = "mnuNestFillRemainingSpace";

    /// <summary>Two 5 x 25 strips with a 5 x 5 Cover in the first cell of each.</summary>
    private static Nest Strips()
    {
        var nest = new Nest("undo");
        var cover = AddSquare(nest, "Cover", 5);
        cover.Quantity.Required = 2;
        AddSquare(nest, "Bracket A", 5);
        AddSquare(nest, "Bracket B", 5);
        AddSquare(nest, "Panel", 9);
        for (var i = 0; i < 2; i++)
        {
            var plate = nest.CreatePlate();
            plate.Size = new Size(5, 25);
            plate.PartSpacing = 0;
            plate.EdgeSpacing = new Spacing();
            plate.Parts.Add(new Part(cover, new Vector(0, 0)));
        }
        return nest;
    }

    private static Drawing AddSquare(Nest nest, string name, double side)
    {
        var drawing = new Drawing(name, UndoTestEnv.Square(side));
        nest.Drawings.Add(drawing);
        return drawing;
    }

    private static Drawing Find(Nest nest, string name) =>
        nest.Drawings.Single(d => d.Name == name);

    private static DataGridViewRow Row(FillRemainingSpaceForm form, string name) =>
        form.Grid.Rows.Cast<DataGridViewRow>()
            .Single(row => ((FillerRow)row.DataBoundItem!).DrawingName == name);

    private static void Tick(FillRemainingSpaceForm form, params string[] names)
    {
        foreach (var name in names)
            Row(form, name).Cells[0].Value = true;
    }

    private static Button Button(Form form, string name) =>
        (Button)form.Controls.Find(name, true).Single();

    private static void WithForm(Nest nest,
        Action<FillRemainingSpaceForm, FillRemainingSpace> body) =>
        StaTestThread.Run(() =>
        {
            var fill = new FillRemainingSpace(nest, nest.Plates[0]);
            using var form = new FillRemainingSpaceForm(fill);
            form.Show();
            body(form, fill);
        }, TimeSpan.FromMinutes(1), "The STA test did not complete.");

    [Fact]
    public void TheDialogListsThePartsAndFillsOnlyWithTickedOnes() => WithForm(
        Strips(), (form, fill) =>
    {
        Assert.Equal(new[] { "Fill", "Drawing", "Required", "Nested", "Room for", "Ratio" },
            form.Grid.Columns.Cast<DataGridViewColumn>().Select(c => c.HeaderText));
        Assert.Equal(new object?[] { false, "Cover", 2, 2, null, 1 },
            Row(form, "Cover").Cells.Cast<DataGridViewCell>().Select(c => c.Value));
        Assert.All(form.Grid.Columns.Cast<DataGridViewColumn>(),
            c => Assert.Equal(DataGridViewColumnSortMode.NotSortable, c.SortMode));
        Assert.False(Button(form, "fillButton").Enabled);

        Tick(form, "Bracket A");

        Assert.True(Button(form, "fillButton").Enabled);
        Assert.Equal("Bracket A", fill.Rows.Single(r => r.Picked).DrawingName);
        Assert.False(form.NotesPanel.Visible);
        form.ThisPlateBox.Checked = true;
        Assert.True(fill.ThisPlateOnly);
    });

    private static string Room(FillRemainingSpaceForm form, string name) =>
        (string)Row(form, name).Cells[4].FormattedValue!;

    [Fact]
    public void RoomForIsCountedWhileTheDialogIsOpenAndFollowsThePlatesChosen() => WithForm(
        Strips(), (form, fill) =>
    {
        PumpUntil(() => Room(form, "Panel") == "0" && !form.IsCounting, "the counts");
        Assert.Equal("8", Room(form, "Bracket A"));

        form.ThisPlateBox.Checked = true;
        Assert.Equal("...", Room(form, "Bracket A"));
        PumpUntil(() => Room(form, "Bracket A") == "4" && !form.IsCounting, "one plate's counts");

        form.ThisPlateBox.Checked = false;
        Assert.Equal("8", Room(form, "Bracket A"));
    });

    [Fact]
    public void AFailedCountShowsAQuestionMarkAndTheOthersGoOn() => WithForm(
        Strips(), (form, fill) =>
    {
        form.RunCount = (count, _) => count.Row.DrawingName == "Bracket A"
            ? throw new InvalidOperationException("no")
            : 7;

        PumpUntil(() => fill.Rows.All(r => Room(form, r.DrawingName) != "..."), "the counts");

        Assert.Equal("?", Room(form, "Bracket A"));
        Assert.Equal("7", Room(form, "Bracket B"));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClosingWaitsForTheRunningCountsToStop(bool close) => WithForm(
        Strips(), (form, _) =>
    {
        var runs = 0;
        var stopped = 0;
        form.CountsAtOnce = 3;
        form.RunCount = (_, token) =>
        {
            Interlocked.Increment(ref runs);
            token.WaitHandle.WaitOne();
            Thread.Sleep(100);
            Interlocked.Increment(ref stopped);
            throw new OperationCanceledException(token);
        };
        PumpUntil(() => Volatile.Read(ref runs) == 3, "the counts");

        if (close)
            form.Close();
        else
            form.Dispose();

        Assert.Equal(3, Volatile.Read(ref stopped));
        Application.DoEvents();
        Assert.Equal(3, Volatile.Read(ref runs));
    });

    [Fact]
    public void SeveralPartsAreCountedAtOnceAndNoPartTwice() => WithForm(
        Strips(), (form, fill) =>
    {
        var gate = new object();
        var running = new HashSet<string>();
        var most = 0;
        var twice = false;
        form.CountsAtOnce = 2;
        form.RunCount = (count, token) =>
        {
            var name = count.Row.DrawingName;
            lock (gate)
            {
                twice |= !running.Add(name);
                most = System.Math.Max(most, running.Count);
            }
            // A stopped count takes a moment to end, while the next ones start.
            Thread.Sleep(50);
            lock (gate)
                running.Remove(name);
            token.ThrowIfCancellationRequested();
            return 7;
        };
        PumpUntil(() => { lock (gate) return running.Count == 2; }, "two counts at once");

        form.ThisPlateBox.Checked = true;
        PumpUntil(() => !form.IsCounting, "the counts");

        Assert.All(fill.Rows, row => Assert.Equal("7", Room(form, row.DrawingName)));
        Assert.Equal(2, most);
        Assert.False(twice);
    });

    [Fact]
    public void ManyNotesScrollAndLeaveTheGridItsRoom()
    {
        var nest = Strips();
        for (var i = 1; i <= 30; i++)
            nest.Drawings.Add(new Drawing($"Mark & Label {i}", new OpenNest.CNC.Program()));
        WithForm(nest, (form, fill) =>
        {
            Assert.Equal(30, fill.SkippedDrawings.Count);
            Assert.True(form.NotesPanel.Visible);
            Assert.True(form.NotesPanel.VerticalScroll.Visible);
            Assert.InRange(form.NotesPanel.Height, 1, 72);
            Assert.True(form.Grid.Height > 150, $"The grid is {form.Grid.Height} high.");
            Assert.False(form.NotesLabel.UseMnemonic);

            form.Size = form.MinimumSize;
            Assert.True(form.Grid.Height > 80, $"The grid is {form.Grid.Height} high.");
        });
    }

    [Fact]
    public void ARatioBelowOneIsRefusedAndAWholeNumberIsTaken() => WithForm(
        Strips(), (form, fill) =>
    {
        var row = fill.Rows.Single(r => r.DrawingName == "Bracket A");
        form.Grid.CurrentCell = Row(form, "Bracket A").Cells[5];

        Assert.True(form.Grid.BeginEdit(true));
        form.Grid.EditingControl!.Text = "0";
        UndoTestEnv.Invoke(form.Grid, "ProcessEnterKey", Keys.Enter);
        Assert.Equal(1, row.Ratio);
        Assert.True(form.Grid.IsCurrentCellInEditMode);
        Assert.Equal("Enter a whole number from 1 to 999.",
            form.Controls.Find("statusLabel", true).Single().Text);

        form.Grid.EditingControl!.Text = "2";
        UndoTestEnv.Invoke(form.Grid, "ProcessEnterKey", Keys.Enter);
        Assert.Equal(2, row.Ratio);
    });

    [Fact]
    public void AnUnfinishedOrderAsksBeforeFilling()
    {
        var nest = Strips();
        Find(nest, "Cover").Quantity.Required = 5;
        WithForm(nest, (form, _) =>
        {
            var asked = new List<string>();
            var answer = false;
            form.ConfirmUnfinishedOrder = warning =>
            {
                asked.Add(warning);
                return answer;
            };
            Tick(form, "Bracket A");

            Button(form, "fillButton").PerformClick();
            Assert.Contains("Cover: 3 of 5 not placed", Assert.Single(asked));
            Assert.Equal(DialogResult.None, form.DialogResult);

            answer = true;
            Button(form, "fillButton").PerformClick();
            Assert.Equal(DialogResult.OK, form.DialogResult);
        });
    }

    [Fact]
    public void TheMenuItemFollowsAutoNestAndNeedsAnEditableNestWithAPlateToFill() =>
        UndoTestEnv.Run(env =>
        {
            var item = UndoTestEnv.MenuItem(env.Host, MenuName);
            var menu = UndoTestEnv.MenuItem(env.Host, "mnuNest").DropDownItems;
            var autoNest = UndoTestEnv.MenuItem(env.Host, "runAutoNestToolStripMenuItem");
            Assert.Equal("Fill Remaining Space...", item.Text);
            Assert.Equal(menu.IndexOf(autoNest) + 1, menu.IndexOf(item));
            Assert.True(item.Enabled);

            foreach (var plate in env.Nest.Plates.ToList())
                plate.Parts.Clear();
            env.Click("NestMenu_Opening");
            Assert.False(item.Enabled);
        }, Strips);

    [Fact]
    public void KeepingIsOneUndoStepHoldingThePartsAndTheRequiredCount() => UndoTestEnv.Run(env =>
    {
        string? summary = null;
        env.AssertOneUndoableEdit("Fill Remaining Space", () =>
        {
            UndoTestEnv.AcceptWhenShown<FillRemainingSpaceForm>(
                form => Tick(form, "Bracket A", "Bracket B"));
            UndoTestEnv.AcceptWhenShown<NestReviewForm>(form => summary = form.Summary);

            env.Click("FillRemainingSpace_Click");
            PumpUntil(() => env.Editor.History.UndoCount == 1 && IsIdle(env), "the fill");

            Assert.All(env.Nest.Plates.Take(2), plate => Assert.Equal(5, plate.Parts.Count));
            Assert.Equal(4, Find(env.Nest, "Bracket A").Quantity.Required);
            Assert.Equal(4, Find(env.Nest, "Bracket B").Quantity.Required);
            Assert.Equal(2, Find(env.Nest, "Cover").Quantity.Required);
        });
        Assert.Contains("4 sets: 4 Bracket", summary);
    }, Strips);

    /// <summary>A 5 x 25 sheet whose Cover stands half a cell in: a fill places 3 brackets
    /// beside it, a renest 4.</summary>
    private static Nest Wasteful()
    {
        var nest = Strips();
        nest.Plates.RemoveAt(1);
        nest.Plates[0].Parts.Clear();
        nest.Plates[0].Parts.Add(new Part(Find(nest, "Cover"), new Vector(2.5, 0)));
        return nest;
    }

    private static NestPipelineResult SolveRectangles(IReadOnlyList<NestItem> items,
        NestPlateStock stock) => NestPipeline.Run(new NestPipelineRequest("Rectangles", items,
            new[] { stock }, new NestJobOptions(maxPlates: 1)));

    /// <summary>Runs the command with Bracket A and answers each review in turn.</summary>
    private static List<string> RunRenest(UndoTestEnv env, FillerRenest.Solver solve,
        List<string> notices, params DialogResult[] answers)
    {
        var fill = new FillRemainingSpace(env.Nest, env.Nest.Plates[0]);
        fill.Rows.Single(r => r.DrawingName == "Bracket A").Picked = true;
        var command = new FillRemainingSpaceCommand(env.Host, env.Editor, fill)
        {
            Notice = notices.Add,
            Solve = solve,
        };
        var reviews = new List<string>();
        void AnswerNext(int index) => UndoTestEnv.WhenShown<NestReviewForm>(form =>
        {
            reviews.Add($"{form.Text}\n{form.Summary}");
            if (index + 1 < answers.Length)
                AnswerNext(index + 1);
            if (answers[index] == DialogResult.Retry)
                Button(form, "retryButton").PerformClick();
            else
                form.DialogResult = answers[index];
        });
        AnswerNext(0);
        using var cts = new CancellationTokenSource();
        var run = command.RunAsync(cts);
        PumpUntil(() => run.IsCompleted, "the renest");
        Assert.True(run.IsCompletedSuccessfully);
        Assert.Equal(answers.Length, reviews.Count);
        return reviews;
    }

    [Fact]
    public void KeepingARenestReplacesThePlatesPartsInOneUndoStep() => UndoTestEnv.Run(env =>
    {
        var notices = new List<string>();
        env.AssertOneUndoableEdit("Fill Remaining Space", () =>
        {
            var reviews = RunRenest(env, SolveRectangles, notices,
                DialogResult.Retry, DialogResult.OK);

            Assert.Contains("3 Bracket A", reviews[0]);
            Assert.Contains("Renest with Fillers may fit more", reviews[0]);
            Assert.StartsWith("Review Renest with Fillers", reviews[1]);
            Assert.Contains("4 Bracket A", reviews[1]);
            Assert.Contains("moved too", reviews[1]);
            Assert.Equal(5, env.Nest.Plates[0].Parts.Count);
            Assert.Equal(4, Find(env.Nest, "Bracket A").Quantity.Required);
        });
        Assert.Empty(notices);
    }, Wasteful);

    [Fact]
    public void DiscardingARenestGoesBackToTheFill() => UndoTestEnv.Run(env =>
    {
        var reviews = RunRenest(env, SolveRectangles, new List<string>(),
            DialogResult.Retry, DialogResult.Cancel, DialogResult.OK);

        Assert.DoesNotContain("may fit more", reviews[2]);
        Assert.Equal(4, env.Nest.Plates[0].Parts.Count);
        Assert.Equal(2.5, env.Nest.Plates[0].Parts[0].BoundingBox.Left, 6);
    }, Wasteful);

    [Fact]
    public void ARenestThatFitsNoMoreSaysSoAndKeepsTheFill() => UndoTestEnv.Run(env =>
    {
        var notices = new List<string>();
        // An extra part that has no room makes the layout incomplete.
        RunRenest(env, (items, stock) => SolveRectangles(items.Append(new NestItem
        {
            Drawing = Find(env.Nest, "Panel"),
            Quantity = 1,
        }).ToList(), stock), notices, DialogResult.Retry, DialogResult.OK);

        Assert.StartsWith("No layout with more parts was found.", Assert.Single(notices));
        Assert.Equal(4, env.Nest.Plates[0].Parts.Count);
    }, Wasteful);

    [Fact]
    public void AnEngineErrorGoesBackToTheFill() => UndoTestEnv.Run(env =>
    {
        var notices = new List<string>();
        RunRenest(env, (_, _) => throw new InvalidOperationException("Bad part."), notices,
            DialogResult.Retry, DialogResult.OK);

        Assert.StartsWith("Plate 1 could not be renested: Bad part.", Assert.Single(notices));
        Assert.Equal(4, env.Nest.Plates[0].Parts.Count);
    }, Wasteful);

    [Fact]
    public void DiscardingChangesNothing() => UndoTestEnv.Run(env =>
    {
        var before = UndoTestEnv.Describe(env.Nest);
        var reviewed = false;
        UndoTestEnv.AcceptWhenShown<FillRemainingSpaceForm>(form => Tick(form, "Bracket A"));
        UndoTestEnv.WhenShown<NestReviewForm>(form =>
        {
            reviewed = true;
            form.DialogResult = DialogResult.Cancel;
        });

        env.Click("FillRemainingSpace_Click");
        PumpUntil(() => reviewed && IsIdle(env), "the review");

        Assert.Equal(before, UndoTestEnv.Describe(env.Nest));
        Assert.Equal(0, env.Editor.History.UndoCount);
    }, Strips);

    [Fact]
    public void NothingFittingIsExplained() => UndoTestEnv.Run(env =>
    {
        var notices = new List<string>();
        env.Host.FillRemainingSpaceNotice = notices.Add;
        UndoTestEnv.AcceptWhenShown<FillRemainingSpaceForm>(form => Tick(form, "Panel"));

        env.Click("FillRemainingSpace_Click");
        PumpUntil(() => notices.Count > 0 && IsIdle(env), "the message");

        Assert.StartsWith("Nothing was placed. No room was found for Panel on plates 1 and 2",
            Assert.Single(notices));
        Assert.Equal(0, env.Editor.History.UndoCount);
    }, Strips);

    [Fact]
    public void StoppingDiscardsTheFill() => UndoTestEnv.Run(env =>
    {
        var before = UndoTestEnv.Describe(env.Nest);
        var notices = new List<string>();
        var fill = new FillRemainingSpace(env.Nest, env.View.Plate);
        fill.Rows.Single(r => r.DrawingName == "Bracket A").Picked = true;
        var command = new FillRemainingSpaceCommand(env.Host, env.Editor, fill)
        {
            Notice = notices.Add,
        };
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var run = command.RunAsync(cts);
        PumpUntil(() => run.IsCompleted, "the stopped fill");

        Assert.True(run.IsCompletedSuccessfully);
        Assert.Empty(notices);
        Assert.Equal(before, UndoTestEnv.Describe(env.Nest));
    }, Strips);

    /// <summary>The command has ended and given the Nest menu back.</summary>
    private static bool IsIdle(UndoTestEnv env) =>
        UndoTestEnv.MenuItem(env.Host, "mnuNest").Enabled;
}
