using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class DeleteBranchToolTests : TestBase
{
    private const string BRANCH = "feature";

    private const string FULL_REF = "refs/heads/" + BRANCH;

    private const string UNREACHABLE_REMOTE = "unreachable";

    private const string ERROR_FILE_MARKER = "git's error output is in ";

    private const string LINES_FILE = "lines.txt";

    [Fact]
    public async Task APushedBranchIsDeletedLocallyOnlyAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string sha = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await PushAsync(repository: repository, setUpstream: true, cancellationToken: cancellationToken);
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: BRANCH, actual: answer.RootElement.GetProperty("branch").GetString());
        Assert.Equal(expected: sha, actual: answer.RootElement.GetProperty("sha").GetString());
        Assert.False(
            condition: await BranchRepository.HasRefAsync(
                path: repository.Root,
                fullRef: FULL_REF,
                cancellationToken: cancellationToken
            ),
            userMessage: "The local branch should have been deleted"
        );
        Assert.True(
            condition: await BranchRepository.HasRefAsync(
                path: repository.Origin,
                fullRef: FULL_REF,
                cancellationToken: cancellationToken
            ),
            userMessage: "origin's branch must never be deleted"
        );
    }

    // Merged into main, so git branch -d alone would delete it and lose the commit everywhere but this clone
    [Fact]
    public async Task ABranchWithUnpushedCommitsIsKeptAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string sha = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["merge", "--quiet", "--ff-only", BRANCH],
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DeleteBranchTool.UNPUSHED, actual: error);
        Assert.Equal(
            expected: sha,
            actual: await repository.ShaAsync(revision: FULL_REF, cancellationToken: cancellationToken)
        );
    }

    // origin's branch was deleted from another clone, so only this repository's stale remote-tracking branch still has
    // the commit; the fetch prunes it before the check
    [Fact]
    public async Task ARemoteTrackingBranchOriginNoLongerHasDoesNotCountAsPushedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string sha = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await PushAsync(repository: repository, setUpstream: true, cancellationToken: cancellationToken);
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["merge", "--quiet", "--ff-only", BRANCH],
            cancellationToken: cancellationToken
        );
        string other = await repository.CloneOriginAsync(cancellationToken);
        _ = await TestGit.RunAsync(
            repository: other,
            arguments: ["push", "--quiet", "origin", "--delete", BRANCH],
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DeleteBranchTool.UNPUSHED, actual: error);
        Assert.Equal(
            expected: sha,
            actual: await repository.ShaAsync(revision: FULL_REF, cancellationToken: cancellationToken)
        );
    }

    // Pushed, tracked and merged, so the branch would be deleted if the second remote's failed fetch were ignored
    [Fact]
    public async Task ABranchIsKeptWhenFetchingAnyRemoteFailsAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string sha = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await PushAsync(repository: repository, setUpstream: true, cancellationToken: cancellationToken);
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);
        string unreachable = Path.Combine(
            path1: Path.GetDirectoryName(repository.Root) ?? throw new InvalidOperationException("No parent"),
            path2: UNREACHABLE_REMOTE + ".git"
        );
        await repository.GitAsync(
            arguments: ["remote", "add", UNREACHABLE_REMOTE, unreachable],
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git delete_branch failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        int errorFile =
            error.IndexOf(value: ERROR_FILE_MARKER, comparisonType: StringComparison.Ordinal)
            + ERROR_FILE_MARKER.Length;
        string errorOutput = await File.ReadAllTextAsync(
            path: error[errorFile..],
            cancellationToken: cancellationToken
        );
        Assert.Contains(
            expectedSubstring: UNREACHABLE_REMOTE,
            actualString: errorOutput,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: sha,
            actual: await repository.ShaAsync(revision: FULL_REF, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task TheCheckedOutBranchIsKeptAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await PushAsync(repository: repository, setUpstream: true, cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DeleteBranchTool.CHECKED_OUT, actual: error);
        Assert.True(
            condition: await BranchRepository.HasRefAsync(
                path: repository.Root,
                fullRef: FULL_REF,
                cancellationToken: cancellationToken
            ),
            userMessage: "The branch should have been kept"
        );
    }

    [Fact]
    public async Task ABranchCheckedOutInAnotherWorkTreeIsKeptAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await PushAsync(repository: repository, setUpstream: true, cancellationToken: cancellationToken);
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);
        string linked = Path.Combine(
            path1: Path.GetDirectoryName(repository.Root) ?? throw new InvalidOperationException("No parent"),
            path2: "linked"
        );
        await repository.GitAsync(
            arguments: ["worktree", "add", "--quiet", linked, BRANCH],
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DeleteBranchTool.CHECKED_OUT, actual: error);
        Assert.True(
            condition: await BranchRepository.HasRefAsync(
                path: repository.Root,
                fullRef: FULL_REF,
                cancellationToken: cancellationToken
            ),
            userMessage: "The branch should have been kept"
        );
    }

    // Pushed without an upstream and not merged into HEAD: every commit is on origin, but git branch -d still refuses
    [Fact]
    public async Task ABranchGitSaysIsNotMergedIsKeptAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string sha = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await PushAsync(repository: repository, setUpstream: false, cancellationToken: cancellationToken);
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git delete_branch failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: sha,
            actual: await repository.ShaAsync(revision: FULL_REF, cancellationToken: cancellationToken)
        );
    }

    [Theory]
    [InlineData("main")]
    [InlineData("master")]
    [InlineData("develop")]
    [InlineData("release/2.0")]
    public async Task AProtectedBranchIsKeptAsync(string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "-c", "work"], cancellationToken: cancellationToken);

        if (!StringComparer.Ordinal.Equals(x: name, y: "main"))
        {
            await repository.GitAsync(arguments: ["branch", name, "main"], cancellationToken: cancellationToken);
        }

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: name),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DeleteBranchTool.PROTECTED, actual: error);
        Assert.True(
            condition: await BranchRepository.HasRefAsync(
                path: repository.Root,
                fullRef: "refs/heads/" + name,
                cancellationToken: cancellationToken
            ),
            userMessage: "The branch should have been kept"
        );
    }

    [Fact]
    public async Task ABranchThatDoesNotExistIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DeleteBranchTool.NOT_FOUND, actual: error);
    }

    // origin/main is a remote-tracking branch, not a local one, so it is not found rather than deleted
    [Fact]
    public async Task ARemoteBranchNameIsNotALocalBranchAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: "origin/main"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DeleteBranchTool.NOT_FOUND, actual: error);
        Assert.True(
            condition: await BranchRepository.HasRefAsync(
                path: repository.Root,
                fullRef: "refs/remotes/origin/main",
                cancellationToken: cancellationToken
            ),
            userMessage: "The remote-tracking branch should have been kept"
        );
    }

    [Fact]
    public async Task ItDoesNotRunGitCheckoutAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await PushAsync(repository: repository, setUpstream: true, cancellationToken: cancellationToken);
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new DeleteBranchTool(
                await BranchRepository.WithoutCheckoutAsync(
                    repository: repository,
                    cancellationToken: cancellationToken
                )
            ),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: BRANCH, actual: answer.RootElement.GetProperty("branch").GetString());
    }

    [Theory]
    [InlineData("-D")]
    [InlineData("--force")]
    [InlineData("a..b")]
    [InlineData("a b")]
    public async Task InvalidNamesAreRefusedBeforeGitRunsAsync(string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: name),
            cancellationToken: cancellationToken
        );

        Assert.DoesNotContain(
            expectedSubstring: "exit code",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.NotEqual(expected: DeleteBranchTool.NOT_FOUND, actual: error, comparer: StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("""{"name":"feature","force":true}""")]
    [InlineData("""{"name":"feature","remote":true}""")]
    public async Task ParametersAreRefusedAsync(string json)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Unknown parameter",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    // Rebase merged into origin/main, so its commit is there only under another sha and branch -d alone would refuse
    [Fact]
    public async Task ARebaseMergedBranchIsKeptWithoutAllowRewrittenMergedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string sha = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await RebaseMergeAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DeleteBranchTool.UNPUSHED, actual: error);
        Assert.Equal(
            expected: sha,
            actual: await repository.ShaAsync(revision: FULL_REF, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ARebaseMergedBranchIsDeletedByTheCherryCheckAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string sha = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await RebaseMergeAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: AllowRewrittenMerged(),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: BRANCH, actual: answer.RootElement.GetProperty("branch").GetString());
        Assert.Equal(expected: sha, actual: answer.RootElement.GetProperty("sha").GetString());
        Assert.Equal(
            expected: DeleteBranchTool.CHERRY_CHECK,
            actual: answer.RootElement.GetProperty("mergeCheck").GetString()
        );
        await AssertDeletedAsync(repository: repository, cancellationToken: cancellationToken);
    }

    // Every commit is on a remote, so git branch -d is used and no merge check is reported
    [Fact]
    public async Task APushedBranchReportsNoMergeCheckWithAllowRewrittenMergedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await PushAsync(repository: repository, setUpstream: true, cancellationToken: cancellationToken);
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: AllowRewrittenMerged(),
            cancellationToken: cancellationToken
        );

        Assert.False(
            condition: answer.RootElement.TryGetProperty(propertyName: "mergeCheck", value: out _),
            userMessage: "No merge check should be reported when every commit is on a remote"
        );
        await AssertDeletedAsync(repository: repository, cancellationToken: cancellationToken);
    }

    // Pushed without an upstream and not merged: the -d path is kept, so git still refuses even with the option
    [Fact]
    public async Task APushedBranchGitSaysIsNotMergedIsKeptWithAllowRewrittenMergedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string sha = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await PushAsync(repository: repository, setUpstream: false, cancellationToken: cancellationToken);
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: AllowRewrittenMerged(),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git delete_branch failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: sha,
            actual: await repository.ShaAsync(revision: FULL_REF, cancellationToken: cancellationToken)
        );
    }

    // Two commits squashed into one on origin/main: git cherry matches neither commit's patch, but merging the branch
    // into origin/main changes nothing
    [Fact]
    public async Task ASquashMergedBranchIsDeletedByTheMergeTreeCheckAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        string sha = await BranchRepository.CommitAsync(
            repository: repository,
            name: "second.txt",
            content: "second\n",
            cancellationToken: cancellationToken
        );
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["merge", "--quiet", "--squash", BRANCH],
            cancellationToken: cancellationToken
        );
        await repository.CommitAllAsync(message: "squashed", cancellationToken: cancellationToken);
        await PushMainAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: AllowRewrittenMerged(),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: sha, actual: answer.RootElement.GetProperty("sha").GetString());
        Assert.Equal(
            expected: DeleteBranchTool.MERGE_TREE_CHECK,
            actual: answer.RootElement.GetProperty("mergeCheck").GetString()
        );
        await AssertDeletedAsync(repository: repository, cancellationToken: cancellationToken);
    }

    // A commit added after the branch was rebase merged is on no remote and not on origin/main
    [Fact]
    public async Task ABranchWithACommitAddedAfterItsRebaseMergeIsKeptAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await RebaseMergeAsync(repository: repository, cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", BRANCH], cancellationToken: cancellationToken);
        string extra = await BranchRepository.CommitAsync(
            repository: repository,
            name: "extra.txt",
            content: "extra\n",
            cancellationToken: cancellationToken
        );
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);

        string report = await FailNotUpstreamAsync(
            repository: repository,
            expectedSha: extra,
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: "Commits whose changes are not on origin/main (git cherry):\n"
                + extra
                + " extra.txt\n"
                + "Paths a merge into origin/main would change or leave conflicted (git merge-tree):\n"
                + "extra.txt\n",
            actual: report
        );
    }

    // Only one of the commit's two hunks reached origin/main, so the other would be lost with the branch
    [Fact]
    public async Task ABranchWithOnlySomeOfItsHunksOnOriginMainIsKeptAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await BranchRepository.CommitAsync(
            repository: repository,
            name: LINES_FILE,
            content: Lines(first: "1", last: "10"),
            cancellationToken: cancellationToken
        );
        await PushMainAsync(repository: repository, cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "-c", BRANCH], cancellationToken: cancellationToken);
        string sha = await BranchRepository.CommitAsync(
            repository: repository,
            name: LINES_FILE,
            content: Lines(first: "one", last: "ten"),
            cancellationToken: cancellationToken
        );
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);
        _ = await BranchRepository.CommitAsync(
            repository: repository,
            name: LINES_FILE,
            content: Lines(first: "one", last: "10"),
            cancellationToken: cancellationToken
        );
        await PushMainAsync(repository: repository, cancellationToken: cancellationToken);

        string report = await FailNotUpstreamAsync(
            repository: repository,
            expectedSha: sha,
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: "Commits whose changes are not on origin/main (git cherry):\n"
                + sha
                + " "
                + LINES_FILE
                + "\n"
                + "Paths a merge into origin/main would change or leave conflicted (git merge-tree):\n"
                + LINES_FILE
                + "\n",
            actual: report
        );
    }

    // origin/main changed the same line differently, so the merge conflicts and the conflicted path is listed
    [Fact]
    public async Task ABranchThatConflictsWithOriginMainIsKeptAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        string sha = await BranchRepository.CommitAsync(
            repository: repository,
            name: "README.md",
            content: "feature readme\n",
            cancellationToken: cancellationToken
        );
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);
        _ = await BranchRepository.CommitAsync(
            repository: repository,
            name: "README.md",
            content: "main readme\n",
            cancellationToken: cancellationToken
        );
        await PushMainAsync(repository: repository, cancellationToken: cancellationToken);

        string report = await FailNotUpstreamAsync(
            repository: repository,
            expectedSha: sha,
            cancellationToken: cancellationToken
        );

        Assert.EndsWith(
            expectedEndString: "Paths a merge into origin/main would change or leave conflicted (git merge-tree):\n"
                + "README.md\n",
            actualString: report,
            comparisonType: StringComparison.Ordinal
        );
    }

    // Every ordinary commit was rebase merged, but the merge commit on the branch added a file of its own that git
    // cherry never compares
    [Fact]
    public async Task ABranchWhoseMergeCommitAddedChangesIsKeptAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await BranchRepository.CommitAsync(
            repository: repository,
            name: "main.txt",
            content: "main\n",
            cancellationToken: cancellationToken
        );
        await PushMainAsync(repository: repository, cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["switch", "--quiet", "-c", BRANCH, "main~1"],
            cancellationToken: cancellationToken
        );
        _ = await BranchRepository.CommitAsync(
            repository: repository,
            name: "feature.txt",
            content: "feature\n",
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["merge", "--quiet", "--no-ff", "--no-commit", "main"],
            cancellationToken: cancellationToken
        );
        string sha = await BranchRepository.CommitAsync(
            repository: repository,
            name: "merge-only.txt",
            content: "merge only\n",
            cancellationToken: cancellationToken
        );
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["cherry-pick", "--quiet", BRANCH + "^1"],
            cancellationToken: cancellationToken
        );
        await PushMainAsync(repository: repository, cancellationToken: cancellationToken);

        string report = await FailNotUpstreamAsync(
            repository: repository,
            expectedSha: sha,
            cancellationToken: cancellationToken
        );

        // git cherry lists no commit, so only the merge commit check stops the branch being taken as merged
        Assert.Equal(
            expected: "Commits whose changes are not on origin/main (git cherry):\n"
                + "Paths a merge into origin/main would change or leave conflicted (git merge-tree):\n"
                + "merge-only.txt\n",
            actual: report
        );
    }

    // Nothing to compare the branch with, so it is never taken as merged
    [Fact]
    public async Task ABranchIsKeptWhenOriginHasNoMainAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string sha = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);
        _ = await TestGit.RunAsync(
            repository: repository.Origin,
            arguments: ["branch", "-m", "main", "trunk"],
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: AllowRewrittenMerged(),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DeleteBranchTool.NO_ORIGIN_MAIN, actual: error);
        Assert.Equal(
            expected: sha,
            actual: await repository.ShaAsync(revision: FULL_REF, cancellationToken: cancellationToken)
        );
    }

    // git merge-tree failing for a reason other than a conflict is never taken as nothing to merge
    [Fact]
    public async Task ABranchIsKeptWhenMergeTreeFailsAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string sha = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(
                await repository.ContextWithGitFailingOnAsync(
                    pattern: "*merge-tree*",
                    cancellationToken: cancellationToken
                )
            ),
            arguments: AllowRewrittenMerged(),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git delete_branch failed with exit code 2",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: sha,
            actual: await repository.ShaAsync(revision: FULL_REF, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task TheCheckedOutBranchIsKeptWithAllowRewrittenMergedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await CreateFeatureAsync(repository: repository, cancellationToken: cancellationToken);
        await RebaseMergeAsync(repository: repository, cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", BRANCH], cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: AllowRewrittenMerged(),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DeleteBranchTool.CHECKED_OUT, actual: error);
    }

    [Fact]
    public async Task AProtectedBranchIsKeptWithAllowRewrittenMergedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "-c", "work"], cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: Arguments.Parse("""{"name":"main","allowRewrittenMerged":true}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: DeleteBranchTool.PROTECTED, actual: error);
    }

    [Fact]
    public async Task AllowRewrittenMergedMustBeABooleanAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: Arguments.Parse("""{"name":"feature","allowRewrittenMerged":"yes"}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: "Invalid value for allowRewrittenMerged; expected true or false", actual: error);
    }

    // The refusal for a branch with changes not on origin/main, which must be kept; returns the report it names
    private static async ValueTask<string> FailNotUpstreamAsync(
        TestRepository repository,
        string expectedSha,
        CancellationToken cancellationToken
    )
    {
        string error = await ToolCalls.FailAsync(
            tool: new DeleteBranchTool(repository.Context),
            arguments: AllowRewrittenMerged(),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: DeleteBranchTool.NOT_UPSTREAM,
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: expectedSha,
            actual: await repository.ShaAsync(revision: FULL_REF, cancellationToken: cancellationToken)
        );

        return await File.ReadAllTextAsync(
            path: error[DeleteBranchTool.NOT_UPSTREAM.Length..],
            cancellationToken: cancellationToken
        );
    }

    private static async ValueTask AssertDeletedAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        Assert.False(
            condition: await BranchRepository.HasRefAsync(
                path: repository.Root,
                fullRef: FULL_REF,
                cancellationToken: cancellationToken
            ),
            userMessage: "The local branch should have been deleted"
        );
    }

    private static Dictionary<string, JsonElement> AllowRewrittenMerged()
    {
        return Arguments.Parse("""{"name":"feature","allowRewrittenMerged":true}""");
    }

    // A file with the first and last of ten lines as given, far enough apart to be separate hunks
    private static string Lines(string first, string last)
    {
        return first + "\n2\n3\n4\n5\n6\n7\n8\n9\n" + last + "\n";
    }

    // Applies the feature branch's commit to main under a new sha, as a rebase merge does, and pushes main; main is
    // left checked out and the feature branch is never pushed
    private static async ValueTask RebaseMergeAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        await SwitchToMainAsync(repository: repository, cancellationToken: cancellationToken);
        _ = await BranchRepository.CommitAsync(
            repository: repository,
            name: "main.txt",
            content: "main\n",
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(arguments: ["cherry-pick", "--quiet", BRANCH], cancellationToken: cancellationToken);
        await PushMainAsync(repository: repository, cancellationToken: cancellationToken);
    }

    private static ValueTask PushMainAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return repository.GitAsync(
            arguments: ["push", "--quiet", "origin", "main"],
            cancellationToken: cancellationToken
        );
    }

    // The feature branch, checked out, with one commit of its own; returns its sha
    private static async ValueTask<string> CreateFeatureAsync(
        TestRepository repository,
        CancellationToken cancellationToken
    )
    {
        await repository.GitAsync(arguments: ["switch", "--quiet", "-c", BRANCH], cancellationToken: cancellationToken);

        return await BranchRepository.CommitAsync(
            repository: repository,
            name: "feature.txt",
            content: "feature\n",
            cancellationToken: cancellationToken
        );
    }

    private static ValueTask PushAsync(TestRepository repository, bool setUpstream, CancellationToken cancellationToken)
    {
        return repository.GitAsync(
            arguments: setUpstream
                ? ["push", "--quiet", "--set-upstream", "origin", BRANCH]
                : ["push", "--quiet", "origin", BRANCH],
            cancellationToken: cancellationToken
        );
    }

    private static ValueTask SwitchToMainAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return repository.GitAsync(arguments: ["switch", "--quiet", "main"], cancellationToken: cancellationToken);
    }
}
