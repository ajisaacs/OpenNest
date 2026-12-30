using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CutOffs;
using OpenNest.Desktop.Tests.Interaction;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.Undo;

namespace OpenNest.Desktop.Tests.Forms;

public class AutomaticCutOffSessionTests
{
    // A 120 x 60 sheet with a 20 x 20 part at the origin: room for strip lines and a tail.
    private static Plate Plate()
    {
        var plate = new Plate(new Size(120, 60));
        plate.Parts.Add(new Part(new Drawing("square", InteractionFixtures.Rect(20, 20)), new Vector(0, 0)));
        return plate;
    }

    private static AutomaticCutOffOptions Options(AutomaticCutOffSession session) =>
        session.ParseOptions(session.DefaultSpacingText, AutomaticCutOffSession.MinimumStripFor(session.DefaultSpacingText),
            session.DefaultMinimumTailText);

    [Fact]
    public void Defaults_and_labels_follow_the_units()
    {
        var inches = new AutomaticCutOffSession(Plate(), Units.Inches);
        var metric = new AutomaticCutOffSession(Plate(), Units.Millimeters);

        Assert.Equal("35", inches.DefaultSpacingText);
        Assert.Equal("889", metric.DefaultSpacingText);
        Assert.Equal(12.ToString(System.Globalization.CultureInfo.CurrentCulture), inches.DefaultMinimumTailText);
        Assert.Equal("Minimum strip (mm):", metric.MinimumStripLabel);
        Assert.Equal((17.5).ToString(System.Globalization.CultureInfo.CurrentCulture),
            AutomaticCutOffSession.MinimumStripFor("35"));
        Assert.Null(AutomaticCutOffSession.MinimumStripFor("abc"));
        Assert.Equal(AutomaticCutOffSession.Title, inches.DialogTitle);
    }

    [Theory]
    [InlineData(0.75, false, true)]
    [InlineData(0, false, false)]
    [InlineData(0.75, true, false)] // The head-locked overcut replaces it.
    public void The_details_say_when_the_machine_s_overtravel_runs_past_the_edge(double overtravel, bool locked, bool noted)
    {
        var session = new AutomaticCutOffSession(Plate(), Units.Inches);
        var settings = session.WithHeadLock(new CutOffSettings { Overtravel = overtravel }, locked, "1.5");
        var (plates, plans) = session.Calculate(Options(session), settings, apply: false);

        var details = session.Summarize(plates, plans, settings).Details;

        Assert.Equal(noted, details.Contains("0.75 in past it"));
        Assert.Equal(noted, details.Contains("Machine Configuration"));
    }

    [Fact]
    public void The_overtravel_is_noted_with_the_head_lock_on_when_an_edge_it_applies_to_is_not_far()
    {
        var plate = new Plate(new Size(120, 60)) { Quadrant = 3 };
        plate.Parts.Add(new Part(new Drawing("square", InteractionFixtures.Rect(20, 20)), new Vector(-20, -20)));
        var session = new AutomaticCutOffSession(plate, Units.Inches);
        var settings = session.WithHeadLock(new CutOffSettings { Overtravel = 0.75 }, true, "1.5");
        var (plates, plans) = session.Calculate(Options(session), settings, apply: false);

        Assert.Contains("0.75 in past it", session.Summarize(plates, plans, settings).Details);
    }

    [Fact]
    public void Bad_settings_are_refused_with_the_dialog_message()
    {
        var session = new AutomaticCutOffSession(Plate(), Units.Inches);

        var error = Assert.Throws<ArgumentException>(() => session.ParseOptions("x", "1", "1"));
        Assert.Equal("Enter a numeric spacing in in.", error.Message);
        var overcut = Assert.Throws<ArgumentException>(() =>
            session.WithHeadLock(new CutOffSettings(), true, "0"));
        Assert.Equal("Enter a positive head-locked overcut in in.", overcut.Message);
        // An unchecked lock keeps the view's overcut whatever is typed.
        Assert.Equal(new CutOffSettings().HeadLockOvercut,
            session.WithHeadLock(new CutOffSettings(), false, "junk").HeadLockOvercut);
    }

    [Fact]
    public void Preview_changes_nothing_and_Apply_adds_definitions_as_one_step()
    {
        var plate = Plate();
        var nest = new Nest { Name = "test" };
        nest.Drawings.Add(plate.Parts[0].BaseDrawing);
        nest.Plates.Add(plate);
        var recorder = new NestUndoRecorder(new Document { Nest = nest });
        recorder.Reset();
        var session = new AutomaticCutOffSession(plate, Units.Inches);
        var settings = new CutOffSettings();

        var (plates, plans) = session.Calculate(Options(session), settings, apply: false);
        Assert.Empty(plate.CutOffs);
        var summary = session.Summarize(plates, plans, new CutOffSettings());
        Assert.True(summary.CanApply);
        Assert.Equal(AutomaticCutOffTone.Ready, summary.StatusTone);
        Assert.StartsWith("Ready — ", summary.Status);
        Assert.NotEmpty(session.PreviewParts(plates, plans));
        Assert.Empty(summary.Rows);

        var (_, applied) = session.Apply(Options(session), settings, label => recorder.BeginChange(label));

        Assert.True(AutomaticCutOffSession.Applied(applied));
        Assert.Equal(applied[0].Definitions.Count, plate.CutOffs.Count);
        Assert.NotEmpty(plate.CutOffs);
        Assert.Equal(1, recorder.History.UndoCount);
        Assert.Equal(AutomaticCutOffSession.Title, recorder.History.UndoLabel);
        // Preview parts are never accepted: every cut-off part belongs to a definition.
        Assert.All(plate.Parts.Where(p => p.BaseDrawing.IsCutOff),
            part => Assert.Contains(plate.CutOffs, c => ReferenceEquals(c.Drawing, part.BaseDrawing)));

        // An unchanged rerun adds nothing and records nothing.
        var (_, again) = session.Apply(Options(session), settings, label => recorder.BeginChange(label));
        Assert.False(AutomaticCutOffSession.Applied(again));
        Assert.Equal(1, recorder.History.UndoCount);
    }

    [Fact]
    public void An_outlined_sheet_is_refused_and_left_unchanged()
    {
        var plate = Plate();
        plate.Outline = new SheetOutline(new List<Vector>
        {
            new(0, 0), new(120, 0), new(120, 60), new(60, 60), new(0, 30),
        });
        var nest = new Nest { Name = "test" };
        nest.Drawings.Add(plate.Parts[0].BaseDrawing);
        nest.Plates.Add(plate);
        var recorder = new NestUndoRecorder(new Document { Nest = nest });
        recorder.Reset();
        var session = new AutomaticCutOffSession(plate, Units.Inches);

        var error = Assert.ThrowsAny<ArgumentException>(() =>
            session.Apply(Options(session), new CutOffSettings(), label => recorder.BeginChange(label)));

        Assert.Contains("rectangular sheet", error.Message);
        Assert.Empty(plate.CutOffs);
        Assert.Equal(0, recorder.History.UndoCount);
        Assert.False(recorder.IsChangeInProgress);
    }

    [Fact]
    public void A_blocked_plan_cannot_be_applied_but_its_settings_can_be_chosen()
    {
        var plate = Plate();
        // A manual cut with other limits right on a proposed strip line blocks the whole plan.
        var session = new AutomaticCutOffSession(plate, Units.Inches);
        var (_, open) = session.Calculate(Options(session), new CutOffSettings(), apply: false);
        var proposed = open[0].Definitions[0];
        plate.CutOffs.Add(new CutOff(proposed.Position, proposed.Axis) { EndLimit = 10 });
        plate.RegenerateCutOffs(new CutOffSettings());

        var (plates, plans) = session.Calculate(Options(session), new CutOffSettings(), apply: false);
        var summary = session.Summarize(plates, plans, new CutOffSettings());

        Assert.False(summary.CanApply);
        Assert.Equal(AutomaticCutOffTone.Blocked, summary.StatusTone);
        Assert.Contains("BLOCKING", summary.Details);
        Assert.Empty(session.PreviewParts(plates, plans));
        Assert.True(session.Summarize(plates, plans, new CutOffSettings(), settingsOnly: true).CanApply);
    }

    [Fact]
    public void All_plates_lists_every_plate_and_marks_the_active_one()
    {
        var active = Plate();
        var empty = new Plate(new Size(120, 60));
        var nest = new Nest { Name = "test" };
        nest.Plates.Add(empty);
        nest.Plates.Add(active);
        var session = new AutomaticCutOffSession(active, Units.Inches, nest);

        var (plates, plans) = session.Calculate(Options(session), new CutOffSettings(), apply: false);
        var summary = session.Summarize(plates, plans, new CutOffSettings());

        Assert.Equal(AutomaticCutOffSession.AllPlatesTitle, session.DialogTitle);
        Assert.Equal(2, summary.Rows.Count);
        Assert.Equal("1", summary.Rows[0].Plate);
        Assert.Equal(AutomaticCutOffTone.Unchanged, summary.Rows[0].Tone);
        Assert.Equal("No change", summary.Rows[0].Status);
        Assert.Equal("2 (active)", summary.Rows[1].Plate);
        Assert.Equal("Ready", summary.Rows[1].Status);
        Assert.StartsWith("All 2 plates — preview shows plate 2", summary.SheetText);
        Assert.Contains("across 1 of 2 plates", summary.Status);
    }

    [Fact]
    public void Planning_refuses_while_busy_or_once_the_view_shows_another_plate()
    {
        var plate = Plate();
        var busy = true;
        Plate shown = plate;
        var session = new AutomaticCutOffSession(plate, Units.Inches, isBusy: () => busy, shownPlate: () => shown);

        Assert.Equal(AutomaticCutOffSession.BusyMessage,
            Assert.Throws<InvalidOperationException>(() => session.EnsureReady()).Message);
        busy = false;
        shown = new Plate(new Size(10, 10));
        Assert.Equal(AutomaticCutOffSession.PlateChangedMessage,
            Assert.Throws<InvalidOperationException>(() => session.EnsureReady()).Message);
    }

    [Fact]
    public void Keeping_the_head_lock_sets_the_view_and_saves_inches()
    {
        var session = new AutomaticCutOffSession(Plate(), Units.Millimeters);
        var view = new CutOffSettings();
        var chosen = session.WithHeadLock(view, true, "25.4");

        var saved = session.KeepHeadLock(view, chosen);

        Assert.True(view.LockHeadHeight);
        Assert.Equal(25.4, view.HeadLockOvercut, 9);
        Assert.Equal(new SavedCutOffHeadLock(true, 1), saved);
    }
}
