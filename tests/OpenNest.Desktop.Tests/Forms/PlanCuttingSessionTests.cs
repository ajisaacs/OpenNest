using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.Shapes;
using OpenNest.Undo;

namespace OpenNest.Desktop.Tests.Forms;

public class PlanCuttingSessionTests
{
    [Fact]
    public void Plans_previews_and_applies_as_one_step()
    {
        var (nest, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        var closed = 0;
        session.Closed += (_, _) => closed++;

        session.Start();
        Assert.True(session.IsPlanning);
        Assert.StartsWith("Planning…", session.StatusText);
        Assert.False(session.CanApply);
        host.Pump(session);

        Assert.Equal(CuttingPlanTone.Good, session.Tone);
        Assert.Equal("Ready to apply.", session.Headline);
        Assert.StartsWith("Plate 1: 2 parts, ", session.PlateLine);
        Assert.True(session.CanApply);
        var preview = session.CurrentPreview();
        Assert.NotNull(preview);
        Assert.NotSame(plate, preview);
        Assert.True(session.IsPreviewCurrent());
        // Planning changes nothing until Apply.
        Assert.Null(plate.CuttingPlan);
        Assert.Equal(0, recorder.History.UndoCount);

        var commit = session.Apply();

        Assert.Equal(CuttingCommitStatus.Applied, commit.Status);
        Assert.NotNull(plate.CuttingPlan);
        Assert.Equal(1, recorder.History.UndoCount);
        Assert.Equal(PlanCuttingSession.ChangeLabel, recorder.History.UndoLabel);
        Assert.True(session.IsClosed);
        Assert.Equal(1, closed);
        Assert.Null(session.CurrentPreview());
        Assert.Same(nest.Plates[0], plate);
    }

    [Fact]
    public void Closing_while_planning_waits_for_the_worker_and_changes_nothing()
    {
        var (_, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        var closed = 0;
        var changedAfterClose = 0;
        session.Closed += (_, _) => closed++;
        session.Changed += (_, _) => changedAfterClose += session.IsClosed ? 1 : 0;

        session.Start();
        session.RequestClose();

        // The worker still owns the inspection until its result lands on the UI thread.
        Assert.False(session.IsClosed);
        Assert.True(session.IsClosing);
        Assert.Equal("Closing… the preview was not applied.", session.Headline);
        Assert.False(session.CanApply);
        host.Pump(session);

        Assert.True(session.IsClosed);
        Assert.Equal(1, closed);
        // A closed session says nothing more.
        Assert.Equal(0, changedAfterClose);
        Assert.Null(session.CurrentPreview());
        Assert.Null(plate.CuttingPlan);
        Assert.Equal(0, recorder.History.UndoCount);
        // A second close and Apply do nothing.
        session.RequestClose();
        Assert.Null(session.Apply());
        Assert.Equal(1, closed);
    }

    [Fact]
    public void Closing_an_idle_session_closes_at_once()
    {
        var (_, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        host.Pump(session);

        session.RequestClose();

        Assert.True(session.IsClosed);
        Assert.Null(plate.CuttingPlan);
    }

    [Fact]
    public void A_refused_apply_changes_nothing_and_keeps_the_panel_open()
    {
        var (_, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        host.Pump(session);
        // Moved where no frame drew the preview, so the session has not noticed yet.
        plate.Parts[0].Offset(1, 0);
        Assert.True(session.CanApply);

        var commit = session.Apply();

        Assert.NotEqual(CuttingCommitStatus.Applied, commit.Status);
        Assert.Equal(CuttingPlanTone.Bad, session.Tone);
        Assert.Equal("Nothing applied. Replan to continue.", session.Headline);
        Assert.False(session.IsClosed);
        Assert.False(session.CanApply);
        Assert.Null(plate.CuttingPlan);
        Assert.NotEqual(PlanCuttingSession.ChangeLabel, recorder.History.UndoLabel);
    }

    [Fact]
    public void A_moved_part_invalidates_the_plan()
    {
        var (_, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        host.Pump(session);
        Assert.True(session.CanApply);

        plate.Parts[0].Offset(1, 0);

        Assert.False(session.IsPreviewCurrent());
        Assert.Equal(CuttingPlanTone.Bad, session.Tone);
        Assert.Equal(PlanCuttingSession.PlateChangedMessage, session.Headline);
        Assert.Equal(PlanCuttingSession.NoPreview, session.PlateLine);
        Assert.False(session.CanApply);
        Assert.Null(session.CurrentPreview());
        Assert.Null(session.Apply());
        Assert.Null(plate.CuttingPlan);

        // Replan plans the plate as it is now.
        session.Replan();
        host.Pump(session);
        Assert.True(session.CanApply);
    }

    [Fact]
    public void Another_plate_on_screen_hides_the_preview_until_the_plan_is_shown_again()
    {
        var (nest, plate, recorder) = PlannableNest();
        var other = nest.CreatePlate();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        host.Shown = other;
        host.Pump(session);

        // As WinForms, the result puts the planned plate back on screen.
        Assert.Same(plate, host.Shown);
        Assert.NotNull(session.CurrentPreview());

        host.Shown = other;
        Assert.Null(session.CurrentPreview());
        Assert.False(session.IsPreviewCurrent());
        Assert.Equal(PlanCuttingSession.PlateChangedMessage, session.Headline);
    }

    [Fact]
    public void A_plate_no_longer_in_the_nest_is_refused()
    {
        var (nest, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder) { Shown = nest.CreatePlate(), Showable = false };
        var session = Session(host, plate);
        session.Start();
        host.Pump(session);

        Assert.Equal(CuttingPlanTone.Bad, session.Tone);
        Assert.Equal("The selected plate changed after planning. Replan to continue.",
            session.Headline);
        Assert.False(session.CanApply);
        Assert.Null(session.CurrentPreview());
    }

    [Fact]
    public void Changing_keep_order_during_a_run_restarts_it()
    {
        // Listed far part first: a free plan reorders them, a kept order does not.
        var (_, plate, recorder) = PlannableNest(reversed: true);
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        host.Pump(session);
        Assert.True(session.Proposal.Plates[0].OrderChanged);
        Assert.Contains("new part order", session.PlateLine);
        session.Replan();

        session.KeepOrder = true;

        Assert.True(session.IsPlanning);
        Assert.Equal("Restarting…", session.StatusText);
        host.Pump(session);
        Assert.Equal("Ready to apply.", session.Headline);
        Assert.Contains("part order unchanged", session.PlateLine);
        Assert.False(session.Proposal.Plates[0].OrderChanged);
    }

    [Fact]
    public void Overlapping_parts_block_the_plan_with_their_remedy()
    {
        var (_, plate, recorder) = PlannableNest();
        plate.Parts[1].Location = plate.Parts[0].Location + new Vector(1, 1);
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        host.Pump(session);

        Assert.Equal(CuttingPlanTone.Bad, session.Tone);
        Assert.Equal("Can't apply: the plate is blocked.", session.Headline);
        Assert.Equal("Plate 1: blocked — parts overlap.", session.PlateLine);
        Assert.Equal("Move the overlapping parts apart, then Replan.", session.Detail);
        Assert.NotEmpty(session.Issues);
        Assert.False(session.CanApply);
        Assert.Null(session.Apply());
    }

    [Fact]
    public void An_empty_plate_has_nothing_to_apply()
    {
        var nest = new Nest("empty");
        var plate = nest.CreatePlate();
        plate.Size = new Size(60, 120);
        var recorder = new NestUndoRecorder(new Document { Nest = nest });
        recorder.Reset();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        host.Pump(session);

        Assert.Equal("New plate (empty)", session.PlateLine);
        Assert.False(session.CanApply);
    }

    [Fact]
    public void Editing_settings_saves_them_first_then_replans_with_them()
    {
        var (_, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        host.Pump(session);
        var first = session.Proposal;
        Assert.Equal("Outside: line · Holes: line · Tabs: off", session.SettingsText);
        var edited = Parameters();
        edited.ExternalLeadIn = new ArcLeadIn { Radius = 0.25 };
        string headlineAtSave = null;
        host.Saved += _ => headlineAtSave = session.Headline;

        Assert.True(session.EditSettings(edited));

        // Saved before planning restarts, so a plate that will not plan keeps the edit.
        Assert.Same(edited, Assert.Single(host.SavedParameters));
        Assert.Equal("Ready to apply.", headlineAtSave);
        Assert.Same(edited, session.Parameters);
        Assert.Equal("Outside: arc · Holes: line · Tabs: off", session.SettingsText);
        Assert.True(session.IsPlanning);
        Assert.False(session.CanApply);
        host.Pump(session);
        Assert.NotSame(first, session.Proposal);
        Assert.True(session.CanApply);
        // The new plan leads in with the edited arc.
        Assert.Contains(session.CurrentPreview().Parts[0].Program.Codes,
            code => code is OpenNest.CNC.ArcMove { Layer: OpenNest.CNC.LayerType.Leadin });
    }

    [Fact]
    public void Editing_settings_during_a_run_restarts_it()
    {
        var (_, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        var edited = Parameters();
        edited.SupportTabs = true;

        Assert.True(session.EditSettings(edited));

        Assert.Equal("Restarting…", session.StatusText);
        host.Pump(session);
        Assert.Equal("Ready to apply.", session.Headline);
        Assert.Single(host.SavedParameters);
    }

    [Fact]
    public void A_failed_settings_save_still_replans_with_the_edit()
    {
        var (_, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder)
        {
            SaveError = new InvalidOperationException("offline"),
        };
        var session = Session(host, plate);
        session.Start();
        host.Pump(session);
        var first = session.Proposal;
        var changed = 0;
        session.Changed += (_, _) => changed++;
        var edited = Parameters();
        edited.SupportTabs = true;

        var error = Assert.Throws<InvalidOperationException>(() => session.EditSettings(edited));

        // The window reports the save; the plan must still follow the settings now held.
        Assert.Equal("offline", error.Message);
        Assert.Same(edited, session.Parameters);
        Assert.True(changed > 0);
        Assert.True(session.IsPlanning);
        host.Pump(session);
        Assert.NotSame(first, session.Proposal);
        Assert.Equal("Ready to apply.", session.Headline);
    }

    [Fact]
    public void Ok_with_the_same_settings_keeps_the_plan_and_saves_nothing()
    {
        var (_, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        host.Pump(session);
        var proposal = session.Proposal;
        var changed = 0;
        session.Changed += (_, _) => changed++;

        Assert.False(session.EditSettings(Parameters()));

        Assert.Same(proposal, session.Proposal);
        Assert.False(session.IsPlanning);
        Assert.True(session.CanApply);
        Assert.Empty(host.SavedParameters);
        Assert.Equal(0, changed);
    }

    [Fact]
    public void A_closing_session_takes_no_settings()
    {
        var (_, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        session.RequestClose();
        var edited = Parameters();
        edited.SupportTabs = true;

        Assert.False(session.CanEditSettings);
        Assert.False(session.EditSettings(edited));
        Assert.Empty(host.SavedParameters);
        host.Pump(session);
        Assert.True(session.IsClosed);
    }

    [Fact]
    public void An_applied_plan_saves_its_settings_and_a_failed_save_still_closes()
    {
        var (_, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        host.Pump(session);

        session.Apply();

        Assert.Same(session.Parameters, Assert.Single(host.SavedParameters));
        Assert.Null(session.PostApplyError);

        (_, plate, recorder) = PlannableNest();
        host = new Host(plate, recorder) { SaveError = new InvalidOperationException("offline") };
        session = Session(host, plate);
        session.Start();
        host.Pump(session);

        var commit = session.Apply();

        Assert.Equal(CuttingCommitStatus.Applied, commit.Status);
        Assert.Equal("offline", session.PostApplyError.Message);
        Assert.True(session.IsClosed);
        Assert.NotNull(plate.CuttingPlan);
    }

    [Fact]
    public void A_refused_apply_saves_nothing()
    {
        var (_, plate, recorder) = PlannableNest();
        var host = new Host(plate, recorder);
        var session = Session(host, plate);
        session.Start();
        host.Pump(session);
        plate.Parts[0].Offset(1, 0);

        session.Apply();

        Assert.Empty(host.SavedParameters);
    }

    private static PlanCuttingSession Session(Host host, Plate plate) =>
        new(host, plate, plateNumber: 1, Parameters(), Units.Inches);

    // Two 10 x 5 rectangles side by side on a 60 x 120 sheet: plans ready. Reversed lists the
    // part far from the origin first.
    private static (Nest Nest, Plate Plate, NestUndoRecorder Recorder) PlannableNest(
        bool reversed = false)
    {
        var nest = new Nest("plan cutting");
        var drawing = new RectangleShape { Name = "SYN", Length = 10, Width = 5 }.GetDrawing();
        nest.Drawings.Add(drawing);
        var plate = nest.CreatePlate();
        plate.Size = new Size(60, 120);
        for (var i = 0; i < 2; i++)
        {
            var part = new Part(drawing);
            part.Offset(new Vector(5 + 20 * (reversed ? 1 - i : i), 5));
            plate.Parts.Add(part);
        }
        var recorder = new NestUndoRecorder(new Document { Nest = nest });
        recorder.Reset();
        return (nest, plate, recorder);
    }

    private static CuttingParameters Parameters() => new()
    {
        ExternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
        InternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
        ExternalLeadOut = new NoLeadOut(),
        InternalLeadOut = new NoLeadOut(),
        PierceClearance = 0.05,
    };

    /// <summary>A window stand-in: posted work runs only when the test pumps it.</summary>
    private sealed class Host(Plate shown, NestUndoRecorder recorder) : IPlanCuttingHost
    {
        private readonly ConcurrentQueue<Action> posted = new();

        public Plate Shown { get; set; } = shown;
        public bool Showable { get; set; } = true;

        public Plate ShownPlate => Shown;

        public bool ShowPlate(Plate plate)
        {
            if (!Showable)
                return false;
            Shown = plate;
            return true;
        }

        public ChangeScope BeginChange(string label) => recorder.BeginChange(label);

        public void Post(Action action) => posted.Enqueue(action);

        public List<CuttingParameters> SavedParameters { get; } = [];

        public event Action<CuttingParameters> Saved;

        public Exception SaveError { get; set; }

        public void SaveCuttingParameters(CuttingParameters parameters)
        {
            SavedParameters.Add(parameters);
            Saved?.Invoke(parameters);
            if (SaveError != null)
                throw SaveError;
        }

        /// <summary>Runs posted work until the session stops planning.</summary>
        public void Pump(PlanCuttingSession session)
        {
            var clock = Stopwatch.StartNew();
            while (session.IsPlanning || !posted.IsEmpty)
            {
                if (posted.TryDequeue(out var action))
                    action();
                else
                    Thread.Sleep(5);
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), "Planning did not finish.");
            }
        }
    }
}
