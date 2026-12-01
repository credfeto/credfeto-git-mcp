using System.Collections.Generic;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tree;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tree;

public sealed class LsTreeParserTests : TestBase
{
    private const string SHA = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void EntriesAtTheRootKeepTheirNames()
    {
        IReadOnlyList<TreeEntry> entries = LsTreeParser.Parse(
            output: "100644 blob " + SHA + "\ta file\twith tab\0040000 tree " + SHA + "\tsrc\0",
            folder: "."
        );

        Assert.Equal(expected: 2, actual: entries.Count);
        Assert.Equal(
            expected: new TreeEntry(Path: "a file\twith tab", Mode: "100644", Type: "blob"),
            actual: entries[0]
        );
        Assert.Equal(expected: new TreeEntry(Path: "src", Mode: "040000", Type: "tree"), actual: entries[1]);
    }

    [Fact]
    public void EntriesInAFolderAreGivenFromTheRoot()
    {
        TreeEntry entry = Assert.Single(
            LsTreeParser.Parse(output: "160000 commit " + SHA + "\tmodule\0", folder: "lib")
        );

        Assert.Equal(expected: new TreeEntry(Path: "lib/module", Mode: "160000", Type: "commit"), actual: entry);
    }

    [Theory]
    [InlineData("no tab\0")]
    [InlineData("\tname\0")]
    [InlineData("100644 blob\tname\0")]
    public static void UnreadableRecordsAreSkipped(string output)
    {
        Assert.Empty(LsTreeParser.Parse(output: output, folder: "."));
    }
}
