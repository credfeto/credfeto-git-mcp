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

public sealed class BranchesToolTests : TestBase
{
    [Fact]
    public async Task LocalBranchesAreListedWithTheirUpstreamsAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.WriteAsync(relative: "next.txt", content: "n\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "next", cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["branch", "--quiet", "--set-upstream-to=origin/main", "main"],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(arguments: ["branch", "old", "HEAD~1"], cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["branch", "--quiet", "--set-upstream-to=main", "old"],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(arguments: ["branch", "plain"], cancellationToken: cancellationToken);
        string head = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new BranchesTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(condition: root.GetProperty("remote").GetBoolean(), userMessage: "Local branches by default");
        Assert.Equal(expected: 3, actual: root.GetProperty("branchCount").GetInt32());

        Dictionary<string, JsonElement> branches = ByName(root);
        JsonElement main = branches["main"];
        Assert.Equal(expected: head, actual: main.GetProperty("sha").GetString());
        Assert.Equal(expected: "origin/main", actual: main.GetProperty("upstream").GetString());
        Assert.Equal(expected: 1, actual: main.GetProperty("ahead").GetInt32());
        Assert.Equal(expected: 0, actual: main.GetProperty("behind").GetInt32());
        Assert.True(condition: main.GetProperty("current").GetBoolean(), userMessage: "main is checked out");

        JsonElement old = branches["old"];
        Assert.Equal(expected: "main", actual: old.GetProperty("upstream").GetString());
        Assert.Equal(expected: 0, actual: old.GetProperty("ahead").GetInt32());
        Assert.Equal(expected: 1, actual: old.GetProperty("behind").GetInt32());
        Assert.False(condition: old.GetProperty("current").GetBoolean(), userMessage: "old is not checked out");

        JsonElement plain = branches["plain"];
        Assert.False(
            condition: plain.TryGetProperty(propertyName: "upstream", value: out _),
            userMessage: "plain has no upstream"
        );
        Assert.False(
            condition: plain.TryGetProperty(propertyName: "ahead", value: out _),
            userMessage: "Without an upstream there is nothing to be ahead of"
        );
        Assert.False(
            condition: plain.GetProperty("upstreamGone").GetBoolean(),
            userMessage: "No upstream is not a gone upstream"
        );
    }

    [Fact]
    public async Task AnUpstreamThatNoLongerExistsIsReportedAsGoneAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(arguments: ["branch", "feature"], cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["config", "branch.feature.remote", "origin"],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["config", "branch.feature.merge", "refs/heads/feature"],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new BranchesTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement feature = ByName(answer.RootElement)["feature"];
        Assert.Equal(expected: "origin/feature", actual: feature.GetProperty("upstream").GetString());
        Assert.True(condition: feature.GetProperty("upstreamGone").GetBoolean(), userMessage: "origin/feature is gone");
        Assert.False(
            condition: feature.TryGetProperty(propertyName: "behind", value: out _),
            userMessage: "A gone upstream has no counts"
        );
    }

    [Fact]
    public async Task RemoteBranchesAreListedWithoutTheRemoteHeadAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["remote", "set-head", "origin", "main"],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new BranchesTool(repository.Context),
            arguments: Arguments.Parse("""{"remote":true}"""),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("remote").GetBoolean(), userMessage: "Remote branches were asked for");
        JsonElement branch = Assert.Single(root.GetProperty("branches").EnumerateArray());
        Assert.Equal(expected: "origin/main", actual: branch.GetProperty("name").GetString());
    }

    [Fact]
    public async Task OnlyTheBranchesForTheIssueAreListedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        foreach (string name in new[] { "feat/9-read-tools", "fix/19-other", "feat/90-other", "9-untyped" })
        {
            await repository.GitAsync(arguments: ["branch", name], cancellationToken: cancellationToken);
        }

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new BranchesTool(repository.Context),
            arguments: Arguments.Parse("""{"issue":9}"""),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 9, actual: root.GetProperty("issue").GetInt32());
        JsonElement branch = Assert.Single(root.GetProperty("branches").EnumerateArray());
        Assert.Equal(expected: "feat/9-read-tools", actual: branch.GetProperty("name").GetString());
    }

    [Fact]
    public async Task ALongListIsWrittenToAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        string sha = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);

        for (int index = 0; index < 200; ++index)
        {
            await repository.GitAsync(
                arguments: ["branch", "branch-" + index.ToString(format: "D3", provider: CultureInfo.InvariantCulture)],
                cancellationToken: cancellationToken
            );
        }

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new BranchesTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 201, actual: root.GetProperty("branchCount").GetInt32());
        Assert.Equal(expected: 200, actual: root.GetProperty("branches").GetArrayLength());
        Assert.True(
            condition: root.GetProperty("truncated").GetBoolean(),
            userMessage: "201 branches do not fit inline"
        );

        string file = root.GetProperty("fullListFile").GetString() ?? string.Empty;
        Assert.StartsWith(
            expectedStartString: repository.OutputDirectory,
            actualString: file,
            comparisonType: StringComparison.Ordinal
        );
        string[] lines = await File.ReadAllLinesAsync(path: file, cancellationToken: cancellationToken);
        Assert.Equal(expected: 201, actual: lines.Length);
        Assert.Equal(expected: sha + " branch-000", actual: lines[0]);
    }

    [Theory]
    [InlineData("""{"issue":0}""", "Invalid value for issue")]
    [InlineData("""{"issue":"9"}""", "Invalid value for issue")]
    [InlineData("""{"remote":"yes"}""", "Invalid value for remote")]
    [InlineData("""{"all":true}""", "Unknown parameter")]
    public async Task ParametersOutsideTheSchemaAreRefusedAsync(string json, string expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new BranchesTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(expectedStartString: expected, actualString: error, comparisonType: StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("feat/9-read-tools", false, 9, true)]
    [InlineData("origin/feat/9-read-tools", true, 9, true)]
    [InlineData("origin/feat/9-read-tools", false, 9, false)]
    [InlineData("feat/90-other", false, 9, false)]
    [InlineData("feat/9", false, 9, false)]
    [InlineData("9-untyped", false, 9, false)]
    [InlineData("/9-no-type", false, 9, false)]
    [InlineData("origin/9-untyped", true, 9, false)]
    public static void BranchNamesAreMatchedToIssues(string name, bool remote, int issue, bool expected)
    {
        Assert.Equal(expected: expected, actual: BranchesTool.IsForIssue(name: name, remote: remote, issue: issue));
    }

    private static Dictionary<string, JsonElement> ByName(JsonElement root)
    {
        return root.GetProperty("branches")
            .EnumerateArray()
            .ToDictionary(
                keySelector: static branch => branch.GetProperty("name").GetString() ?? string.Empty,
                comparer: StringComparer.Ordinal
            );
    }
}
