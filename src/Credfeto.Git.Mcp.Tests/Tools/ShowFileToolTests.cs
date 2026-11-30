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

public sealed class ShowFileToolTests : TestBase
{
    [Fact]
    public async Task TheFileIsReadAtTheRefNotFromTheWorkTreeAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "change", cancellationToken: cancellationToken);

        using JsonDocument answer = await ShowAsync(
            repository: repository,
            revision: "origin/main",
            path: "README.md",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: "readme\n", actual: root.GetProperty("content").GetString());
        Assert.Equal(expected: "README.md", actual: root.GetProperty("path").GetString());
        Assert.Equal(expected: 7, actual: root.GetProperty("size").GetInt64());
        Assert.False(condition: root.GetProperty("binary").GetBoolean(), userMessage: "Text is not binary");
        Assert.False(
            condition: root.TryGetProperty(propertyName: "file", value: out _),
            userMessage: "Inline content has no file"
        );
    }

    [Fact]
    public async Task APathThatExistsOnlyAtTheRefIsReadAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "docs/gone.md", content: "gone\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "add", cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["rm", "--quiet", "-r", "docs"], cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "remove", cancellationToken: cancellationToken);

        using JsonDocument answer = await ShowAsync(
            repository: repository,
            revision: "HEAD~1",
            path: "docs/gone.md",
            cancellationToken: cancellationToken
        );

        Assert.False(
            condition: Directory.Exists(Path.Combine(path1: repository.Root, path2: "docs")),
            userMessage: "The folder is gone from the work tree"
        );
        Assert.Equal(expected: "gone\n", actual: answer.RootElement.GetProperty("content").GetString());
    }

    [Fact]
    public async Task AFileAboveTheCapIsWrittenToAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        string content = new('x', ShowFileTool.MAXIMUM_INLINE_BYTES + 1);
        await repository.WriteAsync(relative: "big.txt", content: content, cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "big", cancellationToken: cancellationToken);

        using JsonDocument answer = await ShowAsync(
            repository: repository,
            revision: "HEAD",
            path: "big.txt",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        string file = root.GetProperty("file").GetString() ?? string.Empty;
        Assert.False(
            condition: root.TryGetProperty(propertyName: "content", value: out _),
            userMessage: "Content above the cap is not inline"
        );
        Assert.Equal(expected: content.Length, actual: root.GetProperty("size").GetInt64());
        Assert.StartsWith(
            expectedStartString: repository.OutputDirectory,
            actualString: file,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: content,
            actual: await File.ReadAllTextAsync(path: file, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task AFileAtTheCapIsReturnedInlineAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        string content = new('y', ShowFileTool.MAXIMUM_INLINE_BYTES);
        await repository.WriteAsync(relative: "edge.txt", content: content, cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "edge", cancellationToken: cancellationToken);

        using JsonDocument answer = await ShowAsync(
            repository: repository,
            revision: "HEAD",
            path: "edge.txt",
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: content, actual: answer.RootElement.GetProperty("content").GetString());
    }

    [Theory]
    [InlineData(16)]
    [InlineData(ShowFileTool.MAXIMUM_INLINE_BYTES + 100)]
    public async Task ABinaryFileIsReportedButNotReturnedAsync(int size)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        byte[] bytes = new byte[size];
        bytes[1] = 0x41;
        await File.WriteAllBytesAsync(
            path: Path.Combine(path1: repository.Root, path2: "data.bin"),
            bytes: bytes,
            cancellationToken: cancellationToken
        );
        await repository.CommitAllAsync(message: "binary", cancellationToken: cancellationToken);

        using JsonDocument answer = await ShowAsync(
            repository: repository,
            revision: "HEAD",
            path: "data.bin",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("binary").GetBoolean(), userMessage: "The file is binary");
        Assert.Equal(expected: size, actual: root.GetProperty("size").GetInt64());
        Assert.False(
            condition: root.TryGetProperty(propertyName: "content", value: out _),
            userMessage: "Binary content is not returned"
        );
        Assert.False(
            condition: root.TryGetProperty(propertyName: "file", value: out _),
            userMessage: "Binary content is not written to a file"
        );
    }

    [Theory]
    [InlineData("missing.md", "The path does not exist at the ref")]
    [InlineData("src", "The path is not a file at the ref")]
    public async Task PathsThatAreNotFilesAtTheRefAreReportedAsync(string path, string expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "src/a.cs", content: "a\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "src", cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new ShowFileTool(repository.Context),
            arguments: ToolRefusals.Strings([("ref", "HEAD"), ("path", path)]),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: expected, actual: error);
    }

    [Fact]
    public async Task AMissingRefIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new ShowFileTool(repository.Context),
            arguments: ToolRefusals.Strings([("ref", "origin/main"), ("path", "README.md")]),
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
            tool: new ShowFileTool(repository.Context),
            arguments: ToolRefusals.Strings([("ref", revision), ("path", "README.md")]),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidRevision(error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Paths), MemberType = typeof(ToolRefusals))]
    [InlineData(".")]
    public async Task InvalidPathsAreRefusedAsync(string path)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new ShowFileTool(repository.Context),
            arguments: ToolRefusals.Strings([("ref", "HEAD"), ("path", path)]),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Theory]
    [InlineData("""{"ref":"HEAD"}""", "Missing required parameter path")]
    [InlineData("""{"path":"README.md"}""", "Missing required parameter ref")]
    [InlineData("""{"ref":"HEAD","path":"README.md","textconv":true}""", "Unknown parameter")]
    public async Task ParametersOutsideTheSchemaAreRefusedAsync(string json, string expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new ShowFileTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(expectedStartString: expected, actualString: error, comparisonType: StringComparison.Ordinal);
    }

    private static ValueTask<JsonDocument> ShowAsync(
        TestRepository repository,
        string revision,
        string path,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.SucceedAsync(
            tool: new ShowFileTool(repository.Context),
            arguments: ToolRefusals.Strings([("ref", revision), ("path", path)]),
            cancellationToken: cancellationToken
        );
    }
}
