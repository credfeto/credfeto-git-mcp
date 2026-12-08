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

public sealed class RebaseAbortToolTests : TestBase
{
    [Fact]
    public async Task AbortingPutsTheBranchBackWhereItWasAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await RebaseRepository.CreateConflictingAsync(cancellationToken);
        string before = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        await RebaseRepository.StartConflictAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new RebaseAbortTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: RebaseSteps.ABORTED, actual: root.GetProperty("status").GetString());
        Assert.Equal(expected: RebaseRepository.BRANCH, actual: root.GetProperty("branch").GetString());
        Assert.Equal(expected: before, actual: root.GetProperty("head").GetString());
        Assert.Equal(
            expected: before,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: RebaseRepository.BRANCH,
            actual: await BranchRepository.CurrentBranchAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
        Assert.False(condition: RebaseRepository.IsRebaseInProgress(repository), userMessage: "rebase in progress");
    }

    [Fact]
    public async Task NoRebaseInProgressIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await FailAsync(repository: repository, json: "{}", cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseSteps.NO_REBASE, actual: error);
    }

    [Fact]
    public async Task AMergeInProgressIsRefusedAndLeftAloneAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await RebaseRepository.StartMergeAsync(cancellationToken);

        string error = await FailAsync(repository: repository, json: "{}", cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseSteps.NO_REBASE, actual: error);
        Assert.True(
            condition: File.Exists(CommitRepository.GitPath(repository: repository, name: "MERGE_HEAD")),
            userMessage: "merge in progress"
        );
    }

    [Fact]
    public async Task ParametersAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await FailAsync(
            repository: repository,
            json: """{"force":true}""",
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Unknown parameter",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    private static ValueTask<string> FailAsync(
        TestRepository repository,
        string json,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.FailAsync(
            tool: new RebaseAbortTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );
    }
}
