using System.Collections.Generic;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Stash;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Stash;

public sealed class StashListParserTests : TestBase
{
    private const string FIRST = "1111111111111111111111111111111111111111";
    private const string SECOND = "2222222222222222222222222222222222222222";
    private const string THIRD = "3333333333333333333333333333333333333333";

    [Fact]
    public void EntriesAreNumberedNewestFirstWithTheirBranchAndMessage()
    {
        IReadOnlyList<StashEntry> entries = StashListParser.Parse(
            FIRST
                + "\u001fOn feature/x: my: message\0"
                + SECOND
                + "\u001fWIP on main: abc1234 first\0"
                + THIRD
                + "\u001fWIP on (no branch): abc1234 first\0"
        );

        Assert.Equal(
            expected:
            [
                new StashEntry(Index: 0, Sha: FIRST, Branch: "feature/x", Message: "my: message"),
                new StashEntry(Index: 1, Sha: SECOND, Branch: "main", Message: "abc1234 first"),
                new StashEntry(Index: 2, Sha: THIRD, Branch: null, Message: "abc1234 first"),
            ],
            actual: entries
        );
    }

    [Theory]
    [InlineData("autostash")]
    [InlineData("On main")]
    [InlineData("On : no branch")]
    public static void ASubjectInAnotherShapeIsKeptWhole(string subject)
    {
        StashEntry entry = Assert.Single(StashListParser.Parse(FIRST + "\u001f" + subject + "\0"));

        Assert.Equal(expected: new(Index: 0, Sha: FIRST, Branch: null, Message: subject), actual: entry);
    }

    [Fact]
    public void ARecordWithoutASubjectIsSkipped()
    {
        StashEntry entry = Assert.Single(StashListParser.Parse("\n\0" + FIRST + "\u001fOn main: kept\0"));

        Assert.Equal(expected: new(Index: 0, Sha: FIRST, Branch: "main", Message: "kept"), actual: entry);
    }

    [Fact]
    public void NoOutputIsNoEntries()
    {
        Assert.Empty(StashListParser.Parse(string.Empty));
    }
}
