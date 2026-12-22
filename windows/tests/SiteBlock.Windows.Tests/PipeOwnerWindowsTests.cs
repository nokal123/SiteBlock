using System.IO;
using System.Text;
using System.Text.Json;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using SiteBlock.Core;

namespace SiteBlock.Windows.Tests;

// Windows-only checks of PipeOwner.ReadOwnerSid against real named pipes. Expected values come from 06-windows.md § PipeServer (owner check paragraphs) and § Testing item 4:
// the Administrators group for a pipe that names it, the test's own account for one that names that account, nothing when the client is not connected or lacks the read-permissions right.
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

    // ReadOwnerSid returns the owner's security ID text from the connected pipe. Expected values: 06-windows.md § PipeServer (owner read through the connection; null when it cannot be read).
    [Fact]
    public async Task ReadOwnerSid_PipeOwnedByTheTestsOwnUserAccount_ReturnsThatUsersSid()
    {
        string name = UniqueName();
        using var me = WindowsIdentity.GetCurrent();
        using var server = CreateServer(name, me.User!);
        using var client = await ConnectAsync(server, name, ClientRights);
        Assert.Equal(me.User!.Value, PipeOwner.ReadOwnerSid(client));
        // The client trusts only SYSTEM and Administrators, so this owner is refused.
        Assert.False(PipeOwner.IsTrustedSid(PipeOwner.ReadOwnerSid(client)));
    }

    [ElevatedFact]
    public async Task ReadOwnerSid_PipeOwnedByAdministratorsGroup_ReturnsTheAdministratorsSid()
    {
        RequireElevatedOnGitHub();
        string name = UniqueName();
        using var server = CreateServer(name, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        using var client = await ConnectAsync(server, name, ClientRights);
        Assert.Equal("S-1-5-32-544", PipeOwner.ReadOwnerSid(client));
        Assert.True(PipeOwner.IsTrustedSid(PipeOwner.ReadOwnerSid(client)));
    }

    [Fact]
    public void ReadOwnerSid_NeverConnectedClientPipe_IsNullAndDoesNotThrow()
    {
        using var client = new NamedPipeClientStream(".", UniqueName(), ClientRights, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
        Assert.Null(PipeOwner.ReadOwnerSid(client));
    }

    [Fact]
    public async Task ReadOwnerSid_DisposedClientPipe_IsNullAndDoesNotThrow()
    {
        string name = UniqueName();
        using var me = WindowsIdentity.GetCurrent();
        using var server = CreateServer(name, me.User!);
        var client = await ConnectAsync(server, name, ClientRights);
        // Control: while connected the owner reads fine, so the null below comes from the disposal.
        Assert.NotNull(PipeOwner.ReadOwnerSid(client));
        client.Dispose();
        Assert.Null(PipeOwner.ReadOwnerSid(client));
    }

    // The assumption the whole Windows integration suite rests on: a pipe the elevated test process creates with the service's own access list and no owner named is owned by the Administrators group,
    // which is what lets a client accept a sandbox service. 06-windows.md § Testing item 4.
    [ElevatedFact]
    public async Task ReadOwnerSid_PipeCreatedElevatedWithTheServicesAccessListAndNoOwnerNamed_IsTheAdministratorsGroup()
    {
        RequireElevatedOnGitHub();
        string name = UniqueName();
        using var server = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, SiteBlock.Service.PipeServer.BuildSecurity(sandbox: true));
        using var client = await ConnectAsync(server, name, ClientRights);
        string? owner = PipeOwner.ReadOwnerSid(client);
        Assert.True(owner == "S-1-5-32-544", $"expected the Administrators group S-1-5-32-544 as the owner, but the owner read was '{owner ?? "(unreadable)"}'");
    }

    [ElevatedFact]
    public async Task ReadOwnerSid_ClientWithoutTheReadPermissionsRight_IsNull()
    {
        RequireElevatedOnGitHub();
        string name = UniqueName();
        using var server = CreateServer(name, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        // Positive control on the same pipe: with the full right set the owner reads, so the null below comes from the missing right alone.
        using (var full = await ConnectAsync(server, name, ClientRights)) Assert.Equal("S-1-5-32-544", PipeOwner.ReadOwnerSid(full));
        server.Disconnect();
        using var limited = await ConnectAsync(server, name, PipeAccessRights.ReadData | PipeAccessRights.WriteData);
        Assert.Null(PipeOwner.ReadOwnerSid(limited));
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

// DaemonClient against stand-in pipes, where the owner check applies on Windows for every pipe name. Expected values come from 06-windows.md § PipeServer and § Testing item 4: an owner that is not
// SYSTEM or Administrators gives Untrusted with nothing written to the pipe, whichever way the client was pointed at the pipe (the name "siteblock", a name passed to the constructor, or a name in
// SITEBLOCK_PIPE); an Administrators-owned pipe receives the request and its reply comes back.
// The "siteblock" name and the SITEBLOCK_PIPE variable are shared by the whole process, so every test that touches either is in this one class (xunit runs a class's tests one after another),
// and each test disposes its server and restores the variable before the next starts.
// Design change, not a test bent to the code: a user-owned "siteblock" stand-in used to expect NotRunning; the design now says Untrusted, and NotRunning is kept for an owner that cannot be read.
[SupportedOSPlatform("windows")]
public sealed class DaemonClientOwnerCheckTests
{
    private const PipeAccessRights ClientRights = PipeAccessRights.ReadData | PipeAccessRights.WriteData | PipeAccessRights.ReadAttributes | PipeAccessRights.ReadExtendedAttributes | PipeAccessRights.ReadPermissions;
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    // A server pipe with the given name owned by the given SID, with the access list the service gives Authenticated Users (the client rights) plus full control for the current user.
    private static NamedPipeServerStream CreateStandIn(string name, SecurityIdentifier owner)
    {
        var security = new PipeSecurity();
        using var me = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(me.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), ClientRights, AccessControlType.Allow));
        security.SetOwner(owner);
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    // A pipe name no real SiteBlock service uses.
    private static string RandomName() => "sbstandin-" + Guid.NewGuid().ToString("N");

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

    // Sets SITEBLOCK_PIPE for the duration of the body and puts the old value back, whatever happens.
    private static async Task WithPipeVariable(string? value, Func<Task> body)
    {
        string? before = Environment.GetEnvironmentVariable("SITEBLOCK_PIPE");
        Environment.SetEnvironmentVariable("SITEBLOCK_PIPE", value);
        try { await body(); }
        finally { Environment.SetEnvironmentVariable("SITEBLOCK_PIPE", before); }
    }

    // A stand-in owned by the test's own user: the client must report Untrusted and the stand-in must see the client hang up without a single byte.
    private static async Task AssertUserOwnedStandInIsRefusedAsync(string pipeName, Func<DaemonClient> makeClient)
    {
        using var me = WindowsIdentity.GetCurrent();
        using var server = CreateStandIn(pipeName, me.User!);
        // Control: the owner really is the user account, so the refusal below is the owner rule and not something else about the stand-in.
        Assert.Equal(me.User, (SecurityIdentifier)server.GetAccessControl().GetOwner(typeof(SecurityIdentifier))!);
        var served = ServeOnceAsync(server, null);

        var e = await Assert.ThrowsAsync<DaemonClientException>(() => makeClient().SendAsync(SecretRequest()));

        Assert.Equal(ClientError.Untrusted, e.Error);
        Assert.Equal("Another program is answering in place of the SiteBlock service.", e.Message);
        var (received, disconnected) = await served;
        Assert.True(disconnected, "the client should have hung up without writing, which the stand-in sees as the end of the stream");
        Assert.Empty(received);
    }

    // The Administrators-owned twin: the stand-in gets one newline-ended JSON line with the command and the password, and the client returns the stand-in's reply.
    private static async Task AssertAdministratorsOwnedStandInIsAnsweredAsync(string pipeName, Func<DaemonClient> makeClient)
    {
        PipeOwnerWindowsTests.RequireElevatedOnGitHub();
        using var server = CreateStandIn(pipeName, Administrators);
        byte[] reply = [.. JsonSerializer.SerializeToUtf8Bytes(Response.Failure(ErrorCode.WrongPassword, "stand-in says no")), (byte)'\n'];
        var served = ServeOnceAsync(server, reply);

        var response = await makeClient().SendAsync(SecretRequest());

        var (received, _) = await served;
        Assert.EndsWith("\n", Encoding.UTF8.GetString(received));
        Assert.Equal(1, received.Count(b => b == (byte)'\n'));
        using var doc = JsonDocument.Parse(received.AsMemory(0, received.Length - 1));
        Assert.Contains("hunter2-secret", Encoding.UTF8.GetString(received));
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
        Assert.False(response.Ok);
        Assert.Equal(ErrorCode.WrongPassword, response.ErrorCode);
        Assert.Equal("stand-in says no", response.Error);
    }

    [StandInFact]
    public async Task SendAsync_StandInNamedSiteblockOwnedByTheTestsOwnUser_ThrowsUntrustedAndTheStandInReceivesNoBytes()
    {
        await WithPipeVariable(null, () => AssertUserOwnedStandInIsRefusedAsync(PipeNames.Production, () => new DaemonClient(PipeNames.Production)));
    }

    [ElevatedFact(needsProductionPipeName: true)]
    public async Task SendAsync_StandInNamedSiteblockOwnedByAdministrators_SendsTheRequestLineAndReturnsTheReply()
    {
        await WithPipeVariable(null, () => AssertAdministratorsOwnedStandInIsAnsweredAsync(PipeNames.Production, () => new DaemonClient(PipeNames.Production)));
    }

    [Fact]
    public async Task SendAsync_RandomNameOwnedByTheTestsOwnUserPassedToTheConstructor_ThrowsUntrustedAndTheStandInReceivesNoBytes()
    {
        string name = RandomName();
        await WithPipeVariable(null, () => AssertUserOwnedStandInIsRefusedAsync(name, () => new DaemonClient(name)));
    }

    [ElevatedFact]
    public async Task SendAsync_RandomNameOwnedByAdministratorsPassedToTheConstructor_SendsTheRequestLineAndReturnsTheReply()
    {
        string name = RandomName();
        await WithPipeVariable(null, () => AssertAdministratorsOwnedStandInIsAnsweredAsync(name, () => new DaemonClient(name)));
    }

    // The environment-variable gap: a program running as the person can set SITEBLOCK_PIPE for the tray app and the CLI, so a pipe reached that way must be checked like the installed one.
    [Fact]
    public async Task SendAsync_PipeNamedBySiteblockPipeVariableOwnedByTheTestsOwnUser_ThrowsUntrustedAndTheStandInReceivesNoBytes()
    {
        string name = RandomName();
        await WithPipeVariable(name, () => AssertUserOwnedStandInIsRefusedAsync(name, () => new DaemonClient()));
    }

    [Fact]
    public async Task SendAsync_PipeNamedBySiteblockPipeVariableAsAFullPipeAddressOwnedByTheTestsOwnUser_ThrowsUntrustedAndTheStandInReceivesNoBytes()
    {
        string name = RandomName();
        await WithPipeVariable(@"\\.\pipe\" + name, () => AssertUserOwnedStandInIsRefusedAsync(name, () => new DaemonClient()));
    }

    [ElevatedFact]
    public async Task SendAsync_PipeNamedBySiteblockPipeVariableOwnedByAdministrators_SendsTheRequestLineAndReturnsTheReply()
    {
        string name = RandomName();
        await WithPipeVariable(name, () => AssertAdministratorsOwnedStandInIsAnsweredAsync(name, () => new DaemonClient()));
    }

    [Fact]
    public async Task WithPipeVariable_AfterABodyThatThrows_RestoresThePreviousValue()
    {
        string? before = Environment.GetEnvironmentVariable("SITEBLOCK_PIPE");
        await Assert.ThrowsAsync<InvalidOperationException>(() => WithPipeVariable("sbstandin-restore-check", () => throw new InvalidOperationException("boom")));
        Assert.Equal(before, Environment.GetEnvironmentVariable("SITEBLOCK_PIPE"));
    }

    // The sandbox form of SITEBLOCK_PIPE: an absolute path, which the client turns into the sandbox pipe name with PipeNames.FromSandboxPath, as a sandbox service does for itself.
    private static string SandboxPipePath() => Path.Combine(Path.GetTempPath(), "sbstandin-" + Guid.NewGuid().ToString("N"), "siteblock.pipe");

    [Fact]
    public async Task SendAsync_SandboxPathInSiteblockPipeVariableOwnedByTheTestsOwnUser_ThrowsUntrustedAndTheStandInReceivesNoBytes()
    {
        string path = SandboxPipePath();
        await WithPipeVariable(path, () => AssertUserOwnedStandInIsRefusedAsync(PipeNames.FromSandboxPath(path), () => new DaemonClient()));
    }

    [ElevatedFact]
    public async Task SendAsync_SandboxPathInSiteblockPipeVariableOwnedByAdministrators_SendsTheRequestLineAndReturnsTheReply()
    {
        string path = SandboxPipePath();
        await WithPipeVariable(path, () => AssertAdministratorsOwnedStandInIsAnsweredAsync(PipeNames.FromSandboxPath(path), () => new DaemonClient()));
    }

    // A stand-in that withholds the "read permissions" right. A pipe's owner gets that right implicitly, unless the access list has an entry for OWNER RIGHTS (S-1-3-4); this one does, and it
    // gives OWNER RIGHTS and Authenticated Users only the four rights without read permissions and grants nothing to Administrators or SYSTEM. 06-windows.md § PipeServer: the client's connection
    // then fails, the client reports NotRunning, and nothing is sent.
    private static NamedPipeServerStream CreateWithoutReadPermissions(string name)
    {
        const PipeAccessRights withoutReadPermissions = PipeAccessRights.ReadData | PipeAccessRights.WriteData | PipeAccessRights.ReadAttributes | PipeAccessRights.ReadExtendedAttributes;
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier("S-1-3-4"), withoutReadPermissions, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), withoutReadPermissions, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    [Fact]
    public async Task SendAsync_StandInThatWithholdsTheReadPermissionsRight_ThrowsNotRunningAndTheStandInReceivesNoConnection()
    {
        string name = RandomName();
        await WithPipeVariable(null, async () =>
        {
            // Controls on one stand-in: the client's five rights are refused with access denied, and the four rights without read permissions connect. So the NotRunning below is the missing right and nothing else.
            using (var control = CreateWithoutReadPermissions(name))
            {
                using var five = new NamedPipeClientStream(".", name, ClientRights, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => five.ConnectAsync(5000));
                var accepted = control.WaitForConnectionAsync();
                using var four = new NamedPipeClientStream(".", name, PipeAccessRights.ReadData | PipeAccessRights.WriteData | PipeAccessRights.ReadAttributes | PipeAccessRights.ReadExtendedAttributes, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
                await four.ConnectAsync(5000);
                await accepted;
            }
            using var server = CreateWithoutReadPermissions(name);
            using var stop = new CancellationTokenSource();
            var waiting = server.WaitForConnectionAsync(stop.Token);

            var e = await Assert.ThrowsAsync<DaemonClientException>(() => new DaemonClient(name).SendAsync(SecretRequest()));

            Assert.Equal(ClientError.NotRunning, e.Error);
            // The stand-in never saw a connection, so it received nothing.
            Assert.False(waiting.IsCompleted);
            stop.Cancel();
        });
    }
}
