using System;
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

public sealed class RebaseOnMainToolTests : TestBase
{
    [Fact]
    public async Task ABranchAlreadyOnOriginMainIsUpToDateAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string sha = await RebaseRepository.CreateFeatureAsync(
            repository: repository,
            commits: [("a.txt", "a\n")],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await RebaseAsync(repository: repository, cancellationToken: cancellationToken);

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: RebaseSteps.UP_TO_DATE, actual: root.GetProperty("status").GetString());
        Assert.Equal(expected: RebaseRepository.BRANCH, actual: root.GetProperty("branch").GetString());
        Assert.Equal(expected: sha, actual: root.GetProperty("head").GetString());
        Assert.Equal(
            expected: sha,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ABranchBehindOriginMainIsRebasedOntoItAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string old = await RebaseRepository.CreateFeatureAsync(
            repository: repository,
            commits: [("a.txt", "a\n"), ("b.txt", "b\n")],
            cancellationToken: cancellationToken
        );
        string main = await RebaseRepository.MoveMainAsync(
            repository: repository,
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await RebaseAsync(repository: repository, cancellationToken: cancellationToken);

        JsonElement root = answer.RootElement;
        string head = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        Assert.Equal(expected: RebaseSteps.REBASED, actual: root.GetProperty("status").GetString());
        Assert.Equal(expected: RebaseRepository.BRANCH, actual: root.GetProperty("branch").GetString());
        Assert.Equal(expected: head, actual: root.GetProperty("head").GetString());
        Assert.NotEqual(expected: old, actual: head, comparer: StringComparer.Ordinal);
        Assert.False(condition: root.GetProperty("pushNeedsLease").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(
            expected: main,
            actual: await repository.ShaAsync(revision: "HEAD~2", cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: RebaseRepository.BRANCH,
            actual: await BranchRepository.CurrentBranchAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
        Assert.Equal(
            expected: "b.txt\n",
            actual: await CommitRepository.HeadMessageAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task ABranchOriginHasNeedsALeaseToPushAfterTheRebaseAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await RebaseRepository.CreateFeatureAsync(
            repository: repository,
            commits: [("a.txt", "a\n")],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["push", "--quiet", "origin", RebaseRepository.BRANCH],
            cancellationToken: cancellationToken
        );
        _ = await RebaseRepository.MoveMainAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await RebaseAsync(repository: repository, cancellationToken: cancellationToken);

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: RebaseSteps.REBASED, actual: root.GetProperty("status").GetString());
        Assert.True(condition: root.GetProperty("pushNeedsLease").GetBoolean(), userMessage: root.ToString());
    }

    [Fact]
    public async Task AConflictStopsTheRebaseAndReportsWhereAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await RebaseRepository.CreateConflictingAsync(cancellationToken);

        using JsonDocument answer = await RebaseAsync(repository: repository, cancellationToken: cancellationToken);

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: RebaseSteps.CONFLICT, actual: root.GetProperty("status").GetString());
        Assert.Equal(expected: RebaseRepository.BRANCH, actual: root.GetProperty("branch").GetString());
        Assert.Equal(
            expected: [RebaseRepository.CONFLICTING_FILE],
            actual: CommitRepository.Strings(root.GetProperty("conflictedFiles"))
        );
        Assert.False(condition: root.GetProperty("truncated").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(expected: 2, actual: root.GetProperty("step").GetInt32());
        Assert.Equal(expected: 3, actual: root.GetProperty("total").GetInt32());
        Assert.NotEqual(expected: 0, actual: root.GetProperty("exitCode").GetInt32());
        Assert.Equal(
            expected: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken),
            actual: root.GetProperty("head").GetString()
        );

        // The branch ref still points at the original tip mid-rebase, so the second of its three commits is its parent
        Assert.Equal(
            expected: await repository.ShaAsync(
                revision: RebaseRepository.BRANCH + "~1",
                cancellationToken: cancellationToken
            ),
            actual: root.GetProperty("replaying").GetString()
        );
        Assert.Contains(
            expectedSubstring: RebaseRepository.CONFLICTING_FILE,
            actualString: await File.ReadAllTextAsync(
                path: root.GetProperty("outputFile").GetString() ?? string.Empty,
                cancellationToken: cancellationToken
            ),
            comparisonType: StringComparison.Ordinal
        );
        Assert.True(condition: RebaseRepository.IsRebaseInProgress(repository), userMessage: "rebase in progress");
    }

    [Fact]
    public async Task MoreConflictsThanFitInlineAreWrittenToAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        string[] names =
        [
            .. Enumerable
                .Range(start: 0, count: CappedList.MAXIMUM_ENTRIES + 5)
                .Select(static number =>
                    "c" + number.ToString(format: "D3", provider: CultureInfo.InvariantCulture) + ".txt"
                ),
        ];
        using TestRepository repository = await RebaseRepository.CreateConflictingFilesAsync(
            names: names,
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await RebaseAsync(repository: repository, cancellationToken: cancellationToken);

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: RebaseSteps.CONFLICT, actual: root.GetProperty("status").GetString());
        Assert.True(condition: root.GetProperty("truncated").GetBoolean(), userMessage: root.ToString());
        Assert.Equal<string>(
            expected: names[..CappedList.MAXIMUM_ENTRIES],
            actual: CommitRepository.Strings(root.GetProperty("conflictedFiles")),
            comparer: StringComparer.Ordinal
        );
        Assert.Equal<string>(
            expected: names,
            actual: await File.ReadAllLinesAsync(
                path: root.GetProperty("fullListFile").GetString() ?? string.Empty,
                cancellationToken: cancellationToken
            ),
            comparer: StringComparer.Ordinal
        );
    }

    [Theory]
    [InlineData("main")]
    [InlineData("master")]
    [InlineData("develop")]
    [InlineData("release/1.0")]
    public async Task AProtectedBranchIsRefusedAsync(string branch)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "-C", branch], cancellationToken: cancellationToken);
        _ = await RebaseRepository.MoveMainAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await FailAsync(context: repository.Context, cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseOnMainTool.PROTECTED_BRANCH, actual: error);
    }

    [Fact]
    public async Task ADetachedHeadIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["switch", "--quiet", "--detach", "HEAD"],
            cancellationToken: cancellationToken
        );

        string error = await FailAsync(context: repository.Context, cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseOnMainTool.DETACHED, actual: error);
    }

    [Fact]
    public async Task ARebaseInProgressIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await RebaseRepository.CreateConflictingAsync(cancellationToken);
        await RebaseRepository.StartConflictAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await FailAsync(context: repository.Context, cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseOnMainTool.OPERATION_IN_PROGRESS, actual: error);
    }

    [Fact]
    public async Task AMergeInProgressIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await RebaseRepository.StartMergeAsync(cancellationToken);

        string error = await FailAsync(context: repository.Context, cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseOnMainTool.OPERATION_IN_PROGRESS, actual: error);
    }

    [Fact]
    public async Task ABranchWithCommitsOriginsBranchDoesNotHaveIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await RebaseRepository.CreateFeatureAsync(
            repository: repository,
            commits: [("a.txt", "a\n")],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["push", "--quiet", "origin", RebaseRepository.BRANCH],
            cancellationToken: cancellationToken
        );
        string local = await BranchRepository.CommitAsync(
            repository: repository,
            name: "b.txt",
            content: "b\n",
            cancellationToken: cancellationToken
        );
        _ = await RebaseRepository.MoveMainAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await FailAsync(context: repository.Context, cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseOnMainTool.DIFFERS_FROM_ORIGIN, actual: error);
        Assert.Equal(
            expected: local,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ABranchBehindOriginsBranchIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await RebaseRepository.CreateFeatureAsync(
            repository: repository,
            commits: [("a.txt", "a\n"), ("b.txt", "b\n")],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["push", "--quiet", "origin", RebaseRepository.BRANCH],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["reset", "--quiet", "--hard", "HEAD~1"],
            cancellationToken: cancellationToken
        );

        string error = await FailAsync(context: repository.Context, cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseOnMainTool.DIFFERS_FROM_ORIGIN, actual: error);
    }

    [Fact]
    public async Task ARepositoryWithoutOriginIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        _ = await RebaseRepository.CreateFeatureAsync(
            repository: repository,
            commits: [("a.txt", "a\n")],
            cancellationToken: cancellationToken
        );

        string error = await FailAsync(context: repository.Context, cancellationToken: cancellationToken);

        Assert.Equal(expected: ToolContext.NO_ORIGIN, actual: error);
    }

    // Renamed at origin, so the fetch prunes origin/main
    [Fact]
    public async Task AnOriginWithoutMainIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await RebaseRepository.CreateFeatureAsync(
            repository: repository,
            commits: [("a.txt", "a\n")],
            cancellationToken: cancellationToken
        );
        _ = await TestGit.RunAsync(
            repository: repository.Origin,
            arguments: ["branch", "-m", "main", "trunk"],
            cancellationToken: cancellationToken
        );

        string error = await FailAsync(context: repository.Context, cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseOnMainTool.NO_ORIGIN_MAIN, actual: error);
    }

    // A pre-rebase hook that fails stops git before the rebase starts, so there is nothing in progress to report
    [Fact]
    public async Task AFailingPreRebaseHookIsReportedAsAFailureAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string old = await RebaseRepository.CreateFeatureAsync(
            repository: repository,
            commits: [("a.txt", "a\n")],
            cancellationToken: cancellationToken
        );
        _ = await RebaseRepository.MoveMainAsync(repository: repository, cancellationToken: cancellationToken);
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "pre-rebase",
            script: "echo 'hook refused' >&2\nexit 1\n",
            cancellationToken: cancellationToken
        );

        string error = await FailAsync(context: repository.Context, cancellationToken: cancellationToken);

        Assert.StartsWith(
            expectedStartString: "git rebase_on_main failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: old,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
        Assert.False(condition: RebaseRepository.IsRebaseInProgress(repository), userMessage: "rebase in progress");
    }

    // The hook sees the environment git runs with, so it shows both editors are turned off
    [Fact]
    public async Task HooksRunWithEveryEditorTurnedOffAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await RebaseRepository.CreateFeatureAsync(
            repository: repository,
            commits: [("a.txt", "a\n")],
            cancellationToken: cancellationToken
        );
        _ = await RebaseRepository.MoveMainAsync(repository: repository, cancellationToken: cancellationToken);
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "pre-rebase",
            script: "printf '%s:%s' \"$GIT_EDITOR\" \"$GIT_SEQUENCE_EDITOR\" > .git/editors\n",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await RebaseAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: RebaseSteps.REBASED, actual: answer.RootElement.GetProperty("status").GetString());
        Assert.Equal(
            expected: "true:true",
            actual: await File.ReadAllTextAsync(
                path: CommitRepository.GitPath(repository: repository, name: "editors"),
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task ItDoesNotRunGitCheckoutAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await RebaseRepository.CreateFeatureAsync(
            repository: repository,
            commits: [("a.txt", "a\n")],
            cancellationToken: cancellationToken
        );
        _ = await RebaseRepository.MoveMainAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new RebaseOnMainTool(
                await BranchRepository.WithoutCheckoutAsync(
                    repository: repository,
                    cancellationToken: cancellationToken
                )
            ),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: RebaseSteps.REBASED, actual: answer.RootElement.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("""{"onto":"main"}""")]
    [InlineData("""{"interactive":true}""")]
    public async Task ParametersAreRefusedAsync(string json)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new RebaseOnMainTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Unknown parameter",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    private static ValueTask<JsonDocument> RebaseAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return ToolCalls.SucceedAsync(
            tool: new RebaseOnMainTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );
    }

    private static ValueTask<string> FailAsync(ToolContext context, CancellationToken cancellationToken)
    {
        return ToolCalls.FailAsync(
            tool: new RebaseOnMainTool(context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );
    }
}
