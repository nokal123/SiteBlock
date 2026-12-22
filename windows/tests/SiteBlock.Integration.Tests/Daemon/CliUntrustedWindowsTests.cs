using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using SiteBlock.Integration.Tests.Support;

namespace SiteBlock.Integration.Tests.Daemon;

// A fact that runs only on Windows, where the client checks who created the pipe. On the Mac the pipe is a Unix socket and there is no owner check, so Untrusted cannot occur there.
internal sealed class WindowsOnlyFactAttribute : FactAttribute
{
    public WindowsOnlyFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only: the pipe owner check does not exist for Unix sockets";
    }
}

// The real siteblock CLI against a stand-in pipe owned by the test's own user account (not SYSTEM or Administrators), reached through SITEBLOCK_PIPE.
// Expected values: 06-windows.md § siteblock.exe CLI (exit code 2 also when another program holds the pipe) and § PipeServer (the Untrusted sentence, nothing sent).
[SupportedOSPlatform("windows")]
public sealed class CliUntrustedWindowsTests
{
    private const PipeAccessRights ClientRights = PipeAccessRights.ReadData | PipeAccessRights.WriteData | PipeAccessRights.ReadAttributes | PipeAccessRights.ReadExtendedAttributes | PipeAccessRights.ReadPermissions;
    private const string Sentence = "Another program is answering in place of the SiteBlock service.";
    private const string SecondLine = "Nothing was sent to it, so nothing you typed was shared.";

    // A server pipe owned by the current user, with the access list the service gives Authenticated Users.
    private static NamedPipeServerStream CreateUserOwnedStandIn(string name)
    {
        var security = new PipeSecurity();
        using var me = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(me.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), ClientRights, AccessControlType.Allow));
        security.SetOwner(me.User!);
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    // Accepts connections one after another until cancelled and counts every byte any client writes.
    private static async Task<long> CountBytesAsync(NamedPipeServerStream server, CancellationToken stop)
    {
        long total = 0;
        var buffer = new byte[4096];
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await server.WaitForConnectionAsync(stop);
                int n;
                while ((n = await server.ReadAsync(buffer, stop)) > 0) total += n;
                server.Disconnect();
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        return total;
    }

    [WindowsOnlyFact]
    public async Task Cli_PipeOwnedByAnotherAccount_ExitsTwoPrintsTheUntrustedSentenceAndSendsNothing()
    {
        string name = "sbcli-" + Guid.NewGuid().ToString("N");
        using var server = CreateUserOwnedStandIn(name);
        using var stop = new CancellationTokenSource();
        var counting = CountBytesAsync(server, stop.Token);

        // Standard input carries a password, which must never reach the stand-in.
        var status = await Task.Run(() => Programs.Cli(name, ["status"], "hunter2-secret\n"));
        var add = await Task.Run(() => Programs.Cli(name, ["add", "reddit.com", "youtube.com"], "hunter2-secret\nhunter2-secret\n"));
        var unblock = await Task.Run(() => Programs.Cli(name, ["unblock", "reddit.com"], "hunter2-secret\n"));

        stop.Cancel();
        long received = await counting;
        foreach (var result in new[] { status, add, unblock })
        {
            Assert.Equal(2, result.ExitCode);
            // Both lines, in this order, one per line.
            var lines = result.StandardError.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, lines.Length);
            Assert.Equal(Sentence, lines[0]);
            Assert.Equal(SecondLine, lines[1]);
            Assert.DoesNotContain("hunter2-secret", result.StandardOutput + result.StandardError);
        }
        // The add stops at its first request (the status check that asks whether a password exists), so neither site was even attempted and the second one was not tried.
        Assert.DoesNotContain("youtube.com", add.StandardError);
        Assert.Equal(0, received);
    }
}
