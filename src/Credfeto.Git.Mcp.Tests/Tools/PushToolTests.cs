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

public sealed class PushToolTests : TestBase
{
    private const string BRANCH = "feature";
    private const string LEASE = """{"force_with_lease":true}""";

    [Fact]
    public async Task TheFirstPushSetsTheUpstreamAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        string local = await repository.ShaAsync(revision: BRANCH, cancellationToken: cancellationToken);

        using JsonDocument answer = await PushAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("pushed").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(expected: BRANCH, actual: root.GetProperty("branch").GetString());
        Assert.False(
            condition: root.TryGetProperty(propertyName: "oldSha", value: out _),
            userMessage: "origin had no such branch"
        );
        Assert.Equal(expected: local, actual: root.GetProperty("newSha").GetString());
        Assert.True(condition: root.GetProperty("upstreamSet").GetBoolean(), userMessage: "The branch had no upstream");
        Assert.Equal(
            expected: local,
            actual: await OriginShaAsync(repository: repository, cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: "refs/remotes/origin/" + BRANCH,
            actual: await UpstreamAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ALaterPushReportsTheOldShaAndLeavesTheUpstreamAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        using JsonDocument first = await PushAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );
        string before = await repository.ShaAsync(revision: BRANCH, cancellationToken: cancellationToken);
        await CommitAsync(repository: repository, name: "second.txt", cancellationToken: cancellationToken);
        string after = await repository.ShaAsync(revision: BRANCH, cancellationToken: cancellationToken);

        using JsonDocument answer = await PushAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("pushed").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(expected: before, actual: root.GetProperty("oldSha").GetString());
        Assert.Equal(expected: after, actual: root.GetProperty("newSha").GetString());
        Assert.False(condition: root.GetProperty("upstreamSet").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(
            expected: after,
            actual: await OriginShaAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ANonFastForwardWithoutTheLeaseIsRejectedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        using JsonDocument first = await PushAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );
        string pushed = await repository.ShaAsync(revision: BRANCH, cancellationToken: cancellationToken);
        await AmendAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await PushAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(condition: root.GetProperty("pushed").GetBoolean(), userMessage: root.ToString());
        Assert.NotEqual(expected: 0, actual: root.GetProperty("exitCode").GetInt32());
        Assert.False(
            condition: root.TryGetProperty(propertyName: "newSha", value: out _),
            userMessage: "Nothing was pushed"
        );
        Assert.Contains(
            expectedSubstring: "rejected",
            actualString: await OutputAsync(root: root, cancellationToken: cancellationToken),
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: pushed,
            actual: await OriginShaAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ANonFastForwardWithTheLeaseReplacesOriginsBranchAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        using JsonDocument first = await PushAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );
        string pushed = await repository.ShaAsync(revision: BRANCH, cancellationToken: cancellationToken);
        await AmendAsync(repository: repository, cancellationToken: cancellationToken);
        string amended = await repository.ShaAsync(revision: BRANCH, cancellationToken: cancellationToken);

        using JsonDocument answer = await PushAsync(
            repository: repository,
            json: LEASE,
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("pushed").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(expected: pushed, actual: root.GetProperty("oldSha").GetString());
        Assert.Equal(expected: amended, actual: root.GetProperty("newSha").GetString());
        Assert.Equal(
            expected: amended,
            actual: await OriginShaAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task TheLeaseIsRejectedWhenOriginMovedAfterTheLastFetchAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        using JsonDocument first = await PushAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );
        string moved = await MoveOriginAsync(repository: repository, cancellationToken: cancellationToken);
        await AmendAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await PushAsync(
            repository: repository,
            json: LEASE,
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(condition: root.GetProperty("pushed").GetBoolean(), userMessage: root.ToString());
        Assert.NotEqual(expected: 0, actual: root.GetProperty("exitCode").GetInt32());
        Assert.Contains(
            expectedSubstring: "stale info",
            actualString: await OutputAsync(root: root, cancellationToken: cancellationToken),
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: moved,
            actual: await OriginShaAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task TheLeaseIsRefusedWhenOriginHasNoSuchBranchAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new PushTool(repository.Context),
            arguments: Arguments.Parse(LEASE),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: PushTool.NO_REMOTE_BRANCH, actual: error);
        Assert.Empty(await OriginShaAsync(repository: repository, cancellationToken: cancellationToken));
    }

    [Fact]
    public async Task TheLeaseIsRefusedWhenOriginDeletedTheBranchSinceTheLastFetchAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        using JsonDocument first = await PushAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );
        _ = await TestGit.RunAsync(
            repository: repository.Origin,
            arguments: ["update-ref", "-d", "refs/heads/" + BRANCH],
            cancellationToken: cancellationToken
        );
        await AmendAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new PushTool(repository.Context),
            arguments: Arguments.Parse(LEASE),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: PushTool.NO_REMOTE_BRANCH, actual: error);
        Assert.Empty(await OriginShaAsync(repository: repository, cancellationToken: cancellationToken));
    }

    [Fact]
    public async Task TheLeaseIsRefusedWhenOriginsBranchWasNeverFetchedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        using JsonDocument first = await PushAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );
        string pushed = await repository.ShaAsync(revision: BRANCH, cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["update-ref", "-d", "refs/remotes/origin/" + BRANCH],
            cancellationToken: cancellationToken
        );
        await AmendAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new PushTool(repository.Context),
            arguments: Arguments.Parse(LEASE),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: PushTool.NO_REMOTE_BRANCH, actual: error);
        Assert.Equal(
            expected: pushed,
            actual: await OriginShaAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ThePrePushHookRunsAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "pre-push",
            script: "echo 'pre-push says no' >&2\nexit 1\n",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await PushAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(condition: root.GetProperty("pushed").GetBoolean(), userMessage: root.ToString());
        Assert.False(condition: root.GetProperty("upstreamSet").GetBoolean(), userMessage: root.ToString());
        Assert.Contains(
            expectedSubstring: "pre-push says no",
            actualString: await OutputAsync(root: root, cancellationToken: cancellationToken),
            comparisonType: StringComparison.Ordinal
        );
        Assert.Empty(await OriginShaAsync(repository: repository, cancellationToken: cancellationToken));
        Assert.Empty(await UpstreamAsync(repository: repository, cancellationToken: cancellationToken));
    }

    [Fact]
    public async Task OriginsMessagesAreReturnedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        await CommitRepository.WriteHookAsync(
            gitDirectory: repository.Origin,
            name: "post-receive",
            script: "echo 'vulnerability notice: example'\n",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await PushAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("pushed").GetBoolean(), userMessage: root.ToString());
        Assert.Contains(
            expected: "vulnerability notice: example",
            collection: CommitRepository.Strings(root.GetProperty("remoteMessages")),
            comparer: StringComparer.Ordinal
        );
        Assert.False(
            condition: root.GetProperty("remoteMessagesTruncated").GetBoolean(),
            userMessage: "One message fits inline"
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
        using TestRepository repository = await CreateAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "-C", branch], cancellationToken: cancellationToken);
        string before = await OriginShaAsync(
            repository: repository,
            branch: branch,
            cancellationToken: cancellationToken
        );

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: PushTool.PROTECTED_BRANCH, actual: error);
        Assert.Equal(
            expected: before,
            actual: await OriginShaAsync(repository: repository, branch: branch, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task OriginsDefaultBranchIsRefusedAsync()
    {
        const string trunk = "trunk";
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "-c", trunk], cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["push", "--quiet", "origin", trunk],
            cancellationToken: cancellationToken
        );
        _ = await TestGit.RunAsync(
            repository: repository.Origin,
            arguments: ["symbolic-ref", "HEAD", "refs/heads/" + trunk],
            cancellationToken: cancellationToken
        );
        string before = await OriginShaAsync(
            repository: repository,
            branch: trunk,
            cancellationToken: cancellationToken
        );
        await CommitAsync(repository: repository, name: "trunk.txt", cancellationToken: cancellationToken);

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: PushTool.PROTECTED_BRANCH, actual: error);
        Assert.Equal(
            expected: before,
            actual: await OriginShaAsync(repository: repository, branch: trunk, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ADetachedHeadIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "--detach"], cancellationToken: cancellationToken);

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: PushTool.DETACHED, actual: error);
    }

    [Fact]
    public async Task ARebaseInProgressIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        _ = Directory.CreateDirectory(CommitRepository.GitPath(repository: repository, name: "rebase-merge"));

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: PushTool.OPERATION_IN_PROGRESS, actual: error);
        Assert.Empty(await OriginShaAsync(repository: repository, cancellationToken: cancellationToken));
    }

    [Fact]
    public async Task AMergeInProgressIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        await File.WriteAllTextAsync(
            path: CommitRepository.GitPath(repository: repository, name: "MERGE_HEAD"),
            contents: await repository.ShaAsync(revision: "main", cancellationToken: cancellationToken) + "\n",
            cancellationToken: cancellationToken
        );

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: PushTool.OPERATION_IN_PROGRESS, actual: error);
        Assert.Empty(await OriginShaAsync(repository: repository, cancellationToken: cancellationToken));
    }

    [Fact]
    public async Task WithoutOriginThePushIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "-c", BRANCH], cancellationToken: cancellationToken);

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: ToolContext.NO_ORIGIN, actual: error);
    }

    [Theory]
    [InlineData("""{"remote":"other"}""")]
    [InlineData("""{"refspec":"+main:main"}""")]
    [InlineData("""{"force":true}""")]
    [InlineData("""{"delete":true}""")]
    [InlineData("""{"tags":true}""")]
    [InlineData("""{"mirror":true}""")]
    public async Task ParametersAreRefusedAsync(string json)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new PushTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Unknown parameter",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Empty(await OriginShaAsync(repository: repository, cancellationToken: cancellationToken));
    }

    // A work branch with one commit of its own, not yet on origin
    private static async ValueTask<TestRepository> CreateAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "-c", BRANCH], cancellationToken: cancellationToken);
        await CommitAsync(repository: repository, name: "feature.txt", cancellationToken: cancellationToken);

        return repository;
    }

    private static async ValueTask CommitAsync(
        TestRepository repository,
        string name,
        CancellationToken cancellationToken
    )
    {
        await repository.WriteAsync(relative: name, content: name + "\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: name, cancellationToken: cancellationToken);
    }

    private static ValueTask AmendAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return repository.GitAsync(
            arguments: ["commit", "--quiet", "--amend", "--no-verify", "-m", "amended"],
            cancellationToken: cancellationToken
        );
    }

    // A commit pushed to origin's branch from another clone, so origin is no longer where this repository last fetched it
    private static async ValueTask<string> MoveOriginAsync(
        TestRepository repository,
        CancellationToken cancellationToken
    )
    {
        string other = await repository.CloneOriginAsync(cancellationToken);
        _ = await TestGit.RunAsync(
            repository: other,
            arguments: ["switch", "--quiet", BRANCH],
            cancellationToken: cancellationToken
        );
        await File.WriteAllTextAsync(
            path: Path.Combine(path1: other, path2: "other.txt"),
            contents: "other\n",
            cancellationToken: cancellationToken
        );
        await TestGit.CommitAllAsync(repository: other, message: "other", cancellationToken: cancellationToken);
        _ = await TestGit.RunAsync(
            repository: other,
            arguments: ["push", "--quiet", "origin", BRANCH],
            cancellationToken: cancellationToken
        );

        return await OriginShaAsync(repository: repository, cancellationToken: cancellationToken);
    }

    private static ValueTask<JsonDocument> PushAsync(
        TestRepository repository,
        string json,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.SucceedAsync(
            tool: new PushTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );
    }

    private static ValueTask<string> RefusedAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return ToolCalls.FailAsync(
            tool: new PushTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );
    }

    private static Task<string> OutputAsync(JsonElement root, CancellationToken cancellationToken)
    {
        return File.ReadAllTextAsync(
            path: root.GetProperty("outputFile").GetString() ?? string.Empty,
            cancellationToken: cancellationToken
        );
    }

    private static ValueTask<string> OriginShaAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return OriginShaAsync(repository: repository, branch: BRANCH, cancellationToken: cancellationToken);
    }

    // The sha of the branch in origin itself, or empty when origin has no such branch
    private static async ValueTask<string> OriginShaAsync(
        TestRepository repository,
        string branch,
        CancellationToken cancellationToken
    )
    {
        string output = await TestGit.RunAsync(
            repository: repository.Origin,
            arguments: ["for-each-ref", "--format=%(objectname)", "refs/heads/" + branch],
            cancellationToken: cancellationToken
        );

        return output.Trim();
    }

    private static async ValueTask<string> UpstreamAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        string output = await TestGit.RunAsync(
            repository: repository.Root,
            arguments: ["for-each-ref", "--format=%(upstream)", "refs/heads/" + BRANCH],
            cancellationToken: cancellationToken
        );

        return output.Trim();
    }
}
