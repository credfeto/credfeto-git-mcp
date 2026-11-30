using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class GitFailureToolTests : TestBase
{
    [Fact]
    public async Task IdentityReportsAConfigFailureAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateBrokenAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new IdentityTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        AssertGitFailed(operation: "config", error: error);
    }

    [Fact]
    public async Task OriginReportsAConfigFailureAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateBrokenAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new OriginTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        AssertGitFailed(operation: "config", error: error);
    }

    [Fact]
    public async Task RevParseReportsAGitFailureAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateBrokenAsync(cancellationToken);
        Dictionary<string, JsonElement> arguments = ToolRefusals.With(name: "ref", value: "HEAD");

        string error = await ToolCalls.FailAsync(
            tool: new RevParseTool(repository.Context),
            arguments: arguments,
            cancellationToken: cancellationToken
        );

        AssertGitFailed(operation: "rev-parse", error: error);
    }

    // An unreadable config makes every git command fail, which is the only way to reach the unexpected exit code paths
    private static async ValueTask<TestRepository> CreateBrokenAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await File.AppendAllTextAsync(
            path: Path.Combine(repository.Root, ".git", "config"),
            contents: "[broken\n",
            cancellationToken: cancellationToken
        );

        return repository;
    }

    private static void AssertGitFailed(string operation, string error)
    {
        Assert.StartsWith(
            expectedStartString: "git " + operation + " failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }
}
