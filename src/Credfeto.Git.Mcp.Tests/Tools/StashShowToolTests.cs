using System;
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

public sealed class StashShowToolTests : TestBase
{
    [Fact]
    public async Task TheNewestEntryIsShownWithItsUntrackedFilesAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(
            relative: "README.md",
            content: "changed\nadded\n",
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(
            relative: "new.txt",
            content: "untracked text\n",
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["stash", "push", "--quiet", "--include-untracked", "--message=saved"],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await SucceedAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 0, actual: root.GetProperty("entry").GetProperty("index").GetInt32());
        Assert.Equal(expected: "saved", actual: root.GetProperty("entry").GetProperty("message").GetString());
        Assert.Equal(expected: 2, actual: root.GetProperty("fileCount").GetInt32());
        Assert.Equal(expected: 3, actual: root.GetProperty("insertions").GetInt32());
        Assert.Equal(expected: 1, actual: root.GetProperty("deletions").GetInt32());
        Assert.False(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "truncated");
        string?[] paths =
        [
            .. root.GetProperty("files")
                .EnumerateArray()
                .Select(static file => file.GetProperty("path").GetString())
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(expected: ["README.md", "new.txt"], actual: paths);

        string patchFile = root.GetProperty("patchFile").GetString() ?? string.Empty;
        Assert.Equal(expected: StashShowTool.PATCH_FILE, actual: Path.GetFileName(patchFile));
        string patch = await File.ReadAllTextAsync(path: patchFile, cancellationToken: cancellationToken);
        Assert.Contains(
            expectedSubstring: "+untracked text",
            actualString: patch,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(expectedSubstring: "+added", actualString: patch, comparisonType: StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOlderEntryIsShownByItsIndexAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await StashRepository.StashAsync(
            repository: repository,
            content: "older\n",
            message: "older change",
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(relative: "other.txt", content: "other\n", cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["stash", "push", "--quiet", "--include-untracked", "--message=newer change"],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await SucceedAsync(
            repository: repository,
            json: """{"index":1}""",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 1, actual: root.GetProperty("entry").GetProperty("index").GetInt32());
        Assert.Equal(expected: "older change", actual: root.GetProperty("entry").GetProperty("message").GetString());
        Assert.Equal(
            expected: await repository.ShaAsync(revision: "stash@{1}", cancellationToken: cancellationToken),
            actual: root.GetProperty("entry").GetProperty("sha").GetString()
        );
        JsonElement file = Assert.Single(root.GetProperty("files").EnumerateArray());
        Assert.Equal(expected: "README.md", actual: file.GetProperty("path").GetString());
    }

    [Fact]
    public async Task AnEntryThatChangesNothingHasNoPatchFileAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        // A staged change undone in the work tree is still stashed, but the entry's work tree matches HEAD
        await repository.WriteAsync(relative: "README.md", content: "staged\n", cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["add", "--", "README.md"], cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "readme\n", cancellationToken: cancellationToken);
        await repository.GitAsync(
            arguments: ["stash", "push", "--quiet", "--message=undone"],
            cancellationToken: cancellationToken
        );

        using JsonDocument answer = await SucceedAsync(
            repository: repository,
            json: "{}",
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: "undone", actual: root.GetProperty("entry").GetProperty("message").GetString());
        Assert.Equal(expected: 0, actual: root.GetProperty("fileCount").GetInt32());
        Assert.Empty(root.GetProperty("files").EnumerateArray());
        Assert.False(
            condition: root.TryGetProperty(propertyName: "patchFile", value: out _),
            userMessage: "patch file"
        );
    }

    [Fact]
    public async Task AMissingEntryIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await StashRepository.StashAsync(
            repository: repository,
            content: "changed\n",
            message: "only",
            cancellationToken: cancellationToken
        );

        string error = await ToolCalls.FailAsync(
            tool: new StashShowTool(repository.Context),
            arguments: Arguments.Parse("""{"index":1}"""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: StashSteps.NO_SUCH_ENTRY, actual: error);
    }

    [Fact]
    public async Task AnEmptyStashIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new StashShowTool(repository.Context),
            arguments: Arguments.Parse("{}"),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: StashSteps.NO_SUCH_ENTRY, actual: error);
    }

    private static ValueTask<JsonDocument> SucceedAsync(
        TestRepository repository,
        string json,
        CancellationToken cancellationToken
    )
    {
        return ToolCalls.SucceedAsync(
            tool: new StashShowTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );
    }
}
