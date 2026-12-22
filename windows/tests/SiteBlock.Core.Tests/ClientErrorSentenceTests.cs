using SiteBlock.Core;

namespace SiteBlock.Core.Tests;

// The sentence each client error carries. Untrusted is written in 06-windows.md § PipeServer. The design plans do not quote the other three, so those are pinned to the sentences the last release shipped (the task says they must not change).
public sealed class ClientErrorSentenceTests
{
    [Theory]
    [InlineData(ClientError.NotRunning, "The SiteBlock service isn't running.")]
    [InlineData(ClientError.Timeout, "The SiteBlock service did not answer in time.")]
    [InlineData(ClientError.BadResponse, "The SiteBlock service sent a reply that could not be understood.")]
    [InlineData(ClientError.Untrusted, "Another program is answering in place of the SiteBlock service.")]
    public void Message_EachClientError_IsItsExactSentenceAndCarriesTheError(ClientError error, string sentence)
    {
        var e = new DaemonClientException(error);
        Assert.Equal(sentence, e.Message);
        Assert.Equal(error, e.Error);
    }

    [Fact]
    public void Message_TheFourSentences_AreAllDifferent()
    {
        var all = Enum.GetValues<ClientError>().Select(error => new DaemonClientException(error).Message).ToList();
        Assert.Equal(4, all.Count);
        Assert.Equal(all.Count, all.Distinct().Count());
    }
}
