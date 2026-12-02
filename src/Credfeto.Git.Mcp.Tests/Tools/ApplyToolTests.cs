using System;
using System.Collections.Generic;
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

public sealed class ApplyToolTests : TestBase
{
    private const string CHANGE_README = """
        diff --git a/README.md b/README.md
        --- a/README.md
        +++ b/README.md
        @@ -1 +1 @@
        -readme
        +patched

        """;

    private const string RENAME_README = """
        diff --git a/README.md b/NOTES.md
        similarity index 100%
        rename from README.md
        rename to NOTES.md

        """;

    private const string OUTSIDE = """
        diff --git a/../x.txt b/../x.txt
        new file mode 100644
        --- /dev/null
        +++ b/../x.txt
        @@ -0,0 +1 @@
        +x

        """;

    private const string GIT_FOLDER = """
        diff --git a/.git/hooks/pre-commit b/.git/hooks/pre-commit
        new file mode 100644
        --- /dev/null
        +++ b/.git/hooks/pre-commit
        @@ -0,0 +1 @@
        +x

        """;

    private const string RENAME_FROM_GIT_FOLDER = """
        diff --git a/.git/config b/config.txt
        similarity index 100%
        rename from .git/config
        rename to config.txt

        """;

    private const string DELETE_IN_GIT_FOLDER = """
        diff --git a/.git/HEAD b/.git/HEAD
        deleted file mode 100644
        --- a/.git/HEAD
        +++ /dev/null
        @@ -1 +0,0 @@
        -ref: refs/heads/main

        """;

    [Fact]
    public async Task CheckReportsAPatchThatAppliesAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new ApplyTool(repository.Context),
            arguments: Patch(patch: CHANGE_README, more: ""","check":true"""),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("checkOnly").GetBoolean(), userMessage: "Only checked");
        Assert.True(condition: root.GetProperty("applies").GetBoolean(), userMessage: "The patch applies");
        Assert.Equal(expected: ["README.md"], actual: Files(root));
        Assert.False(condition: HasValue(root: root, name: "errorFile"), userMessage: "No error");
        Assert.False(condition: HasValue(root: root, name: "result"), userMessage: "Nothing was applied");
        Assert.Equal(
            expected: "readme\n",
            actual: await ReadAsync(repository: repository, relative: "README.md", cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task CheckReportsAPatchThatDoesNotApplyAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "other\n", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new ApplyTool(repository.Context),
            arguments: Patch(patch: CHANGE_README, more: ""","check":true"""),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(condition: root.GetProperty("applies").GetBoolean(), userMessage: "The patch does not apply");
        string errorFile = root.GetProperty("errorFile").GetString() ?? string.Empty;
        string reason = await File.ReadAllTextAsync(path: errorFile, cancellationToken: cancellationToken);
        Assert.Contains(expectedSubstring: "README.md", actualString: reason, comparisonType: StringComparison.Ordinal);
        Assert.Equal(
            expected: "other\n",
            actual: await ReadAsync(repository: repository, relative: "README.md", cancellationToken: cancellationToken)
        );
    }

    [Fact]
    public async Task APatchIsAppliedToTheWorkTreeAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new ApplyTool(repository.Context),
            arguments: Patch(patch: CHANGE_README, more: ""),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("applies").GetBoolean(), userMessage: "The patch applied");
        Assert.False(condition: root.GetProperty("index").GetBoolean(), userMessage: "Not to the index");
        Assert.Equal(expected: ["README.md"], actual: Files(root));
        Assert.Equal(expected: ["README.md: clean -> .M"], actual: StagingAnswers.Changes(root.GetProperty("result")));
        Assert.Equal(
            expected: "patched\n",
            actual: await ReadAsync(repository: repository, relative: "README.md", cancellationToken: cancellationToken)
        );
        Assert.Empty(Directory.GetFiles(path: repository.OutputDirectory, searchPattern: "*.patch"));
    }

    [Fact]
    public async Task IndexStagesThePatchAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new ApplyTool(repository.Context),
            arguments: Patch(patch: CHANGE_README, more: ""","index":true"""),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.True(condition: root.GetProperty("index").GetBoolean(), userMessage: "To the index");
        Assert.Equal(expected: ["README.md: clean -> M."], actual: StagingAnswers.Changes(root.GetProperty("result")));
    }

    [Fact]
    public async Task ARenameNamesBothPathsAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new ApplyTool(repository.Context),
            arguments: Patch(patch: RENAME_README, more: ""","index":true"""),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: ["NOTES.md", "README.md"], actual: Files(root));
        Assert.Equal(
            expected: ["NOTES.md: clean -> A.", "README.md: clean -> D."],
            actual: StagingAnswers.Changes(root.GetProperty("result"))
        );
    }

    [Fact]
    public async Task APatchThatDoesNotApplyChangesNothingAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(relative: "README.md", content: "other\n", cancellationToken: cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new ApplyTool(repository.Context),
            arguments: Patch(patch: CHANGE_README, more: ""),
            cancellationToken: cancellationToken
        );

        AssertApplyFailed(error);
        Assert.Equal(
            expected: "other\n",
            actual: await ReadAsync(repository: repository, relative: "README.md", cancellationToken: cancellationToken)
        );
        Assert.Empty(Directory.GetFiles(path: repository.OutputDirectory, searchPattern: "*.patch"));
    }

    [Fact]
    public async Task TextThatIsNotAPatchIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new ApplyTool(repository.Context),
            arguments: Patch(patch: "not a patch\n", more: ""),
            cancellationToken: cancellationToken
        );

        AssertApplyFailed(error);
    }

    [Theory]
    [InlineData(OUTSIDE)]
    [InlineData(GIT_FOLDER)]
    [InlineData(RENAME_FROM_GIT_FOLDER)]
    [InlineData(DELETE_IN_GIT_FOLDER)]
    public async Task APatchOutsideTheRepositoryIsRefusedAsync(string patch)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new ApplyTool(repository.Context),
            arguments: Patch(patch: patch, more: ""),
            cancellationToken: cancellationToken
        );

        Assert.False(
            condition: File.Exists(Path.Combine(path1: repository.Root, path2: ".git", path3: "hooks/pre-commit")),
            userMessage: "Nothing was written inside .git"
        );
        ToolRefusals.AssertInvalidPath(error);
    }

    [Fact]
    public async Task ABinaryPatchIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        string binary = Path.Combine(path1: repository.Root, path2: "data.bin");
        await File.WriteAllBytesAsync(path: binary, bytes: [0, 1, 2, 0, 255], cancellationToken: cancellationToken);
        await repository.GitAsync(arguments: ["add", "data.bin"], cancellationToken: cancellationToken);
        string patch = await TestGit.RunAsync(
            repository: repository.Root,
            arguments: ["diff", "--cached", "--binary"],
            cancellationToken: cancellationToken
        );
        await repository.GitAsync(
            arguments: ["rm", "--cached", "--quiet", "data.bin"],
            cancellationToken: cancellationToken
        );
        File.Delete(binary);

        string error = await ToolCalls.FailAsync(
            tool: new ApplyTool(repository.Context),
            arguments: Patch(patch: patch, more: ""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: ApplyTool.NOT_TEXT, actual: error);
        Assert.False(condition: File.Exists(binary), userMessage: "Nothing was applied");
    }

    private static Dictionary<string, JsonElement> Patch(string patch, string more)
    {
        return Arguments.Parse("{\"patch\":\"" + JsonEncodedText.Encode(patch) + "\"" + more + "}");
    }

    private static IReadOnlyList<string> Files(JsonElement root)
    {
        return [.. root.GetProperty("files").EnumerateArray().Select(static file => file.GetString() ?? string.Empty)];
    }

    private static bool HasValue(JsonElement root, string name)
    {
        return root.TryGetProperty(propertyName: name, value: out JsonElement value)
            && value.ValueKind != JsonValueKind.Null;
    }

    private static Task<string> ReadAsync(
        TestRepository repository,
        string relative,
        CancellationToken cancellationToken
    )
    {
        return File.ReadAllTextAsync(
            path: Path.Combine(path1: repository.Root, path2: relative),
            cancellationToken: cancellationToken
        );
    }

    private static void AssertApplyFailed(string error)
    {
        Assert.StartsWith(
            expectedStartString: "git apply failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }
}
