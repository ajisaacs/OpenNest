using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using OpenNest.Mcp;

namespace OpenNest.FrontEnd.Tests;

/// <summary>The rule that marks a tool result as a failure, and the mapping of an escaped exception.</summary>
public class McpToolErrorResultsTests
{
    private static CallToolResult Text(params string[] blocks) =>
        new() { Content = blocks.Select(text => (ContentBlock)new TextContentBlock { Text = text }).ToList() };

    private static string OnlyText(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    [Theory]
    [InlineData("Error: plate 7 not found")]
    [InlineData("Error: nothing was released. No group can be released.\n- Mild Steel 0.25 in laser: no thickness\n")]
    // autonest_plate lists what it found before its error line.
    [InlineData("Violation: parts overlap\r\nUnplaced: bracket x2\r\nError: invalid result discarded. Nothing committed.\r\n")]
    // post_nest prints the verification report first.
    [InlineData("Verification: 1 warning\n  Plate 1: rapid over a cut part\nError: C:\\out\\job.cnc already exists. No output was written.")]
    [InlineData("Error:")]
    [InlineData("first line\nError: last line without a line ending")]
    public void ALineStartingWithErrorIsAFailure(string text) => Assert.True(ToolErrorResults.IsErrorText(text));

    [Theory]
    [InlineData("Created plate 0: 60.0 x 120.0\n  Quadrant: 1\n")]
    // Only the start of a line counts: indented text inside a larger answer, such as a group's
    // error under its heading or a continuation line of echoed notes, is not the answer's failure.
    [InlineData("Group Mild Steel 0.25 in laser: Failed\n  Error: the nest could not be saved\n")]
    [InlineData("Notes: Recut 2 pcs\n  Error: first batch on the wrong gauge\n")]
    // make_nests says a release was not recorded in its own words; its nests may be on the server.
    [InlineData("The release was not recorded.\n\nGroup Mild Steel 0.25 in laser: Failed\n  Could not upload the nest: refused\n")]
    // post_nest asking for consent to post despite warnings is not a failure.
    [InlineData("Verification: 1 warning\nPosting blocked: review these warnings. No output was written. To accept the risks, call post_nest again with acknowledgeRisks=true.\n")]
    [InlineData("Fill plate 0 with 'square' (Lattice): failed\n  Parts added: 0\n")]
    [InlineData("=== Errors ===\nfixture stderr\n")]
    [InlineData("The Error: prefix inside a line does not count")]
    [InlineData("error: the prefix is spelled with a capital")]
    [InlineData("Errors: 0")]
    [InlineData(" Error: one leading space is indentation too")]
    [InlineData("Erro")]
    [InlineData("\n")]
    [InlineData("")]
    [InlineData(null)]
    public void OtherTextIsNotAFailure(string text) => Assert.False(ToolErrorResults.IsErrorText(text));

    [Fact]
    public void MarkSetsIsErrorAndLeavesTheText()
    {
        var failed = Text("Error: plate 7 not found");

        Assert.Same(failed, ToolErrorResults.Mark(failed));
        Assert.True(failed.IsError);
        Assert.Equal("Error: plate 7 not found", OnlyText(failed));
    }

    [Fact]
    public void MarkLeavesASuccessUnmarked()
    {
        var created = Text("Created plate 0: 60.0 x 120.0");

        ToolErrorResults.Mark(created);

        Assert.NotEqual(true, created.IsError);
        Assert.Equal("Created plate 0: 60.0 x 120.0", OnlyText(created));
    }

    [Fact]
    public void MarkReadsEveryTextBlockAndIgnoresOtherContent()
    {
        var second = Text("Plate 0:", "Error: a later block failed");
        Assert.True(ToolErrorResults.Mark(second).IsError);

        var image = new CallToolResult
        {
            Content = [new ImageContentBlock { Data = "Error: not text"u8.ToArray(), MimeType = "image/png" }],
        };
        Assert.NotEqual(true, ToolErrorResults.Mark(image).IsError);
        Assert.NotEqual(true, ToolErrorResults.Mark(new CallToolResult()).IsError);
        Assert.NotEqual(true, ToolErrorResults.Mark(new CallToolResult { Content = null! }).IsError);
        Assert.NotEqual(true, ToolErrorResults.Mark(Text((string)null!)).IsError);
        Assert.Null(ToolErrorResults.Mark(null!));
    }

    [Fact]
    public void MarkKeepsAResultThatAlreadySaysItFailed()
    {
        var failed = Text("the tool said so itself");
        failed.IsError = true;

        Assert.True(ToolErrorResults.Mark(failed).IsError);
    }

    [Fact]
    public void AnExceptionBecomesAnErrorResultWithItsMessage()
    {
        var result = ToolErrorResults.FromException(new InvalidOperationException("the strategy failed"));

        Assert.True(result.IsError);
        Assert.Equal("Error: the strategy failed", OnlyText(result));
        Assert.True(ToolErrorResults.IsErrorText(OnlyText(result)));
    }

    [Fact]
    public void AnExceptionWithoutAMessageNamesItsType()
    {
        var result = ToolErrorResults.FromException(new InvalidOperationException(" "));

        Assert.True(result.IsError);
        Assert.Equal("Error: InvalidOperationException", OnlyText(result));
    }

    [Fact]
    public void ProtocolErrorsAndTheRequestsCancellationAreNotToolFailures()
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        var live = CancellationToken.None;

        Assert.True(ToolErrorResults.IsToolFailure(new InvalidOperationException("x"), live));
        Assert.True(ToolErrorResults.IsToolFailure(new ArgumentException("x"), live));
        // A tool may throw McpException to report a failure; only its protocol subtype is the SDK's.
        Assert.True(ToolErrorResults.IsToolFailure(new McpException("x"), live));
        Assert.False(ToolErrorResults.IsToolFailure(new McpProtocolException("Unknown tool: 'x'", McpErrorCode.InvalidParams), live));
        Assert.False(ToolErrorResults.IsToolFailure(new OperationCanceledException(), canceled.Token));
        Assert.False(ToolErrorResults.IsToolFailure(new TaskCanceledException(), canceled.Token));
        // A time-out nobody asked for (an HTTP client's, say) is the tool's failure, not a cancellation.
        Assert.True(ToolErrorResults.IsToolFailure(new TaskCanceledException("timed out"), live));
    }

    [Fact]
    public async Task RunMarksAReturnedFailureAndLeavesASuccess()
    {
        var failed = await ToolErrorResults.RunAsync(_ => ValueTask.FromResult(Text("Error: plate 7 not found")), CancellationToken.None);
        var created = await ToolErrorResults.RunAsync(_ => ValueTask.FromResult(Text("Created plate 0")), CancellationToken.None);

        Assert.True(failed.IsError);
        Assert.Equal("Error: plate 7 not found", OnlyText(failed));
        Assert.NotEqual(true, created.IsError);
    }

    [Fact]
    public async Task RunTurnsAThrownExceptionIntoAnErrorResultAndReportsIt()
    {
        var thrown = new InvalidOperationException("the strategy failed");
        Exception? seen = null;

        var result = await ToolErrorResults.RunAsync(_ => throw thrown, CancellationToken.None, ex => seen = ex);

        Assert.True(result.IsError);
        Assert.Equal("Error: the strategy failed", OnlyText(result));
        Assert.Same(thrown, seen);
    }

    [Fact]
    public async Task RunLetsProtocolErrorsAndCancellationThrough()
    {
        var reported = 0;
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        var protocol = await Assert.ThrowsAsync<McpProtocolException>(async () => await ToolErrorResults.RunAsync(
            _ => throw new McpProtocolException("Unknown tool: 'x'", McpErrorCode.InvalidParams), CancellationToken.None, _ => reported++));
        Assert.Equal(McpErrorCode.InvalidParams, protocol.ErrorCode);
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await ToolErrorResults.RunAsync(
            token => { token.ThrowIfCancellationRequested(); return ValueTask.FromResult(Text("unreached")); },
            canceled.Token, _ => reported++));
        Assert.Equal(0, reported);
    }
}
