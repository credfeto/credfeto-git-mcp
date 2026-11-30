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

public sealed class ShowCommitToolTests : TestBase
{
    [Fact]
    public async Task TheCommitIsDescribedWithItsFilesAndPatchAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "one\ntwo\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "src/new file.cs", content: "a\n", cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["add", "--all"], cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["commit", "--quiet", "--no-verify", "-m", "The subject", "-m", "The body\n\nMore body"],
            cancellationToken: cancellationToken
        );
        string sha = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);

        using JsonDocument answer = await ShowAsync(
            repository: repository,
            revision: "HEAD",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: sha, actual: root.GetProperty("sha").GetString());
        Assert.Equal(expected: "Test", actual: root.GetProperty("author").GetString());
        Assert.Equal(expected: "N", actual: root.GetProperty("signature").GetString());
        Assert.Equal(expected: "The subject", actual: root.GetProperty("subject").GetString());
        Assert.Equal(expected: "The body\n\nMore body", actual: root.GetProperty("body").GetString());
        Assert.Equal(expected: 2, actual: root.GetProperty("fileCount").GetInt32());
        Assert.Equal(expected: 3, actual: root.GetProperty("insertions").GetInt32());
        Assert.Equal(expected: 1, actual: root.GetProperty("deletions").GetInt32());
        Assert.False(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "Two files fit inline");
        Assert.True(
            condition: DateTimeOffset.TryParse(
                s: root.GetProperty("date").GetString(),
                provider: System.Globalization.CultureInfo.InvariantCulture,
                result: out _
            ),
            userMessage: "The date is ISO 8601"
        );

        JsonElement files = root.GetProperty("files");
        Assert.Equal(expected: "README.md", actual: files[0].GetProperty("path").GetString());
        Assert.Equal(expected: "src/new file.cs", actual: files[1].GetProperty("path").GetString());

        string patch = root.GetProperty("patchFile").GetString() ?? string.Empty;
        Assert.StartsWith(
            expectedStartString: repository.OutputDirectory,
            actualString: patch,
            comparisonType: StringComparison.Ordinal
        );
        string text = await File.ReadAllTextAsync(path: patch, cancellationToken: cancellationToken);
        Assert.Contains(expectedSubstring: "+two", actualString: text, comparisonType: StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACommitWithoutABodyOrChangesHasNeitherAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["commit", "--quiet", "--no-verify", "--allow-empty", "-m", "empty"],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ShowAsync(
            repository: repository,
            revision: "HEAD",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 0, actual: root.GetProperty("fileCount").GetInt32());
        Assert.False(
            condition: root.TryGetProperty(propertyName: "body", value: out _),
            userMessage: "A commit with only a subject has no body"
        );
        Assert.False(
            condition: root.TryGetProperty(propertyName: "patchFile", value: out _),
            userMessage: "A commit with no changes has no patch"
        );
    }

    [Fact]
    public async Task TheRootCommitShowsItsFilesAsAddedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        using JsonDocument answer = await ShowAsync(
            repository: repository,
            revision: "HEAD",
            cancellationToken: cancellationToken
        );

        JsonElement file = Assert.Single(answer.RootElement.GetProperty("files").EnumerateArray());
        Assert.Equal(expected: "README.md", actual: file.GetProperty("path").GetString());
        Assert.Equal(expected: 1, actual: file.GetProperty("insertions").GetInt32());
    }

    [Fact]
    public async Task AMergeCommitIsComparedWithItsFirstParentAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["switch", "--quiet", "-c", "feature"],
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(relative: "feature.txt", content: "f\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "feature", cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "main"], cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "main.txt", content: "m\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "main", cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["merge", "--quiet", "--no-ff", "--no-edit", "feature"],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ShowAsync(
            repository: repository,
            revision: "HEAD",
            cancellationToken: cancellationToken
        );

        JsonElement file = Assert.Single(answer.RootElement.GetProperty("files").EnumerateArray());
        Assert.Equal(expected: "feature.txt", actual: file.GetProperty("path").GetString());
    }

    [Fact]
    public async Task ARenameIsReportedWithItsOriginalPathAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(arguments: ["mv", "README.md", "READ ME.md"], cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "rename", cancellationToken: cancellationToken);

        using JsonDocument answer = await ShowAsync(
            repository: repository,
            revision: "HEAD",
            cancellationToken: cancellationToken
        );

        JsonElement file = Assert.Single(answer.RootElement.GetProperty("files").EnumerateArray());
        Assert.Equal(expected: "READ ME.md", actual: file.GetProperty("path").GetString());
        Assert.Equal(expected: "README.md", actual: file.GetProperty("originalPath").GetString());
    }

    [Fact]
    public async Task AMissingRefIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new ShowCommitTool(repository.Context),
            arguments: ToolRefusals.With(name: "ref", value: "no-such-branch"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: Revisions.MISSING, actual: error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Revisions), MemberType = typeof(ToolRefusals))]
    public async Task InvalidRefsAreRefusedAsync(string revision)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new ShowCommitTool(repository.Context),
            arguments: ToolRefusals.With(name: "ref", value: revision),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidRevision(error);
    }

    [Theory]
    [InlineData("{}", "Missing required parameter ref")]
    [InlineData("""{"ref":"HEAD","stat":true}""", "Unknown parameter")]
    [InlineData("""{"ref":7}""", "Invalid value for ref")]
    public async Task ParametersOutsideTheSchemaAreRefusedAsync(string json, string expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new ShowCommitTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(expectedStartString: expected, actualString: error, comparisonType: StringComparison.Ordinal);
    }

    private static ValueTask<JsonDocument> ShowAsync(
        TestRepository repository,
        string revision,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.SucceedAsync(
            tool: new ShowCommitTool(repository.Context),
            arguments: ToolRefusals.With(name: "ref", value: revision),
            cancellationToken: cancellationToken
        );
    }
}
