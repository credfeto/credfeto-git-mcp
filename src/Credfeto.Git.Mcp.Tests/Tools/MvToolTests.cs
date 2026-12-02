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

public sealed class MvToolTests : TestBase
{
    [Fact]
    public async Task AFileIsMovedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new MvTool(repository.Context),
            arguments: ToolRefusals.Strings([("from", "README.md"), ("to", "NOTES.md")]),
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: ["NOTES.md: clean -> A.", "README.md: clean -> D."],
            actual: StagingAnswers.Changes(answer.RootElement)
        );
        Assert.True(
            condition: File.Exists(Path.Combine(path1: repository.Root, path2: "NOTES.md")),
            userMessage: "The file is at its new path"
        );
    }

    [Fact]
    public async Task AnExistingFileIsNeverReplacedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "other.txt", content: "o\n", cancellationToken: cancellationToken);

        await AssertDestinationExistsAsync(
            repository: repository,
            to: "other.txt",
            cancellationToken: cancellationToken
        );
    }

    [Fact]
    public async Task AnExistingFolderIsNeverMovedIntoAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "src/a.txt", content: "a\n", cancellationToken: cancellationToken);

        await AssertDestinationExistsAsync(repository: repository, to: "src", cancellationToken: cancellationToken);
    }

    [Fact]
    public async Task ADanglingSymlinkIsNeverReplacedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        _ = File.CreateSymbolicLink(
            path: Path.Combine(path1: repository.Root, path2: "dangling"),
            pathToTarget: Path.Combine(path1: repository.Root, path2: "nowhere")
        );

        await AssertDestinationExistsAsync(
            repository: repository,
            to: "dangling",
            cancellationToken: cancellationToken
        );
    }

    [Theory]
    [InlineData(".", "NOTES.md")]
    [InlineData("README.md", ".")]
    public async Task TheRootIsRefusedAsync(string from, string to)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new MvTool(repository.Context),
            arguments: ToolRefusals.Strings([("from", from), ("to", to)]),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: StagingPaths.ROOT_REFUSED, actual: error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Paths), MemberType = typeof(ToolRefusals))]
    public async Task InvalidSourcesAreRefusedAsync(string path)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new MvTool(repository.Context),
            arguments: ToolRefusals.Strings([("from", path), ("to", "NOTES.md")]),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Paths), MemberType = typeof(ToolRefusals))]
    public async Task InvalidDestinationsAreRefusedAsync(string path)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new MvTool(repository.Context),
            arguments: ToolRefusals.Strings([("from", "README.md"), ("to", path)]),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Fact]
    public async Task AnUntrackedFileIsNotMovedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "new.txt", content: "n\n", cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new MvTool(repository.Context),
            arguments: ToolRefusals.Strings([("from", "new.txt"), ("to", "moved.txt")]),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git mv failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    private static async ValueTask AssertDestinationExistsAsync(
        TestRepository repository,
        string to,
        CancellationToken cancellationToken
    )
    {
        string error = await ToolCalls.FailAsync(
            tool: new MvTool(repository.Context),
            arguments: ToolRefusals.Strings([("from", "README.md"), ("to", to)]),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: MvTool.DESTINATION_EXISTS, actual: error);
        Assert.True(
            condition: File.Exists(Path.Combine(path1: repository.Root, path2: "README.md")),
            userMessage: "Nothing is moved"
        );
    }
}
