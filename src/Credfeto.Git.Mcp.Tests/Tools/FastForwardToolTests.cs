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

public sealed class FastForwardToolTests : TestBase
{
    [Fact]
    public async Task ABranchBehindItsUpstreamIsMovedForwardAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateTrackingAsync(cancellationToken);
        string oldSha = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        string newSha = await BranchRepository.PushFromOtherCloneAsync(
            repository: repository,
            branch: "main",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new FastForwardTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: "main", actual: root.GetProperty("branch").GetString());
        Assert.Equal(expected: "origin/main", actual: root.GetProperty("upstream").GetString());
        Assert.Equal(expected: oldSha, actual: root.GetProperty("oldSha").GetString());
        Assert.Equal(expected: newSha, actual: root.GetProperty("newSha").GetString());
        Assert.True(condition: root.GetProperty("updated").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(
            expected: newSha,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: "other\n",
            actual: await File.ReadAllTextAsync(
                path: Path.Combine(path1: repository.Root, path2: "other.txt"),
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task ABranchAtItsUpstreamIsLeftAsItIsAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateTrackingAsync(cancellationToken);
        string sha = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new FastForwardTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(condition: root.GetProperty("updated").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(expected: sha, actual: root.GetProperty("oldSha").GetString());
        Assert.Equal(expected: sha, actual: root.GetProperty("newSha").GetString());
    }

    // Already containing the upstream is up to date, not a refusal; the branch is not moved back
    [Fact]
    public async Task ABranchOnlyAheadOfItsUpstreamIsLeftAsItIsAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateTrackingAsync(cancellationToken);
        string ahead = await BranchRepository.CommitAsync(
            repository: repository,
            name: "local.txt",
            content: "local\n",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new FastForwardTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(condition: root.GetProperty("updated").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(expected: ahead, actual: root.GetProperty("newSha").GetString());
        Assert.Equal(
            expected: ahead,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ABranchThatHasDivergedIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateTrackingAsync(cancellationToken);
        string local = await BranchRepository.CommitAsync(
            repository: repository,
            name: "local.txt",
            content: "local\n",
            cancellationToken: cancellationToken
        );
        _ = await BranchRepository.PushFromOtherCloneAsync(
            repository: repository,
            branch: "main",
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new FastForwardTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: FastForwardTool.NOT_FAST_FORWARD, actual: error);
        Assert.Equal(
            expected: local,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task LocalChangesTheUpdateWouldOverwriteAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateTrackingAsync(cancellationToken);
        string oldSha = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        _ = await BranchRepository.PushFromOtherCloneAsync(
            repository: repository,
            branch: "main",
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(relative: "other.txt", content: "mine\n", cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new FastForwardTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git fast_forward failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: oldSha,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: "mine\n",
            actual: await File.ReadAllTextAsync(
                path: Path.Combine(path1: repository.Root, path2: "other.txt"),
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task ADetachedHeadIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateTrackingAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["switch", "--quiet", "--detach", "HEAD"],
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new FastForwardTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: FastForwardTool.DETACHED, actual: error);
    }

    [Fact]
    public async Task ABranchWithoutAnUpstreamIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new FastForwardTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: FastForwardTool.NO_UPSTREAM, actual: error);
    }

    [Fact]
    public async Task AnUpstreamOnAnotherRemoteIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["remote", "add", "fork", repository.Origin],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(arguments: ["fetch", "--quiet", "fork"], cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["branch", "--quiet", "--set-upstream-to=fork/main", "main"],
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new FastForwardTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: FastForwardTool.NOT_ORIGIN, actual: error);
    }

    // Deleted from another clone, so this repository still has the remote-tracking branch until the fetch prunes it
    [Fact]
    public async Task AnUpstreamOriginNoLongerHasIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["switch", "--quiet", "-c", "feature"],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["push", "--quiet", "--set-upstream", "origin", "feature"],
            cancellationToken: cancellationToken
        );
        string other = await repository.CloneOriginAsync(cancellationToken);
        _ = await TestGit.RunAsync(
            repository: other,
            arguments: ["push", "--quiet", "origin", "--delete", "feature"],
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new FastForwardTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: FastForwardTool.UPSTREAM_GONE, actual: error);
    }

    [Fact]
    public async Task ItDoesNotRunGitCheckoutAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateTrackingAsync(cancellationToken);
        string newSha = await BranchRepository.PushFromOtherCloneAsync(
            repository: repository,
            branch: "main",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new FastForwardTool(
                await BranchRepository.WithoutCheckoutAsync(
                    repository: repository,
                    cancellationToken: cancellationToken
                )
            ),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: newSha, actual: answer.RootElement.GetProperty("newSha").GetString());
    }

    [Theory]
    [InlineData("""{"force":true}""")]
    [InlineData("""{"rebase":true}""")]
    public async Task ParametersAreRefusedAsync(string json)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateTrackingAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new FastForwardTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Unknown parameter",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    // main tracking origin/main
    private static async ValueTask<TestRepository> CreateTrackingAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["branch", "--quiet", "--set-upstream-to=origin/main", "main"],
            cancellationToken: cancellationToken
        );

        return repository;
    }
}
