using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class CompareToolTests : TestBase
{
    [Fact]
    public async Task HeadIsComparedWithOriginMainByDefaultAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string origin = await repository.ShaAsync(revision: "origin/main", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "one.txt", content: "1\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "one", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "two.txt", content: "2\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "two", cancellationToken: cancellationToken);
        string head = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CompareTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: "origin/main", actual: root.GetProperty("base").GetString());
        Assert.Equal(expected: "HEAD", actual: root.GetProperty("head").GetString());
        Assert.Equal(expected: origin, actual: root.GetProperty("baseSha").GetString());
        Assert.Equal(expected: head, actual: root.GetProperty("headSha").GetString());
        Assert.Equal(expected: 2, actual: root.GetProperty("ahead").GetInt32());
        Assert.Equal(expected: 0, actual: root.GetProperty("behind").GetInt32());
        Assert.Equal(expected: origin, actual: root.GetProperty("mergeBase").GetString());
        Assert.False(condition: root.GetProperty("merged").GetBoolean(), userMessage: "HEAD has commits origin lacks");
    }

    [Fact]
    public async Task AnOlderHeadIsBehindAndMergedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "one.txt", content: "1\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "one", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CompareTool(repository.Context),
            arguments: ToolRefusals.Strings([("base", "main"), ("head", "HEAD~1")]),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 0, actual: root.GetProperty("ahead").GetInt32());
        Assert.Equal(expected: 1, actual: root.GetProperty("behind").GetInt32());
        Assert.True(condition: root.GetProperty("merged").GetBoolean(), userMessage: "HEAD~1 is in main");
    }

    [Fact]
    public async Task UnrelatedHistoriesHaveNoMergeBaseAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["switch", "--quiet", "--orphan", "other"],
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(relative: "other.txt", content: "o\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "other", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CompareTool(repository.Context),
            arguments: ToolRefusals.With(name: "base", value: "main"),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 1, actual: root.GetProperty("ahead").GetInt32());
        Assert.Equal(expected: 1, actual: root.GetProperty("behind").GetInt32());
        Assert.False(
            condition: root.TryGetProperty(propertyName: "mergeBase", value: out _),
            userMessage: "Unrelated histories share no commit"
        );
        Assert.False(condition: root.GetProperty("merged").GetBoolean(), userMessage: "other is not in main");
    }

    [Theory]
    [InlineData("*' merge-base '[0-9a-f]*")]
    [InlineData("*' merge-base --is-ancestor '*")]
    public async Task AMergeBaseFailureIsReportedAsync(string pattern)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        ToolContext context = await repository.ContextWithGitFailingOnAsync(
            pattern: pattern,
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new CompareTool(context),
            arguments: ToolRefusals.With(name: "base", value: "main"),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git merge-base failed with exit code 2",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AMissingDefaultBaseIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new CompareTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: Revisions.MISSING, actual: error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Revisions), MemberType = typeof(ToolRefusals))]
    public async Task InvalidBasesAreRefusedAsync(string revision)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new CompareTool(repository.Context),
            arguments: ToolRefusals.With(name: "base", value: revision),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidRevision(error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Revisions), MemberType = typeof(ToolRefusals))]
    public async Task InvalidHeadsAreRefusedAsync(string revision)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new CompareTool(repository.Context),
            arguments: ToolRefusals.Strings([("base", "main"), ("head", revision)]),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidRevision(error);
    }

    [Theory]
    [InlineData("""{"base":"main","symmetric":true}""", "Unknown parameter")]
    [InlineData("""{"head":false}""", "Invalid value for head")]
    public async Task ParametersOutsideTheSchemaAreRefusedAsync(string json, string expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new CompareTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(expectedStartString: expected, actualString: error, comparisonType: StringComparison.Ordinal);
    }
}
