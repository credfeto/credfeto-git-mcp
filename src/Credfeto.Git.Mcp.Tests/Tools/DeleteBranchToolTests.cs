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

public sealed class DeleteBranchToolTests : TestBase
{
    private const string BRANCH = "feature";

    private const string FULL_REF = "refs/heads/" + BRANCH;

    private const string UNREACHABLE_REMOTE = "unreachable";

    private const string ERROR_FILE_MARKER = "git's error output is in ";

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
