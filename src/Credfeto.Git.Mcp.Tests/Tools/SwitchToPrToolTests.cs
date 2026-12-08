using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class SwitchToPrToolTests : TestBase
{
    [Fact]
    public async Task ThePullRequestHeadIsSwitchedToDetachedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string head = await PushPullRequestAsync(
            repository: repository,
            number: 7,
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new SwitchToPrTool(repository.Context),
            arguments: Arguments.Parse("""{"number":7}"""),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("detached").GetBoolean(), userMessage: root.ToString());
        Assert.False(
            condition: root.TryGetProperty(propertyName: "branch", value: out _),
            userMessage: "A detached HEAD has no branch"
        );
        Assert.Equal(expected: head, actual: root.GetProperty("sha").GetString());
        Assert.False(condition: root.GetProperty("created").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(
            expected: "HEAD",
            actual: await BranchRepository.CurrentBranchAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
        Assert.Equal(
            expected: head,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task TheFetchLeavesNoRefBehindAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await PushPullRequestAsync(repository: repository, number: 7, cancellationToken: cancellationToken);
        string before = await RefsAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new SwitchToPrTool(repository.Context),
            arguments: Arguments.Parse("""{"number":7}"""),
            cancellationToken: cancellationToken
        );

        Assert.True(
            condition: answer.RootElement.GetProperty("detached").GetBoolean(),
            userMessage: answer.RootElement.ToString()
        );
        Assert.Equal(
            expected: before,
            actual: await RefsAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task APullRequestOriginDoesNotHaveIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await PushPullRequestAsync(repository: repository, number: 7, cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new SwitchToPrTool(repository.Context),
            arguments: Arguments.Parse("""{"number":8}"""),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git switch_to_pr failed with exit code ",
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

    [Fact]
    public async Task LocalChangesTheSwitchWouldOverwriteAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        _ = await PushPullRequestAsync(repository: repository, number: 7, cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "other.txt", content: "mine\n", cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new SwitchToPrTool(repository.Context),
            arguments: Arguments.Parse("""{"number":7}"""),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git switch_to_pr failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: "mine\n",
            actual: await File.ReadAllTextAsync(
                path: Path.Combine(path1: repository.Root, path2: "other.txt"),
                cancellationToken: cancellationToken
            )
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
    public async Task ARepositoryWithoutOriginIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new SwitchToPrTool(repository.Context),
            arguments: Arguments.Parse("""{"number":7}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: ToolContext.NO_ORIGIN, actual: error);
    }

    [Fact]
    public async Task ItDoesNotRunGitCheckoutAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        string head = await PushPullRequestAsync(
            repository: repository,
            number: 7,
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new SwitchToPrTool(
                await BranchRepository.WithoutCheckoutAsync(
                    repository: repository,
                    cancellationToken: cancellationToken
                )
            ),
            arguments: Arguments.Parse("""{"number":7}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: head, actual: answer.RootElement.GetProperty("sha").GetString());
    }

    [Theory]
    [InlineData("""{"number":0}""")]
    [InlineData("""{"number":-1}""")]
    [InlineData("""{"number":"7"}""")]
    [InlineData("""{"number":1.5}""")]
    public async Task ANumberThatIsNotAPullRequestNumberIsRefusedAsync(string json)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new SwitchToPrTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Invalid value",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"number":7,"ref":"refs/heads/main"}""")]
    public async Task OtherArgumentsAreRefusedAsync(string json)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new SwitchToPrTool(repository.Context),
            arguments: Arguments.Parse(json),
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

    // What GitHub does for a pull request: its head commit, made elsewhere, is on origin only as refs/pull/<n>/head
    private static async ValueTask<string> PushPullRequestAsync(
        TestRepository repository,
        int number,
        CancellationToken cancellationToken
    )
    {
        string other = await repository.CloneOriginAsync(cancellationToken);
        await File.WriteAllTextAsync(
            path: Path.Combine(path1: other, path2: "other.txt"),
            contents: "other\n",
            cancellationToken: cancellationToken
        );
        await TestGit.CommitAllAsync(repository: other, message: "pull request", cancellationToken: cancellationToken);
        _ = await TestGit.RunAsync(
            repository: other,
            arguments:
            [
                "push",
                "--quiet",
                "origin",
                "HEAD:refs/pull/" + number.ToString(CultureInfo.InvariantCulture) + "/head",
            ],
            cancellationToken: cancellationToken
        );

        string sha = await TestGit.RunAsync(
            repository: other,
            arguments: ["rev-parse", "HEAD"],
            cancellationToken: cancellationToken
        );

        return sha.Trim();
    }

    private static ValueTask<string> RefsAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return TestGit.RunAsync(
            repository: repository.Root,
            arguments: ["for-each-ref", "--format=%(refname) %(objectname)"],
            cancellationToken: cancellationToken
        );
    }
}
