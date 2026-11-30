using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

[DebuggerDisplay("{Path} at {Sha}: {EntryCount} entries")]
public sealed record LsTreeResponse(
    string Sha,
    string Path,
    int EntryCount,
    IReadOnlyList<TreeEntry> Entries,
    bool Truncated,
    string? FullListFile
);
