using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using SiteBlock.Core;
using SiteBlock.Integration.Tests.Support;

namespace SiteBlock.Integration.Tests.Daemon;

// A multi-site add that loses the service part-way. Expected values: 06-windows.md § siteblock.exe CLI (exit code 2 prints the client's sentence and stops, also in the middle of an add with several sites)
// and 03-daemon-cli-app.md § siteblock CLI. A small stand-in answers the first two requests (the status check, then the first site) with canned replies and is then gone, so the third request finds no service.
public sealed class CliServiceLostMidAddTests
{
    // Serves exactly the given replies, one per connection, then disposes the pipe (and removes a leftover socket file on Unix). Returns the request lines it saw.
    private static async Task<List<string>> ServeThenVanishAsync(string name, string socketPath, byte[][] replies, CancellationToken stop)
    {
        var seen = new List<string>();
        using (var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            foreach (byte[] reply in replies)
            {
                await server.WaitForConnectionAsync(stop);
                var received = new List<byte>();
                var buffer = new byte[4096];
                while (!received.Contains((byte)'\n')) received.AddRange(buffer.AsSpan(0, await server.ReadAsync(buffer, stop)).ToArray());
                seen.Add(Encoding.UTF8.GetString(received.ToArray()).TrimEnd('\n'));
                await server.WriteAsync(reply, stop);
                await server.FlushAsync(stop);
                // Wait for the client to hang up after reading, so the reply is never cut off.
                while (await server.ReadAsync(buffer, stop) > 0) { }
                server.Disconnect();
            }
        }
        if (!OperatingSystem.IsWindows() && File.Exists(socketPath)) File.Delete(socketPath);
        return seen;
    }

    [Fact]
    public async Task Add_ServiceDisappearsAfterTheFirstSite_ExitsTwoPrintsTheSentenceOnceAndNeverTriesTheLaterSites()
    {
        string root = SandboxDaemon.NewRoot();
        try
        {
            // A real status snapshot (password set, one site) to use as the canned reply body.
            StatusSnapshot snapshot;
            using (var daemon = SandboxDaemon.Start())
            {
                daemon.SetupAndAdd("reddit.com");
                snapshot = daemon.Status();
            }
            string pipePath = Path.Combine(root, "siteblock.pipe");
            string name = PipeNames.FromSandboxPath(pipePath);
            static byte[] Line(Response r) => [.. JsonSerializer.SerializeToUtf8Bytes(r), (byte)'\n'];
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var serving = ServeThenVanishAsync(name, pipePath, [Line(Response.Success(snapshot)), Line(Response.Success(snapshot, "a.com is blocked"))], stop.Token);

            var result = await Task.Run(() => Programs.Cli(pipePath, ["add", "a.com", "b.com", "c.com"]));

            var seen = await serving;
            Assert.Equal(2, result.ExitCode);
            Assert.Contains("a.com is blocked", result.StandardOutput);
            // The sentence is printed once: a third and fourth request would each have printed it again.
            Assert.Equal("The SiteBlock service isn't running.", result.StandardError.Trim());
            Assert.DoesNotContain("Nothing was sent", result.StandardError);
            // The stand-in saw the status check and the first site, in that order.
            Assert.Equal(2, seen.Count);
            Assert.Contains("\"status\"", seen[0], StringComparison.OrdinalIgnoreCase);
            Assert.Contains("a.com", seen[1]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
