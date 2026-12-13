using System;
using System.Linq;
using System.Text.Json;
using Credfeto.Git.Mcp.Configuration;
using Credfeto.Git.Mcp.Output;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using FunFair.Test.Common;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class ToolCatalogTests : TestBase
{
    [Fact]
    public void ToolsAddedOutOfOrderAreSortedByName()
    {
        McpServerTool[] tools =
        [
            new NamedTool("status"),
            new NamedTool("Beta"),
            new NamedTool("alpha"),
            new NamedTool("diff"),
        ];

        string[] names = [.. ToolCatalog.Sort(tools).Select(static tool => tool.ProtocolTool.Name)];

        Assert.Equal(expected: ["alpha", "Beta", "diff", "status"], actual: names);
    }

    [Fact]
    public void EverySchemaRefusesUndeclaredProperties()
    {
        using TemporaryDirectory directory = new();
        ToolContext context = new(
            repositoryRoot: directory.Path,
            git: null,
            output: new OutputFolder(directory.Combine("output")),
            commitTimeout: GitMcpEnvironment.MaximumCommitTimeout
        );

        foreach (McpServerTool tool in ToolCatalog.Create(context))
        {
            JsonElement schema = tool.ProtocolTool.InputSchema;
            Assert.False(
                condition: schema.GetProperty("additionalProperties").GetBoolean(),
                userMessage: tool.ProtocolTool.Name + " allows undeclared properties"
            );
        }
    }

    [Fact]
    public void TheDiffBaseIsAnEnum()
    {
        using TemporaryDirectory directory = new();
        ToolContext context = new(
            repositoryRoot: directory.Path,
            git: null,
            output: new OutputFolder(directory.Combine("output")),
            commitTimeout: GitMcpEnvironment.MaximumCommitTimeout
        );

        JsonElement schema = new DiffTool(context).ProtocolTool.InputSchema;

        string?[] values =
        [
            .. schema
                .GetProperty("properties")
                .GetProperty("base")
                .GetProperty("enum")
                .EnumerateArray()
                .Select(static value => value.GetString()),
        ];
        Assert.Equal(expected: ["main", "staged", "unstaged", "head", "ref"], actual: values);
        Assert.Equal(
            expected: "base",
            actual: Assert.Single(schema.GetProperty("required").EnumerateArray()).GetString()
        );
    }

    [Fact]
    public void TheDiffPathsAreABoundedListOfStrings()
    {
        using TemporaryDirectory directory = new();
        ToolContext context = new(
            repositoryRoot: directory.Path,
            git: null,
            output: new OutputFolder(directory.Combine("output")),
            commitTimeout: GitMcpEnvironment.MaximumCommitTimeout
        );

        JsonElement paths = new DiffTool(context)
            .ProtocolTool.InputSchema.GetProperty("properties")
            .GetProperty("paths");

        Assert.Equal(expected: "array", actual: paths.GetProperty("type").GetString());
        Assert.Equal(expected: "string", actual: paths.GetProperty("items").GetProperty("type").GetString());
        Assert.Equal(expected: 1, actual: paths.GetProperty("minItems").GetInt32());
        Assert.Equal(expected: DiffTool.MAXIMUM_PATHS, actual: paths.GetProperty("maxItems").GetInt32());
    }

    [Theory]
    [InlineData("status", true, false, true)]
    [InlineData("add", false, false, true)]
    [InlineData("restore", false, true, true)]
    [InlineData("rm", false, true, false)]
    [InlineData("mv", false, false, false)]
    [InlineData("apply", false, true, false)]
    [InlineData("commit", false, false, false)]
    [InlineData("amend_message", false, false, false)]
    [InlineData("switch", false, false, true)]
    [InlineData("rebase_continue", false, false, false)]
    [InlineData("rebase_abort", false, true, true)]
    [InlineData("stash_push", false, false, false)]
    [InlineData("stash_list", true, false, true)]
    [InlineData("stash_show", true, false, true)]
    [InlineData("stash_pop", false, false, false)]
    [InlineData("grep", true, false, true)]
    public static void TheHintsSayWhatEachToolChanges(string name, bool readOnly, bool destructive, bool idempotent)
    {
        using TemporaryDirectory directory = new();
        ToolContext context = new(
            repositoryRoot: directory.Path,
            git: null,
            output: new OutputFolder(directory.Combine("output")),
            commitTimeout: GitMcpEnvironment.MaximumCommitTimeout
        );

        McpServerTool tool = Assert.Single(ToolCatalog.Create(context), candidate =>
            StringComparer.Ordinal.Equals(x: candidate.ProtocolTool.Name, y: name)
        );
        ToolAnnotations? annotations = tool.ProtocolTool.Annotations;

        Assert.NotNull(annotations);
        Assert.Equal(expected: readOnly, actual: annotations.ReadOnlyHint);
        Assert.Equal(expected: destructive, actual: annotations.DestructiveHint);
        Assert.Equal(expected: idempotent, actual: annotations.IdempotentHint);
        Assert.False(
            condition: annotations.OpenWorldHint,
            userMessage: "Should not talk to anything outside the repository"
        );
    }

    // Push is the one tool that changes something outside the repository, and with the lease it can replace commits
    [Fact]
    public void ThePushHintsSayItChangesOriginAndCanReplaceCommits()
    {
        using TemporaryDirectory directory = new();
        ToolContext context = new(
            repositoryRoot: directory.Path,
            git: null,
            output: new OutputFolder(directory.Combine("output")),
            commitTimeout: GitMcpEnvironment.MaximumCommitTimeout
        );

        McpServerTool tool = Assert.Single(ToolCatalog.Create(context), static candidate =>
            StringComparer.Ordinal.Equals(x: candidate.ProtocolTool.Name, y: ToolNames.PUSH)
        );
        ToolAnnotations? annotations = tool.ProtocolTool.Annotations;

        Assert.NotNull(annotations);
        Assert.False(condition: annotations.ReadOnlyHint, userMessage: "Push changes origin");
        Assert.True(condition: annotations.OpenWorldHint, userMessage: "Push talks to origin");
        Assert.True(condition: annotations.DestructiveHint, userMessage: "Push with a lease can replace commits");
        Assert.True(
            condition: annotations.IdempotentHint,
            userMessage: "Pushing the same commits again changes nothing"
        );
    }

    // These ask origin (or every remote) before they change the repository
    [Theory]
    [InlineData("create_branch", false, false)]
    [InlineData("delete_branch", true, false)]
    [InlineData("fast_forward", false, true)]
    [InlineData("switch_to_pr", false, true)]
    [InlineData("rebase_on_main", false, true)]
    public static void TheHintsSayWhichBranchToolsTalkToARemote(string name, bool destructive, bool idempotent)
    {
        using TemporaryDirectory directory = new();
        ToolContext context = new(
            repositoryRoot: directory.Path,
            git: null,
            output: new OutputFolder(directory.Combine("output")),
            commitTimeout: GitMcpEnvironment.MaximumCommitTimeout
        );

        McpServerTool tool = Assert.Single(ToolCatalog.Create(context), candidate =>
            StringComparer.Ordinal.Equals(x: candidate.ProtocolTool.Name, y: name)
        );
        ToolAnnotations? annotations = tool.ProtocolTool.Annotations;

        Assert.NotNull(annotations);
        Assert.False(condition: annotations.ReadOnlyHint, userMessage: "Branch tools change the repository");
        Assert.True(condition: annotations.OpenWorldHint, userMessage: "Branch tools ask a remote first");
        Assert.Equal(expected: destructive, actual: annotations.DestructiveHint);
        Assert.Equal(expected: idempotent, actual: annotations.IdempotentHint);
    }

    [Fact]
    public void TheLogCountIsBounded()
    {
        using TemporaryDirectory directory = new();
        ToolContext context = new(
            repositoryRoot: directory.Path,
            git: null,
            output: new OutputFolder(directory.Combine("output")),
            commitTimeout: GitMcpEnvironment.MaximumCommitTimeout
        );

        JsonElement count = new LogTool(context)
            .ProtocolTool.InputSchema.GetProperty("properties")
            .GetProperty("count");

        Assert.Equal(expected: "integer", actual: count.GetProperty("type").GetString());
        Assert.Equal(expected: 1, actual: count.GetProperty("minimum").GetInt32());
        Assert.Equal(expected: 100, actual: count.GetProperty("maximum").GetInt32());
    }
}
