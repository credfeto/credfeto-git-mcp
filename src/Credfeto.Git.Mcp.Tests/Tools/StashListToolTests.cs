using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class StashListToolTests : TestBase
{
    [Fact]
    public async Task EntriesAreListedNewestFirstAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await StashRepository.StashAsync(
            repository: repository,
            content: "older\n",
            message: "older change",
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["switch", "--quiet", "-c", "feature/x"],
            cancellationToken: cancellationToken
        );
        await StashRepository.StashAsync(
            repository: repository,
            content: "newer\n",
            message: "newer change",
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await SucceedAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 2, actual: root.GetProperty("count").GetInt32());
        Assert.False(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "truncated");

        JsonElement newer = root.GetProperty("entries")[0];
        Assert.Equal(expected: 0, actual: newer.GetProperty("index").GetInt32());
        Assert.Equal(expected: "feature/x", actual: newer.GetProperty("branch").GetString());
        Assert.Equal(expected: "newer change", actual: newer.GetProperty("message").GetString());
        Assert.Equal(
            expected: await repository.ShaAsync(revision: "stash@{0}", cancellationToken: cancellationToken),
            actual: newer.GetProperty("sha").GetString()
        );

        JsonElement older = root.GetProperty("entries")[1];
        Assert.Equal(expected: 1, actual: older.GetProperty("index").GetInt32());
        Assert.Equal(expected: "main", actual: older.GetProperty("branch").GetString());
        Assert.Equal(expected: "older change", actual: older.GetProperty("message").GetString());
        Assert.Equal(
            expected: await repository.ShaAsync(revision: "stash@{1}", cancellationToken: cancellationToken),
            actual: older.GetProperty("sha").GetString()
        );
    }

    [Fact]
    public async Task AnEntrySavedWithoutAMessageIsDescribedByItsCommitAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        string head = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "changed\n", cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["stash", "push", "--quiet"], cancellationToken: cancellationToken);

        using JsonDocument answer = await SucceedAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement entry = Assert.Single(answer.RootElement.GetProperty("entries").EnumerateArray());
        Assert.Equal(expected: "main", actual: entry.GetProperty("branch").GetString());
        Assert.Equal(expected: head[..7] + " first", actual: entry.GetProperty("message").GetString());
    }

    [Fact]
    public async Task ManyEntriesGoToAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        const int total = CappedList.MAXIMUM_ENTRIES + 5;

        foreach (int number in Enumerable.Range(start: 0, count: total))
        {
            string text = number.ToString(CultureInfo.InvariantCulture);
            await StashRepository.StashAsync(
                repository: repository,
                content: text + "\n",
                message: "change " + text,
                cancellationToken: cancellationToken
            );
        }

        using JsonDocument answer = await SucceedAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: total, actual: root.GetProperty("count").GetInt32());
        Assert.True(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "over the limit");
        Assert.Equal(expected: CappedList.MAXIMUM_ENTRIES, actual: root.GetProperty("entries").GetArrayLength());

        string file = root.GetProperty("fullListFile").GetString() ?? string.Empty;
        Assert.Equal(expected: StashListTool.FULL_LIST_FILE, actual: Path.GetFileName(file));
        string[] lines = await File.ReadAllLinesAsync(path: file, cancellationToken: cancellationToken);
        Assert.Equal(expected: total, actual: lines.Length);
        Assert.Equal(
            expected: "0\t"
                + await repository.ShaAsync(revision: "stash@{0}", cancellationToken: cancellationToken)
                + "\tmain\tchange 204",
            actual: lines[0]
        );
        Assert.Equal(
            expected: "204\t"
                + await repository.ShaAsync(revision: "stash@{204}", cancellationToken: cancellationToken)
                + "\tmain\tchange 0",
            actual: lines[^1]
        );
    }

    [Fact]
    public async Task AnEmptyStashHasNoEntriesAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        using JsonDocument answer = await SucceedAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: 0, actual: answer.RootElement.GetProperty("count").GetInt32());
        Assert.Empty(answer.RootElement.GetProperty("entries").EnumerateArray());
    }

    [Fact]
    public async Task ParametersAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new StashListTool(repository.Context),
            arguments: Arguments.Parse("""{"index":0}"""),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "Unknown parameter",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    private static ValueTask<JsonDocument> SucceedAsync(
        TestRepository repository,
        string json,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.SucceedAsync(
            tool: new StashListTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );
    }
}
