using SiteBlock.AppLogic;
using SiteBlock.Core;
using static SiteBlock.AppLogic.Tests.Fixtures;

namespace SiteBlock.AppLogic.Tests;

// The two forms of the "not running" screen. Expected values are the sentences in 06-windows.md § Tray App → The panel and § PipeServer, written out here so a changed constant is caught.
public sealed class UntrustedScreenTests
{
    private const string UntrustedHeadline = "Another program is answering in place of the SiteBlock service.";
    private const string UntrustedExplanation = "SiteBlock sent it nothing, so nothing you typed was shared. To get SiteBlock back:";
    private const string UntrustedRepair = "Restart the PC. If this message is still here afterwards, a program on this PC is posing as SiteBlock. Remove that program, then double-click Install SiteBlock.cmd again.";
    private const string StoppedHeadline = "The SiteBlock service isn't running.";
    private const string StoppedExplanation = "While the service is stopped, nothing repairs the blocks or carries out unblocks. To start it again:";
    private const string StoppedRepair = "Open the SiteBlock folder you downloaded and double-click Install SiteBlock.cmd again. It asks Windows for administrator rights and repairs the install.";

    private static (PanelModel Panel, StatusModel Status, FakeDaemonClient Client) Make()
    {
        var client = new FakeDaemonClient(Snapshot());
        var status = new StatusModel(client, new ManualClock(), new InlineUiDispatcher());
        return (new PanelModel(status), status, client);
    }

    private static void Fail(FakeDaemonClient client, ClientError error) => client.Handler = _ => throw new DaemonClientException(error);

    private static void AssertUntrustedForm(PanelModel panel, StatusModel status)
    {
        Assert.Equal(PanelScreen.NotRunning, panel.Screen);
        Assert.Equal(UntrustedHeadline, panel.NotRunningMessage);
        Assert.Equal(UntrustedExplanation, panel.UnreachableExplanation);
        Assert.Equal(UntrustedRepair, panel.UnreachableRepair);
        Assert.True(status.Connection.AnotherProgramAnswers);
        Assert.True(status.ServiceUnreachable);
    }

    private static void AssertStoppedForm(PanelModel panel, StatusModel status)
    {
        Assert.Equal(PanelScreen.NotRunning, panel.Screen);
        Assert.Equal(StoppedHeadline, panel.NotRunningMessage);
        Assert.Equal(StoppedExplanation, panel.UnreachableExplanation);
        Assert.Equal(StoppedRepair, panel.UnreachableRepair);
        Assert.False(status.Connection.AnotherProgramAnswers);
        Assert.True(status.ServiceUnreachable);
    }

    [Fact]
    public async Task Refresh_FailsWithUntrusted_ShowsTheUntrustedForm()
    {
        var (panel, status, client) = Make();
        Fail(client, ClientError.Untrusted);
        await status.RefreshAsync();
        AssertUntrustedForm(panel, status);
    }

    [Fact]
    public async Task Refresh_FailsWithNotRunning_ShowsTheStoppedServiceForm()
    {
        var (panel, status, client) = Make();
        Fail(client, ClientError.NotRunning);
        await status.RefreshAsync();
        AssertStoppedForm(panel, status);
    }

    [Theory]
    [InlineData(ClientError.BadResponse)]
    [InlineData(ClientError.Timeout)]
    public async Task Refresh_FailsWithOtherClientErrors_NeverShowsTheUntrustedForm(ClientError error)
    {
        var (panel, status, client) = Make();
        Fail(client, error);
        await status.RefreshAsync();
        Assert.False(status.Connection.AnotherProgramAnswers);
        Assert.Equal(StoppedExplanation, panel.UnreachableExplanation);
        Assert.Equal(StoppedRepair, panel.UnreachableRepair);
    }

    [Fact]
    public async Task Refresh_ServiceRefusesWithAnErrorReply_DoesNotShowTheUntrustedForm()
    {
        var (_, status, client) = Make();
        client.Handler = _ => Task.FromResult(Response.Failure(ErrorCode.Internal, "no"));
        await status.RefreshAsync();
        Assert.True(status.ServiceUnreachable);
        Assert.False(status.Connection.AnotherProgramAnswers);
    }

    [Fact]
    public async Task Add_FailsWithUntrusted_SwitchesTheScreenToTheUntrustedFormAndShowsTheSentence()
    {
        var (panel, status, client) = Make();
        await status.RefreshAsync();
        Assert.Equal(PanelScreen.Home, panel.Screen);
        Fail(client, ClientError.Untrusted);

        bool accepted = await status.AddAsync("reddit.com");

        Assert.False(accepted);
        AssertUntrustedForm(panel, status);
        Assert.Equal(UntrustedHeadline, status.Feedback?.Text);
        Assert.True(status.Feedback?.IsError);
    }

    [Fact]
    public async Task Add_FailsWithNotRunning_SwitchesTheScreenToTheStoppedServiceForm()
    {
        var (panel, status, client) = Make();
        await status.RefreshAsync();
        Fail(client, ClientError.NotRunning);
        await status.AddAsync("reddit.com");
        AssertStoppedForm(panel, status);
    }

    [Fact]
    public async Task Add_FailsWithTimeout_KeepsTheHomeScreenAndNoUntrustedForm()
    {
        var (panel, status, client) = Make();
        await status.RefreshAsync();
        Fail(client, ClientError.Timeout);

        await status.AddAsync("reddit.com");

        Assert.Equal(PanelScreen.Home, panel.Screen);
        Assert.False(status.ServiceUnreachable);
        Assert.False(status.Connection.AnotherProgramAnswers);
    }

    [Fact]
    public async Task Screen_UntrustedThenNotRunning_ShowsTheStoppedServiceLines()
    {
        var (panel, status, client) = Make();
        Fail(client, ClientError.Untrusted);
        await status.RefreshAsync();
        AssertUntrustedForm(panel, status);
        Fail(client, ClientError.NotRunning);
        await status.RefreshAsync();
        AssertStoppedForm(panel, status);
    }

    [Fact]
    public async Task Screen_NotRunningThenUntrusted_ShowsTheUntrustedLines()
    {
        var (panel, status, client) = Make();
        Fail(client, ClientError.NotRunning);
        await status.RefreshAsync();
        AssertStoppedForm(panel, status);
        Fail(client, ClientError.Untrusted);
        await status.RefreshAsync();
        AssertUntrustedForm(panel, status);
    }

    [Fact]
    public async Task Screen_UntrustedThenAGoodStatus_ReturnsToHomeAndClearsTheFlag()
    {
        var (panel, status, client) = Make();
        Fail(client, ClientError.Untrusted);
        await status.RefreshAsync();
        client.Handler = null;
        await status.RefreshAsync();
        Assert.Equal(PanelScreen.Home, panel.Screen);
        Assert.False(status.Connection.AnotherProgramAnswers);
        Assert.False(status.ServiceUnreachable);
        // A later stopped-service failure starts from the stopped form, not from a leftover flag.
        Fail(client, ClientError.NotRunning);
        await status.RefreshAsync();
        AssertStoppedForm(panel, status);
    }

    [Fact]
    public async Task Add_UntrustedReplyArrivesAfterANewerGoodStatus_IsIgnored()
    {
        var (panel, status, client) = Make();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var addArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Handler = async request =>
        {
            if (request.Command != Command.Add) return Response.Success(Snapshot());
            addArrived.SetResult();
            await release.Task;
            throw new DaemonClientException(ClientError.Untrusted);
        };

        Task<bool> add = status.AddAsync("reddit.com");
        await addArrived.Task;
        // The newer status request is sent after the add and answers first.
        await status.RefreshAsync();
        Assert.Equal(PanelScreen.Home, panel.Screen);
        release.SetResult();
        await add;

        Assert.Equal(PanelScreen.Home, panel.Screen);
        Assert.False(status.Connection.AnotherProgramAnswers);
        Assert.False(status.ServiceUnreachable);
    }

    [Fact]
    public async Task Refresh_UntrustedReplyArrivesAfterANewerGoodCommandAnswer_IsIgnored()
    {
        var (panel, status, client) = Make();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var untrustedAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.Handler = async request =>
        {
            if (request.Command == Command.Status)
            {
                untrustedAsked.SetResult();
                await release.Task;
                throw new DaemonClientException(ClientError.Untrusted);
            }
            return Response.Success(Snapshot());
        };

        Task refresh = status.RefreshAsync();
        await untrustedAsked.Task;
        Assert.True(await status.AddAsync("reddit.com"));
        release.SetResult();
        await refresh;

        Assert.Equal(PanelScreen.Home, panel.Screen);
        Assert.False(status.Connection.AnotherProgramAnswers);
    }

    [Fact]
    public async Task ServiceUnreachable_InTheUntrustedForm_IsTrueSoTheTrayShowsTheSlashedShield()
    {
        var (_, status, client) = Make();
        Assert.False(status.ServiceUnreachable);
        Fail(client, ClientError.Untrusted);
        await status.RefreshAsync();
        Assert.True(status.ServiceUnreachable);
    }

    [Fact]
    public async Task Screen_FormChangesFromStoppedToUntrustedWhileStillNotRunning_RaisesAScreenChangedNotification()
    {
        var (panel, status, client) = Make();
        Fail(client, ClientError.NotRunning);
        await status.RefreshAsync();
        var changed = new List<string?>();
        panel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Fail(client, ClientError.Untrusted);
        await status.RefreshAsync();
        // The window redraws the screen from Screen-changed notifications, so a switch of form must raise one even though the screen stays NotRunning.
        Assert.Contains(nameof(PanelModel.Screen), changed);
    }
}
