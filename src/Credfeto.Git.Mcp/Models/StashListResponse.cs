using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// The stash, newest first. FullListFile is set only when Truncated
[DebuggerDisplay("Count={Count}, Truncated={Truncated}")]
public sealed record StashListResponse(
    int Count,
    IReadOnlyList<StashEntry> Entries,
    bool Truncated,
    string? FullListFile
);
