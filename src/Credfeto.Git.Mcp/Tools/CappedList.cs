using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Git.Mcp.Tools;

// A list answer keeps at most MAXIMUM_ENTRIES entries inline; the whole list, one entry a line, goes to a file
public static class CappedList
{
    public const int MAXIMUM_ENTRIES = 200;

    public static IReadOnlyList<T> Inline<T>(IReadOnlyList<T> entries)
    {
        return IsTruncated(entries) ? [.. entries.Take(MAXIMUM_ENTRIES)] : entries;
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

        StringBuilder text = new();

        foreach (T entry in entries)
        {
            _ = text.Append(line(entry)).Append('\n');
        }

        return await context.Output.WriteTextAsync(
            fileName: fileName,
            content: text.ToString(),
            cancellationToken: cancellationToken
        );
    }
}
