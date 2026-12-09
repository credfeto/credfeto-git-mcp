using System;
using System.Collections.Generic;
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

public sealed class GrepToolTests : TestBase
{
    // Settings that would change what git grep matches or how it prints, were the tool not to override them
    // Sort order: by key name
    private static readonly (string Key, string Value)[] ConfigThatChangesGrep =
    [
        ("color.grep", "always"),
        ("grep.column", "true"),
        ("grep.fullName", "false"),
        ("grep.lineNumber", "true"),
        ("grep.patternType", "fixed"),
    ];

    // The hostile paths a pathspec must still refuse; unlike other tools' paths, globs are allowed here
    // Sort order: as in ToolRefusals.Paths, with the glob escapes added after the paths they resemble
    public static TheoryData<string> InvalidPaths =>
        ["-x", "--output=/tmp/x", "..", "../x", "../*.md", "/etc/passwd", ":(top)x", ":!x", ".git/config", "a\\*b"];

    [Fact]
    public async Task TheMatchingTrackedFilesInTheWorkTreeAreListedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search("hello"),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.False(
            condition: root.TryGetProperty(propertyName: "sha", value: out _),
            userMessage: "The work tree has no sha"
        );
        Assert.Equal(expected: "hello", actual: root.GetProperty("pattern").GetString());
        Assert.Equal(expected: GrepTool.FILES, actual: root.GetProperty("mode").GetString());
        Assert.Equal(expected: 2, actual: root.GetProperty("matchCount").GetInt32());
        Assert.False(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "Two matches fit inline");
        Assert.False(
            condition: root.TryGetProperty(propertyName: "fullListFile", value: out _),
            userMessage: "No file is written when every match fits inline"
        );
        AssertPaths(root: root, expected: ["docs/c.md", "src/a.txt"]);
        Assert.All(collection: root.GetProperty("matches").EnumerateArray(), action: static match =>
            Assert.False(
                condition: match.TryGetProperty(propertyName: "line", value: out _),
                userMessage: "Files output has no line numbers"
            )
        );
    }

    [Fact]
    public async Task TheFilesAtARefAreSearchedInsteadOfTheWorkTreeAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);
        string sha = await repository.ShaAsync(revision: "HEAD", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "hello", more: ",\"ref\":\"HEAD\""),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: sha, actual: root.GetProperty("sha").GetString());
        AssertPaths(root: root, expected: ["docs/c.md", "src/a.txt", "src/b.cs"]);
    }

    [Fact]
    public async Task LinesOutputGivesEachMatchingLineAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "hello", more: ",\"output\":\"lines\""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: GrepTool.LINES, actual: answer.RootElement.GetProperty("mode").GetString());
        AssertLines(root: answer.RootElement, expected: ["docs/c.md:1:hello docs", "src/a.txt:3:hello again"]);
    }

    [Fact]
    public async Task LinesAtARefHaveTheirPathsWithoutTheShaAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "there", more: ",\"output\":\"lines\",\"ref\":\"HEAD\""),
            cancellationToken: cancellationToken
        );

        AssertLines(root: answer.RootElement, expected: ["src/b.cs:1:hello there"]);
    }

    [Fact]
    public async Task IgnoreCaseMatchesRegardlessOfCaseAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "HELLO", more: ",\"output\":\"lines\",\"ignoreCase\":true,\"paths\":[\"src\"]"),
            cancellationToken: cancellationToken
        );

        AssertLines(root: answer.RootElement, expected: ["src/a.txt:1:Hello world", "src/a.txt:3:hello again"]);
    }

    [Fact]
    public async Task ThePatternIsCaseSensitiveByDefaultAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search("HELLO"),
            cancellationToken: cancellationToken
        );

        AssertNoMatches(answer.RootElement);
    }

    [Fact]
    public async Task ThePatternIsAnExtendedRegularExpressionByDefaultAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "^(foo|hel+o) ", more: ",\"output\":\"lines\""),
            cancellationToken: cancellationToken
        );

        AssertLines(
            root: answer.RootElement,
            expected: ["docs/c.md:1:hello docs", "src/a.txt:2:foo -bar", "src/a.txt:3:hello again"]
        );
    }

    [Fact]
    public async Task AFixedPatternIsPlainTextAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument regex = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search("h.llo"),
            cancellationToken: cancellationToken
        );
        using JsonDocument plain = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "h.llo", more: ",\"fixed\":true"),
            cancellationToken: cancellationToken
        );

        AssertPaths(root: regex.RootElement, expected: ["docs/c.md", "src/a.txt"]);
        AssertNoMatches(plain.RootElement);
    }

    [Fact]
    public async Task AFixedPatternMatchesRegularExpressionCharactersLiterallyAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "a+b (c)", more: ",\"fixed\":true"),
            cancellationToken: cancellationToken
        );

        AssertPaths(root: answer.RootElement, expected: ["docs/c.md"]);
    }

    [Fact]
    public async Task APatternStartingWithADashIsSearchedForAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "-bar", more: ",\"output\":\"lines\""),
            cancellationToken: cancellationToken
        );

        AssertLines(root: answer.RootElement, expected: ["src/a.txt:2:foo -bar"]);
    }

    [Fact]
    public async Task NoMatchIsAnEmptyAnswerAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "nowhere to be found", more: ",\"output\":\"lines\""),
            cancellationToken: cancellationToken
        );

        AssertNoMatches(answer.RootElement);
    }

    [Fact]
    public async Task UntrackedFilesAreNotSearchedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search("untracked"),
            cancellationToken: cancellationToken
        );

        AssertNoMatches(answer.RootElement);
    }

    [Theory]
    [InlineData("""["src"]""", false, "src/a.txt")]
    [InlineData("""["*.md"]""", false, "docs/c.md")]
    [InlineData("""["src/a.txt","docs"]""", false, "docs/c.md,src/a.txt")]
    [InlineData("""["src/*.cs"]""", true, "src/b.cs")]
    [InlineData("""["docs/?.md"]""", true, "docs/c.md")]
    public async Task PathsLimitTheSearchAsync(string paths, bool atRef, string expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "hello", more: ",\"paths\":" + paths + (atRef ? ",\"ref\":\"HEAD\"" : "")),
            cancellationToken: cancellationToken
        );

        AssertPaths(root: answer.RootElement, expected: expected.Split(','));
    }

    [Fact]
    public async Task AFileNameHoldingANewlineIsReadExactlyAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(
            relative: "odd\nname.txt",
            content: "first\nsecond match\n",
            cancellationToken: cancellationToken
        );
        await repository.CommitAllAsync(message: "odd", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "match", more: ",\"output\":\"lines\""),
            cancellationToken: cancellationToken
        );

        AssertLines(root: answer.RootElement, expected: ["odd\nname.txt:2:second match"]);
    }

    [Fact]
    public async Task GitConfigDoesNotChangeTheSearchOrItsOutputAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        foreach ((string key, string value) in ConfigThatChangesGrep)
        {
            await repository.GitAsync(arguments: ["config", key, value], cancellationToken: cancellationToken);
        }

        using JsonDocument lines = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "^hel+o", more: ",\"output\":\"lines\""),
            cancellationToken: cancellationToken
        );
        using JsonDocument files = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search("^hel+o"),
            cancellationToken: cancellationToken
        );

        AssertLines(root: lines.RootElement, expected: ["docs/c.md:1:hello docs", "src/a.txt:3:hello again"]);
        AssertPaths(root: files.RootElement, expected: ["docs/c.md", "src/a.txt"]);
    }

    [Theory]
    [InlineData(GrepTool.FILES, "many/000.txt")]
    [InlineData(GrepTool.LINES, "many/000.txt:1:x")]
    public async Task ALongListIsWrittenToAFileAsync(string output, string firstLine)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await TestRepository.CreateAsync(cancellationToken);

        for (int index = 0; index < 201; ++index)
        {
            await repository.WriteAsync(
                relative: "many/" + index.ToString(format: "D3", provider: CultureInfo.InvariantCulture) + ".txt",
                content: "x\n",
                cancellationToken: cancellationToken
            );
        }

        await repository.CommitAllAsync(message: "many", cancellationToken: cancellationToken);

        using JsonDocument answer = await ToolCalls.SucceedAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "x", more: ",\"output\":\"" + output + "\""),
            cancellationToken: cancellationToken
        );

        JsonElement root = answer.RootElement;
        Assert.Equal(expected: 201, actual: root.GetProperty("matchCount").GetInt32());
        Assert.Equal(expected: 200, actual: root.GetProperty("matches").GetArrayLength());
        Assert.True(
            condition: root.GetProperty("truncated").GetBoolean(),
            userMessage: "201 matches do not fit inline"
        );

        string file = root.GetProperty("fullListFile").GetString() ?? string.Empty;
        Assert.Equal(expected: GrepTool.FULL_LIST_FILE, actual: Path.GetFileName(file));
        string[] lines = await File.ReadAllLinesAsync(path: file, cancellationToken: cancellationToken);
        Assert.Equal(expected: 201, actual: lines.Length);
        Assert.Equal(expected: firstLine, actual: lines[0]);
    }

    [Fact]
    public async Task AnEmptyPatternIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: GrepTool.EMPTY_PATTERN, actual: error);
    }

    [Fact]
    public async Task AMissingPatternIsRefusedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new GrepTool(repository.Context),
            arguments: Arguments.None(),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: "Missing required parameter pattern", actual: error);
    }

    [Theory]
    [InlineData("a\nb")]
    [InlineData("a\rb")]
    [InlineData("a\tb")]
    [InlineData("a\0b")]
    [InlineData("a\u007fb")]
    public async Task ControlCharactersInThePatternAreRefusedAsync(string pattern)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: GrepTool.INVALID_PATTERN, actual: error);
    }

    [Fact]
    public async Task AnInvalidRegularExpressionIsReportedAsAGitFailureAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search("(unclosed"),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(
            expectedStartString: "git grep failed with exit code ",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AMissingRefIsReportedAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "hello", more: ",\"ref\":\"no-such-branch\""),
            cancellationToken: cancellationToken
        );

        Assert.Equal(expected: Revisions.MISSING, actual: error);
    }

    [Theory]
    [MemberData(nameof(ToolRefusals.Revisions), MemberType = typeof(ToolRefusals))]
    public async Task InvalidRefsAreRefusedAsync(string revision)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new GrepTool(repository.Context),
            arguments: ToolRefusals.Strings([("pattern", "hello"), ("ref", revision)]),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidRevision(error);
    }

    [Theory]
    [MemberData(nameof(InvalidPaths))]
    public async Task InvalidPathsAreRefusedAsync(string path)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(pattern: "hello", more: ",\"paths\":[\"" + JsonEncodedText.Encode(path) + "\"]"),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Theory]
    [MemberData(nameof(InvalidPaths))]
    public async Task InvalidPathsAtARefAreRefusedAsync(string path)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new GrepTool(repository.Context),
            arguments: Search(
                pattern: "hello",
                more: ",\"ref\":\"HEAD\",\"paths\":[\"" + JsonEncodedText.Encode(path) + "\"]"
            ),
            cancellationToken: cancellationToken
        );

        ToolRefusals.AssertInvalidPath(error);
    }

    [Theory]
    [InlineData("""{"pattern":"x","output":"count"}""", "Invalid value for output")]
    [InlineData("""{"pattern":"x","fixed":"yes"}""", "Invalid value for fixed")]
    [InlineData("""{"pattern":"x","paths":[]}""", "Invalid value for paths")]
    [InlineData("""{"pattern":"x","context":3}""", "Unknown parameter")]
    public async Task ParametersOutsideTheSchemaAreRefusedAsync(string json, string expected)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using TestRepository repository = await CreateAsync(cancellationToken);

        string error = await ToolCalls.FailAsync(
            tool: new GrepTool(repository.Context),
            arguments: Arguments.Parse(json),
            cancellationToken: cancellationToken
        );

        Assert.StartsWith(expectedStartString: expected, actualString: error, comparisonType: StringComparison.Ordinal);
    }

    // At HEAD: src/a.txt, src/b.cs and docs/c.md all say hello. In the work tree src/b.cs no longer does, and an
    // untracked file holds text found nowhere else
    private static async ValueTask<TestRepository> CreateAsync(CancellationToken cancellationToken)
    {
        TestRepository repository = await TestRepository.CreateAsync(cancellationToken);
        await repository.WriteAsync(
            relative: "src/a.txt",
            content: "Hello world\nfoo -bar\nhello again\n",
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(
            relative: "src/b.cs",
            content: "hello there\n",
            cancellationToken: cancellationToken
        );
        await repository.WriteAsync(
            relative: "docs/c.md",
            content: "hello docs\na+b (c)\n",
            cancellationToken: cancellationToken
        );
        await repository.CommitAllAsync(message: "search", cancellationToken: cancellationToken);
        await repository.WriteAsync(relative: "src/b.cs", content: "goodbye\n", cancellationToken: cancellationToken);
        await repository.WriteAsync(
            relative: "new.txt",
            content: "only untracked\n",
            cancellationToken: cancellationToken
        );

        return repository;
    }

    // A search for the pattern, followed by any further JSON properties such as ,"fixed":true
    private static Dictionary<string, JsonElement> Search(string pattern, string more = "")
    {
        return Arguments.Parse("{\"pattern\":\"" + JsonEncodedText.Encode(pattern) + "\"" + more + "}");
    }

    private static void AssertPaths(JsonElement root, IReadOnlyList<string> expected)
    {
        IReadOnlyList<string> actual =
        [
            .. root.GetProperty("matches")
                .EnumerateArray()
                .Select(static match => match.GetProperty("path").GetString() ?? string.Empty),
        ];

        Assert.Equal(expected: expected, actual: actual);
    }

    private static void AssertLines(JsonElement root, IReadOnlyList<string> expected)
    {
        IReadOnlyList<string> actual =
        [
            .. root.GetProperty("matches")
                .EnumerateArray()
                .Select(static match =>
                    match.GetProperty("path").GetString()
                    + ":"
                    + match.GetProperty("line").GetInt32().ToString(CultureInfo.InvariantCulture)
                    + ":"
                    + match.GetProperty("text").GetString()
                ),
        ];

        Assert.Equal(expected: expected, actual: actual);
        Assert.Equal(expected: expected.Count, actual: root.GetProperty("matchCount").GetInt32());
    }

    private static void AssertNoMatches(JsonElement root)
    {
        Assert.Equal(expected: 0, actual: root.GetProperty("matchCount").GetInt32());
        Assert.Equal(expected: 0, actual: root.GetProperty("matches").GetArrayLength());
        Assert.False(condition: root.GetProperty("truncated").GetBoolean(), userMessage: "Nothing to truncate");
    }
}
