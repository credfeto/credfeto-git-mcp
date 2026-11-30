using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Remote;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Remote;

public sealed class OriginUrlTests : TestBase
{
    [Theory]
    [InlineData("git@github.com:owner/project.git", "github.com", "owner", "project")]
    [InlineData("github.com:owner/project", "github.com", "owner", "project")]
    [InlineData("ssh://git@github.com:22/owner/project.git", "github.com", "owner", "project")]
    [InlineData("https://user:token@github.com/owner/project.git", "github.com", "owner", "project")]
    [InlineData(
        "https://gitlab.example.com/group/subgroup/project.git/",
        "gitlab.example.com",
        "group/subgroup",
        "project"
    )]
    [InlineData("  https://github.com/owner/project \n", "github.com", "owner", "project")]
    [InlineData("https://github.com/project", "github.com", null, "project")]
    [InlineData("/srv/git/project.git", null, null, "project")]
    [InlineData("file:///srv/git/project.git", null, null, "project")]
    [InlineData("../project.git", null, null, "project")]
    public static void TheUrlIsSplit(string url, string? host, string? owner, string repository)
    {
        OriginResponse? origin = OriginUrl.Parse(url);

        Assert.NotNull(origin);
        Assert.Equal(expected: host, actual: origin.Host);
        Assert.Equal(expected: owner, actual: origin.Owner);
        Assert.Equal(expected: repository, actual: origin.Repository);
    }

    [Fact]
    public void AWindowsDriveIsNotAHost()
    {
        // Built at run time: the analysers refuse a hard-coded absolute path
        OriginResponse? origin = OriginUrl.Parse(string.Join(separator: '\\', "C:", "git", "project"));

        Assert.NotNull(origin);
        Assert.Null(origin.Host);
        Assert.Null(origin.Owner);
        Assert.Equal(expected: "project", actual: origin.Repository);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/")]
    [InlineData("github.com:")]
    [InlineData("https://github.com/")]
    [InlineData("https://github.com/.git")]
    [InlineData("https://[bad")]
    public static void AUrlWithoutARepositoryCannotBeRead(string? url)
    {
        Assert.Null(OriginUrl.Parse(url));
    }
}
