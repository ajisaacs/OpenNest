using System.Reflection;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>The machine's post in Machine Configuration, and the Post button and menu that use it.</summary>
[Collection("Fill operation lifetime")]
public class MachinePostFormsTests
{
    private static readonly IPostProcessor Laser = new LaserPost();
    private static readonly IPostProcessor Router = new RouterPost();

    [Fact]
    public void ThePostPickIsStoredByTypeName_AndCanBeCleared() => RunSta(() => WithMachine(null, (form, machine) =>
    {
        var combo = PostCombo(form);
        Assert.Equal(new[] { "Not set", "Laser", "Router" }, combo.Items.Cast<string>());
        Assert.Equal("Not set", combo.Text);

        combo.SelectedItem = "Router";
        Assert.Equal(SharedSettingsSource.PostKey(Router), machine.PostProcessor);

        combo.SelectedItem = "Not set";
        Assert.Null(machine.PostProcessor);
    }));

    [Fact]
    public void APostThatIsNotInstalledStaysPicked() => RunSta(() => WithMachine("Acme.Posts.PlasmaPost", (form, machine) =>
    {
        Assert.Equal("PlasmaPost (not installed)", PostCombo(form).Text);
        Assert.Equal("Acme.Posts.PlasmaPost", machine.PostProcessor);
    }));

    [Fact]
    public void TheButtonPostsWithTheMachinesPost_WithoutAsking() => RunSta(() =>
    {
        using var host = OpenHost(SharedSettingsSource.PostKey(Router));

        PostButton(host).PerformButtonClick();

        Assert.Equal(new[] { Router }, host.Posted);
        Assert.Empty(host.Questions);
    });

    [Fact]
    public void TheButtonPostsNothing_AndSaysWhy_WhenTheMachineHasNoPost() => RunSta(() =>
    {
        using var host = OpenHost(null);

        PostButton(host).PerformButtonClick();

        Assert.Empty(host.Posted);
        Assert.Contains("has no post", GetField<ToolStripStatusLabel>(host, "statusLabel1").Text);
    });

    [Fact]
    public void AnotherPostIsAskedAbout_AndNoPostsNothing() => RunSta(() =>
    {
        using var host = OpenHost(SharedSettingsSource.PostKey(Router));

        Pick(host, Laser);
        Assert.Single(host.Questions);
        Assert.Empty(host.Posted);

        host.Answer = true;
        Pick(host, Laser);
        Assert.Equal(new[] { Laser }, host.Posted);

        Pick(host, Router);
        Assert.Equal(2, host.Questions.Count);
        Assert.Equal(new[] { Laser, Router }, host.Posted);
    });

    [Fact]
    public void TheOpenedListChecksTheMachinesPost() => RunSta(() =>
    {
        using var host = OpenHost(SharedSettingsSource.PostKey(Router));

        foreach (var menu in new ToolStripDropDownItem[] { PostButton(host), GetField<ToolStripMenuItem>(host, "mnuNestPost") })
        {
            Invoke(host, "PostMenu_Opening", menu, EventArgs.Empty);
            var items = menu.DropDownItems.Cast<ToolStripMenuItem>().ToList();
            Assert.Equal(new[] { "Laser", "Router" }, items.Select(item => item.Text));
            Assert.Equal(new[] { false, true }, items.Select(item => item.Checked));
        }
    });

    private static void Pick(PostHost host, IPostProcessor post)
    {
        using var item = new ToolStripMenuItem(post.Name) { Tag = post };
        Invoke(host, "PostProcessor_Click", item, EventArgs.Empty);
    }

    private static PostHost OpenHost(string? machinePost)
    {
        var host = new PostHost { Machine = new MachineConfig { Name = "Table 1", PostProcessor = machinePost } };
        typeof(MainForm).GetField("loadedPosts", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(host, new[] { Laser, Router });
        host.Show();
        var form = new EditNestForm(new Nest("posted job")) { MdiParent = host };
        form.PlateView.SetOverlapAutoCheck(null); // Background overlap workers are irrelevant here.
        form.Show();
        // Visible and enabled as with installed posts; the test output may hold none.
        PostButton(host).Visible = true;
        PostButton(host).Enabled = true;
        return host;
    }

    private static void WithMachine(string? post, Action<MachineConfigForm, MachineConfig> test)
    {
        var directory = Path.Combine(Path.GetTempPath(), "OpenNestTests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        try
        {
            var provider = new LocalJsonProvider(directory);
            provider.SaveMachine(new MachineConfig { Name = "Table 1", PostProcessor = post });
            using var form = new MachineConfigForm(provider, new[] { Laser, Router });
            var node = ((TreeView)form.Controls.Find("_tree", true).Single()).Nodes[0];
            Invoke(form, "Tree_AfterSelect", null, new TreeViewEventArgs(node));
            test(form, (MachineConfig)node.Tag);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static ComboBox PostCombo(Form form) => (ComboBox)form.Controls.Find("postCombo", true).Single();

    private static ToolStripSplitButton PostButton(MainForm host) => GetField<ToolStripSplitButton>(host, "postButton");

    private static T GetField<T>(MainForm host, string name) =>
        (T)typeof(MainForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;

    private static void Invoke(Form form, string name, params object?[] args) =>
        (form is MainForm ? typeof(MainForm) : form.GetType())
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, args);

    private static void RunSta(System.Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(90), "The machine post test did not complete.");

    private sealed class PostHost : MainForm
    {
        public required MachineConfig Machine { get; init; }
        public bool Answer { get; set; }
        public List<string> Questions { get; } = [];
        public List<IPostProcessor> Posted { get; } = [];

        protected override void OnLoad(EventArgs e) { }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e) { }

        internal override MachinePost FindMachinePost(Nest nest) =>
            MachinePost.Find(new NestMachine(Machine.Id, Machine.Name), Machine, new[] { Laser, Router });

        internal override bool ConfirmOtherPost(string question)
        {
            Questions.Add(question);
            return Answer;
        }

        internal override Task PostNestAsync(EditNestForm editForm, IPostProcessor postProcessor)
        {
            Posted.Add(postProcessor);
            return Task.CompletedTask;
        }
    }

    private class LaserPost : IPostProcessor
    {
        public virtual string Name => "Laser";
        public string Author => "";
        public string Description => "";
        public void Post(Nest nest, Stream outputStream) { }
        public void Post(Nest nest, string outputFile) { }
    }

    private sealed class RouterPost : LaserPost
    {
        public override string Name => "Router";
    }
}
