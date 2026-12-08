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

public sealed class StashPopToolTests : TestBase
{
    [Fact]
    public async Task TheNewestEntryIsPoppedByDefaultAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await StashRepository.StashAsync(
            repository: repository,
            content: "older\n",
            message: "older change",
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
        Assert.Equal(expected: StashPopTool.POPPED, actual: root.GetProperty("status").GetString());
        Assert.Equal(expected: 0, actual: root.GetProperty("entry").GetProperty("index").GetInt32());
        Assert.Equal(expected: "newer change", actual: root.GetProperty("entry").GetProperty("message").GetString());
        Assert.False(
            condition: root.TryGetProperty(propertyName: "conflictedFiles", value: out _),
            userMessage: "conflicts"
        );
        Assert.Equal(
            expected: "newer\n",
            actual: await ReadReadmeAsync(repository: repository, cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: ["On main: older change"],
            actual: await StashRepository.SubjectsAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task AnOlderEntryIsPoppedByItsIndexAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await StashRepository.StashAsync(
            repository: repository,
            content: "older\n",
            message: "older change",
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
            json: """{"index":1}""",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: StashPopTool.POPPED, actual: root.GetProperty("status").GetString());
        Assert.Equal(expected: 1, actual: root.GetProperty("entry").GetProperty("index").GetInt32());
        Assert.Equal(expected: "older change", actual: root.GetProperty("entry").GetProperty("message").GetString());
        Assert.Equal(
            expected: "older\n",
            actual: await ReadReadmeAsync(repository: repository, cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: ["On main: newer change"],
            actual: await StashRepository.SubjectsAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task AConflictKeepsTheEntryAndNamesTheConflictedFilesAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateConflictingAsync(cancellationToken);

        using JsonDocument answer = await SucceedAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: StashPopTool.CONFLICT, actual: root.GetProperty("status").GetString());
        Assert.Equal(expected: "stashed change", actual: root.GetProperty("entry").GetProperty("message").GetString());
        Assert.Equal(
            expected: "README.md",
            actual: Assert.Single(root.GetProperty("conflictedFiles").EnumerateArray()).GetString()
        );
        Assert.False(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "truncated");
        Assert.NotEqual(expected: 0, actual: root.GetProperty("exitCode").GetInt32());

        string outputFile = root.GetProperty("outputFile").GetString() ?? string.Empty;
        Assert.Equal(expected: StashPopTool.OUTPUT_FILE, actual: Path.GetFileName(outputFile));
        Assert.Contains(
            expectedSubstring: "README.md",
            actualString: await File.ReadAllTextAsync(path: outputFile, cancellationToken: cancellationToken),
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: ["On main: stashed change"],
            actual: await StashRepository.SubjectsAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task ManyConflictedFilesGoToAFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        const int total = CappedList.MAXIMUM_ENTRIES + 5;
        string[] names =
        [
            .. Enumerable
                .Range(start: 0, count: total)
                .Select(static number => "f" + number.ToString("D3", CultureInfo.InvariantCulture) + ".txt"),
        ];

        await WriteAllAsync(
            repository: repository,
            names: names,
            content: "base\n",
            cancellationToken: cancellationToken
        );
        await repository.CommitAllAsync(message: "base", cancellationToken: cancellationToken);
        await WriteAllAsync(
            repository: repository,
            names: names,
            content: "stashed\n",
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["stash", "push", "--quiet", "--message=many"],
            cancellationToken: cancellationToken
        );
        await WriteAllAsync(
            repository: repository,
            names: names,
            content: "committed\n",
            cancellationToken: cancellationToken
        );
        await repository.CommitAllAsync(message: "second", cancellationToken: cancellationToken);

        using JsonDocument answer = await SucceedAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: StashPopTool.CONFLICT, actual: root.GetProperty("status").GetString());
        Assert.True(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "over the limit");
        Assert.Equal(
            expected: CappedList.MAXIMUM_ENTRIES,
            actual: root.GetProperty("conflictedFiles").GetArrayLength()
        );

        string file = root.GetProperty("fullListFile").GetString() ?? string.Empty;
        Assert.Equal(expected: StashPopTool.CONFLICTS_FILE, actual: Path.GetFileName(file));
        string[] lines = await File.ReadAllLinesAsync(path: file, cancellationToken: cancellationToken);
        string[] sorted = [.. lines.Order(StringComparer.Ordinal)];
        Assert.Equal(expected: names, actual: sorted);
        Assert.Equal(
            expected: ["On main: many"],
            actual: await StashRepository.SubjectsAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task UnmergedFilesAreRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateConflictingAsync(cancellationToken);
        using JsonDocument conflict = await SucceedAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        string error = await FailAsync(repository: repository, json: "{}", cancellationToken: cancellationToken);

        Assert.Equal(expected: StashPopTool.UNMERGED, actual: error);
        Assert.Equal(
            expected: ["On main: stashed change"],
            actual: await StashRepository.SubjectsAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task LocalChangesThePopWouldOverwriteAreAFailureThatKeepsTheEntryAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await StashRepository.StashAsync(
            repository: repository,
            content: "stashed\n",
            message: "stashed change",
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(relative: "README.md", content: "local\n", cancellationToken: cancellationToken);

        string error = await FailAsync(repository: repository, json: "{}", cancellationToken: cancellationToken);

        Assert.StartsWith(
            expectedStartString: "git " + ToolNames.STASH_POP + " failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: "local\n",
            actual: await ReadReadmeAsync(repository: repository, cancellationToken: cancellationToken)
        );
        Assert.Equal(
            expected: ["On main: stashed change"],
            actual: await StashRepository.SubjectsAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task AMissingEntryIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await StashRepository.StashAsync(
            repository: repository,
            content: "stashed\n",
            message: "only",
            cancellationToken: cancellationToken
        );

        string error = await FailAsync(
            repository: repository,
            json: """{"index":1}""",
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: StashSteps.NO_SUCH_ENTRY, actual: error);
        Assert.Equal(
            expected: ["On main: only"],
            actual: await StashRepository.SubjectsAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("10001")]
    [InlineData("1.5")]
    [InlineData("\"0\"")]
    public async Task AnIndexOutOfRangeIsRefusedAsync(string index)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await StashRepository.StashAsync(
            repository: repository,
            content: "stashed\n",
            message: "only",
            cancellationToken: cancellationToken
        );

        string error = await FailAsync(
            repository: repository,
            json: """{"index":""" + index + "}",
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: "Invalid value for index; expected a whole number from 0 to 10000", actual: error);
        Assert.Equal(
            expected: ["On main: only"],
            actual: await StashRepository.SubjectsAsync(repository: repository, cancellationToken: cancellationToken)
        );
    }

    // A stashed change to README.md, then a different change to README.md committed on top, so popping conflicts
    private static async ValueTask<TestRepository> CreateConflictingAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await StashRepository.StashAsync(
            repository: repository,
            content: "stashed\n",
            message: "stashed change",
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(
            relative: "README.md",
            content: "committed\n",
            cancellationToken: cancellationToken
        );
        await repository.CommitAllAsync(message: "second", cancellationToken: cancellationToken);

        return repository;
    }

    private static async ValueTask WriteAllAsync(
        TestRepository repository,
        string[] names,
        string content,
        CancellationToken cancellationToken
    )
    {
        foreach (string name in names)
        {
            await repository.WriteAsync(relative: name, content: content, cancellationToken: cancellationToken);
        }
    }

    private static Task<string> ReadReadmeAsync(TestRepository repository, CancellationToken cancellationToken)
    {
        return StashRepository.ReadAsync(
            repository: repository,
            relative: "README.md",
            cancellationToken: cancellationToken
        );
    }

    private static ValueTask<JsonDocument> SucceedAsync(
        TestRepository repository,
        string json,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.SucceedAsync(
            tool: new StashPopTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );
    }

    private static ValueTask<string> FailAsync(
        TestRepository repository,
        string json,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.FailAsync(
            tool: new StashPopTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );
    }
}
