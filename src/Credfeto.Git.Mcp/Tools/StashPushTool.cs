using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

// Saves the work tree's changes to a new stash entry and puts the work tree back to HEAD
public sealed class StashPushTool : GitTool
{
    public const string NOTHING_TO_STASH = "There are no local changes to stash";
    public const string INVALID_MESSAGE = "The message must be one line of text with no control characters";

    private static readonly string[] StashTop = ["rev-parse", "--verify", "--quiet", "refs/stash"];

    private static readonly SchemaProperty Message = new(
        Name: "message",
        Description: "The message to save the entry with (git describes the commit it was made on when left out)",
        Required: false
    );

    private static readonly SchemaProperty IncludeUntracked = new(
        Name: "include_untracked",
        Description: "Stash untracked files too, removing them from the work tree (ignored files are never stashed)",
        Required: false
    )
    {
        Boolean = true,
        DefaultBoolean = true,
    };

    private readonly ToolContext _context;

    public StashPushTool(ToolContext context)
        : base(
            name: ToolNames.STASH_PUSH,
            title: "Git stash push",
            description: "Saves the staged and unstaged changes, and the untracked files unless include_untracked is false, to a new stash entry and puts the work tree back to HEAD. "
                + "Refused when there is nothing to stash. Returns the new entry: index 0, its sha, the branch it was made on and its message",
            schema: [Message, IncludeUntracked],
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
        string? message = arguments.GetText(Message);

        if (message is not null && !IsValidMessage(message))
        {
            throw new ToolArgumentException(INVALID_MESSAGE);
        }

        bool includeUntracked = arguments.GetBoolean(IncludeUntracked);

        string? before = await this.StashTopAsync(cancellationToken);

        _ = await this._context.RunCheckedAsync(
            operation: ToolNames.STASH_PUSH,
            arguments: PushArguments(message: message, includeUntracked: includeUntracked),
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        // git succeeds without adding an entry when there is nothing to stash, so only a new top entry says it did
        string? after = await this.StashTopAsync(cancellationToken);

        if (after is null || StringComparer.Ordinal.Equals(x: before, y: after))
        {
            throw new ToolFailedException(NOTHING_TO_STASH);
        }

        StashEntry entry = await StashSteps.EntryAsync(
            context: this._context,
            operation: ToolNames.STASH_PUSH,
            index: 0,
            cancellationToken: cancellationToken
        );

        return JsonSerializer.Serialize(
            value: new StashPushResponse(entry),
            jsonTypeInfo: GitMcpJsonContext.Default.StashPushResponse
        );
    }

    // The message goes on git's command line and into a reflog line, which is one line long
    private static bool IsValidMessage(string message)
    {
        return !string.IsNullOrWhiteSpace(message) && !message.Any(char.IsControl);
    }

    private static IReadOnlyList<string> PushArguments(string? message, bool includeUntracked)
    {
        // --message= keeps the message one argument, so text starting with '-' is never read as an option
        return
        [
            "stash",
            "push",
            .. includeUntracked ? (string[])["--include-untracked"] : [],
            .. message is null ? (string[])[] : ["--message=" + message],
        ];
    }

    // The sha of the newest stash entry, or null when the stash is empty
    private async ValueTask<string?> StashTopAsync(CancellationToken cancellationToken)
    {
        string? sha = await this._context.RunOrNoneAsync(
            operation: ToolNames.STASH_PUSH,
            arguments: StashTop,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return sha?.TrimEnd('\n', '\r');
    }
}
