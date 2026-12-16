using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class StatusToolTests : TestBase
{
    [Fact]
    public async Task ACleanRepositoryIsCleanAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new StatusTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: "main", actual: root.GetProperty("branch").GetString());
        Assert.True(condition: root.GetProperty("clean").GetBoolean(), userMessage: "nothing changed");
        Assert.False(condition: root.GetProperty("detached").GetBoolean(), userMessage: "on a branch");
        Assert.Equal(expected: 40, actual: root.GetProperty("head").GetString()?.Length);
    }

    [Fact]
    public async Task ChangesAreListedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "staged.txt", content: "staged\n", cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["add", "--", "staged.txt"], cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "new file.txt", content: "new\n", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new StatusTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(condition: root.GetProperty("clean").GetBoolean(), userMessage: "there are changes");
        Assert.Equal(expected: 3, actual: root.GetProperty("entryCount").GetInt32());
        Assert.Equal(expected: ".M", actual: States(root: root, path: "README.md"));
        Assert.Equal(expected: "A.", actual: States(root: root, path: "staged.txt"));
        Assert.Equal(expected: "??", actual: States(root: root, path: "new file.txt"));
    }

    [Fact]
    public async Task ARenameNamesTheOriginalPathAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["mv", "--", "README.md", "RENAMED.md"],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new StatusTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement entry = Assert.Single(answer.RootElement.GetProperty("entries").EnumerateArray());
        Assert.Equal(expected: "renamed", actual: entry.GetProperty("kind").GetString());
        Assert.Equal(expected: "RENAMED.md", actual: entry.GetProperty("path").GetString());
        Assert.Equal(expected: "README.md", actual: entry.GetProperty("originalPath").GetString());
    }

    [Fact]
    public async Task AnEmptyRepositoryHasNoHeadAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateEmptyAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new StatusTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: "main", actual: answer.RootElement.GetProperty("branch").GetString());
        Assert.False(
            condition: answer.RootElement.TryGetProperty(propertyName: "head", value: out _),
            userMessage: "no commit yet"
        );
    }

    [Fact]
    public async Task ManyEntriesGoToAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        foreach (int number in Enumerable.Range(start: 0, count: CappedList.MAXIMUM_ENTRIES + 5))
        {
            await repository.WriteAsync(
                relative: "f" + number.ToString(CultureInfo.InvariantCulture) + ".txt",
                content: "x\n",
                cancellationToken: cancellationToken
            );
        }

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new StatusTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "over the limit");
        Assert.Equal(expected: CappedList.MAXIMUM_ENTRIES, actual: root.GetProperty("entries").GetArrayLength());
        string file = root.GetProperty("fullListFile").GetString() ?? string.Empty;
        string[] lines = await System.IO.File.ReadAllLinesAsync(path: file, cancellationToken: cancellationToken);
        Assert.Equal(expected: CappedList.MAXIMUM_ENTRIES + 5, actual: lines.Length);
    }

    [Fact]
    public async Task AnyParameterIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new StatusTool(repository.Context),
            arguments: Arguments.Parse("""{"path":"../other"}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: "Unknown parameter; this tool takes: include_ignored", actual: error);
    }

    [Theory]
    [InlineData("""{"include_ignored":"true"}""")]
    [InlineData("""{"include_ignored":1}""")]
    [InlineData("""{"include_ignored":"--output=/tmp/x"}""")]
    public async Task ABadIncludeIgnoredIsRefusedAsync(string json)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new StatusTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: "Invalid value for include_ignored; expected true or false", actual: error);
    }

    [Fact]
    public async Task IgnoredFilesAreOnlyListedWhenAskedForAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await RepositoryIgnoringLogsAsync(cancellationToken);
        await repository.WriteAsync(relative: "debug.log", content: "x\n", cancellationToken: cancellationToken);

        using JsonDocument plain = await StatusAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );
        using JsonDocument withIgnored = await StatusAsync(
            repository: repository,
            json: """{"include_ignored":true}""",
            cancellationToken: cancellationToken
        );

        Assert.True(
            condition: plain.RootElement.GetProperty("clean").GetBoolean(),
            userMessage: "ignored files do not count"
        );
        Assert.False(
            condition: plain.RootElement.TryGetProperty(propertyName: "ignored", value: out _),
            userMessage: "not asked for"
        );
        JsonElement root = withIgnored.RootElement;
        Assert.True(condition: root.GetProperty("clean").GetBoolean(), userMessage: "ignored files still do not count");
        Assert.Equal(expected: 0, actual: root.GetProperty("entryCount").GetInt32());
        Assert.Equal(expected: 1, actual: root.GetProperty("ignoredCount").GetInt32());
        Assert.Equal(
            expected: "debug.log",
            actual: Assert.Single(root.GetProperty("ignored").EnumerateArray()).GetString()
        );
        Assert.False(condition: root.GetProperty("ignoredTruncated").GetBoolean(), userMessage: "under the limit");
    }

    [Fact]
    public async Task ManyIgnoredFilesGoToAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await RepositoryIgnoringLogsAsync(cancellationToken);

        foreach (int number in Enumerable.Range(start: 0, count: CappedList.MAXIMUM_ENTRIES + 5))
        {
            await repository.WriteAsync(
                relative: "f" + number.ToString(CultureInfo.InvariantCulture) + ".log",
                content: "x\n",
                cancellationToken: cancellationToken
            );
        }

        using JsonDocument answer = await StatusAsync(
            repository: repository,
            json: """{"include_ignored":true}""",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("ignoredTruncated").GetBoolean(), userMessage: "over the limit");
        Assert.Equal(expected: CappedList.MAXIMUM_ENTRIES + 5, actual: root.GetProperty("ignoredCount").GetInt32());
        Assert.Equal(expected: CappedList.MAXIMUM_ENTRIES, actual: root.GetProperty("ignored").GetArrayLength());
        string file = root.GetProperty("ignoredListFile").GetString() ?? string.Empty;
        string[] lines = await System.IO.File.ReadAllLinesAsync(path: file, cancellationToken: cancellationToken);
        Assert.Equal(expected: CappedList.MAXIMUM_ENTRIES + 5, actual: lines.Length);
    }

    [Fact]
    public async Task NothingInProgressIsLeftOutAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        using JsonDocument answer = await StatusAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        Assert.False(
            condition: answer.RootElement.TryGetProperty(propertyName: "inProgress", value: out _),
            userMessage: "no rebase or merge"
        );
    }

    [Fact]
    public async Task AMergeInProgressIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.GitAsync(
            arguments: ["switch", "--quiet", "-c", "feature"],
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(relative: "a.txt", content: "a\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "feature", cancellationToken: cancellationToken);
        string feature = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["switch", "--quiet", "main"], cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["merge", "--quiet", "--no-ff", "--no-commit", "feature"],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await StatusAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement inProgress = answer.RootElement.GetProperty("inProgress");
        Assert.Equal(expected: "merge", actual: inProgress.GetProperty("kind").GetString());
        Assert.Equal(expected: feature, actual: inProgress.GetProperty("mergeHead").GetString());
    }

    [Fact]
    public async Task ARebaseInProgressIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "a.txt", content: "a\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "second", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "b.txt", content: "b\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "third", cancellationToken: cancellationToken);
        string onto = await repository.ShaAsync(revision: "HEAD~2", cancellationToken: cancellationToken);
        // git runs with its sequence editor turned off, so a failing exec after each pick is what stops the rebase: the
        // plan is pick, exec, pick, exec, and it stops at the first exec
        _ = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            repository
                .GitAsync(
                    arguments: ["rebase", "--quiet", "--exec", "false", "HEAD~2"],
                    cancellationToken: cancellationToken
                )
                .AsTask()
        );

        using JsonDocument answer = await StatusAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement inProgress = answer.RootElement.GetProperty("inProgress");
        Assert.Equal(expected: "rebase", actual: inProgress.GetProperty("kind").GetString());
        Assert.Equal(expected: 2, actual: inProgress.GetProperty("step").GetInt32());
        Assert.Equal(expected: 4, actual: inProgress.GetProperty("total").GetInt32());
        Assert.Equal(expected: onto, actual: inProgress.GetProperty("onto").GetString());
        Assert.Equal(expected: "main", actual: inProgress.GetProperty("branch").GetString());

        // Stopping at an exec is not stopping while applying a commit, so there is no replayed commit to report
        Assert.False(condition: inProgress.TryGetProperty("replaying", out _), userMessage: inProgress.ToString());
    }

    [Fact]
    public async Task ARebaseStoppedOnAConflictReportsTheReplayedCommitAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await RebaseRepository.CreateConflictingAsync(cancellationToken);
        await RebaseRepository.StartConflictAsync(repository: repository, cancellationToken: cancellationToken);

        using JsonDocument answer = await StatusAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement inProgress = answer.RootElement.GetProperty("inProgress");
        Assert.Equal(expected: "rebase", actual: inProgress.GetProperty("kind").GetString());

        // The branch ref still points at the original tip mid-rebase, so the second of its three commits is its parent
        Assert.Equal(
            expected: await repository.ShaAsync(
                revision: RebaseRepository.BRANCH + "~1",
                cancellationToken: cancellationToken
            ),
            actual: inProgress.GetProperty("replaying").GetString()
        );
    }

    private static async ValueTask<TestRepository> RepositoryIgnoringLogsAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: ".gitignore", content: "*.log\n", cancellationToken: cancellationToken);
        await repository.CommitAllAsync(message: "ignore logs", cancellationToken: cancellationToken);

        return repository;
    }

    private static ValueTask<JsonDocument> StatusAsync(
        TestRepository repository,
        string json,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.SucceedAsync(
            tool: new StatusTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );
    }

    private static string States(JsonElement root, string path)
    {
        JsonElement entry = root.GetProperty("entries")
            .EnumerateArray()
            .Single(item => StringComparer.Ordinal.Equals(x: item.GetProperty("path").GetString(), y: path));

        return entry.GetProperty("index").GetString() + entry.GetProperty("workTree").GetString();
    }
}
