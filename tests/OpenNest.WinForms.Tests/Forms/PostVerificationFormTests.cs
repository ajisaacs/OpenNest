using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using OpenNest.CNC;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Diagnostics;
using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

public class PostVerificationFormTests
{
#pragma warning disable xUnit1031 // Dedicated STA; only await completed tasks, or explicitly pump until completion.
    [Fact]
    public void EveryFindingKindIsListed()
    {
        // A kind left out would raise the warning count with nothing to read.
        Assert.Equal(Enum.GetValues<PostVerificationKind>().OrderBy(k => k),
            PostVerificationForm.ListedKinds.OrderBy(k => k));
    }

    [Fact]
    public void WarningsRequireFreshAcknowledgmentAndUncheckingRevokesPermission()
    {
        RunSta(() =>
        {
            var nest = WarningNest();
            using var form = new PostVerificationForm(nest,
                (_, _) => Task.FromResult(PostVerificationAnalyzer.Analyze(nest)));
            form.VerifyAsync().GetAwaiter().GetResult();
            var consent = Control<CheckBox>(form, "acknowledgeBox");
            var post = Control<Button>(form, "postButton");
            Assert.False(consent.Checked);
            Assert.False(post.Enabled);
            var list = Control<ListView>(form, "findingsList");
            Assert.NotEmpty(list.Items);
            Assert.All(list.Items.Cast<ListViewItem>(), item => Assert.NotNull(item.Group));
            Invoke(form, "PostButton_Click", null, EventArgs.Empty);
            Assert.NotEqual(DialogResult.OK, form.DialogResult);
            consent.Checked = true;
            Assert.True(post.Enabled);
            consent.Checked = false;
            Assert.False(post.Enabled);
            consent.Checked = true;
            Invoke(form, "PostButton_Click", null, EventArgs.Empty);
            Assert.Equal(DialogResult.OK, form.DialogResult);

            using var retry = new PostVerificationForm(nest,
                (_, _) => Task.FromResult(PostVerificationAnalyzer.Analyze(nest)));
            retry.VerifyAsync().GetAwaiter().GetResult();
            Assert.False(Control<CheckBox>(retry, "acknowledgeBox").Checked);
            Assert.False(Control<Button>(retry, "postButton").Enabled);
        });
    }

    [Fact]
    public void ClearReportIsDisplayedAndCancelIsDefault()
    {
        RunSta(() =>
        {
            var nest = WarningNest();
            foreach (var move in nest.Plates[0].Parts[0].Program.Codes.OfType<LinearMove>())
                move.Layer = LayerType.Scribe;
            foreach (var move in nest.Plates[0].Parts[0].BaseDrawing.Program.Codes.OfType<LinearMove>())
                move.Layer = LayerType.Scribe;
            using var form = new PostVerificationForm(nest,
                (_, _) => Task.FromResult(PostVerificationAnalyzer.Analyze(nest)));
            form.VerifyAsync().GetAwaiter().GetResult();
            Assert.Equal("No warnings found", Control<Label>(form, "headlineLabel").Text);
            Assert.Empty(Control<ListView>(form, "findingsList").Items);
            Assert.True(Control<Button>(form, "postButton").Enabled);
            Assert.False(Control<CheckBox>(form, "acknowledgeBox").Enabled);
            Assert.Equal("Continue Posting", Control<Button>(form, "postButton").Text);
            Assert.Same(Control<Button>(form, "cancelButton"), form.AcceptButton);
            Assert.Same(Control<Button>(form, "cancelButton"), form.CancelButton);
        });
    }

    [Fact]
    public void UnexpectedFailureCannotBeOverridden()
    {
        RunSta(() =>
        {
            using var form = new PostVerificationForm(WarningNest(),
                (_, _) => Task.FromException<PostVerificationReport>(new InvalidOperationException("test failure")));
            form.VerifyAsync().GetAwaiter().GetResult();
            Control<CheckBox>(form, "acknowledgeBox").Checked = true;
            Assert.False(Control<Button>(form, "postButton").Enabled);
            Assert.Contains("test failure", Control<Label>(form, "detailLabel").Text);
            Invoke(form, "PostButton_Click", null, EventArgs.Empty);
            Assert.NotEqual(DialogResult.OK, form.DialogResult);
        });
    }

    [Fact]
    public void DisposalIsIdempotent()
    {
        RunSta(() =>
        {
            var form = new PostVerificationForm(WarningNest());
            form.Dispose();
            form.Dispose();
        });
    }

    [Fact]
    public void ClosingDuringVerificationWaitsForWorkerAndDiscardsLateResult()
    {
        RunSta(() =>
        {
            var pending = new TaskCompletionSource<PostVerificationReport>();
            var nest = WarningNest();
            var token = CancellationToken.None;
            using var form = new PostVerificationForm(nest, (_, cancellation) =>
            {
                token = cancellation;
                return pending.Task;
            });
            var work = form.VerifyAsync();
            try
            {
                var closing = new FormClosingEventArgs(CloseReason.UserClosing, false);
                Invoke(form, "OnFormClosing", closing);
                Assert.True(closing.Cancel);
                Assert.True(token.IsCancellationRequested);
                Assert.False(work.IsCompleted);
                pending.SetResult(PostVerificationAnalyzer.Analyze(nest));
                var until = DateTime.UtcNow.AddSeconds(10);
                while (!work.IsCompleted && DateTime.UtcNow < until)
                    Application.DoEvents();
                Assert.True(work.IsCompleted);
                work.GetAwaiter().GetResult();
                Assert.NotEqual(DialogResult.OK, form.DialogResult);
            }
            finally
            {
                pending.TrySetCanceled();
            }
        });
    }

    [Fact]
    public void TheFirstPostAsksForTheFolder_AndTheNextOneDoesNot() => WithDestination((nest, open, directory) =>
    {
        using (var first = open(true))
        {
            Assert.Contains("No folder yet", Control<Label>(first, "folderLabel").Text);
            Post(first);
            Assert.Equal(DialogResult.None, first.DialogResult); // The folder window was canceled.

            first.Folder = directory;
            Post(first);
            Assert.Equal(DialogResult.OK, first.DialogResult);
            Assert.Equal(Path.Combine(directory, "verification.cnc"), first.OutputPath);
        }

        using var next = open(true);
        Assert.Equal(directory, Control<Label>(next, "folderLabel").Text);
        Post(next);
        Assert.Equal(DialogResult.OK, next.DialogResult);
        Assert.Empty(next.Asked);
    });

    [Fact]
    public void SaveElsewhere_LeavesTheRememberedFolderAlone() => WithDestination((nest, open, directory) =>
    {
        var usb = Path.Combine(directory, "usb", "JOB.cnc");
        using (var form = open(true))
        {
            form.Folder = directory;
            Invoke(form, "ChangeFolderButton_Click", null, EventArgs.Empty);
            form.File = usb;
            Invoke(form, "ElsewhereButton_Click", null, EventArgs.Empty);
            Assert.Equal(usb, form.OutputPath);
        }

        using var next = open(true);
        Assert.Equal(directory, Control<Label>(next, "folderLabel").Text);
    });

    [Fact]
    public void AnExistingProgramIsReplacedOnlyAfterYes() => WithDestination((nest, open, directory) =>
    {
        var existing = Path.Combine(directory, "verification.cnc");
        File.WriteAllText(existing, "waiting");
        using var form = open(true);
        form.Folder = directory;

        Post(form);
        Assert.Equal(["folder", "replace verification.cnc"], form.Asked);
        Assert.Equal(DialogResult.None, form.DialogResult);

        form.Replace = true;
        Post(form);
        Assert.Equal(DialogResult.OK, form.DialogResult);
        Assert.Equal([existing], form.Replaceable);
    });

    [Fact]
    public void AMissingFolderOrName_KeepsTheWindowOpen() => WithDestination((nest, open, directory) =>
    {
        using var form = open(true);
        form.Folder = Path.Combine(directory, "unplugged");
        Post(form);
        Assert.Contains("unplugged", form.Asked.Last());

        form.Folder = directory;
        Invoke(form, "ChangeFolderButton_Click", null, EventArgs.Empty);
        Control<TextBox>(form, "fileNameBox").Text = " ";
        Post(form);
        Assert.Contains("file name", form.Asked.Last());
        Assert.Equal(DialogResult.None, form.DialogResult);
    });

    [Fact]
    public void AnotherMachinesPostAsksWhereToSave() => WithDestination((nest, open, directory) =>
    {
        using (var machines = open(true))
        {
            machines.Folder = directory;
            Invoke(machines, "ChangeFolderButton_Click", null, EventArgs.Empty);
        }

        using var other = open(false);
        Assert.DoesNotContain(directory, Control<Label>(other, "folderLabel").Text);
        Post(other);
        Assert.Equal(["file"], other.Asked);
        Assert.Equal(DialogResult.None, other.DialogResult);
    });

    [Fact]
    public void NothingIsAskedOrPostedWithoutConsent() => WithDestination((nest, open, directory) =>
    {
        using var form = open(true);
        form.Folder = form.File = directory;
        Control<CheckBox>(form, "acknowledgeBox").Checked = false;

        Assert.False(Control<Button>(form, "elsewhereButton").Enabled);
        Post(form);
        Invoke(form, "ElsewhereButton_Click", null, EventArgs.Empty);

        Assert.Empty(form.Asked);
        Assert.Equal(DialogResult.None, form.DialogResult);
    });

    [Fact]
    public void TheDestinationIsShownInFull_AndCancelStartsFocused() => WithDestination((nest, open, directory) =>
    {
        using var form = open(true);
        form.Show();
        Application.DoEvents();

        Assert.Same(Control<Button>(form, "cancelButton"), form.ActiveControl);
        Assert.Equal("Send to Laser:", Control<Label>(form, "sendToLabel").Text);
        string[] names =
        [
            "sendToLabel", "folderLabel", "changeFolderButton", "fileNameBox", "elsewhereButton", "postButton",
        ];
        foreach (var name in names)
        {
            var control = form.Controls.Find(name, true).Single();
            Assert.True(control.Visible, name);
            var bounds = form.RectangleToClient(control.RectangleToScreen(control.ClientRectangle));
            Assert.True(form.ClientRectangle.Contains(bounds), name);
        }

        // Enter while typing the name must not cancel the post.
        Invoke(form, "FileNameBox_Enter", null, EventArgs.Empty);
        Assert.Null(form.AcceptButton);
        Invoke(form, "FileNameBox_Leave", null, EventArgs.Empty);
        Assert.Same(Control<Button>(form, "cancelButton"), form.AcceptButton);
    });

    [Theory]
    [InlineData("Cancel")]
    [InlineData("Escape")]
    [InlineData("Close")]
    public void RealModalCancellationKeepsOwnerDisabledUntilWorkerStops(string action)
    {
        RunSta(() =>
        {
            var pending = new TaskCompletionSource<PostVerificationReport>();
            using var owner = new Form();
            using var form = new PostVerificationForm(WarningNest(), (_, _) => pending.Task);
            Exception? failure = null;
            owner.Show();
            using var timeout = new System.Windows.Forms.Timer { Interval = 10000 };
            timeout.Tick += (_, _) =>
            {
                failure ??= new TimeoutException("Modal cancellation did not finish.");
                pending.TrySetCanceled();
                form.Close();
            };
            form.Shown += (_, _) => form.BeginInvoke(new System.Action(() =>
            {
                try
                {
                    Assert.False(IsWindowEnabled(owner.Handle));
                    if (action == "Cancel")
                        Control<Button>(form, "cancelButton").PerformClick();
                    else if (action == "Escape")
                        Invoke(form, "ProcessDialogKey", Keys.Escape);
                    else
                        form.Close();

                    // ShowDialog must stay active while the worker ignores cancellation.
                    Assert.True(form.Visible);
                    Assert.False(IsWindowEnabled(owner.Handle));
                    Assert.False(Control<Button>(form, "postButton").Enabled);
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
                finally
                {
                    pending.TrySetCanceled();
                }
            }));
            timeout.Start();
            var result = form.ShowDialog(owner);
            timeout.Stop();
            Assert.Equal(DialogResult.Cancel, result);
            Assert.True(IsWindowEnabled(owner.Handle));
            if (failure != null)
                ExceptionDispatchInfo.Capture(failure).Throw();
        });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr window);

    private delegate DestinationForm OpenForm(bool isMachinesPost);

    /// <summary>Runs <paramref name="test"/> with verified, consented forms sharing one folder file.</summary>
    private static void WithDestination(Action<Nest, OpenForm, string> test) => RunSta(() =>
    {
        var directory = Directory.CreateTempSubdirectory("OpenNestTests-").FullName;
        try
        {
            var nest = WarningNest();
            nest.Machine = new NestMachine(Guid.NewGuid(), "Laser");
            var folders = new PostFolders(Path.Combine(directory, "post-folders.json"));
            test(nest, isMachinesPost =>
            {
                var destination = new PostDestination(nest, new PlainPost(), folders, isMachinesPost);
                var form = new DestinationForm(nest, destination);
                form.VerifyAsync().GetAwaiter().GetResult();
                Control<CheckBox>(form, "acknowledgeBox").Checked = true;
                return form;
            }, directory);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    });

    private static void Post(Form form) => Invoke(form, "PostButton_Click", null, EventArgs.Empty);

    /// <summary>Answers the form's windows and lists what was asked.</summary>
    private sealed class DestinationForm(Nest nest, PostDestination destination)
        : PostVerificationForm(nest, (_, _) => Task.FromResult(PostVerificationAnalyzer.Analyze(nest)), destination)
    {
        public string? Folder { get; set; }
        public string? File { get; set; }
        public bool Replace { get; set; }
        public List<string> Asked { get; } = [];

        internal override string? AskFolder(string current)
        {
            Asked.Add("folder");
            return Folder;
        }

        internal override string? AskFile(string fileName)
        {
            Asked.Add("file");
            return File;
        }

        internal override bool ConfirmReplace(IReadOnlyList<string> existing)
        {
            Asked.Add("replace " + string.Join(", ", existing.Select(Path.GetFileName)));
            return Replace;
        }

        internal override void ShowProblem(string message) => Asked.Add(message);
    }

    private sealed class PlainPost : IPostProcessor
    {
        public string Name => "Plain";
        public string Author => "";
        public string Description => "";
        public void Post(Nest nest, Stream outputStream) { }
        public void Post(Nest nest, string outputFile) { }
    }

    private static Nest WarningNest()
    {
        var nest = new Nest("verification");
        var program = new CNC.Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(5, 0));
        program.Codes.Add(new LinearMove(5, 5));
        program.Codes.Add(new LinearMove(0, 5));
        program.Codes.Add(new LinearMove(0, 0));
        nest.CreatePlate().Parts.Add(new Part(new Drawing("square", program)));
        return nest;
    }

    private static T Control<T>(Form form, string name) where T : Control =>
        Assert.IsType<T>(form.Controls.Find(name, true).Single());

    private static void Invoke(Form form, string method, params object?[] arguments) =>
        typeof(PostVerificationForm).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(form, arguments);

    private static void RunSta(System.Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(30), "STA verification test timed out.");
}
