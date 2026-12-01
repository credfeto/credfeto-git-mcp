using System;
using System.Collections.Generic;
using System.Globalization;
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

public sealed class LsTreeToolTests : TestBase
{
    [Fact]
    public async Task TheRootIsListedWithoutRecursingAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        string sha = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsTreeTool(repository.Context),
            arguments: ToolRefusals.With(name: "ref", value: "HEAD"),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: sha, actual: root.GetProperty("sha").GetString());
        Assert.Equal(expected: ".", actual: root.GetProperty("path").GetString());
        Assert.Equal(expected: 2, actual: root.GetProperty("entryCount").GetInt32());
        Assert.False(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "Two entries fit inline");
        Assert.False(
            condition: root.TryGetProperty(propertyName: "fullListFile", value: out _),
            userMessage: "Nothing was truncated, so there is no full list"
        );

        IReadOnlyList<JsonElement> entries = [.. root.GetProperty("entries").EnumerateArray()];
        Assert.Equal(expected: "README.md", actual: entries[0].GetProperty("path").GetString());
        Assert.Equal(expected: "blob", actual: entries[0].GetProperty("type").GetString());
        Assert.Equal(expected: "100644", actual: entries[0].GetProperty("mode").GetString());
        Assert.Equal(expected: "src", actual: entries[1].GetProperty("path").GetString());
        Assert.Equal(expected: "tree", actual: entries[1].GetProperty("type").GetString());
    }

    [Fact]
    public async Task AFolderIsListedWithPathsFromTheRootAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsTreeTool(repository.Context),
            arguments: ToolRefusals.Strings([("ref", "HEAD"), ("path", "src")]),
            cancellationToken: cancellationToken
        );

        IReadOnlyList<string> paths =
        [
            .. answer
                .RootElement.GetProperty("entries")
                .EnumerateArray()
                .Select(static entry => entry.GetProperty("path").GetString() ?? string.Empty),
        ];
        IReadOnlyList<string> expected = ["src/a file.cs", "src/inner"];
        Assert.Equal(expected: expected, actual: paths);
    }

    [Fact]
    public async Task AFolderAtAnOlderRefIsListedAsItWasAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "src/later.cs", content: "l\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "later", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsTreeTool(repository.Context),
            arguments: ToolRefusals.Strings([("ref", "HEAD~1"), ("path", "src")]),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: 2, actual: answer.RootElement.GetProperty("entryCount").GetInt32());
    }

    [Fact]
    public async Task ALongListIsWrittenToAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        for (int index = 0; index < 201; ++index)
        {
            await repository.WriteAsync(
                relative: "many/file-" + index.ToString(format: "D3", provider: CultureInfo.InvariantCulture),
                content: "x\n",
                cancellationToken: cancellationToken
            );
        }

        await repository.CommitAllAsync(message: "many", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsTreeTool(repository.Context),
            arguments: ToolRefusals.Strings([("ref", "HEAD"), ("path", "many")]),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 201, actual: root.GetProperty("entryCount").GetInt32());
        Assert.Equal(expected: 200, actual: root.GetProperty("entries").GetArrayLength());
        Assert.True(
            condition: root.GetProperty("truncated").GetBoolean(),
            userMessage: "201 entries do not fit inline"
        );

        string file = root.GetProperty("fullListFile").GetString() ?? string.Empty;
        string[] lines = await File.ReadAllLinesAsync(path: file, cancellationToken: cancellationToken);
        Assert.Equal(expected: 201, actual: lines.Length);
        Assert.Equal(expected: "100644 blob many/file-000", actual: lines[0]);
    }

    [Theory]
    [InlineData("missing", "The path does not exist at the ref")]
    [InlineData("README.md", "The path is not a folder at the ref")]
    public async Task APathThatIsNotAFolderIsReportedAsync(string path, string expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new LsTreeTool(repository.Context),
            arguments: ToolRefusals.Strings([("ref", "HEAD"), ("path", path)]),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: expected, actual: error);
    }

    [Fact]
    public async Task AMissingRefIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new LsTreeTool(repository.Context),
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
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new LsTreeTool(repository.Context),
            arguments: ToolRefusals.With(name: "ref", value: revision),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidRevision(error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Paths), MemberType = typeof(ToolRefusals))]
    public async Task InvalidPathsAreRefusedAsync(string path)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new LsTreeTool(repository.Context),
            arguments: ToolRefusals.Strings([("ref", "HEAD"), ("path", path)]),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Theory]
    [InlineData("{}", "Missing required parameter ref")]
    [InlineData("""{"ref":"HEAD","recursive":true}""", "Unknown parameter")]
    [InlineData("""{"ref":"HEAD","path":1}""", "Invalid value for path")]
    public async Task ParametersOutsideTheSchemaAreRefusedAsync(string json, string expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new LsTreeTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(expectedStartString: expected, actualString: error, comparisonType: StringComparison.Ordinal);
    }

    private static async ValueTask<TestRepository> CreateAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "src/a file.cs", content: "a\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "src/inner/b.cs", content: "b\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "src", cancellationToken: cancellationToken);

        return repository;
    }
}
