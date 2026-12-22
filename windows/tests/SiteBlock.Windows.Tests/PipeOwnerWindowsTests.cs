using System.IO;
using System.Text;
using System.Text.Json;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using SiteBlock.Core;

namespace SiteBlock.Windows.Tests;

// Windows-only checks of PipeOwner.IsTrusted against real named pipes. Expected values come from 06-windows.md § PipeServer ("When the pipe is the installed service's pipe")
// and § Testing item 4: an Administrators-owned pipe is trusted, a pipe owned by the test's own user account is refused, and a failure to read the owner gives false.
[SupportedOSPlatform("windows")]
public sealed class PipeOwnerWindowsTests
{
    // True when the current process runs with the Administrators group enabled in its token.
    internal static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    // The first line of an elevated-only test. On GitHub's Windows machine a non-elevated process is a failure (the machine runs elevated, so this would otherwise hide the whole trusted path); elsewhere the fact was already skipped.
    internal static void RequireElevatedOnGitHub()
    {
        if (!IsElevated()) throw new Xunit.Sdk.XunitException("GITHUB_ACTIONS is true but the test process is not elevated, so the trusted-owner path cannot be tested. The runner must run the tests as an administrator.");
    }

    // The same rights DaemonClient asks for when it opens the service's pipe.
    private const PipeAccessRights ClientRights = PipeAccessRights.ReadData | PipeAccessRights.WriteData | PipeAccessRights.ReadAttributes | PipeAccessRights.ReadExtendedAttributes | PipeAccessRights.ReadPermissions;

    private static string UniqueName() => "sbpipeowner-" + Guid.NewGuid().ToString("N");

    // A server pipe whose owner is the given SID. Its access list gives the current user full control (so the server can run) and every signed-in user the client rights.
    private static NamedPipeServerStream CreateServer(string name, SecurityIdentifier owner)
    {
        var security = new PipeSecurity();
        using var me = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(me.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), ClientRights, AccessControlType.Allow));
        security.SetOwner(owner);
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    // Connects a client with the given rights to the server and waits until both ends are connected.
    private static async Task<NamedPipeClientStream> ConnectAsync(NamedPipeServerStream server, string name, PipeAccessRights rights)
    {
        var accepted = server.WaitForConnectionAsync();
        var client = new NamedPipeClientStream(".", name, rights, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
        await client.ConnectAsync(5000);
        await accepted;
        return client;
    }

    [ElevatedFact]
    public async Task IsTrusted_PipeOwnedByAdministratorsGroup_IsTrusted()
    {
        RequireElevatedOnGitHub();
        string name = UniqueName();
        using var server = CreateServer(name, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        using var client = await ConnectAsync(server, name, ClientRights);
        Assert.True(PipeOwner.IsTrusted(client));
    }

    [Fact]
    public async Task IsTrusted_PipeOwnedByTheTestsOwnUserAccount_IsRefused()
    {
        string name = UniqueName();
        using var me = WindowsIdentity.GetCurrent();
        using var server = CreateServer(name, me.User!);
        using var client = await ConnectAsync(server, name, ClientRights);
        // Control: the owner really is the user account, so a false below is the owner rule at work and not a failure to read.
        var owner = (SecurityIdentifier)client.GetAccessControl().GetOwner(typeof(SecurityIdentifier))!;
        Assert.Equal(me.User, owner);
        Assert.False(PipeOwner.IsTrusted(client));
    }

    [ElevatedFact]
    public async Task IsTrusted_ClientWithoutTheReadPermissionsRight_CannotReadTheOwnerAndFailsClosed()
    {
        RequireElevatedOnGitHub();
        string name = UniqueName();
        using var server = CreateServer(name, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        // Positive control on the same pipe: a client with the full right set is trusted, so the false below comes from the missing right alone.
        using (var full = await ConnectAsync(server, name, ClientRights)) Assert.True(PipeOwner.IsTrusted(full));
        server.Disconnect();
        using var limited = await ConnectAsync(server, name, PipeAccessRights.ReadData | PipeAccessRights.WriteData);
        Assert.False(PipeOwner.IsTrusted(limited));
    }

    [Fact]
    public void IsTrusted_NeverConnectedClientPipe_IsFalseAndDoesNotThrow()
    {
        using var client = new NamedPipeClientStream(".", UniqueName(), ClientRights, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
        Assert.False(PipeOwner.IsTrusted(client));
    }

    [Fact]
    public async Task IsTrusted_DisposedClientPipe_IsFalseAndDoesNotThrow()
    {
        string name = UniqueName();
        using var me = WindowsIdentity.GetCurrent();
        using var server = CreateServer(name, me.User!);
        var client = await ConnectAsync(server, name, ClientRights);
        client.Dispose();
        Assert.False(PipeOwner.IsTrusted(client));
    }
}

// A fact for tests that need an elevated process, optionally also the free installed-service pipe name. It skips with a plain reason when it cannot run, except that on GitHub's Windows machine
// (GITHUB_ACTIONS=true) a missing elevation is not skipped here: the test body fails with a clear message instead, so a non-elevated runner cannot hide the trusted path.
[SupportedOSPlatform("windows")]
internal sealed class ElevatedFactAttribute : FactAttribute
{
    public ElevatedFactAttribute(bool needsProductionPipeName = false)
    {
        bool onGitHub = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
        if (!PipeOwnerWindowsTests.IsElevated() && !onGitHub) Skip = "needs an elevated process: only an administrator can create a pipe owned by the Administrators group";
        else if (needsProductionPipeName && File.Exists(@"\\.\pipe\" + PipeNames.Production)) Skip = "the pipe name 'siteblock' is already taken, which means SiteBlock is installed on this PC";
    }
}

// A fact for the tests that run the real DaemonClient against a stand-in on the installed service's pipe name. It skips only when that name is taken (SiteBlock is installed here).
[SupportedOSPlatform("windows")]
internal sealed class StandInFactAttribute : FactAttribute
{
    public StandInFactAttribute()
    {
        if (File.Exists(@"\\.\pipe\" + PipeNames.Production)) Skip = "the pipe name 'siteblock' is already taken, which means SiteBlock is installed on this PC";
    }
}

// DaemonClient against a stand-in on the pipe name "siteblock" (PipeNames.Production), where the owner check applies. Expected values come from 06-windows.md § PipeServer and § Testing item 4:
// an owner that is not SYSTEM or Administrators gives NotRunning with nothing written to the pipe; an Administrators-owned pipe receives the request. One class means these tests run one after another,
// and each disposes its server before the next starts, because they share the one fixed pipe name.
[SupportedOSPlatform("windows")]
public sealed class DaemonClientOwnerCheckTests
{
    private const PipeAccessRights ClientRights = PipeAccessRights.ReadData | PipeAccessRights.WriteData | PipeAccessRights.ReadAttributes | PipeAccessRights.ReadExtendedAttributes | PipeAccessRights.ReadPermissions;

    // A server pipe named "siteblock" owned by the given SID, with the access list the service gives Authenticated Users (the client rights) plus full control for the current user.
    private static NamedPipeServerStream CreateStandIn(SecurityIdentifier owner)
    {
        var security = new PipeSecurity();
        using var me = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(me.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), ClientRights, AccessControlType.Allow));
        security.SetOwner(owner);
        return NamedPipeServerStreamAcl.Create(PipeNames.Production, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    // Accepts one connection, then reads until the client disconnects (or, when replyAfterLine is set, until a newline arrives, after which it writes the reply line). Returns every byte received and whether the client's disconnect was seen.
    private static async Task<(byte[] Received, bool ClientDisconnected)> ServeOnceAsync(NamedPipeServerStream server, byte[]? replyAfterLine)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await server.WaitForConnectionAsync(limit.Token);
        var received = new List<byte>();
        var buffer = new byte[4096];
        while (true)
        {
            int n = await server.ReadAsync(buffer, limit.Token);
            if (n == 0) return ([.. received], true);
            received.AddRange(buffer.AsSpan(0, n).ToArray());
            if (replyAfterLine is not null && received.Contains((byte)'\n'))
            {
                await server.WriteAsync(replyAfterLine, limit.Token);
                await server.FlushAsync(limit.Token);
                return ([.. received], false);
            }
        }
    }

    private static Request SecretRequest() => new(Command.Add, Domain: "example.com", Password: "hunter2-secret");

    [StandInFact]
    public async Task SendAsync_StandInOwnedByTheTestsOwnUser_ThrowsNotRunningAndTheStandInReceivesNoBytes()
    {
        using var me = WindowsIdentity.GetCurrent();
        using var server = CreateStandIn(me.User!);
        // Control: the owner really is the user account, so the refusal below is the owner rule and not something else about the stand-in.
        Assert.Equal(me.User, (SecurityIdentifier)server.GetAccessControl().GetOwner(typeof(SecurityIdentifier))!);
        var served = ServeOnceAsync(server, null);

        var e = await Assert.ThrowsAsync<DaemonClientException>(() => new DaemonClient(PipeNames.Production).SendAsync(SecretRequest()));

        Assert.Equal(ClientError.NotRunning, e.Error);
        var (received, disconnected) = await served;
        Assert.True(disconnected, "the client should have hung up without writing, which the stand-in sees as the end of the stream");
        Assert.Empty(received);
    }

    [ElevatedFact(needsProductionPipeName: true)]
    public async Task SendAsync_StandInOwnedByAdministrators_SendsTheRequestLineAndReturnsTheReply()
    {
        PipeOwnerWindowsTests.RequireElevatedOnGitHub();
        using var server = CreateStandIn(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        byte[] reply = [.. JsonSerializer.SerializeToUtf8Bytes(Response.Failure(ErrorCode.WrongPassword, "stand-in says no")), (byte)'\n'];
        var served = ServeOnceAsync(server, reply);

        var response = await new DaemonClient(PipeNames.Production).SendAsync(SecretRequest());

        var (received, _) = await served;
        // The stand-in got exactly one line, a newline-ended JSON request carrying the command and the password.
        Assert.EndsWith("\n", Encoding.UTF8.GetString(received));
        Assert.Equal(1, received.Count(b => b == (byte)'\n'));
        using var doc = JsonDocument.Parse(received.AsMemory(0, received.Length - 1));
        Assert.Contains("hunter2-secret", Encoding.UTF8.GetString(received));
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
        // The client handed back the stand-in's reply.
        Assert.False(response.Ok);
        Assert.Equal(ErrorCode.WrongPassword, response.ErrorCode);
        Assert.Equal("stand-in says no", response.Error);
    }
}
