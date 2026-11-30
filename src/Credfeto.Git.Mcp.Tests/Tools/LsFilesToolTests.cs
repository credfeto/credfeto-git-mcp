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

public sealed class LsFilesToolTests : TestBase
{
    private const string AWKWARD = "src/a \"quoted\" näme.cs";

    [Fact]
    public async Task TrackedFilesAreListedWithTheirExactNamesAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsFilesTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(
            condition: root.TryGetProperty(propertyName: "sha", value: out _),
            userMessage: "The index has no sha"
        );
        Assert.Equal(expected: ".", actual: root.GetProperty("path").GetString());
        AssertPaths(root: root, expected: [".gitignore", "README.md", AWKWARD]);
        Assert.All(collection: root.GetProperty("files").EnumerateArray(), action: static file =>
            Assert.Equal(expected: "tracked", actual: file.GetProperty("state").GetString())
        );
    }

    [Fact]
    public async Task UntrackedAndIgnoredFilesAreListedWhenAskedForAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsFilesTool(repository.Context),
            arguments: Arguments.Parse("""{"untracked":true,"ignored":true}"""),
            cancellationToken: cancellationToken
        );

        Dictionary<string, string?> states = answer
            .RootElement.GetProperty("files")
            .EnumerateArray()
            .ToDictionary(
                keySelector: static file => file.GetProperty("path").GetString() ?? string.Empty,
                elementSelector: static file => file.GetProperty("state").GetString(),
                comparer: StringComparer.Ordinal
            );
        Assert.Equal(expected: "untracked", actual: states["new.txt"]);
        Assert.Equal(expected: "ignored", actual: states["bin/"]);
        Assert.False(
            condition: states.ContainsKey("bin/output.dll"),
            userMessage: "An ignored folder is listed once, not file by file"
        );
    }

    [Fact]
    public async Task AFolderLimitsTheListAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsFilesTool(repository.Context),
            arguments: ToolRefusals.With(name: "path", value: "src"),
            cancellationToken: cancellationToken
        );

        AssertPaths(root: answer.RootElement, expected: [AWKWARD]);
    }

    [Fact]
    public async Task TheFilesAtARefAreListedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        string sha = await repository.ShaAsync(revision: "HEAD~1", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsFilesTool(repository.Context),
            arguments: ToolRefusals.With(name: "ref", value: "HEAD~1"),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: sha, actual: root.GetProperty("sha").GetString());
        AssertPaths(root: root, expected: ["README.md"]);
    }

    [Fact]
    public async Task AFolderAtARefLimitsTheListAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsFilesTool(repository.Context),
            arguments: ToolRefusals.Strings([("ref", "HEAD"), ("path", "src")]),
            cancellationToken: cancellationToken
        );

        AssertPaths(root: answer.RootElement, expected: [AWKWARD]);
    }

    [Fact]
    public async Task ALongListIsWrittenToAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        for (int index = 0; index < 200; ++index)
        {
            await repository.WriteAsync(
                relative: "many/" + index.ToString(format: "D3", provider: CultureInfo.InvariantCulture) + ".txt",
                content: "x\n",
                cancellationToken: cancellationToken
            );
        }

        await repository.CommitAllAsync(message: "many", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsFilesTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 201, actual: root.GetProperty("fileCount").GetInt32());
        Assert.Equal(expected: 200, actual: root.GetProperty("files").GetArrayLength());
        Assert.True(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "201 files do not fit inline");

        string file = root.GetProperty("fullListFile").GetString() ?? string.Empty;
        string[] lines = await File.ReadAllLinesAsync(path: file, cancellationToken: cancellationToken);
        Assert.Equal(expected: 201, actual: lines.Length);
        Assert.Equal(expected: "tracked README.md", actual: lines[0]);
    }

    [Theory]
    [InlineData("""{"ref":"HEAD","untracked":true}""")]
    [InlineData("""{"ref":"HEAD","ignored":true}""")]
    public async Task UntrackedAndIgnoredCannotBeUsedWithARefAsync(string json)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new LsFilesTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: "untracked and ignored cannot be used with ref", actual: error);
    }

    [Fact]
    public async Task AMissingRefIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new LsFilesTool(repository.Context),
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
            tool: new LsFilesTool(repository.Context),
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
            tool: new LsFilesTool(repository.Context),
            arguments: ToolRefusals.With(name: "path", value: path),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Paths), MemberType = typeof(ToolRefusals))]
    public async Task InvalidPathsAtARefAreRefusedAsync(string path)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new LsFilesTool(repository.Context),
            arguments: ToolRefusals.Strings([("ref", "HEAD"), ("path", path)]),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Theory]
    [InlineData("""{"untracked":"yes"}""", "Invalid value for untracked")]
    [InlineData("""{"others":true}""", "Unknown parameter")]
    public async Task ParametersOutsideTheSchemaAreRefusedAsync(string json, string expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new LsFilesTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(expectedStartString: expected, actualString: error, comparisonType: StringComparison.Ordinal);
    }

    // README.md at HEAD~1; .gitignore and an awkwardly named file at HEAD; an untracked file and an ignored folder
    private static async ValueTask<TestRepository> CreateAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: ".gitignore", content: "bin/\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: AWKWARD, content: "a\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "more", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "new.txt", content: "n\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "bin/output.dll", content: "o\n", cancellationToken: cancellationToken);

        return repository;
    }

    private static void AssertPaths(JsonElement root, IReadOnlyList<string> expected)
    {
        IReadOnlyList<string> actual =
        [
            .. root.GetProperty("files")
                .EnumerateArray()
                .Select(static file => file.GetProperty("path").GetString() ?? string.Empty),
        ];

        Assert.Equal(expected: expected, actual: actual);
    }
}
