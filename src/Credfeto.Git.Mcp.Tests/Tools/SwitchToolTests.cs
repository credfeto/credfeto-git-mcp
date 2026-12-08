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

public sealed class SwitchToolTests : TestBase
{
    private const string BRANCH = "feature";

    [Fact]
    public async Task AnExistingLocalBranchIsSwitchedToAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateWithLocalBranchAsync(cancellationToken);
        string feature = await repository.ShaAsync(revision: BRANCH, cancellationToken: cancellationToken);

        using JsonDocument answer = await SwitchAsync(
            tool: new SwitchTool(repository.Context),
            branch: BRANCH,
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: BRANCH, actual: root.GetProperty("branch").GetString());
        Assert.False(condition: root.GetProperty("detached").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(expected: feature, actual: root.GetProperty("sha").GetString());
        Assert.False(condition: root.GetProperty("created").GetBoolean(), userMessage: root.ToString());
        Assert.False(
            condition: root.TryGetProperty(propertyName: "upstream", value: out _),
            userMessage: "The local branch has no upstream"
        );
        Assert.Equal(
            expected: BRANCH,
            actual: await BranchRepository.CurrentBranchAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task AnUpstreamThatIsNotARemoteBranchIsReportedInFullAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateWithLocalBranchAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["branch", "--quiet", "--set-upstream-to=main", BRANCH],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await SwitchAsync(
            tool: new SwitchTool(repository.Context),
            branch: BRANCH,
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: "refs/heads/main", actual: answer.RootElement.GetProperty("upstream").GetString());
    }

    [Fact]
    public async Task LocalChangesTheSwitchDoesNotTouchAreKeptAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateWithLocalBranchAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);

        using JsonDocument answer = await SwitchAsync(
            tool: new SwitchTool(repository.Context),
            branch: BRANCH,
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: BRANCH, actual: answer.RootElement.GetProperty("branch").GetString());
        Assert.Equal(
            expected: "changed\n",
            actual: await File.ReadAllTextAsync(
                path: Path.Combine(path1: repository.Root, path2: "README.md"),
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task LocalChangesTheSwitchWouldOverwriteAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateWithLocalBranchAsync(cancellationToken);
        string main = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "feature.txt", content: "mine\n", cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new SwitchTool(repository.Context),
            arguments: ToolRefusals.With(name: "branch", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git switch failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "switch-error.txt",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: "mine\n",
            actual: await File.ReadAllTextAsync(
                path: Path.Combine(path1: repository.Root, path2: "feature.txt"),
                cancellationToken: cancellationToken
            )
        );
        Assert.Equal(
            expected: main,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: "main",
            actual: await BranchRepository.CurrentBranchAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task OnlyOriginsBranchCreatesALocalBranchThatTracksItAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string pushed = await BranchRepository.PushFromOtherCloneAsync(
            repository: repository,
            branch: BRANCH,
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(arguments: ["fetch", "--quiet", "origin"], cancellationToken: cancellationToken);

        using JsonDocument answer = await SwitchAsync(
            tool: new SwitchTool(repository.Context),
            branch: BRANCH,
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: BRANCH, actual: root.GetProperty("branch").GetString());
        Assert.Equal(expected: pushed, actual: root.GetProperty("sha").GetString());
        Assert.True(condition: root.GetProperty("created").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(expected: "origin/" + BRANCH, actual: root.GetProperty("upstream").GetString());
        Assert.Equal(
            expected: "refs/remotes/origin/" + BRANCH,
            actual: await UpstreamAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    // git resolves origin/<branch> to refs/heads/origin/<branch> before refs/remotes/origin/<branch>
    [Fact]
    public async Task ALocalBranchNamedLikeOriginsDoesNotStandInForItAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string pushed = await BranchRepository.PushFromOtherCloneAsync(
            repository: repository,
            branch: BRANCH,
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(arguments: ["fetch", "--quiet", "origin"], cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["branch", "origin/" + BRANCH, "main"],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await SwitchAsync(
            tool: new SwitchTool(repository.Context),
            branch: BRANCH,
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: pushed, actual: answer.RootElement.GetProperty("sha").GetString());
        Assert.Equal(
            expected: "refs/remotes/origin/" + BRANCH,
            actual: await UpstreamAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ABranchThatIsNowhereIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new SwitchTool(repository.Context),
            arguments: ToolRefusals.With(name: "branch", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: SwitchTool.NOT_FOUND, actual: error);
        Assert.Equal(
            expected: "main",
            actual: await BranchRepository.CurrentBranchAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task NeitherSwitchRunsGitCheckoutAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateWithLocalBranchAsync(cancellationToken);
        _ = await BranchRepository.PushFromOtherCloneAsync(
            repository: repository,
            branch: "remote-only",
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(arguments: ["fetch", "--quiet", "origin"], cancellationToken: cancellationToken);
        SwitchTool tool = new(
            await BranchRepository.WithoutCheckoutAsync(repository: repository, cancellationToken: cancellationToken)
        );

        using JsonDocument local = await SwitchAsync(tool: tool, branch: BRANCH, cancellationToken: cancellationToken);
        using JsonDocument tracking = await SwitchAsync(
            tool: tool,
            branch: "remote-only",
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: BRANCH, actual: local.RootElement.GetProperty("branch").GetString());
        Assert.True(
            condition: tracking.RootElement.GetProperty("created").GetBoolean(),
            userMessage: tracking.RootElement.ToString()
        );
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("--force")]
    [InlineData("--detach")]
    [InlineData("main..feature")]
    [InlineData("HEAD@{1}")]
    [InlineData("feature~1")]
    [InlineData("a b")]
    public async Task InvalidBranchNamesAreRefusedBeforeGitRunsAsync(string branch)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateWithLocalBranchAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new SwitchTool(repository.Context),
            arguments: ToolRefusals.With(name: "branch", value: branch),
            cancellationToken: cancellationToken
        );

        Assert.DoesNotContain(
            expectedSubstring: "exit code",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: "main",
            actual: await BranchRepository.CurrentBranchAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
    }

    [Theory]
    [InlineData("""{"branch":"feature","force":true}""")]
    [InlineData("""{"branch":"feature","discard_changes":true}""")]
    [InlineData("""{"branch":"feature","start":"main"}""")]
    [InlineData("""{"branch":"feature","options":"--detach"}""")]
    public async Task ParametersAreRefusedAsync(string json)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateWithLocalBranchAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new SwitchTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Unknown parameter",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: "main",
            actual: await BranchRepository.CurrentBranchAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
    }

    // main checked out, with a local feature branch one commit ahead that adds feature.txt
    private static async ValueTask<TestRepository> CreateWithLocalBranchAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "-c", BRANCH], cancellationToken: cancellationToken);
        _ = await BranchRepository.CommitAsync(
            repository: repository,
            name: "feature.txt",
            content: "feature\n",
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(arguments: ["switch", "--quiet", "main"], cancellationToken: cancellationToken);

        return repository;
    }

    private static ValueTask<JsonDocument> SwitchAsync(
        SwitchTool tool,
        string branch,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.SucceedAsync(
            tool: tool,
            arguments: ToolRefusals.With(name: "branch", value: branch),
            cancellationToken: cancellationToken
        );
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
