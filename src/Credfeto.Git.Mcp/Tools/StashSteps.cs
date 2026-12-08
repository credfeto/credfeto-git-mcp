using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Stash;
using Credfeto.Git.Mcp.Tools.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

// What the stash tools share: reading the stash, and naming an entry by its index
public static class StashSteps
{
    public const string NO_SUCH_ENTRY = "There is no stash entry at that index";

    public const int MAXIMUM_INDEX = 10000;

    public static readonly SchemaProperty Index = new(
        Name: "index",
        Description: "The stash entry's index, 0 being the newest, as stash_list gives it",
        Required: false
    )
    {
        WholeNumber = true,
        Minimum = 0,
        Maximum = MAXIMUM_INDEX,
        DefaultNumber = 0,
    };

    private static readonly string[] List = ["stash", "list", "-z", "--no-color", StashListParser.FORMAT];

    public static async ValueTask<IReadOnlyList<StashEntry>> ListAsync(
        ToolContext context,
        string operation,
        CancellationToken cancellationToken
    )
    {
        string output = await context.RunCheckedAsync(
            operation: operation,
            arguments: List,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        return StashListParser.Parse(output);
    }

    // The entry at the index, or a ToolFailedException when the stash has no entry there
    public static async ValueTask<StashEntry> EntryAsync(
        ToolContext context,
        string operation,
        int index,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<StashEntry> entries = await ListAsync(
            context: context,
            operation: operation,
            cancellationToken: cancellationToken
        );

        return index < entries.Count ? entries[index] : throw new ToolFailedException(NO_SUCH_ENTRY);
    }

    // Built from the number, never from the caller's text, so it can only ever name a stash entry
    public static string Reference(StashEntry entry)
    {
        return "stash@{" + entry.Index.ToString(CultureInfo.InvariantCulture) + "}";
    }
}
