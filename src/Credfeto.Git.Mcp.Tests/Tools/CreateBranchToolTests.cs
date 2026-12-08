using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class CreateBranchToolTests : TestBase
{
    private const string BRANCH = "feat/14-branch-tools";

    [Fact]
    public async Task ANewBranchStartsAtOriginMainWithNoUpstreamAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAheadOfOriginAsync(cancellationToken);
        string originMain = await repository.ShaAsync(revision: "origin/main", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CreateBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: BRANCH, actual: root.GetProperty("branch").GetString());
        Assert.Equal(expected: originMain, actual: root.GetProperty("sha").GetString());
        Assert.True(condition: root.GetProperty("created").GetBoolean(), userMessage: root.ToString());
        Assert.False(
            condition: root.TryGetProperty(propertyName: "upstream", value: out _),
            userMessage: "A new branch has no upstream until it is pushed"
        );
        Assert.Equal(
            expected: BRANCH,
            actual: await BranchRepository.CurrentBranchAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
        Assert.Equal(
            expected: originMain,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task TheStartGivenIsWhereTheBranchStartsAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAheadOfOriginAsync(cancellationToken);
        string main = await repository.ShaAsync(revision: "main", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CreateBranchTool(repository.Context),
            arguments: Arguments.Parse("""{"name":"feat/14-branch-tools","start":"main"}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: main, actual: answer.RootElement.GetProperty("sha").GetString());
        Assert.False(
            condition: answer.RootElement.TryGetProperty(propertyName: "upstream", value: out _),
            userMessage: "A local start is not taken as the upstream"
        );
    }

    [Fact]
    public async Task AStartThatIsNotACommitIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new CreateBranchTool(repository.Context),
            arguments: Arguments.Parse("""{"name":"feat/14-branch-tools","start":"no-such-branch"}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: Revisions.MISSING, actual: error);
        Assert.False(
            condition: await BranchRepository.HasRefAsync(
                path: repository.Root,
                fullRef: "refs/heads/" + BRANCH,
                cancellationToken: cancellationToken
            ),
            userMessage: "No branch should have been created"
        );
    }

    [Theory]
    [InlineData("main")]
    [InlineData("master")]
    [InlineData("develop")]
    [InlineData("release/2.0")]
    public async Task AProtectedNameIsRefusedAsync(string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new CreateBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: name),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: CreateBranchTool.PROTECTED, actual: error);
    }

    [Fact]
    public async Task ANameThatExistsLocallyIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAheadOfOriginAsync(cancellationToken);
        await repository.GitAsync(arguments: ["branch", BRANCH, "main"], cancellationToken: cancellationToken);
        string before = await repository.ShaAsync(revision: BRANCH, cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new CreateBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: CreateBranchTool.EXISTS_LOCALLY, actual: error);
        Assert.Equal(
            expected: before,
            actual: await repository.ShaAsync(revision: BRANCH, cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: "main",
            actual: await BranchRepository.CurrentBranchAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
    }

    // Pushed from another clone and not fetched here, so only asking origin finds it
    [Fact]
    public async Task ANameThatExistsOnlyOnOriginIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await BranchRepository.PushFromOtherCloneAsync(
            repository: repository,
            branch: BRANCH,
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new CreateBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: CreateBranchTool.EXISTS_ON_ORIGIN, actual: error);
        Assert.False(
            condition: await BranchRepository.HasRefAsync(
                path: repository.Root,
                fullRef: "refs/heads/" + BRANCH,
                cancellationToken: cancellationToken
            ),
            userMessage: "No branch should have been created"
        );
    }

    // ls-remote matches a pattern against the end of each ref, so origin's refs/heads/x/refs/heads/<name> is listed when
    // asking for refs/heads/<name> and must not count as the branch
    [Fact]
    public async Task ABranchOnOriginThatOnlyEndsWithTheNameDoesNotCountAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["push", "--quiet", "origin", "main:refs/heads/x/refs/heads/" + BRANCH],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CreateBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: BRANCH),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: BRANCH, actual: answer.RootElement.GetProperty("branch").GetString());
    }

    [Fact]
    public async Task ARepositoryWithoutOriginIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new CreateBranchTool(repository.Context),
            arguments: Arguments.Parse("""{"name":"feat/14-branch-tools","start":"main"}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: ToolContext.NO_ORIGIN, actual: error);
    }

    [Fact]
    public async Task ItDoesNotRunGitCheckoutAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CreateBranchTool(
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
    [InlineData("-b")]
    [InlineData("--force")]
    [InlineData("a..b")]
    [InlineData("HEAD@{1}")]
    [InlineData("a b")]
    public async Task InvalidNamesAreRefusedBeforeGitRunsAsync(string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new CreateBranchTool(repository.Context),
            arguments: ToolRefusals.With(name: "name", value: name),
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
    [InlineData("""{"name":"feat/14-branch-tools","force":true}""")]
    [InlineData("""{"name":"feat/14-branch-tools","track":true}""")]
    [InlineData("""{"name":"feat/14-branch-tools","options":"-C"}""")]
    public async Task ParametersAreRefusedAsync(string json)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new CreateBranchTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Unknown parameter",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    // main has a commit origin/main does not, so a branch made from origin/main is told apart from one made from HEAD
    private static async ValueTask<TestRepository> CreateAheadOfOriginAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await BranchRepository.CommitAsync(
            repository: repository,
            name: "local.txt",
            content: "local\n",
            cancellationToken: cancellationToken
        );

        return repository;
    }
}
