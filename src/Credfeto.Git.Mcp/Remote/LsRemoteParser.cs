using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Remote;

// Reads git ls-remote output, "<sha>\t<ref>" a line, keeping the branches under refs/heads/ sorted by name
public static class LsRemoteParser
{
    public static IReadOnlyList<RemoteBranch> Parse(string output)
    {
        List<RemoteBranch> branches = [];

        foreach (string line in output.Split(separator: '\n', options: StringSplitOptions.RemoveEmptyEntries))
        {
            int tab = line.IndexOf(value: '\t', comparisonType: StringComparison.Ordinal);
            string reference = line[(tab + 1)..];

            if (tab > 0 && reference.StartsWith(value: GitRefName.HEADS, comparisonType: StringComparison.Ordinal))
            {
                branches.Add(new(Name: reference[GitRefName.HEADS.Length..], Sha: line[..tab]));
            }
        }

        return [.. branches.OrderBy(keySelector: static branch => branch.Name, comparer: StringComparer.Ordinal)];
    }

    // The branch origin's HEAD points at, from the "ref: refs/heads/<branch>\tHEAD" line git ls-remote --symref
    // prints, or null when origin did not say
    public static string? DefaultBranch(string output)
    {
        const string prefix = "ref: " + GitRefName.HEADS;
        const string suffix = "\tHEAD";

        string? symref = output
            .Split(separator: '\n', options: StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(static line =>
                line.StartsWith(value: prefix, comparisonType: StringComparison.Ordinal)
                && line.EndsWith(value: suffix, comparisonType: StringComparison.Ordinal)
            );

        return symref?[prefix.Length..^suffix.Length];
    }
}
