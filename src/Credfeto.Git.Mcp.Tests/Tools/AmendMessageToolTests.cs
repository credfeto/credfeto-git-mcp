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

public sealed class AmendMessageToolTests : TestBase
{
    [Fact]
    public async Task OnlyTheMessageOfHeadIsReplacedAsync()
    {
        const string message = "fix: better words\n\nA body with `ticks` and \"quotes\".\n";
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "wip", cancellationToken: cancellationToken);
        string parent = await repository.ShaAsync(revision: "HEAD~1", cancellationToken: cancellationToken);
        string tree = await repository.ShaAsync(revision: "HEAD^{tree}", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "unstaged.txt", content: "u\n", cancellationToken: cancellationToken);
        RecordingProgress progress = new();

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new AmendMessageTool(repository.Context),
            arguments: Arguments.WithMessage(message),
            progress: progress,
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("committed").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(
            expected: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken),
            actual: root.GetProperty("sha").GetString()
        );
        Assert.Equal(expected: ["new.txt"], actual: CommitRepository.Strings(root.GetProperty("files")));
        Assert.Equal(
            expected: message,
            actual: await CommitRepository.HeadMessageAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
        Assert.Equal(
            expected: tree,
            actual: await repository.ShaAsync(revision: "HEAD^{tree}", cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: parent,
            actual: await repository.ShaAsync(revision: "HEAD~1", cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: "G",
            actual: await CommitRepository.HeadSignatureAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
        Assert.Equal(expected: ["git amend_message is running the hooks"], actual: progress.Messages);
        Assert.True(
            condition: File.Exists(Path.Combine(path1: repository.Root, path2: "unstaged.txt")),
            userMessage: "The untracked file was touched"
        );
    }

    [Fact]
    public async Task AFailingHookLeavesHeadAsItWasAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "wip", cancellationToken: cancellationToken);
        string head = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "commit-msg",
            script: "echo 'bad message' >&2\nexit 1\n",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new AmendMessageTool(repository.Context),
            arguments: Arguments.WithMessage("fix: refused\n"),
            progress: new RecordingProgress(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(condition: root.GetProperty("committed").GetBoolean(), userMessage: root.ToString());
        Assert.Contains(
            expectedSubstring: "bad message",
            actualString: await File.ReadAllTextAsync(
                path: root.GetProperty("outputFile").GetString() ?? string.Empty,
                cancellationToken: cancellationToken
            ),
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: head,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task AHookPastTheTimeoutIsStoppedAndLeavesHeadAsItWasAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "wip", cancellationToken: cancellationToken);
        string head = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "commit-msg",
            script: CommitRepository.SLOW_HOOK,
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new AmendMessageTool(repository.ContextWithCommitTimeout(CommitRepository.ShortCommitTimeout)),
            arguments: Arguments.WithMessage("fix: too slow\n"),
            progress: new RecordingProgress(),
            cancellationToken: cancellationToken
        );

        await CommitRepository.AssertTimedOutAsync(root: answer.RootElement, cancellationToken: cancellationToken);
        Assert.Equal(
            expected: head,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task APushedHeadIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateWithOriginAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["switch", "--quiet", "-c", CommitRepository.BRANCH],
            cancellationToken: cancellationToken
        );
        await CommitRepository.ConfigureAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: CommitPreconditions.PUSHED, actual: error);
    }

    [Fact]
    public async Task StagedChangesAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: CommitPreconditions.STAGED_CHANGES, actual: error);
    }

    [Fact]
    public async Task NoCommitIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateEmptyAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["symbolic-ref", "HEAD", "refs/heads/" + CommitRepository.BRANCH],
            cancellationToken: cancellationToken
        );
        await CommitRepository.ConfigureAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: CommitPreconditions.NO_HEAD, actual: error);
    }

    [Fact]
    public async Task AProtectedBranchIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "main"], cancellationToken: cancellationToken);

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: CommitPreconditions.PROTECTED_BRANCH, actual: error);
    }

    [Fact]
    public async Task ACallWithoutAProgressTokenIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new AmendMessageTool(repository.Context),
            arguments: Arguments.WithMessage("fix: no token\n"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: HookedCommitTool.PROGRESS_TOKEN_REQUIRED, actual: error);
    }

    private static ValueTask<string> RefusedAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return ToolCalls.FailAsync(
            tool: new AmendMessageTool(repository.Context),
            arguments: Arguments.WithMessage("fix: refused\n"),
            progress: new RecordingProgress(),
            cancellationToken: cancellationToken
        );
    }
}
