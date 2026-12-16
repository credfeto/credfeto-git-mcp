using System;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class RebaseContinueToolTests : TestBase
{
    [Fact]
    public async Task AResolvedConflictContinuesToTheEndKeepingEachMessageAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await RebaseRepository.CreateConflictingAsync(cancellationToken);
        await RebaseRepository.StartConflictAsync(repository: repository, cancellationToken: cancellationToken);
        await RebaseRepository.ResolveAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await ContinueAsync(repository: repository, cancellationToken: cancellationToken);

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: RebaseSteps.REBASED, actual: root.GetProperty("status").GetString());
        Assert.Equal(expected: RebaseRepository.BRANCH, actual: root.GetProperty("branch").GetString());
        Assert.Equal(
            expected: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken),
            actual: root.GetProperty("head").GetString()
        );
        Assert.False(condition: RebaseRepository.IsRebaseInProgress(repository), userMessage: "rebase in progress");
        Assert.Equal(
            expected: RebaseRepository.BRANCH,
            actual: await BranchRepository.CurrentBranchAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
        Assert.Equal(
            expected: "b.txt\nother.txt\na.txt\nother\n",
            actual: await SubjectsAsync(repository: repository, count: 4, cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: "resolved\n",
            actual: await TestGit.RunAsync(
                repository: repository.Root,
                arguments: ["show", "HEAD:" + RebaseRepository.CONFLICTING_FILE],
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task AFurtherConflictStopsTheRebaseAgainAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await RebaseRepository.CreateFeatureAsync(
            repository: repository,
            commits: [(RebaseRepository.CONFLICTING_FILE, "first\n"), (RebaseRepository.CONFLICTING_FILE, "second\n")],
            cancellationToken: cancellationToken
        );
        _ = await RebaseRepository.MoveMainAsync(repository: repository, cancellationToken: cancellationToken);
        await RebaseRepository.StartConflictAsync(repository: repository, cancellationToken: cancellationToken);
        await RebaseRepository.ResolveAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await ContinueAsync(repository: repository, cancellationToken: cancellationToken);

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: RebaseSteps.CONFLICT, actual: root.GetProperty("status").GetString());
        Assert.Equal(
            expected: [RebaseRepository.CONFLICTING_FILE],
            actual: CommitRepository.Strings(root.GetProperty("conflictedFiles"))
        );
        Assert.Equal(expected: 2, actual: root.GetProperty("step").GetInt32());
        Assert.Equal(expected: 2, actual: root.GetProperty("total").GetInt32());

        // The second stop is replaying the branch's last commit, so the value is read afresh rather than kept from the first
        Assert.Equal(
            expected: await repository.ShaAsync(
                revision: RebaseRepository.BRANCH,
                cancellationToken: cancellationToken
            ),
            actual: root.GetProperty("replaying").GetString()
        );
        Assert.True(condition: RebaseRepository.IsRebaseInProgress(repository), userMessage: "rebase in progress");
    }

    [Fact]
    public async Task UnmergedEntriesAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await RebaseRepository.CreateConflictingAsync(cancellationToken);
        await RebaseRepository.StartConflictAsync(repository: repository, cancellationToken: cancellationToken);
        string head = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);

        string error = await FailAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseContinueTool.UNMERGED, actual: error);
        Assert.True(condition: RebaseRepository.IsRebaseInProgress(repository), userMessage: "rebase in progress");
        Assert.Equal(
            expected: head,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task NoRebaseInProgressIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await FailAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseSteps.NO_REBASE, actual: error);
    }

    [Fact]
    public async Task AMergeInProgressIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await RebaseRepository.StartMergeAsync(cancellationToken);

        string error = await FailAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseSteps.NO_REBASE, actual: error);
    }

    [Fact]
    public async Task AConflictedRebaseCanBeContinuedAndPushedWithALeaseAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await RebaseRepository.CreateConflictingAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["push", "--quiet", "origin", RebaseRepository.BRANCH],
            cancellationToken: cancellationToken
        );
        await RebaseRepository.StartConflictAsync(repository: repository, cancellationToken: cancellationToken);
        await RebaseRepository.ResolveAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument rebased = await ContinueAsync(repository: repository, cancellationToken: cancellationToken);
        Assert.True(
            condition: rebased.RootElement.GetProperty("pushNeedsLease").GetBoolean(),
            userMessage: rebased.RootElement.ToString()
        );

        using JsonDocument pushed = await ToolCalls.SucceedAsync(
            tool: new PushTool(repository.Context),
            arguments: Arguments.Parse("""{"force_with_lease":true}"""),
            cancellationToken: cancellationToken
        );
        string head = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        Assert.True(
            condition: pushed.RootElement.GetProperty("pushed").GetBoolean(),
            userMessage: pushed.RootElement.ToString()
        );
        Assert.Equal(expected: head, actual: pushed.RootElement.GetProperty("newSha").GetString());
        string origin = await TestGit.RunAsync(
            repository: repository.Origin,
            arguments: ["rev-parse", "refs/heads/" + RebaseRepository.BRANCH],
            cancellationToken: cancellationToken
        );
        Assert.Equal(expected: head, actual: origin.Trim());
    }

    [Fact]
    public async Task ParametersAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RebaseContinueTool(repository.Context),
            arguments: Arguments.Parse("""{"skip":true}"""),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Unknown parameter",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    // The newest commits' subjects, newest first, one to a line
    private static ValueTask<string> SubjectsAsync(
        TestRepository repository,
        int count,
        CancellationToken cancellationToken
    )
    {
        return TestGit.RunAsync(
            repository: repository.Root,
            arguments: ["log", "--format=%s", "-n", count.ToString(CultureInfo.InvariantCulture)],
            cancellationToken: cancellationToken
        );
    }

    private static ValueTask<JsonDocument> ContinueAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return ToolCalls.SucceedAsync(
            tool: new RebaseContinueTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );
    }

    private static ValueTask<string> FailAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return ToolCalls.FailAsync(
            tool: new RebaseContinueTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );
    }
}
