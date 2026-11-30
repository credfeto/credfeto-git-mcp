using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Branches;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.Tools;

public sealed class BranchesTool : GitTool
{
    public const string FULL_LIST_FILE = "branches.txt";

    private const string LOCAL_BRANCHES = "refs/heads/";
    private const string REMOTE_BRANCHES = "refs/remotes/" + ToolContext.ORIGIN + "/";
    private const string REMOTE_PREFIX = ToolContext.ORIGIN + "/";

    private static readonly SchemaProperty Remote = new(
        Name: "remote",
        Description: "List the origin remote-tracking branches instead of the local branches",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = false,
    };

    private static readonly SchemaProperty Issue = new(
        Name: "issue",
        Description: "Keep only the branches named <type>/<issue>-..., such as feat/42-add-tool for issue 42",
        Required: false
    )
    {
        WholeNumber = true,
        Minimum = 1,
        Maximum = int.MaxValue,
    };

    private readonly ToolContext _context;

    public BranchesTool(ToolContext context)
        : base(
            name: ToolNames.BRANCHES,
            title: "Git branches",
            description: "The local branches, or the origin remote-tracking branches, sorted by name: each with its sha, upstream, how many commits it is ahead and behind its upstream, whether the upstream is gone and whether it is the current branch. Lists at most 200 branches"
                + ToolDescriptions.FULL_LIST,
            schema: [Remote, Issue],
            hints: ToolHints.LocalReadOnly
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        bool remote = arguments.GetBoolean(Remote);
        int? issue = arguments.GetOptionalInteger(Issue);

        string output = await this._context.RunCheckedAsync(
            operation: ToolNames.BRANCHES,
            arguments:
            [
                "for-each-ref",
                "--sort=refname",
                BranchListParser.FORMAT,
                remote ? REMOTE_BRANCHES : LOCAL_BRANCHES,
            ],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<BranchInfo> branches =
        [
            .. BranchListParser
                .Parse(output)
                .Where(branch => issue is null || IsForIssue(name: branch.Name, remote: remote, issue: issue.Value)),
        ];

        BranchesResponse response = new(
            Remote: remote,
            Issue: issue,
            BranchCount: branches.Count,
            Branches: CappedList.Inline(branches),
            Truncated: CappedList.IsTruncated(branches),
            FullListFile: await CappedList.WriteFullListAsync(
                context: this._context,
                entries: branches,
                fileName: FULL_LIST_FILE,
                line: static branch => branch.Sha + " " + branch.Name,
                cancellationToken: cancellationToken
            )
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.BranchesResponse);
    }

    // <type>/<issue>-..., the shape agents check for before they create a branch for an issue
    public static bool IsForIssue(string name, bool remote, int issue)
    {
        string local =
            remote && name.StartsWith(value: REMOTE_PREFIX, comparisonType: StringComparison.Ordinal)
                ? name[REMOTE_PREFIX.Length..]
                : name;
        int slash = local.IndexOf(value: '/', comparisonType: StringComparison.Ordinal);

        return slash > 0
            && local[(slash + 1)..]
                .StartsWith(
                    value: issue.ToString(CultureInfo.InvariantCulture) + "-",
                    comparisonType: StringComparison.Ordinal
                );
    }
}
