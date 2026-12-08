using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.Tools;

public sealed class StashListTool : GitTool
{
    public const string FULL_LIST_FILE = "stash_list.txt";

    private readonly ToolContext _context;

    public StashListTool(ToolContext context)
        : base(
            name: ToolNames.STASH_LIST,
            title: "Git stash list",
            description: "The stash entries, newest first: each entry's index (0 is the newest), commit sha, the branch it was made on (left out for a detached HEAD) and its message (at most 200 entries"
                + ToolDescriptions.FULL_LIST
                + "). An empty stash gives an empty list. There are no parameters",
            schema: [],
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
        IReadOnlyList<StashEntry> entries = await StashSteps.ListAsync(
            context: this._context,
            operation: ToolNames.STASH_LIST,
            cancellationToken: cancellationToken
        );

        StashListResponse response = new(
            Count: entries.Count,
            Entries: CappedList.Inline(entries),
            Truncated: CappedList.IsTruncated(entries),
            FullListFile: await CappedList.WriteFullListAsync(
                context: this._context,
                entries: entries,
                fileName: FULL_LIST_FILE,
                line: static entry =>
                    entry.Index.ToString(CultureInfo.InvariantCulture)
                    + "\t"
                    + entry.Sha
                    + "\t"
                    + (entry.Branch ?? string.Empty)
                    + "\t"
                    + entry.Message,
                cancellationToken: cancellationToken
            )
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.StashListResponse);
    }
}
