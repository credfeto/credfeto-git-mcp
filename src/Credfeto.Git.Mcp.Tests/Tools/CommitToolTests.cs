using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Configuration;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class CommitToolTests : TestBase
{
    private static readonly TimeSpan ShortInterval = TimeSpan.FromMilliseconds(100);

    [Fact]
    public async Task TheStagedChangesAreCommittedSignedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);
        RecordingProgress progress = new();

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CommitTool(repository.Context),
            arguments: Message("feat: add new\n"),
            progress: progress,
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("committed").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(
            expected: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken),
            actual: root.GetProperty("sha").GetString()
        );
        Assert.Equal(expected: 1, actual: root.GetProperty("fileCount").GetInt32());
        Assert.Equal(expected: ["new.txt"], actual: CommitRepository.Strings(root.GetProperty("files")));
        Assert.False(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "One file fits inline");
        Assert.Equal(expected: 0, actual: root.GetProperty("hookChangedFiles").GetArrayLength());
        Assert.Equal(
            expected: "G",
            actual: await CommitRepository.HeadSignatureAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
        Assert.Equal(expected: ["git commit is running the hooks"], actual: progress.Messages);
        Assert.Empty(Directory.GetFiles(path: repository.OutputDirectory, searchPattern: "commit-message-*"));
    }

    [Fact]
    public async Task ACommitOfMoreFilesThanFitInlineListsThemAllInAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);

        // Zero-padded so git's path order is the order they are written in
        IReadOnlyList<string> paths =
        [
            .. Enumerable
                .Range(start: 0, count: CappedList.MAXIMUM_ENTRIES + 1)
                .Select(static index =>
                    "many/f" + index.ToString(format: "D3", provider: CultureInfo.InvariantCulture) + ".txt"
                ),
        ];

        foreach (string path in paths)
        {
            await repository.WriteAsync(relative: path, content: "m\n", cancellationToken: cancellationToken);
        }

        await repository.GitAsync(arguments: ["add", "many"], cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CommitTool(repository.Context),
            arguments: Message("feat: add many\n"),
            progress: new RecordingProgress(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        IReadOnlyList<string> inline = [.. paths.Take(CappedList.MAXIMUM_ENTRIES)];
        Assert.True(condition: root.GetProperty("committed").GetBoolean(), userMessage: root.ToString());
        Assert.Equal(expected: paths.Count, actual: root.GetProperty("fileCount").GetInt32());
        Assert.True(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "The list is over the cap");
        Assert.Equal(expected: inline, actual: CommitRepository.Strings(root.GetProperty("files")));
        Assert.Equal(
            expected: string.Concat(paths.Select(static path => path + "\n")),
            actual: await File.ReadAllTextAsync(
                path: root.GetProperty("fullListFile").GetString() ?? string.Empty,
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task TheMessageIsKeptExactlyAsync()
    {
        const string message =
            "fix: \"quoted\" `ticked` $(echo no) 'single'\n\n--not-an-option\n\n# not a comment\n  indented line\n\nlast paragraph\n";
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CommitTool(repository.Context),
            arguments: Message(message),
            progress: new RecordingProgress(),
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: message,
            actual: await CommitRepository.HeadMessageAsync(
                repository: repository,
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task TheHooksRunAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "pre-commit",
            script: "echo ran > .git/pre-commit-ran\n",
            cancellationToken: cancellationToken
        );
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "commit-msg",
            script: "cp \"$1\" .git/commit-msg-seen\n",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CommitTool(repository.Context),
            arguments: Message("feat: hooked\n"),
            progress: new RecordingProgress(),
            cancellationToken: cancellationToken
        );

        Assert.True(
            condition: File.Exists(CommitRepository.GitPath(repository: repository, name: "pre-commit-ran")),
            userMessage: "pre-commit did not run"
        );
        Assert.Equal(
            expected: "feat: hooked\n",
            actual: await File.ReadAllTextAsync(
                path: CommitRepository.GitPath(repository: repository, name: "commit-msg-seen"),
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task HooksRunWithAUtf8LocaleAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);

        // The check ansible-lint makes: with LC_ALL=C the locale has no encoding at all
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "pre-commit",
            script: "python3 -c \"import locale, sys; locale.setlocale(locale.LC_ALL, ''); "
                + "encoding = locale.getlocale()[1] or ''; "
                + "print('locale encoding: ' + encoding, file=sys.stderr); "
                + "sys.exit(0 if encoding.upper().replace('-', '') == 'UTF8' else 1)\"\n",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CommitTool(repository.Context),
            arguments: Message("feat: utf-8 hook\n"),
            progress: new RecordingProgress(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("committed").GetBoolean(), userMessage: root.ToString());
    }

    [Fact]
    public async Task AFailingHookCommitsNothingAndReportsItsOutputAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);
        string head = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "pre-commit",
            script: "echo 'the build failed' >&2\nexit 3\n",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CommitTool(repository.Context),
            arguments: Message("feat: refused\n"),
            progress: new RecordingProgress(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(condition: root.GetProperty("committed").GetBoolean(), userMessage: root.ToString());
        Assert.NotEqual(expected: 0, actual: root.GetProperty("exitCode").GetInt32());
        Assert.False(condition: root.TryGetProperty(propertyName: "sha", value: out _), userMessage: "A sha was given");
        Assert.False(
            condition: root.TryGetProperty(propertyName: "timedOut", value: out _),
            userMessage: "A refusal was reported as a timeout"
        );
        Assert.False(
            condition: root.TryGetProperty(propertyName: "elapsedSeconds", value: out _),
            userMessage: "A refusal gave an elapsed time"
        );
        string output = await File.ReadAllTextAsync(
            path: root.GetProperty("outputFile").GetString() ?? string.Empty,
            cancellationToken: cancellationToken
        );
        Assert.Contains(
            expectedSubstring: "the build failed",
            actualString: output,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: head,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: "A  new.txt\n",
            actual: await TestGit.RunAsync(
                repository: repository.Root,
                arguments: ["status", "--porcelain"],
                cancellationToken: cancellationToken
            )
        );
    }

    [Fact]
    public async Task AHookPastTheTimeoutIsStoppedAndItsOutputSoFarReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);
        string head = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "pre-commit",
            script: CommitRepository.SLOW_HOOK,
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CommitTool(repository.ContextWithCommitTimeout(CommitRepository.ShortCommitTimeout)),
            arguments: Message("feat: too slow\n"),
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
    public async Task FilesAHookChangesAreListedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "pre-commit",
            script: "echo formatted >> README.md\n",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CommitTool(repository.Context),
            arguments: Message("feat: formatted\n"),
            progress: new RecordingProgress(),
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: ["README.md"],
            actual: CommitRepository.Strings(answer.RootElement.GetProperty("hookChangedFiles"))
        );
    }

    [Fact]
    public async Task ProgressIsSentWhileASlowHookRunsAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "pre-commit",
            script: "sleep 2\n",
            cancellationToken: cancellationToken
        );
        RecordingProgress progress = new();

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new CommitTool(context: repository.Context, progressInterval: ShortInterval),
            arguments: Message("feat: slow\n"),
            progress: progress,
            cancellationToken: cancellationToken
        );

        Assert.True(condition: answer.RootElement.GetProperty("committed").GetBoolean(), userMessage: "Not committed");
        IReadOnlyList<string> messages = progress.Messages;
        Assert.True(
            condition: messages.Count > 2,
            userMessage: "Only " + messages.Count.ToString(CultureInfo.InvariantCulture) + " progress messages"
        );
        Assert.All(collection: messages.Skip(1), action: static message =>
            Assert.StartsWith(
                expectedStartString: "git commit is still running the hooks after ",
                actualString: message,
                comparisonType: StringComparison.Ordinal
            )
        );
    }

    [Fact]
    public async Task AFailedProgressNotificationStopsGitAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);
        string head = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        await CommitRepository.WriteHookAsync(
            repository: repository,
            name: "pre-commit",
            script: "sleep 30\n",
            cancellationToken: cancellationToken
        );

        _ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await new CommitTool(context: repository.Context, progressInterval: ShortInterval).CallAsync(
                arguments: Message("feat: abandoned\n"),
                progress: new RecordingProgress(allowed: 1),
                cancellationToken: cancellationToken
            )
        );

        Assert.Equal(
            expected: head,
            actual: await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ACallWithoutAProgressTokenIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new CommitTool(repository.Context),
            arguments: Message("feat: no token\n"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: HookedCommitTool.PROGRESS_TOKEN_REQUIRED, actual: error);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \n\t")]
    public async Task AnEmptyMessageIsRefusedAsync(string message)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await RefusedAsync(
            repository: repository,
            message: message,
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: HookedCommitTool.EMPTY_MESSAGE, actual: error);
    }

    [Fact]
    public async Task NothingStagedIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: CommitPreconditions.NOTHING_STAGED, actual: error);
    }

    [Theory]
    [InlineData("main")]
    [InlineData("master")]
    [InlineData("develop")]
    [InlineData("release/1.0")]
    public async Task AProtectedBranchIsRefusedAsync(string branch)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "-C", branch], cancellationToken: cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: CommitPreconditions.PROTECTED_BRANCH, actual: error);
    }

    [Theory]
    [InlineData("mainline")]
    [InlineData("releases")]
    [InlineData("feature/release/1.0")]
    public static void ABranchOnlyLikeAProtectedOneIsNotProtected(string branch)
    {
        Assert.False(condition: CommitPreconditions.IsProtectedBranch(branch), userMessage: branch);
    }

    [Fact]
    public async Task ADetachedHeadIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "--detach"], cancellationToken: cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: CommitPreconditions.DETACHED, actual: error);
    }

    [Fact]
    public async Task AMergeInProgressIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["switch", "--quiet", "-c", "other"],
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(relative: "other.txt", content: "o\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "other", cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["switch", "--quiet", CommitRepository.BRANCH],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["merge", "--quiet", "--no-commit", "--no-ff", "other"],
            cancellationToken: cancellationToken
        );

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: CommitPreconditions.OPERATION_IN_PROGRESS, actual: error);
    }

    [Fact]
    public async Task ARebaseInProgressIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);
        _ = Directory.CreateDirectory(CommitRepository.GitPath(repository: repository, name: "rebase-merge"));

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: CommitPreconditions.OPERATION_IN_PROGRESS, actual: error);
    }

    [Fact]
    public async Task UnmergedEntriesAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["switch", "--quiet", "-c", "other"],
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(relative: "README.md", content: "other\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "other", cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["switch", "--quiet", CommitRepository.BRANCH],
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(relative: "README.md", content: "mine\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "mine", cancellationToken: cancellationToken);
        _ = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await repository.GitAsync(arguments: ["merge", "--quiet", "other"], cancellationToken: cancellationToken)
        );

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: CommitPreconditions.UNMERGED, actual: error);
    }

    [Theory]
    [InlineData("user.name")]
    [InlineData("user.email")]
    [InlineData("user.signingkey")]
    public async Task AMissingIdentityIsRefusedAsync(string key)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CommitRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["config", "--local", "--unset", key],
            cancellationToken: cancellationToken
        );
        await CommitRepository.StageAsync(repository: repository, cancellationToken: cancellationToken);

        string error = await RefusedAsync(repository: repository, cancellationToken: cancellationToken);

        Assert.Equal(expected: CommitPreconditions.NO_IDENTITY, actual: error);
    }

    [Fact]
    public void TheMessageIsTheOnlyArgument()
    {
        using TemporaryDirectory directory = new();
        CommitTool tool = new(
            new(
                repositoryRoot: directory.Path,
                git: null,
                output: new(directory.Combine("output")),
                commitTimeout: GitMcpEnvironment.MaximumCommitTimeout
            )
        );

        JsonElement schema = tool.ProtocolTool.InputSchema;
        IReadOnlyList<string> properties =
        [
            .. schema.GetProperty("properties").EnumerateObject().Select(static property => property.Name),
        ];
        Assert.Equal(expected: ["message"], actual: properties);
        Assert.Equal(
            expected: "message",
            actual: Assert.Single(schema.GetProperty("required").EnumerateArray()).GetString()
        );
    }

    private static ValueTask<string> RefusedAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return RefusedAsync(repository: repository, message: "feat: refused\n", cancellationToken: cancellationToken);
    }

    private static ValueTask<string> RefusedAsync(
        TestRepository repository,
        string message,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.FailAsync(
            tool: new CommitTool(repository.Context),
            arguments: Message(message),
            progress: new RecordingProgress(),
            cancellationToken: cancellationToken
        );
    }

    private static Dictionary<string, JsonElement> Message(string message)
    {
        return Arguments.WithMessage(message);
    }
}
