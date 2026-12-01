using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// The ignored fields are only filled in when ignored files were asked for, and InProgress only when a rebase or merge
// has stopped part way; Clean and EntryCount never count ignored files
[DebuggerDisplay("Branch={Branch}, Entries={EntryCount}")]
public sealed record StatusResponse(
    string? Branch,
    bool Detached,
    string? Head,
    string? Upstream,
    int? Ahead,
    int? Behind,
    bool Clean,
    int EntryCount,
    IReadOnlyList<StatusEntry> Entries,
    bool Truncated,
    string? FullListFile,
    int? IgnoredCount,
    IReadOnlyList<string>? Ignored,
    bool? IgnoredTruncated,
    string? IgnoredListFile,
    StatusOperation? InProgress
);
