using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class StashPushToolTests : TestBase
{
    [Fact]
    public async Task UntrackedFilesAreStashedByDefaultAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "new.txt", content: "new\n", cancellationToken: cancellationToken);

        using JsonDocument answer = await SucceedAsync(
            repository: repository,
            json: """{"message":"work in progress"}""",
            cancellationToken: cancellationToken
        );

        JsonElement entry = answer.RootElement.GetProperty("entry");
        Assert.Equal(expected: 0, actual: entry.GetProperty("index").GetInt32());
        Assert.Equal(expected: "main", actual: entry.GetProperty("branch").GetString());
        Assert.Equal(expected: "work in progress", actual: entry.GetProperty("message").GetString());
        Assert.Equal(
            expected: await repository.ShaAsync(revision: "refs/stash", cancellationToken: cancellationToken),
            actual: entry.GetProperty("sha").GetString()
        );
        Assert.False(
            condition: StashRepository.Exists(repository: repository, relative: "new.txt"),
            userMessage: "new.txt kept"
        );
        Assert.Equal(
            expected: "readme\n",
            actual: await StashRepository.ReadAsync(
                repository: repository,
                relative: "README.md",
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task UntrackedFilesAreLeftWhenNotIncludedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "new.txt", content: "new\n", cancellationToken: cancellationToken);

        using JsonDocument answer = await SucceedAsync(
            repository: repository,
            json: """{"include_untracked":false}""",
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: "main",
            actual: answer.RootElement.GetProperty("entry").GetProperty("branch").GetString()
        );
        Assert.True(
            condition: StashRepository.Exists(repository: repository, relative: "new.txt"),
            userMessage: "new.txt stashed"
        );
        Assert.Equal(
            expected: "readme\n",
            actual: await StashRepository.ReadAsync(
                repository: repository,
                relative: "README.md",
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task OnlyUntrackedFilesWhenNotIncludedIsNothingToStashAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "new.txt", content: "new\n", cancellationToken: cancellationToken);

        string error = await FailAsync(
            repository: repository,
            json: """{"include_untracked":false}""",
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: StashPushTool.NOTHING_TO_STASH, actual: error);
        Assert.True(
            condition: StashRepository.Exists(repository: repository, relative: "new.txt"),
            userMessage: "new.txt stashed"
        );
    }

    [Fact]
    public async Task ACleanWorkTreeIsNothingToStashAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await FailAsync(repository: repository, json: "{}", cancellationToken: cancellationToken);

        Assert.Equal(expected: StashPushTool.NOTHING_TO_STASH, actual: error);
    }

    [Fact]
    public async Task ACleanWorkTreeWithEarlierEntriesIsNothingToStashAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await StashRepository.StashAsync(
            repository: repository,
            content: "changed\n",
            message: "earlier",
            cancellationToken: cancellationToken
        );

        string error = await FailAsync(repository: repository, json: "{}", cancellationToken: cancellationToken);

        Assert.Equal(expected: StashPushTool.NOTHING_TO_STASH, actual: error);
        Assert.Equal(
            expected: ["On main: earlier"],
            actual: await StashRepository.SubjectsAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Theory]
    [InlineData(""" "" """)]
    [InlineData(""" "   " """)]
    [InlineData(""" "first\nsecond" """)]
    [InlineData(""" "tab\there" """)]
    public async Task AnInvalidMessageIsRefusedAsync(string message)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);

        string error = await FailAsync(
            repository: repository,
            json: """{"message":""" + message + "}",
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: StashPushTool.INVALID_MESSAGE, actual: error);
        Assert.Equal(
            expected: "changed\n",
            actual: await StashRepository.ReadAsync(
                repository: repository,
                relative: "README.md",
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task AMessageStartingWithADashIsKeptAsTheMessageAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);

        using JsonDocument answer = await SucceedAsync(
            repository: repository,
            json: """{"message":"--all"}""",
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: "--all",
            actual: answer.RootElement.GetProperty("entry").GetProperty("message").GetString()
        );
    }

    [Fact]
    public async Task UnknownParametersAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await FailAsync(
            repository: repository,
            json: """{"keep_index":true}""",
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Unknown parameter",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    private static ValueTask<JsonDocument> SucceedAsync(
        TestRepository repository,
        string json,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.SucceedAsync(
            tool: new StashPushTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );
    }

    private static ValueTask<string> FailAsync(
        TestRepository repository,
        string json,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.FailAsync(
            tool: new StashPushTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );
    }
}
