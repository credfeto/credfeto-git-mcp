using System.Collections.Generic;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Remote;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Remote;

public sealed class LsRemoteParserTests : TestBase
{
    private const string SHA = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void BranchesAreReadAndSortedByName()
    {
        IReadOnlyList<RemoteBranch> branches = LsRemoteParser.Parse(
            SHA + "\trefs/heads/main\n" + SHA + "\trefs/heads/feat/x\n" + SHA + "\trefs/tags/v1\nno tab here\n"
        );

        Assert.Equal(expected: 2, actual: branches.Count);
        Assert.Equal(expected: new RemoteBranch(Name: "feat/x", Sha: SHA), actual: branches[0]);
        Assert.Equal(expected: new RemoteBranch(Name: "main", Sha: SHA), actual: branches[1]);
    }

    [Fact]
    public void NothingIsAnEmptyList()
    {
        Assert.Empty(LsRemoteParser.Parse(string.Empty));
    }
}
