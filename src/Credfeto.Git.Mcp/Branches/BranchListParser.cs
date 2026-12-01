using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Branches;

// Reads git for-each-ref with FORMAT: a ref a line (ref names cannot hold control characters), fields split by the
// unit separator. Symbolic refs such as origin/HEAD are skipped: they are aliases, not branches
public static class BranchListParser
{
    public const string FORMAT =
        "--format=%(refname)%1f%(objectname)%1f%(upstream:short)%1f%(upstream:track,nobracket)%1f%(HEAD)%1f%(symref)";

    private const int FIELDS = 6;
    private const string GONE = "gone";
    private const string AHEAD = "ahead ";
    private const string BEHIND = "behind ";

    private static readonly string[] Prefixes = [GitRefName.HEADS, GitRefName.REMOTES];
    private static readonly char[] UnitSeparator = ['\u001f'];

    public static IReadOnlyList<BranchInfo> Parse(string output)
    {
        List<BranchInfo> branches = [];

        foreach (string line in output.Split(separator: '\n', options: StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.Split(separator: UnitSeparator, count: FIELDS);

            if (fields.Length == FIELDS && fields[5].Length == 0)
            {
                branches.Add(ToBranch(fields));
            }
        }

        return branches;
    }

    private static BranchInfo ToBranch(string[] fields)
    {
        string? upstream = fields[2].Length == 0 ? null : fields[2];
        bool gone = StringComparer.Ordinal.Equals(x: fields[3], y: GONE);
        bool tracked = upstream is not null && !gone;

        return new(
            Name: ShortName(fields[0]),
            Sha: fields[1],
            Upstream: upstream,
            Ahead: tracked ? Count(track: fields[3], label: AHEAD) : null,
            Behind: tracked ? Count(track: fields[3], label: BEHIND) : null,
            UpstreamGone: gone,
            Current: StringComparer.Ordinal.Equals(x: fields[4], y: "*")
        );
    }

    private static string ShortName(string refName)
    {
        string? prefix = Prefixes.FirstOrDefault(prefix =>
            refName.StartsWith(value: prefix, comparisonType: StringComparison.Ordinal)
        );

        return prefix is null ? refName : refName[prefix.Length..];
    }

    // track is "ahead N, behind M", "ahead N", "behind M" or empty when the branch matches its upstream
    private static int Count(string track, string label)
    {
        foreach (string part in track.Split(separator: ", "))
        {
            if (
                part.StartsWith(value: label, comparisonType: StringComparison.Ordinal)
                && int.TryParse(
                    s: part.AsSpan(label.Length),
                    style: NumberStyles.None,
                    provider: CultureInfo.InvariantCulture,
                    out int count
                )
            )
            {
                return count;
            }
        }

        return 0;
    }
}
