using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class AddToolTests : TestBase
{
    [Fact]
    public async Task ThePathsGivenAreStagedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "new.txt", content: "n\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "other.txt", content: "o\n", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new AddTool(repository.Context),
            arguments: Arguments.WithPaths(["new.txt"]),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: ["new.txt: ?? -> A."], actual: StagingAnswers.Changes(root));
        Assert.Equal(expected: 1, actual: root.GetProperty("changeCount").GetInt32());
        Assert.False(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "One change fits inline");
    }

    [Fact]
    public async Task AllStagesEveryChangeAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "src/a.txt", content: "a\n", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new AddTool(repository.Context),
            arguments: Arguments.Parse("""{"all":true}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: ["README.md: .M -> M.", "src/a.txt: ?? -> A."],
            actual: StagingAnswers.Changes(answer.RootElement)
        );
    }

    [Fact]
    public async Task ALongListOfChangesIsWrittenToAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        for (int index = 0; index < 201; ++index)
        {
            await repository.WriteAsync(
                relative: "many/" + index.ToString(format: "D3", provider: CultureInfo.InvariantCulture) + ".txt",
                content: "x\n",
                cancellationToken: cancellationToken
            );
        }

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new AddTool(repository.Context),
            arguments: Arguments.Parse("""{"all":true}"""),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 201, actual: root.GetProperty("changeCount").GetInt32());
        Assert.Equal(expected: 200, actual: root.GetProperty("changes").GetArrayLength());
        Assert.True(
            condition: root.GetProperty("truncated").GetBoolean(),
            userMessage: "201 changes do not fit inline"
        );

        string file = root.GetProperty("fullListFile").GetString() ?? string.Empty;
        string[] lines = await File.ReadAllLinesAsync(path: file, cancellationToken: cancellationToken);
        Assert.Equal(expected: 201, actual: lines.Length);
        Assert.Equal(expected: "?? -> A. many/000.txt", actual: lines[0]);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"all":false}""")]
    [InlineData("""{"all":true,"paths":["README.md"]}""")]
    public async Task EitherPathsOrAllMustBeGivenAsync(string json)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new AddTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: AddTool.PATHS_OR_ALL, actual: error);
    }

    [Fact]
    public async Task AnIgnoredFileRefusesTheWholeCallAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: ".gitignore", content: "bin/\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "ignore", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "new.txt", content: "n\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "bin/output.dll", content: "o\n", cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new AddTool(repository.Context),
            arguments: Arguments.WithPaths(["new.txt", "bin/output.dll"]),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: AddTool.IGNORED, actual: error);
        string status = await TestGit.RunAsync(
            repository: repository.Root,
            arguments: ["status", "--porcelain"],
            cancellationToken: cancellationToken
        );
        Assert.Equal(expected: "?? new.txt\n", actual: status);
    }

    [Fact]
    public async Task TheRootIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new AddTool(repository.Context),
            arguments: Arguments.WithPaths(["."]),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: StagingPaths.ROOT_REFUSED, actual: error);
    }

    [Fact]
    public async Task APathThroughASymlinkedFolderIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "src/a.txt", content: "a\n", cancellationToken: cancellationToken);
        _ = Directory.CreateSymbolicLink(
            path: Path.Combine(path1: repository.Root, path2: "link"),
            pathToTarget: Path.Combine(path1: repository.Root, path2: "src")
        );

        string error = await ToolCalls.FailAsync(
            tool: new AddTool(repository.Context),
            arguments: Arguments.WithPaths(["link/a.txt"]),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Paths), MemberType = typeof(ToolRefusals))]
    public async Task InvalidPathsAreRefusedAsync(string path)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new AddTool(repository.Context),
            arguments: Arguments.WithPaths(["README.md", path]),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Fact]
    public async Task AGitFailureIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "new.txt", content: "n\n", cancellationToken: cancellationToken);
        ToolContext context = await repository.ContextWithGitFailingOnAsync(
            pattern: "*' add -- '*",
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new AddTool(context),
            arguments: Arguments.WithPaths(["new.txt"]),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git add failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }
}
