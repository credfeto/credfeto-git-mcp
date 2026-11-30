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

public sealed class LsRemoteToolTests : TestBase
{
    [Fact]
    public async Task TheBranchesOnOriginAreListedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        string sha = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsRemoteTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: "origin", actual: root.GetProperty("remote").GetString());
        Assert.Equal(expected: 3, actual: root.GetProperty("branchCount").GetInt32());
        JsonElement first = root.GetProperty("branches")[0];
        Assert.Equal(expected: "feat/9-read-tools", actual: first.GetProperty("name").GetString());
        Assert.Equal(expected: sha, actual: first.GetProperty("sha").GetString());
    }

    [Fact]
    public async Task OnlyTheNamedBranchIsListedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsRemoteTool(repository.Context),
            arguments: ToolRefusals.With(name: "branch", value: "feat/9-read-tools"),
            cancellationToken: cancellationToken
        );

        JsonElement branch = Assert.Single(answer.RootElement.GetProperty("branches").EnumerateArray());
        Assert.Equal(expected: "feat/9-read-tools", actual: branch.GetProperty("name").GetString());
    }

    [Fact]
    public async Task ABranchOriginDoesNotHaveListsNothingAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsRemoteTool(repository.Context),
            arguments: ToolRefusals.With(name: "branch", value: "no-such-branch"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: 0, actual: answer.RootElement.GetProperty("branchCount").GetInt32());
    }

    [Fact]
    public async Task ALongListIsWrittenToAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string sha = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        IReadOnlyList<string> refspecs =
        [
            .. Enumerable
                .Range(start: 0, count: 201)
                .Select(static index =>
                    "main:refs/heads/branch-" + index.ToString(format: "D3", provider: CultureInfo.InvariantCulture)
                ),
        ];
        await repository.GitAsync(
            arguments: ["push", "--quiet", "origin", .. refspecs],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new LsRemoteTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 202, actual: root.GetProperty("branchCount").GetInt32());
        Assert.Equal(expected: 200, actual: root.GetProperty("branches").GetArrayLength());
        Assert.True(
            condition: root.GetProperty("truncated").GetBoolean(),
            userMessage: "202 branches do not fit inline"
        );

        string file = root.GetProperty("fullListFile").GetString() ?? string.Empty;
        string[] lines = await File.ReadAllLinesAsync(path: file, cancellationToken: cancellationToken);
        Assert.Equal(expected: 202, actual: lines.Length);
        Assert.Equal(expected: sha + " branch-000", actual: lines[0]);
    }

    [Fact]
    public async Task NoOriginIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new LsRemoteTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: ToolContext.NO_ORIGIN, actual: error);
    }

    [Theory]
    [InlineData("-x")]
    [InlineData("--upload-pack=x")]
    [InlineData("a..b")]
    [InlineData("refs/heads/*")]
    public async Task InvalidBranchNamesAreRefusedAsync(string branch)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new LsRemoteTool(repository.Context),
            arguments: ToolRefusals.With(name: "branch", value: branch),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Not a valid git ref name",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("""{"remote":"upstream"}""", "Unknown parameter")]
    [InlineData("""{"branch":1}""", "Invalid value for branch")]
    public async Task ParametersOutsideTheSchemaAreRefusedAsync(string json, string expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new LsRemoteTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(expectedStartString: expected, actualString: error, comparisonType: StringComparison.Ordinal);
    }

    // origin has main, feat/9-read-tools and other/feat/9-read-tools: ls-remote matches a pattern against the end of
    // each ref, so the last must be filtered out when asking for feat/9-read-tools
    private static async ValueTask<TestRepository> CreateAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(
            arguments:
            [
                "push",
                "--quiet",
                "origin",
                "main:refs/heads/feat/9-read-tools",
                "main:refs/heads/other/feat/9-read-tools",
            ],
            cancellationToken: cancellationToken
        );

        return repository;
    }
}
