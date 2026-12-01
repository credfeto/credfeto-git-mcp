using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class OriginToolTests : TestBase
{
    [Fact]
    public async Task AHostedOriginIsSplitWithoutItsCredentialsAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["remote", "add", "origin", "https://user:token123@github.com/owner/project.git"],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new OriginTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: "github.com", actual: root.GetProperty("host").GetString());
        Assert.Equal(expected: "owner", actual: root.GetProperty("owner").GetString());
        Assert.Equal(expected: "project", actual: root.GetProperty("repository").GetString());
        Assert.DoesNotContain(
            expectedSubstring: "token123",
            actualString: root.GetRawText(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ALocalOriginHasNoHostOrOwnerAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new OriginTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(
            condition: root.TryGetProperty(propertyName: "host", value: out _),
            userMessage: "A path has no host"
        );
        Assert.False(
            condition: root.TryGetProperty(propertyName: "owner", value: out _),
            userMessage: "A path has no owner"
        );
        Assert.Equal(expected: "origin", actual: root.GetProperty("repository").GetString());
    }

    [Fact]
    public async Task NoOriginIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new OriginTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: ToolContext.NO_ORIGIN, actual: error);
    }

    [Fact]
    public async Task AnOriginThatCannotBeReadIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["config", "remote.origin.url", "/"],
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new OriginTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: "The origin URL could not be read", actual: error);
    }

    [Fact]
    public async Task ParametersAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new OriginTool(repository.Context),
            arguments: ToolRefusals.With(name: "remote", value: "upstream"),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Unknown parameter",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }
}
