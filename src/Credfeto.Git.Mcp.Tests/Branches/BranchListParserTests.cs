using System.Collections.Generic;
using Credfeto.Git.Mcp.Branches;
using Credfeto.Git.Mcp.Models;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Branches;

public sealed class BranchListParserTests : TestBase
{
    private const string SHA = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void ABranchAheadAndBehindIsRead()
    {
        BranchInfo branch = Assert.Single(
            BranchListParser.Parse(
                "refs/heads/feat/x\u001f" + SHA + "\u001forigin/feat/x\u001fahead 2, behind 3\u001f*\u001f\n"
            )
        );

        Assert.Equal(expected: "feat/x", actual: branch.Name);
        Assert.Equal(expected: SHA, actual: branch.Sha);
        Assert.Equal(expected: "origin/feat/x", actual: branch.Upstream);
        Assert.Equal(expected: 2, actual: branch.Ahead);
        Assert.Equal(expected: 3, actual: branch.Behind);
        Assert.False(condition: branch.UpstreamGone, userMessage: "The upstream exists");
        Assert.True(condition: branch.Current, userMessage: "* marks the current branch");
    }

    [Theory]
    [InlineData("", 0, 0)]
    [InlineData("ahead 4", 4, 0)]
    [InlineData("behind 5", 0, 5)]
    public static void PartialTrackingIsRead(string track, int ahead, int behind)
    {
        BranchInfo branch = Assert.Single(
            BranchListParser.Parse("refs/heads/main\u001f" + SHA + "\u001forigin/main\u001f" + track + "\u001f \u001f")
        );

        Assert.Equal(expected: ahead, actual: branch.Ahead);
        Assert.Equal(expected: behind, actual: branch.Behind);
        Assert.False(condition: branch.Current, userMessage: "A space marks a branch that is not current");
    }

    [Fact]
    public void AGoneUpstreamHasNoCounts()
    {
        BranchInfo branch = Assert.Single(
            BranchListParser.Parse("refs/heads/old\u001f" + SHA + "\u001forigin/old\u001fgone\u001f \u001f")
        );

        Assert.True(condition: branch.UpstreamGone, userMessage: "gone marks a deleted upstream");
        Assert.Null(branch.Ahead);
        Assert.Null(branch.Behind);
    }

    [Fact]
    public void NoUpstreamHasNoCounts()
    {
        BranchInfo branch = Assert.Single(
            BranchListParser.Parse("refs/heads/x\u001f" + SHA + "\u001f\u001f\u001f \u001f")
        );

        Assert.Null(branch.Upstream);
        Assert.Null(branch.Ahead);
        Assert.False(condition: branch.UpstreamGone, userMessage: "No upstream is not a gone upstream");
    }

    [Fact]
    public void RemoteNamesKeepTheRemoteAndSymbolicRefsAreSkipped()
    {
        IReadOnlyList<BranchInfo> branches = BranchListParser.Parse(
            "refs/remotes/origin/HEAD\u001f"
                + SHA
                + "\u001f\u001f\u001f \u001frefs/remotes/origin/main\n"
                + "refs/remotes/origin/main\u001f"
                + SHA
                + "\u001f\u001f\u001f \u001f\n"
                + "not enough fields\n"
        );

        BranchInfo branch = Assert.Single(branches);
        Assert.Equal(expected: "origin/main", actual: branch.Name);
    }

    [Fact]
    public void AnUnexpectedRefIsKeptWhole()
    {
        BranchInfo branch = Assert.Single(
            BranchListParser.Parse("refs/tags/v1\u001f" + SHA + "\u001f\u001f\u001f \u001f")
        );

        Assert.Equal(expected: "refs/tags/v1", actual: branch.Name);
    }
}
