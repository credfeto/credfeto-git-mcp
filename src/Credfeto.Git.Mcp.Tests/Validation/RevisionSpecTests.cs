using Credfeto.Git.Mcp.Validation;
using Credfeto.Git.Mcp.Validation.Exceptions;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Validation;

public sealed class RevisionSpecTests : TestBase
{
    [Theory]
    [InlineData("HEAD")]
    [InlineData("HEAD~1")]
    [InlineData("HEAD~9")]
    [InlineData("HEAD~100")]
    [InlineData("abc1234")]
    [InlineData("ABCDEF0")]
    [InlineData("0123456789abcdef0123456789abcdef01234567")]
    [InlineData("main")]
    [InlineData("origin/main")]
    [InlineData("feat/9-read-tools")]
    [InlineData("refs/heads/main")]
    [InlineData("v1.2.3")]
    [InlineData("REBASE_HEAD")]
    [InlineData("ORIG_HEAD")]
    [InlineData("MERGE_HEAD")]
    [InlineData("FETCH_HEAD")]
    public static void AcceptedRevisions(string revision)
    {
        Assert.True(condition: RevisionSpec.IsValid(revision), userMessage: "The revision should be accepted");
        Assert.Equal(expected: revision, actual: RevisionSpec.Validate(revision));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-x")]
    [InlineData("--output=/tmp/x")]
    [InlineData("--all")]
    [InlineData("HEAD~0")]
    [InlineData("HEAD~01")]
    [InlineData("HEAD~101")]
    [InlineData("HEAD~")]
    [InlineData("HEAD~-1")]
    [InlineData("HEAD~1~1")]
    [InlineData("HEAD^")]
    [InlineData("HEAD^2")]
    [InlineData("HEAD@{1}")]
    [InlineData("main..HEAD")]
    [InlineData("main...HEAD")]
    [InlineData(":README.md")]
    [InlineData(":/fix")]
    [InlineData("HEAD:README.md")]
    [InlineData("../x")]
    [InlineData("/etc/passwd")]
    [InlineData("main^{tree}")]
    [InlineData("a b")]
    [InlineData("@")]
    public static void RefusedRevisions(string? revision)
    {
        Assert.False(condition: RevisionSpec.IsValid(revision), userMessage: "The revision should be refused");
        _ = Assert.Throws<InvalidRevisionException>(() => RevisionSpec.Validate(revision));
    }
}
