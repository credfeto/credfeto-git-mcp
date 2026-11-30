using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class RevParseToolTests : TestBase
{
    [Fact]
    public async Task HeadResolvesToItsShaAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        string head = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new RevParseTool(repository.Context),
            arguments: Arguments.Parse("""{"ref":"HEAD"}"""),
            cancellationToken: cancellationToken
        );

        string shortSha = answer.RootElement.GetProperty("shortSha").GetString() ?? string.Empty;
        Assert.Equal(expected: head, actual: answer.RootElement.GetProperty("sha").GetString());
        Assert.StartsWith(expectedStartString: shortSha, actualString: head, comparisonType: StringComparison.Ordinal);
        Assert.InRange(actual: shortSha.Length, low: 7, high: 39);
    }

    [Fact]
    public async Task AncestorsRemoteTrackingRefsAndShortShasResolveAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string first = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "more.txt", content: "more\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "second", cancellationToken: cancellationToken);

        foreach (string revision in new[] { "HEAD~1", "origin/main", first[..7] })
        {
            using JsonDocument answer = await ToolCalls.SucceedAsync(
                tool: new RevParseTool(repository.Context),
                arguments: Arguments.Parse("{\"ref\":\"" + revision + "\"}"),
                cancellationToken: cancellationToken
            );

            Assert.Equal(expected: first, actual: answer.RootElement.GetProperty("sha").GetString());
        }
    }

    [Fact]
    public async Task AMissingRefIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RevParseTool(repository.Context),
            arguments: Arguments.Parse("""{"ref":"no-such-branch"}"""),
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
            tool: new RevParseTool(repository.Context),
            arguments: ToolRefusals.With(name: "ref", value: revision),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidRevision(error);
    }

    [Theory]
    [InlineData("""{}""", "Missing required parameter ref")]
    [InlineData("""{"ref":1}""", "Invalid value for ref")]
    [InlineData("""{"ref":"HEAD","short":true}""", "Unknown parameter")]
    public async Task ParametersOutsideTheSchemaAreRefusedAsync(string json, string expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RevParseTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(expectedStartString: expected, actualString: error, comparisonType: StringComparison.Ordinal);
    }
}
