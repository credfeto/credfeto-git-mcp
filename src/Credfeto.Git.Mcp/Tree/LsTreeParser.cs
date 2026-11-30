using System;
using System.Collections.Generic;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Validation;

namespace Credfeto.Git.Mcp.Tree;

// Reads git ls-tree -z: "<mode> <type> <object>\t<name>\0" an entry. Names are relative to the listed folder, so the
// folder is put back in front to give paths relative to the repository root
public static class LsTreeParser
{
    public static IReadOnlyList<TreeEntry> Parse(string output, string folder)
    {
        string prefix = StringComparer.Ordinal.Equals(x: folder, y: RepositoryPath.ROOT) ? string.Empty : folder + "/";
        List<TreeEntry> entries = [];

        foreach (string record in output.Split(separator: '\0', options: StringSplitOptions.RemoveEmptyEntries))
        {
            int tab = record.IndexOf(value: '\t', comparisonType: StringComparison.Ordinal);
            string[] fields = tab > 0 ? record[..tab].Split(' ') : [];

            if (fields.Length == 3)
            {
                entries.Add(new(Path: prefix + record[(tab + 1)..], Mode: fields[0], Type: fields[1]));
            }
        }

        return entries;
    }
}
