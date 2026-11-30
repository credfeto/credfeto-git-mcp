using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class IdentityToolTests : TestBase
{
    [Fact]
    public async Task TheRepositorySettingsAreReportedWithoutTheKeyAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await SetAsync(
            repository: repository,
            key: "user.name",
            value: "Local Name",
            cancellationToken: cancellationToken
        );
        await SetAsync(
            repository: repository,
            key: "user.email",
            value: "local@example.com",
            cancellationToken: cancellationToken
        );
        await SetAsync(
            repository: repository,
            key: "user.signingkey",
            value: "SECRETKEYID",
            cancellationToken: cancellationToken
        );
        await SetAsync(
            repository: repository,
            key: "commit.gpgsign",
            value: "yes",
            cancellationToken: cancellationToken
        );
        await SetAsync(
            repository: repository,
            key: "core.hooksPath",
            value: ".githooks",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new IdentityTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: "Local Name", actual: root.GetProperty("name").GetString());
        Assert.Equal(expected: "local@example.com", actual: root.GetProperty("email").GetString());
        Assert.True(condition: root.GetProperty("signingKeySet").GetBoolean(), userMessage: "A signing key is set");
        Assert.True(condition: root.GetProperty("gpgSign").GetBoolean(), userMessage: "yes is read as true");
        Assert.Equal(expected: ".githooks", actual: root.GetProperty("hooksPath").GetString());
        Assert.DoesNotContain(
            expectedSubstring: "SECRETKEYID",
            actualString: root.GetRawText(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task SigningTurnedOffIsReportedAsFalseAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await SetAsync(
            repository: repository,
            key: "commit.gpgsign",
            value: "off",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new IdentityTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        Assert.False(condition: answer.RootElement.GetProperty("gpgSign").GetBoolean(), userMessage: "off is false");
    }

    [Fact]
    public async Task SettingsThatAreNotSetAreLeftOutAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        ToolContext context = await repository.ContextWithoutUserConfigAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new IdentityTool(context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(condition: root.GetProperty("signingKeySet").GetBoolean(), userMessage: "No signing key is set");

        foreach (string name in new[] { "name", "email", "gpgSign", "hooksPath" })
        {
            Assert.False(
                condition: root.TryGetProperty(propertyName: name, value: out _),
                userMessage: name + " is not set"
            );
        }
    }

    [Fact]
    public async Task ASettingGitCannotReadIsAFailureAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await SetAsync(
            repository: repository,
            key: "commit.gpgsign",
            value: "sometimes",
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new IdentityTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git config failed",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ParametersAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new IdentityTool(repository.Context),
            arguments: ToolRefusals.With(name: "key", value: "user.password"),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Unknown parameter",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    private static ValueTask SetAsync(
        TestRepository repository,
        string key,
        string value,
        CancellationToken cancellationToken
    )
    {
        return repository.GitAsync(arguments: ["config", key, value], cancellationToken: cancellationToken);
    }
}
