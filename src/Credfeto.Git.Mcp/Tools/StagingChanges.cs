using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Status;

namespace Credfeto.Git.Mcp.Tools;

// Runs a git command that changes the index or work tree and reports what it changed by comparing the status before
// and after, rather than trusting the command's own output, so the answer lists exactly the paths whose state moved
public static class StagingChanges
{
    private const string CLEAN = "clean";

    // all: every untracked file is listed on its own, so a change to one file in a new folder is reported as that file.
    // no-renames: a move is listed as the old path removed and the new path added, so both paths are reported
    private static readonly string[] Status =
    [
        "status",
        "--porcelain=v2",
        "-z",
        "--untracked-files=all",
        "--ignored=no",
        "--no-renames",
    ];

    public static async ValueTask<StagingResponse> RunAsync(
        ToolContext context,
        string operation,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyDictionary<string, string> before = await SnapshotAsync(
            context: context,
            operation: operation,
            cancellationToken: cancellationToken
        );

        _ = await context.RunCheckedAsync(
            operation: operation,
            arguments: arguments,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        IReadOnlyDictionary<string, string> after = await SnapshotAsync(
            context: context,
            operation: operation,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<PathChange> changes = Compare(before: before, after: after);

        return new(
            ChangeCount: changes.Count,
            Changes: CappedList.Inline(changes),
            Truncated: CappedList.IsTruncated(changes),
            FullListFile: await CappedList.WriteFullListAsync(
                context: context,
                entries: changes,
                fileName: operation + ".txt",
                line: static change => (change.Before ?? CLEAN) + " -> " + (change.After ?? CLEAN) + " " + change.Path,
                cancellationToken: cancellationToken
            )
        );
    }

    private static async ValueTask<IReadOnlyDictionary<string, string>> SnapshotAsync(
        ToolContext context,
        string operation,
        CancellationToken cancellationToken
    )
    {
        string output = await context.RunCheckedAsync(
            operation: operation,
            arguments: Status,
            timeout: ToolContext.LocalTimeout,
            cancellationToken: cancellationToken
        );

        Dictionary<string, string> states = [with(StringComparer.Ordinal)];

        foreach (StatusEntry entry in StatusParser.Parse(output).Entries)
        {
            // A path can be listed twice, such as a file removed from the index but kept in the work tree
            string state = entry.Index + entry.WorkTree;
            states[entry.Path] = states.TryGetValue(key: entry.Path, value: out string? earlier)
                ? earlier + " " + state
                : state;
        }

        return states;
    }

    private static IReadOnlyList<PathChange> Compare(
        IReadOnlyDictionary<string, string> before,
        IReadOnlyDictionary<string, string> after
    )
    {
        return
        [
            .. before
                .Keys.Union(second: after.Keys, comparer: StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Select(path => new PathChange(
                    Path: path,
                    Before: before.GetValueOrDefault(path),
                    After: after.GetValueOrDefault(path)
                ))
                .Where(static change => !StringComparer.Ordinal.Equals(x: change.Before, y: change.After)),
        ];
    }
}
