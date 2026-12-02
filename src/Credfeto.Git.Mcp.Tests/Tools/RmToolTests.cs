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

public sealed class RmToolTests : TestBase
{
    [Fact]
    public async Task AFileIsRemovedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new RmTool(repository.Context),
            arguments: Arguments.WithPaths(["README.md"]),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: ["README.md: clean -> D."], actual: StagingAnswers.Changes(answer.RootElement));
        Assert.False(condition: File.Exists(ReadMe(repository)), userMessage: "The file is removed from the work tree");
    }

    [Fact]
    public async Task CachedKeepsTheFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new RmTool(repository.Context),
            arguments: Arguments.WithPaths(paths: ["README.md"], more: ""","cached":true"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: ["README.md: clean -> D. ??"], actual: StagingAnswers.Changes(answer.RootElement));
        Assert.True(condition: File.Exists(ReadMe(repository)), userMessage: "The file is kept in the work tree");
    }

    [Fact]
    public async Task AFileWithChangesIsNotRemovedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RmTool(repository.Context),
            arguments: Arguments.WithPaths(["README.md"]),
            cancellationToken: cancellationToken
        );

        AssertRmFailed(error);
        Assert.Equal(
            expected: "changed\n",
            actual: await File.ReadAllTextAsync(path: ReadMe(repository), cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task AFolderNeedsRecursiveAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "src/a.txt", content: "a\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "src", cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RmTool(repository.Context),
            arguments: Arguments.WithPaths(["src"]),
            cancellationToken: cancellationToken
        );
        AssertRmFailed(error);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new RmTool(repository.Context),
            arguments: Arguments.WithPaths(paths: ["src"], more: ""","recursive":true"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: ["src/a.txt: clean -> D."], actual: StagingAnswers.Changes(answer.RootElement));
    }

    [Fact]
    public async Task TheRootIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RmTool(repository.Context),
            arguments: Arguments.WithPaths(paths: ["."], more: ""","recursive":true"""),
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
            tool: new RmTool(repository.Context),
            arguments: Arguments.WithPaths([path]),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    private static string ReadMe(TestRepository repository)
    {
        return Path.Combine(path1: repository.Root, path2: "README.md");
    }

    private static void AssertRmFailed(string error)
    {
        Assert.StartsWith(
            expectedStartString: "git rm failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }
}
