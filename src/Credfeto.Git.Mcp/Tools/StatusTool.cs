using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Status;

namespace Credfeto.Git.Mcp.Tools;

public sealed class StatusTool : GitTool
{
    public const string FULL_LIST_FILE = "status.txt";
    public const string IGNORED_LIST_FILE = "status-ignored.txt";

    private static readonly string[] Arguments =
    [
        "status",
        "--porcelain=v2",
        "--branch",
        "-z",
        "--untracked-files=normal",
    ];

    // traditional lists an ignored folder once rather than every file in it
    private static readonly string[] WithoutIgnored = ["--ignored=no"];
    private static readonly string[] WithIgnored = ["--ignored=traditional"];

    private static readonly string[] GitDirectory = ["rev-parse", "--absolute-git-dir"];

    private static readonly SchemaProperty IncludeIgnored = new(
        Name: "include_ignored",
        Description: "Also list the files and folders git ignores (at most 200; when there are more, the full list is written to a file whose path is returned)",
        Required: false
    )
    {
        Boolean = true,
    };

    private readonly ToolContext _context;

    public StatusTool(ToolContext context)
        : base(
            name: ToolNames.STATUS,
            title: "Git status",
            description: "The working tree status of the repository: the current branch (null when HEAD is detached), its upstream with how many commits it is ahead and behind, every changed, renamed, copied, unmerged and untracked entry with its index and work tree state, and the rebase (with its step, onto and replaying, the sha of the original commit being applied when it stopped on one) or merge in progress, if any. Lists at most 200 entries; when there are more, the full list is written to a file whose path is returned. include_ignored also lists the ignored files",
            schema: [IncludeIgnored],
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
        bool includeIgnored = arguments.GetBoolean(IncludeIgnored);

        string output = await this._context.RunCheckedAsync(
            operation: ToolNames.STATUS,
            arguments: [.. Arguments, .. includeIgnored ? WithIgnored : WithoutIgnored],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        StatusReport report = StatusParser.Parse(output);
        bool truncated = CappedList.IsTruncated(report.Entries);
        string? fullListFile = truncated
            ? await this._context.Output.WriteTextAsync(
                fileName: FULL_LIST_FILE,
                content: FullList(report),
                cancellationToken: cancellationToken
            )
            : null;

        StatusResponse response = new(
            Branch: report.Branch,
            Detached: report.Branch is null,
            Head: report.Head,
            Upstream: report.Upstream,
            Ahead: report.Ahead,
            Behind: report.Behind,
            Clean: report.Entries.Count == 0,
            EntryCount: report.Entries.Count,
            Entries: CappedList.Inline(report.Entries),
            Truncated: truncated,
            FullListFile: fullListFile,
            IgnoredCount: null,
            Ignored: null,
            IgnoredTruncated: null,
            IgnoredListFile: null,
            InProgress: await this.InProgressAsync(cancellationToken)
        );

        if (includeIgnored)
        {
            response = await this.WithIgnoredAsync(
                response: response,
                ignored: report.Ignored,
                cancellationToken: cancellationToken
            );
        }

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.StatusResponse);
    }

    private async ValueTask<StatusResponse> WithIgnoredAsync(
        StatusResponse response,
        IReadOnlyList<string> ignored,
        CancellationToken cancellationToken
    )
    {
        return response with
        {
            IgnoredCount = ignored.Count,
            Ignored = CappedList.Inline(ignored),
            IgnoredTruncated = CappedList.IsTruncated(ignored),
            IgnoredListFile = await CappedList.WriteFullListAsync(
                context: this._context,
                entries: ignored,
                fileName: IGNORED_LIST_FILE,
                line: static path => path,
                cancellationToken: cancellationToken
            ),
        };
    }

    private async ValueTask<StatusOperation?> InProgressAsync(CancellationToken cancellationToken)
    {
        string gitDirectory = await this._context.RunCheckedAsync(
            operation: ToolNames.STATUS,
            arguments: GitDirectory,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return await OperationReader.ReadAsync(
            gitDirectory: gitDirectory.TrimEnd('\n', '\r'),
            cancellationToken: cancellationToken
        );
    }

    // One "<index><worktree> <path>" line an entry, with " (from <original>)" for a rename or copy
    private static string FullList(StatusReport report)
    {
        StringBuilder text = new();

        foreach (StatusEntry entry in report.Entries)
        {
            _ = text.Append(entry.Index).Append(entry.WorkTree).Append(' ').Append(entry.Path);

            if (entry.OriginalPath is not null)
            {
                _ = text.Append(" (from ").Append(entry.OriginalPath).Append(')');
            }

            _ = text.Append('\n');
        }

        return text.ToString();
    }
}
