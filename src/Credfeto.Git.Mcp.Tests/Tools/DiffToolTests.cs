using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class DiffToolTests : TestBase
{
    [Fact]
    public async Task StagedChangesAreSummarisedWithTheFullPatchInAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(
            relative: "README.md",
            content: "readme\nmore\n",
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(arguments: ["add", "--", "README.md"], cancellationToken: cancellationToken);

        using JsonDocument answer = await DiffAsync(
            repository: repository,
            baseName: "staged",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 1, actual: root.GetProperty("fileCount").GetInt32());
        Assert.Equal(expected: 1, actual: root.GetProperty("insertions").GetInt32());
        Assert.Equal(expected: 0, actual: root.GetProperty("deletions").GetInt32());
        string patch = await File.ReadAllTextAsync(path: DiffFile(root), cancellationToken: cancellationToken);
        Assert.Contains(expectedSubstring: "+more", actualString: patch, comparisonType: StringComparison.Ordinal);
        Assert.StartsWith(
            expectedStartString: repository.OutputDirectory,
            actualString: DiffFile(root),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task UnstagedChangesLeaveOutStagedOnesAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "staged.txt", content: "staged\n", cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["add", "--", "staged.txt"], cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);

        using JsonDocument answer = await DiffAsync(
            repository: repository,
            baseName: "unstaged",
            cancellationToken: cancellationToken
        );

        JsonElement file = Assert.Single(answer.RootElement.GetProperty("files").EnumerateArray());
        Assert.Equal(expected: "README.md", actual: file.GetProperty("path").GetString());
        Assert.Equal(expected: 1, actual: file.GetProperty("deletions").GetInt32());
    }

    [Fact]
    public async Task NoChangesGiveNoDiffFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        using JsonDocument answer = await DiffAsync(
            repository: repository,
            baseName: "unstaged",
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: 0, actual: answer.RootElement.GetProperty("fileCount").GetInt32());
        Assert.False(
            condition: answer.RootElement.TryGetProperty(propertyName: "diffFile", value: out _),
            userMessage: "nothing to write"
        );
    }

    [Fact]
    public async Task MainComparesTheBranchWithOriginMainAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["checkout", "--quiet", "-b", "feature"],
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(
            relative: "feature.txt",
            content: "one\ntwo\n",
            cancellationToken: cancellationToken
        );
        await repository.CommitAllAsync(message: "feature", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "uncommitted.txt", content: "x\n", cancellationToken: cancellationToken);

        using JsonDocument answer = await DiffAsync(
            repository: repository,
            baseName: "main",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        JsonElement file = Assert.Single(root.GetProperty("files").EnumerateArray());
        Assert.Equal(expected: "feature.txt", actual: file.GetProperty("path").GetString());
        Assert.Equal(expected: 2, actual: root.GetProperty("insertions").GetInt32());
        Assert.Contains(
            expectedSubstring: "refs/remotes/origin/main",
            actualString: root.GetProperty("compares").GetString(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task MainFallsBackToTheLocalMainAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["checkout", "--quiet", "-b", "feature"],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["mv", "--", "README.md", "MOVED.md"],
            cancellationToken: cancellationToken
        );
        await repository.CommitAllAsync(message: "move", cancellationToken: cancellationToken);

        using JsonDocument answer = await DiffAsync(
            repository: repository,
            baseName: "main",
            cancellationToken: cancellationToken
        );

        JsonElement file = Assert.Single(answer.RootElement.GetProperty("files").EnumerateArray());
        Assert.Equal(expected: "MOVED.md", actual: file.GetProperty("path").GetString());
        Assert.Equal(expected: "README.md", actual: file.GetProperty("originalPath").GetString());
    }

    [Fact]
    public async Task MainWithoutAMainBranchFailsAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["branch", "--quiet", "-m", "trunk"],
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new DiffTool(repository.Context),
            arguments: Arguments.Parse("""{"base":"main"}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: "There is no origin/main or main branch to compare with", actual: error);
    }

    [Theory]
    [InlineData("""{"base":"--output=/tmp/credfeto-git-mcp-injected"}""")]
    [InlineData("""{"base":"HEAD~1"}""")]
    [InlineData("""{"base":"-p"}""")]
    [InlineData("""{"base":1}""")]
    [InlineData("""{}""")]
    [InlineData("""{"base":"staged","path":"../x"}""")]
    [InlineData("""{"base":"staged","extraArgs":"--output=/tmp/x"}""")]
    [InlineData("""{"base":"staged","paths":[]}""")]
    [InlineData("""{"base":"staged","paths":"README.md"}""")]
    [InlineData("""{"base":"staged","paths":[1]}""")]
    [InlineData("""{"base":"staged","context":-1}""")]
    [InlineData("""{"base":"staged","context":11}""")]
    [InlineData("""{"base":"staged","context":"3"}""")]
    [InlineData("""{"base":"staged","context":"--output=/tmp/credfeto-git-mcp-injected"}""")]
    [InlineData("""{"base":"staged","ref":1}""")]
    public async Task AnythingButAKnownBaseAndValidOptionsIsRefusedAsync(string json)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        _ = await ToolCalls.FailAsync(
            tool: new DiffTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.False(
            condition: File.Exists("/tmp/credfeto-git-mcp-injected"),
            userMessage: "the value never reached git"
        );
    }

    [Fact]
    public async Task PathsLimitTheDiffAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TwoChangedFilesAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new DiffTool(repository.Context),
            arguments: Arguments.Parse("""{"base":"unstaged","paths":["docs"]}"""),
            cancellationToken: cancellationToken
        );

        JsonElement file = Assert.Single(answer.RootElement.GetProperty("files").EnumerateArray());
        Assert.Equal(expected: "docs/guide.md", actual: file.GetProperty("path").GetString());
        string patch = await File.ReadAllTextAsync(
            path: DiffFile(answer.RootElement),
            cancellationToken: cancellationToken
        );
        Assert.DoesNotContain(
            expectedSubstring: "README.md",
            actualString: patch,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task HeadComparesHeadWithTheWorkTreeAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TwoChangedFilesAsync(cancellationToken);
        await repository.GitAsync(arguments: ["add", "--", "README.md"], cancellationToken: cancellationToken);

        using JsonDocument answer = await DiffAsync(
            repository: repository,
            baseName: "head",
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: 2, actual: answer.RootElement.GetProperty("fileCount").GetInt32());
    }

    [Fact]
    public async Task RefComparesTheMergeBaseWithHeadAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(arguments: ["branch", "--quiet", "base"], cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "feature.txt", content: "one\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "feature", cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "base"], cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "other.txt", content: "other\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "other", cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "main"], cancellationToken: cancellationToken);
        string baseSha = await repository.ShaAsync(revision: "base", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new DiffTool(repository.Context),
            arguments: Arguments.Parse("""{"base":"ref","ref":"base"}"""),
            cancellationToken: cancellationToken
        );

        JsonElement file = Assert.Single(answer.RootElement.GetProperty("files").EnumerateArray());
        Assert.Equal(expected: "feature.txt", actual: file.GetProperty("path").GetString());
        Assert.Contains(
            expectedSubstring: baseSha,
            actualString: answer.RootElement.GetProperty("compares").GetString(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ContextSetsTheLinesAroundEachChangeAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(
            relative: "lines.txt",
            content: "1\n2\n3\n4\n5\n",
            cancellationToken: cancellationToken
        );
        await repository.CommitAllAsync(message: "lines", cancellationToken: cancellationToken);
        await repository.WriteAsync(
            relative: "lines.txt",
            content: "1\n2\nthree\n4\n5\n",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new DiffTool(repository.Context),
            arguments: Arguments.Parse("""{"base":"unstaged","context":0}"""),
            cancellationToken: cancellationToken
        );

        string patch = await File.ReadAllTextAsync(
            path: DiffFile(answer.RootElement),
            cancellationToken: cancellationToken
        );
        Assert.Contains(expectedSubstring: "+three", actualString: patch, comparisonType: StringComparison.Ordinal);
        Assert.DoesNotContain(
            expectedSubstring: "\n 2\n",
            actualString: patch,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ARefWithAnotherBaseIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DiffTool(repository.Context),
            arguments: Arguments.Parse("""{"base":"staged","ref":"main"}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DiffTool.REF_NEEDS_REF_BASE, actual: error);
    }

    [Fact]
    public async Task TheRefBaseWithoutARefIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DiffTool(repository.Context),
            arguments: Arguments.Parse("""{"base":"ref"}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DiffTool.REF_BASE_NEEDS_REF, actual: error);
    }

    [Fact]
    public async Task ARefThatDoesNotExistFailsAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DiffTool(repository.Context),
            arguments: Arguments.Parse("""{"base":"ref","ref":"no-such-branch"}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: Revisions.MISSING, actual: error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Revisions), MemberType = typeof(ToolRefusals))]
    public async Task AHostileRefIsRefusedAsync(string reference)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DiffTool(repository.Context),
            arguments: ToolRefusals.Strings([("base", "ref"), ("ref", reference)]),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidRevision(error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Paths), MemberType = typeof(ToolRefusals))]
    public async Task AHostileWorkTreePathIsRefusedAsync(string path)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DiffTool(repository.Context),
            arguments: Arguments.Parse("{\"base\":\"head\",\"paths\":[\"README.md\"," + JsonString(path) + "]}"),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Paths), MemberType = typeof(ToolRefusals))]
    public async Task AHostileCommitPathIsRefusedAsync(string path)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DiffTool(repository.Context),
            arguments: Arguments.Parse("{\"base\":\"ref\",\"ref\":\"main\",\"paths\":[" + JsonString(path) + "]}"),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Fact]
    public async Task TooManyPathsAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        string paths = string.Join(
            separator: ',',
            values: Enumerable.Repeat(element: "\"README.md\"", count: DiffTool.MAXIMUM_PATHS + 1)
        );

        string error = await ToolCalls.FailAsync(
            tool: new DiffTool(repository.Context),
            arguments: Arguments.Parse("{\"base\":\"staged\",\"paths\":[" + paths + "]}"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: "Invalid value for paths; expected a list of 1 to 50 strings", actual: error);
    }

    // README.md and docs/guide.md both changed in the work tree and not staged
    private static async ValueTask<TestRepository> TwoChangedFilesAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(
            relative: "docs/guide.md",
            content: "guide\n",
            cancellationToken: cancellationToken
        );
        await repository.CommitAllAsync(message: "guide", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(
            relative: "docs/guide.md",
            content: "changed\n",
            cancellationToken: cancellationToken
        );

        return repository;
    }

    private static string JsonString(string value)
    {
        return "\"" + JsonEncodedText.Encode(value) + "\"";
    }

    private static ValueTask<JsonDocument> DiffAsync(
        TestRepository repository,
        string baseName,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.SucceedAsync(
            tool: new DiffTool(repository.Context),
            arguments: Arguments.Parse("{\"base\":\"" + baseName + "\"}"),
            cancellationToken: cancellationToken
        );
    }

    private static string DiffFile(JsonElement root)
    {
        return root.GetProperty("diffFile").GetString() ?? string.Empty;
    }
}
