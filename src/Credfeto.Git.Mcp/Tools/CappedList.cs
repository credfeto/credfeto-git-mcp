using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Git.Mcp.Tools;

// A list answer keeps at most MAXIMUM_ENTRIES entries inline; the whole list, one entry a line, goes to a file
public static class CappedList
{
    public const int MAXIMUM_ENTRIES = 200;

    public static IReadOnlyList<T> Inline<T>(IReadOnlyList<T> entries)
    {
        return [.. entries.Take(MAXIMUM_ENTRIES)];
    }

    public static bool IsTruncated<T>(IReadOnlyList<T> entries)
    {
        return entries.Count > MAXIMUM_ENTRIES;
    }

    // The path of the file holding every entry, or null when they all fit inline
    public static async ValueTask<string?> WriteFullListAsync<T>(
        ToolContext context,
        IReadOnlyList<T> entries,
        string fileName,
        Func<T, string> line,
        CancellationToken cancellationToken
    )
    {
        if (!IsTruncated(entries))
        {
            return null;
        }

        return await context.Output.WriteTextAsync(
            fileName: fileName,
            content: string.Concat(entries.Select(entry => line(entry) + "\n")),
            cancellationToken: cancellationToken
        );
    }
}
