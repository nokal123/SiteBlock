using SiteBlock.Core;

namespace SiteBlock.Core.Tests;

// Which pipe owners the client trusts. Expected values come from 06-windows.md § PipeServer (the paragraph "When the pipe is the installed service's pipe"):
// only the exact security IDs S-1-5-18 (SYSTEM) and S-1-5-32-544 (Administrators group) are trusted; every other value, and an unreadable owner (null), is not.
public sealed class PipeOwnerTests
{
    [Theory]
    [InlineData("S-1-5-18")]
    [InlineData("S-1-5-32-544")]
    public void IsTrustedSid_SystemAndAdministratorsGroup_AreTrusted(string sid) => Assert.True(PipeOwner.IsTrustedSid(sid));

    [Fact]
    public void IsTrustedSid_Null_IsNotTrusted() => Assert.False(PipeOwner.IsTrustedSid(null));

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData(" S-1-5-18")]
    [InlineData("S-1-5-18 ")]
    [InlineData("S-1-5-18\n")]
    [InlineData("\nS-1-5-32-544")]
    [InlineData("S-1-5-32-544 ")]
    [InlineData("S-1-5-18\0")]
    public void IsTrustedSid_EmptyWhitespaceOrPaddedTrustedSid_IsNotTrusted(string sid) => Assert.False(PipeOwner.IsTrustedSid(sid));

    [Theory]
    [InlineData("s-1-5-18")]
    [InlineData("s-1-5-32-544")]
    public void IsTrustedSid_LowerCaseTrustedSid_IsNotTrusted(string sid) => Assert.False(PipeOwner.IsTrustedSid(sid));

    [Theory]
    [InlineData("S-1-5-180")]
    [InlineData("S-1-5-1")]
    [InlineData("S-1-5-32-5440")]
    [InlineData("S-1-5-32-545")]
    [InlineData("S-1-5-32-543")]
    [InlineData("S-1-5-11")]
    [InlineData("S-1-5-19")]
    [InlineData("S-1-5-20")]
    [InlineData("S-1-1-0")]
    [InlineData("S-1-5-18-0")]
    [InlineData("S-1-5-32")]
    public void IsTrustedSid_NearMissAndWellKnownOtherSids_AreNotTrusted(string sid) => Assert.False(PipeOwner.IsTrustedSid(sid));

    [Theory]
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-1001")]
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-500")]
    public void IsTrustedSid_UserAccountSidsIncludingTheBuiltInAdministratorUser_AreNotTrusted(string sid) => Assert.False(PipeOwner.IsTrustedSid(sid));

    [Theory]
    [InlineData("SY")]
    [InlineData("BA")]
    public void IsTrustedSid_SddlShortNames_AreNotTrusted(string name) => Assert.False(PipeOwner.IsTrustedSid(name));

    // Refusal: the three-way decision. 06-windows.md § PipeServer: an owner that cannot be read is NotRunning, SYSTEM and Administrators proceed (no refusal), any other readable owner is Untrusted.
    [Fact]
    public void Refusal_NoReadableOwner_IsNotRunning() => Assert.Equal(ClientError.NotRunning, PipeOwner.Refusal(null));

    [Theory]
    [InlineData("S-1-5-18")]
    [InlineData("S-1-5-32-544")]
    public void Refusal_TrustedOwner_IsNoRefusal(string sid) => Assert.Null(PipeOwner.Refusal(sid));

    [Theory]
    [InlineData("S-1-5-21-1111111111-2222222222-3333333333-1001")]
    [InlineData("S-1-5-32-545")]
    [InlineData("S-1-5-19")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("S-1-5-18 ")]
    [InlineData(" S-1-5-32-544")]
    [InlineData("s-1-5-18")]
    [InlineData("s-1-5-32-544")]
    public void Refusal_AnyOtherReadableOwner_IsUntrustedNotNotRunning(string sid) => Assert.Equal(ClientError.Untrusted, PipeOwner.Refusal(sid));
}
