using Credfeto.Git.Mcp.History;
using Credfeto.Git.Mcp.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.History;

public sealed class CommitHeaderParserTests : TestBase
{
    private const string SHA = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void EveryFieldIsRead()
    {
        CommitHeader? header = CommitHeaderParser.Parse(
            SHA + "\u001fAuthor Name\u001f2026-01-02T03:04:05+00:00\u001fG\u001fThe subject\u001fBody line\n\nMore\n\n"
        );

        Assert.NotNull(header);
        Assert.Equal(expected: SHA, actual: header.Sha);
        Assert.Equal(expected: "Author Name", actual: header.Author);
        Assert.Equal(expected: "2026-01-02T03:04:05+00:00", actual: header.Date);
        Assert.Equal(expected: "G", actual: header.Signature);
        Assert.Equal(expected: "The subject", actual: header.Subject);
        Assert.Equal(expected: "Body line\n\nMore", actual: header.Body);
    }

    [Fact]
    public void ABodyMayHoldTheSeparator()
    {
        CommitHeader? header = CommitHeaderParser.Parse(SHA + "\u001fa\u001fd\u001fN\u001fs\u001fx\u001fy");

        Assert.NotNull(header);
        Assert.Equal(expected: "x\u001fy", actual: header.Body);
    }

    [Fact]
    public void AnEmptyBodyIsNull()
    {
        CommitHeader? header = CommitHeaderParser.Parse(SHA + "\u001fa\u001fd\u001fN\u001fs\u001f\n");

        Assert.NotNull(header);
        Assert.Null(header.Body);
    }

    [Fact]
    public void TooFewFieldsCannotBeRead()
    {
        Assert.Null(CommitHeaderParser.Parse(SHA + "\u001fa\u001fd"));
    }
}
