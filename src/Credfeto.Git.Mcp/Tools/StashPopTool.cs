using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Git;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

// Applies a stash entry to the work tree and removes it from the stash. git keeps the entry when applying it leaves
// conflicts, so nothing saved in it is lost
public sealed class StashPopTool : GitTool
{
    public const string POPPED = "popped";
    public const string CONFLICT = "conflict";

    public const string UNMERGED = "There are unmerged files; resolve them before popping a stash entry";

    public const string OUTPUT_FILE = "stash_pop-output.txt";
    public const string CONFLICTS_FILE = "stash_pop-conflicts.txt";

    private readonly ToolContext _context;

    public StashPopTool(ToolContext context)
        : base(
            name: ToolNames.STASH_POP,
            title: "Git stash pop",
            description: "Applies a stash entry (the newest when index is left out) to the work tree and removes it from the stash, returning popped with the entry. "
                + "When applying it leaves conflicts, the entry is kept in the stash and the response is conflict with the files left unmerged (at most 200"
                + ToolDescriptions.FULL_LIST
                + "), git's exit code and the path of a file holding git's output. "
                + "Refused when there is no entry at the index or there are already unmerged files; when git refuses because the pop would overwrite local changes, nothing is changed",
            schema: [StashSteps.Index],
            hints: new(ReadOnly: false, OpenWorld: false, Destructive: false, Idempotent: false)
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
            operation: ToolNames.STASH_POP,
            index: arguments.GetInteger(StashSteps.Index),
            cancellationToken: cancellationToken
        );

        // Files already unmerged would be reported as this pop's conflicts
        if (await this.ConflictedFilesAsync(cancellationToken) is not [])
        {
            throw new ToolFailedException(UNMERGED);
        }

        GitResult result = await this._context.RunAsync(
            arguments: ["stash", "pop", StashSteps.Reference(entry)],
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<string> conflicted = await this.ConflictedFilesAsync(cancellationToken);

        if (conflicted.Count != 0)
        {
            return Serialize(
                await this.ConflictAsync(
                    entry: entry,
                    result: result,
                    conflicted: conflicted,
                    cancellationToken: cancellationToken
                )
            );
        }

        if (!result.Succeeded)
        {
            throw await this._context.FailureAsync(
                operation: ToolNames.STASH_POP,
                result: result,
                cancellationToken: cancellationToken
            );
        }

        return Serialize(
            new(
                Status: POPPED,
                Entry: entry,
                ConflictedFiles: null,
                Truncated: null,
                FullListFile: null,
                ExitCode: null,
                OutputFile: null
            )
        );
    }

    private ValueTask<IReadOnlyList<string>> ConflictedFilesAsync(CancellationToken cancellationToken)
    {
        return RepositoryState.ConflictedFilesAsync(
            context: this._context,
            operation: ToolNames.STASH_POP,
            cancellationToken: cancellationToken
        );
    }

    // git sends its conflict messages to both streams, so both together are everything it said
    private async ValueTask<StashPopResponse> ConflictAsync(
        StashEntry entry,
        GitResult result,
        IReadOnlyList<string> conflicted,
        CancellationToken cancellationToken
    )
    {
        string outputFile = await this._context.Output.WriteTextAsync(
            fileName: OUTPUT_FILE,
            content: result.Output + result.Error,
            cancellationToken: cancellationToken
        );

        return new(
            Status: CONFLICT,
            Entry: entry,
            ConflictedFiles: CappedList.Inline(conflicted),
            Truncated: CappedList.IsTruncated(conflicted),
            FullListFile: await CappedList.WriteFullListAsync(
                context: this._context,
                entries: conflicted,
                fileName: CONFLICTS_FILE,
                line: static path => path,
                cancellationToken: cancellationToken
            ),
            ExitCode: result.ExitCode,
            OutputFile: outputFile
        );
    }

    private static string Serialize(StashPopResponse response)
    {
        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.StashPopResponse);
    }
}
