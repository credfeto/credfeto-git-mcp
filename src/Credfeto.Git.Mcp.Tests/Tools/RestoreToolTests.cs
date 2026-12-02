using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class RestoreToolTests : TestBase
{
    [Fact]
    public async Task WorkTreeChangesAreDiscardedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "new.txt", content: "n\n", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new RestoreTool(repository.Context),
            arguments: Arguments.WithPaths(paths: ["README.md"], more: ""","worktree":true"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: ["README.md: .M -> clean"], actual: StagingAnswers.Changes(answer.RootElement));
        Assert.Equal(
            expected: "readme\n",
            actual: await ReadAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task StagedChangesAreUnstagedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["add", "README.md"], cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new RestoreTool(repository.Context),
            arguments: Arguments.WithPaths(paths: ["README.md"], more: ""","staged":true"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: ["README.md: M. -> .M"], actual: StagingAnswers.Changes(answer.RootElement));
        Assert.Equal(
            expected: "changed\n",
            actual: await ReadAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ASourceRefIsRestoredFromAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "second\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "second", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new RestoreTool(repository.Context),
            arguments: Arguments.WithPaths(
                paths: ["README.md"],
                more: ""","staged":true,"worktree":true,"source":"HEAD~1" """
            ),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: ["README.md: clean -> M."], actual: StagingAnswers.Changes(answer.RootElement));
        Assert.Equal(
            expected: "readme\n",
            actual: await ReadAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData(""","staged":false,"worktree":false""")]
    public async Task StagedOrWorkTreeMustBeGivenAsync(string more)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RestoreTool(repository.Context),
            arguments: Arguments.WithPaths(paths: ["README.md"], more: more),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: RestoreTool.STAGED_OR_WORKTREE, actual: error);
    }

    [Fact]
    public async Task TheRootIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RestoreTool(repository.Context),
            arguments: Arguments.WithPaths(paths: ["."], more: ""","worktree":true"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: StagingPaths.ROOT_REFUSED, actual: error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Paths), MemberType = typeof(ToolRefusals))]
    public async Task InvalidPathsAreRefusedAsync(string path)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RestoreTool(repository.Context),
            arguments: Arguments.WithPaths(paths: [path], more: ""","worktree":true"""),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Revisions), MemberType = typeof(ToolRefusals))]
    public async Task InvalidSourcesAreRefusedAsync(string revision)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RestoreTool(repository.Context),
            arguments: Arguments.WithPaths(
                paths: ["README.md"],
                more: ",\"worktree\":true,\"source\":\"" + JsonEncodedText.Encode(revision) + "\""
            ),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidRevision(error);
    }

    [Fact]
    public async Task AMissingSourceIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RestoreTool(repository.Context),
            arguments: Arguments.WithPaths(
                paths: ["README.md"],
                more: ""","worktree":true,"source":"no-such-branch" """
            ),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: Revisions.MISSING, actual: error);
    }

    [Fact]
    public async Task AGitFailureIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RestoreTool(repository.Context),
            arguments: Arguments.WithPaths(paths: ["missing.txt"], more: ""","worktree":true"""),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git restore failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    private static Task<string> ReadAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return File.ReadAllTextAsync(
            path: Path.Combine(path1: repository.Root, path2: "README.md"),
            cancellationToken: cancellationToken
        );
    }
}
