using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Diff;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.Tools;

public sealed class StashShowTool : GitTool
{
    public const string PATCH_FILE = "stash_show.patch";

    // Untracked files saved with the entry are shown too. No colour, and no external diff or textconv programs from the
    // repository's configuration
    private static readonly string[] Common =
    [
        "stash",
        "show",
        "--include-untracked",
        "--no-color",
        "--no-ext-diff",
        "--no-textconv",
        "-M",
    ];

    private readonly ToolContext _context;

    public StashShowTool(ToolContext context)
        : base(
            name: ToolNames.STASH_SHOW,
            title: "Git stash show",
            description: "A stash entry (the newest when index is left out): its sha, branch and message, and each file it changes, untracked files included, with its insertions and deletions (at most 200 files listed) plus the totals. "
                + "The full patch is written to a file whose path is returned. Refused when there is no entry at the index",
            schema: [StashSteps.Index],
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
        StashEntry entry = await StashSteps.EntryAsync(
            context: this._context,
            operation: ToolNames.STASH_SHOW,
            index: arguments.GetInteger(StashSteps.Index),
            cancellationToken: cancellationToken
        );
        string reference = StashSteps.Reference(entry);

        string numstat = await this._context.RunCheckedAsync(
            operation: ToolNames.STASH_SHOW,
            arguments: [.. Common, "--numstat", "-z", reference],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<DiffFile> files = NumstatParser.Parse(numstat);
        string? patchFile =
            files.Count == 0
                ? null
                : await this._context.RunToFileCheckedAsync(
                    operation: ToolNames.STASH_SHOW,
                    arguments: [.. Common, "--patch", reference],
                    fileName: PATCH_FILE,
                    cancellationToken: cancellationToken
                );

        StashShowResponse response = new(
            Entry: entry,
            FileCount: files.Count,
            Insertions: files.Sum(static file => file.Insertions ?? 0),
            Deletions: files.Sum(static file => file.Deletions ?? 0),
            Files: CappedList.Inline(files),
            Truncated: CappedList.IsTruncated(files),
            PatchFile: patchFile
        );

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.StashShowResponse);
    }
}
